using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Cuál de los dos PDF del expediente se pide (decisión D2 de la épica #12760: ambos).</summary>
public enum ConsolidadoEntregaTipo
{
    /// <summary>Consolidado del wizard (adjunto tipo <c>consolidado</c>).</summary>
    Wizard,

    /// <summary>Consolidado maestro del OT (adjunto tipo <c>consolidado_maestro</c>).</summary>
    Maestro,
}

/// <summary>Valores de <see cref="GenerarConsolidadoResult.Modo"/> que emite la ruta de entrega (HU #12785).</summary>
public static class ConsolidadoEntregaModos
{
    /// <summary>La bandera estaba arriba: se sirvió el PDF cacheado sin escribir en storage (AC2).</summary>
    public const string Vigente = "vigente";

    /// <summary>La bandera estaba abajo o no había PDF: se reconstruyó (AC1/AC6).</summary>
    public const string Regenerado = "regenerado";

    /// <summary>Trámite en estado final: PDF coherente temporalmente o recién regenerado (HU #14494 / AC3 residual).</summary>
    public const string DefinitivoEstadoFinal = Flit.Queries.Domain.Documentos.ConsolidadoVigencia.ModoDefinitivoEstadoFinal;

    /// <summary>Trámite migrado de V1 en estado final: foto de solo lectura (AC5).</summary>
    public const string MigradoSoloLectura = Flit.Queries.Domain.Documentos.ConsolidadoVigencia.ModoMigradoSoloLectura;

    /// <summary>PDF cargado a mano por el SuperAdmin (<c>Source="user"</c>): prevalece siempre (AC4).</summary>
    public const string CargadoPorUsuario = Flit.Queries.Domain.Documentos.ConsolidadoVigencia.ModoCargadoPorUsuario;

    /// <summary>
    /// El llamador pidió el adjunto tal cual, sin comprobar vigencia (p. ej. la vista read-only del OT
    /// tras la radicación ante Quipux, decisión PO 2026-09-23 / HU #12787 AC2).
    /// </summary>
    public const string SoloLectura = "solo_lectura";

    /// <summary>
    /// HU #12787 (AC2) — el maestro ya se radicó ante Quipux: se sirve EL adjunto radicado tal cual y no
    /// se regenera nunca, ni con <c>force</c> ni con <c>soloLectura=false</c>. Valor aditivo del enum
    /// <c>ConsolidadoEntregaResponse.modo</c>.
    /// </summary>
    public const string RadicadoFijo = "radicado_fijo";

    /// <summary>
    /// Adjunto del tipo pedido: el más reciente por <c>UploadedAt</c> (el reemplazo borra el previo,
    /// pero una doble carga no puede decidir qué se entrega).
    /// </summary>
    internal static ProcedureInstanceAttachment? Existente(ProcedureInstance instance, string tipoAdjunto) =>
        instance.Attachments
            .Where(a => string.Equals(a.Tipo, tipoAdjunto, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.UploadedAt)
            .FirstOrDefault();

    /// <summary>¿El vigente del tipo lo cargó el admin a mano (<c>Source="user"</c>)? (Bug #15315).</summary>
    internal static bool CargadoAMano(ProcedureInstance instance, string tipoAdjunto) =>
        string.Equals(Existente(instance, tipoAdjunto)?.Source, "user", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Petición a la ruta de entrega del consolidado (HU #12785).</summary>
/// <param name="Force">
/// Reconstruye saltando la caché de vigencia cuando el llamador lo pide explícitamente. No aplica sobre un PDF
/// <c>Source="user"</c> ni en modo <paramref name="SoloLectura"/>; en estado final el cliente no usa
/// <c>force</c> (p. ej. GET de entrega lo rechaza), pero el handler puede aplicar regeneración JIT por
/// obsolescencia temporal (<c>forceEfectivo</c>, HU #14494) salvo excepciones (migrado, maestro Quipux radicado).
/// </param>
/// <param name="SoloLectura">
/// Devuelve el adjunto existente tal cual, sin mirar la bandera y sin escribir nada. Es la vía de la
/// vista read-only del OT: el maestro radicado ante Quipux se sirve sin regenerarlo.
/// </param>
/// <param name="NoRegenerar">
/// Bug #14912 — lectura estricta también en estado final: nunca regenera (ni JIT por obsolescencia) ni escribe;
/// sirve el adjunto vigente tal cual o <c>consolidado_no_generado</c>. Lo fuerza la ruta de trámites al maestro
/// pedido por quien no es SuperAdmin.
/// </param>
/// <param name="MatrizPrecedencia">Orden resuelto de la matriz del OT (solo maestro; ver <see cref="GenerarConsolidadoMaestroHandler"/>).</param>
public sealed record EntregarConsolidadoRequest(
    Guid Id,
    Guid TenantId,
    ConsolidadoEntregaTipo Tipo,
    Guid? UserId = null,
    bool Force = false,
    bool SoloLectura = false,
    IReadOnlyList<string>? MatrizPrecedencia = null,
    bool NoRegenerar = false);

/// <summary>
/// HU #12785 — ruta ÚNICA de obtención del consolidado (wizard o maestro): reconstruye SOLO si el PDF
/// está desactualizado, para que ningún consumidor (gestor, OT, SuperAdmin) descargue un PDF que no
/// refleja el expediente. No duplica la generación: delega en <see cref="GenerarConsolidadoHandler"/> y
/// <see cref="GenerarConsolidadoMaestroHandler"/>, que ya respetan la bandera de vigencia; aquí solo se
/// añaden las excepciones que la entrega debe garantizar ANTES de delegar:
/// <list type="number">
///   <item>Estado final (aprobado/anulado/revocado): excepciones (migrado, Quipux, <c>Source=user</c>)
///   primero; si el PDF es obsoleto frente al último cambio relevante se regenera JIT (HU #14494);
///   si es fresco se sirve sin regenerar (AC3 residual). Migrado V1 ⇒ modo <c>migrado_solo_lectura</c> (AC5).</item>
///   <item><c>Source="user"</c>: el PDF del SuperAdmin prevalece incluso con <c>force</c> (AC4).</item>
///   <item><c>SoloLectura</c>: el adjunto tal cual, sin comprobar vigencia.</item>
/// </list>
/// Errores: <c>not_found</c>, <c>consolidado_no_generado</c> (final/solo lectura sin PDF),
/// <c>migrado_solo_lectura</c> (migrado final sin PDF) y los que devuelvan los generadores.
/// <para>HU #12798 (AC4) — si la reconstrucción falla y hay un PDF anterior, se entrega ESE PDF con el
/// aviso en <see cref="GenerarConsolidadoResult.AvisosCascada"/> (<c>"consolidado: causa"</c>),
/// <c>Regenerado=false</c> y <c>Modo=null</c> (el enum de <c>modo</c> del contrato no tiene un valor para
/// este caso y no se amplía aquí); el fallo queda en la bitácora del trámite
/// (<see cref="ConsolidadoFalloBitacora"/>). Sin anterior, el error viaja como antes.</para>
/// </summary>
/// <remarks>Uso de ejemplo: <c>await handler.HandleAsync(new(id, tenantId, ConsolidadoEntregaTipo.Maestro), ct)</c>.</remarks>
/// <remarks>
/// <para><b>Solo rutas de gestor/SuperAdmin y OT.</b> Este handler REGENERA: no debe cablearse en rutas
/// <c>/network</c> (cabeza de red leyendo trámites de hijas), que son de lectura. Lo vigila
/// <c>ConsolidadoEntregaArchitectureTests</c> (Flit.Admin.Tests).</para>
/// <para>HU #12787 (AC2) — con <c>Tipo=Maestro</c> y el trámite radicado ante Quipux
/// (<see cref="IMaestroRadicadoLookup"/>) se sirve el adjunto radicado (<c>modo=radicado_fijo</c>) y no
/// se regenera nunca. HU #12797 — ante un conflicto de concurrencia con la regeneración anticipada se
/// relee el trámite y se sirve el adjunto VIGENTE, no el capturado (que el otro camino ya borró).</para>
/// </remarks>
public sealed class EntregarConsolidadoHandler(
    IProcedureInstanceRepository repo,
    GenerarConsolidadoHandler wizardHandler,
    GenerarConsolidadoMaestroHandler maestroHandler,
    ConsolidadoFalloBitacora? bitacora = null,
    IMaestroRadicadoLookup? maestroRadicado = null)
{
    public const string ConsolidadoNoGenerado = "consolidado_no_generado";

    private readonly ConsolidadoFalloBitacora _bitacora = bitacora ?? new ConsolidadoFalloBitacora();

    private readonly IMaestroRadicadoLookup _maestroRadicado = maestroRadicado ?? NullMaestroRadicadoLookup.Instance;

    public async Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        EntregarConsolidadoRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var instance = await repo.GetByIdWithAttachmentsAsync(request.Id, request.TenantId, ct).ConfigureAwait(false);
        if (instance is null)
            return (null, "not_found");

        var (result, error) = await EntregarAsync(instance, request, ct).ConfigureAwait(false);

        // HU #14736 — el nombre que ve el cliente se calcula al entregar con la placa ACTUAL (solo si lo generó
        // FLIT); no cambia el binario ni la base. Cubre todas las salidas (vigente, regenerado, radicado fijo…).
        return result is null
            ? (null, error)
            : (result with { Document = NombreDocumentoEntrega.ParaDocumento(result.Document, instance) }, error);
    }

    private async Task<(GenerarConsolidadoResult? Result, string? Error)> EntregarAsync(
        ProcedureInstance instance,
        EntregarConsolidadoRequest request,
        CancellationToken ct)
    {
        var esMaestro = request.Tipo == ConsolidadoEntregaTipo.Maestro;
        var tipoAdjunto = esMaestro ? "consolidado_maestro" : "consolidado";
        var existente = ConsolidadoEntregaModos.Existente(instance, tipoAdjunto);
        var esFinal = TramiteEstado.EsFinal(instance.Status);

        // HU #12787 (AC2) — el maestro radicado ante Quipux es el documento de la secretaría.
        var radicadoId = esMaestro
            ? await _maestroRadicado.AttachmentRadicadoAsync(request.TenantId, request.Id, ct).ConfigureAwait(false)
            : null;

        if (esFinal)
        {
            var entregaFinal = await EntregarEstadoFinalAsync(
                instance, request, existente, radicadoId, tipoAdjunto, ct).ConfigureAwait(false);
            if (entregaFinal is not null)
                return entregaFinal.Value;
        }

        // HU #12787 (AC2) — radicado ⇒ fijo: ni `force` ni `soloLectura=false` lo regeneran. Si el adjunto
        // radicado ya no existe (datos rotos), comportamiento de solo lectura; nunca se regenera.
        var fijo = MaestroRadicadoFijo.Resolver(instance, radicadoId);
        if (fijo.Aplica)
            return fijo.Error is null ? (fijo.Result, null) : (null, fijo.Error);

        if (request.SoloLectura)
        {
            return existente is null
                ? (null, ConsolidadoNoGenerado)
                : (Servir(existente, ConsolidadoEntregaModos.SoloLectura, definitivo: false), null);
        }

        // AC4 — el PDF cargado a mano por el SuperAdmin no se pisa, ni con `force`. Los dos generadores ya lo
        // protegen (HU #12158, Bug #15315); el corte se queda aquí para informar `modo=cargado_por_usuario`.
        if (existente is not null && string.Equals(existente.Source, "user", StringComparison.OrdinalIgnoreCase))
            return (Servir(existente, ConsolidadoEntregaModos.CargadoPorUsuario, definitivo: false), null);

        // AC1/AC2/AC6 — el generador decide con la bandera: arriba ⇒ caché sin tocar storage; abajo o
        // sin PDF ⇒ reconstruye y la sube.
        // HU #12798 — el fallo se registra en la bitácora y, con PDF anterior, se entrega ese (AC4).
        var salida = await _bitacora
            .GenerarConRespaldoAsync(
                request.TenantId, request.Id, tipoAdjunto, ConsolidadoFalloBitacora.Origenes.EntregaConsolidado,
                existente,
                c => request.Tipo == ConsolidadoEntregaTipo.Maestro
                    ? maestroHandler.HandleAsync(request.Id, request.TenantId, request.MatrizPrecedencia, request.Force, c)
                    : wizardHandler.HandleAsync(request.Id, request.TenantId, request.UserId, request.Force, c),
                // HU #12797 (F4) — carrera con la regeneración anticipada: el otro camino ya sustituyó (y
                // borró) el PDF capturado arriba. Se relee y se sirve el vigente real.
                (ex, c) => ConsolidadoVigenteTrasConflicto.ResolverAsync(repo, ex, request.Id, request.TenantId, tipoAdjunto, c),
                ct)
            .ConfigureAwait(false);
        var (result, error) = (salida.Result, salida.Error);

        if (error is not null || result is null)
            return (null, error ?? "consolidado_sin_resultado");

        if (salida.SirvioAnterior)
            return (result with { DefinitivoPorEstadoFinal = false, Modo = null }, null);

        return (result with
        {
            DefinitivoPorEstadoFinal = false,
            Modo = result.Regenerado ? ConsolidadoEntregaModos.Regenerado : ConsolidadoEntregaModos.Vigente,
        }, null);
    }

    private async Task<(GenerarConsolidadoResult? Result, string? Error)?> EntregarEstadoFinalAsync(
        ProcedureInstance instance,
        EntregarConsolidadoRequest request,
        ProcedureInstanceAttachment? existente,
        Guid? radicadoId,
        string tipoAdjunto,
        CancellationToken ct)
    {
        if (instance.IsMigrated)
        {
            if (existente is null)
                return (null, ConsolidadoEntregaModos.MigradoSoloLectura);

            return (Servir(existente, ConsolidadoEntregaModos.MigradoSoloLectura, definitivo: true), null);
        }

        var fijo = MaestroRadicadoFijo.Resolver(instance, radicadoId, definitivo: true);
        if (fijo.Aplica)
            return fijo.Error is null ? (fijo.Result, null) : (null, fijo.Error);

        if (existente is not null && string.Equals(existente.Source, "user", StringComparison.OrdinalIgnoreCase))
            return (Servir(existente, ConsolidadoEntregaModos.CargadoPorUsuario, definitivo: false), null);

        if (request.NoRegenerar)
        {
            return existente is null
                ? (null, ConsolidadoNoGenerado)
                : (Servir(existente, ConsolidadoEntregaModos.SoloLectura, definitivo: false), null);
        }

        var ultimoCambio = await repo
            .GetUltimoCambioEstadoCreatedAtAsync(instance.Id, instance.TenantId, ct)
            .ConfigureAwait(false);
        var tPdf = ConsolidadoCoherenciaTemporal.ResolverTpdf(instance, request.Tipo, existente);
        var tCambio = ConsolidadoCoherenciaTemporal.ResolverTCambioRelevante(
            ultimoCambio, instance.ExpedienteActualizadoEn);
        var banderaVigente = ConsolidadoCoherenciaTemporal.BanderaVigente(instance, request.Tipo);
        var obsoleto = ConsolidadoCoherenciaTemporal.EsObsoleto(tPdf, tCambio, banderaVigente);

        if (existente is null || obsoleto)
        {
            var forceEfectivo = existente is null || obsoleto;
            var salida = await _bitacora
                .GenerarConRespaldoAsync(
                    request.TenantId, request.Id, tipoAdjunto, ConsolidadoFalloBitacora.Origenes.EntregaConsolidado,
                    existente,
                    c => request.Tipo == ConsolidadoEntregaTipo.Maestro
                        ? maestroHandler.HandleAsync(
                            request.Id, request.TenantId, request.MatrizPrecedencia, request.Force || forceEfectivo, c)
                        : wizardHandler.HandleAsync(
                            request.Id, request.TenantId, request.UserId, request.Force || forceEfectivo, c),
                    (ex, c) => ConsolidadoVigenteTrasConflicto.ResolverAsync(
                        repo, ex, request.Id, request.TenantId, tipoAdjunto, c),
                    ct)
                .ConfigureAwait(false);

            var (result, error) = (salida.Result, salida.Error);
            if (error is not null || result is null)
                return (null, error ?? "consolidado_sin_resultado");

            if (salida.SirvioAnterior)
                return (result with { DefinitivoPorEstadoFinal = false, Modo = null }, null);

            return (result with
            {
                DefinitivoPorEstadoFinal = true,
                Modo = ConsolidadoEntregaModos.DefinitivoEstadoFinal,
            }, null);
        }

        return (Servir(existente, ConsolidadoEntregaModos.DefinitivoEstadoFinal, definitivo: true), null);
    }

    private static GenerarConsolidadoResult Servir(ProcedureInstanceAttachment adjunto, string modo, bool definitivo) =>
        new(
            new ConsolidadoDocumentDto(adjunto.Id, adjunto.Tipo, adjunto.Filename, adjunto.Sha256),
            Regenerado: false,
            DefinitivoPorEstadoFinal: definitivo,
            Modo: modo);
}
