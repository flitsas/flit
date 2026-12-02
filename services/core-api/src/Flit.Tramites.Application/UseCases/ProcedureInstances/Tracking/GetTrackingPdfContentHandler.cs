using Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;

/// <summary>
/// Épica #14781 — contenido del PDF de tracking del trámite para gestor, cliente y Super Admin.
/// Misma fuente que la pantalla: cada fila es un movimiento de <c>GetStatusHistoryHandler</c> (estados +
/// modificaciones + actos administrativos), leído completo (todas las páginas) y en orden ascendente.
/// Sin tablas ni lecturas nuevas. El alcance es el del propio detalle: tenant del encabezado y permiso
/// de lectura de la familia.
/// </summary>
public sealed class GetTrackingPdfContentHandler(
    IProcedureInstanceRepository repo,
    GetStatusHistoryHandler statusHistory,
    IProcedureFamilyPermissionGate? familyPermissions = null)
{
    public const string NoEncontrado = "not_found";
    public const string FueraDeAlcance = "family_forbidden";

    public const string DemasiadosMovimientos = "too_many_rows";

    /// <summary>Tope duro: más filas que esto no se arman en un PDF (error controlado, nunca un archivo parcial).</summary>
    public const int MaxFilas = 5000;

    private const string TipoReasignacion = "reasignar_gestor_admin";

    public async Task<(TrackingPdfContent? Content, string? Error)> HandleAsync(
        Guid id, Guid tenantId, CancellationToken ct = default)
    {
        var instance = await repo.GetByIdWithDetailsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, NoEncontrado);
        // Red de seguridad: con la exigencia de familia ACTIVA, FamilyReadEnforcementMiddleware ya respondió su 403 antes de
        // llegar aquí; con el gate apagado (o Null) CanRead siempre es true. Por eso esta rama no se alcanza por HTTP hoy.
        if (familyPermissions is not null && !familyPermissions.CanRead(instance.Family))
            return (null, FueraDeAlcance);

        var (movimientos, error) = await statusHistory.HandleAllAsync(id, tenantId, ct);
        if (movimientos is null)
            return (null, error ?? NoEncontrado);

        if (movimientos.Count > MaxFilas)
            return (null, DemasiadosMovimientos);

        var gestorId = instance.GestorEfectivoUserId;
        var gestores = await repo.GetUserDisplayNamesAsync([gestorId], ct);
        var clientes = await repo.GetTenantNamesAsync([instance.TenantId], ct);
        var organismoId = instance.ChannelTransitOfficeId ?? instance.TransitOfficeId;
        var organismos = organismoId is { } oid
            ? await repo.GetTransitOfficeNamesAsync([oid], ct)
            : new Dictionary<Guid, string>();

        var responsable = gestores.TryGetValue(gestorId, out var g) ? g : null;
        var header = new TrackingPdfHeader(
            instance.ReferenceNumber,
            instance.Plate,
            clientes.TryGetValue(instance.TenantId, out var c) ? c : null,
            organismoId is { } o && organismos.TryGetValue(o, out var n) ? n : null,
            responsable);

        // Reasignación: el responsable de ESA fila es el gestor nuevo que trae el evento.
        var eventos = await GetProcedureInstanceHandler.BuildEventsAsync(repo, instance.Events, ct);
        var reasignaciones = eventos
            .Where(e => e.Tipo == TipoReasignacion && !string.IsNullOrWhiteSpace(e.NewAssignedToName))
            .ToList();

        var rows = movimientos
            .Select(m => new TrackingPdfRow(
                TrackingPdfTexto.Categoria(m.Campo),
                TrackingPdfSaneo.Limpio(TrackingPdfTexto.Descripcion(m.Etiqueta, m.Campo, m.Anterior, m.Nuevo))!,
                m.ChangedAt,
                TrackingPdfSaneo.Limpio(m.ChangedByName),
                TrackingPdfSaneo.Limpio(m.ChangedByCompania),
                TrackingPdfSaneo.Limpio(m.Motivo),
                m.Campo == "reasignacion_gestor"
                    ? NuevoGestor(reasignaciones, m.ChangedAt) ?? responsable
                    : responsable))
            .ToList();

        return (new TrackingPdfContent("Tracking del trámite", header, rows), null);
    }

    /// <summary>Gestor nuevo del evento de reasignación que coincide con el instante de la fila (±1 s).</summary>
    private static string? NuevoGestor(IReadOnlyList<ProcedureInstanceEventDto> reasignaciones, DateTimeOffset cuando) =>
        reasignaciones
            .FirstOrDefault(e => (e.CreatedAt - cuando).Duration() <= TimeSpan.FromSeconds(1))
            ?.NewAssignedToName;
}
