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
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0 (piezas S2.2 y S2.3): con qué texto se arma una carta y cómo se pone al día el de FLIT.</summary>
public sealed class CartasDpCompositorTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SolicitudCarta Solicitud(Guid empresa) => CartasDpTextoTests.Solicitud(CartasDpTextoTests.Renglon(1, "FG", "C35", "2026-10-09")) with { TenantId = empresa };

    private async Task<T> ConCompositorAsync<T>(Func<ICompositorCarta, Task<T>> f)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        return await f(scope.ServiceProvider.GetRequiredService<ICompositorCarta>());
    }

    private Task<Guid> VersionAsync(Guid empresa, EstadoTextoDp estado) => api.EnDbAsync(async db =>
    {
        var v = new TextoDpVersion { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = (int)estado + 1, Estado = estado, Contenido = TextosDpSemilla.Contenido().AJson(), CreadoEn = api.Reloj.Ahora };
        db.TextosDpVersion.Add(v);
        await db.SaveChangesAsync(Ct);
        return v.Id;
    });

    [Fact(DisplayName = "Un borrador sirve para la vista previa y para nada más; lo retirado vuelve a armar lo que ya salió")]
    public async Task Texto_BorradorSoloEnVistaPrevia()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        var borrador = await VersionAsync(empresa, EstadoTextoDp.Borrador);
        var retirada = await VersionAsync(empresa, EstadoTextoDp.Retirada);
        var s = Solicitud(empresa);

        (await ConCompositorAsync(c => c.CartaAsync(s with { TextoVersionId = borrador, VistaPrevia = true }, Ct))).TextoVersionId.Should().Be(borrador);
        (await FluentActions.Awaiting(() => ConCompositorAsync(c => c.CartaAsync(s with { TextoVersionId = borrador }, Ct))).Should().ThrowAsync<ReglaException>()).Which.Codigo.Should().Be("TEXTO_SIN_APROBAR");
        (await ConCompositorAsync(c => c.CartaAsync(s with { TextoVersionId = retirada }, Ct))).TextoVersionId.Should().Be(retirada);
    }

    [Fact(DisplayName = "El borrador de FLIT no existe para las empresas, ni en la vista previa")]
    public async Task Texto_BorradorDeFlit_404()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        var deFlit = await api.EnDbAsync(async db =>
        {
            var v = new TextoDpVersion { Id = Guid.CreateVersion7(), NumeroVersion = 99, Estado = EstadoTextoDp.Borrador, Contenido = TextosDpSemilla.Contenido().AJson(), CreadoEn = api.Reloj.Ahora };
            db.TextosDpVersion.Add(v);
            await db.SaveChangesAsync(Ct);
            return v.Id;
        });
        try
        {
            (await FluentActions.Awaiting(() => ConCompositorAsync(c => c.CartaAsync(Solicitud(empresa) with { TextoVersionId = deFlit, VistaPrevia = true }, Ct))).Should().ThrowAsync<ReglaException>())
                .Which.Status.Should().Be(404);
        }
        finally
        {
            await api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.Id == deFlit).ExecuteDeleteAsync(Ct));
        }
    }

    [Fact(DisplayName = "El texto de otra empresa no existe para esta")]
    public async Task Texto_DeOtraEmpresa_404()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ajena = await VersionAsync(await EmpresaAsync(api, dp: true), EstadoTextoDp.Aprobada);

        (await FluentActions.Awaiting(() => ConCompositorAsync(c => c.CartaAsync(Solicitud(Guid.NewGuid()) with { TextoVersionId = ajena, VistaPrevia = true }, Ct))).Should().ThrowAsync<ReglaException>())
            .Which.Status.Should().Be(404);
    }

    [Fact(DisplayName = "El correo y la insistencia salen del mismo texto y con el marco de la empresa, y el pie no dice que no respondan")]
    public async Task CorreoEInsistencia_ConSuMarco()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        var s = Solicitud(empresa);
        var i = new SolicitudInsistencia(s, "IDP-1", 1, new DateOnly(2027, 1, 20), "Correo electrónico", new DateOnly(2026, 12, 23), null, new DateOnly(2027, 1, 18), 2, [], 1);

        var correo = await ConCompositorAsync(c => c.CorreoCartaAsync(s, Ct));
        correo.Asunto.Should().StartWith("Derecho de petición DP-2026-000001");
        correo.Html.Should().StartWith("<!doctype html>").And.Contain("flit-banner-correo.png").And.Contain("Persona de Prueba");
        (await ConCompositorAsync(c => c.CorreoInsistenciaAsync(i, Ct))).Asunto.Should().StartWith("Insistencia IDP-1");
        (await ConCompositorAsync(c => c.InsistenciaAsync(i, Ct))).Pdf.Take(4).Should().Equal("%PDF"u8.ToArray());

        // Una empresa con su propia API de correo sigue con el marco de FLIT; el de Renting es solo de Renting.
        await ConApiPropiaAsync(empresa, NitGestora);
        (await ConCompositorAsync(c => c.CorreoCartaAsync(s, Ct))).Html.Should().Contain("flit-banner-correo.png").And.NotContain("renting-cabecera");
        await ConApiPropiaAsync(empresa, CanalDeTramites.NitRenting);
        // Los dos piden contestar: el pie no puede decir «no lo respondas».
        foreach (var renting in new[] { await ConCompositorAsync(c => c.CorreoCartaAsync(s, Ct)), await ConCompositorAsync(c => c.CorreoInsistenciaAsync(i, Ct)) })
            renting.Html.Should().Contain("renting-cabecera-dp.jpg").And.NotContain("flit-banner").And.Contain(">Gestora de prueba</p>").And.NotContain("no lo respondas");

        // El membrete de correo que publicó la empresa manda sobre los dos marcos, y con el canal de Renting no se menciona a FLIT.
        await api.EnDbAsync(async db =>
        {
            db.MembretesEmpresa.Add(new MembreteEmpresa { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoMembrete.Publicado, ColorCorreo = "#7A1F3D", ClavePublica = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora });
            return await db.SaveChangesAsync(Ct);
        });
        foreach (var propio in new[] { await ConCompositorAsync(c => c.CorreoCartaAsync(s, Ct)), await ConCompositorAsync(c => c.CorreoInsistenciaAsync(i, Ct)) })
            propio.Html.Should().Contain("#7A1F3D").And.NotContain("renting-cabecera").And.NotContain("flit-banner").And.NotContain("soporte@flitsas.com").And.Contain(">Gestora de prueba</p>").And.NotContain("no lo respondas");
    }

    /// <summary>La empresa tiene «API Renting cliente» en Trámites. Lo que decide el marco se guarda al pedir su configuración, como al preparar una carta.</summary>
    private async Task ConApiPropiaAsync(Guid empresa, string nit)
    {
        api.Empresas.Agregar(empresa, "Gestora de prueba", nit, CanalCorreo.EmpresaApi);
        // Los canales se guardan unos minutos: si otra prueba ya los leyó, esta empresa no estaría.
        api.App.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove(CanalDeTramites.ClaveCache);
        await using var scope = api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<Capacidades>().DeAsync(empresa, Ct);
    }

    [Theory(DisplayName = "La semilla pone al día la versión 1 de FLIT solo si nadie la ha tocado")]
    [InlineData(EstadoTextoDp.Borrador, null, null, true)]
    [InlineData(EstadoTextoDp.Aprobada, "Modo simulado", null, true)]
    [InlineData(EstadoTextoDp.Aprobada, "Persona de Prueba", "aprobo", false)]
    [InlineData(EstadoTextoDp.Borrador, null, "edito", false)]
    public async Task Semilla_NoPisaLoDeUnaPersona(EstadoTextoDp estado, string? aprobadaPor, string? persona, bool seActualiza)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var bloques = await api.EnDbAsync(async db =>
        {
            var v = await db.TextosDpVersion.SingleAsync(x => x.TenantId == null, Ct);
            (v.Estado, v.AprobadaPorNombre, v.Contenido) = (estado, aprobadaPor, """{"argumentos":[],"bloques":{"carta.despedida":"Viejo"}}""");
            (v.AprobadaPor, v.ActualizadoPor) = (persona == "aprobo" ? Guid.NewGuid() : null, persona == "edito" ? Guid.NewGuid() : null);
            await db.SaveChangesAsync(Ct);
            await TextosDpSemilla.SembrarAsync(db, api.Reloj.Ahora, simulacion: false, Ct);
            await db.SaveChangesAsync(Ct);
            var quedo = ContenidoTextoJson.Leer(v.Contenido).Bloques;
            (v.Estado, v.AprobadaPorNombre, v.AprobadaPor, v.ActualizadoPor, v.Contenido) = (EstadoTextoDp.Aprobada, "Modo simulado", null, null, TextosDpSemilla.Contenido().AJson());
            await db.SaveChangesAsync(Ct);
            return quedo;
        });

        (bloques["carta.despedida"] == "Atentamente,").Should().Be(seActualiza);
    }
}
