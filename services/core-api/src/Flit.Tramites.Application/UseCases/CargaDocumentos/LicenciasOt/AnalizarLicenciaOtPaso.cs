using System.Text.Json.Nodes;
using Flit.Tramites.Application.Ocr;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — análisis de UN archivo de un lote de licencias del OT (lo llama
/// <see cref="AnalizarArchivoCargaDocumentosHandler"/> cuando el lote es <c>licencias_ot</c>; el worker y el reclamo son los mismos).
/// <list type="number">
///   <item><b>Asignación por nombre</b> (ID, placa o VIN del trámite, solo contra los trámites del lote) o por la fila a la que se subió.</item>
///   <item><b>OCR</b> con EL MISMO análisis de la LT individual (<see cref="AdjuntarLicenciaTransitoHandler.TipoOcr"/>, sin modificarlo),
///   respetando el interruptor global del lote (<c>ocr_applied</c>). Nunca bloquea: fallo, timeout o archivo muy pesado ⇒
///   <c>no_disponible</c> con «OCR no disponible» y el archivo sigue (sin asignar si el nombre no lo ubicó).</item>
///   <item><b>Asignación por OCR</b> si el nombre no ubicó el archivo: placa leída, luego VIN leído, contra los trámites del lote.</item>
///   <item><b>Veredicto</b>: «no parece licencia» (<c>no_es_licencia</c>) y «otro vehículo» (<c>otro_vehiculo</c>) dejan el archivo
///   desmarcado; el resto, marcado por defecto. En <c>ocr_data</c> se guarda el JSON COMPLETO del OCR
///   (puede traer propietario y documento: PII alta) más el veredicto <c>_veredicto</c> (con <c>lt</c>: placa y VIN leídos y si parece LT),
///   porque el adjuntado necesita el OCR ya calculado. Al quedar el archivo en estado terminal en la confirmación, el repositorio deja
///   solo <c>_veredicto</c>; la purga anula el resto. Nunca va a registros ni a la auditoría.</item>
/// </list>
/// No adjunta nada ni cambia ningún trámite.
/// </summary>
public sealed class AnalizarLicenciaOtPaso(
    ICargaDocumentosLoteRepository lotes,
    AnalyzeDocumentHandler? analizador = null,
    IIaConsumoAmbito? consumo = null)
{
    /// <summary>Presupuesto del OCR de un archivo cuando el worker no lo informa.</summary>
    public static readonly TimeSpan PresupuestoPorDefecto = TimeSpan.FromSeconds(100);

    public async Task<ResultadoAnalisisArchivo> AnalizarAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, ReadOnlyMemory<byte> contenido, TimeSpan? presupuesto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lote);
        ArgumentNullException.ThrowIfNull(archivo);

        var congelados = await lotes.ObtenerTramitesAsync(lote.Id, lote.TenantId, ct).ConfigureAwait(false);
        var tramites = congelados
            .Select(t => new TramiteAsignable(t.ProcedureInstanceId, t.TramiteCode, t.Plate, t.Vin))
            .ToList();

        // 1) Fila a la que se subió, o nombre del archivo.
        var asignacion = archivo.TargetInstanceId is { } fila && tramites.Any(t => t.InstanceId == fila)
            ? new AsignacionArchivo(fila, CargaDocumentosAsignacion.Fila)
            : LicenciasOtAsignador.PorNombre(archivo.OriginalName, tramites);

        // 2) OCR (mismo prompt y servicio de la LT individual).
        var lectura = await LeerAsync(lote, archivo, contenido, tramites, asignacion.InstanceId, presupuesto, ct).ConfigureAwait(false);

        // 3) Si el nombre no la ubicó, el OCR propone el trámite.
        if (asignacion.InstanceId is null && lectura.Data is not null)
        {
            asignacion = LicenciasOtAsignador.PorOcr(
                lectura.Cotejo?.PlacaLeida, lectura.Cotejo?.VinLeido, tramites);
        }

        // 4) Veredicto contra el trámite asignado.
        var asignable = asignacion.InstanceId is { } id ? tramites.FirstOrDefault(t => t.InstanceId == id) : null;
        var cotejo = lectura.Data is null
            ? null
            : LicenciasOtAsignador.Cotejar(lectura.Cotejo?.Parece, lectura.Cotejo?.PlacaLeida, lectura.Cotejo?.VinLeido, asignable?.Placa, asignable?.Vin);

        string? motivo;
        VeredictoOcrArchivo? veredicto = null;
        if (cotejo is { Parece: false })
        {
            veredicto = new VeredictoOcrArchivo(
                VeredictoOcrEstado.Rejected, "tipo_invalido", CargaDocumentosMotivos.NoEsLicencia,
                LicenciasOtReglas.Texto(CargaDocumentosMotivos.NoEsLicencia), Desmarcar: true);
            motivo = CargaDocumentosMotivos.NoEsLicencia;
        }
        else if (cotejo is { OtroVehiculo: true })
        {
            veredicto = new VeredictoOcrArchivo(
                VeredictoOcrEstado.Rejected, null, CargaDocumentosMotivos.OtroVehiculo,
                LicenciasOtReglas.Texto(CargaDocumentosMotivos.OtroVehiculo), Desmarcar: true);
            motivo = CargaDocumentosMotivos.OtroVehiculo;
        }
        else
        {
            if (lectura.Data is not null)
                veredicto = new VeredictoOcrArchivo(VeredictoOcrEstado.Verified, null, VeredictoOcrCodigo.Ok);
            motivo = null;
        }

        if (asignacion.InstanceId is null)
            motivo = CargaDocumentosMotivos.SinTramite;

        string? ocrJson = null;
        if (lectura.Data is { } data && veredicto is not null)
        {
            var v = veredicto.ToJson();
            v[LicenciasOtRevisionRegla.PropiedadLectura] = new JsonObject
            {
                ["parece"] = cotejo?.Parece,
                ["placaLeida"] = cotejo?.PlacaLeida,
                ["vinLeido"] = cotejo?.VinLeido,
            };
            data[VeredictoOcrArchivo.Propiedad] = v;
            ocrJson = data.ToJsonString();
        }

        return new ResultadoAnalisisArchivo(
            asignacion.InstanceId,
            LicenciasOtReglas.Tipo,
            null,
            motivo,
            lectura.Estado,
            veredicto is null ? null : veredicto.Status == VeredictoOcrEstado.Verified,
            ocrJson,
            lectura.Data is null ? lectura.Mensaje : veredicto?.Codigo,
            asignacion.Fuente);
    }

    private sealed record Lectura(string Estado, string? Mensaje, JsonObject? Data, CotejoLicencia? Cotejo);

    private async Task<Lectura> LeerAsync(
        CargaDocumentosBatch lote, CargaDocumentosFile archivo, ReadOnlyMemory<byte> contenido,
        IReadOnlyList<TramiteAsignable> tramites, Guid? asignado, TimeSpan? presupuesto, CancellationToken ct)
    {
        // Interruptor global apagado al crear el lote: ningún archivo sale al proveedor; se asigna solo por nombre.
        if (!lote.OcrApplied)
            return new Lectura(CargaDocumentosOcrEstado.OmitidoInterruptor, VeredictoOcrCodigo.OcrApagado, null, null);
        if (analizador is null)
            return NoDisponible(VeredictoOcrCodigo.AnalisisFallido);
        if (contenido.Length > AnalyzeDocumentHandler.MaxFileBytes)
            return NoDisponible(VeredictoOcrCodigo.ExcedeTamano);

        var tramite = asignado is { } id ? tramites.FirstOrDefault(t => t.InstanceId == id) : null;
        using var propio = CancellationTokenSource.CreateLinkedTokenSource(ct);
        propio.CancelAfter(presupuesto is { } p && p > TimeSpan.Zero ? p : PresupuestoPorDefecto);
        try
        {
            // ADR-0090: el consumo de IA queda como en la LT individual (ocr_licencia_transito).
            using var ambito = consumo?.Abrir(
                IaProcesosTramites.OcrLicenciaTransito, tramite?.Placa,
                tramite is null ? null : IaProcesosTramites.EntidadTramite, tramite?.InstanceId.ToString());
            var (resultado, falla) = await analizador.HandleAsync(AdjuntarLicenciaTransitoHandler.TipoOcr, contenido, propio.Token)
                .ConfigureAwait(false);
            if (falla is not null || resultado?.Data is not { } data)
                return NoDisponible(VeredictoOcrCodigo.AnalisisFallido);

            // El recorte de páginas es del trámite individual; aquí no se guarda ni se usa.
            data.Remove("_paginas_extraidas");
            data.Remove("_paginas_originales");
            return new Lectura(CargaDocumentosOcrEstado.Ok, null, data, LicenciasOtAsignador.Cotejar(data, null, null));
        }
        catch (OperationCanceledException) when (propio.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return NoDisponible(VeredictoOcrCodigo.AnalisisFallido);
        }
#pragma warning disable CA1031 // Un fallo del proveedor nunca frena el lote.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return NoDisponible(VeredictoOcrCodigo.AnalisisFallido);
        }
    }

    private static Lectura NoDisponible(string codigo) => new(CargaDocumentosOcrEstado.NoDisponible, codigo, null, null);
}
