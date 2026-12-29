using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15279 — ÚNICA definición de «identidad vencida y revalidable»: la identidad de una parte venció por TIEMPO, el
/// trámite no conserva esa firma, la persona no tiene otra utilizable y el trámite está en borrador, subsanación,
/// preparado, preasignación o asignado (<see cref="TramiteFirmaPendiente.PermiteIniciarValidacion"/>). Solo entonces el
/// gestor puede generar una validación NUEVA; la aprobada anterior queda intacta como historial. El vencimiento manual
/// (HU #13824) no entra aquí: conserva su comportamiento.
/// </summary>
internal static class IdentidadVencidaRevalidacion
{
    public static bool EstadoPermite(ProcedureInstance instance) =>
        TramiteFirmaPendiente.PermiteIniciarValidacion(instance.Status, instance.SubsanacionActiva);

    private static bool VencidaPorTiempo(ProcedureInstanceBiometricValidation v, DateTimeOffset now) =>
        v.Status == BiometricEstados.Aprobado && v.ExpiredManuallyAt is null && !BiometricRules.EsAprobadaVigente(v, now);

    /// <summary>¿Esta fila aprobada dejó de bloquear el inicio de una validación nueva en este trámite?</summary>
    public static bool YaNoBloquea(
        ProcedureInstanceBiometricValidation v, ProcedureInstance instance, DateTimeOffset now,
        DateTimeOffset? salidaDeBorradorAt) =>
        EstadoPermite(instance)
        && VencidaPorTiempo(v, now)
        && !BiometricRules.EsAprobadaVigenteParaTramite(v, instance.Status, now, salidaDeBorradorAt);

    /// <summary>Filas propias del trámite de la persona en la parte (sin rol = legado del comprador).</summary>
    private static List<ProcedureInstanceBiometricValidation> Propias(
        ProcedureInstance instance, string parte, string? tipoDoc, string? documento) =>
        instance.BiometricValidations
            .Where(v => (string.Equals(v.PartyRole, parte, StringComparison.OrdinalIgnoreCase)
                         || (v.PartyRole is null
                             && string.Equals(parte, BiometricRules.ParteComprador, StringComparison.OrdinalIgnoreCase)))
                        && BiometricRules.DocumentoCoincide(v, tipoDoc, documento))
            .ToList();

    /// <summary>Última aprobación propia de la persona en la parte; <c>null</c> si nunca aprobó en este trámite.</summary>
    public static ProcedureInstanceBiometricValidation? UltimaAprobadaPropia(
        ProcedureInstance instance, string parte, string? tipoDoc, string? documento) =>
        Propias(instance, parte, tipoDoc, documento)
            .Where(v => v.Status == BiometricEstados.Aprobado)
            .OrderByDescending(v => v.ValidatedAt ?? v.CreatedAt)
            .FirstOrDefault();

    /// <summary>Intento posterior (rechazado, expirado…) a la aprobada vencida: el reenvío va sobre esa fila.</summary>
    public static ProcedureInstanceBiometricValidation? IntentoPosterior(
        ProcedureInstance instance, string parte, string tipoDoc, string documento,
        ProcedureInstanceBiometricValidation aprobada) =>
        Propias(instance, parte, tipoDoc, documento)
            .Where(v => v.Status != BiometricEstados.Aprobado && v.CreatedAt > aprobada.CreatedAt)
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefault();

    /// <summary>
    /// Parte pura (el llamador ya comprobó que la persona NO está cubierta): ¿la aprobada PROPIA del trámite venció y no
    /// hay una validación nueva en curso? Sin aprobada propia no aplica: una identidad vencida en otro trámite o en una
    /// prevalidación no cambia nada aquí (el envío automático sale como siempre).
    /// </summary>
    private static bool PersonaVencida(
        ProcedureInstance instance, string parte, string tipoDoc, string documento, DateTimeOffset now)
    {
        var ultima = UltimaAprobadaPropia(instance, parte, tipoDoc, documento);
        return ultima is not null
            && VencidaPorTiempo(ultima, now)
            && !Propias(instance, parte, tipoDoc, documento).Exists(v =>
                v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso or BiometricEstados.PendienteEnvio
                && v.CreatedAt > ultima.CreatedAt);
    }

