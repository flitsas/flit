using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15304 — qué se guarda de una cotización y qué se devuelve. Uso de ejemplo:
/// <c>CotizacionSnapshot.Proyectar(await cotizaciones.GetCurrentAsync(tramiteId, tenantId, ct))</c>.
/// </summary>
public sealed class CotizacionSnapshotTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Guid Fila = Guid.Parse("0f000000-0000-7000-8000-000000000001");
    private static readonly Guid OtroTipo = Guid.Parse("0f000000-0000-7000-8000-000000000002");

    private static CotizacionInsumos ConOrganismoCompleto(CotizacionInsumos insumos) => insumos with
    {
        Organismo = insumos.Organismo with
        {
            Fila = new CotizacionFilaOrganismo(Fila, 350_000, PorRevisar: true, [new("Derechos RUNT", 12_000), new("Expedición", null)]),
            CobraImpuestoOSemaforizacion = true,
            CobrosAdicionales = [new("Sistematización", "SI", "Todos", CotizacionDobles.Clase, "PORCENTAJE", null, 0.015m)],
            Matriz = new CotizacionMatriz(
                [new(CotizacionDobles.Clase, "CARRO", "Carro")],
                [
                    new(insumos.TipoTramiteId, "Traspaso", [new(CotizacionDobles.Clase, 350_000)]),
                    new(OtroTipo, "Blindaje", [new(CotizacionDobles.Clase, 90_000)]),
                ]),
        },
    };

    private static async Task<(ProcedureInstanceQuote Guardada, QuoteDto Dto)> CotizarAsync(
        CotizacionDobles? dobles = null, Func<CotizacionInsumos, CotizacionInsumos>? ajustar = null, string estado = "borrador")
    {
        var solicitud = CotizacionDobles.Traspaso();
        var insumos = await (dobles ?? new CotizacionDobles()).InsumosAsync(solicitud);
        insumos = ajustar is null ? insumos : ajustar(insumos);
        var guardada = CotizacionSnapshot.Crear(solicitud, insumos, CotizadorCompaniaCalculator.Calcular(insumos), EscenarioCotizacion.Usuario);
        return (guardada, Leer(guardada, estado));
    }

    private static QuoteDto Leer(ProcedureInstanceQuote guardada, string estado = "borrador") =>
        CotizacionSnapshot.Proyectar(new CotizacionDelTramite(
            estado, guardada, "Sabaneta", new CotizacionMatrizClase(CotizacionDobles.Clase, "CARRO", "Carro")));

    [Fact]
    public async Task HU15304_AC1_GuardaLosDatosDeLaCotizacion()
    {
        var (g, _) = await CotizarAsync(ajustar: ConOrganismoCompleto);

        g.Id.Should().NotBeEmpty();
        g.TariffYear.Should().Be(2026);
        g.OrganismAmountCop.Should().Be(350_000);
        g.SaleCop.Should().Be(40_000_000);
        g.AppraisalCop.Should().Be(50_000_000);
        g.SaleBelowAppraisal.Should().BeTrue();
        g.ChargesTaxOrSemaforizacion.Should().BeTrue();
        g.RuntClass.Should().Be("AUTOMOVIL");
        g.VehicleTariffClassId.Should().Be(CotizacionDobles.Clase);
        g.TransitOfficeId.Should().Be(CotizacionDobles.Sabaneta);
        g.InputsFingerprint.Should().BeNull();
        g.CreatedBy.Should().Be(EscenarioCotizacion.Usuario);
        g.Lines.Select(l => (l.Concept, (int)l.SortOrder)).Should()
            .Equal(("organism", 1), ("retention", 2), ("flit_service", 3), ("soat", 4), ("fines", 5));
        g.Lines.Should().OnlyContain(l => l.TenantId == g.TenantId && l.QuoteId == g.Id && l.CreatedBy == g.CreatedBy);
        g.Lines.Single(l => l.Concept == "organism").SourceRef.Should().Be(Fila.ToString());
    }

    [Fact]
    public async Task HU15306_AC1_LoLeidoEsLoCotizado()
    {
        var dobles = new CotizacionDobles
        {
            AlConsultarMultas = (proveedor, ctx, _) => Task.FromResult(
                ctx.FieldValues.ContainsKey("plate")
                    ? CotizacionDobles.ConMultas(proveedor, ("A-1", 10_000m), (null, 5_000m))
                    : CotizacionDobles.SinMultas(proveedor)),
        };

        var (g, dto) = await CotizarAsync(dobles, ConOrganismoCompleto);

        dto.Id.Should().Be(g.Id);
        dto.TotalCop.Should().Be(350_000 + 500_000 + 80_000 + 300_000 + 15_000);
        dto.TransitOffice.Should().Be(new QuoteTransitOfficeDto(CotizacionDobles.Sabaneta, "Sabaneta"));
        dto.CanonicalClass.Should().Be(new QuoteClassDto(CotizacionDobles.Clase, "CARRO", "Carro"));
        dto.TaxOrSemaforizacionNotice.Should().BeTrue();
        dto.HasFines.Should().BeTrue();
        dto.Lines[0].Should().Be(new QuoteLineDto(
            "organism", "procedure_cost", "calculated", 350_000, "Organismo de tránsito", null, "Esta tarifa está marcada para revisar.", "Tarifario del organismo"));
        dto.Lines.Select(l => l.Group).Should().Equal("procedure_cost", "procedure_cost", "procedure_cost", "enable_procedure", "enable_procedure");
        dto.OrganismBreakdown.Should().Equal(new QuoteBreakdownDto("Derechos RUNT", 12_000), new QuoteBreakdownDto("Expedición", null));
        dto.AdditionalCharges.Should().Equal(new QuoteAdditionalChargeDto("Sistematización", "SI", "Todos", "PORCENTAJE", null, 0.015m));
        dto.Matrix!.Classes.Should().Equal(new QuoteClassDto(CotizacionDobles.Clase, "CARRO", "Carro"));
        dto.Matrix.Rows.Select(r => (r.Name, r.Cells.Single().TotalCop, r.Cells.Single().Used))
            .Should().Equal(("Traspaso", 350_000, true), ("Blindaje", 90_000, false));
        dto.FinesSources.Should().Equal(
            new QuoteFinesSourceDto("vehicle", "answered", null, 2, 15_000),
            new QuoteFinesSourceDto("buyer", "answered", null, 0, 0),
            new QuoteFinesSourceDto("seller", "answered", null, 0, 0));
        dto.Fines.Should().Equal(new QuoteFineDto("A1", 10_000, "vehicle"), new QuoteFineDto(null, 5_000, "vehicle"));
        dto.Reconciliation.Should().BeNull();
        dto.FrozenAt.Should().BeNull();
    }

    [Fact]
    public async Task EF2_SinOrganismoCalculado_LaMatrizNoMarcaCelda_YSinMatrizEsNull()
    {
        var (_, sinFila) = await CotizarAsync(ajustar: i =>
        {
            var completo = ConOrganismoCompleto(i);
            return completo with { Organismo = completo.Organismo with { Fila = null } };
        });
        var (_, sinMatriz) = await CotizarAsync();

        sinFila.Matrix!.Rows.SelectMany(r => r.Cells).Should().NotContain(c => c.Used);
        sinFila.OrganismBreakdown.Should().BeEmpty();
        sinFila.Lines[0].Should().Match<QuoteLineDto>(l => l.AmountCop == null && l.ReasonCode == "tarifa_organismo_no_encontrada");
        sinMatriz.Matrix.Should().BeNull();
    }

    [Fact]
    public async Task EU5_SinOrganismoClaseVentaNiAvaluo_QuedanAusentes()
    {
        var (g, dto) = await CotizarAsync(ajustar: i => i with
        {
            ClaseRunt = null,
            ClaseCanonicaId = null,
            ValorVenta = null,
            Avaluos = [],
            Organismo = i.Organismo with { Id = null, Fila = null },
        });

        dto.TransitOffice.Should().BeNull();
        dto.CanonicalClass.Should().BeNull();
        dto.RuntClass.Should().BeNull();
        dto.SaleCop.Should().BeNull();
        dto.AppraisalCop.Should().BeNull();
        g.OrganismAmountCop.Should().BeNull();
    }

    [Fact]
    public async Task EU4_ComparendoSinValor_SeGuardaSinValor()
    {
        var dobles = new CotizacionDobles
        {
            AlConsultarMultas = (proveedor, _, _) => Task.FromResult(CotizacionDobles.ConMultas(proveedor, ("A1", null))),
        };

        var (g, dto) = await CotizarAsync(dobles);

        g.Fines.Should().ContainSingle().Which.AmountCop.Should().BeNull();
        dto.Fines.Single().AmountCop.Should().BeNull();
        dto.HasFines.Should().BeTrue();
        dto.Lines[4].ReasonCode.Should().Be("comparendo_sin_valor");
    }

    [Fact]
    public async Task Enmienda11_HayMultasSinLista_SeSigueAvisandoAlLeer()
    {
        var dobles = new CotizacionDobles
        {
            AlConsultarMultas = (proveedor, _, _) => Task.FromResult(CotizacionDobles.SoloCheck("multas", "warn", proveedor)),
        };

        var (_, dto) = await CotizarAsync(dobles);

        dto.HasFines.Should().BeTrue();
        dto.Fines.Should().BeEmpty();
        dto.FinesSources[0].Should().Be(new QuoteFinesSourceDto("vehicle", "answered", null, null, null));
    }

    [Fact]
    public async Task ClaseRunt_RaraDelProveedor_CabeEnLaColumna()
    {
        async Task<string?> Guardar(string clase) => (await CotizarAsync(ajustar: i => i with { ClaseRunt = clase })).Guardada.RuntClass;

        (await Guardar(new string('A', 200))).Should().HaveLength(80);
        (await Guardar("AUTO\0MOVIL\n")).Should().Be("AUTOMOVIL");
    }

    [Fact]
    public async Task Detalle_SiNoCabe_SeGuardaSinLaMatriz()
    {
        var clases = Enumerable.Range(0, 40).Select(i => new CotizacionMatrizClase(Guid.NewGuid(), $"C{i}", new string('ñ', 60))).ToList();
        var matriz = new CotizacionMatriz(clases,
            [.. Enumerable.Range(0, 100).Select(i => new CotizacionMatrizFila(Guid.NewGuid(), $"Tipo {i}", [.. clases.Select(c => new CotizacionMatrizCelda(c.Id, 1_000_000))]))]);

        var (g, dto) = await CotizarAsync(ajustar: i =>
        {
            var completo = ConOrganismoCompleto(i);
            return completo with { Organismo = completo.Organismo with { Matriz = matriz } };
        });

        g.Lines.First().Detail.Length.Should().BeLessThan(262_144);
        dto.Matrix.Should().BeNull();
        dto.OrganismBreakdown.Should().HaveCount(2);
        dto.AdditionalCharges.Should().ContainSingle();
    }

    // 200 cobros con sus textos al máximo de la tabla: con 3 bytes por carácter basta quitar los textos; con 4, no.
    [Theory]
    [InlineData("漢", 200)]
    [InlineData("😀", 1)]
    public async Task Enmienda13_CobrosConTextosAlMaximo_SeRecortanHastaCaber(string caracter, int cobrosMinimos)
    {
        var concepto = string.Concat(Enumerable.Repeat(caracter, 120));
        var tramites = string.Concat(Enumerable.Repeat(caracter, 300));
        var (g, dto) = await CotizarAsync(ajustar: i =>
        {
            var completo = ConOrganismoCompleto(i);
            return completo with
            {
                Organismo = completo.Organismo with
                {
                    CobrosAdicionales = [.. Enumerable.Range(0, 200).Select(_ => new CotizacionCobroAdicional(concepto, "SI", tramites, null, "FIJO", 1, null))],
                },
            };
        });

        var detalle = g.Lines.Single(l => l.Concept == "organism").Detail;
        (System.Text.Encoding.UTF8.GetByteCount(detalle) + detalle.Count(c => c is ',' or ':')).Should().BeLessThanOrEqualTo(262_144);
        dto.Matrix.Should().BeNull();
        dto.AdditionalCharges.Should().HaveCountGreaterThanOrEqualTo(cobrosMinimos).And.OnlyContain(c => c.ProceduresText == null && c.Concept == concepto);
        dto.OrganismBreakdown.Should().HaveCount(2);
        dto.Lines[0].AmountCop.Should().Be(350_000);
    }

    [Theory]
    [InlineData("borrador", true)]
    [InlineData("preparado", false)]
    [InlineData("rechazado", false)]
    public async Task HU15306_CanRequote_SoloEnBorrador(string estado, bool esperado) =>
        (await CotizarAsync(estado: estado)).Dto.CanRequote.Should().Be(esperado);

    [Fact]
    public async Task SF10_LoQueSeAudita_NoLlevaDatosPersonales()
    {
        var dobles = new CotizacionDobles
        {
            AlConsultarMultas = (proveedor, _, _) => Task.FromResult(CotizacionDobles.ConMultas(proveedor, ("CENTINELANUMERO", 10_000m))),
        };

        var (g, _) = await CotizarAsync(dobles, ConOrganismoCompleto);

        g.Fines.Should().ContainSingle().Which.FineNumber.Should().Be("CENTINELANUMERO");
        var auditado = JsonSerializer.Serialize(new { Quote = Sin(g), g.Lines });
        foreach (var centinela in new[] { "ABC123", "VINGUARDADO0000001", "VINDELRUNT00000001", "CENTINELANUMERO", "CENTINELA-MENSAJE" })
            auditado.Should().NotContain(centinela);

        static JsonNode Sin(ProcedureInstanceQuote quote)
        {
            var nodo = JsonSerializer.SerializeToNode(quote)!;
            nodo.AsObject().Remove("Fines");
            return nodo;
        }
    }

    [Fact]
    public async Task SG15_ListaCerradaDeCampos()
    {
        var dobles = new CotizacionDobles
        {
            AlConsultarMultas = (proveedor, _, _) => Task.FromResult(CotizacionDobles.ConMultas(proveedor, ("A1", 10_000m))),
        };
        var (_, dto) = await CotizarAsync(dobles, ConOrganismoCompleto);
        var json = JsonSerializer.SerializeToNode(
            dto with { Reconciliation = new QuoteReconciliationDto(Guid.NewGuid(), 1, 2, 3, CotizacionDobles.Ahora, true) }, Web)!;

        Campos(json).Should().BeEquivalentTo(
            "id", "procedureInstanceId", "quotedAt", "tariffYear", "frozenAt", "canRequote", "totalCop", "transitOffice", "runtClass",
            "canonicalClass", "saleCop", "appraisalCop", "saleBelowAppraisal", "taxOrSemaforizacionNotice", "hasFines", "lines",
            "organismBreakdown", "matrix", "additionalCharges", "finesSources", "fines", "reconciliation");
        Campos(json["transitOffice"]!).Should().BeEquivalentTo("id", "name");
        Campos(json["canonicalClass"]!).Should().BeEquivalentTo("id", "code", "name");
        Campos(json["lines"]![0]!).Should().BeEquivalentTo("concept", "group", "status", "amountCop", "label", "reasonCode", "warning", "source");
        Campos(json["organismBreakdown"]![0]!).Should().BeEquivalentTo("concept", "amountCop");
        Campos(json["matrix"]!).Should().BeEquivalentTo("classes", "rows");
        Campos(json["matrix"]!["classes"]![0]!).Should().BeEquivalentTo("id", "code", "name");
        Campos(json["matrix"]!["rows"]![0]!).Should().BeEquivalentTo("procedureTypeId", "name", "cells");
        Campos(json["matrix"]!["rows"]![0]!["cells"]![0]!).Should().BeEquivalentTo("classId", "totalCop", "used");
        Campos(json["additionalCharges"]![0]!).Should().BeEquivalentTo("concept", "applies", "proceduresText", "valueType", "amountCop", "rate");
        Campos(json["finesSources"]![0]!).Should().BeEquivalentTo("kind", "status", "reasonCode", "count", "amountCop");
        Campos(json["fines"]![0]!).Should().BeEquivalentTo("number", "amountCop", "sourceKind");
        Campos(json["reconciliation"]!).Should().BeEquivalentTo(
            "id", "invoiceAmountCop", "quotedOrganismAmountCop", "differenceCop", "reconciledAt", "isComparable");
        json.ToJsonString().Should().NotContain(Fila.ToString(), "la fila de tarifa usada es interna");
        dto.Fines[0].ToString().Should().NotContain("A1");

        static IEnumerable<string> Campos(JsonNode nodo) => nodo.AsObject().Select(p => p.Key);
    }
}
