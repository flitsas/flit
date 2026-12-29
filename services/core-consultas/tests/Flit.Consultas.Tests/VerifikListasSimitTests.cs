using System.Text.Json;
using Flit.Consultas.Api.Comparendos;
using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>
/// Frente 7 (épica #15065): las tres listas del paquete SIMIT de Verifik y la consulta de resoluciones de V1.
/// Mapeo directo, sin red ni base de datos.
/// </summary>
public sealed class VerifikListasSimitTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static ProveedorVerifikSimit.Paquete? Leer(string json) =>
        ProveedorVerifikSimit.LeerPaquete(JsonSerializer.Deserialize<VerifikSimitResponse>(json, Web)!.Data);

    [Fact]
    public void MultasVaciaConOtrasListasLlenas_NoEsError_YCadaItemTraeSuLista()
    {
        var p = Leer("""
            {"data":{"multas":[],
              "comparendos":[{"numeroComparendo":"110010002222","placa":"BBB210","valorPagar":1208200,"estadoComparendo":"Pendiente"}],
              "resoluciones":[{"numeroComparendo":"760010003333","resoluciones":"R-77","fechaResolucion":"01/02/2026","secretarias":"Cali","total":"2.500.000"}]}}
            """);

        p.Should().NotBeNull();
        p!.Comparendos.Select(c => (c.Numero, c.ListaOrigen)).Should().BeEquivalentTo([("110010002222", "comparendos"), ("760010003333", "resoluciones")]);
        var r = p.Comparendos.Single(c => c.ListaOrigen == "resoluciones");
        (r.NumeroResolucion, r.FechaResolucion, r.Secretaria, r.ValorTotal).Should().Be(("R-77", "2026-02-01", "Cali", "2500000.00"));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("\"S\"", true)]
    [InlineData("false", null)]
    [InlineData("\"N\"", null)]
    [InlineData("null", null)]
    [InlineData("{}", null)]
    public void Camara_SoloSeGuardaElSi_ParaNoMoverPlazosYaCalculados(string valor, bool? esperado)
    {
        var p = Leer("""{"data":{"multas":[{"numeroComparendo":"1","comparendoElectronico":VALOR}]}}""".Replace("VALOR", valor, StringComparison.Ordinal));

        var c = p!.Comparendos.Single();
        (c.HasEsFotomulta ? c.EsFotomulta : (bool?)null).Should().Be(esperado);
    }

    [Fact]
    public void Camara_TambienSeSabePorLaListaDeResoluciones()
    {
        var p = Leer("""
            {"data":{"multas":[{"numeroComparendo":"55"}],
              "resoluciones":[{"numeroComparendo":"55","resoluciones":"9","fotodeteccion":"S"},{"numeroComparendo":"56","resoluciones":"8","fotodeteccion":"N"}]}}
            """);

        p!.Comparendos.Single(c => c.Numero == "55").EsFotomulta.Should().BeTrue();
        p.Comparendos.Single(c => c.Numero == "56").HasEsFotomulta.Should().BeFalse();
    }

    [Fact]
    public void MultasLlena_LlevaListaMultas()
    {
        var p = Leer("""{"data":{"multas":[{"numeroComparendo":"1","numeroResolucion":"9"}]}}""");

        p!.Comparendos.Single().ListaOrigen.Should().Be("multas");
    }

    [Fact]
    public void ElMismoNumeroEnVariasListas_SeGuardaUnaVez_ConLosDatosDeMultas_YOrigenResoluciones()
    {
        var p = Leer("""
            {"data":{"multas":[{"numeroComparendo":"55","numeroResolucion":"9"}],
              "comparendos":[{"numeroComparendo":"55"},{"numeroComparendo":"56"}],
              "resoluciones":[{"numeroComparendo":"55","resoluciones":"9"}]}}
            """);

        p!.Comparendos.Select(c => (c.Numero, c.ListaOrigen)).Should().BeEquivalentTo([("55", "resoluciones"), ("56", "comparendos")], "la resolución completa la multa y marca el origen");
    }

    [Fact]
    public void MultaYResolucionDelMismoNumero_NoPierdeElNumeroNiLaFechaDeLaResolucion()
    {
        var p = Leer("""
            {"data":{"multas":[{"numeroComparendo":"77","placa":"AAA111","valorPagar":500}],
              "resoluciones":[{"numeroComparendo":"77","resoluciones":"R-5","fechaResolucion":"02/03/2026","secretarias":"Cali","total":900}]}}
            """);

        var c = p!.Comparendos.Should().ContainSingle().Subject;
        (c.NumeroResolucion, c.FechaResolucion, c.ListaOrigen).Should().Be(("R-5", "2026-03-02", "resoluciones"));
        (c.Placa, c.ValorTotal, c.Secretaria).Should().Be(("AAA111", "500.00", "Cali"), "lo que la multa ya traía no se pisa; lo que le faltaba se completa");
    }

    [Fact]
    public void TodasLasListasVacias_EsVacia_PeroSinNingunaLista_EsInvalida()
    {
        Leer("""{"data":{"multas":[],"comparendos":[],"resoluciones":[]}}""")!.Comparendos.Should().BeEmpty();
        Leer("""{"data":{"otra":1}}""").Should().BeNull();
    }

    [Fact]
    public void FormaInesperadaEnLasListasNuevas_SeSalta_SinTumbarLaConsulta()
    {
        var p = Leer("""
            {"data":{"multas":[{"numeroComparendo":"1"}],"comparendos":["texto",{"numeroComparendo":"2","valor":{"raro":true}},{"numeroComparendo":"3"}],"resoluciones":"nada"}}
            """);

        p!.Comparendos.Select(c => c.Numero).Should().Contain(["1", "3"]);
    }

    [Fact]
    public void RegistrosSinNumeroDeComparendo_SeMarcan_ParaQueSoloTodoSinNumeroSeaError()
    {
        var p = Leer("""{"data":{"multas":[],"resoluciones":[{"resoluciones":"R-1"}]}}""");
        // Una resolución sin comparendo no entra como comparendo (la consulta de resoluciones aparte la guarda sola).
        p!.Comparendos.Should().BeEmpty();
        p.ConNumeroFaltante.Should().BeTrue();
    }

    [Fact]
    public void ResolucionesDeV1_SeMapeanConSusNombres()
    {
        var lista = ProveedorVerifikSimit.LeerResoluciones("""
            {"data":{"resoluciones":[{"estadosResoluciones":"Vigente","fechaComparendo":"28/09/2026","fechaResolucion":"01/10/2026","numeroComparendo":"11001-1",
              "resoluciones":"R-9","secretarias":"Bogota","fotodeteccion":"S","total":604100,"nombresInfractores":"EMPRESA SAS"},{"numeroComparendo":"sin resolucion"}]}}
            """)!;

        var r = lista.Should().ContainSingle().Subject;
        (r.NumeroResolucion, r.NumeroComparendo, r.Estado, r.Secretaria, r.Fotodeteccion, r.NombreInfractor).Should().Be(("R-9", "11001-1", "Vigente", "Bogota", true, "EMPRESA SAS"));
        (r.FechaComparendo, r.FechaResolucion, r.ValorTotal).Should().Be(("2026-09-28", "2026-10-01", "604100.00"));
        ProveedorVerifikSimit.LeerResoluciones("""{"data":{"resoluciones":[]}}""").Should().BeEmpty();
        ProveedorVerifikSimit.LeerResoluciones("""{"data":{"otra":1}}""").Should().BeNull();
    }

    [Fact]
    public void ResolucionesDeV1_AceptanTodasLasFormasDelSobre_YListasNulasONoArreglo()
    {
        const string una = """{"resoluciones":"R-1","numeroComparendo":"1"}""";
        ProveedorVerifikSimit.LeerResoluciones("{\"data\":[" + una + "]}").Should().ContainSingle();
        ProveedorVerifikSimit.LeerResoluciones("[" + una + "]").Should().ContainSingle();
        ProveedorVerifikSimit.LeerResoluciones("{\"value\":{\"value\":{\"data\":{\"resoluciones\":[" + una + "]}}}}").Should().ContainSingle();
        ProveedorVerifikSimit.LeerResoluciones("""{"data":{"resoluciones":null}}""").Should().BeNull();
        Leer("""{"data":{"multas":[],"comparendos":null,"resoluciones":{"a":1}}}""")!.Comparendos.Should().BeEmpty("null u objeto en lugar de arreglo = lista ausente, y multas presente basta");
    }
}
