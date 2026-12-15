using System.Text.Json.Nodes;
using Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #15066 — asignación por nombre/OCR y reglas de revisión del lote de licencias del OT.</summary>
public sealed class LicenciasOtReglasTests
{
    private static readonly Guid TenantCliente = Guid.NewGuid();
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static readonly TramiteAsignable[] Lote =
    [
        new(A, "FT2-0001001", "ABC123", "9BWZZZ377VT004251"),
        new(B, "FT2-0001002", "XYZ987", "9BWZZZ377VT004999"),
    ];

    [Fact]
    public void PorNombre_PlacaEnElNombre_AsignaAEseTramite()
    {
        var r = LicenciasOtAsignador.PorNombre("LT_ABC123.pdf", Lote);
        Assert.Equal(A, r.InstanceId);
        Assert.Equal(CargaDocumentosAsignacion.NombrePlaca, r.Fuente);
    }

    [Fact]
    public void PorNombre_IdEnElNombre_GanaSobreLaPlaca()
    {
        var r = LicenciasOtAsignador.PorNombre("FT2-0001002_ABC123.pdf", Lote);
        Assert.Equal(B, r.InstanceId);
        Assert.Equal(CargaDocumentosAsignacion.NombreId, r.Fuente);
    }

    [Fact]
    public void PorNombre_VinEnElNombre_Asigna()
    {
        var r = LicenciasOtAsignador.PorNombre("9BWZZZ377VT004999.pdf", Lote);
        Assert.Equal(B, r.InstanceId);
        Assert.Equal(CargaDocumentosAsignacion.NombreVin, r.Fuente);
    }

    [Fact]
    public void PorNombre_PlacaFueraDelLote_NoAsigna()
    {
        Assert.Null(LicenciasOtAsignador.PorNombre("QQQ111.pdf", Lote).InstanceId);
    }

    [Fact]
    public void PorNombre_AmbiguoEnUnNivel_NoAsigna()
    {
        Assert.Null(LicenciasOtAsignador.PorNombre("ABC123_XYZ987.pdf", Lote).InstanceId);
    }

    [Fact]
    public void PorOcr_PlacaLeida_Asigna()
    {
        var r = LicenciasOtAsignador.PorOcr("abc-123", null, Lote);
        Assert.Equal(A, r.InstanceId);
        Assert.Equal(CargaDocumentosAsignacion.OcrPlaca, r.Fuente);
    }

    [Fact]
    public void PorOcr_VinLeido_Asigna()
    {
        var r = LicenciasOtAsignador.PorOcr(null, "9BWZZZ377VT004251", Lote);
        Assert.Equal(A, r.InstanceId);
        Assert.Equal(CargaDocumentosAsignacion.OcrVin, r.Fuente);
    }

    [Fact]
    public void PorOcr_PlacaYVinDeTramitesDistintos_NoAsigna()
    {
        Assert.Null(LicenciasOtAsignador.PorOcr("ABC123", "9BWZZZ377VT004999", Lote).InstanceId);
    }

    [Fact]
    public void Cotejar_OtraPlaca_EsOtroVehiculo()
    {
        var c = LicenciasOtAsignador.Cotejar(true, "ZZZ000", null, "ABC123", null);
        Assert.True(c.OtroVehiculo);
        Assert.False(c.PlacaCoincide);
    }

    [Fact]
    public void Cotejar_JsonNoEsLicencia_ParecerFalso()
    {
        var data = new JsonObject { ["es_valido"] = false };
        Assert.False(LicenciasOtAsignador.Cotejar(data, "ABC123", null).Parece);
    }

    // ----- Revisión -----

    private static TramiteLicenciaDatos Tramite(Guid id, string estado, LicenciaVigenteLectura? vigente = null) =>
        new(id, TenantCliente, id == A ? "FT2-0001001" : "FT2-0001002", id == A ? "ABC123" : "XYZ987", null, estado, vigente);

    private static Dictionary<Guid, TramiteLicenciaDatos> Tramites(string estadoA = "entregado", LicenciaVigenteLectura? vigenteA = null) =>
        new() { [A] = Tramite(A, estadoA, vigenteA), [B] = Tramite(B, "aprobado") };

    private static CargaDocumentosFile Archivo(Guid? tramite, string? ocrLt = null, bool? incluir = null, Guid? decision = null) => new()
    {
        Id = Guid.NewGuid(),
        OriginalName = "x.pdf",
        TargetInstanceId = tramite,
        DecisionInstanceId = decision,
        DecisionInclude = incluir,
        AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado,
        OcrState = ocrLt is null ? CargaDocumentosOcrEstado.NoDisponible : CargaDocumentosOcrEstado.Ok,
        OcrData = ocrLt is null ? null : "{\"_veredicto\":{\"lt\":" + ocrLt + "}}",
    };

