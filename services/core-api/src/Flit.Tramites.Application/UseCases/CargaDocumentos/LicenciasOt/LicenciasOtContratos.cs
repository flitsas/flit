using System.Text.Json.Nodes;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <summary>Resultado de adjuntar una licencia por el camino individual: el adjunto creado o el código de error del handler.</summary>
public sealed record AdjuntoLicenciaResultado(Guid? AdjuntoId, string? Error);

/// <summary>
/// Épica #14676 (HU #15066) — puerto hacia lo que vive en Admin/Infraestructura y Tramites.Application no puede referenciar: la guarda
/// Quipux del organismo y el scope RLS del tenant cliente en el que se adjunta. La implementación NO añade reglas: llama a
/// <c>IQuipuxReadOnlyGuard</c> y a <see cref="AdjuntarLicenciaTransitoHandler"/> exactamente como lo hace
/// <c>POST /admin/ot/client-procedures/{id}/attachments</c>.
/// </summary>
public interface ICargaLicenciasOtPuerto
{
    /// <summary><c>true</c> si el organismo opera con Quipux (solo lectura): <c>QUIPUX_READONLY</c> en el endpoint individual.</summary>
    Task<bool> QuipuxSoloLecturaAsync(Guid otTenantId, CancellationToken ct = default);

    /// <summary>
    /// Adjunta la LT con <see cref="AdjuntarLicenciaTransitoHandler"/> sin cambiar su comportamiento, dentro del scope del tenant cliente
    /// del trámite. <paramref name="ocrPrecomputado"/> evita volver a pagar el OCR (un objeto vacío significa «sin lectura»: no se reintenta).
    /// </summary>
    Task<AdjuntoLicenciaResultado> AdjuntarAsync(
        Guid otTenantId, Guid instanceId, Guid clientTenantId, UploadAttachmentInput input, Guid? uploadedBy,
        JsonObject ocrPrecomputado, CancellationToken ct = default);
}

/// <summary>Reglas y textos del lote de licencias del OT.</summary>
public static class LicenciasOtReglas
{
    /// <summary>Tipo documental único del lote (el mismo de <see cref="AdjuntarLicenciaTransitoHandler.Tipo"/>).</summary>
    public const string Tipo = AdjuntarLicenciaTransitoHandler.Tipo;

    /// <summary>Mismo código y texto para todo lo que no entra al lote (no visible, fuera de alcance, estado no elegible): sin pistas.</summary>
    public const string NoDisponibleCodigo = CargaDocumentosNoDisponible.NoEncontrado;

    public const string NoDisponibleMotivo = CargaDocumentosNoDisponible.MotivoNoEncontrado;

    /// <summary>Solo se adjunta la LT con el trámite Entregado o Aprobado (misma regla de <see cref="AdjuntarLicenciaTransitoHandler"/>).</summary>
    public static bool EstadoElegible(string? estado) =>
        string.Equals(estado, TramiteEstado.Entregado, StringComparison.OrdinalIgnoreCase)
        || string.Equals(estado, TramiteEstado.Aprobado, StringComparison.OrdinalIgnoreCase);

    public const string MensajeQuipux = "Tu organismo radica con Quipux: aquí no se cargan licencias.";
    public const string MensajeSoloPdf = "La licencia debe ser un archivo PDF.";
    public const string MensajeUnaPorTramite = "Solo puedes marcar una licencia por trámite.";

    public const string OrigenOt = "ot";
    public const string OrigenCompania = "compania";
    public const string OrigenExterno = "externo";

    /// <summary>Quién cargó la licencia vigente: el OT, la compañía o un proveedor externo (FLITO). Todas son reemplazables.</summary>
    public static string OrigenDe(string source, string? provider) =>
        !string.IsNullOrWhiteSpace(provider) ? OrigenExterno
        : string.Equals(source, "ot", StringComparison.OrdinalIgnoreCase) ? OrigenOt
        : OrigenCompania;

    public static string? Texto(string? motivo) => motivo switch
    {
        null => null,
        CargaDocumentosMotivos.SinTramite => "No supimos de qué trámite es. Elígelo en la lista y márcala.",
        CargaDocumentosMotivos.EstadoInvalido => "El trámite ya no está Entregado ni Aprobado: no admite licencia.",
        CargaDocumentosMotivos.QuipuxSoloLectura => MensajeQuipux,
        CargaDocumentosMotivos.Repetida => "Subiste dos archivos para este trámite. Marca el que sirve.",
        CargaDocumentosMotivos.NoEsLicencia => "El documento NO parece una Licencia de Tránsito. Márcalo solo si está bien.",
        CargaDocumentosMotivos.OtroVehiculo => "Revisa que sea la licencia de este trámite. Márcala solo si está bien.",
        CargaDocumentosMotivos.YaCargado => "Este trámite ya tiene una licencia. Márcala para reemplazarla.",
        CargaDocumentosMotivos.TramiteNoDisponible => "El trámite ya no está disponible.",
        CargaDocumentosRevisionRegla.AnalisisPendiente => "Este documento todavía se está analizando.",
        _ => Resultado.CargaDocumentosResultadoTextos.Motivo(motivo),
    };
}

