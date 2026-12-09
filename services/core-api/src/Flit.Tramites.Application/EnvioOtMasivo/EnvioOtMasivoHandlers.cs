using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.EnvioOtMasivo;

public sealed record EnvioOtMasivoResumen(
    int Listo, int YaEntregado, int NoAsignado, int FirmaPendiente, int NoEncontrado, int RadicadoNoCoincide);

public sealed record EnvioOtMasivoVistaPrevia(
    EnvioOtMasivoLoteParseado Lote, EnvioOtMasivoResumen Resumen, IReadOnlyList<EnvioOtMasivoItemEvaluado> Items,
    IReadOnlyDictionary<Guid, string> Companias);

/// <summary>Resuelve el nombre de compañía de los ítems (columna «Compañía», solo Super Admin; null para usuarios de compañía).</summary>
internal static class EnvioOtMasivoCompanias
{
    public static async Task<IReadOnlyDictionary<Guid, string>> ResolverAsync(
        IProcedureInstanceRepository repo, bool esSuperAdmin, IEnumerable<Guid?> tenantIds, CancellationToken ct)
    {
        if (!esSuperAdmin)
            return new Dictionary<Guid, string>();
        var ids = tenantIds.Where(t => t.HasValue).Select(t => t!.Value).Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await repo.GetTenantNamesAsync(ids, ct).ConfigureAwait(false) ?? new Dictionary<Guid, string>();
    }
}

/// <summary>Vista previa (HU #14910 AC1): solo lectura, sin RUNT ni correos ni escrituras.</summary>
public sealed class EnvioOtMasivoVistaPreviaHandler(EnvioOtMasivoEvaluador evaluador, IProcedureInstanceRepository instances)
{
    public async Task<EnvioOtMasivoVistaPrevia> HandleAsync(
        EnvioOtMasivoAlcance alcance, EnvioOtMasivoLoteParseado lote, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lote);
        var items = await evaluador.EvaluarAsync(alcance, lote.Lineas, ct).ConfigureAwait(false);
        var companias = await EnvioOtMasivoCompanias.ResolverAsync(
            instances, alcance.EsSuperAdmin, items.Select(i => i.TenantId), ct).ConfigureAwait(false);
        int N(string v) => items.Count(i => i.Veredicto == v);
        var resumen = new EnvioOtMasivoResumen(
            N(EnvioOtMasivoVeredicto.Listo), N(EnvioOtMasivoVeredicto.YaEntregado), N(EnvioOtMasivoVeredicto.NoAsignado),
            N(EnvioOtMasivoVeredicto.FirmaPendiente), N(EnvioOtMasivoVeredicto.NoEncontrado),
            N(EnvioOtMasivoVeredicto.RadicadoNoCoincide));
        return new EnvioOtMasivoVistaPrevia(lote, resumen, items, companias);
    }
}

public enum EnvioOtMasivoCreacion { Creado, Existente, ClaveEnUso }

public sealed record EnvioOtMasivoLoteCreado(
    EnvioOtMasivoCreacion Creacion, Guid BatchId, string Clave, int Total, int Listos, int Omitidos, string Estado)
{
    public const string ClaveEnUsoCodigo = "clave_en_uso";

    public static EnvioOtMasivoLoteCreado Conflicto(string clave) => new(EnvioOtMasivoCreacion.ClaveEnUso, Guid.Empty, clave, 0, 0, 0, string.Empty);
}

