using System.Net;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15186: destinatarios sugeridos para el aviso de recarga, contra Postgres real.</summary>
public sealed class DestinatariosSugeridosTests : BaseEfimera
{
    private async Task<Guid> HabilitacionAsync(string? correoCliente)
    {
        await using var db = NuevoContexto();
        var (servicioId, _) = await Semilla.ServicioAsync(db);
        var h = Habilitacion.Crear(Semilla.ClienteA, "Cliente Uno SAS", servicioId, 900m, 10, new DateOnly(2026, 12, 1), null, correoCliente, "admin-1", Semilla.T0);
        db.Habilitaciones.Add(h);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return h.Id;
    }

    private async Task PlantillaAsync(int umbral, params string[] destinatarios)
    {
        await using var db = NuevoContexto();
        db.PlantillasAviso.Add(PlantillaAviso.Crear(umbral, "Asunto", "<p>Cuerpo</p>", destinatarios, "admin-1", Semilla.T0));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<ResultadoOperacion<DestinatariosSugeridos>> SugeridosAsync(Guid id)
    {
        await using var db = NuevoContexto();
        return await new DestinatariosSugeridosHandler(new AvisosRepositorio(db)).ObtenerAsync(id, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ConContactos_VuelvenSinRepetir_YTodosMarcados()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await HabilitacionAsync("Contacto@cliente.test");
        await PlantillaAsync(80, "operaciones@flit.test", "contacto@cliente.test");
        await PlantillaAsync(100, "operaciones@flit.test", "cartera@flit.test");

        var r = await SugeridosAsync(id);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Destinatarios.Select(d => d.Correo).Should().Equal("contacto@cliente.test", "operaciones@flit.test", "cartera@flit.test");
        r.Valor.Destinatarios.Should().OnlyContain(d => d.Marcado);
    }

    [Fact]
    public async Task SinContactos_VuelveListaVacia()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await HabilitacionAsync(null);

        var r = await SugeridosAsync(id);

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Destinatarios.Should().BeEmpty();
    }

    [Fact]
    public async Task ConMasDeDiez_SeRecortaAlTopeDeLaRecarga()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await HabilitacionAsync("contacto@cliente.test");
        await PlantillaAsync(80, [.. Enumerable.Range(1, 10).Select(i => $"p{i}@flit.test")]);

        var r = await SugeridosAsync(id);

        r.Valor!.Destinatarios.Should().HaveCount(10);
        r.Valor.Destinatarios[0].Correo.Should().Be("contacto@cliente.test");
    }

    [Fact]
    public async Task HabilitacionInexistente_NoSeEncuentra()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        (await SugeridosAsync(Guid.NewGuid())).Estado.Should().Be(EstadoOperacion.NoEncontrado);
    }

    [Fact]
    public async Task PorHttp_SuperAdminLosVe_ElClienteRecibe403_YSinSesion401()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await HabilitacionAsync("contacto@cliente.test");
        await using var app = await AnfitrionDeRecargas.IniciarAsync(ConexionBase, ct);
        var ruta = $"/api/v1/iruc/habilitaciones/{id}/recargas/destinatarios";

        var admin = await app.Cliente(superAdmin: true).GetAsync(ruta, ct);
        var cliente = await app.Cliente(superAdmin: false).GetAsync(ruta, ct);
        var anonimo = await app.Anonimo().GetAsync(ruta, ct);

        admin.StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.Content.ReadAsStringAsync(ct)).Should().Be("""{"destinatarios":[{"correo":"contacto@cliente.test","marcado":true}]}""");
        cliente.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cliente.Content.ReadAsStringAsync(ct)).Should().NotContain("contacto@cliente.test");
        anonimo.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
