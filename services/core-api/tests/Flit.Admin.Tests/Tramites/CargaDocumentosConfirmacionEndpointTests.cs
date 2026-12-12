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
/// HU #15004 (Épica #14676, Feature #15000) — <c>POST /lotes/{id}/confirmar</c>: 401 sin token, 403 sin <c>tramites.create</c>, 404 para
/// un lote ajeno (nunca 403), 400 sin nada marcado o con el modo automático, 409 con código estable, 202 idempotente. Pipeline REAL;
/// solo los repositorios, la foto del lote y la bandeja OT están sustituidos.
/// </summary>
public sealed class CargaDocumentosConfirmacionEndpointTests : IClassFixture<CargaDocumentosConfirmacionEndpointTests.Factory>
{
    private const string Base = "/api/v1/tramites/carga-documentos/lotes";
    private const string Permiso = "tramites.create";
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000015004");
    private static readonly Guid UsuarioId = Guid.Parse("15004000-0000-4000-8000-000000000001");
    private static readonly Guid LoteId = Guid.Parse("15004000-0000-4000-8000-0000000000b1");
    private static readonly Guid Tramite = Guid.Parse("15004000-0000-4000-8000-0000000000c1");
    private static readonly Guid ArchivoId = Guid.Parse("15004000-0000-4000-8000-0000000000d1");

    private readonly Factory _factory;

    public CargaDocumentosConfirmacionEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HttpRequestMessage Pedido(string metodo, string ruta, string? token)
    {
        var req = new HttpRequestMessage(new HttpMethod(metodo), ruta);
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private Task<HttpResponseMessage> Enviar(string metodo, string ruta) =>
        _factory.CreateClient().SendAsync(Pedido(metodo, ruta, Token([Permiso])), Ct);

    [Fact]
    public async Task SinToken_401_YNoSeTocaNingunRepositorio()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("POST", $"{Base}/{LoteId}/confirmar", null), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task SinElPermiso_403_YNoSeTocaNingunRepositorio()
    {
        var r = await _factory.CreateClient().SendAsync(Pedido("POST", $"{Base}/{LoteId}/confirmar", Token(["tramites.read"])), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden, await r.Content.ReadAsStringAsync(Ct));
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task UnLoteAjenoOInexistente_404_SinConfirmarQueExiste()
    {
        var r = await Enviar("POST", $"{Base}/{Guid.NewGuid()}/confirmar");

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_encontrado");
        await _factory.Confirmacion.DidNotReceiveWithAnyArgs().ConfirmarAsync(default, default, default, default, default, default, Ct);
    }

    [Fact]
    public async Task Confirmar_conElDueno_202_ConElLoteYFiltraPorCompaniaYUsuarioDelToken()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision);
        _factory.Confirmacion.ConfirmarAsync(LoteId, TenantA, UsuarioId, UsuarioId, 1, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(ConfirmarLoteEstado.Confirmado));

        var r = await Enviar("POST", $"{Base}/{LoteId}/confirmar");

        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Confirmacion.Received(1).ConfirmarAsync(
            LoteId, TenantA, UsuarioId, UsuarioId, 1, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        doc.RootElement.GetProperty("id").GetGuid().Should().Be(LoteId);
    }

    [Fact]
    public async Task Confirmar_sinNadaMarcado_400_YNoCambiaElLote()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, incluir: false);

