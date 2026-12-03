using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// Feature B, HU 1 — <c>GET /api/v1/comparendos/comparendos/{id}/seguimiento/pdf</c> sobre la API de verdad con Postgres:
/// alcance (otra empresa 404 con el texto H-2, sin permiso 403, SuperAdmin 200), más de 100 eventos sin corte, orden ascendente,
/// vacío, tope de 5 000 eventos y error de generación H-1.
/// </summary>
public sealed class SeguimientoPdfEndpointTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string TextoH1 = "No se pudo generar el PDF del seguimiento: fallo al armar el archivo.";
    private const string TextoH2 = "No puedes descargar el seguimiento de este comparendo: está fuera de tu alcance.";
    private static readonly string[] Lectura = [Permisos.BandejaVer];

    private static ItemFuente Item(string numero) => new()
    {
        Numero = numero, Placa = "SEG123", FechaImposicion = new DateOnly(2026, 9, 1), FechaNotificacion = new DateOnly(2026, 10, 1), EsFotomulta = true,
        Secretaria = "SECRETARIA DISTRITAL DE MOVILIDAD DE BOGOTA", ValorTotal = 100000m, CodigoInfraccion = "C29",
    };

    private async Task<(Guid Empresa, Guid Comparendo)> PrepararAsync()
    {
        var empresa = Guid.NewGuid();
        var nit = $"9{Random.Shared.Next(10000000, 99999999)}";
        await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar])).PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, TestContext.Current.CancellationToken);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item($"SEG-{Random.Shared.Next(100000, 999999)}")]);
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var id = await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa).Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken));
        return (empresa, id);
    }

    private static string Url(Guid id) => $"/api/v1/comparendos/comparendos/{id}/seguimiento/pdf";

    private Task AgregarEventosAsync(Guid empresa, Guid comparendo, int cantidad) =>
        api.EnDbAsync(async db =>
        {
            var baseT = new DateTimeOffset(2026, 10, 1, 15, 0, 0, TimeSpan.Zero);
            // Se insertan en orden inverso para comprobar que el PDF los ordena del más antiguo al más reciente.
            db.Timeline.AddRange(Enumerable.Range(0, cantidad).Reverse().Select(i => new TimelineEvento
            {
                Id = Guid.CreateVersion7(), TenantId = empresa, ComparendoId = comparendo, Tipo = TipoEventoTimeline.NotaManual, OcurridoEn = baseT.AddMinutes(i),
                ActorTipo = ActorTipo.Usuario, ActorNombre = "operador@empresa.test", Descripcion = $"Evento {i:D5}",
            }));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

    [Fact]
    public async Task Propia_200_PdfConNombreDeArchivoSeguro()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, id) = await PrepararAsync();

        var r = await api.Cliente(new UsuarioDePrueba(empresa, Lectura)).GetAsync(Url(id), ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        r.Content.Headers.ContentDisposition!.FileNameStar.Should().MatchRegex("^seguimiento-[A-Za-z0-9._-]+\\.pdf$");
        DocumentoPdfEndpointTests.DescargaSegura(r);
        (await r.Content.ReadAsByteArrayAsync(ct)).Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
    }

    [Fact]
    public async Task OtraEmpresa_404_ConElTextoH2_YSinPermiso_403_YSuperAdmin_200()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, id) = await PrepararAsync();

        var otra = await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), Lectura)).GetAsync(Url(id), ct);
        otra.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using (var json = JsonDocument.Parse(await otra.Content.ReadAsStringAsync(ct)))
            json.RootElement.GetProperty("detail").GetString().Should().Be(TextoH2);

        (await api.Cliente(new UsuarioDePrueba(empresa, [])).GetAsync(Url(id), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var inexistente = await api.Cliente(new UsuarioDePrueba(empresa, Lectura)).GetAsync(Url(Guid.NewGuid()), ct);
        inexistente.StatusCode.Should().Be(HttpStatusCode.NotFound, "mismo texto y mismo código que otra empresa: no se filtra la existencia");

        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)).GetAsync(Url(id), ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await api.Anonimo().GetAsync(Url(id), ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task MasDeCienEventos_SeLeenTodos_EnOrdenAscendente_SinCorte()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, id) = await PrepararAsync();
        await AgregarEventosAsync(empresa, id, 150);

        // Las consultas del PDF son las de la pantalla (ConsultasSeguimiento); la pantalla solo ENSEÑA los 8 más recientes, el PDF trae todo.
        var eventos = await api.EnDbAsync(db => ConsultasSeguimiento.EventosAsync(db, id, null, recientesPrimero: false, ct));
        eventos.Count.Should().BeGreaterThanOrEqualTo(150, "los 150 más los del ingreso: nada se corta a 100");
        var contenido = SeguimientoPdfConstructor.Construir(new SeguimientoDatos("X", null, null, null, "SinProcesar", null, eventos, [], [], []));
        contenido.Eventos.Select(e => e.Fecha).Should().BeInAscendingOrder();
        var notas = contenido.Eventos.Where(e => e.Detalle?.StartsWith("Evento 0", StringComparison.Ordinal) == true).Select(e => e.Detalle!).ToList();
        notas.Should().HaveCount(150).And.BeInAscendingOrder();

        var r = await api.Cliente(new UsuarioDePrueba(empresa, Lectura)).GetAsync(Url(id), ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var pdf = await r.Content.ReadAsByteArrayAsync(ct);
        Regex.Count(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![A-Za-z])").Should().BeGreaterThan(5);
    }

    [Fact]
    public async Task SinEventosNiCambios_ElPdfSale_ConSinRegistros()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, id) = await PrepararAsync();
        await api.EnDbAsync(async db =>
        {
            await db.Timeline.Where(t => t.ComparendoId == id).ExecuteDeleteAsync(ct);
            await db.ComparendoCambios.Where(x => x.ComparendoId == id).ExecuteDeleteAsync(ct);
        });

        var r = await api.Cliente(new UsuarioDePrueba(empresa, Lectura)).GetAsync(Url(id), ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, "un comparendo sin movimientos no es un error");
        (await api.EnDbAsync(db => ConsultasSeguimiento.EventosAsync(db, id, null, recientesPrimero: false, ct))).Should().BeEmpty();
        (await api.EnDbAsync(db => ConsultasSeguimiento.CambiosAsync(db, id, false, ConsultasSeguimiento.TopeCambios, ct))).Should().BeEmpty();
    }

    [Fact]
    public async Task MasDeCincoMilEventos_H1_NuncaUnPdfParcial()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, id) = await PrepararAsync();
        await AgregarEventosAsync(empresa, id, ConsultasSeguimiento.TopeEventosPdf + 1);

        var r = await api.Cliente(new UsuarioDePrueba(empresa, Lectura)).GetAsync(Url(id), ct);

        r.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        r.Content.Headers.ContentType!.MediaType.Should().NotBe("application/pdf");
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        json.RootElement.GetProperty("detail").GetString().Should().Be(TextoH1);
    }

    [Fact]
    public async Task LaPantalla_SigueIgual_TimelineYCambiosConSuMismoOrdenYTope()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (empresa, id) = await PrepararAsync();
        await AgregarEventosAsync(empresa, id, 12);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Lectura));

        var linea = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{id}/timeline", ct);
        var cambios = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{id}/cambios", ct);

        // La pantalla va del más reciente al más antiguo y conserva sus nombres de propiedad.
        var fechas = linea.EnumerateArray().Select(e => e.GetProperty("ocurridoEn").GetDateTimeOffset()).ToList();
        fechas.Should().BeInDescendingOrder();
        linea[0].EnumerateObject().Select(p => p.Name).Should().Equal("id", "tipo", "ocurridoEn", "actorTipo", "actorNombre", "descripcion", "datos", "relacionadoTipo", "relacionadoId");
        cambios.ValueKind.Should().Be(JsonValueKind.Array);
        var detalle = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{id}", ct);
        detalle.GetProperty("historialContraventor").ValueKind.Should().Be(JsonValueKind.Array);
        detalle.GetProperty("solicitudesCambio").ValueKind.Should().Be(JsonValueKind.Array);
    }
}

