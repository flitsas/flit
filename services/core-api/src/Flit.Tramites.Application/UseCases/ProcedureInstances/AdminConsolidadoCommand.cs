using System.Text.Json;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Respuesta de «Limpiar consolidado»: el consolidado del gestor regenerado y, si el del organismo también estaba
/// cargado a mano, los avisos de lo que no se pudo rearmar (Bug #15315). <c>Avisos</c> vacío = sin novedades.
/// </summary>
public sealed record LimpiarConsolidadoResult(
    ConsolidadoDocumentDto Document,
    bool Regenerado,
    bool Incompleto,
    IReadOnlyList<string>? DocumentosFaltantes,
    IReadOnlyList<string>? AvisosCascada,
    IReadOnlyList<AvisoRegeneracionDto> Avisos);

/// <summary>
/// "Limpiar consolidado" (HU #12158, AC1): fuerza la regeneración del expediente consolidado del wizard, también
/// si el vigente lo cargó el admin a mano (<c>Source="user"</c>) y se confirma que se descarta. La regeneración
/// automática/del gestor lo protege (ver <see cref="GenerarConsolidadoHandler"/>, parámetro
/// <c>bypassSourceUserProtection</c>, AC2). Reutiliza el mecanismo de <c>force</c> ya existente
/// (Feature #11066) en vez de duplicar la lógica de invalidación/fusión.
/// <para>Bug #15315 — la carga manual también deja el PDF en el consolidado maestro del OT, así que limpiar rearma los
/// dos. Un maestro del sistema no se toca aquí: ya quedó invalidado y se rearma al abrirlo. Si el maestro falla, el
/// del gestor ya está hecho: se informa con un aviso y repetir la acción lo completa.</para>
/// <para>Bug #15315 — descartar un PDF manual exige <c>descartarManual</c>: la pantalla puede tener el listado viejo y
/// no saber que otra persona lo cargó. Sin él responde <see cref="ManualSinConfirmar"/> y no lo descarta.</para>
/// </summary>
public sealed partial class LimpiarConsolidadoHandler(
    IProcedureInstanceRepository repo,
    GenerarConsolidadoHandler generarConsolidado,
    GenerarConsolidadoMaestroHandler generarMaestro,
    IConsolidadoMaestroPrecedenciaProvider? precedencia = null,
    ILogger<LimpiarConsolidadoHandler>? logger = null,
    IMaestroRadicadoLookup? maestroRadicado = null)
{
    /// <summary>Hay un PDF cargado a mano y no llegó la confirmación de descartarlo (409).</summary>
    public const string ManualSinConfirmar = "consolidado_manual_sin_confirmar";

    private readonly IMaestroRadicadoLookup _maestroRadicado = maestroRadicado ?? NullMaestroRadicadoLookup.Instance;

    private readonly ILogger _logger = (ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public async Task<(LimpiarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        bool descartarManual,
        CancellationToken ct = default)
    {
        var (result, error) = await generarConsolidado
            .HandleAsync(id, tenantId, userId, force: true, bypassSourceUserProtection: descartarManual, ct)
            .ConfigureAwait(false);
        if (error is not null || result is null)
            return (null, error);
        // Con force, lo único que se devuelve sin regenerar es un PDF cargado a mano.
        if (!result.Regenerado)
            return (null, ManualSinConfirmar);

        // AC4 — trazabilidad de la acción explícita del admin. Se registra AQUÍ, además del evento
        // genérico "consolidado_generado" que ya persiste GenerarConsolidadoHandler, para que quede
        // claro en la bitácora que este reemplazo lo pidió el admin (y no una cascada automática).
        var now = DateTimeOffset.UtcNow;
        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = "consolidado_limpiado_admin",
            Payload = JsonSerializer.Serialize(new
            {
                attachmentId = result.Document.AttachmentId,
                filename = result.Document.Filename,
                sha256 = result.Document.Sha256,
            }),
            CreatedAt = now,
            CreatedBy = userId,
        }, ct).ConfigureAwait(false);
        await repo.SaveChangesAsync(ct).ConfigureAwait(false);

        var avisoMaestro = await RearmarMaestroManualAsync(id, tenantId, ct).ConfigureAwait(false);
        return (new LimpiarConsolidadoResult(
            result.Document, result.Regenerado, result.Incompleto, result.DocumentosFaltantes, result.AvisosCascada,
            avisoMaestro is null ? [] : [avisoMaestro]), null);
    }

    /// <summary>Rearma el maestro solo si es un PDF cargado a mano. Devuelve el aviso, o <c>null</c> si no hay novedad.</summary>
    private async Task<AvisoRegeneracionDto?> RearmarMaestroManualAsync(Guid id, Guid tenantId, CancellationToken ct)
    {
        try
        {
            // row_version nuevo tras los guardados del wizard (mismo motivo que ReloadAsync de la cascada).
            repo.ResetTracking();
            var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct).ConfigureAwait(false);
            // Si el del gestor vuelve a ser manual, cargaron otro PDF después de regenerarlo: ese no se descarta.
            if (instance is null
                || ConsolidadoEntregaModos.CargadoAMano(instance, RegenerarConsolidadoAnticipadoHandler.TipoAdjuntoWizard)
                || !ConsolidadoEntregaModos.CargadoAMano(instance, RegenerarConsolidadoAnticipadoHandler.TipoAdjuntoMaestro))
            {
                return null;
            }

            IReadOnlyList<string> matriz = precedencia is null
                ? []
                : await precedencia.ResolverAsync(instance.ProcedureTypeId, instance.TransitOfficeId, ct).ConfigureAwait(false);

            // Sin cascada del FUR: el wizard lo acaba de regenerar.
            var (result, error) = await generarMaestro
                .RegenerarSinCascadaRespetandoRadicacionAsync(id, tenantId, matriz, ct)
                .ConfigureAwait(false);
            if (error is null && result is not null)
            {
                if (result.Modo is ConsolidadoEntregaModos.RadicadoFijo or ConsolidadoEntregaModos.SoloLectura)
                {
                    return new AvisoRegeneracionDto(
                        RegenerarMandatoYConsolidadoHandler.AvisoMaestroRadicadoConservado,
                        "El consolidado del organismo ya se radicó en Quipux: el OT conserva el expediente radicado.");
                }

                return await _maestroRadicado.HayRadicacionEnCursoAsync(tenantId, id, ct).ConfigureAwait(false)
                    ? new AvisoRegeneracionDto(
                        RegenerarMandatoYConsolidadoHandler.AvisoMaestroRadicacionEnCurso,
                        "El consolidado se regeneró, pero hay un envío a Quipux en curso con el anterior. Si se completa, el OT verá el expediente radicado.")
                    : null;
            }

            LogMaestroFallo(_logger, id, error ?? "sin_resultado");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogMaestroExcepcion(_logger, ex, id);
        }

        return new AvisoRegeneracionDto(
            RegenerarMandatoYConsolidadoHandler.AvisoMaestroFallo,
            "El consolidado del gestor se regeneró, pero el del organismo no: el OT sigue viendo el PDF cargado a mano. Vuelve a intentarlo.");
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Limpiar consolidado (Bug #15315): el maestro cargado a mano del trámite {InstanceId} no se rearmó ({Error}).")]
    private static partial void LogMaestroFallo(ILogger logger, Guid instanceId, string error);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Limpiar consolidado (Bug #15315): el maestro cargado a mano del trámite {InstanceId} falló al rearmarse.")]
    private static partial void LogMaestroExcepcion(ILogger logger, Exception ex, Guid instanceId);
}

/// <summary>Datos del archivo externo que el admin carga como consolidado (HU #12158, AC3).</summary>
public sealed record CargarConsolidadoExternoInput(
    string Filename,
    string Mimetype,
    long SizeBytes,
    Stream Content);

/// <summary>
/// Respuesta de «Cargar consolidado»: el adjunto del gestor (<c>consolidado</c>) y los avisos no bloqueantes
/// (Bug #15315: el maestro ya radicado ante Quipux se conserva). <c>Avisos</c> vacío = el OT ve el mismo PDF.
/// </summary>
public sealed record ConsolidadoCargadoDto(
    Guid AttachmentId,
    string Tipo,
    string Filename,
    string Sha256,
    IReadOnlyList<AvisoRegeneracionDto> Avisos);

/// <summary>
/// "Cargar consolidado externo" (HU #12158, AC3): registra un PDF provisto por el admin como el
/// expediente consolidado del trámite, con <c>Source="user"</c>. A partir de ahí prevalece sobre
/// cualquier regeneración automática futura (protección de <see cref="GenerarConsolidadoHandler"/>,
/// AC2) hasta que alguien lo reemplace con "Limpiar consolidado" (AC1) u otra carga. Es una acción
/// explícita del admin: reemplaza CUALQUIER consolidado vigente sin importar su <c>Source</c> actual,
/// igual que "Limpiar".
/// <para>Bug #15315 — el PDF queda en los DOS consolidados: el del gestor (<c>consolidado</c>) y el maestro que abre el
/// organismo (<c>consolidado_maestro</c>), en el mismo guardado y cada uno con su propio binario. Antes solo se escribía
/// el primero y el OT seguía viendo el que armó FLIT. Si el maestro ya se radicó ante Quipux no se toca
/// (HU #12787 AC2): se carga solo el del gestor y se avisa.</para>
/// </summary>
public sealed class CargarConsolidadoExternoHandler(
    IProcedureInstanceRepository repo,
    IAttachmentStorage storage,
    ILogger<CargarConsolidadoExternoHandler>? logger = null,
    IMaestroRadicadoLookup? maestroRadicado = null)
{
    /// <summary>Paridad con <see cref="AttachmentRules.MaxSizeBytes"/> (20 MB).</summary>
    public const long MaxSizeBytes = 20L * 1024 * 1024;

    private const string TipoGestor = RegenerarConsolidadoAnticipadoHandler.TipoAdjuntoWizard;
    private const string TipoMaestro = RegenerarConsolidadoAnticipadoHandler.TipoAdjuntoMaestro;

    // HU #12787 (AC2) — sin Quipux cableado nada está radicado.
    private readonly IMaestroRadicadoLookup _maestroRadicado = maestroRadicado ?? NullMaestroRadicadoLookup.Instance;

    public async Task<(ConsolidadoCargadoDto? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        CargarConsolidadoExternoInput input,
        Guid? userId,
        CancellationToken ct = default)
    {
        if (input?.Content is null || input.SizeBytes <= 0)
            return (null, "missing_file");
        if (!string.Equals(input.Mimetype, "application/pdf", StringComparison.OrdinalIgnoreCase))
            return (null, "invalid_mime");
        if (input.SizeBytes > MaxSizeBytes)
            return (null, "file_too_large");

        var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        // Mismo guard de solo-lectura que GenerarConsolidadoHandler (Bug #11612 / migración V1→V2):
        // un trámite migrado en estado final conserva el expediente con el que el organismo lo
        // aprobó/anuló — ni siquiera la carga manual del admin puede reemplazarlo.
        if (instance.IsMigrated && TramiteEstado.EsFinal(instance.Status))
            return (null, "migrado_solo_lectura");

        var maestroFijo = await _maestroRadicado.AttachmentRadicadoAsync(tenantId, id, ct).ConfigureAwait(false) is not null;
        var protegidos = await _maestroRadicado.AttachmentsProtegidosAsync(tenantId, id, ct).ConfigureAwait(false);
        var radicacionEnCurso = await _maestroRadicado.HayRadicacionEnCursoAsync(tenantId, id, ct).ConfigureAwait(false);

        var filename = string.IsNullOrWhiteSpace(input.Filename) ? "consolidado.pdf" : input.Filename.Trim();
        // El del OT lleva el nombre estándar del maestro: en su lista de documentos no quedan dos archivos iguales.
        var destinos = new List<(string Tipo, string Filename)> { (TipoGestor, filename) };
        if (!maestroFijo)
            destinos.Add((TipoMaestro, NombreDocumentoTramite.Generar(TipoMaestro, instance)));

        // Se sube una vez por consolidado: el stream del formulario se lee una sola vez.
        using var buffer = new MemoryStream();
        await input.Content.CopyToAsync(buffer, ct).ConfigureAwait(false);
        var subidos = await SubirAsync(id, destinos, buffer.ToArray(), ct).ConfigureAwait(false);

        // Acción explícita del admin (igual que "Limpiar", AC1): reemplaza CUALQUIER consolidado
        // vigente, sin mirar su Source actual. HU #12797 — los binarios anteriores solo se borran tras
        // confirmar el guardado de los nuevos (ConsolidadoReemplazoSeguro).
        var now = DateTimeOffset.UtcNow;
        var sustituciones = destinos
            .Zip(subidos, (d, stored) => Sustituir(instance, d.Tipo, d.Filename, stored, userId, now, protegidos))
            .ToList();
        var delGestor = sustituciones[0].Adjunto;

        // Botón único (Feature #10701, HU #10860): un consolidado cargado a mano SÍ refleja el
        // expediente vigente — evita que la próxima lectura sin `force` dispare una regeneración
        // encima de lo que el admin acaba de cargar (aunque la protección de Source="user" en
        // los generadores ya lo cubriría igual).
        var (wizardVigenteAntes, maestroVigenteAntes) = (instance.ConsolidadoWizardVigente, instance.ConsolidadoMaestroVigente);
        instance.ConsolidadoWizardVigente = true;
        instance.ConsolidadoWizardGeneradoEn = now; // HU #12790 AC4 — sello UTC de la carga manual (Source="user").
        if (!maestroFijo)
        {
            instance.ConsolidadoMaestroVigente = true;
            instance.ConsolidadoMaestroGeneradoEn = now;
        }

        // AC4 — trazabilidad. `maestroAttachmentId` null = el maestro ya estaba radicado y no se tocó.
        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = "consolidado_cargado_admin",
            Payload = JsonSerializer.Serialize(new
            {
                attachmentId = delGestor.Id,
                filename = delGestor.Filename,
                sha256 = delGestor.Sha256,
                maestroAttachmentId = maestroFijo ? (Guid?)null : sustituciones[1].Adjunto.Id,
            }),
            CreatedAt = now,
            CreatedBy = userId,
        }, ct).ConfigureAwait(false);

        await ConsolidadoReemplazoSeguro.ConfirmarAsync(
            instance, repo, storage, sustituciones,
            () =>
            {
                instance.ConsolidadoWizardVigente = wizardVigenteAntes;
                instance.ConsolidadoMaestroVigente = maestroVigenteAntes;
            },
            logger, ct).ConfigureAwait(false);

        IReadOnlyList<AvisoRegeneracionDto> avisos = maestroFijo
            ? [new AvisoRegeneracionDto(
                RegenerarMandatoYConsolidadoHandler.AvisoMaestroRadicadoConservado,
                "El PDF quedó cargado para el gestor. El consolidado del organismo ya se radicó en Quipux: el OT conserva el expediente radicado.")]
            : radicacionEnCurso
                ? [new AvisoRegeneracionDto(
                    RegenerarMandatoYConsolidadoHandler.AvisoMaestroRadicacionEnCurso,
                    "El PDF quedó cargado, pero hay un envío a Quipux en curso con el consolidado anterior. Si se completa, el OT verá el expediente radicado y no este PDF.")]
                : [];
        return (new ConsolidadoCargadoDto(delGestor.Id, delGestor.Tipo, delGestor.Filename, delGestor.Sha256, avisos), null);
    }

    /// <summary>Sube el PDF una vez por destino. Si una subida falla, retira las anteriores: el trámite no se tocó.</summary>
    private async Task<List<StoredFile>> SubirAsync(
        Guid id, List<(string Tipo, string Filename)> destinos, byte[] pdf, CancellationToken ct)
    {
        var subidos = new List<StoredFile>(destinos.Count);
        try
        {
            foreach (var (tipo, filename) in destinos)
                subidos.Add(await storage.SaveAsync(id, tipo, filename, new MemoryStream(pdf), ct).ConfigureAwait(false));
        }
        catch (Exception)
        {
            foreach (var subido in subidos)
                ConsolidadoReemplazoSeguro.BorrarSinFallar(storage, subido.StoragePath, logger, "compensacion_subida_fallida");
            throw;
        }

        return subidos;
    }

    private SustitucionConsolidado Sustituir(
        ProcedureInstance instance, string tipo, string filename, StoredFile stored, Guid? userId, DateTimeOffset now,
        IReadOnlySet<Guid> protegidos)
    {
        var retirados = ConsolidadoReemplazoSeguro.RetirarFilas(
            instance, repo, ConsolidadoReemplazoSeguro.Previos(instance, tipo), protegidos);
        var attachment = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = instance.TenantId,
            ProcedureInstanceId = instance.Id,
            Tipo = tipo,
            Filename = filename,
            Mimetype = "application/pdf",
            SizeBytes = stored.SizeBytes,
            Sha256 = stored.Sha256,
            StoragePath = stored.StoragePath,
            Source = "user",
            UploadedAt = now,
            UploadedBy = userId,
        };
        instance.Attachments.Add(attachment);
        // PK store-generated con Id ya seteado: Added explícito para forzar INSERT (mismo patrón que
        // UploadAttachmentHandler / GenerarConsolidadoHandler).
        repo.Add(attachment);
        return new SustitucionConsolidado(stored, attachment, retirados);
    }
}
