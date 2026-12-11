using Flit.Impuestos.Api.Modulos.Libro;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Flota;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 (E4) — atributos de flota proyectados en <c>placas_compania</c> desde el resultado del portal (<c>vehicle.*</c>) y desde
/// el RUNT (<c>informacionGeneral</c>), con la bandera de G-12: sin ella, el RUNT no se proyecta. Un dato ausente nunca es 0.
/// </summary>
/// <example>
/// <code>
/// ProyectorAtributosFlota.DesdeResultado(placa, LectorResultado.DesdeConsulta(json)!, ahora);
/// ProyectorAtributosFlota.DesdeRunt(placa, cuerpoRunt, ahora, habilitado: true);
/// </code>
/// </example>
public sealed class AtributosFlotaTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);

    private static string Consulta(string vehiculo, string status = "con_deuda", string periodos = "[]", string? motivo = null) =>
        "{\"id\":\"c-1\",\"status\":\"succeeded\",\"attempt\":1,\"result\":{\"status\":\"" + status + "\","
        + (motivo is null ? string.Empty : "\"statusReason\":{\"code\":\"" + motivo + "\"},")
        + "\"department\":{\"code\":\"05\",\"name\":\"Antioquia\"},\"vehicle\":" + vehiculo + ",\"pendingPeriods\":" + periodos + "}}";

    private const string CuerpoRunt =
        """{"informacionGeneral":{"claseVehiculo":"CAMIONETA","modelo":"2019","fechaMatricula":"15/03/2019","tipoCombustible":"GASOLINA","tipoServicio":"Particular"}}""";

    [Fact]
    public void E4_proyeccion_de_atributos_desde_el_portal_y_el_runt()
    {
        var placa = new PlacaCompania { Placa = "ABC123" };
        var r = LectorResultado.DesdeConsulta(Consulta("""{"fuelType":"HÍBRIDO","class":"CAMIONETA","serviceType":"PARTICULAR","model":2019,"appraisal":95000000}"""))!;

        ProyectorAtributosFlota.DesdeResultado(placa, r, Ahora);
        ProyectorAtributosFlota.DesdeRunt(placa, CuerpoRunt, Ahora, habilitado: true).Should().BeTrue();

        placa.Energia.Should().Be("HIBRIDO", "el combustible del portal es híbrido y el del RUNT no lo contradice con eléctrico");
        placa.CombustibleRunt.Should().Be("GASOLINA");
        placa.ModeloAnio.Should().Be(2019);
        placa.FechaMatricula.Should().Be(new DateOnly(2019, 3, 15));
        placa.Servicio.Should().Be("PARTICULAR");
        placa.Clase.Should().Be("CAMIONETA");
        placa.DepartamentoMatricula.Should().Be("05");
        placa.AvaluoUltimo.Should().Be(95_000_000m);
        placa.AvaluoFuente.Should().Be("PORTAL");
        placa.AtributosActualizadosEn.Should().Be(Ahora);
    }

    [Fact]
    public void E4_dato_ausente_conserva_el_anterior_o_queda_null_nunca_cero()
    {
        var conAnterior = new PlacaCompania { Placa = "ABC123", AvaluoUltimo = 50_000_000m, AvaluoFuente = "PORTAL" };
        var sinAnterior = new PlacaCompania { Placa = "XYZ987" };
        var r = LectorResultado.DesdeConsulta(Consulta("""{"fuelType":null,"appraisal":null}"""))!;

        ProyectorAtributosFlota.DesdeResultado(conAnterior, r, Ahora);
        ProyectorAtributosFlota.DesdeResultado(sinAnterior, r, Ahora);

        conAnterior.AvaluoUltimo.Should().Be(50_000_000m);
        conAnterior.AvaluoFuente.Should().Be("PORTAL");
        sinAnterior.AvaluoUltimo.Should().BeNull();
        sinAnterior.AvaluoFuente.Should().BeNull();
        sinAnterior.Energia.Should().BeNull();
    }

    [Fact]
    public void E4_sin_avaluo_del_vehiculo_toma_el_de_la_vigencia_mas_reciente()
    {
        var placa = new PlacaCompania { Placa = "ABC123" };
        var r = LectorResultado.DesdeConsulta(Consulta("""{"appraisal":null}""",
            periodos: """[{"period":2025,"appraisal":41000000,"totalToPay":900000},{"period":2026,"appraisal":40000000,"totalToPay":884000}]"""))!;

        ProyectorAtributosFlota.DesdeResultado(placa, r, Ahora);

        placa.AvaluoUltimo.Should().Be(40_000_000m);
        placa.AvaluoFuente.Should().Be("VIGENCIA");
    }

    [Fact]
    public void E4_bandera_apagada_no_proyecta_el_runt()
    {
        var placa = new PlacaCompania { Placa = "ABC123" };

        ProyectorAtributosFlota.DesdeRunt(placa, CuerpoRunt, Ahora, habilitado: false).Should().BeFalse();

        placa.FechaMatricula.Should().BeNull();
        placa.CombustibleRunt.Should().BeNull();
        placa.ModeloAnio.Should().BeNull();
        placa.AtributosActualizadosEn.Should().BeNull();
    }

    [Fact]
    public void E4_traslado_o_cancelacion_deja_la_placa_inactiva()
    {
        var placa = new PlacaCompania { Placa = "ABC123" };
        var r = LectorResultado.DesdeConsulta(Consulta("null", status: "sin_obligacion", motivo: "cancelado_o_trasladado"))!;

        ProyectorAtributosFlota.DesdeResultado(placa, r, Ahora);

        placa.Activa.Should().BeFalse();
    }

    [Theory]
    [InlineData("GASOLINA", "COMBUSTION")]
    [InlineData("Diésel", "COMBUSTION")]
    [InlineData("GAS GASOLINA", "COMBUSTION")]
    [InlineData("Híbrido gasolina eléctrico", "HIBRIDO")]
    [InlineData("ELECTRICO", "ELECTRICO")]
    [InlineData("HIDROGENO", "OTRO")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void E4_energia_normalizada(string? combustible, string? esperada) =>
        AtributosVehiculo.Energia(combustible).Should().Be(esperada);

    [Theory]
    [InlineData(2026, "0-5")]
    [InlineData(2021, "0-5")]
    [InlineData(2020, "6-10")]
    [InlineData(2010, "11-20")]
    [InlineData(2005, "21+")]
    public void E4_antiguedad_por_modelo(int modelo, string rango) =>
        AtributosVehiculo.RangoAntiguedad(modelo, 2026).Should().Be(rango);
}
