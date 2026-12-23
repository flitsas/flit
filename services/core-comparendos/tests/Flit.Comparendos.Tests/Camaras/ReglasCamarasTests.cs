using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Camaras;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Camaras;

/// <summary>DP 2.0 (S3.5): qué se puede afirmar de una cámara. Ante la duda no se afirma nada.</summary>
public sealed class ReglasCamarasTests
{
    private static readonly DateOnly Corte = new(2026, 12, 23);
    private static readonly OrganismoCamara[] Lugar = [new() { Departamento = "VALLE DEL CAUCA", Municipio = "BUGA" }];

    private static DateOnly Dia(string d) => DateOnly.ParseExact(d, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static VeredictoCamara? Evaluar(string dia, string? codigo, params CamaraAutorizada[] suyas) =>
        ReglasCamaras.Evaluar(new HechoCamara(Guid.NewGuid(), Guid.NewGuid(), Dia(dia), codigo), Lugar, suyas, Corte);

    private static CamaraAutorizada Camara(string? aprobada, string? vence, string? prorroga = null, params string[] infracciones) => new()
    {
        Aprobada = aprobada is null ? null : Dia(aprobada), Vence = vence is null ? null : Dia(vence), Prorroga = prorroga is null ? null : Dia(prorroga), Infracciones = [.. infracciones],
    };

    [Theory]
    [InlineData("2019-12-31", VeredictoCamara.FueraDeVigencia)] // un día antes de aprobarse
    [InlineData("2020-01-01", VeredictoCamara.ConUbicaciones)]
    [InlineData("2025-01-01", VeredictoCamara.ConUbicaciones)] // el último día cuenta
    [InlineData("2025-01-02", VeredictoCamara.FueraDeVigencia)]
    [InlineData("2018-12-09", VeredictoCamara.AnteriorAlRegistro)]
    [InlineData("2026-12-22", VeredictoCamara.FueraDeVigencia)]
    [InlineData("2026-12-23", null)] // de ese día la copia todavía no puede decir nada
    public void LaVigencia_IncluyeLosDosExtremos_YFueraDelRegistroNoSeAfirma(string dia, VeredictoCamara? esperado) =>
        Evaluar(dia, "C29", Camara("2020-01-01", "2025-01-01")).Should().Be(esperado);

    [Fact]
    public void LaProrrogaAlarga_YUnaFechaQueFaltaNoCierraNada()
    {
        Evaluar("2025-03-01", "C29", Camara("2020-01-01", "2025-01-01", "2025-06-01")).Should().Be(VeredictoCamara.ConUbicaciones);
        Evaluar("2025-06-02", "C29", Camara("2020-01-01", "2025-01-01", "2025-06-01")).Should().Be(VeredictoCamara.FueraDeVigencia);
        Evaluar("2020-01-01", "C29", Camara(null, "2025-01-01")).Should().Be(VeredictoCamara.ConUbicaciones);
        Evaluar("2026-01-01", "C29", Camara("2020-01-01", null)).Should().Be(VeredictoCamara.ConUbicaciones);
    }

    [Theory]
    [InlineData("C29", VeredictoCamara.ConUbicaciones)]
    [InlineData(" c29 ", VeredictoCamara.ConUbicaciones)]
    [InlineData("C.29", VeredictoCamara.ConUbicaciones)]
    [InlineData("D4", VeredictoCamara.ConUbicaciones)]
    [InlineData("C35", VeredictoCamara.InfraccionNoAutorizada)]
    [InlineData(null, VeredictoCamara.ConUbicaciones)] // sin código no se puede decir que no esté
    [InlineData("SIN DATO", VeredictoCamara.ConUbicaciones)]
    public void LaInfraccion_SeComparaPorSuCodigo(string? codigo, VeredictoCamara esperado) =>
        Evaluar("2024-01-01", codigo, Camara("2020-01-01", "2025-01-01", null, "C29", "D04")).Should().Be(esperado);

    [Fact]
    public void SinUbicaciones_NoFigura_PeroSinCorrespondenciaNoSeAfirmaNada()
    {
        Evaluar("2024-01-01", "C29").Should().Be(VeredictoCamara.SinRegistro);
        Evaluar("2024-01-01", "C29", Camara("2020-01-01", "2025-01-01")).Should().Be(VeredictoCamara.ConUbicaciones, "una lista vacía no restringe");
        ReglasCamaras.Evaluar(new HechoCamara(Guid.NewGuid(), Guid.NewGuid(), Dia("2024-01-01"), "C29"), [], [], Corte).Should().BeNull();
    }

    [Theory]
    [InlineData("Valle del Cauca", "GUADALAJARA DE BUGA", "X", true)]
    [InlineData("VALLE DEL CAUCA", "Buga (Valle)", "X", true)]
    [InlineData("VALLE DEL CAUCA", "BUGALAGRANDE", "X", false)]
    [InlineData("CAUCA", "BUGA", "X", false)]
    public void ElMunicipio_AdmiteLasFormasEnQueSeEscribe(string departamento, string municipio, string solicitante, bool esperado) =>
        (ReglasCamaras.De(Lugar, [new() { Departamento = departamento, Municipio = municipio, Solicitante = solicitante }]).Count == 1).Should().Be(esperado);

    [Fact]
    public void UnOrganismoDepartamental_SoloCuentaLasDeSuEntidadYSuSede()
    {
        var sampues = OrganismosDelRegistro.Filas["70670000"].ToList();
        CamaraAutorizada En(string municipio, string solicitante) => new() { Departamento = "SUCRE", Municipio = municipio, Solicitante = solicitante };
        ReglasCamaras.De(sampues, [En("MORROA", "Secretaría de TRÁNSITO  y Transporte de Sucre"), En("SAMPUES", "OTRA"), En("COROZAL", "INSTITUTO MUNICIPAL")])
            .Select(c => c.Municipio).Should().Equal("MORROA", "SAMPUES");
    }

    [Fact]
    public void ElArchivo_SeLeeAunqueTraigaDatosSueltos()
    {
        const string archivo = """
            {"timestamp": 1798012840.13, "results": [{"departamento": "BOYACA", "municipio": "TUNJA", "tercero_solicitante": null, "fecha_aprobacion": "None", "ubicaciones": [
                {"id": 1, "lista_infracciones": ["C26 (Transitar en vehículos de 35 o más toneladas)", "c15"], "velocidad_maxima_permitida": 60},
                {"id": 2, "lista_infracciones": ["C29", "todas"], "ops_fecha_vencimiento": "21/11/2024", "fecha_radicacion_renovacion": "22/10/2024", "fecha_aprobacion_final": "None"},
                {"id": 3, "ops_fecha_vencimiento": "21/11/2024", "fecha_radicacion_renovacion": "22/11/2024", "fecha_aprobacion_final": "05/02/2025"},
                {"id": "sin número"}, "suelto"]}, {"municipio": "SIN UBICACIONES"}]}
            """;
        var (corte, camaras) = LectorRegistro.Leer(System.Text.Encoding.UTF8.GetBytes(archivo), new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
        corte.Should().Be(new DateTimeOffset(2026, 12, 23, 8, 0, 40, TimeSpan.Zero));
        camaras.Select(c => c.Id).Should().Equal(1, 2, 3);
        camaras[0].Infracciones.Should().Equal("C26", "C15");
        (camaras[0].Aprobada, camaras[0].Vence, camaras[0].Prorroga, camaras[0].Solicitante, camaras[0].VelocidadMaxima).Should().Be((null, null, null, "", "60"));
        camaras[1].Infracciones.Should().BeEmpty("no se sabe qué quiere decir «todas», así que no se puede decir que una infracción no esté");
        camaras[1].Prorroga.Should().Be(new DateOnly(2026, 12, 23), "pidió renovar y todavía no le contestan");
        camaras[2].Prorroga.Should().BeNull("lo pidió cuando ya había vencido");
    }

    [Fact]
    public void LaCorrespondencia_UsaCodigosDeNuestroCatalogo_SinRepetir_YDejaFueraLosDudosos()
    {
        using var doc = JsonDocument.Parse(typeof(OrganismosDelRegistro).Assembly.GetManifestResourceStream(
            typeof(OrganismosDelRegistro).Assembly.GetManifestResourceNames().Single(n => n.EndsWith("organismos-transito.json", StringComparison.Ordinal)))!);
        var lista = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement : doc.RootElement.EnumerateObject().First(p => p.Value.ValueKind == JsonValueKind.Array).Value;
        var catalogo = lista.EnumerateArray().Select(o => o.GetProperty("codigo").GetString()!).ToHashSet();
        var filas = OrganismosDelRegistro.Filas;

        filas.Select(f => f.Key).Except(catalogo).Should().BeEmpty();
        catalogo.Except(filas.Select(f => f.Key)).Should().BeEquivalentTo(["19100000", "50313000", "52480000", "52612000", "88001000"], "ahí el nombre no alcanza para afirmar nada");
        filas.Should().OnlyContain(f => f.Select(x => $"{x.Departamento}|{x.Municipio}|{x.Solicitante}").Distinct().Count() == f.Count());
        filas["18256000"].Should().ContainSingle(f => f.Departamento == "CAQUETA" && f.Municipio == null, "nuestro catálogo dice «Florencia» en El Paujil");
        filas["76020000"].Should().Contain(f => f.Departamento == "VALLE DEL CAUCA" && f.Municipio == "ALCALA", "y «Bogotá» en Alcalá");
    }
}
