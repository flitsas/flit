using System.Globalization;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15279 — hito «Identidad vencida» del tracking, DERIVADO al leer: sin job, sin escrituras ni migración. La fecha es
/// el fin de vigencia de la aprobación. El vencimiento manual (HU #13824) queda fuera: ya tiene su propio evento.
/// </summary>
public static class IdentidadVencidaHitos
{
    /// <summary>Etapa sintética de la bitácora: la aprobación, cuando la bitácora no la tiene (mock, ICT).</summary>
    public const string EtapaAprobada = "identidad_aprobada";

    /// <summary>Etapa sintética de la bitácora y tipo del evento del trámite.</summary>
    public const string EtapaVencida = "identidad_vencida";

    /// <summary>Instante en que la aprobación venció por tiempo; <c>null</c> si sigue vigente o no aplica.</summary>
    public static DateTimeOffset? VencidaPorTiempoAt(ProcedureInstanceBiometricValidation v, DateTimeOffset now) =>
        v.Status == BiometricEstados.Aprobado && v.ExpiredManuallyAt is null && v.MandateSignerId is null
        && !BiometricRules.EsAprobadaVigente(v, now)
        && BiometricRules.FinVigenciaEfectiva(v) is { } fin && fin <= now
            ? fin
            : null;

    internal sealed record Hito(
        ProcedureInstanceBiometricValidation Validacion, DateTimeOffset VencidaAt, bool ConservaFirma);

    /// <summary>Aprobaciones propias del trámite ya vencidas (una por persona, parte y vencimiento).</summary>
    internal static async Task<IReadOnlyList<Hito>> DelTramiteAsync(
        IProcedureInstanceRepository repo, Guid instanceId, DateTimeOffset now, CancellationToken ct)
    {
        var instance = await CargarAsync(repo, instanceId, ct).ConfigureAwait(false);
        if (instance is null)
            return [];

        var vencidas = instance.BiometricValidations
            .Where(v => VencidaPorTiempoAt(v, now) is not null)
            .GroupBy(v => (v.PartyRole, v.DocumentNumber, VencidaPorTiempoAt(v, now)))
            .Select(g => g.OrderBy(v => v.CreatedAt).First())
            .OrderBy(v => VencidaPorTiempoAt(v, now))
            .ToList();
        if (vencidas.Count == 0)
            return [];

        var hitos = await IdentityApprovalResolver.HitosAsync(repo, instance, ct).ConfigureAwait(false);
        return vencidas
            .Select(v => new Hito(
                v, VencidaPorTiempoAt(v, now)!.Value,
                BiometricRules.EsAprobadaVigenteParaTramite(v, instance.Status, now, hitos.Salida, hitos.Aprobacion)))
            .ToList();
    }

    private static async Task<ProcedureInstance?> CargarAsync(
        IProcedureInstanceRepository repo, Guid id, CancellationToken ct)
    {
        var tramites = await repo.ListByIdsConActoresYValidacionesAsync([id], ct).ConfigureAwait(false);
        return tramites is { Count: > 0 } ? tramites[0] : null;
    }

    /// <summary>Texto del movimiento en el historial (y PDF) del trámite.</summary>
    internal static string Texto(Hito hito)
    {
        var v = hito.Validacion;
        var parte = string.Equals(v.PartyRole, BiometricRules.ParteVendedor, StringComparison.OrdinalIgnoreCase)
            ? "Vendedor"
            : "Comprador";
        var aprobada = v.ValidatedAt is { } at
            ? $"aprobada el {at.ToOffset(ColombiaTime.Offset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}, "
            : string.Empty;
        return $"{parte} · {v.Name}: {aprobada}venció su vigencia."
            + (hito.ConservaFirma ? " El trámite conserva la firma." : string.Empty);
    }

