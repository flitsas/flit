using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Identity;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Storage;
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
/// HU #15006 (Épica #14676, Feature #15000) — <c>GET /lotes/{id}/resultado</c>: 401 sin token, 403 sin <c>tramites.create</c>, 404 para un
/// lote ajeno (nunca 403), 409 con código estable (sin terminar, vencido), 200 con el contrato. Pipeline REAL; solo los repositorios, la
/// foto del lote, la visibilidad y la bandeja OT están sustituidos.
/// </summary>
public sealed class CargaDocumentosResultadoEndpointTests : IClassFixture<CargaDocumentosResultadoEndpointTests.Factory>
{
    private const string Base = "/api/v1/tramites/carga-documentos/lotes";
    private const string Permiso = "tramites.create";
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000015006");
    private static readonly Guid UsuarioId = Guid.Parse("15006000-0000-4000-8000-000000000001");
    private static readonly Guid LoteId = Guid.Parse("15006000-0000-4000-8000-0000000000b1");
    private static readonly Guid Tramite = Guid.Parse("15006000-0000-4000-8000-0000000000c1");
    private static readonly Guid ArchivoOk = Guid.Parse("15006000-0000-4000-8000-0000000000d1");
    private static readonly Guid ArchivoNo = Guid.Parse("15006000-0000-4000-8000-0000000000d2");

    private readonly Factory _factory;

    public CargaDocumentosResultadoEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HttpRequestMessage Pedido(string ruta, string? token)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, ruta);
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private Task<HttpResponseMessage> Consultar(Guid id) =>
        _factory.CreateClient().SendAsync(Pedido($"{Base}/{id}/resultado", Token([Permiso])), Ct);

    [Fact]
    public async Task SinToken_401_YNoSeTocaNingunRepositorio()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido($"{Base}/{LoteId}/resultado", null), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task SinElPermiso_403_YNoSeTocaNingunRepositorio()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido($"{Base}/{LoteId}/resultado", Token(["tramites.read"])), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden, await r.Content.ReadAsStringAsync(Ct));
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task UnLoteAjenoOInexistente_404_SinConfirmarQueExiste()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Completado);

        var r = await Consultar(Guid.NewGuid());

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_encontrado");
        await _factory.Revision.DidNotReceiveWithAnyArgs().ObtenerArchivosAsync(default, default, Ct);
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.ListoRevision, "resultado_no_disponible")]
    [InlineData(CargaDocumentosLoteEstado.Confirmando, "resultado_no_disponible")]
    [InlineData(CargaDocumentosLoteEstado.Cancelado, "resultado_no_disponible")]
    [InlineData(CargaDocumentosLoteEstado.Expirado, "lote_expirado")]
    public async Task LoteSinTerminarOVencido_409_conCodigoEstable(string estado, string codigo)
    {
        _factory.PonerLote(estado);

        var r = await Consultar(LoteId);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be(codigo);
        await _factory.Revision.DidNotReceiveWithAnyArgs().ObtenerArchivosAsync(default, default, Ct);
    }

    [Fact]
    public async Task LoteCompletadoPurgado_409_loteExpirado_sinServirNada()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Completado, purgado: true);

        var r = await Consultar(LoteId);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Codigo(r)).Should().Be("lote_expirado");
        await _factory.Revision.DidNotReceiveWithAnyArgs().ObtenerArchivosAsync(default, default, Ct);
    }

    [Fact]
    public async Task LoteTerminado_200_conElContratoYFiltraPorCompaniaYUsuarioDelToken()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.CompletadoParcial);

        var r = await Consultar(LoteId);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Lotes.Received(1).ObtenerDelPrincipalAsync(LoteId, TenantA, UsuarioId, Arg.Any<CancellationToken>());
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        var raiz = doc.RootElement;
        raiz.GetProperty("loteId").GetGuid().Should().Be(LoteId);
        raiz.GetProperty("estado").GetString().Should().Be("completado_parcial");
        var resumen = raiz.GetProperty("resumen");
        resumen.GetProperty("cargados").GetInt32().Should().Be(1);
        resumen.GetProperty("noCargados").GetInt32().Should().Be(1);
        resumen.GetProperty("reemplazados").GetInt32().Should().Be(0);
        resumen.GetProperty("tramites").GetInt32().Should().Be(1);
        var tramite = raiz.GetProperty("porTramite")[0];
        tramite.GetProperty("tramiteId").GetString().Should().Be("FT1-0000101");
        tramite.GetProperty("placa").GetString().Should().Be("ABC123");
        tramite.GetProperty("situacion").GetString().Should().Be("faltan_documentos");
        tramite.GetProperty("faltantes")[0].GetProperty("docTipo").GetString().Should().Be("rtm");
        tramite.GetProperty("archivosNoCargados")[0].GetProperty("motivoCodigo").GetString().Should().Be("desmarcado_por_usuario");
        raiz.GetProperty("porArchivo").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public void ElContratoOpenApiDescribeLaRutaElPermisoLosCodigosYElEsquema()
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
        var inicio = yaml!.IndexOf("/carga-documentos/lotes/{id}/resultado:", StringComparison.Ordinal);
        var fin = yaml.IndexOf("/carga-documentos/lotes/{id}/cancelar:", StringComparison.Ordinal);
        inicio.Should().BeGreaterThan(0);
        fin.Should().BeGreaterThan(inicio);
        var bloque = yaml[inicio..fin];
        bloque.Should().Contain("operationId: GetResultadoLoteCargaDocumentos").And.Contain("x-required-permission: tramites.create");
        foreach (var codigo in new[] { "lote_no_encontrado", "resultado_no_disponible", "lote_expirado" })
            bloque.Should().Contain(codigo);
        yaml.Should().Contain("ResultadoLoteCargaDocumentos:").And.Contain("TramiteResultadoCargaDocumentos:")
            .And.Contain("ArchivoResultadoCargaDocumentos:");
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
        public ICargaDocumentosRevisionRepository Revision { get; } = Substitute.For<ICargaDocumentosRevisionRepository>();
        public ICargaDocumentosContextoProveedor Contexto { get; } = Substitute.For<ICargaDocumentosContextoProveedor>();
        public ICargaDocumentosVisibilidad Visibilidad { get; } = Substitute.For<ICargaDocumentosVisibilidad>();

        public Factory() => Reiniciar();

        public void Reiniciar()
        {
            foreach (var s in new object[] { Lotes, Revision, Contexto, Visibilidad })
            {
                s.ClearReceivedCalls();
                s.ClearSubstitute(ClearOptions.ReturnValues);
            }

            // Por defecto: lote ajeno o inexistente (el dueño real es LoteId con UsuarioId/TenantA).
            Lotes.ObtenerDelPrincipalAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Lotes.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(CargaDocumentosSettings.Default));
        }

        public void SinLlamadas()
        {
            Lotes.ReceivedCalls().Should().BeEmpty();
            Revision.ReceivedCalls().Should().BeEmpty();
            Contexto.ReceivedCalls().Should().BeEmpty();
            Visibilidad.ReceivedCalls().Should().BeEmpty();
        }

        /// <summary>El lote del dueño (LoteId) en el estado pedido con un trámite, un archivo cargado y uno desmarcado.</summary>
        public void PonerLote(string estado, bool purgado = false)
        {
            var lote = new CargaDocumentosBatch
            {
                Id = LoteId, TenantId = TenantA, PrincipalKey = UsuarioId, RequestedByUserId = UsuarioId, Status = estado,
                TotalTramites = 1, FilesCount = 2, ConfirmedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-1), ExpiresAt = DateTimeOffset.UtcNow.AddHours(20),
                PurgedAt = purgado || estado == CargaDocumentosLoteEstado.Expirado ? DateTimeOffset.UtcNow : null,
            };
            Lotes.ObtenerDelPrincipalAsync(LoteId, TenantA, UsuarioId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(lote));
            Lotes.ObtenerTramitesAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<CargaDocumentosBatchTramite>>(
            [
                new CargaDocumentosBatchTramite
                {
                    Id = Guid.NewGuid(), TenantId = TenantA, BatchId = LoteId, ProcedureInstanceId = Tramite,
                    TramiteCode = "FT1-0000101", Plate = "ABC123", ProcedureId = "traspaso",
                },
            ]));
            Revision.ObtenerArchivosAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<CargaDocumentosFile>>(
            [
                new CargaDocumentosFile
                {
                    Id = ArchivoOk, TenantId = TenantA, BatchId = LoteId, OriginalName = "soat.pdf", TargetInstanceId = Tramite, ProposedDocTipo = "soat",
                    AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado, ConfirmStatus = CargaDocumentosConfirmEstado.Adjuntado,
                },
                new CargaDocumentosFile
                {
                    Id = ArchivoNo, TenantId = TenantA, BatchId = LoteId, OriginalName = "rtm.pdf", TargetInstanceId = Tramite, ProposedDocTipo = "rtm",
                    AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado, ConfirmStatus = CargaDocumentosConfirmEstado.Omitido,
                    ConfirmReasonCode = CargaDocumentosMotivos.DesmarcadoPorUsuario,
                },
            ]));
            var faltante = new FaltanteDocumentalDto("rtm", "RTM", true, FaltanteOrigen.Checklist, true, null, "rtm.pdf", true);
            Contexto.CargarAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult(
                new CargaDocumentosContextoLote(LoteId, new Dictionary<Guid, TramiteContextoLote>
                {
                    [Tramite] = new(new ProcedureInstanceRef(Tramite, TenantA, "FT1-0000101", "ABC123"), true, [faltante], [], 0),
                })));
            Visibilidad.ResolverVisiblesAsync(Arg.Any<CargaDocumentosPrincipal>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ProcedureInstanceRef>>([new ProcedureInstanceRef(Tramite, TenantA, "FT1-0000101", "ABC123")]));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.UseSetting("Security:ModulePermissionEnforcement:Enabled", "true");
            builder.ConfigureTestServices(services =>
            {
                // Sin los procesos en segundo plano de la carga (purga y worker): tocarían los repositorios sustituidos.
                var procesos = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                    && d.ImplementationType?.Name is "CargaDocumentosPurgaProcessor" or "CargaDocumentosProcessor").ToList();
                foreach (var d in procesos)
                    services.Remove(d);
                services.AddScoped(_ => Lotes);
                services.AddScoped(_ => Revision);
                services.AddScoped(_ => Contexto);
                services.AddScoped(_ => Visibilidad);
                services.AddScoped(_ => Substitute.For<ICargaDocumentosConfirmacionRepository>());
                services.AddScoped(_ => Substitute.For<ICargaDocumentosProcesoRepository>());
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
