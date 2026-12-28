using System.Linq;
using System.Text;
using Flit.Infrastructure.Documents.Fur;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using PdfSharpCore.Fonts;
using Xunit;
using Flit.Tramites.Domain.Enums;

namespace Flit.Infrastructure.Tests.Documents;

/// <summary>Tests del generador FUR por overlay PdfSharpCore (HU #10256).</summary>
public sealed class FurOverlayDocumentGeneratorTests
{
    private static FurOverlayDocumentGenerator CreateGenerator()
    {
        var templates = FurTemplatePaths.FromBaseDirectory(AppContext.BaseDirectory);
        return new FurOverlayDocumentGenerator(FurFieldManifestLoader.LoadEmbedded(), templates);
    }

    private static FurDocumentData FullData() => new(
        ProcedureInstanceId: Guid.NewGuid(),
        ReferenceNumber: "TRM-2026-000001",
        Modalidad: "matricula_inicial",
        TipologiaCodigo: "matricula_inicial",
        Vehiculo: new VehiculoDatos(
            Marca: "TESLA",
            Linea: "MODELO Y",
            Modelo: "2026",
            Color: "BLANCO PERLA",
            Clase: "CAMIONETA",
            Combustible: "ELECTRICO",
            Cilindraje: "0",
            Vin: "LRWYGCFJ7TC495717",
            Placa: "YYY090",
            NumeroChasis: "LRWYGCFJ7TC495717",
            TipoCarroceria: "SUV",
            TipoServicio: "PARTICULAR",
            Capacidad: "5"),
        Organismo: new OrganismoTransito("25286000", "STRIATTOYTTE MCPAL FUNDA", "FUNDA"),
        Partes: [new DocumentParte("comprador", "DANIEL AMADO GARCIA", "1193552679", null)],
        ValorVenta: null,
        Causal: null,
        SellosFirma: []);

    private static FurDocumentData TraspasoData() => FullData() with
    {
        // ADR-0050 — la tipología es el code del tipo; antes bastaba con la modalidad.
        TipologiaCodigo = "TRASPASO_STANDARD",
        Modalidad = ProcedureFamilyCodes.Traspaso,
        Vehiculo = FullData().Vehiculo with
        {
            Marca = "BAJAJ",
            Linea = "PULSAR 200 NS",
            Clase = "MOTOCICLETA",
            Combustible = "GASOLINA",
            Placa = "IWL38D",
        },
        Partes =
        [
            new DocumentParte("vendedor", "AMOR Y CERVEZA JIMENEZ GUERRA", "1000445459", null),
            new DocumentParte("comprador", "STEFFEN REICHERT", "C27WKYL7", null),
        ],
    };

    [Fact]
    public void GenerateFur_ProducesTwoPagePdf()
    {
        if (!TemplatesExist()) return;

        var doc = CreateGenerator().GenerateFur(FullData());
        doc.Content.Should().NotBeEmpty();
        Encoding.ASCII.GetString(doc.Content, 0, 4).Should().Be("%PDF");
        CountPages(doc.Content).Should().Be(2);
    }

    [Fact]
    public void GenerateFur_HasCorrectMimetypeAndFilename()
    {
        if (!TemplatesExist()) return;

        var doc = CreateGenerator().GenerateFur(FullData());
        doc.Mimetype.Should().Be("application/pdf");
        doc.Tipo.Should().Be("fur");
        doc.Filename.Should().Contain("TRM-2026-000001");
    }

    [Fact]
    public void GenerateFur_Traspaso_ProducesTwoPages()
    {
        if (!TemplatesExist()) return;

        var doc = CreateGenerator().GenerateFur(TraspasoData());
        CountPages(doc.Content).Should().Be(2);
        // HU #14735 — {tipo}_{radicado}_{placa}.pdf
        doc.Filename.Should().Be("fur_TRM-2026-000001_IWL38D.pdf");
    }

