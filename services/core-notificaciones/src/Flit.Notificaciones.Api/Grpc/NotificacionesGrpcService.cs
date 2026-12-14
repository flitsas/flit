using Flit.Infrastructure.Email;
using Flit.Infrastructure.Notifications.Renting;
using Flit.Modules.Notificaciones;
using Flit.Modules.Security.Domain.Auth;
using Flit.Notificaciones.Api.Envio;
using Flit.Notificaciones.Api.Persistence;
using Flit.Notificaciones.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using EntregaProto = Flit.Notificaciones.Grpc.V1.Entrega;

namespace Flit.Notificaciones.Api.Grpc;

/// <summary>
/// <c>flit.notificaciones.v1.NotificacionesService</c> (HU #13353): envío directo de un correo ya armado (lo usa el buzón
/// de pruebas, que necesita la respuesta en el momento), consulta de entregas de la empresa de la llamada y, desde el corte
/// (HU #13359), los canales del ambiente para las pantallas del SuperAdmin.
/// </summary>
internal sealed class NotificacionesGrpcService(
    EnvioDeCorreo envio,
    CuentasDeEnvio cuentas,
    NotificacionesDb db,
    CorreoPorCanal porCanal,
    EmailSettings smtp,
    IOptions<RentingChannelOptions> renting,
    EmailTransportDescriptor transporte) : NotificacionesService.NotificacionesServiceBase
{
    public const string Scope = "platform.notificaciones.send";

    public override async Task<EnviarCorreoResponse> EnviarCorreo(EnviarCorreoRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var caller = PlatformServiceCaller.From(context);
        var correo = request.Correo ?? throw Invalido("Falta el correo.");
        if (string.IsNullOrWhiteSpace(correo.DestinatarioEmail) || string.IsNullOrWhiteSpace(correo.Plantilla))
            throw Invalido("El correo necesita destinatario y plantilla.");

        var origen = Origen(caller.ClientId);
        var canal = CorreoMapeo.ACanal(correo.Canal);
        var cuenta = ResolverCuenta(correo, canal, origen);
        var mensaje = CorreoMapeo.AMensaje(correo, caller.TenantId);
        if (correo.HasResponderA)
        {
            if (canal != CanalCorreo.FlitSmtp)
                throw DeRemitente(StatusCode.InvalidArgument, "«responder_a» solo aplica al canal FLIT.");
            mensaje = mensaje with
            {
                ReplyToEmail = ResponderAValido(correo.ResponderA) ?? throw DeRemitente(StatusCode.InvalidArgument, "«responder_a» debe ser una sola dirección de correo válida."),
            };
        }

        var pedido = new PedidoDeEnvio(mensaje, canal, origen, BuzonControlado: EsBuzonDePruebas(request, caller.ClientId), Cuenta: cuenta);
        var (resultado, entregaId) = await envio.EnviarAsync(pedido, context.CancellationToken).ConfigureAwait(false);
        return new EnviarCorreoResponse
        {
            Resultado = CorreoMapeo.AResultado(resultado.Outcome),
            Mensaje = resultado.Message,
            Desviado = resultado.RecipientDiverted,
            EntregaId = entregaId.ToString(),
        };
    }

    public override async Task<ListarEntregasResponse> ListarEntregas(ListarEntregasRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var tenantId = PlatformServiceCaller.From(context).TenantId;
        var tamano = request.TamanoPagina is > 0 and <= 200 ? request.TamanoPagina : 50;
        var pagina = Math.Max(1, request.Pagina);
        var consulta = db.Entregas.AsNoTracking().Where(e => e.TenantId == tenantId);
        var total = await consulta.CountAsync(context.CancellationToken).ConfigureAwait(false);
        var filas = await consulta.OrderByDescending(e => e.OcurridoEn).ThenByDescending(e => e.Id)
            .Skip((pagina - 1) * tamano).Take(tamano).ToListAsync(context.CancellationToken).ConfigureAwait(false);

        var respuesta = new ListarEntregasResponse { Total = total };
        foreach (var e in filas)
        {
            var entrega = new EntregaProto
            {
                Id = e.Id.ToString(),
                Plantilla = e.Plantilla,
                Canal = e.Canal == CanalCorreoCodigos.EmpresaApi ? Canal.EmpresaApi : Canal.FlitSmtp,
                Destinatario = e.Destinatario,
                Enviado = e.Resultado == "enviado",
                Resultado = System.Enum.TryParse<EmailSendOutcome>(e.Desenlace, out var o) ? CorreoMapeo.AResultado(o) : ResultadoEnvio.Unspecified,
                DuracionMs = e.DuracionMs,
                Desviado = e.Desviado,
                OcurridoEn = Timestamp.FromDateTimeOffset(e.OcurridoEn),
                Origen = e.Origen,
            };
            if (e.MotivoFallo is not null)
                entrega.MotivoFallo = e.MotivoFallo;
            respuesta.Entregas.Add(entrega);
        }

        return respuesta;
    }

    public override Task<ListarCanalesResponse> ListarCanales(ListarCanalesRequest request, ServerCallContext context)
    {
        var respuesta = new ListarCanalesResponse();
        respuesta.Canales.Add(Info(Canal.FlitSmtp, porCanal.Disponible(CanalCorreo.FlitSmtp), smtp.DefaultSenderEmail, smtp.DefaultSenderName, transporte.IsConsole));
        respuesta.Canales.Add(Info(Canal.EmpresaApi, porCanal.Disponible(CanalCorreo.EmpresaApi), renting.Value.SendEmailSenderEmail, renting.Value.SendEmailSenderUsername, consola: false));
        return Task.FromResult(respuesta);
    }

    private static CanalInfo Info(Canal canal, bool disponible, string? email, string? nombre, bool consola)
    {
        var info = new CanalInfo { Canal = canal, Disponible = disponible, Consola = consola };
        if (!string.IsNullOrWhiteSpace(email))
            info.RemitenteEmail = email;
        if (!string.IsNullOrWhiteSpace(nombre))
            info.RemitenteNombre = nombre;
        return info;
    }

    /// <summary>
    /// Épica #14915: la cuenta de envío pedida por su clave. Sin clave → null (la del canal, como siempre). Una clave que no
    /// existe, o que este servicio no puede usar, se rechaza: nunca se envía con otra cuenta.
    /// </summary>
    private CuentaDeEnvio? ResolverCuenta(Correo correo, CanalCorreo canal, string origen)
    {
        if (!correo.HasRemitenteClave)
            return null;
        if (canal != CanalCorreo.FlitSmtp)
            throw DeRemitente(StatusCode.InvalidArgument, "«remitente_clave» solo aplica al canal FLIT.");
        var (resultado, cuenta) = cuentas.Resolver(correo.RemitenteClave, origen);
        return resultado switch
        {
            ResolucionCuenta.Valida => cuenta,
            ResolucionCuenta.NoPermitida => throw DeRemitente(StatusCode.PermissionDenied, "Este servicio no puede enviar con esa cuenta de envío."),
            _ => throw DeRemitente(StatusCode.InvalidArgument, "La cuenta de envío pedida no existe en este ambiente."),
        };
    }

    /// <summary>
    /// La dirección de <c>responder_a</c> si es UNA dirección válida (sin lista, nombre visible ni saltos de línea); si no, null.
    /// La misma regla que aplica el transporte SMTP (<see cref="SmtpEmailSender.ResolveReplyTo"/>).
    /// </summary>
    internal static string? ResponderAValido(string valor) =>
        SmtpEmailSender.ResolveReplyTo(new EmailMessage(null, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty) { ReplyToEmail = valor });

    /// <summary>
    /// HU #13881: la exención del desvío (HU #11372) es solo del banco de pruebas de core-api, que lo pide de forma explícita.
    /// Antes valía para todo el que llamara directo, y así los avisos de Comparendos por la API de Renting se saltaban el
    /// desvío al buzón de pruebas en DEV y QA.
    /// </summary>
    internal static bool EsBuzonDePruebas(EnviarCorreoRequest request, string clientId) =>
        request.BuzonDePruebas && Origen(clientId) == OrigenBancoDePruebas;

    /// <summary>El servicio de core-api (cliente <c>svc-tramites</c>), dueño del banco de pruebas de notificaciones.</summary>
    internal const string OrigenBancoDePruebas = "tramites";

    private static string Origen(string clientId) => clientId.StartsWith("svc-", StringComparison.Ordinal) ? clientId["svc-".Length..] : clientId;

    private static RpcException Invalido(string detalle) => new(new Status(StatusCode.InvalidArgument, detalle));

    /// <summary>
    /// Metadata de respuesta que marca un rechazo por la cuenta de envío o el «responder a» (Épica #14915): así quien llama
    /// lo distingue de un token sin permiso o de una llamada mal formada, que no son errores de configuración del remitente.
    /// </summary>
    public const string MotivoRechazoClave = "x-flit-rechazo";

    public const string MotivoRechazoRemitente = "remitente";

    private static RpcException DeRemitente(StatusCode codigo, string detalle) =>
        new(new Status(codigo, detalle), new Metadata { { MotivoRechazoClave, MotivoRechazoRemitente } });
}

