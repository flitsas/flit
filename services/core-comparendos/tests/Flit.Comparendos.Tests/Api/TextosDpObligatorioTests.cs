using System.Net;
using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Dp;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0 (S2.6): sin un texto aprobado no sale ninguna carta con argumentos, ni a mano; un borrador no cuenta.</summary>
public sealed class TextosDpObligatorioTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    [Fact(DisplayName = "Con solo borradores no se envía, ni se arma el documento ni el correo; cuando la empresa aprueba el suyo, sale con él")]
    public async Task SinTextoAprobado_NoSaleNada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("OBLIGATORIO", 1);
        var borrador = new TextoDpVersion { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoTextoDp.Borrador, Contenido = TextosDpSemilla.Contenido().AJson(), CreadoEn = Api.Reloj.Ahora };
        await Api.EnDbAsync(async db =>
        {
            await db.TextosDpVersion.Where(v => v.TenantId == null).ExecuteUpdateAsync(u => u.SetProperty(v => v.Estado, EstadoTextoDp.Borrador), Ct);
            db.TextosDpVersion.Add(borrador);
            return await db.SaveChangesAsync(Ct);
        });

        var envio = await EnviarAsync(cliente, ids);
        envio.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await envio.Content.ReadAsStringAsync(Ct)).Should().Contain("SIN_TEXTO_APROBADO");
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(0);

        // La misma regla está en quien arma el documento: vale para la insistencia, el automático y cualquier otro que lo use.
        var s = CartasDpTextoTests.Solicitud(CartasDpTextoTests.Renglon(1, "FG", "C35", "2026-10-09")) with { TenantId = empresa };
        var i = new SolicitudInsistencia(s, "IDP-1", 1, new DateOnly(2027, 1, 20), "Correo electrónico", s.Fecha, null, new DateOnly(2027, 1, 18), 2, [], 1);
        (string Que, Func<ICompositorCarta, Task> Armar)[] documentos =
        [
            ("carta", c => c.CartaAsync(s, Ct)), ("vista previa", c => c.CartaAsync(s with { VistaPrevia = true }, Ct)), ("correo", c => c.CorreoCartaAsync(s, Ct)),
            ("insistencia", c => c.InsistenciaAsync(i, Ct)), ("correo de insistencia", c => c.CorreoInsistenciaAsync(i, Ct)),
        ];
        await using var scope = Api.App.Services.CreateAsyncScope();
        var compositor = ActivatorUtilities.CreateInstance<CompositorCarta>(scope.ServiceProvider);
        foreach (var (que, armar) in documentos)
            (await FluentActions.Awaiting(() => armar(compositor)).Should().ThrowAsync<ReglaException>(que)).Which.Codigo.Should().Be("SIN_TEXTO_APROBADO", que);

        var abogado = Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.DpGenerar, Permisos.DpTextos]));
        var leido = (await JsonAsync(await abogado.GetAsync($"{Raiz}/textos-dp/versiones/{borrador.Id}", Ct))).GetProperty("version").GetProperty("revision").GetString();
        (await abogado.PostAsJsonAsync($"{Raiz}/textos-dp/borrador/aprobar", new { nota = "Primera de la empresa.", revision = leido }, Ct)).EnsureSuccessStatusCode();
        var (carta, _) = await CrearAsync(cliente, ids);
        (await LeerAsync(carta)).Carta.TextoVersionId.Should().Be(borrador.Id);
    }
}