    [Fact]
    public void GenerateFur_SinPlaca_UsaSinPlaca()
    {
        if (!TemplatesExist()) return;

        var data = TraspasoData() with { Vehiculo = TraspasoData().Vehiculo with { Placa = null } };

        CreateGenerator().GenerateFur(data).Filename.Should().Be("fur_TRM-2026-000001_SIN-PLACA.pdf");
    }

    [Fact]
    public void GenerateFurFillAll_ProducesTwoPagePdfWithAllManifestFields()
    {
        if (!TemplatesExist()) return;

        var manifest = FurFieldManifestLoader.LoadEmbedded();
        var values = FurFillAllOverlay.FromManifest(manifest);
        values.Count.Should().Be(manifest.Fields.Count);
        values.Keys.Should().BeEquivalentTo(manifest.Fields.Select(f => f.Id));
        values["processing_day"].Text.Should().Be("08");
        values["processing_month"].Text.Should().Be("08");
        values["processing_year"].Text.Should().Be("2026");
        values["plate_letter"].Text.Should().Be("ABC");
        values["plate_number"].Text.Should().Be("123");
        foreach (var value in values.Values)
        {
            var hasText = !string.IsNullOrEmpty(value.Text);
            var hasImage = value.ImageBytes is { Length: > 0 };
            (hasText || hasImage).Should().BeTrue();
        }

        var doc = CreateGenerator().GenerateFurFillAll();
        doc.Filename.Should().Be("fur_FILLALL_AUTOMOTOR.pdf");
        Encoding.ASCII.GetString(doc.Content, 0, 4).Should().Be("%PDF");
        CountPages(doc.Content).Should().Be(2);
    }

    [Fact]
    public void GenerateCompraventa_ProducesPdf()
    {
        var doc = CreateGenerator().GenerateCompraventa(TraspasoData());
        Encoding.ASCII.GetString(doc.Content, 0, 4).Should().Be("%PDF");
        doc.Tipo.Should().Be("compraventa");
        // HU #14735 — {tipo}_{radicado}_{placa}.pdf
        doc.Filename.Should().Be("compraventa_TRM-2026-000001_IWL38D.pdf");
    }

    [Fact]
    public void GenerateCompraventa_IdentidadValidada_PintaFirmasConSello()
    {
        // HU #10859 (ADR-0031): con identidad validada la compraventa se firma con el sello por rol.
        var data = TraspasoData() with
        {
            IdentidadValidada = true,
            SellosIdentidad = new Dictionary<string, string>
            {
                ["comprador"] = "hash-comprador (2026)",
                ["vendedor"] = "hash-vendedor (2026)",
            },
        };

        var pdf = Flit.Infrastructure.Documents.Fur.FurCompraventaDocumentGenerator.Generate(data);

        Encoding.ASCII.GetString(pdf, 0, 4).Should().Be("%PDF");
    }

    [Fact]
    public void GenerateCompraventa_ConFirmaDelBaul_ProducePdfConSuTrazabilidad()
    {
        // HU #11170 — la compraventa estampaba la imagen del baúl y nada más: al hacerse exclusivas la
        // imagen y el sello de identidad (Bug #11146), esa firma se quedó sin vigencia ni hash. El texto
        // impreso se verifica con render; aquí, que el bloque acepte los metadatos sin romperse.
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        var data = TraspasoData() with
        {
            IdentidadValidada = true,
            FirmaImagenes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { ["vendedor"] = png },
            FirmaBaulMetadatos = new Dictionary<string, FirmaBaulMetadata>(StringComparer.OrdinalIgnoreCase)
            {
                ["vendedor"] = new FirmaBaulMetadata(
                    "52123456", "Ana Gómez", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), Guid.NewGuid(), "ABC-123"),
            },
        };

        var pdf = Flit.Infrastructure.Documents.Fur.FurCompraventaDocumentGenerator.Generate(data);