    /// <summary>Listados (sin E/S): actores que firman, no están cubiertos y les falta porque la identidad venció.</summary>
    public static IReadOnlyList<ProcedureInstanceActor> ActoresVencidos(
        ProcedureInstance instance, IReadOnlySet<ProcedureInstanceActor> cubiertos, DateTimeOffset now)
    {
        if (!EstadoPermite(instance))
            return [];

        var partes = Estados.FirmaGate.PartesQueFirman(instance);
        return instance.Actors
            .Where(a => PartesDeclaradas.Incluye(partes, a.ActorType) && !cubiertos.Contains(a))
            .Where(a =>
            {
                var s = IdentitySubjectResolver.For(a);
                return !string.IsNullOrWhiteSpace(s.TipoDocumento) && !string.IsNullOrWhiteSpace(s.NumeroDocumento)
                    && PersonaVencida(instance, a.ActorType.ToLowerInvariant(), s.TipoDocumento.Trim(),
                        s.NumeroDocumento.Trim(), now);
            })
            .ToList();
    }

    /// <summary>Roles (comprador antes que vendedor) con al menos un actor vencido.</summary>
    public static IReadOnlyList<string> PartesVencidas(
        ProcedureInstance instance, IReadOnlySet<ProcedureInstanceActor> cubiertos, DateTimeOffset now) =>
        ActoresVencidos(instance, cubiertos, now)
            .Select(a => a.ActorType.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

    /// <summary>¿El trámite sigue acreditando a la persona (fila propia conservada, otra vigente o firma protegida)?</summary>
    public static async Task<bool> ConservaOTieneOtraAsync(
        IProcedureInstanceRepository repo, ProcedureInstance instance, string parte, string tipoDoc, string documento,
        DateTimeOffset now, CancellationToken ct)
    {
        var hitos = IdentityApprovalResolver.TieneVencidaLocal(instance, now)
            ? await IdentityApprovalResolver.HitosAsync(repo, instance, ct).ConfigureAwait(false)
            : default;
        return Propias(instance, parte, tipoDoc, documento).Exists(v =>
                BiometricRules.EsAprobadaVigenteParaTramite(v, instance.Status, now, hitos.Salida, hitos.Aprobacion))
            || await IdentityApprovalResolver
                .ReferenciadaParaTramiteAsync(repo, instance, tipoDoc, documento, now, ct).ConfigureAwait(false) is not null;
    }

    /// <summary>¿Vencida (para ESTE trámite) sin mirar aún si la conserva? Ver <see cref="ConservaOTieneOtraAsync"/>.</summary>
    public static async Task<bool> VencioAsync(
        IProcedureInstanceRepository repo, ProcedureInstance instance, string parte, string tipoDoc, string documento,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!EstadoPermite(instance)
            || !PersonaVencida(instance, parte, tipoDoc, documento, now))
            return false;

        return await repo.FindVigenteApprovedByDocumentAsync(instance.TenantId, tipoDoc, documento, now, ct)
            .ConfigureAwait(false) is null;
    }

