using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dominio;

/// <summary>Frente 2 (HU #15036): coactivo, cartera, señales de pago, intereses y curso de la fuente en el comparendo.</summary>
public sealed class ReconciliadorDatosFuenteTests
{
    private const string Numero = "11001000000041234567";

    private static ItemFuente Completo() => new()
    {
        Numero = Numero,
        NumeroCoactivo = " 070 ",
        FechaCoactivo = new DateOnly(2017, 3, 15),
        EstadoCartera = "Cobro coactivo",
        EstadoCarteraCodigo = "12",
        EstadoPago = "En proceso",
        ReferenciaPago = "987654321",
        LiquidacionImpresa = false,
        ValorIntereses = 577387.15m,
        PoseeCurso = true,
    };

    [Fact]
    public void AC1_LosDatosNuevos_SeGuardanEnElComparendo()
    {
        var c = new Comparendo { NumeroNormalizado = Numero };

        Reconciliador.AplicarCampos(c, Completo());

        (c.NumeroCoactivo, c.FechaCoactivo, c.EstadoCartera, c.EstadoCarteraCodigo).Should().Be(("070", new DateOnly(2017, 3, 15), "Cobro coactivo", "12"));
        (c.EstadoPago, c.ReferenciaPago, c.LiquidacionImpresa, c.ValorIntereses, c.PoseeCurso).Should().Be(("En proceso", "987654321", false, 577387.15m, true));
    }

    [Fact]
    public void AC2_UnaFuenteQueNoLosTrae_NoBorraLoGuardado()
    {
        var c = new Comparendo { NumeroNormalizado = Numero };
        Reconciliador.AplicarCampos(c, Completo());

        Reconciliador.AplicarCampos(c, new ItemFuente { Numero = Numero, EstadoPago = "   ", FechaCoactivo = new DateOnly(2000, 1, 1) });

        (c.NumeroCoactivo, c.FechaCoactivo, c.EstadoCartera, c.EstadoPago, c.LiquidacionImpresa, c.PoseeCurso)
            .Should().Be(("070", new DateOnly(2017, 3, 15), "Cobro coactivo", "En proceso", false, true), "ausente, en blanco o 01-01-2000 no es un dato");
    }

    [Fact]
    public void AC1_TextoMasLargoQueLaColumna_SeRecortaSinRomperElGuardado()
    {
        var c = new Comparendo { NumeroNormalizado = Numero };

        Reconciliador.AplicarCampos(c, new ItemFuente { Numero = Numero, EstadoCarteraCodigo = new string('9', 30), ReferenciaPago = new string('R', 90) });

        (c.EstadoCarteraCodigo!.Length, c.ReferenciaPago!.Length).Should().Be((10, 60));
    }

    [Theory]
    [InlineData("Pendiente de pago", "Cobro coactivo", null, true)]
    [InlineData("Vigente", null, "070", true)]
    [InlineData("Vigente", "Acuerdo de pago", "070", false)]
    [InlineData("Vigente", null, "000", false)]
    [InlineData("COBRO COACTIVO", null, null, true)]
    [InlineData("Pendiente de pago", "Pendiente de pago", null, false)]
    [InlineData(null, null, "  ", false)]
    public void AC3_CobroCoactivo_PorEstadoCarteraONumero(string? estado, string? cartera, string? numeroCoactivo, bool esperado)
    {
        var c = new Comparendo { EstadoFuente = estado, EstadoCartera = cartera, NumeroCoactivo = numeroCoactivo };

        Reconciliador.EsCobroCoactivo(c).Should().Be(esperado);
    }

    [Theory]
    [InlineData("EMPRESA DE PRUEBA S.A.S.", "NO*** FI***", "EMPRESA DE PRUEBA S.A.S.")]
    [InlineData(null, "NO*** FI***", "NO*** FI***")]
    [InlineData("NO*** FI***", "NOMBRE FICTICIO", "NOMBRE FICTICIO")]
    [InlineData("NO*** FI***", "OT*** FI***", "OT*** FI***")]
    [InlineData("NOMBRE ANTERIOR", "NOMBRE NUEVO", "NOMBRE NUEVO")]
    public void AC4_ElNombreEnmascarado_NoPisaUnNombreCompleto(string? guardado, string traeLaFuente, string esperado)
    {
        var c = new Comparendo { NumeroNormalizado = Numero, NombreInfractor = guardado };

        Reconciliador.AplicarCampos(c, new ItemFuente { Numero = Numero, NombreInfractor = traeLaFuente });

        c.NombreInfractor.Should().Be(esperado);
    }

