using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Identity;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Storage;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using NSubstitute.ClearExtensions;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// HU #14997 (Épica #14676, Feature #14995) — los endpoints del lote de carga masiva exigen autenticación (401) y el permiso
/// <c>tramites.create</c> (403), igual que el resto de Trámites y que <c>/faltantes</c> (F1). Pipeline REAL; solo el repositorio
/// del lote, el interruptor OCR y la bandeja OT están sustituidos.
/// <para>Uso de ejemplo: token sin <c>tramites.create</c> en POST /lotes ⇒ 403 y el repositorio no se toca.</para>
/// </summary>

/// <summary>
/// HU #15003 (Épica #14676, Feature #15000) — iniciar, revisión (consulta y decisiones) y cancelación del lote: 401 sin token,
/// 403 sin <c>tramites.create</c>, 404 para un lote ajeno (nunca 403), 409 con código estable y 400 para opciones inválidas.
/// Pipeline REAL; solo los repositorios, la foto del lote y la bandeja OT están sustituidos.
/// </summary>
public sealed class CargaDocumentosRevisionEndpointTests : IClassFixture<CargaDocumentosRevisionEndpointTests.Factory>
{
    private const string Base = "/api/v1/tramites/carga-documentos/lotes";
    private const string Permiso = "tramites.create";
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000015003");
    private static readonly Guid UsuarioId = Guid.Parse("15003000-0000-4000-8000-000000000001");
    private static readonly Guid LoteId = Guid.Parse("15003000-0000-4000-8000-0000000000b1");
    private static readonly Guid Ajeno = Guid.Parse("15003000-0000-4000-8000-0000000000b2");
    private static readonly Guid Tramite = Guid.Parse("15003000-0000-4000-8000-0000000000c1");
    private static readonly Guid ArchivoId = Guid.Parse("15003000-0000-4000-8000-0000000000d1");

    private readonly Factory _factory;

    public CargaDocumentosRevisionEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Rutas => new()
    {
        { "POST", Base + "/" + "00000000-0000-4000-8000-000000000001/iniciar" },
        { "GET", Base + "/" + "00000000-0000-4000-8000-000000000001/revision" },
        { "PATCH", Base + "/" + "00000000-0000-4000-8000-000000000001/revision" },
        { "POST", Base + "/" + "00000000-0000-4000-8000-000000000001/cancelar" },
    };

