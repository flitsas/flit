using Flit.Infrastructure.Email;
using Flit.Modules.Security.Domain.Auth;
using Flit.Notificaciones.Api.Envio;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Notificaciones.Tests;

/// <summary>Épica #14915 — cuentas de envío por clave y Reply-To, sin red ni base de datos.</summary>
public sealed class CuentasDeEnvioTests
{
    private static CuentasDeEnvio Cuentas(params (string Clave, string Valor)[] extra)
    {
        var datos = new Dictionary<string, string?>
        {
            ["Notificaciones:Remitentes:tramitesvehiculos:Email"] = "tramitesvehiculos@prueba.test",
            ["Notificaciones:Remitentes:tramitesvehiculos:Clave"] = "no-es-una-clave",
            ["Notificaciones:Remitentes:tramitesvehiculos:Host"] = "smtp.prueba.test",
            ["Notificaciones:Remitentes:tramitesvehiculos:Origenes:0"] = "comparendos",
            ["Notificaciones:Remitentes:sinorigenes:Email"] = "otra@prueba.test",
            ["Notificaciones:Remitentes:sinorigenes:Host"] = "smtp.prueba.test",
        };
        foreach (var (k, v) in extra)
            datos[k] = v;
        return new CuentasDeEnvio(new ConfigurationBuilder().AddInMemoryCollection(datos).Build());
    }

    [Fact]
    public void LaCuentaSeLeeDeLaConfiguracion_ConValoresPorDefectoDeOffice365()
    {
        var (resultado, cuenta) = Cuentas().Resolver("TramitesVehiculos", "comparendos");

        resultado.Should().Be(ResolucionCuenta.Valida, "la clave no distingue mayúsculas");
        cuenta!.Smtp.Should().BeEquivalentTo(new { Host = "smtp.prueba.test", Port = 587, UseStartTls = true, DefaultSenderEmail = "tramitesvehiculos@prueba.test" });
    }

    [Theory]
    [InlineData("no-existe")]
    [InlineData("tramitesvehiculos@flitsas.com")]
    [InlineData("")]
    [InlineData("../x")]
    public void ClaveDesconocida(string clave) =>
        Cuentas().Resolver(clave, "comparendos").Resultado.Should().Be(ResolucionCuenta.Desconocida);

    [Fact]
    public void OtroServicio_NoPuedeUsarLaCuenta() =>
        Cuentas().Resolver("tramitesvehiculos", "tramites").Resultado.Should().Be(ResolucionCuenta.NoPermitida);

    [Fact]
    public void UnaCuentaSinOrigenes_NoLaPuedeUsarNadie() =>
        Cuentas().Resolver("sinorigenes", "comparendos").Resultado.Should().Be(ResolucionCuenta.NoPermitida);

    [Theory]
    [InlineData("respuestas@prueba.test", "respuestas@prueba.test")]
    [InlineData("  respuestas@prueba.test ", "respuestas@prueba.test")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("no es un correo", null)]
    [InlineData("a@prueba.test, b@prueba.test", null)]
    [InlineData("a@prueba.test;b@prueba.test", null)]
    [InlineData("Nombre <a@prueba.test>", null)]
    [InlineData("a@prueba.test\r\nBcc: x@prueba.test", null)]
    public void ReplyTo_SoloUnaDireccionValida(string? valor, string? esperado) =>
        SmtpEmailSender.ResolveReplyTo(new EmailMessage(null, "t", "x@prueba.test", "X", "s", "h") { ReplyToEmail = valor }).Should().Be(esperado);
}

/// <summary>JULES (Épica #14915): con el canal FLIT en consola, lo pedido por una cuenta se escribe en el log y no sale.</summary>
public sealed class TransporteConsolaDeCuentaTests
{
    [Fact]
    public async Task EnConsola_LaCuentaNoAbreSmtp_SoloEscribeEnElLog()
    {
        var consola = new ConsolaFalsa();
        var cuenta = new CuentaDeEnvio("tramitesvehiculos", new EmailSettings { Host = "smtp.real.test", DefaultSenderEmail = "x@prueba.test" }, new HashSet<string>());
        var mensaje = new EmailMessage(null, "t", "organismo@prueba.test", "OT", "s", "h");

        var r = await new TransporteConsolaDeCuenta(consola).SendAsync(cuenta, mensaje, TestContext.Current.CancellationToken);

        r.Success.Should().BeTrue();
        consola.Mensajes.Should().ContainSingle().Which.Should().BeSameAs(mensaje);
    }

    private sealed class ConsolaFalsa : IEmailSender
    {
        public List<EmailMessage> Mensajes { get; } = [];

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Mensajes.Add(message);
            return Task.FromResult(EmailSendResult.Sent);
        }
    }
}