/// <summary>Traducción entre el contrato gRPC y los tipos del envío (la usan gRPC y el consumidor de trabajos).</summary>
internal static class CorreoMapeo
{
    public static EmailMessage AMensaje(Correo correo, Guid? tenantId) =>
        new(tenantId, correo.Plantilla, correo.DestinatarioEmail, correo.DestinatarioNombre, correo.Asunto, correo.Html)
        {
            Attachments = [.. correo.Adjuntos.Select(a => new EmailAttachment(a.Nombre, a.ContentType, a.Contenido.ToByteArray()))],
            BccEmails = [.. correo.CopiaOculta],
            ThemeKind = correo.HasTema ? correo.Tema : null,
            ThemeVersion = correo.HasTemaVersion ? correo.TemaVersion : null,
            SenderDisplayName = correo.HasRemitenteNombre ? correo.RemitenteNombre : null,
        };

    public static CanalCorreo ACanal(Canal canal) => canal == Canal.EmpresaApi ? CanalCorreo.EmpresaApi : CanalCorreo.FlitSmtp;

    public static ResultadoEnvio AResultado(EmailSendOutcome outcome) => outcome switch
    {
        EmailSendOutcome.Sent => ResultadoEnvio.Enviado,
        EmailSendOutcome.AuthenticationFailed => ResultadoEnvio.AutenticacionFallida,
        EmailSendOutcome.RecipientRejected => ResultadoEnvio.DestinatarioRechazado,
        EmailSendOutcome.ContentRejected => ResultadoEnvio.ContenidoRechazado,
        EmailSendOutcome.RateLimited => ResultadoEnvio.LimiteAlcanzado,
        EmailSendOutcome.ProviderUnavailable => ResultadoEnvio.ProveedorNoDisponible,
        EmailSendOutcome.TimedOut => ResultadoEnvio.TiempoAgotado,
        EmailSendOutcome.ConfigurationIncomplete => ResultadoEnvio.ConfiguracionIncompleta,
        _ => ResultadoEnvio.Unspecified,
    };
}
