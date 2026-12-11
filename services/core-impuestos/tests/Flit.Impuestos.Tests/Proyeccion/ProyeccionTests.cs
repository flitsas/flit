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

    private static object Catalogo(string fuente = "Ordenanza 2091") => new
    {
        tarifas = new object[]
        {
            new { avaluoDesde = 0, avaluoHasta = 50_000_000, tarifaMilaje = 15, fuente },
            new { avaluoDesde = 50_000_000, avaluoHasta = (decimal?)null, tarifaMilaje = 25, fuente },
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
        cuerpo.Should().NotContain("descuento");
    }

    [Fact]
    public void G2_efecto_acantilado_marca_el_cruce_de_rango()
    {
        var catalogo = new CatalogoProyeccion(
            [new TarifaProyeccion(0m, 50_000_000m, 15m), new TarifaProyeccion(50_000_000m, null, 25m)], [], 0.03m, 0.05m, 0.08m, -0.05m);

        var r = MotorProyeccion.Proyectar(catalogo, [new VehiculoProyeccion("CLF001", 49_000_000m, null), new VehiculoProyeccion("LEJ001", 10_000_000m, null)]);

        r.VehiculosAcantilado.Should().ContainSingle().Which.Placa.Should().Be("CLF001");
        r.Escenarios.Select(x => x.Escenario).Should().Equal("OPTIMISTA", "BASE", "CONSERVADOR");
        r.Escenarios.Should().OnlyContain(x => x.Placas == 2 && x.Total > 0);
    }
}
