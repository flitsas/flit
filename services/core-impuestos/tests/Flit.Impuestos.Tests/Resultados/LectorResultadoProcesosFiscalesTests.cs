using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Resultados;

/// <summary>
/// HU #14959 (contrato del webhook §4.2 y §4.2.1) — <see cref="LectorResultado"/> lee <c>pendingPeriods[].fiscalProcesses</c> a
/// <see cref="PeriodoLeido.ProcesosFiscales"/>: <c>[]</c> o ausente (aviso viejo) es vacío; cada texto sin caracteres de control,
/// con espacios colapsados, recortado a 300 (<c>description</c>) o 64 (<c>code</c>, <c>status</c>, <c>resolutionNumber</c>) y null si
/// queda vacío; un proceso con todo null se descarta; tope de 20 por vigencia. Las resoluciones son números: no se redactan.
/// </summary>
/// <example>
/// <code>
/// var r = LectorResultado.DesdeConsulta(Consulta("""[{"code":"13","description":"Ejecutoria"}]"""))!;
/// r.Periodos[0].ProcesosFiscales[0].Codigo; // "13"
/// </code>
/// </example>
public sealed class LectorResultadoProcesosFiscalesTests
{
    [Fact]
    public void Lee_los_procesos_de_cada_vigencia_con_sus_cuatro_campos()
    {
        var r = Leer("""
            [{"code":"13","description":"Ejecutoria de la Liquidación de Aforo","status":null,"resolutionNumber":null},
             {"code":null,"description":"Cobro Coactivo - Auto de Apertura (Cobro Coactivo)","status":"EN PROCESO","resolutionNumber":"2024001234567"}]
            """);

        var procesos = r.Periodos[0].ProcesosFiscales;
        procesos.Should().Equal(
            new ProcesoFiscal("13", "Ejecutoria de la Liquidación de Aforo", null, null),
            new ProcesoFiscal(null, "Cobro Coactivo - Auto de Apertura (Cobro Coactivo)", "EN PROCESO", "2024001234567"));
        r.Periodos[0].TotalAPagar.Should().Be(1_014_000m, "una vigencia liquidada puede traer procesos y conserva sus montos");
        r.Periodos[1].ProcesosFiscales.Should().BeEmpty();
    }

    [Fact]
    public void Arreglo_vacio_o_campo_ausente_es_una_lista_vacia()
    {
        var vacio = Leer("[]");
        var ausente = LectorResultado.DesdeConsulta(Consulta(null))!;
        var otroTipo = Leer("\"proceso\"");

        vacio.Periodos[0].ProcesosFiscales.Should().BeEmpty();
        ausente.Periodos[0].ProcesosFiscales.Should().BeEmpty("los avisos anteriores al campo no lo traen");
        otroTipo.Periodos[0].ProcesosFiscales.Should().BeEmpty();
    }

    [Fact]
    public void Sanea_cada_texto_y_recorta_descripcion_a_300_y_lo_demas_a_64()
    {
        var larga = new string('d', 350);
        var largo = new string('c', 80);
        var procesos = JsonSerializer.Serialize(new object[]
        {
            new { code = " 1\u0000 3 ", description = "Cobro\tcoactivo \r\n  abierto\u0007", status = "  EN   PROCESO ", resolutionNumber = "\u001b123" },
            new { code = largo, description = larga, status = largo, resolutionNumber = largo },
        });

        var leidos = Leer(procesos).Periodos[0].ProcesosFiscales;

        leidos[0].Should().Be(new ProcesoFiscal("1 3", "Cobro coactivo abierto", "EN PROCESO", "123"));
        leidos[1].Descripcion.Should().HaveLength(300);
        leidos[1].Codigo.Should().HaveLength(64);
        leidos[1].Estado.Should().HaveLength(64);
        leidos[1].Resolucion.Should().HaveLength(64);
    }

    [Fact]
    public void Texto_vacio_es_null_y_un_proceso_sin_ningun_dato_se_descarta()
    {
        var leidos = Leer("""
            [{"code":"   ","description":"Proceso fiscal o cobro coactivo abierto","status":"","resolutionNumber":"\u0000"},
             {"code":null,"description":"  ","status":null,"resolutionNumber":null},
             {"code":5,"description":null},
             "texto suelto",
             {}]
            """).Periodos[0].ProcesosFiscales;

        leidos.Should().Equal(new ProcesoFiscal(null, "Proceso fiscal o cobro coactivo abierto", null, null));
    }

    [Fact]
    public void No_redacta_resoluciones_ni_descripciones_con_digitos()
    {
        var leidos = Leer("""[{"description":"Oficio 2024001234567 del 2024-05-10","resolutionNumber":"RES-2024-0012345678"}]""").Periodos[0].ProcesosFiscales;

        leidos[0].Descripcion.Should().Be("Oficio 2024001234567 del 2024-05-10");
        leidos[0].Resolucion.Should().Be("RES-2024-0012345678");
    }

    [Fact]
    public void Tope_de_20_procesos_por_vigencia()
    {
        var procesos = JsonSerializer.Serialize(Enumerable.Range(1, 25).Select(n => new { code = n.ToString(System.Globalization.CultureInfo.InvariantCulture), description = "Oficio" }));

        var leidos = Leer(procesos).Periodos[0].ProcesosFiscales;

        leidos.Should().HaveCount(20);
        leidos[^1].Codigo.Should().Be("20", "se conservan los primeros en el orden del portal");
    }

    [Fact]
    public void Vigencia_no_liquidable_con_procesos_los_conserva()
    {
        var json = Consulta("""[{"code":null,"description":"Proceso fiscal o cobro coactivo abierto","status":null,"resolutionNumber":null}]""",
            total: "null", warnings: """[{"code":"period_not_liquidable","field":null,"period":2025,"message":"Vigencia en proceso"}]""");

        var periodo = LectorResultado.DesdeConsulta(json)!.Periodos[0];

        periodo.NoLiquidable.Should().BeTrue();
        periodo.TotalAPagar.Should().BeNull("con procesos y sin totalToPay el saldo está por confirmar, nunca 0");
        periodo.ProcesosFiscales.Should().ContainSingle();
    }

    private static ResultadoLeido Leer(string fiscalProcesses) => LectorResultado.DesdeConsulta(Consulta(fiscalProcesses))!;

    /// <summary>Una consulta <c>succeeded</c>/<c>con_deuda</c> con 2025 (con el <c>fiscalProcesses</c> dado) y 2026 sin procesos.</summary>
    internal static string Consulta(string? fiscalProcesses, string total = "1014000", string warnings = "[]")
    {
        var procesos = fiscalProcesses is null ? string.Empty : $"\"fiscalProcesses\":{fiscalProcesses},";
        return $$$"""
            {"id":"c-1","status":"succeeded","attempt":1,"result":{"status":"con_deuda","department":{"code":"25","name":"CUNDINAMARCA"},
             "pendingPeriods":[
               {"period":2025,"appraisal":54000000,"tax":918000,"penalty":0,"interest":84000,"discounts":0,"previousPayments":0,
                "otherCharges":[],{{{procesos}}}"totalToPay":{{{total}}},"dueDate":"2026-12-31","paymentReference":"2500012345","fileId":null},
               {"period":2026,"appraisal":52000000,"tax":884000,"penalty":0,"interest":0,"discounts":0,"previousPayments":0,
                "otherCharges":[],"fiscalProcesses":[],"totalToPay":884000,"dueDate":"2026-12-31","paymentReference":"2600012345","fileId":null}],
             "warnings":{{{warnings}}} }}
            """;
    }
}
