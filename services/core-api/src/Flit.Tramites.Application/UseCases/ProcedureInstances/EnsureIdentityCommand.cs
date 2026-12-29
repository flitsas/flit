using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Services;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>Posibles desenlaces de "asegurar identidad" de una parte (HU #10350).</summary>
public static class EnsureIdentityOutcomes
{
    /// <summary>El trámite ya tiene una validación APROBADA y VIGENTE para la parte → nada que hacer.</summary>
    public const string YaVigente = "ya_vigente";

    /// <summary>El trámite ya tiene una validación en curso (enviada/en proceso) → se espera su resultado.</summary>
    public const string EnProceso = "en_proceso";

    /// <summary>Se reutilizó (clonó) una validación vigente de la persona desde otro trámite del tenant.</summary>
    public const string Reusada = "reusada";

    /// <summary>
    /// El actor es jurídico (NIT) y el tenant tiene una firma de baúl ACTIVA+VIGENTE para su NIT
    /// (ADR-0025 §4, HU #10645, R14). La identidad queda cubierta por la firma precargada → NO se
    /// exige una nueva validación. Precedencia D8: baúl → identidad vigente reutilizable → manual.
    /// </summary>
    public const string FirmaBaul = "firma_baul";

    /// <summary>
    /// Bug #15279 — la identidad que servía a este trámite venció por tiempo. NO se envía nada automáticamente: el gestor
    /// decide (reenviar o iniciar la validación).
    /// </summary>
    public const string IdentidadVencida = "identidad_vencida";

    /// <summary>No hay validación vigente → el cliente debe validar (el front la dispara automáticamente).</summary>
    public const string RequiereValidacion = "requiere_validacion";

    /// <summary>La parte aún no tiene actor con documento → no se puede evaluar la identidad todavía.</summary>
    public const string SinActor = "sin_actor";

    /// <summary>
    /// ADR-0051 — el TIPO no declara a esta parte entre las que validan identidad
    /// (<c>biometricActors</c>): no hay nada que asegurar y no se le manda ninguna validación.
    ///
    /// <para>El caso real es <c>TRASPASO_UNILATERAL</c>: intervienen propietario y locatario, pero
    /// solo firma el propietario (art. 5.3.2.2). El locatario se persiste con el rol
    /// <c>comprador</c> —no hay rol propio para una única parte entrante— así que descartarlo por el
    /// NOMBRE del rol no lo atrapaba, y al continuar el paso de actores le salía el correo de
    /// validación a la persona que en este trámite no firma.</para>
    /// </summary>
    public const string ParteNoValidaIdentidad = "parte_no_valida_identidad";
}

/// <summary>Resultado de <see cref="EnsureIdentityHandler"/>: el desenlace y, si aplica, la validación resultante.</summary>
public sealed record EnsureIdentityResult(string Outcome, Guid? ValidationId = null);

/// <summary>
/// HU #10350 — al guardar/continuar el paso de una parte (comprador/vendedor), asegura su validación de
/// identidad sin esperar a un clic manual en "Validar identidad":
/// <list type="number">
///   <item>Si el trámite ya tiene una validación VIGENTE (aprobada ≤30 días) o EN CURSO para la parte → no-op.</item>
///   <item>Si la persona (tipoDoc+documento) tiene una validación VIGENTE en otro trámite del tenant → la
///         <b>reutiliza</b>, clonándola a este trámite (hereda <c>ValidadoAt</c>, por lo que mantiene el
///         mismo vencimiento) → la identidad queda aprobada sin revalidar.</item>
///   <item>Si no hay ninguna vigente → devuelve <c>requiere_validacion</c> para que el cliente sea enviado a
///         validar (el frontend dispara la validación provider-aware automáticamente).</item>
/// </list>
/// NO inicia la validación aquí (eso lo hace el flujo provider-aware existente); este handler sólo decide y
/// reutiliza. Idempotente: una segunda llamada ve la validación ya clonada/en curso y responde no-op.
/// </summary>
public sealed class EnsureIdentityHandler(
    IProcedureInstanceRepository repo,
    ISignatureVaultPolicy? vaultPolicy = null)
{
    // ADR-0025 §4 — política del baúl de firmas (activa el flag signature_vault_enabled). Default seguro
    // (NUNCA resuelve firma) cuando no se cablea, para no alterar los tests de identidad existentes.
    private readonly ISignatureVaultPolicy _vaultPolicy = vaultPolicy ?? NullSignatureVaultPolicy.Instance;

    /// <summary>Bug #15279 — ¿algún actor del rol (incluidos copropietarios) tiene la identidad vencida y sin firma?</summary>
    public async Task<bool> HayActorVencidoAsync(Guid instanceId, Guid tenantId, string parte, CancellationToken ct = default)
    {
        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(instanceId, tenantId, ct).ConfigureAwait(false);
        var actores = instance?.Actors
            .Where(a => string.Equals(a.ActorType, parte, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (actores is not { Count: > 1 })
            return false; // Con un solo actor ya lo respondió HandleAsync.

        foreach (var actor in actores)
        {
            if (await IdentidadVencidaRevalidacion
                    .EsRevalidableAsync(repo, _vaultPolicy, instance!, actor, DateTimeOffset.UtcNow, ct).ConfigureAwait(false))
                return true;
        }

        return false;
    }

    /// <param name="documento">
    /// ADR-0053 (Múltiple Propietario) — documento del SUJETO de identidad al que se refiere esta
    /// llamada, cuando el rol tiene 2+ actores (el cliente ya lo conoce: lo capturó/consultó en la
    /// pestaña de ese actor). Opcional/aditivo: con 1 solo actor en el rol (caso mayoritario) es
    /// irrelevante y se ignora — cero regresión.
    /// </param>
    public async Task<(EnsureIdentityResult? Result, string? Error)> HandleAsync(
        Guid id, Guid tenantId, string? parte, string? documento = null, CancellationToken ct = default)
    {
        var normalized = NormalizeParte(parte);
        if (normalized is null)
            return (null, "parte_invalida");

        var instance = await repo.GetByIdWithBiometricsAndActorsAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        // ADR-0051 — quién valida identidad lo declara el TIPO. Sin esta guarda, cualquier llamada con
        // una parte que el trámite no somete a validación creaba la validación igual y disparaba el
        // correo del proveedor: el handler resolvía el actor y seguía adelante sin preguntar nunca si
        // esa parte firma. Se resuelve con el traductor único (`PartesDeclaradas`), el mismo que usan
        // el FUR, el listado biométrico y el paso de Identidad.
        //
        // Solo se aplica cuando el perfil DECLARA los firmantes. Con la llave ausente,
        // `PartesDeclaradas` cae a un respaldo por `requiresSeller` que en una instancia sin perfil
        // —las legadas, y las de los tests que no lo sirven— resolvería «solo comprador» y dejaría
        // fuera al vendedor de un traspaso que sí lo valida. La guarda es aditiva: donde el tipo no
        // declara nada, el handler se comporta exactamente como antes.
        var perfil = ProcedureTypeGateProfile.FromJson(instance.ProcedureType?.GateProfile);
        if (perfil.BiometricActors.Count > 0
            && !PartesDeclaradas.Identidad(perfil).Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            return (new EnsureIdentityResult(EnsureIdentityOutcomes.ParteNoValidaIdentidad), null);
        }

        // ADR-0053 (Múltiple Propietario) — el actor se resuelve por el documento DECLARADO (con 1 solo
        // actor en el rol, caso mayoritario, cae siempre a ese único actor: cero regresión).
        var actor = IdentitySubjectResolver.ActorPorDocumento(instance, normalized, documento);
        // Documento del SUJETO de identidad (HU #10688): el RL en PJ, el actor en PN. Sin documento del
        // sujeto no hay identidad que asegurar (PJ sin RL con documento cae aquí, como el actor sin documento).
        var subject = actor is null ? null : IdentitySubjectResolver.For(actor);
        if (subject is null
            || string.IsNullOrWhiteSpace(subject.NumeroDocumento)
            || string.IsNullOrWhiteSpace(subject.TipoDocumento))
        {
            return (new EnsureIdentityResult(EnsureIdentityOutcomes.SinActor), null);
        }

        var now = DateTimeOffset.UtcNow;
        var tipoActual = subject.TipoDocumento.Trim();
        var docActual = subject.NumeroDocumento.Trim();

        // 0) Si la parte CAMBIÓ de persona (documento distinto al actor actual), sus validaciones previas
        // pertenecen a OTRA persona y dejan de aplicar: se marcan EXPIRADO para que el gate de identidad no
        // las cuente (bugfix HU #10350 — al cambiar el comprador/vendedor no debe quedar "verificada" la
        // identidad anterior). El gate ya excluye los estados no-aprobados, así no toca la lógica de gating.
        //
        // ADR-0053 (Múltiple Propietario) — GENERALIZADO a "documento distinto a TODOS los sujetos
        // VIGENTES del rol", no solo al actor que se está procesando en esta llamada. Con 1 solo actor
        // por rol ambos conjuntos coinciden (cero regresión); con 2+, una validación con el documento de
        // OTRO copropietario del MISMO rol es legítima —pertenece a un actor que sigue ahí, no a "la
        // persona anterior"— y expirarla habría tumbado la validación de un copropietario cada vez que
        // se procesara a otro. Sin esta generalización, dos actores del mismo rol se pisaban las
        // validaciones mutuamente en cada llamada.
        var sujetosVigentesDelRol = instance.Actors
            .Where(a => string.Equals(a.ActorType, normalized, StringComparison.OrdinalIgnoreCase))
            .Select(IdentitySubjectResolver.For)
            .Where(s => !string.IsNullOrWhiteSpace(s.NumeroDocumento) && !string.IsNullOrWhiteSpace(s.TipoDocumento))
            .ToList();

        var changed = false;
        foreach (var v in instance.BiometricValidations.Where(v =>
                     string.Equals(v.PartyRole, normalized, StringComparison.OrdinalIgnoreCase)
                     && v.Status != BiometricEstados.Expirado
                     // Bug #15224 (A-02) — una aprobada es evidencia de la persona y la conservan sus otros trámites: no se toca.
                     // En este trámite deja de servir porque el gate y las vistas la filtran por documento.
                     && v.Status != BiometricEstados.Aprobado
                     && !sujetosVigentesDelRol.Exists(s => DocCoincide(v, s.TipoDocumento!, s.NumeroDocumento!))))
        {
            v.Status = BiometricEstados.Expirado;
            v.UpdatedAt = now;
            changed = true;
        }

        // 1) ¿El trámite ya tiene una validación utilizable para ESTA persona (documento actual)?
        var locales = instance.BiometricValidations
            .Where(v => string.Equals(v.PartyRole, normalized, StringComparison.OrdinalIgnoreCase)
                && DocCoincide(v, tipoActual, docActual))
            .ToList();
        if (locales.Any(v => BiometricRules.EsAprobadaVigente(v, now)))
        {
            if (changed) await repo.SaveChangesAsync(ct);
            return (new EnsureIdentityResult(EnsureIdentityOutcomes.YaVigente), null);
        }
        if (locales.Any(v => v.Status is BiometricEstados.Enviado or BiometricEstados.EnProceso))
        {
            if (changed) await repo.SaveChangesAsync(ct);
            return (new EnsureIdentityResult(EnsureIdentityOutcomes.EnProceso), null);
        }

        // 1.5) BAÚL DE FIRMAS (ADR-0025 §4, HU #10645, R14). Si el actor es JURÍDICO y el tenant tiene una
        // firma de baúl ACTIVA+VIGENTE del REPRESENTANTE LEGAL seleccionado (HU #10930/#10937: el baúl es de
        // la persona, se resuelve por el documento del sujeto = tipo/docActual, no por el NIT), la identidad
        // queda cubierta por la firma precargada → outcome firma_baul, sin exigir validación (ValidationId
        // null). Precedencia D8: el baúl va DESPUÉS de una validación propia vigente/en curso del trámite (ya
        // resuelta arriba) pero ANTES de la reutilización cross-trámite por documento (paso 2, reusada). Solo
        // actores jurídicos: las personas naturales caen al flujo de identidad sin cambios. La política es
        // null-safe cuando el baúl está deshabilitado o no hay firma vigente (devuelve null → se sigue al 2).
        // actor no es null aquí: si lo fuera, subject sería null y ya habríamos retornado SinActor arriba.
        //
        // Bug #11141 (bug espejo) — la condición es FirmaBaulCobertura.Aplica y no una copia local del
        // "¿es jurídico?": ese predicado incluye además el MECANISMO elegido por el gestor. Con la copia
        // local, elegir «Sello de validación de identidad» teniendo baúl vigente devolvía firma_baul y la
        // biométrica que el gestor acababa de pedir no se lanzaba nunca. El Bug #11141 unificó la regla en
        // la vista y en el generador; esta ruta se quedó con la tercera copia.
        if (FirmaBaulCobertura.Aplica(actor))
        {
            var vaultMatch = await _vaultPolicy.ResolveAsync(tenantId, tipoActual, docActual, ct);
            if (vaultMatch is not null)
            {
                if (changed) await repo.SaveChangesAsync(ct);
                return (new EnsureIdentityResult(EnsureIdentityOutcomes.FirmaBaul), null);
            }
        }

        // 2) ¿La persona (documento actual) tiene una identidad vigente aprobada en otro trámite del tenant?
        // → se REFERENCIA (HU #10350 rediseño): NO se clona ni se crea fila. La identidad se valida UNA sola
        // vez por persona y sirve para N trámites hasta que venza; los gates y la vista la resuelven por
        // documento (FindVigenteApprovedByDocument). Devolvemos el id de la validación ORIGEN como referencia.
        var source = await repo.FindVigenteApprovedByDocumentAsync(tenantId, tipoActual, docActual, now, ct);
        if (source is not null)
        {
            if (changed) await repo.SaveChangesAsync(ct);
            return (new EnsureIdentityResult(EnsureIdentityOutcomes.Reusada, source.Id), null);
        }

        // 2.5) Bug #15279 — la aprobada PROPIA de este trámite venció por tiempo: no se renueva sola; lo decide el gestor.
        // Sin aprobada propia (nunca validó, o venció en otro trámite o prevalidación) sigue como siempre.
        if (await IdentidadVencidaRevalidacion.VencioAsync(
                repo, instance, normalized, tipoActual, docActual, now, ct))
        {
            var conserva = await IdentidadVencidaRevalidacion.ConservaOTieneOtraAsync(
                repo, instance, normalized, tipoActual, docActual, now, ct);
            if (changed) await repo.SaveChangesAsync(ct);
            return (new EnsureIdentityResult(
                conserva ? EnsureIdentityOutcomes.YaVigente : EnsureIdentityOutcomes.IdentidadVencida), null);
        }

        // 3) No hay vigente → el cliente debe validar (el frontend dispara la validación automáticamente).
        // Persiste la invalidación de las validaciones de la persona anterior (si las hubo).
        if (changed) await repo.SaveChangesAsync(ct);
        return (new EnsureIdentityResult(EnsureIdentityOutcomes.RequiereValidacion), null);
    }

    /// <summary>¿La validación corresponde al documento (tipo + número) del actor actual de la parte?</summary>
    private static bool DocCoincide(ProcedureInstanceBiometricValidation v, string tipoDoc, string documento) =>
        string.Equals(v.DocumentNumber?.Trim(), documento, StringComparison.OrdinalIgnoreCase)
        && string.Equals(v.DocumentType?.Trim(), tipoDoc, StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeParte(string? parte)
    {
        var p = parte?.Trim().ToLowerInvariant();
        return p is BiometricRules.ParteComprador or BiometricRules.ParteVendedor ? p : null;
    }
}
