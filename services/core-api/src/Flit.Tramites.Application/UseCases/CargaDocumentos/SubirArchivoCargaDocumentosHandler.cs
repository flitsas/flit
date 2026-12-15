using System.IO.Compression;
using System.Security.Cryptography;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <param name="Contenido">Archivo recibido, LEGIBLE Y POSICIONABLE (el endpoint lo deja en un temporal en disco; no es memoria).</param>
/// <param name="Longitud">Bytes recibidos.</param>
/// <param name="InstanceId">Solo en modo por trámite: la fila a la que se asigna el archivo. En modo zip no se envía.</param>
public sealed record SubirArchivoCargaDocumentosCommand(
    CargaDocumentosPrincipal Principal,
    Guid LoteId,
    string NombreArchivo,
    Stream Contenido,
    long Longitud,
    Guid? InstanceId);

public sealed record ArchivoRecibidoDto(Guid ArchivoId, string Nombre, long TamanoBytes, Guid? InstanceId, string? Carpeta);

public sealed record ArchivoRechazadoDto(string Nombre, string Codigo, string Motivo);

public sealed record SubirArchivoCargaDocumentosResultado(
    IReadOnlyList<ArchivoRecibidoDto> Recibidos,
    IReadOnlyList<ArchivoRechazadoDto> Rechazados,
    int TotalArchivos,
    CargaDocumentosError? Error)
{
    public bool Ok => Error is null;

    internal static SubirArchivoCargaDocumentosResultado Falla(string codigo, string mensaje) =>
        new([], [], 0, new CargaDocumentosError(codigo, mensaje));
}

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §5.4) — recibe UN archivo (o el zip) del lote: lo valida por su formato real, lo guarda CIFRADO
/// con la DEK del lote y registra su fila. En modo zip expande la plantilla con límites y asigna cada archivo al trámite cuyo ID
/// está en el nombre de la carpeta, SOLO contra el conjunto congelado del lote (la placa no decide; un ID desconocido deja el
/// archivo «sin asignar» sin revelar si existe en otra compañía). Nada se adjunta a un trámite ni se analiza aquí.
/// </summary>
public sealed class SubirArchivoCargaDocumentosHandler(
    ICargaDocumentosLoteRepository repositorio,
    ICargaDocumentosTemporales temporales,
    ICargaDocumentosOcrSwitch ocrSwitch,
    TimeProvider? reloj = null)
{
    public async Task<SubirArchivoCargaDocumentosResultado> HandleAsync(SubirArchivoCargaDocumentosCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var principal = cmd.Principal;

        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return NoEncontrado();

        // Dueño y compañía: un lote ajeno es indistinguible de uno inexistente.
        var lote = await repositorio.ObtenerDelPrincipalAsync(cmd.LoteId, tenantId, principalKey, ct).ConfigureAwait(false);
        if (lote is null)
            return NoEncontrado();

        if (lote.Status != CargaDocumentosLoteEstado.Subiendo || lote.DekWrapped is not { Length: > 0 } dek)
            return SubirArchivoCargaDocumentosResultado.Falla(CargaDocumentosErrores.LoteNoAdmiteArchivos, CargaDocumentosErrores.MensajeNoAdmiteArchivos);

        if (cmd.Longitud <= 0)
            return SubirArchivoCargaDocumentosResultado.Falla(CargaDocumentosErrores.ArchivoVacio, CargaDocumentosErrores.MensajeVacio);

        var settings = await repositorio.ObtenerSettingsAsync(ct).ConfigureAwait(false);
        var config = await ocrSwitch.GetAsync(ct).ConfigureAwait(false);
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();

        var formato = await DetectarFormatoAsync(cmd.Contenido, ct).ConfigureAwait(false);
        var esZip = formato == CargaDocumentosFormato.Zip;

        // HU #15066 — el lote de licencias del OT solo recibe PDF (firma %PDF-), nunca zip ni imágenes: la LT del OT es PDF.
        if (lote.Kind == CargaDocumentosTipoLote.LicenciasOt && formato != CargaDocumentosFormato.Pdf)
            return SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.FormatoNoAdmitido, LicenciasOt.LicenciasOtReglas.MensajeSoloPdf);

        if (formato is null || esZip != (lote.Origin == CargaDocumentosOrigen.Zip))
        {
            return SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.FormatoNoAdmitido,
                lote.Origin == CargaDocumentosOrigen.Zip ? CargaDocumentosErrores.MensajeFormatoZip : CargaDocumentosErrores.MensajeFormato);
        }

        var tramites = await repositorio.ObtenerTramitesAsync(lote.Id, tenantId, ct).ConfigureAwait(false);

        // HU #14999 — barrido de huérfanos: todo objeto cifrado que se subió pero no llegó a tener fila en la base (zip que abortó a
        // mitad por tope, zip dañado, cancelación, caída del almacenamiento o de la base) se descarta best-effort. El almacenamiento
        // aún no borra, así que la garantía real sigue siendo la DEK del lote: cancelar o purgar el lote deja ilegibles también a estos.
        var guardadas = new List<string>();
        var persistido = false;
        try
        {
            var resultado = esZip
                ? await RecibirZipAsync(cmd, lote, dek, tramites, settings, config, tenantId, principalKey, ahora, guardadas, ct).ConfigureAwait(false)
                : await RecibirArchivoAsync(cmd, lote, dek, formato!, tramites, settings, tenantId, principalKey, ahora, guardadas, ct).ConfigureAwait(false);
            persistido = resultado.Ok;
            return resultado;
        }
        finally
        {
            if (!persistido && guardadas.Count > 0)
                temporales.Descartar(guardadas);
        }
    }

    private async Task<SubirArchivoCargaDocumentosResultado> RecibirArchivoAsync(
        SubirArchivoCargaDocumentosCommand cmd, CargaDocumentosBatch lote, byte[] dek, string mimetype,
        IReadOnlyList<CargaDocumentosBatchTramite> tramites, CargaDocumentosSettings settings,
        Guid tenantId, Guid principalKey, DateTimeOffset ahora, List<string> guardadas, CancellationToken ct)
    {
        // El destino debe ser una fila del conjunto del lote; cualquier otro valor recibe el mismo texto.
        Guid? destino = null;
        if (cmd.InstanceId is { } instanceId)
        {
            if (tramites.All(t => t.ProcedureInstanceId != instanceId))
                return SubirArchivoCargaDocumentosResultado.Falla(CargaDocumentosErrores.TramiteNoSeleccionado, CargaDocumentosErrores.MensajeNoEncontrado);
            destino = instanceId;
        }

        if (cmd.Longitud > AttachmentRules.MaxSizeBytes)
            return SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.ArchivoMuyGrande, CargaDocumentosErrores.MensajeArchivoGrande(AttachmentRules.MaxSizeBytes));

        if (lote.FilesCount + 1 > settings.MaxFilesPerBatch)
            return SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.ExcedeTopeArchivos, CargaDocumentosErrores.MensajeTopeArchivos(settings.MaxFilesPerBatch));

        cmd.Contenido.Position = 0;
        var nombre = NombreSeguro(cmd.NombreArchivo);
        var archivoId = Guid.CreateVersion7();
        var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(cmd.Contenido, ct).ConfigureAwait(false));
        cmd.Contenido.Position = 0;
        var guardado = await temporales.GuardarAsync(dek, lote.Id, archivoId, cmd.Contenido, ct).ConfigureAwait(false);
        guardadas.Add(guardado.StoragePath);

        var fila = new NuevoArchivoLote(archivoId, destino, nombre, null, mimetype, cmd.Longitud, sha, guardado.StoragePath);
        var agregado = await repositorio.AgregarArchivosAsync(
            lote.Id, tenantId, principalKey, [fila], settings.MaxFilesPerBatch, settings.MaxTotalBytes, ahora, ct).ConfigureAwait(false);

        return Resultado(agregado, [new ArchivoRecibidoDto(archivoId, nombre, cmd.Longitud, destino, null)], [], settings);
    }

    private async Task<SubirArchivoCargaDocumentosResultado> RecibirZipAsync(
        SubirArchivoCargaDocumentosCommand cmd, CargaDocumentosBatch lote, byte[] dek,
        IReadOnlyList<CargaDocumentosBatchTramite> tramites, CargaDocumentosSettings settings, CargaDocumentosOcrConfig config,
        Guid tenantId, Guid principalKey, DateTimeOffset ahora, List<string> guardadas, CancellationToken ct)
    {
        if (cmd.Longitud > config.MaxZipBytes)
            return SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.ArchivoMuyGrande, CargaDocumentosErrores.MensajeZipGrande(config.MaxZipMb));

        // ID de negocio → trámite del LOTE. Nunca se consulta procedure_instances desde el nombre de una carpeta.
        var porCodigo = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var t in tramites)
            porCodigo.TryAdd(PlantillaCargaNombres.SegmentoId(t.TramiteCode), t.ProcedureInstanceId); // misma regla con que la plantilla (HU #14998) nombra la carpeta

        var maxArchivos = Math.Max(0, settings.MaxFilesPerBatch - lote.FilesCount);
        var recibidos = new List<ArchivoRecibidoDto>();
        var filas = new List<NuevoArchivoLote>();
        var rechazados = new List<ArchivoRechazadoDto>();

        try
        {
            cmd.Contenido.Position = 0;
            using var zip = new ZipArchive(cmd.Contenido, ZipArchiveMode.Read, leaveOpen: true);
            var inventario = ZipPlantillaLector.Inventariar(zip, maxArchivos, settings.MaxTotalBytes);
            rechazados.AddRange(inventario.Descartadas.Select(d => new ArchivoRechazadoDto(d.Nombre, d.Codigo, d.Motivo)));

            long acumulado = 0;
            foreach (var candidata in inventario.Candidatas)
            {
                ct.ThrowIfCancellationRequested();
                using var contenido = await ZipPlantillaLector.LeerEntradaAsync(candidata.Entry, AttachmentRules.MaxSizeBytes, ct).ConfigureAwait(false);
                if (contenido is null)
                {
                    rechazados.Add(new ArchivoRechazadoDto(
                        candidata.Nombre, CargaDocumentosErrores.ArchivoMuyGrande, CargaDocumentosErrores.MensajeArchivoGrande(AttachmentRules.MaxSizeBytes)));
                    continue;
                }

                if (contenido.Length == 0)
                {
                    rechazados.Add(new ArchivoRechazadoDto(candidata.Nombre, CargaDocumentosErrores.ArchivoVacio, CargaDocumentosErrores.MensajeVacio));
                    continue;
                }

                // La cabecera del zip miente: el tope total cuenta los bytes REALES. Pasarse rechaza el zip completo.
                acumulado += contenido.Length;
                if (acumulado > settings.MaxTotalBytes)
                    throw new ZipRechazadoException(
                        CargaDocumentosErrores.ZipDemasiadoGrande, CargaDocumentosErrores.MensajeZipDescomprimido(settings.MaxTotalMb));

                var cabecera = new byte[Math.Min(CargaDocumentosFormato.BytesCabecera, (int)contenido.Length)];
                contenido.ReadExactly(cabecera);
                contenido.Position = 0;
                var mimetype = CargaDocumentosFormato.Detectar(cabecera);
                if (mimetype is null)
                {
                    rechazados.Add(new ArchivoRechazadoDto(candidata.Nombre, CargaDocumentosErrores.FormatoNoAdmitido, CargaDocumentosErrores.MensajeFormato));
                    continue;
                }

                if (CargaDocumentosFormato.EsZip(mimetype))
                {
                    rechazados.Add(new ArchivoRechazadoDto(candidata.Nombre, CargaDocumentosErrores.ZipAnidado, CargaDocumentosErrores.MensajeZipAnidado));
                    continue;
                }

                var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(contenido, ct).ConfigureAwait(false));
                contenido.Position = 0;
                var archivoId = Guid.CreateVersion7();
                var guardado = await temporales.GuardarAsync(dek, lote.Id, archivoId, contenido, ct).ConfigureAwait(false);
                guardadas.Add(guardado.StoragePath);

                Guid? destino = porCodigo.TryGetValue(PlantillaCargaNombres.SegmentoId(ZipPlantillaLector.IdDeCarpeta(candidata.Carpeta)), out var instanceId) ? instanceId : null;
                filas.Add(new NuevoArchivoLote(archivoId, destino, candidata.Nombre, candidata.Carpeta, mimetype, contenido.Length, sha, guardado.StoragePath));
                recibidos.Add(new ArchivoRecibidoDto(archivoId, candidata.Nombre, contenido.Length, destino, candidata.Carpeta));
            }
        }
        catch (ZipRechazadoException ex)
        {
            return SubirArchivoCargaDocumentosResultado.Falla(ex.Codigo, ex.Message);
        }
        catch (InvalidDataException)
        {
            return SubirArchivoCargaDocumentosResultado.Falla(CargaDocumentosErrores.ZipInvalido, CargaDocumentosErrores.MensajeZipDanado);
        }
        catch (NotSupportedException)
        {
            return SubirArchivoCargaDocumentosResultado.Falla(CargaDocumentosErrores.ZipInvalido, CargaDocumentosErrores.MensajeZipDanado);
        }

        if (filas.Count == 0)
            return new SubirArchivoCargaDocumentosResultado([], rechazados, lote.FilesCount, null);

        var agregado = await repositorio.AgregarArchivosAsync(
            lote.Id, tenantId, principalKey, filas, settings.MaxFilesPerBatch, settings.MaxTotalBytes, ahora, ct).ConfigureAwait(false);
        return Resultado(agregado, recibidos, rechazados, settings);
    }

    private static SubirArchivoCargaDocumentosResultado Resultado(
        AgregarArchivosResultado agregado, IReadOnlyList<ArchivoRecibidoDto> recibidos,
        IReadOnlyList<ArchivoRechazadoDto> rechazados, CargaDocumentosSettings settings) =>
        agregado.Estado switch
        {
            AgregarArchivosEstado.Agregado => new SubirArchivoCargaDocumentosResultado(recibidos, rechazados, agregado.TotalArchivos, null),
            AgregarArchivosEstado.LoteNoAdmiteArchivos => SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.LoteNoAdmiteArchivos, CargaDocumentosErrores.MensajeNoAdmiteArchivos),
            AgregarArchivosEstado.ExcedeTopeArchivos => SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.ExcedeTopeArchivos, CargaDocumentosErrores.MensajeTopeArchivos(settings.MaxFilesPerBatch)),
            AgregarArchivosEstado.ExcedeTopeBytes => SubirArchivoCargaDocumentosResultado.Falla(
                CargaDocumentosErrores.ExcedeTopeTotal, CargaDocumentosErrores.MensajeTopeTotal(settings.MaxTotalMb)),
            _ => NoEncontrado(),
        };

    private static SubirArchivoCargaDocumentosResultado NoEncontrado() =>
        SubirArchivoCargaDocumentosResultado.Falla(CargaDocumentosErrores.LoteNoEncontrado, CargaDocumentosErrores.MensajeLoteNoEncontrado);

    private static async Task<string?> DetectarFormatoAsync(Stream contenido, CancellationToken ct)
    {
        contenido.Position = 0;
        var cabecera = new byte[CargaDocumentosFormato.BytesCabecera];
        var leidos = await contenido.ReadAtLeastAsync(cabecera, cabecera.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        contenido.Position = 0;
        return CargaDocumentosFormato.Detectar(cabecera.AsSpan(0, leidos));
    }

    /// <summary>Solo el nombre (sin ruta del equipo del cliente), sin caracteres de control y acotado.</summary>
    internal static string NombreSeguro(string? nombre)
    {
        var limpio = new string((nombre ?? string.Empty).Where(c => !char.IsControl(c)).ToArray())
            .Replace('\\', '/');
        limpio = limpio[(limpio.LastIndexOf('/') + 1)..].Trim();
        if (limpio.Length == 0)
            limpio = "archivo";
        return limpio.Length <= 255 ? limpio : limpio[..255];
    }
}