    private static HttpRequestMessage Pedido(string metodo, string ruta, string? token, string? json = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(metodo), ruta);
        if (metodo is "PATCH" or "POST" && ruta.EndsWith("/revision", StringComparison.Ordinal))
            req.Content = new StringContent(json ?? """{"decisiones":[]}""", Encoding.UTF8, "application/json");
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private Task<HttpResponseMessage> Enviar(string metodo, string ruta, string? json = null) =>
        _factory.CreateClient().SendAsync(Pedido(metodo, ruta, Token([Permiso]), json), Ct);

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinToken_401_YNoSeTocaNingunRepositorio(string metodo, string ruta)
    {
        var r = await _factory.CreateClient().SendAsync(Pedido(metodo, ruta, null), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _factory.SinLlamadas();
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinElPermiso_403_YNoSeTocaNingunRepositorio(string metodo, string ruta)
    {
        var r = await _factory.CreateClient().SendAsync(Pedido(metodo, ruta, Token(["tramites.read"])), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden, await r.Content.ReadAsStringAsync(Ct));
        _factory.SinLlamadas();
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task UnLoteAjenoOInexistente_404_SinConfirmarQueExiste(string metodo, string ruta)
    {
        var r = await Enviar(metodo, ruta, """{"decisiones":[{"archivoId":"15003000-0000-4000-8000-0000000000d1","incluir":true}]}""");

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_encontrado");
    }

    [Fact]
    public async Task Iniciar_conElDueno_202_YFiltraPorCompaniaYUsuarioDelToken()
    {
        _factory.Proceso.IniciarAsync(LoteId, TenantA, UsuarioId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(IniciarLoteCargaEstado.Iniciado));

        var r = await Enviar("POST", $"{Base}/{LoteId}/iniciar");

        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Proceso.Received(1).IniciarAsync(LoteId, TenantA, UsuarioId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(IniciarLoteCargaEstado.SinArchivos, "lote_sin_archivos")]
    [InlineData(IniciarLoteCargaEstado.NoAdmite, "lote_no_admite_archivos")]
    public async Task Iniciar_sinArchivosOYaTerminado_409(IniciarLoteCargaEstado estado, string codigo)
    {
        _factory.Proceso.IniciarAsync(LoteId, TenantA, UsuarioId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(estado));

        var r = await Enviar("POST", $"{Base}/{LoteId}/iniciar");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be(codigo);
    }

    [Fact]
    public async Task Cancelar_conElDueno_204()
    {
        _factory.Lotes.CancelarAsync(LoteId, TenantA, UsuarioId, UsuarioId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.Cancelado, new PurgaLoteCargaResultado(true, "cancelado", []))));

        var r = await Enviar("POST", $"{Base}/{LoteId}/cancelar");

        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Cancelar_loteQueYaSeConfirma_409_loteNoCancelable()
    {
        _factory.Lotes.CancelarAsync(LoteId, TenantA, UsuarioId, UsuarioId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.NoCancelable)));

        var r = await Enviar("POST", $"{Base}/{LoteId}/cancelar");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_cancelable");
    }

    [Fact]
    public async Task Revision_loteQueSigueAnalizando_409_loteNoListo_YNoSeLeenArchivos()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Analizando);