        var r = await Enviar("POST", $"{Base}/{LoteId}/confirmar");

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("sin_documentos_marcados");
        await _factory.Confirmacion.DidNotReceiveWithAnyArgs().ConfirmarAsync(default, default, default, default, default, default, Ct);
    }

    [Fact]
    public async Task Confirmar_modoAutomaticoPorRegla_400_conMensajeClaro()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, modo: CargaDocumentosConfirmacion.AutomaticaPorRegla);

        var r = await Enviar("POST", $"{Base}/{LoteId}/confirmar");

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("confirmacion_automatica_no_habilitada");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        doc.RootElement.GetProperty("detail").GetString().Should().Contain("automática");
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Analizando, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Cancelado, "lote_no_listo")]
    [InlineData(CargaDocumentosLoteEstado.Expirado, "lote_expirado")]
    public async Task Confirmar_loteQueNoEstaListo_409(string estado, string codigo)
    {
        _factory.PonerLote(estado);

        var r = await Enviar("POST", $"{Base}/{LoteId}/confirmar");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be(codigo);
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Confirmando)]
    [InlineData(CargaDocumentosLoteEstado.CompletadoParcial)]
    public async Task Confirmar_dosVeces_202_ConElMismoLoteYSinVolverAEncolar(string estado)
    {
        _factory.PonerLote(estado, confirmado: true);
        _factory.Confirmacion.ObtenerAvanceConfirmacionAsync(LoteId, TenantA, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AvanceConfirmacionLote(2, 1, 0)));

        var r = await Enviar("POST", $"{Base}/{LoteId}/confirmar");

        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        doc.RootElement.GetProperty("estado").GetString().Should().Be(estado);
        doc.RootElement.GetProperty("avance").GetProperty("archivosAdjuntados").GetInt32().Should().Be(2);
        await _factory.Confirmacion.DidNotReceiveWithAnyArgs().ConfirmarAsync(default, default, default, default, default, default, Ct);
    }

    // ── POST /lotes/{id}/reintentar (AC «Fallo parcial») ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Reintentar_sinToken_401_YSinElPermiso_403_SinTocarRepositorios()
    {
        var sinToken = await _factory.CreateClient().SendAsync(Pedido("POST", $"{Base}/{LoteId}/reintentar", null), Ct);
        var sinPermiso = await _factory.CreateClient().SendAsync(Pedido("POST", $"{Base}/{LoteId}/reintentar", Token(["tramites.read"])), Ct);

        sinToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        sinPermiso.StatusCode.Should().Be(HttpStatusCode.Forbidden, await sinPermiso.Content.ReadAsStringAsync(Ct));
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task Reintentar_unLoteAjeno_404_ConElCodigoEstable()
    {
        _factory.Reintento.ReintentarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ReintentarLoteResultado(ReintentarLoteEstado.NoEncontrado)));

        var r = await Enviar("POST", $"{Base}/{Guid.NewGuid()}/reintentar");

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("lote_no_encontrado");
    }

    [Fact]
    public async Task Reintentar_conElDueno_202_ConElLote_FiltraPorCompaniaYUsuarioDelToken_YSinCuerpoReintentaTodo()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Confirmando, confirmado: true);
        _factory.Reintento.ReintentarAsync(LoteId, TenantA, UsuarioId, UsuarioId, Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ReintentarLoteResultado(ReintentarLoteEstado.Reintentado, 2)));
        _factory.Confirmacion.ObtenerAvanceConfirmacionAsync(LoteId, TenantA, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AvanceConfirmacionLote(8, 0, 2)));

        var r = await Enviar("POST", $"{Base}/{LoteId}/reintentar");

        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Reintento.Received(1).ReintentarAsync(
            LoteId, TenantA, UsuarioId, UsuarioId, Arg.Is<IReadOnlyCollection<Guid>?>(x => x == null), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        doc.RootElement.GetProperty("id").GetGuid().Should().Be(LoteId);
        doc.RootElement.GetProperty("estado").GetString().Should().Be("confirmando");
        doc.RootElement.GetProperty("avance").GetProperty("archivosPorConfirmar").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task Reintentar_conArchivoIds_LosPasaAlRepositorio()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Confirmando, confirmado: true);
        _factory.Reintento.ReintentarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ReintentarLoteResultado(ReintentarLoteEstado.Reintentado, 1)));
        var req = Pedido("POST", $"{Base}/{LoteId}/reintentar", Token([Permiso]));
        req.Content = new StringContent($"{{\"archivoIds\":[\"{ArchivoId}\"]}}", Encoding.UTF8, "application/json");

        var r = await _factory.CreateClient().SendAsync(req, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Reintento.Received(1).ReintentarAsync(
            LoteId, TenantA, UsuarioId, UsuarioId, Arg.Is<IReadOnlyCollection<Guid>?>(x => x!.Single() == ArchivoId),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reintentar_dobleClic_202_ConElMismoLote()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Confirmando, confirmado: true);
        _factory.Reintento.ReintentarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ReintentarLoteResultado(ReintentarLoteEstado.YaReintentando)));

        var r1 = await Enviar("POST", $"{Base}/{LoteId}/reintentar");
        var r2 = await Enviar("POST", $"{Base}/{LoteId}/reintentar");

        r1.StatusCode.Should().Be(HttpStatusCode.Accepted);
        r2.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Theory]
    [InlineData(ReintentarLoteEstado.NoReintentable, "lote_no_reintentable")]
    [InlineData(ReintentarLoteEstado.Expirado, "lote_expirado")]
    [InlineData(ReintentarLoteEstado.LoteActivo, "lote_activo")]
    public async Task Reintentar_409_ConCodigoEstable(ReintentarLoteEstado estado, string codigo)
    {
        var otro = Guid.NewGuid();
        _factory.Reintento.ReintentarAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<Guid>?>(),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ReintentarLoteResultado(estado, 0, estado == ReintentarLoteEstado.LoteActivo ? otro : null)));

        var r = await Enviar("POST", $"{Base}/{LoteId}/reintentar");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be(codigo);
        if (estado == ReintentarLoteEstado.LoteActivo)
        {
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
            doc.RootElement.GetProperty("loteActivoId").GetGuid().Should().Be(otro);
        }
    }

    [Fact]
    public async Task GetLote_conConfirmacion_ExponeElAvanceAditivo()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Confirmando, confirmado: true);
        _factory.Confirmacion.ObtenerAvanceConfirmacionAsync(LoteId, TenantA, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AvanceConfirmacionLote(4, 2, 3)));

        var r = await Enviar("GET", $"{Base}/{LoteId}");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        var avance = doc.RootElement.GetProperty("avance");
        avance.GetProperty("archivosAdjuntados").GetInt32().Should().Be(4);
        avance.GetProperty("archivosNoCargados").GetInt32().Should().Be(2);
        avance.GetProperty("archivosPorConfirmar").GetInt32().Should().Be(3);
        avance.GetProperty("archivosTotal").GetInt32().Should().Be(1, "los campos del análisis siguen igual");
    }

    [Fact]
    public async Task GetLote_antesDeConfirmar_NoPagaElConteoDeConfirmacion()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Analizando);

        var r = await Enviar("GET", $"{Base}/{LoteId}");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Confirmacion.DidNotReceiveWithAnyArgs().ObtenerAvanceConfirmacionAsync(default, default, Ct);
    }

    [Fact]
    public void ElContratoOpenApiDescribeLaRutaElPermisoLosCodigosYElAvanceAditivo()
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
        var inicio = yaml!.IndexOf("/carga-documentos/lotes/{id}/confirmar:", StringComparison.Ordinal);
        var fin = yaml.IndexOf("/carga-documentos/lotes/{id}/cancelar:", StringComparison.Ordinal);
        inicio.Should().BeGreaterThan(0);
        fin.Should().BeGreaterThan(inicio);
        var bloque = yaml[inicio..fin];
        bloque.Should().Contain("operationId: ConfirmarLoteCargaDocumentos").And.Contain("x-required-permission: tramites.create");
        foreach (var codigo in new[]
        {
            "sin_documentos_marcados", "confirmacion_automatica_no_habilitada", "lote_no_encontrado", "lote_no_listo", "lote_expirado",
        })
            bloque.Should().Contain(codigo);
        yaml.Should().Contain("archivosAdjuntados:").And.Contain("archivosNoCargados:").And.Contain("archivosPorConfirmar:");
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
        public ICargaDocumentosConfirmacionRepository Confirmacion { get; } = Substitute.For<ICargaDocumentosConfirmacionRepository>();
        public ICargaDocumentosContextoProveedor Contexto { get; } = Substitute.For<ICargaDocumentosContextoProveedor>();
        public ICargaDocumentosReintentoRepository Reintento { get; } = Substitute.For<ICargaDocumentosReintentoRepository>();

        public Factory() => Reiniciar();

        public void Reiniciar()
        {
            Reintento.ClearReceivedCalls();
            Reintento.ClearSubstitute(ClearOptions.ReturnValues);
            Lotes.ClearReceivedCalls();
            Revision.ClearReceivedCalls();
            Confirmacion.ClearReceivedCalls();
            Contexto.ClearReceivedCalls();
            Lotes.ClearSubstitute(ClearOptions.ReturnValues);
            Revision.ClearSubstitute(ClearOptions.ReturnValues);
            Confirmacion.ClearSubstitute(ClearOptions.ReturnValues);
            Contexto.ClearSubstitute(ClearOptions.ReturnValues);
            // Por defecto: lote ajeno o inexistente (el dueño real es LoteId con UsuarioId/TenantA).
            Lotes.ObtenerDelPrincipalAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Lotes.ObtenerSettingsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(CargaDocumentosSettings.Default));
            Confirmacion.ObtenerAvanceConfirmacionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new AvanceConfirmacionLote(0, 0, 0)));
        }

        public void SinLlamadas()
        {
            Lotes.ReceivedCalls().Should().BeEmpty();
            Revision.ReceivedCalls().Should().BeEmpty();
            Confirmacion.ReceivedCalls().Should().BeEmpty();
            Contexto.ReceivedCalls().Should().BeEmpty();
            Reintento.ReceivedCalls().Should().BeEmpty();
        }

        /// <summary>El lote del dueño (LoteId) en el estado pedido, con un trámite y un archivo analizado (marcado salvo <paramref name="incluir"/>).</summary>
        public void PonerLote(string estado, bool incluir = true, string modo = CargaDocumentosConfirmacion.Manual, bool confirmado = false)
        {
            var lote = new CargaDocumentosBatch
            {
                Id = LoteId, TenantId = TenantA, PrincipalKey = UsuarioId, RequestedByUserId = UsuarioId,
                Status = estado, ConfirmationMode = modo, TotalTramites = 1, FilesCount = 1,
                ConfirmedAt = confirmado ? DateTimeOffset.UtcNow : null,
                PurgedAt = estado == CargaDocumentosLoteEstado.Expirado ? DateTimeOffset.UtcNow : null,
            };
            Lotes.ObtenerDelPrincipalAsync(LoteId, TenantA, UsuarioId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CargaDocumentosBatch?>(lote));
            Revision.ObtenerArchivosAsync(LoteId, TenantA, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<CargaDocumentosFile>>(
            [
                new CargaDocumentosFile
                {
                    Id = ArchivoId, TenantId = TenantA, BatchId = LoteId, OriginalName = "soat.pdf", Mimetype = "application/pdf", SizeBytes = 10,
                    TargetInstanceId = Tramite, ProposedDocTipo = "soat", DocTipoSource = "nombre", AnalysisStatus = CargaDocumentosAnalisisEstado.Analizado,
                    DecisionInclude = incluir ? null : false,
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
                // Sin los procesos en segundo plano de la carga (purga y worker): tocarían los repositorios sustituidos.
                var procesos = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                    && d.ImplementationType?.Name is "CargaDocumentosPurgaProcessor" or "CargaDocumentosProcessor").ToList();
                foreach (var d in procesos)
                    services.Remove(d);
                services.AddScoped(_ => Lotes);
                services.AddScoped(_ => Revision);
                services.AddScoped(_ => Confirmacion);
                services.AddScoped(_ => Reintento);
                services.AddScoped(_ => Contexto);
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
