using System.Collections.Concurrent;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Transporte que guarda lo que se le pide enviar, por destinatario.</summary>
public sealed class EnvioCapturado : IEnvioCorreo
{
    public ConcurrentDictionary<string, CorreoParaEnviar> Enviados { get; } = new(StringComparer.Ordinal);

    public Task<ResultadoEnvioCorreo> EnviarAsync(Guid? tenantId, CorreoParaEnviar correo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        Enviados[correo.DestinatarioEmail] = correo;
        return Task.FromResult(new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, Guid.NewGuid().ToString()));
    }
}

public sealed class ApiConRemitenteDp : ApiConFuente
{
    public EnvioCapturado Envio { get; } = new();

    protected override IDictionary<string, string?> Configuracion() =>
        new Dictionary<string, string?> { [RemitenteDp.ClaveConfiguracion] = "tramitesvehiculos" };

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddScoped<IEnvioCorreo>(_ => Envio);
    }
}

/// <summary>
/// Épica #14915 — el DP al organismo sale desde la cuenta de envío de los DP («tramitesvehiculos») y con «responder a» el
/// correo de respuesta de la empresa; el canal de la empresa y los demás correos salen como siempre.
/// </summary>
public sealed class RemitenteDpTests(ApiConRemitenteDp api) : IClassFixture<ApiConRemitenteDp>
{
    [Fact]
    public async Task ElDpPorElCanalFlit_PideLaCuentaDeLosDp_YResponderAlCorreoDeLaEmpresa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConRespuestaAsync("respuestas@gestora.test");

        var enviado = await DespacharAsync(empresa, TipoComunicacion.DpOt, CanalCorreo.FlitSmtp, "dp-flit@movilidad.test");

        enviado.RemitenteClave.Should().Be("tramitesvehiculos");
        enviado.ResponderA.Should().Be("respuestas@gestora.test");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("no es un correo")]
    public async Task SinCorreoDeRespuestaValido_ResponderAlDeLosDp(string? correoRespuesta)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConRespuestaAsync(correoRespuesta);

        var enviado = await DespacharAsync(empresa, TipoComunicacion.DpOt, CanalCorreo.FlitSmtp, $"dp-defecto-{Guid.NewGuid():N}@movilidad.test");

        enviado.RemitenteClave.Should().Be("tramitesvehiculos");
        enviado.ResponderA.Should().Be(RemitenteDp.ResponderAPorDefecto);
    }

    [Fact]
    public async Task ElDpPorLaApiDeLaEmpresa_NoPideCuentaNiResponderA()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConRespuestaAsync("respuestas@gestora.test");

        var enviado = await DespacharAsync(empresa, TipoComunicacion.DpOt, CanalCorreo.EmpresaApi, "dp-api@movilidad.test");

        enviado.RemitenteClave.Should().BeNull();
        enviado.ResponderA.Should().BeNull();
    }

    [Fact]
    public async Task OtrosCorreos_SalenComoSiempre()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConRespuestaAsync("respuestas@gestora.test");

        var enviado = await DespacharAsync(empresa, TipoComunicacion.AlertaSinRepresentante, CanalCorreo.FlitSmtp, "alerta@gestora.test");

        enviado.RemitenteClave.Should().BeNull();
        enviado.ResponderA.Should().BeNull();
    }

    // ── Regla pura (sin base de datos) ──

    [Theory]
    [InlineData("respuestas@empresa.com", null, "respuestas@empresa.com")]
    [InlineData(null, null, "tramitesvehiculos@flitsas.com")]
    [InlineData("no es correo", null, "tramitesvehiculos@flitsas.com")]
    [InlineData(null, "otro@flitsas.com", "otro@flitsas.com")]
    [InlineData(null, "", null)]
    public void CorreoDeRespuesta_DelDp_EmpresaLuegoBuzonDeRespuestas(string? empresa, string? configurado, string? esperado)
    {
        var config = configurado is null ? Config() : Config((RemitenteDp.ResponderAConfiguracion, configurado));
        RemitenteDp.CorreoDeRespuesta(empresa, config).Should().Be(esperado,
            "el texto del DP debe decirle al organismo que responda al buzón que se lee, no al representante legal");
    }

    [Fact]
    public void SinRemitenteClaveConfigurada_ElDpSalePorLaCuentaDeSiempre_PeroConResponderA()
    {
        var (clave, responderA) = RemitenteDp.Para(TipoComunicacion.DpOt, CanalCorreo.FlitSmtp, null, Config());

        clave.Should().BeNull("vacía por defecto: desplegar antes de configurar la cuenta no rompe el envío");
        responderA.Should().Be(RemitenteDp.ResponderAPorDefecto);
    }

    [Fact]
    public void ResponderAConfiguradoVacio_ApagaElResponderA() =>
        RemitenteDp.Para(TipoComunicacion.DpOt, CanalCorreo.FlitSmtp, null, Config((RemitenteDp.ResponderAConfiguracion, ""))).ResponderA.Should().BeNull();

    [Theory]
    [InlineData("a@b.test", "a@b.test")]
    [InlineData(" a@b.test ", "a@b.test")]
    [InlineData("a@b.test, c@d.test", null)]
    [InlineData("a@b.test;c@d.test", null)]
    [InlineData("Nombre <a@b.test>", null)]
    [InlineData("a@b.test\r\nBcc: x@y.test", null)]
    [InlineData("", null)]
    public void UnaDireccion_SoloUnaYValida(string valor, string? esperado) => RemitenteDp.UnaDireccion(valor).Should().Be(esperado);

    private static IConfiguration Config(params (string Clave, string Valor)[] valores) =>
        new ConfigurationBuilder().AddInMemoryCollection(valores.ToDictionary(v => v.Clave, v => (string?)v.Valor)).Build();

    // ── Apoyo ──

    private async Task<Guid> EmpresaConRespuestaAsync(string? correoRespuesta)
    {
        var empresa = await EmpresaAsync(api, dp: true);
        await api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == empresa)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.CorreoRespuesta, correoRespuesta), TestContext.Current.CancellationToken));
        return empresa;
    }

    /// <summary>Registra un correo por el Centro de Mensajes y lo despacha; devuelve lo que llegó al transporte.</summary>
    private async Task<CorreoParaEnviar> DespacharAsync(Guid empresa, TipoComunicacion tipo, CanalCorreo canal, string destinatario)
    {
        var ct = TestContext.Current.CancellationToken;
        Guid id;
        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            var registrados = await scope.ServiceProvider.GetRequiredService<ServicioCorreo>().RegistrarAsync(new CorreoNuevo
            {
                TenantId = empresa,
                Tipo = tipo,
                Plantilla = $"comparendos.prueba_{tipo}",
                Para = [new Destinatario(destinatario)],
                Asunto = "Prueba",
                Html = "<p>Prueba</p>",
                Canal = canal,
            }, ct);
            await db.SaveChangesAsync(ct);
            id = registrados.Single().Id;
        }

        await api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharAsync(id, ct);
        return api.Envio.Enviados[destinatario];
    }
}