        var r = await Enviar("GET", $"{Base}/{LoteId}/revision");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_listo");
        await _factory.Revision.DidNotReceive().ObtenerArchivosAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Revision_loteVencido_409_loteExpirado_YNoSeLeenArchivos()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Expirado, DateTimeOffset.UtcNow);

        var r = await Enviar("GET", $"{Base}/{LoteId}/revision");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_expirado");
        await _factory.Revision.DidNotReceive().ObtenerArchivosAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Revision_listaConElPermiso_200_ConGruposYArchivos()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision);

        var r = await Enviar("GET", $"{Base}/{LoteId}/revision");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        var raiz = doc.RootElement;
        raiz.GetProperty("estado").GetString().Should().Be("listo_revision");
        raiz.GetProperty("resumen").GetProperty("marcados").GetInt32().Should().Be(1);
        var grupo = raiz.GetProperty("tramites")[0];
        grupo.GetProperty("id").GetString().Should().Be("FT1-0000101");
        grupo.GetProperty("opcionesTipo").EnumerateArray().Select(o => o.GetProperty("docTipo").GetString()).Should().Equal("soat", "otro", "anexos_generales");
        var archivo = grupo.GetProperty("archivos")[0];
        archivo.GetProperty("marcado").GetBoolean().Should().BeTrue();
        archivo.GetProperty("origenTipo").GetString().Should().Be("nombre");
        archivo.GetProperty("ocr").GetProperty("estado").GetString().Should().Be("sin_prompt");
        archivo.EnumerateObject().Select(p => p.Name).Should().NotContain(["storagePath", "ocrData"]);
    }

    [Fact]
    public async Task Revision_conVeredictoRechazado_200_DesmarcadoConMotivoYSinCamposExtraidos()
    {
        _factory.PonerLote(
            CargaDocumentosLoteEstado.ListoRevision,
            ocrData: "{\"_veredicto\":{\"status\":\"rejected\",\"reason\":\"vin_mismatch\",\"codigo\":\"vin_no_coincide\",\"mensaje\":\"El VIN del documento es X, no Y.\",\"desmarcar\":true}}");

        var r = await Enviar("GET", $"{Base}/{LoteId}/revision");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        var archivo = doc.RootElement.GetProperty("tramites")[0].GetProperty("archivos")[0];
        archivo.GetProperty("marcado").GetBoolean().Should().BeFalse();
        archivo.GetProperty("marcable").GetBoolean().Should().BeTrue();
        archivo.GetProperty("motivoCodigo").GetString().Should().Be("ocr_no_coincide");
        archivo.GetProperty("ocrStatus").GetString().Should().Be("rejected");
        archivo.GetProperty("ocrReason").GetString().Should().Be("vin_mismatch");
        archivo.GetProperty("ocr").GetProperty("mensaje").GetString().Should().Be("El VIN del documento es X, no Y.");
        archivo.EnumerateObject().Select(p => p.Name).Should().NotContain(["storagePath", "ocrData"]);
    }

    [Fact]
    public async Task Decisiones_validas_200_YRefrescanLaActividad()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision);
        _factory.Revision.GuardarDecisionesAsync(LoteId, TenantA, UsuarioId, Arg.Any<IReadOnlyList<DecisionArchivoAplicar>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(GuardarDecisionesEstado.Guardado));

        var r = await Enviar("PATCH", $"{Base}/{LoteId}/revision", $$"""{"decisiones":[{"archivoId":"{{ArchivoId}}","incluir":false}]}""");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Revision.Received(1).GuardarDecisionesAsync(
            LoteId, TenantA, UsuarioId,
            Arg.Is<IReadOnlyList<DecisionArchivoAplicar>>(d => d.Count == 1 && d[0].ArchivoId == ArchivoId && d[0].Incluir == false),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        doc.RootElement.GetProperty("actualizados")[0].GetProperty("marcado").GetBoolean().Should().BeFalse();
        doc.RootElement.GetProperty("resumen").GetProperty("marcados").GetInt32().Should().Be(0);
    }

    [Theory]
    [InlineData("""{"decisiones":[{"archivoId":"15003000-0000-4000-8000-0000000000d1","docTipo":"tipo_inventado"}]}""", "decision_tipo_invalido")]
    [InlineData("""{"decisiones":[{"archivoId":"15003000-0000-4000-8000-0000000000d1","instanceId":"15003000-0000-4000-8000-0000000000ee"}]}""", "decision_tramite_invalido")]
    [InlineData("""{"decisiones":[{"archivoId":"15003000-0000-4000-8000-0000000000ff","incluir":true}]}""", "decision_archivo_invalido")]
    [InlineData("""{"decisiones":[]}""", "decisiones_vacias")]
    public async Task Decisiones_invalidas_400_YNoSeGuardaNada(string cuerpo, string codigo)
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision);

        var r = await Enviar("PATCH", $"{Base}/{LoteId}/revision", cuerpo);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be(codigo);
        await _factory.Revision.DidNotReceive().GuardarDecisionesAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyList<DecisionArchivoAplicar>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Decisiones_loteQueYaNoEstaListo_409()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Confirmando);

        var r = await Enviar("PATCH", $"{Base}/{LoteId}/revision", $$"""{"decisiones":[{"archivoId":"{{ArchivoId}}","incluir":true}]}""");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_listo");
    }

    [Fact]
    public void ElContratoOpenApiDescribeLasRutasElPermisoYLosCodigosEstables()
    {
        string? yaml = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidato = Path.Combine(d.FullName, "contracts", "openapi", "core-api.v1.yaml");
            if (File.Exists(candidato))
            {
                yaml = File.ReadAllText(candidato);
                break;
            }
        }

        yaml.Should().NotBeNull("el contrato vive en contracts/openapi/core-api.v1.yaml");
        var inicio = yaml!.IndexOf("/carga-documentos/lotes/{id}/iniciar:", StringComparison.Ordinal);
        var fin = yaml.IndexOf("/api/v1/tramites/envio-ot-masivo/vista-previa:", StringComparison.Ordinal);
        inicio.Should().BeGreaterThan(0);
        var bloque = yaml[inicio..fin];
        bloque.Should().Contain("/carga-documentos/lotes/{id}/revision:").And.Contain("/carga-documentos/lotes/{id}/cancelar:")
            .And.Contain("/carga-documentos/lotes/{id}/archivos/{archivoId}/contenido:").And.Contain("/carga-documentos/lotes/{id}/reintentar:").And.Contain("lote_no_reintentable");
        bloque.Split("x-required-permission: tramites.create").Length.Should().Be(9, "iniciar, revisión (GET y PATCH), abrir archivo, confirmar y reintentar (HU #15004), resultado (HU #15006) y cancelar: cada ruta del lote exige tramites.create");
        foreach (var codigo in new[]
        {
            "lote_no_encontrado", "lote_sin_archivos", "lote_no_admite_archivos", "lote_no_listo", "lote_expirado", "lote_no_cancelable",
            "decisiones_vacias", "decision_archivo_invalido", "decision_tipo_invalido", "decision_tramite_invalido", "decision_no_marcable", "decision_no_reemplazable",
            "archivo_no_disponible", "archivo_tipo_no_visible",
        })
            bloque.Should().Contain(codigo);
        yaml.Should().Contain("RevisionLoteCargaDocumentos:").And.Contain("DecisionesRevisionCargaDocumentosRequest:")
            .And.Contain("DecisionesGuardadasCargaDocumentos:").And.Contain("archivosProcesados:");
    }

    private static async Task<string?> Codigo(HttpResponseMessage r)
    {
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
    }

    private static string Token(IEnumerable<string> permisos)
    {
        var claims = new List<Claim>
        {
            new("sub", UsuarioId.ToString()),
            new("role", "Radicador"),
            new("role_code", "Radicador"),
            new("entity_type", "COMPANY"),
            new("tenant_id", TenantA.ToString()),
        };
        claims.AddRange(permisos.Select(p => new Claim("permissions", p)));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
    }

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public ICargaDocumentosLoteRepository Lotes { get; } = Substitute.For<ICargaDocumentosLoteRepository>();
        public ICargaDocumentosProcesoRepository Proceso { get; } = Substitute.For<ICargaDocumentosProcesoRepository>();
        public ICargaDocumentosRevisionRepository Revision { get; } = Substitute.For<ICargaDocumentosRevisionRepository>();
        public ICargaDocumentosContextoProveedor Contexto { get; } = Substitute.For<ICargaDocumentosContextoProveedor>();

        public Factory() => Reiniciar();

        public void Reiniciar()
        {
            Lotes.ClearReceivedCalls();
            Proceso.ClearReceivedCalls();
            Revision.ClearReceivedCalls();
            Contexto.ClearReceivedCalls();
            Lotes.ClearSubstitute(ClearOptions.ReturnValues);
            Proceso.ClearSubstitute(ClearOptions.ReturnValues);
            Revision.ClearSubstitute(ClearOptions.ReturnValues);
            Contexto.ClearSubstitute(ClearOptions.ReturnValues);
            // Por defecto: lote ajeno o inexistente (el dueño real es LoteId con UsuarioId/TenantA).
            Lotes.ObtenerDelPrincipalAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Lotes.CancelarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new CancelarLoteCargaResultado(CancelarLoteCargaEstado.NoEncontrado)));
            Proceso.IniciarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(IniciarLoteCargaEstado.LoteNoEncontrado));
            Lotes.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(CargaDocumentosSettings.Default));
            Revision.GuardarDecisionesAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyList<DecisionArchivoAplicar>>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(GuardarDecisionesEstado.LoteNoEncontrado));
        }

        /// <summary>Verifica que ningún repositorio se tocó (la autorización corta antes).</summary>
        public void SinLlamadas()
        {
            Lotes.ReceivedCalls().Should().BeEmpty();
            Proceso.ReceivedCalls().Should().BeEmpty();
            Revision.ReceivedCalls().Should().BeEmpty();
            Contexto.ReceivedCalls().Should().BeEmpty();
        }

        /// <summary>El lote del dueño (LoteId) en el estado pedido, con un trámite y un archivo analizado.</summary>
        public void PonerLote(string estado, DateTimeOffset? purgado = null, string? ocrData = null)
        {
            var lote = new CargaDocumentosBatch
            {
                Id = LoteId, TenantId = TenantA, PrincipalKey = UsuarioId, RequestedByUserId = UsuarioId,
                Status = estado, PurgedAt = purgado, OcrApplied = false, TotalTramites = 1, FilesCount = 1,
            };
            Lotes.ObtenerDelPrincipalAsync(LoteId, TenantA, UsuarioId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(lote));
            Lotes.ObtenerTramitesAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<CargaDocumentosBatchTramite>>(
            [
                new CargaDocumentosBatchTramite { Id = Guid.NewGuid(), TenantId = TenantA, BatchId = LoteId, ProcedureInstanceId = Tramite, TramiteCode = "FT1-0000101", Plate = "ABC123", ProcedureId = "traspaso" },
            ]));
            Revision.ObtenerArchivosAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<CargaDocumentosFile>>(
            [
                new CargaDocumentosFile
                {
                    Id = ArchivoId, TenantId = TenantA, BatchId = LoteId, OriginalName = "soat.pdf", Mimetype = "application/pdf", SizeBytes = 10,
                    TargetInstanceId = Tramite, ProposedDocTipo = "soat", DocTipoSource = "nombre", AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado,
                    OcrState = ocrData is null ? CargaDocumentosOcrEstado.SinPrompt : CargaDocumentosOcrEstado.Ok, OcrData = ocrData,
                },
            ]));
            var faltante = new FaltanteDocumentalDto("soat", "SOAT", true, FaltanteOrigen.Checklist, true, null, "soat.pdf", true);
            Contexto.CargarAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult(
                new CargaDocumentosContextoLote(LoteId, new Dictionary<Guid, TramiteContextoLote>
                {
                    [Tramite] = new(new ProcedureInstanceRef(Tramite, TenantA, "FT1-0000101", "ABC123"), true, [faltante], [], 0),
                })));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.UseSetting("Security:ModulePermissionEnforcement:Enabled", "true");
            builder.ConfigureTestServices(services =>
            {
                // Sin los procesos en segundo plano de la carga (purga y worker de análisis): tocarían los repositorios sustituidos.
                var procesos = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                    && d.ImplementationType?.Name is "CargaDocumentosPurgaProcessor" or "CargaDocumentosProcessor").ToList();
                foreach (var d in procesos)
                    services.Remove(d);
                services.AddScoped(_ => Lotes);
                services.AddScoped(_ => Proceso);
                services.AddScoped(_ => Revision);
                services.AddScoped(_ => Contexto);
                services.AddScoped(_ => Substitute.For<ICargaDocumentosTemporales>());
                services.AddScoped(_ =>
                {
                    var ocr = Substitute.For<ICargaDocumentosOcrSwitch>();
                    ocr.GetAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new CargaDocumentosOcrConfig(true, 200)));
                    return ocr;
                });
                services.AddScoped(_ =>
                {
                    var bandeja = Substitute.For<IOtClientProcedureRepository>();
                    bandeja.ResolveTransitOfficeIdAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult<Guid?>(null));
                    return bandeja;
                });
                services.AddScoped<ITenantScopeResolver>(_ => new SingleScope());
                services.RemoveAll<ISessionCutoffReader>();
                services.RemoveAll<ISessionActivityReader>();
                services.RemoveAll<IProductAccessStore>();
                services.AddScoped(_ =>
                {
                    var store = Substitute.For<IProductAccessStore>();
                    store.GetTenantChainAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlyList<Guid>)[ci.ArgAt<Guid>(0)]);
                    store.GetTenantsWithProductEnabledAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                        .Returns(ci => (IReadOnlySet<Guid>)ci.ArgAt<IReadOnlyList<Guid>>(0).ToHashSet());
                    return store;
                });
            });
        }
    }

    private sealed class SingleScope : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }
}