// ── Contrato de la revisión (GET/PATCH .../revision) ─────────────────────────────────────────────────────────────────────

/// <summary>Licencia vigente del trámite: la que se reemplazaría. Siempre reemplazable (aunque la haya cargado FLITO o la compañía).</summary>
public sealed record LicenciaVigenteDto(string NombreArchivo, string Origen, bool Reemplazable);

public sealed record CotejoCampoDto(string? Esperado, string? Leido, bool? Coincide);

/// <summary>Cotejo del documento contra el trámite: «¿parece LT?» (<c>es_valido</c> del OCR) y placa/VIN esperados vs leídos.</summary>
public sealed record CotejoLicenciaDto(bool? ParecerLicencia, CotejoCampoDto Placa, CotejoCampoDto Vin);

/// <summary>El trámite del archivo ya tiene una licencia.</summary>
public sealed record ConflictoLicenciaDto(string Tipo, string NombreArchivoVigente, string Origen, bool Reemplazable);

/// <param name="AsignadoPor"><c>nombre_id</c>, <c>nombre_placa</c>, <c>nombre_vin</c>, <c>ocr_placa</c>, <c>ocr_vin</c>, <c>fila</c>, <c>manual</c> o <c>ninguno</c>.</param>
/// <param name="Marcable"><c>false</c> = la casilla va deshabilitada (con <paramref name="MotivoCodigo"/> explicando por qué).</param>
/// <param name="Reemplazar"><c>true</c> si está marcado y el trámite ya tenía licencia: la carga la reemplaza.</param>
public sealed record ItemLicenciaDto(
    Guid ArchivoId,
    string Nombre,
    long TamanoBytes,
    Guid? InstanceId,
    string AsignadoPor,
    bool Marcado,
    bool Marcable,
    bool Reemplazar,
    string? MotivoCodigo,
    string? Motivo,
    bool EsError,
    CotejoLicenciaDto? Cotejo,
    ConflictoLicenciaDto? Conflicto,
    OcrRevisionDto Ocr,
    bool PuedeElegirTramite);

public sealed record TramiteLicenciaRevisionDto(
    Guid InstanceId,
    string Id,
    string? Placa,
    string? Vin,
    string? Estado,
    LicenciaVigenteDto? LicenciaVigente,
    IReadOnlyList<ItemLicenciaDto> Archivos);

public sealed record ResumenLicenciasDto(
    int ArchivosTotal, int Marcados, int Desmarcados, int SinAsignar, int ConError, int YaTienen, int Repetidas, int Reemplazos,
    int TramitesSinLicencia);

/// <summary>Contrato de <c>GET .../lotes/{id}/revision</c>. Los trámites sin archivo se listan igual (<c>archivos</c> vacío).</summary>
public sealed record RevisionLicenciasLoteDto(
    Guid Id,
    string Estado,
    string Tipo,
    bool OcrHabilitado,
    ResumenLicenciasDto Resumen,
    IReadOnlyList<TramiteLicenciaRevisionDto> Tramites,
    IReadOnlyList<ItemLicenciaDto> SinAsignar);

public sealed record DecisionesLicenciasGuardadasDto(IReadOnlyList<ItemLicenciaDto> Actualizados, ResumenLicenciasDto Resumen);

/// <summary>Decisión de un archivo; un campo ausente no cambia lo que ya había. Marcar un «ya tiene una» implica reemplazarla.</summary>
public sealed record DecisionLicenciaEntrada(Guid ArchivoId, bool? Incluir, Guid? InstanceId, bool? Reemplazar);

// ── Contrato del resultado (GET .../lotes/{id}/resultado) ────────────────────────────────────────────────────────────────

/// <param name="Estado"><c>cargado</c> o <c>no_cargado</c> (con <paramref name="MotivoCodigo"/>).</param>
public sealed record ArchivoResultadoLicenciaDto(
    Guid ArchivoId, string Nombre, Guid? InstanceId, string? TramiteId, string? Placa, string Estado,
    string? MotivoCodigo, string? Motivo, bool Reemplazado);

public sealed record TramiteResultadoLicenciaDto(
    Guid InstanceId, string TramiteId, string? Placa, string Resultado, IReadOnlyList<ArchivoResultadoLicenciaDto> Archivos);

public sealed record ResumenResultadoLicenciasDto(int Cargados, int NoCargados, int Reemplazados, int Tramites);

public sealed record ResultadoLicenciasLoteDto(
    Guid LoteId, string Estado, DateTimeOffset? TerminadoEn, DateTimeOffset? ExpiraEn, ResumenResultadoLicenciasDto Resumen,
    IReadOnlyList<TramiteResultadoLicenciaDto> PorTramite, IReadOnlyList<ArchivoResultadoLicenciaDto> PorArchivo);