    /// <summary>
    /// Añade a la bitácora de UNA validación su propio vencimiento (y su aprobación si falta) y, de las validaciones
    /// ANTERIORES de la misma persona y parte en el mismo trámite, la aprobación y el vencimiento, marcados con
    /// <see cref="IdentityAuditEventDto.ValidacionAnteriorId"/>: tras reenviar, el hito no desaparece.
    /// </summary>
    internal static async Task AgregarABitacoraAsync(
        IProcedureInstanceRepository repo, List<IdentityAuditEventDto> eventos,
        ProcedureInstanceBiometricValidation v, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var propia = VencidaPorTiempoAt(v, now);
        var instance = v.ProcedureInstanceId is { } id ? await CargarAsync(repo, id, ct).ConfigureAwait(false) : null;

        var anteriores = instance?.BiometricValidations
            .Where(a => a.Id != v.Id && a.TenantId == v.TenantId && a.CreatedAt < v.CreatedAt
                && MismaParte(a.PartyRole, v.PartyRole)
                && BiometricRules.DocumentoCoincide(a, v.DocumentType, v.DocumentNumber)
                && VencidaPorTiempoAt(a, now) is { } fin && fin != propia)
            .GroupBy(a => VencidaPorTiempoAt(a, now))
            .Select(g => g.OrderBy(a => a.CreatedAt).First())
            .ToList() ?? [];
        if (propia is null && anteriores.Count == 0)
            return;

        var hitos = instance is null
            ? default
            : await IdentityApprovalResolver.HitosAsync(repo, instance, ct).ConfigureAwait(false);
        bool? Conserva(ProcedureInstanceBiometricValidation fila) => instance is null
            ? null
            : BiometricRules.EsAprobadaVigenteParaTramite(fila, instance.Status, now, hitos.Salida, hitos.Aprobacion);

        if (propia is { } vencidaAt)
        {
            if (v.ValidatedAt is { } aprobadaAt && !eventos.Exists(e => e.Resultado == IdentityAuditResultado.Aprobado))
                eventos.Add(Aprobada(aprobadaAt, null));
            eventos.Add(Vencida(vencidaAt, Conserva(v), null));
        }

        foreach (var anterior in anteriores)
        {
            if (anterior.ValidatedAt is { } aprobadaAt)
                eventos.Add(Aprobada(aprobadaAt, anterior.Id));
            eventos.Add(Vencida(VencidaPorTiempoAt(anterior, now)!.Value, Conserva(anterior), anterior.Id));
        }

        var ordenados = eventos.OrderBy(e => e.OccurredAt).ToList();
        eventos.Clear();
        eventos.AddRange(ordenados);
    }

    /// <summary>Filas sin parte = legado del comprador.</summary>
    private static bool MismaParte(string? a, string? b) =>
        string.Equals(a ?? BiometricRules.ParteComprador, b ?? BiometricRules.ParteComprador,
            StringComparison.OrdinalIgnoreCase);

    private static IdentityAuditEventDto Aprobada(DateTimeOffset at, Guid? anteriorId) =>
        Sintetico(at, EtapaAprobada, IdentityValidationAuditOutcomes.Approved, "Identidad aprobada.",
            IdentityAuditResultado.Aprobado, null, anteriorId);

    private static IdentityAuditEventDto Vencida(DateTimeOffset at, bool? conserva, Guid? anteriorId) =>
        Sintetico(at, EtapaVencida, BiometricEstados.Expirado,
            conserva == true ? "La identidad venció. El trámite conserva la firma." : "La identidad venció.",
            null, conserva, anteriorId);

    private static IdentityAuditEventDto Sintetico(
        DateTimeOffset at, string etapa, string desenlace, string mensaje, string? resultado, bool? conservaFirma,
        Guid? anteriorId) =>
        new(at, etapa, desenlace, null, null, null, null, null, null, mensaje,
            Resultado: resultado, ConservaFirma: conservaFirma, ValidacionAnteriorId: anteriorId);
}