/// <summary>La API con un generador de PDF que falla: el endpoint debe responder H-1 y nunca un archivo.</summary>
public sealed class ApiConGeneradorQueFalla : ApiConFuente
{
    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddSingleton<ISeguimientoPdfGenerador>(new GeneradorQueFalla());
    }

    private sealed class GeneradorQueFalla : ISeguimientoPdfGenerador
    {
        public byte[] Generar(SeguimientoContenido contenido, DateTimeOffset generado) => throw new InvalidOperationException("detalle interno con datos del comparendo");
    }
}

public sealed class SeguimientoPdfFalloTests(ApiConGeneradorQueFalla api) : IClassFixture<ApiConGeneradorQueFalla>
{
    [Fact]
    public async Task FalloDelGenerador_500_ConElTextoH1_SinDetalleInterno_NiArchivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid();
        var nit = $"9{Random.Shared.Next(10000000, 99999999)}";
        await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar])).PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, ct);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([new ItemFuente { Numero = $"FAL-{Random.Shared.Next(100000, 999999)}", Placa = "FAL123", FechaImposicion = new DateOnly(2026, 9, 1), EsFotomulta = true, ValorTotal = 1m }]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var id = await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa).Select(c => c.Id).SingleAsync(ct));

        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer])).GetAsync($"/api/v1/comparendos/comparendos/{id}/seguimiento/pdf", ct);

        r.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        r.Content.Headers.ContentType!.MediaType.Should().NotBe("application/pdf");
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        cuerpo.Should().Contain("No se pudo generar el PDF del seguimiento: fallo al armar el archivo.").And.NotContain("detalle interno");
    }
}