/// <summary>
/// Crea el lote (HU #14910 AC2/AC6): re-evalúa los veredictos en el servidor (no confía en la vista previa), deja
/// <c>pendiente</c> solo los <c>listo</c> y guarda el resto como <c>omitido</c> con su veredicto. La clave (LT-NNNN) es
/// GLOBAL: reenviar la de un lote dentro del alcance de quien llama devuelve ese lote (idempotencia); la de un lote fuera
/// de su alcance es <c>clave_en_uso</c> (409) sin revelar nada de él.
/// </summary>
public sealed class EnvioOtMasivoCrearLoteHandler(
    EnvioOtMasivoEvaluador evaluador, IEnvioOtMasivoRepository repo, TimeProvider clock)
{
    public async Task<EnvioOtMasivoLoteCreado> HandleAsync(
        EnvioOtMasivoAlcance alcance, Guid userId, EnvioOtMasivoLoteParseado parseado, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alcance);
        ArgumentNullException.ThrowIfNull(parseado);

        var existente = await repo.GetByClaveAsync(parseado.Clave, ct).ConfigureAwait(false);
        if (existente is not null)
            return Existente(alcance, existente);

        var evaluados = await evaluador.EvaluarAsync(alcance, parseado.Lineas, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var loteId = Guid.CreateVersion7();
        var listos = evaluados.Count(e => e.Veredicto == EnvioOtMasivoVeredicto.Listo);

        var lote = new EnvioOtMasivoLote
        {
            Id = loteId,
            TenantId = alcance.LoteTenantId,
            Origen = alcance.Origen,
            ScopeTenantId = alcance.ScopeTenantId,
            Clave = parseado.Clave,
            Destino = parseado.Destino,
            Total = evaluados.Count,
            Listos = listos,
            CreatedBy = userId,
            CreatedAt = now,
            LastProgressAt = now,
            // Sin nada que aplicar el lote nace terminado: no hay cola que esperar.
            Estado = listos == 0 ? EnvioOtMasivoEstado.Terminado : EnvioOtMasivoEstado.EnCola,
            FinishedAt = listos == 0 ? now : null,
        };
        foreach (var e in evaluados)
        {
            var listo = e.Veredicto == EnvioOtMasivoVeredicto.Listo;
            lote.Items.Add(new EnvioOtMasivoItem
            {
                Id = Guid.CreateVersion7(),
                LoteId = loteId,
                // Cada ítem guarda la compañía de SU trámite (el worker aplica con ese tenant). Un ítem no resuelto dentro del
                // alcance (no_encontrado) no guarda ninguna: no se persiste la compañía ajena.
                TenantId = e.TenantId,
                Linea = e.Linea,
                ProcedureInstanceId = e.ProcedureInstanceId,
                Radicado = e.Radicado,
                Resultado = listo ? EnvioOtMasivoResultado.Pendiente : EnvioOtMasivoResultado.Omitido,
                Codigo = listo ? null : e.Veredicto,
                Detalle = listo ? null : e.Detalle,
                ProcesadoEn = listo ? null : now,
                CreatedAt = now,
            });
        }

        if (await repo.TryAddAsync(lote, ct).ConfigureAwait(false))
            return Resumen(EnvioOtMasivoCreacion.Creado, lote);

        // Carrera: otra petición creó la misma clave entre la consulta y el guardado.
        var ganador = await repo.GetByClaveAsync(parseado.Clave, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("El lote duplicado no se pudo recuperar.");
        return Existente(alcance, ganador);
    }

    private static EnvioOtMasivoLoteCreado Existente(EnvioOtMasivoAlcance alcance, EnvioOtMasivoLote l) =>
        EnvioOtMasivoAcceso.EnAlcance(alcance, l)
            ? Resumen(EnvioOtMasivoCreacion.Existente, l)
            : EnvioOtMasivoLoteCreado.Conflicto(l.Clave);

    private static EnvioOtMasivoLoteCreado Resumen(EnvioOtMasivoCreacion c, EnvioOtMasivoLote l) =>
        new(c, l.Id, l.Clave, l.Total, l.Listos, l.Total - l.Listos, l.Estado);
}

internal static class EnvioOtMasivoAcceso
{
    /// <summary>Super Admin: cualquier lote. Usuario de compañía: solo los de su compañía.</summary>
    public static bool EnAlcance(EnvioOtMasivoAlcance alcance, EnvioOtMasivoLote l) =>
        alcance.EsSuperAdmin || (l.TenantId is not null && l.TenantId == alcance.TenantId);
}

public sealed record EnvioOtMasivoEstadoLote(
    Guid BatchId, string Clave, string Estado, int Total, int Pendientes, int Entregados, int EntregadosConAdvertencia,
    int Fallidos, int Omitidos, Guid CreadoPor, DateTimeOffset CreadoEn, DateTimeOffset? TerminadoEn);

/// <summary><see cref="TenantId"/> y <see cref="Compania"/> solo para el Super Admin (null para usuarios de compañía).</summary>
public sealed record EnvioOtMasivoItemDto(
    int Linea, Guid ProcedureInstanceId, string Radicado, string Resultado, string? Codigo, string? Detalle,
    DateTimeOffset? ProcesadoEn, Guid? TenantId = null, string? Compania = null);

public sealed record EnvioOtMasivoItemsPagina(IReadOnlyList<EnvioOtMasivoItemDto> Items, int TotalCount, int Page, int PageSize);

/// <summary>Consultas del lote (HU #14910 AC3). Un lote de otro tenant es <c>null</c> (⇒ 404).</summary>
public sealed class EnvioOtMasivoConsultaHandler(IEnvioOtMasivoRepository repo, IProcedureInstanceRepository instances)
{
    public const int PageSizeMax = 500;

    /// <param name="tenantId">null = Super Admin (cualquier lote); si no, solo los de esa compañía.</param>
    public async Task<EnvioOtMasivoEstadoLote?> GetAsync(Guid? tenantId, Guid batchId, CancellationToken ct = default)
    {
        var lote = await repo.GetAsync(tenantId, batchId, ct).ConfigureAwait(false);
        if (lote is null)
            return null;
        var c = await repo.CountByResultadoAsync(lote.Id, ct).ConfigureAwait(false);
        int N(string k) => c.TryGetValue(k, out var v) ? v : 0;
        return new EnvioOtMasivoEstadoLote(
            lote.Id, lote.Clave, lote.Estado, lote.Total, N(EnvioOtMasivoResultado.Pendiente),
            N(EnvioOtMasivoResultado.Entregado), N(EnvioOtMasivoResultado.EntregadoAdvertencia),
            N(EnvioOtMasivoResultado.Fallido), N(EnvioOtMasivoResultado.Omitido),
            lote.CreatedBy, lote.CreatedAt, lote.FinishedAt);
    }

    /// <summary>Devuelve (null, null) si el lote no existe en el tenant; (null, error) si el filtro es inválido.</summary>
    public async Task<(EnvioOtMasivoItemsPagina? Pagina, string? Error)> ListItemsAsync(
        Guid? tenantId, Guid batchId, string? resultado, int page, int pageSize, CancellationToken ct = default)
    {
        var lote = await repo.GetAsync(tenantId, batchId, ct).ConfigureAwait(false);
        if (lote is null)
            return (null, null);

        resultado = string.IsNullOrWhiteSpace(resultado) ? null : resultado.Trim().ToLowerInvariant();
        if (resultado is not null && !EnvioOtMasivoResultado.Todos.Contains(resultado))
            return (null, "resultado_invalido");

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, PageSizeMax);
        var (items, total) = await repo.ListItemsAsync(lote.Id, resultado, page, pageSize, ct).ConfigureAwait(false);
        var esSuperAdmin = tenantId is null;
        var companias = await EnvioOtMasivoCompanias.ResolverAsync(
            instances, esSuperAdmin, items.Select(i => i.TenantId), ct).ConfigureAwait(false);
        var dtos = items.Select(i => new EnvioOtMasivoItemDto(
            i.Linea, i.ProcedureInstanceId, i.Radicado, i.Resultado, i.Codigo, i.Detalle, i.ProcesadoEn,
            esSuperAdmin ? i.TenantId : null,
            esSuperAdmin && i.TenantId is { } t && companias.TryGetValue(t, out var n) ? n : null)).ToList();
        return (new EnvioOtMasivoItemsPagina(dtos, total, page, pageSize), null);
    }
}

public sealed record EnvioOtMasivoReintento(Guid BatchId, string Estado, int Reintentados);

/// <summary>Reintentar (HU #14910 AC7): SOLO los <c>fallido</c> vuelven a <c>pendiente</c> y el lote se reencola.</summary>
public sealed class EnvioOtMasivoReintentarHandler(IEnvioOtMasivoRepository repo, TimeProvider clock)
{
    public async Task<EnvioOtMasivoReintento?> HandleAsync(Guid? tenantId, Guid batchId, CancellationToken ct = default)
    {
        var lote = await repo.GetAsync(tenantId, batchId, ct).ConfigureAwait(false);
        if (lote is null)
            return null;

        var n = await repo.ResetFailedAsync(lote.Id, ct).ConfigureAwait(false);
        if (n > 0)
            await repo.ReopenAsync(lote.Id, clock.GetUtcNow(), ct).ConfigureAwait(false);

        var actual = n > 0 ? await repo.GetAsync(tenantId, batchId, ct).ConfigureAwait(false) : lote;
        return new EnvioOtMasivoReintento(lote.Id, actual?.Estado ?? lote.Estado, n);
    }
}
