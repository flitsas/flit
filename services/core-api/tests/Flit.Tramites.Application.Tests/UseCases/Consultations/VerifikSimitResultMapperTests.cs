using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Consultations;

public sealed class VerifikSimitResultMapperTests
{
    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);

    // Construye una respuesta con la estructura doblemente anidada del doc §3.5.
    private static VerifikSimitResponse Response(
        List<VerifikSimitMulta>? multas = null,
        List<VerifikSimitAcuerdoPago>? acuerdos = null) =>
        new()
        {
            Value = new VerifikSimitValueOuter
            {
                Value = new VerifikSimitValueInner
                {
                    Data = new VerifikSimitData
                    {
                        Multas = multas ?? [],
                        Cursos = [],
                        AcuerdosPago = acuerdos ?? [],
                        TotalMultasPagar = 0,
                        CantMultasPagar = 0,
                    },
                },
            },
        };

    private static VerifikSimitMulta MultaPendiente(decimal valorPagar = 344_730m) =>
        new()
        {
            Placa = "RDL805",
            Valor = valorPagar,
            ValorPagar = valorPagar,
            EstadoComparendo = "Pendiente",
            NumeroComparendo = "25612001000012662173",
            Infracciones = [new VerifikSimitInfraccion { CodigoInfraccion = "C35", ValorInfraccion = valorPagar }],
        };

    private static VerifikSimitMulta MultaPagada() =>
        new() { Placa = "ABC123", EstadoComparendo = "Pagado", ValorPagar = 0 };

    // Estado real del SIMIT (observado en la fuente interna): multa en curso pedagógico, sin deuda.
    private static VerifikSimitMulta MultaPendienteCurso() =>
        new() { Placa = "ABC123", EstadoComparendo = "Pendiente Curso", ValorPagar = 0 };

    private static VerifikSimitAcuerdoPago AcuerdoActivo(decimal pendiente = 837_716m) =>
        new()
        {
            Resolucion = "324",
            Estado = "Acuerdo de pago",
            ValorAcuerdo = pendiente,
            Pendiente = pendiente,
            TotalPagar = pendiente,
        };

    private static ConsultationCheck Check(ConsultationResult r, string key) =>
        r.Checks.Single(c => c.Key == key);

    // HU #14756: los datos de resolución son solo para Comparendos; el chequeo de multas de Trámites no cambia.
    [Fact]
    public void DatosDeResolucion_NoCambianElChequeoDeMultas()
    {
        var sin = MultaPendiente();
        var con = MultaPendiente();
        con.NumeroResolucion = "9485";
        con.IdResolucion = "72318935";
        con.IdTipoResolucion = "1";
        con.FechaResolucion = "07/08/2016 00:00:00";

        var a = VerifikSimitResultMapper.Map(Response(multas: [sin]));
        var b = VerifikSimitResultMapper.Map(Response(multas: [con]));

        (b.Overall, Check(b, "multas").Status, Check(b, "multas").Message).Should().Be((a.Overall, Check(a, "multas").Status, Check(a, "multas").Message));
    }

    [Fact]
    public void ResolucionComoNumeroOComoTexto_SeLeeSinRomperLaRespuesta()
    {
        const string Json = """{"data":{"multas":[{"numeroComparendo":"1","estadoComparendo":"Pendiente","valorPagar":10,"numeroResolucion":9485,"idResolucion":"72318935","idTipoResolucion":1}]}}""";

        var multa = System.Text.Json.JsonSerializer.Deserialize<VerifikSimitResponse>(Json, Web)!.Data!.Multas!.Single();

        (multa.NumeroResolucion, multa.IdResolucion, multa.IdTipoResolucion).Should().Be(("9485", "72318935", "1"));
    }

    // Frente 2 (HU #15033): coactivo, cartera, pago y curso son solo para Comparendos. Con cualquier tipo (texto, número,
    // booleano, objeto) se leen sin romper la respuesta, y el chequeo de multas de Trámites no cambia.
    [Fact]
    public void DatosDeCarteraYPago_ConCualquierTipo_SeLeenSinRomper_YNoCambianElChequeo()
    {
        const string Json = """
            {"data":{"multas":[{"numeroComparendo":"1","estadoComparendo":"Pendiente","valorPagar":10,"nroCoactivo":70,"fechaCoactivo":"15/03/2017 00:00:00",
              "idEstadoCartera":12,"estadoPago":{"raro":true},"referenciaPago":987,"impreso":false,"poseeCurso":true,"fechaNotificacion":null,
              "valorIntereses":"577387.1454518614"}]}}
            """;

        var payload = System.Text.Json.JsonSerializer.Deserialize<VerifikSimitResponse>(Json, Web)!;
        var multa = payload.Data!.Multas!.Single();

        (multa.NroCoactivo, multa.IdEstadoCartera, multa.EstadoPago, multa.ReferenciaPago, multa.Impreso, multa.PoseeCurso, multa.ValorIntereses)
            .Should().Be(("70", "12", null, "987", "false", "true", 577387.1454518614m));
        var sin = MultaPendiente();
        var a = VerifikSimitResultMapper.Map(Response(multas: [sin]));
        var b = VerifikSimitResultMapper.Map(payload);
        (b.Overall, Check(b, "multas").Status).Should().Be((a.Overall, Check(a, "multas").Status));
    }

    [Fact]
    public void SinMultas_ProduceOkGreen()
    {
        var result = VerifikSimitResultMapper.Map(Response());

        Check(result, "multas").Status.Should().Be("ok");
        result.Overall.Should().Be("green");
    }

    [Fact]
    public void MultaPendiente_ProduceWarnYellow()
    {
        // FEATURE 05 (AC5) — tener comparendos ADVIERTE, ya no bloquea la creación del trámite:
        // warn/yellow en vez de fail/red. El gate de RADICACIÓN al OT no cambia: se deriva de la
        // clave del check (ver WizardStateQuery.SimitOf), no de esta severidad.
        var result = VerifikSimitResultMapper.Map(Response(multas: [MultaPendiente()]));

        Check(result, "multas").Status.Should().Be("warn");
        result.Overall.Should().Be("yellow");
    }

    [Fact]
    public void MultaPagada_NoContaComoPendiente_OkGreen()
    {
        // Solo la pendiente cuenta como comparendo.
        var result = VerifikSimitResultMapper.Map(Response(multas: [MultaPagada()]));

        Check(result, "multas").Status.Should().Be("ok");
        result.Overall.Should().Be("green");
    }

    [Fact]
    public void MultaPendienteCurso_NoCuentaComoPendiente_OkGreen()
    {
        // "Pendiente Curso" (estado real del SIMIT, sin deuda: valorPagar = 0) NO es un comparendo
        // pendiente. La coincidencia del estado es exacta y deliberada: ampliarla a "Pendiente*"
        // haría que más trámites se bloqueen en la RADICACIÓN, que cuelga de este check.
        var result = VerifikSimitResultMapper.Map(Response(multas: [MultaPendienteCurso()]));

        Check(result, "multas").Status.Should().Be("ok");
        result.Overall.Should().Be("green");
    }

    [Fact]
    public void AcuerdoPago_ProduceWarnYellow()
    {
        var result = VerifikSimitResultMapper.Map(Response(acuerdos: [AcuerdoActivo()]));

        Check(result, "acuerdos_pago").Status.Should().Be("warn");
        result.Overall.Should().Be("yellow");
    }

    [Fact]
    public void MultaPendienteYAcuerdo_OverallYellow()
    {
        // FEATURE 05 — ninguno de los dos hallazgos pinta rojo: el SIMIT ya no puede, por sí solo,
        // dejar el pre-vuelo en rojo. Solo un error de transporte lo consigue.
        var result = VerifikSimitResultMapper.Map(
            Response(multas: [MultaPendiente()], acuerdos: [AcuerdoActivo()]));

        result.Overall.Should().Be("yellow");
    }

    [Fact]
    public void MultasYAcuerdos_UsanLasClavesDelContratoCompartido()
    {
        // Amarre del contrato con el gate de radicación: la clave de multas debe terminar en
        // "_multas" al prefijarse por actor, y la de acuerdos NO debe terminar así (si lo hiciera,
        // un acuerdo de pago dispararía un simit_multas falso en WizardStateQuery.SimitOf).
        var result = VerifikSimitResultMapper.Map(
            Response(multas: [MultaPendiente()], acuerdos: [AcuerdoActivo()]));

        result.Checks.Select(c => c.Key).Should().BeEquivalentTo([
            FinesCheckFactory.KeyMultas,
            FinesCheckFactory.KeyAcuerdos,
        ]);
        $"simit_comprador_{FinesCheckFactory.KeyAcuerdos}"
            .Should().NotEndWith($"_{FinesCheckFactory.KeyMultas}");
    }

    [Fact]
    public void NullData_DoesNotThrow_ProducesUnknown()
    {
        var result = VerifikSimitResultMapper.Map(new VerifikSimitResponse());

        result.Provider.Should().Be("verifik_simit");
        result.Checks.Should().HaveCount(2);
        result.Checks.Should().AllSatisfy(c => c.Status.Should().Be("unknown"));
    }

    [Fact]
    public void MultaMessage_ContieneCantidadYValor()
    {
        var result = VerifikSimitResultMapper.Map(Response(multas: [MultaPendiente(200_000m)]));

        Check(result, "multas").Message.Should().Contain("1 multa(s)");
        Check(result, "multas").Message.Should().Contain("200");
    }

    [Fact]
    public void MultaPendiente_AdjuntaDetalleDelComparendo()
    {
        // El check de multas lleva el detalle line-by-line del comparendo (número, valor, organismo,
        // estado e infracción) para pintarlo bajo la advertencia. Sin datos del infractor (Habeas Data).
        var multa = new VerifikSimitMulta
        {
            Placa = "RDL805",
            ValorPagar = 344_730m,
            EstadoComparendo = "Pendiente",
            NumeroComparendo = "25612001000012662173",
            FechaComparendo = "2024-05-01",
            OrganismoTransito = "STRIA TTOyTTE MCPAL SABANETA",
            Infracciones = [new VerifikSimitInfraccion { CodigoInfraccion = "C35", DescripcionInfraccion = "Semáforo en rojo" }],
        };

        var detalle = Check(VerifikSimitResultMapper.Map(Response(multas: [multa])), "multas").Details;

        detalle.Should().ContainSingle();
        detalle![0].Numero.Should().Be("25612001000012662173");
        detalle[0].Valor.Should().Be(344_730m);
        detalle[0].Organismo.Should().Be("STRIA TTOyTTE MCPAL SABANETA");
        detalle[0].Estado.Should().Be("Pendiente");
        detalle[0].Infraccion.Should().Be("Semáforo en rojo");
    }

    [Fact]
    public void SinMultas_NoAdjuntaDetalle()
    {
        // Check ok (sin pendientes) → sin detalle: nada que listar.
        Check(VerifikSimitResultMapper.Map(Response()), "multas").Details.Should().BeNull();
    }

    [Fact]
    public void EnvoltorioPlano_DataAlTop_SeParsea()
    {
        // La API viva entrega { data, ... } plano (sin value.value). El mapper debe leerlo igual.
        var response = new VerifikSimitResponse
        {
            Data = new VerifikSimitData { Multas = [MultaPendiente()], AcuerdosPago = [] },
        };

        var result = VerifikSimitResultMapper.Map(response);

        Check(result, "multas").Status.Should().Be("warn");
        result.Overall.Should().Be("yellow");
    }

    [Fact]
    public void MultaConEstadoCarteraPendienteDePago_CuentaComoPendiente()
    {
        // Comparendo escalado a resolución: estadoComparendo=null pero estadoCartera="Pendiente de
        // pago" (forma viva). Debe contar como pendiente y adjuntar su detalle.
        var multa = new VerifikSimitMulta
        {
            EstadoComparendo = null,
            EstadoCartera = "Pendiente de pago",
            ValorPagar = 657_182m,
            NumeroComparendo = "05001000000044805008",
            FechaComparendo = "26/01/2025 00:00:00",
            OrganismoTransito = "Medellin",
            Infracciones = [new VerifikSimitInfraccion { CodigoInfraccion = "C29", DescripcionInfraccion = "Exceso de velocidad" }],
        };

        var check = Check(VerifikSimitResultMapper.Map(Response(multas: [multa])), "multas");

        check.Status.Should().Be("warn");
        check.Details.Should().ContainSingle();
        check.Details![0].Numero.Should().Be("05001000000044805008");
        check.Details[0].Valor.Should().Be(657_182m);
        check.Details[0].Estado.Should().Be("Pendiente de pago");
        check.Details[0].Fecha.Should().Be("26/01/2025"); // sin la hora
        check.Details[0].Infraccion.Should().Be("Exceso de velocidad");
    }

    [Fact]
    public void DoubleNesting_ValueValueData_EsRequeridoParaAccederDatos()
    {
        // Verifica que el mapper consume exactamente value.value.data (doble envoltorio).
        var sinDobleEnvoltorio = new VerifikSimitResponse
        {
            Value = new VerifikSimitValueOuter
            {
                Value = null, // falta el segundo .value
            },
        };
        var result = VerifikSimitResultMapper.Map(sinDobleEnvoltorio);

        result.Checks.Should().AllSatisfy(c => c.Status.Should().Be("unknown"));
    }

    [Theory]
    [InlineData("""{"x":1}""")]
    [InlineData("\"texto\"")]
    [InlineData("null")]
    [InlineData("""[{"a":1},"b",3]""")]
    [InlineData("12")]
    public void Frente7_ComparendosYResolucionesConFormaInesperada_NoTumbanLaLecturaDeMultas(string forma)
    {
        // Frente 7: «comparendos» y «resoluciones» son JsonElement? y los lee core-consultas con tolerancia. Aquí solo se
        // exige que cualquier forma deserialice y que las multas (lo que usa Trámites) se sigan leyendo igual.
        var json = "{\"data\":{\"multas\":[{\"numeroComparendo\":\"1\",\"placa\":\"AAA111\",\"valorPagar\":100}],\"comparendos\":" + forma + ",\"resoluciones\":" + forma + "}}";

        var r = System.Text.Json.JsonSerializer.Deserialize<VerifikSimitResponse>(json, Web)!;

        r.Data!.Multas.Should().ContainSingle().Which.NumeroComparendo.Should().Be("1");
        (r.Data.Comparendos is null || r.Data.Comparendos.Value.ValueKind is not System.Text.Json.JsonValueKind.Undefined).Should().BeTrue();
        // null JSON: la propiedad Nullable queda sin valor o con Null, nunca excepción.
        VerifikSimitResultMapper.Map(r).Should().NotBeNull();
    }
}