    /// <summary>Definición completa para UNA persona (cuadro de reenvío y reenvío administrativo).</summary>
    public static async Task<bool> EsRevalidableAsync(
        IProcedureInstanceRepository repo, ISignatureVaultPolicy vaultPolicy, ProcedureInstance instance,
        ProcedureInstanceActor actor, DateTimeOffset now, CancellationToken ct)
    {
        var s = IdentitySubjectResolver.For(actor);
        if (string.IsNullOrWhiteSpace(s.TipoDocumento) || string.IsNullOrWhiteSpace(s.NumeroDocumento))
            return false;
        var parte = actor.ActorType.ToLowerInvariant();
        var tipo = s.TipoDocumento.Trim();
        var documento = s.NumeroDocumento.Trim();

        if (!await VencioAsync(repo, instance, parte, tipo, documento, now, ct).ConfigureAwait(false))
            return false;
        if (FirmaBaulCobertura.Aplica(actor)
            && await vaultPolicy.ResolveAsync(instance.TenantId, tipo, documento, ct).ConfigureAwait(false) is not null)
            return false;
        return !await ConservaOTieneOtraAsync(repo, instance, parte, tipo, documento, now, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Módulo Validaciones: de los trámites de las filas aprobadas vencidas, qué (trámite, documento) se puede revalidar.
    /// Lecturas en lote (sin N+1) y el mismo criterio que la columna del listado de trámites.
    /// </summary>
    public static async Task<IReadOnlySet<(Guid InstanceId, string Documento)>> ResolverEnLoteAsync(
        IProcedureInstanceRepository repo, IReadOnlyCollection<Guid> instanceIds, DateTimeOffset now, CancellationToken ct)
    {
        var resultado = new HashSet<(Guid, string)>();
        if (instanceIds.Count == 0)
            return resultado;

        var tramites = (await repo.ListByIdsConActoresYValidacionesAsync(instanceIds, ct).ConfigureAwait(false) ?? [])
            .Where(EstadoPermite)
            .ToList();
        if (tramites.Count == 0)
            return resultado;

        var tenantIds = tramites.Select(t => t.TenantId).Distinct().ToList();
        var identidadKeys = await repo.ListVigenteApprovedIdentityKeysAsync(tenantIds, now, ct).ConfigureAwait(false)
            ?? new HashSet<string>();
        var protegidas = await IdentityApprovalResolver
            .ListarProtegidasAsync(repo, tramites, tenantIds, now, ct).ConfigureAwait(false);
        var salidas = await ListProcedureInstancesHandler
            .ResolverSalidasDeBorradorAsync(repo, tramites, protegidas, now, ct).ConfigureAwait(false);
        var hoy = DateOnly.FromDateTime(now.ToOffset(ColombiaTime.Offset).DateTime);
        var firmaBaul = await repo.ListFirmaBaulVigenciaKeysAsync(tenantIds, hoy, ct).ConfigureAwait(false)
            ?? new Dictionary<string, bool>();
        var baulPorTramite = await ListProcedureInstancesHandler
            .ResolverBaulPorTramiteAsync(repo, tramites, ct).ConfigureAwait(false);

        var vencidos = new List<(ProcedureInstance Tramite, IdentitySubject Sujeto)>();
        foreach (var t in tramites)
        {
            var cubiertos = IdentityApprovalResolver.ApprovedActorsFromKeys(
                t, identidadKeys, now, baulPorTramite.TryGetValue(t.Id, out var copiado) ? copiado : firmaBaul,
                protegidas, salidas.TryGetValue(t.Id, out var salida) ? salida : null);
            vencidos.AddRange(ActoresVencidos(t, cubiertos, now).Select(a => (t, IdentitySubjectResolver.For(a))));
        }

        // Con una validación viva de la persona en otro trámite o prevalidación, el reenvío respondería
        // `validacion_en_curso`: no se ofrece. Una consulta por persona vencida (solo ellas).
        foreach (var persona in vencidos.GroupBy(v => (
                     v.Tramite.TenantId,
                     Tipo: v.Sujeto.TipoDocumento!.Trim(),
                     Documento: ClaveDocumento(v.Sujeto.NumeroDocumento))))
        {
            var enVuelo = await repo.ListInFlightBlockersByDocumentAsync(
                persona.Key.TenantId, persona.Key.Tipo, persona.Key.Documento, ct).ConfigureAwait(false) ?? [];
            if (enVuelo.Any(v => !BiometricRules.EsEnVueloDeTramiteInactivo(v)))
                continue;
            foreach (var (tramite, _) in persona)
                resultado.Add((tramite.Id, persona.Key.Documento));
        }

        return resultado;
    }

    public static string ClaveDocumento(string? documento) => (documento ?? string.Empty).Trim().ToUpperInvariant();
}