    /// <summary>La forma de ItemFuente antes del Frente 2 (sin resolución ni datos nuevos): la foto debe serializar igual.</summary>
    private sealed record ItemAnterior(string Numero, string? Placa, Flit.Comparendos.Domain.Modelo.TipoDocumento? TipoDocumentoInfractor, string? NumeroDocumentoInfractor,
        string? NombreInfractor, string? CodigoInfraccion, string? DescripcionInfraccion, string? DireccionInfraccion, DateOnly? FechaImposicion,
        TimeOnly? HoraImposicion, DateOnly? FechaNotificacion, bool? EsFotomulta, string? Secretaria, string? TipoVehiculo, string? ServicioVehiculo,
        decimal? ValorCapital, decimal? ValorAdicional, decimal? ValorTotal, string? EstadoFuente, string? FotoEvidenciaUrl)
    {
        public int CamposConValor { get; init; }
    }

    [Fact]
    public void AC5_SinLosCamposNuevos_ElJsonDeLaFotoEsElMismoDeAntes_YPorTantoElHash()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var item = new ItemFuente
        {
            Numero = Numero, Placa = "ABC123", CodigoInfraccion = "C29", FechaImposicion = new DateOnly(2026, 9, 25), HoraImposicion = new TimeOnly(14, 35),
            EsFotomulta = true, ValorTotal = 604100m, EstadoFuente = "Pendiente",
        };
        var anterior = new ItemAnterior(Numero, "ABC123", null, null, null, "C29", null, null, new DateOnly(2026, 9, 25), new TimeOnly(14, 35), null, true,
            null, null, null, null, null, 604100m, "Pendiente", null) { CamposConValor = item.CamposConValor };

        JsonSerializer.Serialize(item, web).Should().Be(JsonSerializer.Serialize(anterior, web));
    }

    [Fact]
    public void AC1_DelContratoAlItem_CadaCampoNuevoVaASuLugar()
    {
        var i = FuenteCoreConsultas.Item(new Flit.Consultas.Grpc.V1.ComparendoDeFuente
        {
            Numero = Numero, NumeroCoactivo = "070", FechaCoactivo = "2017-03-15", EstadoCartera = "Cobro coactivo", EstadoCarteraCodigo = "12",
            EstadoPago = "En proceso", ReferenciaPago = "987", LiquidacionImpresa = false, PoseeCurso = true, ValorIntereses = "577387.15",
        });

        (i.NumeroCoactivo, i.FechaCoactivo, i.EstadoCartera, i.EstadoCarteraCodigo, i.EstadoPago).Should().Be(("070", new DateOnly(2017, 3, 15), "Cobro coactivo", "12", "En proceso"));
        (i.ReferenciaPago, i.LiquidacionImpresa, i.PoseeCurso, i.ValorIntereses).Should().Be(("987", false, true, 577387.15m));
        var vacio = FuenteCoreConsultas.Item(new Flit.Consultas.Grpc.V1.ComparendoDeFuente { Numero = Numero });
        (vacio.NumeroCoactivo, vacio.FechaCoactivo, vacio.EstadoCartera, vacio.LiquidacionImpresa, vacio.PoseeCurso, vacio.ValorIntereses)
            .Should().Be(((string?)null, (DateOnly?)null, (string?)null, (bool?)null, (bool?)null, (decimal?)null), "ausente en el contrato = null, no false ni 0");
    }

    [Fact]
    public void AC5_SinLosCamposNuevos_LaFotoSerializaIgualQueAntes_YNoCuentanParaElMasCompleto()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var item = new ItemFuente { Numero = Numero, Placa = "ABC123", EstadoFuente = "Pendiente" };

        var json = JsonSerializer.Serialize(item, web);

        json.Should().NotContainAny("numeroCoactivo", "fechaCoactivo", "estadoCartera", "estadoPago", "referenciaPago", "liquidacionImpresa", "valorIntereses", "poseeCurso");
        (item with { NumeroCoactivo = "070", PoseeCurso = true }).CamposConValor.Should().Be(item.CamposConValor);
        var leido = JsonSerializer.Deserialize<ItemFuente>(JsonSerializer.Serialize(Completo(), web), web)!;
        leido.Should().BeEquivalentTo(Completo(), "la foto guardada se vuelve a leer igual al cambiar la fuente principal");
    }

    [Theory]
    [InlineData(Flit.Consultas.Grpc.V1.TipoErrorFuente.DocumentoNoRegistrado, true)]
    [InlineData(Flit.Consultas.Grpc.V1.TipoErrorFuente.RespuestaInvalida, false)]
    public void HU15219_SoloElDocumentoNoRegistrado_LlegaMarcado(Flit.Consultas.Grpc.V1.TipoErrorFuente tipo, bool marcado)
    {
        var r = new Flit.Consultas.Grpc.V1.ConsultarComparendosResponse { HttpStatus = 200 };
        r.Parciales.Add(new Flit.Consultas.Grpc.V1.ResultadoParcialFuente { Resultado = Flit.Consultas.Grpc.V1.ResultadoFuente.Error, TipoError = tipo, MensajeError = "x" });

        var respuesta = FuenteCoreConsultas.Respuesta(r);

        respuesta.DocumentoNoRegistrado.Should().Be(marcado);
        respuesta.Parciales.Single().Resultado.Should().Be(Flit.Comparendos.Domain.Modelo.ResultadoConsulta.Error, "quien consulta decide si no es falla");
    }
}