    [Fact]
    public void Evaluar_ArchivoLimpio_LlegaMarcado()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(A, "{\"parece\":true,\"placaLeida\":\"ABC123\"}")], Tramites()).Single();
        Assert.True(e.Marcado);
        Assert.Null(e.MotivoCodigo);
    }

    [Fact]
    public void Evaluar_OcrCaido_NoEsMotivo_QuedaMarcado()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(A)], Tramites()).Single();
        Assert.True(e.Marcado);
    }

    [Fact]
    public void Evaluar_OtroVehiculo_Desmarcado()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(A, "{\"parece\":true,\"placaLeida\":\"ZZZ000\"}")], Tramites()).Single();
        Assert.False(e.Marcado);
        Assert.Equal(CargaDocumentosMotivos.OtroVehiculo, e.MotivoCodigo);
        Assert.True(e.Marcable);
    }

    [Fact]
    public void Evaluar_NoParece_NoEsLicencia()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(A, "{\"parece\":false}")], Tramites()).Single();
        Assert.False(e.Marcado);
        Assert.Equal(CargaDocumentosMotivos.NoEsLicencia, e.MotivoCodigo);
    }

    [Fact]
    public void Evaluar_SinTramite_NoMarcable()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(null)], Tramites()).Single();
        Assert.False(e.Marcable);
        Assert.Equal(CargaDocumentosMotivos.SinTramite, e.MotivoCodigo);
    }

    [Fact]
    public void Evaluar_TramiteYaNoEntregado_EstadoInvalido()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(A)], Tramites("en_revision")).Single();
        Assert.False(e.Marcable);
        Assert.Equal(CargaDocumentosMotivos.EstadoInvalido, e.MotivoCodigo);
    }

    [Fact]
    public void Evaluar_YaTieneLicencia_YaCargado_DesmarcadoYMarcarloReemplaza()
    {
        var vigente = new LicenciaVigenteLectura(Guid.NewGuid(), "vieja.pdf", 10, "user", "flito", DateTimeOffset.UtcNow, null);
        var sinMarca = LicenciasOtRevisionRegla.Evaluar([Archivo(A)], Tramites(vigenteA: vigente)).Single();
        Assert.False(sinMarca.Marcado);
        Assert.Equal(CargaDocumentosMotivos.YaCargado, sinMarca.MotivoCodigo);

        var marcado = LicenciasOtRevisionRegla.Evaluar([Archivo(A, incluir: true)], Tramites(vigenteA: vigente)).Single();
        Assert.True(marcado.Marcado);
        Assert.True(marcado.Reemplazar);
    }

    [Fact]
    public void Evaluar_DosArchivosAlMismoTramite_AmbosRepetidaYDesmarcados()
    {
        var r = LicenciasOtRevisionRegla.Evaluar([Archivo(A), Archivo(A)], Tramites());
        Assert.All(r, e =>
        {
            Assert.False(e.Marcado);
            Assert.Equal(CargaDocumentosMotivos.Repetida, e.MotivoCodigo);
        });
    }

    [Fact]
    public void Evaluar_RepetidaYUnoMarcadoPorLaPersona_SoloEseQuedaMarcado()
    {
        var uno = Archivo(A, incluir: true);
        var otro = Archivo(A, incluir: false);
        var r = LicenciasOtRevisionRegla.Evaluar([uno, otro], Tramites());
        Assert.True(r[0].Marcado);
        Assert.False(r[1].Marcado);
    }

    [Fact]
    public void Evaluar_ElegirTramiteFueraDelLote_QuedaSinTramite()
    {
        var e = LicenciasOtRevisionRegla.Evaluar([Archivo(null, decision: Guid.NewGuid())], Tramites()).Single();
        Assert.Equal(CargaDocumentosMotivos.SinTramite, e.MotivoCodigo);
    }

    [Fact]
    public void OcrPrecomputado_QuitaElVeredictoInterno_YSinLecturaVaVacio()
    {
        var con = new CargaDocumentosFile { OcrState = CargaDocumentosOcrEstado.Ok, OcrData = "{\"es_valido\":true,\"_veredicto\":{\"x\":1}}" };
        var o = AdjuntarLicenciaOtArchivoHandler.OcrPrecomputado(con);
        Assert.True((bool)o["es_valido"]!);
        Assert.False(o.ContainsKey("_veredicto"));

        var sin = new CargaDocumentosFile { OcrState = CargaDocumentosOcrEstado.NoDisponible };
        Assert.Empty(AdjuntarLicenciaOtArchivoHandler.OcrPrecomputado(sin));
    }

    [Theory]
    [InlineData("estado_invalido", CargaDocumentosMotivos.EstadoInvalido)]
    [InlineData("not_found", CargaDocumentosMotivos.TramiteNoDisponible)]
    [InlineData("invalid_mime", CargaDocumentosMotivos.ArchivoCorrupto)]
    [InlineData("otra", CargaDocumentosMotivos.ErrorTecnico)]
    public void MotivoDe_MapeaErroresDeLaLtIndividual(string error, string esperado) =>
        Assert.Equal(esperado, AdjuntarLicenciaOtArchivoHandler.MotivoDe(error));

    [Theory]
    [InlineData("entregado", true)]
    [InlineData("aprobado", true)]
    [InlineData("en_revision", false)]
    [InlineData(null, false)]
    public void EstadoElegible_SoloEntregadoOAprobado(string? estado, bool esperado) =>
        Assert.Equal(esperado, LicenciasOtReglas.EstadoElegible(estado));
}
