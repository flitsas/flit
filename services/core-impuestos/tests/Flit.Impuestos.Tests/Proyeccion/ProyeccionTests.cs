using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Proyeccion;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Tests.Flota;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Proyeccion;

/// <summary>
/// HU #14959 (G1, G2) — catálogo de tarifas y beneficios por vigencia (solo Super Admin, sin tramos de descuento, fuente obligatoria) y
/// proyección del impuesto del año siguiente con escenarios optimista, base y conservador rotulados como estimación, con el efecto
/// acantilado y 409 si el catálogo no está validado.
/// </summary>
/// <example>
/// <code>
/// var r = MotorProyeccion.Proyectar(catalogo, vehiculos);
/// </code>
/// </example>
public sealed class ProyeccionTests
{
    private const int Anio = 2091;

    private static object Catalogo(string fuente = "Ordenanza 2091", decimal segundoDesde = 50_000_001) => new
    {
        tarifas = new object[]
        {
            new { avaluoDesde = 0, avaluoHasta = 50_000_000, tarifaMilaje = 15, fuente },
            new { avaluoDesde = segundoDesde, avaluoHasta = (decimal?)null, tarifaMilaje = 25, fuente },
        },
        beneficios = new object[] { new { codigo = "ELECTRICO", descripcion = "Vehículo eléctrico", porcentaje = 1, fuente } },
        ipc = new { optimista = 0.03, @base = 0.05, conservador = 0.08 },
        depreciacion = 0.08,
    };

    [Fact]
    public async Task G1_el_super_admin_guarda_el_catalogo_sin_tramos_y_sin_fuente_es_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sa = api.Cliente(api.Token(superAdmin: true, tipoEmpresa: "FLIT"));

        using var r = await sa.PutAsJsonAsync($"/api/v1/impuestos/backoffice/tarifas/{Anio}", Catalogo(), ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        cuerpo.Should().NotContainAny("tramo", "Tramo");
        using var json = JsonDocument.Parse(cuerpo);
        json.RootElement.GetProperty("validado").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("tarifas").GetArrayLength().Should().Be(2);

        using var sinFuente = await sa.PutAsJsonAsync($"/api/v1/impuestos/backoffice/tarifas/{Anio}", Catalogo(fuente: ""), ct);
        sinFuente.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var error = JsonDocument.Parse(await sinFuente.Content.ReadAsStringAsync(ct));
        error.RootElement.GetProperty("code").GetString().Should().Be("FUENTE_REQUERIDA");
        error.RootElement.GetProperty("error").GetString().Should().Be("La fuente es obligatoria");

        foreach (var desde in new[] { 50_000_000m, 60_000_000m })
        {
            using var tramos = await sa.PutAsJsonAsync($"/api/v1/impuestos/backoffice/tarifas/{Anio}", Catalogo(segundoDesde: desde), ct);
            tramos.StatusCode.Should().Be(HttpStatusCode.BadRequest, "50 M solapa y 60 M deja un hueco");
            using var err = JsonDocument.Parse(await tramos.Content.ReadAsStringAsync(ct));
            err.RootElement.GetProperty("code").GetString().Should().Be("TRAMOS_INVALIDOS");
            err.RootElement.GetProperty("error").GetString().Should().Be("Los tramos de avalúo tienen huecos o se solapan.");
        }

        using var admin = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: [Permisos.GerencialVer, Permisos.ConfiguracionEditar], roles: ["admin_impuestos"]))
            .PutAsJsonAsync($"/api/v1/impuestos/backoffice/tarifas/{Anio}", Catalogo(), ct);
        admin.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task G2_catalogo_sin_validar_responde_409_y_validado_da_tres_escenarios()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoResultados.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sa = api.Cliente(api.Token(superAdmin: true, tipoEmpresa: "FLIT"));
        var anio = Anio + 1;
        (await sa.PutAsJsonAsync($"/api/v1/impuestos/backoffice/tarifas/{anio}", Catalogo(), ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var flota = await EntornoFlota.CrearAsync(api, ct, "PRY001");
        await SqlFlota.EjecutarAsync(api, "UPDATE impuestos.placas_compania SET avaluo_ultimo = 40000000, energia = 'COMBUSTION' WHERE tenant_id = @t", ct, ("t", flota.Empresa));
        var admin = api.Cliente(api.Token(empresa: flota.Empresa, permisos: [Permisos.GerencialVer], roles: ["admin_impuestos"]));

        using var sinValidar = await admin.GetAsync($"/api/v1/impuestos/gerencial/proyeccion?anio={anio}", ct);
        sinValidar.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var e = JsonDocument.Parse(await sinValidar.Content.ReadAsStringAsync(ct));
        e.RootElement.GetProperty("code").GetString().Should().Be("CATALOGO_NO_VALIDADO");
        e.RootElement.GetProperty("error").GetString().Should().Be($"El catálogo {anio} no está validado");

        (await sa.PostAsync($"/api/v1/impuestos/backoffice/tarifas/{anio}/validar", null, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        using var r = await admin.GetAsync($"/api/v1/impuestos/gerencial/proyeccion?anio={anio}", ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        using var json = JsonDocument.Parse(cuerpo);
        json.RootElement.GetProperty("rotulo").GetString().Should().Be("Estimación, no es una liquidación");
        json.RootElement.GetProperty("escenarios").EnumerateArray().Select(x => x.GetProperty("escenario").GetString()).Should().Equal("OPTIMISTA", "BASE", "CONSERVADOR");
        json.RootElement.GetProperty("escenarios").EnumerateArray().Select(x => x.GetProperty("nombre").GetString()).Should().Equal("IPC 3 %", "IPC 5 %", "IPC 8 %");
        json.RootElement.GetProperty("totalPlacas").GetInt32().Should().Be(1);

        using var simulado = await admin.GetAsync($"/api/v1/impuestos/gerencial/proyeccion?anio={anio}&ipc=4.5&vehiculosNuevos=10&porcentajeElectricos=30&antiguedad=5%2B", ct);
        var cuerpoSim = await simulado.Content.ReadAsStringAsync(ct);
        simulado.StatusCode.Should().Be(HttpStatusCode.OK, cuerpoSim);
        using var sim = JsonDocument.Parse(cuerpoSim);
        sim.RootElement.GetProperty("escenarios").EnumerateArray().Last().GetProperty("nombre").GetString().Should().Be("IPC 4,5 %");
        sim.RootElement.GetProperty("escenarios").EnumerateArray().Last().GetProperty("placas").GetInt32().Should().Be(10, "la placa sin modelo no entra en 5+; sí los 10 nuevos");
        using var fuera = await admin.GetAsync($"/api/v1/impuestos/gerencial/proyeccion?anio={anio}&ipc=13", ct);
        fuera.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        cuerpo.Should().NotContain("descuento");
    }
}
