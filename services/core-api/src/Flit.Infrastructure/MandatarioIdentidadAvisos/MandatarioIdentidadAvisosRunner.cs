using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.Notifications;
using Flit.Infrastructure.Notifications.Identity;
using Flit.Infrastructure.Persistence;
using Flit.Modules.Security.Domain.Auth;
using Flit.Queries.Domain.Time;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Platform.Sdk;
using Flit.Tramites.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Infrastructure.MandatarioIdentidadAvisos;

/// <summary>Conteo de una corrida del aviso (sin datos personales).</summary>
internal readonly record struct MandatarioIdentidadAvisosResumen(
    int Candidatos, int Enviados, int Fallidos, int SinDestinatario, int YaAvisados);

/// <summary>
/// HU #14790 — recorre los mandatarios cuya identidad vence por fin de rango en los próximos 0…5 días (hora de Colombia) y
/// les manda UN correo por día. Se evalúa siempre con el estado ACTUAL (rango, activo, validación aprobada), así que alargar el
/// rango, pasar a vigencia fija, inactivar o perder la aprobación sacan al mandatario del ciclo sin lógica extra; y solo se
/// procesa el día de hoy: un día sin corrida no se recupera.
/// <para>
/// Elegible = mandatario activo, Persona natural, firma con validación de identidad, vigencia por rango y con validación PROPIA
/// aprobada y vigente para su documento actual (la misma regla de <see cref="IdentityVigenciaPorDocumentoResolver"/> que
/// consumen ficha y directorio). Destinatario = <c>Email</c> (operativo) de ESA validación; sin correo, no se envía.
/// </para>
/// <para>Nunca registra correos, documentos ni nombres: solo ids de mandatario y conteos.</para>
/// </summary>
internal sealed partial class MandatarioIdentidadAvisosRunner(
    FlitDbContext db,
    IdentityVigenciaPorDocumentoResolver resolver,
    IMandatarioIdentidadAvisoStore store,
    IEmailSender emailSender,
    IOptions<NotificationEmailAssetsOptions> assets,
    TimeProvider clock,
    ILogger<MandatarioIdentidadAvisosRunner> logger,
    IOptions<IdentitySenderOptions>? identitySender = null)
{
    private sealed record Candidato(Guid SignerId, string Nombre, DateOnly FinDeRango, int DiasRestantes, string? Email);

    public async Task<MandatarioIdentidadAvisosResumen> RunAsync(CancellationToken ct = default)
    {
        var ahora = clock.GetUtcNow();
        var hoy = ColombiaTime.DayOf(ahora);

        var candidatos = await ExecuteCrossTenantReadAsync(() => LoadCandidatosAsync(hoy, ahora, ct), ct).ConfigureAwait(false);

        int enviados = 0, fallidos = 0, sinDestinatario = 0, yaAvisados = 0;
        foreach (var c in candidatos)
        {
            ct.ThrowIfCancellationRequested();

            // Insertar ANTES de enviar: quien pierde el reclamo (otra corrida o réplica) no manda nada.
            var noticeId = await store.TryClaimAsync(c.SignerId, hoy, c.DiasRestantes, ahora, ct).ConfigureAwait(false);
            if (noticeId is null)
            {
                yaAvisados++;
                continue;
            }

            string resultado;
            if (string.IsNullOrWhiteSpace(c.Email))
            {
                resultado = MandatarioIdentidadAvisoResultados.SinDestinatario;
                sinDestinatario++;
            }
            else
            {
                resultado = await SendAsync(c, ct).ConfigureAwait(false);
                if (resultado == MandatarioIdentidadAvisoResultados.Enviado)
                    enviados++;
                else
                    fallidos++;
            }

            await store.CompleteAsync(noticeId.Value, resultado, ct).ConfigureAwait(false);
        }

        var resumen = new MandatarioIdentidadAvisosResumen(candidatos.Count, enviados, fallidos, sinDestinatario, yaAvisados);
        LogResumen(logger, resumen.Candidatos, resumen.Enviados, resumen.Fallidos, resumen.SinDestinatario, resumen.YaAvisados);
        return resumen;
    }

    private async Task<string> SendAsync(Candidato c, CancellationToken ct)
    {
        try
        {
            var (subject, html) = MandatarioIdentidadAvisoEmailComposer.Compose(
                c.Nombre, c.FinDeRango, c.DiasRestantes, assets.Value.BaseUrl);
            // Épica #14777 — remitente configurable de los correos de identidad (vacío = el del canal, sin cambio).
            var message = IdentitySender.Apply(
                new EmailMessage(PlatformTenants.Plataforma, MandatarioIdentidadAvisoEmailComposer.TemplateId, c.Email!, c.Nombre, subject, html),
                identitySender?.Value);
            var result = await emailSender.SendAsync(message, ct).ConfigureAwait(false);
            if (!result.Success)
                LogSendFailed(logger, c.SignerId);
            return result.Success ? MandatarioIdentidadAvisoResultados.Enviado : MandatarioIdentidadAvisoResultados.Fallido;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Solo el tipo: el mensaje podría arrastrar el correo del destinatario.
            LogSendError(logger, c.SignerId, ex.GetType().Name);
            return MandatarioIdentidadAvisoResultados.Fallido;
        }
    }

    private async Task<List<Candidato>> LoadCandidatosAsync(DateOnly hoy, DateTimeOffset ahora, CancellationToken ct)
    {
        var limite = hoy.AddDays(MandatarioIdentidadAvisoPolicy.DiasAnticipacion);

        // Prefiltro en base: activo, vivo, natural, por rango y con el fin dentro de la ventana. La forma de firma (biometría /
        // legado) la decide MandatarioIdentidadRango, el mismo punto único de la HU #14788.
        var signers = await db.MandateSigners
            .AsNoTracking()
            .Where(s => s.IsActive
                && s.DeletedAt == null
                && s.SignerModel == MandateSignerModels.Natural
                && s.ValidityKind == MandateValidityKinds.Range
                && s.ValidTo != null
                && (s.ValidFrom == null || s.ValidFrom <= hoy)
                && s.ValidTo >= hoy
                && s.ValidTo <= limite)
            .Select(s => new
            {
                s.Id, s.FullName, s.DocumentType, s.DocumentNumber, s.SignerModel, s.SignatureMethod, s.ValidFrom,
                HasVault = s.SignatureVaultId != null, s.ValidityKind, s.ValidTo,
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var refs = new List<IdentityVigenciaPorDocumentoResolver.MandatarioIdentityRef>();
        var fines = new Dictionary<Guid, DateOnly>();
        var inicios = new Dictionary<Guid, DateOnly?>();
        var nombres = new Dictionary<Guid, string>();
        foreach (var s in signers)
        {
            var fin = MandatarioIdentidadRango.FinDeIdentidad(s.SignerModel, s.SignatureMethod, s.HasVault, s.ValidityKind, s.ValidTo);
            if (fin is null || string.IsNullOrWhiteSpace(s.DocumentNumber))
                continue;
            fines[s.Id] = fin.Value;
            inicios[s.Id] = s.ValidFrom;
            nombres[s.Id] = s.FullName;
            refs.Add(new IdentityVigenciaPorDocumentoResolver.MandatarioIdentityRef(s.Id, s.DocumentType, s.DocumentNumber, fin));
        }

        if (refs.Count == 0)
            return [];

        // Validación PROPIA más reciente con el documento actual (HU #13247), evaluada contra el rango actual (HU #14788).
        var resueltos = await resolver.ResolveMandatariosAsync(refs, ahora, ct).ConfigureAwait(false);

        var result = new List<Candidato>();
        foreach (var (signerId, identidad) in resueltos)
        {
            if (identidad.Status != IdentityVigenciaEstados.AprobadaVigente || identidad.Validacion is null)
                continue;
            if (MandatarioIdentidadAvisoPolicy.DiasRestantes(hoy, fines[signerId], inicios[signerId]) is not { } dias)
                continue;

            result.Add(new Candidato(signerId, nombres[signerId], fines[signerId], dias, identidad.Validacion.Email));
        }

        return result;
    }

    /// <summary>
    /// Lectura entre tenants: los mandatarios son de varios organismos y compañías. Mismo patrón que
    /// <c>DbMandateSignerReader</c> (<c>SET LOCAL row_security = off</c> dentro de una transacción), sin modificarlo.
    /// </summary>
    private async Task<T> ExecuteCrossTenantReadAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
            return await action().ConfigureAwait(false);

        if (db.Database.CurrentTransaction is not null)
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL row_security = off", ct).ConfigureAwait(false);
            return await action().ConfigureAwait(false);
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await db.Database.ExecuteSqlRawAsync("SET LOCAL row_security = off", ct).ConfigureAwait(false);
                var result = await action().ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return result;
            }
        }).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Avisos de identidad del mandatario: {Candidatos} candidato(s), {Enviados} enviado(s), {Fallidos} fallido(s), {SinDestinatario} sin destinatario, {YaAvisados} ya avisado(s) hoy.")]
    private static partial void LogResumen(ILogger logger, int candidatos, int enviados, int fallidos, int sinDestinatario, int yaAvisados);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Avisos de identidad del mandatario: el correo del mandatario {MandateSignerId} no salió.")]
    private static partial void LogSendFailed(ILogger logger, Guid mandateSignerId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Avisos de identidad del mandatario: error al enviar al mandatario {MandateSignerId} ({ErrorType}).")]
    private static partial void LogSendError(ILogger logger, Guid mandateSignerId, string errorType);
}