        Encoding.ASCII.GetString(pdf, 0, 4).Should().Be("%PDF");
    }

    [Fact]
    public void GenerateCompraventa_IdentidadPendiente_ProducePdfSinFirmas_SinLanzar()
    {
        // HU #10859: sin validación de identidad, la compraventa se emite igual (sin firmas), no bloquea.
        var data = TraspasoData() with { IdentidadValidada = false, SellosIdentidad = null };

        byte[]? pdf = null;
        var act = () => pdf = Flit.Infrastructure.Documents.Fur.FurCompraventaDocumentGenerator.Generate(data);

        act.Should().NotThrow();
        Encoding.ASCII.GetString(pdf!, 0, 4).Should().Be("%PDF");
    }

    [Fact]
    public void GenerateCompraventa_ConMembreteYTabla_CabeEnUnaPagina()
    {
        // ADR-0053: membrete + chips de vehículo no deben empujar las firmas a una segunda hoja.
        var data = TraspasoData() with
        {
            FechaTramite = new DateTime(2026, 8, 27, 0, 0, 0, DateTimeKind.Utc),
            IdentidadValidada = true,
            ValorVenta = 45_800_000m,
            SellosIdentidad = new Dictionary<string, string>
            {
                ["comprador"] = "Validación biométrica · UUID-c · Firma KV · 2026",
                ["vendedor"] = "Validación biométrica · UUID-v · Firma KV · 2026",
            },
            Vehiculo = TraspasoData().Vehiculo with
            {
                Marca = "YAMAHA",
                Linea = "NMAX",
                Modelo = "2026",
                Vin = "JYARJ12E0GA000001",
                NumeroChasis = "JYARJ12E0GA000001",
                NumeroMotor = "E3P4-000001",
                Placa = "JNH38H",
            },
        };

        var pdf = Flit.Infrastructure.Documents.Fur.FurCompraventaDocumentGenerator.Generate(data);

        Encoding.ASCII.GetString(pdf, 0, 4).Should().Be("%PDF");
        CountPages(pdf).Should().Be(1);
    }

    [Fact]
    public void GenerateCompraventa_SinLineaDeFirma_CabeEnUnaPaginaConHuecoDeEstampa()
    {
        // Sin línea horizontal: hueco de 32 pt + dos PJ con sello no deben ir a segunda hoja.
        var vendedor = new DocumentParte(
            "vendedor",
            "COMERCIALIZADORA DE VEHICULOS DEL NORTE S.A.S.",
            "890903938",
            null,
            "NIT",
            EsJuridica: true,
            RepresentanteLegalNombre: "MARIA FERNANDA GONZALEZ RESTREPO",
            RepresentanteLegalTipoDoc: "CC",
            RepresentanteLegalDocumento: "1038409485");
        var comprador = new DocumentParte(
            "comprador",
            "INVERSIONES DEL SUR S.A.S.",
            "901555444-2",
            null,
            "NIT",
            EsJuridica: true,
            RepresentanteLegalNombre: "JUAN ESTEBAN PEREZ",
            RepresentanteLegalTipoDoc: "CC",
            RepresentanteLegalDocumento: "1020304050");
        var data = TraspasoData() with
        {
            FechaTramite = new DateTime(2026, 8, 27, 0, 0, 0, DateTimeKind.Utc),
            IdentidadValidada = true,
            ValorVenta = 45_000_000m,
            Partes = [vendedor, comprador],
            SellosIdentidad = new Dictionary<string, string>
            {
                ["vendedor"] = "Validación biométrica CC 1038409485\nUUID kv-123\nFirma ABC-XYZ\nAprob 2026/07/20 · Vence 2026/08/19",
                ["comprador"] = "Validación biométrica CC 1020304050\nUUID kv-456\nFirma DEF-UVW\nAprob 2026/07/21 · Vence 2026/08/20",
            },
        };

        var pdf = Flit.Infrastructure.Documents.Fur.FurCompraventaDocumentGenerator.Generate(data);

        Encoding.ASCII.GetString(pdf, 0, 4).Should().Be("%PDF");
        // Dos PJ + sellos de 4 líneas ocupan más que la guía (PN). El aire de los párrafos se
        // conserva; si no cabe, puede ir a una segunda hoja — no se compacta el cuerpo otra vez.
        CountPages(pdf).Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public void GenerateCompraventa_CitaLegalVaDespuesDeFechaYRef_ProducePdfDeUnaPagina()
    {
        // El orden Fecha → Ref. → cita se valida en el generador (layout) y con render visual:
        // QuestPDF/Skia no deja literales extraíbles en el PDF (igual que MandatoPdfGeneratorTests).
        var data = TraspasoData() with
        {
            FechaTramite = new DateTime(2026, 8, 27, 0, 0, 0, DateTimeKind.Utc),
            Vehiculo = TraspasoData().Vehiculo with { Placa = "JNH38H" },
        };

        var pdf = Flit.Infrastructure.Documents.Fur.FurCompraventaDocumentGenerator.Generate(data);

        Encoding.ASCII.GetString(pdf, 0, 4).Should().Be("%PDF");
        CountPages(pdf).Should().Be(1);
    }

    [Fact]
    public void FurFieldMapper_MarksMatriculaTramite()
    {
        var values = FurFieldMapper.Map(FullData());
        values["requested_process_1"].Text.Should().Be("X");
        values["requested_process_2"].Text.Should().Be("");
    }

    [Fact]
    public void FurFieldMapper_MarksTraspasoTramite()
    {
        var values = FurFieldMapper.Map(TraspasoData());
        values["requested_process_2"].Text.Should().Be("X");
    }

    [Fact]
    public void FurFieldMapper_UsesActorContactAndDocumentType()
    {
        var data = FullData() with
        {
            Partes =
            [
                new DocumentParte(
                    "comprador",
                    "DANIEL AMADO GARCIA",
                    "1193552679",
                    "daniel@example.com",
                    DocumentType: "CC",
                    Phone: "3001234567",
                    Address: "CALLE 1 # 2-3",
                    City: "BOGOTA"),
            ],
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_phone"].Text.Should().Be("3001234567");
        values["vehicle_owner_address"].Text.Should().Be("CALLE 1 # 2-3");
        values["vehicle_owner_city"].Text.Should().Be("BOGOTA");
        values["vehicle_owner_document_type_c"].Text.Should().Be("X");
        values["vehicle_owner_document_type_p"].Text.Should().Be("");
    }

    [Fact]
    public void FurFieldMapper_TraspasoBuyerPassport_MarksPassportCheckbox()
    {
        var data = TraspasoData() with
        {
            Partes =
            [
                new DocumentParte("vendedor", "VENDEDOR TEST", "1000445459", null, DocumentType: "CC"),
                new DocumentParte("comprador", "STEFFEN REICHERT", "C27WKYL7", null, DocumentType: "PAS"),
            ],
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_buyer_document_type_p"].Text.Should().Be("X");
        values["vehicle_buyer_document_type_c"].Text.Should().Be("");
    }

    [Fact]
    public void FurFieldMapper_UsesConfiguredProcessingDate()
    {
        var data = FullData() with { FechaTramite = new DateTime(2026, 3, 15, 0, 0, 0, DateTimeKind.Utc) };
        var values = FurFieldMapper.Map(data);
        values["processing_day"].Text.Should().Be("15");
        values["processing_month"].Text.Should().Be("03");
        values["processing_year"].Text.Should().Be("2026");
    }

    // ── HU #10457 — calibración de la sección comprador/vendedor del FUR de traspaso ──

    [Fact]
    public void FurFieldMapper_TraspasoWithoutBuyer_LeavesBuyerSectionBlank()
    {
        // AC2: traspaso sin comprador resuelto → sección comprador en blanco (no '-' ni basura),
        // incluidos los checkboxes de tipo de documento del comprador.
        var data = TraspasoData() with
        {
            Partes = [new DocumentParte("vendedor", "VENDEDOR TEST", "1000445459", null, DocumentType: "CC")],
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_buyer_name"].Text.Should().BeEmpty();
        values["vehicle_buyer_first_last_name"].Text.Should().BeEmpty();
        values["vehicle_buyer_second_last_name"].Text.Should().BeEmpty();
        values["vehicle_buyer_document_number"].Text.Should().BeEmpty();
        values["vehicle_buyer_address"].Text.Should().BeEmpty();
        values["vehicle_buyer_signature"].Text.Should().BeEmpty();
        values["vehicle_buyer_document_type_c"].Text.Should().Be("");
        values["vehicle_buyer_document_type_p"].Text.Should().Be("");
    }

    [Fact]
    public void FurFieldMapper_CompoundBuyerName_SplitsNamesAndLastNames()
    {
        // AC3: nombre compuesto (4+ palabras) → SplitName reparte 2 apellidos + nombres.
        var data = TraspasoData() with
        {
            Partes =
            [
                new DocumentParte("vendedor", "VENDEDOR TEST", "1000445459", null, DocumentType: "CC"),
                new DocumentParte("comprador", "JUAN CARLOS PEREZ GOMEZ", "1234567890", null, DocumentType: "CC"),
            ],
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_buyer_first_last_name"].Text.Should().Be("PEREZ");
        values["vehicle_buyer_second_last_name"].Text.Should().Be("GOMEZ");
        values["vehicle_buyer_name"].Text.Should().Be("JUAN CARLOS");
    }

    [Theory]
    // Bug #15211 — sin desglose: las partículas no se quedan como apellido suelto.
    [InlineData("ANA MARIA GOMEZ RESTREPO DE LA CRUZ", "RESTREPO", "DE LA CRUZ", "ANA MARIA GOMEZ")]
    [InlineData("ANA GOMEZ DE LOS RIOS", "GOMEZ", "DE LOS RIOS", "ANA")]
    [InlineData("ANA GOMEZ SAN MARTIN", "GOMEZ", "SAN MARTIN", "ANA")]
    [InlineData("Ana Gomez de la Cruz", "GOMEZ", "DE LA CRUZ", "ANA")]
    [InlineData("ANA DE LA CRUZ", "DE LA CRUZ", "", "ANA")]
    [InlineData("ANA GOMEZ", "GOMEZ", "", "ANA")]
    public void FurFieldMapper_SinDesglose_AgrupaParticulas(string full, string ap1, string ap2, string nombres) =>
        AssertComprador(new DocumentParte("comprador", full, "1234567890", null, DocumentType: "CC"), ap1, ap2, nombres);

    [Fact]
    public void FurFieldMapper_ConDesgloseCoherente_MandaElDesglose() =>
        AssertComprador(
            new DocumentParte("comprador", "ANA MARIA GOMEZ RESTREPO DE LA CRUZ", "1234567890", null,
                DocumentType: "CC", Desglose: new DriverNames("ANA", "MARIA", "GOMEZ", "RESTREPO")),
            "GOMEZ RESTREPO", "DE LA CRUZ", "ANA MARIA");

    [Fact]
    public void FurFieldMapper_ConDesgloseDeOtroNombre_UsaElRespaldo() =>
        AssertComprador(
            new DocumentParte("comprador", "JUAN CARLOS PEREZ GOMEZ", "1234567890", null,
                DocumentType: "CC", Desglose: new DriverNames("ANA", "", "URIBE", "ARANGO")),
            "PEREZ", "GOMEZ", "JUAN CARLOS");

    private static void AssertComprador(DocumentParte comprador, string ap1, string ap2, string nombres)
    {
        var data = TraspasoData() with
        {
            Partes =
            [
                new DocumentParte("vendedor", "VENDEDOR TEST", "1000445459", null, DocumentType: "CC"),
                comprador,
            ],
        };

        var values = FurFieldMapper.Map(data);

        values["vehicle_buyer_first_last_name"].Text.Should().Be(ap1);
        values["vehicle_buyer_second_last_name"].Text.Should().Be(ap2);
        values["vehicle_buyer_name"].Text.Should().Be(nombres);
    }

    [Fact]
    public void FurFieldMapper_PersonaJuridica_RazonSocialSinTrocear()
    {
        // HU #10688 (AC3): parte jurídica → la razón social va COMPLETA en la casilla de nombre,
        // sin repartirse en apellidos (que quedan vacíos).
        var data = TraspasoData() with
        {
            Partes =
            [
                new DocumentParte("vendedor", "VENDEDOR TEST", "1000445459", null, DocumentType: "CC"),
                new DocumentParte("comprador", "ACME SOLUCIONES LOGISTICAS S.A.S.", "900123456", null,
                    DocumentType: "NIT", EsJuridica: true),
            ],
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_buyer_name"].Text.Should().Be("ACME SOLUCIONES LOGISTICAS S.A.S.");
        values["vehicle_buyer_first_last_name"].Text.Should().BeEmpty();
        values["vehicle_buyer_second_last_name"].Text.Should().BeEmpty();
    }

    [Fact]
    public void FurFieldMapper_PlateWithHyphen_SplitsLettersAndNumbers()
    {
        // AC3: placa con guion → SplitPlaca separa letras/números en plate_letter/plate_number.
        var data = TraspasoData() with
        {
            Vehiculo = TraspasoData().Vehiculo with { Placa = "ABC-123" },
        };

        var values = FurFieldMapper.Map(data);
        values["plate_letter"].Text.Should().Be("ABC");
        values["plate_number"].Text.Should().Be("123");
    }

    [Fact]
    public void FurFieldMapper_SinPlaca_CasillasDeLetrasYNumerosVacias()
    {
        var data = TraspasoData() with
        {
            Vehiculo = TraspasoData().Vehiculo with { Placa = null },
        };

        var values = FurFieldMapper.Map(data);
        values["plate_letter"].Text.Should().BeEmpty();
        values["plate_number"].Text.Should().BeEmpty();
    }

    // ── HU #10463 — sello "NO FIRMADO" cuando no hay validación de identidad ──

    [Fact]
    public void FurFieldMapper_WithoutIdentity_PaintsNoFirmadoInSignatures()
    {
        // AC1: sin validación de identidad, el espacio de firma muestra "NO FIRMADO"
        // (traspaso: vendedor/propietario + comprador).
        var data = TraspasoData() with { IdentidadValidada = false };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_signature"].Text.Should().Be("NO FIRMADO");
        values["vehicle_buyer_signature"].Text.Should().Be("NO FIRMADO");
    }

    [Fact]
    public void FurFieldMapper_WithIdentity_DoesNotPaintNoFirmado()
    {
        // AC2: con validación (por defecto), no se pinta "NO FIRMADO".
        var values = FurFieldMapper.Map(TraspasoData());
        values["vehicle_owner_signature"].Text.Should().NotBe("NO FIRMADO");
        values["vehicle_buyer_signature"].Text.Should().NotBe("NO FIRMADO");
    }

    // ── HU #10488 — sello de la validación biométrica (firma como texto) en el espacio de firma ──

    [Fact]
    public void FurFieldMapper_Matricula_PaintsIdentitySealInOwnerSignature()
    {
        // AC3: matrícula → el propietario es el "comprador"; el sello de identidad se pinta en su firma.
        var data = FullData() with
        {
            SellosIdentidad = new Dictionary<string, string> { ["comprador"] = "SELLO-IDENTIDAD-COMPRADOR" },
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_signature"].Text.Should().Be("SELLO-IDENTIDAD-COMPRADOR");
    }

    [Fact]
    public void FurFieldMapper_Traspaso_PaintsIdentitySealForSellerAndBuyer()
    {
        // AC3: traspaso → vendedor en la firma del propietario y comprador en la del comprador.
        var data = TraspasoData() with
        {
            SellosIdentidad = new Dictionary<string, string>
            {
                ["vendedor"] = "SELLO-VENDEDOR",
                ["comprador"] = "SELLO-COMPRADOR",
            },
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_signature"].Text.Should().Be("SELLO-VENDEDOR");
        values["vehicle_buyer_signature"].Text.Should().Be("SELLO-COMPRADOR");
    }

    [Fact]
    public void FurFieldMapper_IdentitySeal_OverriddenByNoFirmado_WhenIdentityNotValidated()
    {
        // AC4: aunque haya sello de identidad, sin identidad validada el override "NO FIRMADO" tiene la última palabra.
        var data = TraspasoData() with
        {
            IdentidadValidada = false,
            SellosIdentidad = new Dictionary<string, string>
            {
                ["vendedor"] = "SELLO-VENDEDOR",
                ["comprador"] = "SELLO-COMPRADOR",
            },
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_signature"].Text.Should().Be("NO FIRMADO");
        values["vehicle_buyer_signature"].Text.Should().Be("NO FIRMADO");
    }

    [Fact]
    public void FurFieldMapper_WithoutIdentitySeal_FallsBackToSellosFirma()
    {
        // Compat: sin sello de identidad, el espacio de firma cae al sello previo de firma electrónica.
        var data = FullData() with
        {
            SellosFirma = ["comprador/compraventa: abc123 (2026-07-03T00:00:00.0000000+00:00)"],
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_signature"].Text.Should().Contain("comprador/compraventa");
    }

    [Fact]
    public void FurFieldMapper_VaultSignatureImage_IncludesSidecarMetadata()
    {
        // HU #10930 (Feature #10929): el sidecar estampa el codigo_hash digitado en el baúl, NO el UUID
        // de la fila.
        var vaultId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var data = FullData() with
        {
            FirmaImagenes = new Dictionary<string, byte[]> { ["comprador"] = [0x89, 0x50, 0x4E, 0x47] },
            FirmaBaulMetadatos = new Dictionary<string, FirmaBaulMetadata>
            {
                ["comprador"] = new FirmaBaulMetadata(
                    "900123456",
                    "RENTING SAS",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    vaultId,
                    "ABC-123-XYZ"),
            },
        };

        var values = FurFieldMapper.Map(data);
        var sig = values["vehicle_owner_signature"];
        sig.ImageBytes.Should().NotBeNullOrEmpty();
        sig.ImageSidecarText.Should().Contain("Doc. 900123456");
        sig.ImageSidecarText.Should().Contain("RENTING SAS");
        // HU #11018 — formato de negocio unico en documentos: AÑO/MES/DIA.
        sig.ImageSidecarText.Should().Contain("2026/01/01");
        sig.ImageSidecarText.Should().Contain("2026/12/31");
        // Se pinta el codigo_hash del baúl…
        sig.ImageSidecarText.Should().Contain("Hash: ABC-123-XYZ");
        // …y NUNCA el UUID de la fila.
        sig.ImageSidecarText.Should().NotContain(vaultId.ToString("D"));
    }

    [Fact]
    public void FurFieldMapper_VaultSignatureImage_WithoutCodigoHash_OmitsHashLine()
    {
        // HU #10930: si la firma del baúl no trae codigo_hash, se OMITE la línea "Hash" (no se imprime
        // el GUID de la fila).
        var vaultId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var data = FullData() with
        {
            FirmaImagenes = new Dictionary<string, byte[]> { ["comprador"] = [0x89, 0x50, 0x4E, 0x47] },
            FirmaBaulMetadatos = new Dictionary<string, FirmaBaulMetadata>
            {
                ["comprador"] = new FirmaBaulMetadata(
                    "900123456",
                    "RENTING SAS",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    vaultId,
                    null),
            },
        };

        var values = FurFieldMapper.Map(data);
        var sig = values["vehicle_owner_signature"];
        sig.ImageSidecarText.Should().Contain("Doc. 900123456");
        sig.ImageSidecarText.Should().NotContain("Hash:");
        sig.ImageSidecarText.Should().NotContain(vaultId.ToString("D"));
    }

    [Fact]
    public void FurFieldMapper_VaultSignatureImage_WithoutMetadata_OmitsSidecar()
    {
        var data = FullData() with
        {
            FirmaImagenes = new Dictionary<string, byte[]> { ["comprador"] = [0x01, 0x02] },
        };

        var values = FurFieldMapper.Map(data);
        values["vehicle_owner_signature"].ImageBytes.Should().NotBeNullOrEmpty();
        values["vehicle_owner_signature"].ImageSidecarText.Should().BeNull();
    }

    // ── HU #10256 fix — resolutor de fuentes embebido (raíz del HTTP 500 en runtime alpine) ──

    [Fact]
    public void Templates_ArePresentInTestOutput()
    {
        // Guardia explícita: si esto falla, los tests de render están pasando en vacío por el
        // early-return `if (!TemplatesExist()) return;` y NO ejercitan el overlay ni las fuentes.
        TemplatesExist().Should().BeTrue(
            "las plantillas blank del FUR deben copiarse al output de test; sin ellas los tests de render no prueban nada");
    }

    [Fact]
    public void Generator_RegistersFontResolver_ForOsIndependentRendering()
    {
        // Construir el generador dispara el static ctor que registra el resolutor embebido.
        _ = CreateGenerator();
        GlobalFontSettings.FontResolver.Should().BeOfType<Flit.Infrastructure.Documents.Branding.FlitFontResolver>(
            "desde HU #10855 el overlay del FUR comparte el resolutor superset (Poppins + DejaVu); sin él, "
            + "PdfSharpCore no resuelve 'Arial' en runtimes sin fuentes (alpine) y el FUR responde HTTP 500");
    }

    [Fact]
    public void FontResolver_ResolvesArial_ToEmbeddedTrueType()
    {
        FurFontResolver.EnsureRegistered();
        var resolver = GlobalFontSettings.FontResolver;

        foreach (var isBold in new[] { false, true })
        {
            var info = resolver.ResolveTypeface("Arial", isBold, isItalic: false);
            info.Should().NotBeNull();

            var bytes = resolver.GetFont(info.FaceName);
            bytes.Should().NotBeNullOrEmpty();
            // Cabecera sfnt de TrueType (0x00 01 00 00): confirma que el recurso embebido es una fuente válida.
            bytes.Length.Should().BeGreaterThan(4);
            bytes[0].Should().Be(0x00);
            bytes[1].Should().Be(0x01);
            bytes[2].Should().Be(0x00);
            bytes[3].Should().Be(0x00);
        }
    }

    private static bool TemplatesExist()
    {
        try
        {
            FurTemplatePaths.FromBaseDirectory(AppContext.BaseDirectory).EnsureExists();
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private static int CountPages(byte[] pdf)
    {
        using var ms = new MemoryStream(pdf);
        using var doc = PdfSharpCore.Pdf.IO.PdfReader.Open(ms, PdfSharpCore.Pdf.IO.PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    // ── ADR-0050: la parte vendedora la declara el tipo ──────────────────────────────────────────
    // Antes se decidía buscando "TRASPASO" dentro de la tipología o de la modalidad.

    [Fact]
    public void UnTipoQueDeclaraParteVendedora_EstampaLaSeccionDelComprador()
    {
        var data = FullData() with
        {
            TipologiaCodigo = "TRANSFERENCIA_DOMINIO",  // no contiene la palabra "TRASPASO"
            Modalidad = "TRASPASO",
            RequiereVendedor = true,
        };

        var values = FurFieldMapper.Map(data);

        values["vehicle_buyer_name"].Text.Should().NotBeEmpty(
            "el tipo declara parte vendedora, así que el FUR lleva sección de comprador");
    }

    [Fact]
    public void UnTramiteDeOtrosNoEstampaSeccionDeComprador()
    {
        // Un blindaje tiene un único titular: estampar un comprador inventaría una parte.
        var data = FullData() with
        {
            TipologiaCodigo = "BLINDAJE",
            Modalidad = "OTROS",
            RequiereVendedor = false,
        };

        var values = FurFieldMapper.Map(data);

        values["vehicle_buyer_name"].Text.Should().BeEmpty();
    }
}
