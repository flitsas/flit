using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Domain.OtClientProcedures;
using Flit.Api.Identity;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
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
/// HU #14993 (Épica #14676, Feature #14991) — <c>POST /api/v1/tramites/carga-documentos/faltantes</c>: 401 / 403 / 400 y
/// camino feliz con el pipeline REAL (middleware de tenant, permiso, handlers). Solo los lectores de datos están
/// sustituidos; el principal que llega a la visibilidad se verifica contra el token, no contra el cuerpo.
/// <para>Uso de ejemplo: token con <c>tramites.create</c> y 12 ids visibles ⇒ 200 con 12 elementos en <c>items</c>.</para>
/// </summary>
public sealed class CargaDocumentosFaltantesEndpointTests : IClassFixture<CargaDocumentosFaltantesEndpointTests.Factory>
{
    private const string Ruta = "/api/v1/tramites/carga-documentos/faltantes";
    private const string Permiso = "tramites.create";

    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000014993");
    private static readonly Guid TenantB = Guid.Parse("c0000000-0000-4000-8000-0000000149b2");
    private static readonly Guid TenantOt = Guid.Parse("c0000000-0000-4000-8000-0000000149c3");
    private static readonly Guid UsuarioId = Guid.Parse("14993000-0000-4000-8000-000000000001");

    private readonly Factory _factory;

    public CargaDocumentosFaltantesEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Autenticación y permiso ───────────────────────────────────────────────────────────

    [Fact]
    public async Task SinToken_401_YNoSeLeeNada()
    {
        var response = await _factory.CreateClient().PostAsync(Ruta, Cuerpo(Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await _factory.Visibilidad.DidNotReceiveWithAnyArgs().ResolverVisiblesAsync(default!, default!, default);
    }

    [Fact]
    public async Task SinElPermiso_403_YNoSeLeeNada()
    {
        var response = await Cliente(Token(TenantA, "Radicador", ["tramites.read"])).PostAsync(Ruta, Cuerpo(Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, await response.Content.ReadAsStringAsync(Ct));
        await _factory.Visibilidad.DidNotReceiveWithAnyArgs().ResolverVisiblesAsync(default!, default!, default);
    }

    // ── 400 ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"instanceIds":[],"tramites":[]}""")]
    [InlineData("""{"tramites":[{"id":"  ","placa":null}]}""")]
    public async Task SeleccionVacia_400_ConMensajeClaro_SinCalcularNada(string json)
    {
        var response = await Cliente(Gestor()).PostAsync(Ruta, new StringContent(json, Encoding.UTF8, "application/json"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
        var raiz = await Raiz(response);
        raiz.GetProperty("error").GetString().Should().Be("seleccion_vacia");
        raiz.GetProperty("detail").GetString().Should().Be("Selecciona al menos un trámite.");
        await _factory.Visibilidad.DidNotReceiveWithAnyArgs().ResolverVisiblesAsync(default!, default!, default);
    }

    [Fact]
    public async Task Mas_de_100_400_IndicaElMaximo_SinCalcularNada()
    {
        var ids = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToArray();

        var response = await Cliente(Gestor()).PostAsync(Ruta, Cuerpo(ids), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
        var raiz = await Raiz(response);
        raiz.GetProperty("error").GetString().Should().Be("excede_tope_tramites");
        raiz.GetProperty("detail").GetString().Should().Contain("100").And.Contain("Quita 1");
        await _factory.Visibilidad.DidNotReceiveWithAnyArgs().ResolverVisiblesAsync(default!, default!, default);
        await _factory.Faltantes.DidNotReceiveWithAnyArgs().LeerAsync(default!, default, default);
    }

    [Fact]
    public async Task SuperAdminSinCompaniaElegida_400_CompaniaRequerida()
    {
        var response = await Cliente(SuperAdmin()).PostAsync(Ruta, Cuerpo(Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
        (await Raiz(response)).GetProperty("error").GetString().Should().Be("compania_requerida");
    }

    // ── 200 ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Gestor_12IdsVisiblesYEditables_200_ConUnElementoPorTramite_YElPrincipalSaleDelToken()
    {
        var ts = _factory.Sembrar(TenantA, 12);
        var client = Cliente(Gestor());
        // Un cliente malicioso intenta otra compañía por la cabecera y por el cuerpo: el servidor usa la del token.
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());
        var cuerpo = $$"""{"tenantId":"{{TenantB}}","perfil":"SuperAdmin","instanceIds":[{{string.Join(',', ts.Select(t => $"\"{t.Id}\""))}}]}""";

        var response = await client.PostAsync(Ruta, new StringContent(cuerpo, Encoding.UTF8, "application/json"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var raiz = await Raiz(response);
        raiz.GetProperty("items").GetArrayLength().Should().Be(12);
        raiz.GetProperty("noDisponibles").GetArrayLength().Should().Be(0);
        var primero = raiz.GetProperty("items")[0];
        primero.GetProperty("faltantes").GetArrayLength().Should().BeGreaterThan(0);
        primero.GetProperty("faltantes")[0].GetProperty("docTipo").GetString().Should().Be("soat");

        await _factory.Visibilidad.Received().ResolverVisiblesAsync(
            Arg.Is<CargaDocumentosPrincipal>(p =>
                p.Canal == "tramites" && p.TipoPrincipal == "usuario" && p.UsuarioId == UsuarioId
                && p.Perfil == CargaDocumentosPerfil.Gestor && p.TenantId == TenantA),
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>());
        await _factory.Visibilidad.DidNotReceive().ResolverVisiblesAsync(
            Arg.Is<CargaDocumentosPrincipal>(p => p.TenantId == TenantB), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task IdAjenoEIdInexistente_SalenComoNoEncontradoConElMismoTexto()
    {
        var propio = _factory.Sembrar(TenantA, 1).Single();
        var ajeno = _factory.Sembrar(TenantB, 1).Single(); // la visibilidad real del Gestor no lo devuelve
        var inexistente = Guid.NewGuid();

        var response = await Cliente(Gestor()).PostAsync(Ruta, Cuerpo(propio.Id, ajeno.Id, inexistente), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var raiz = await Raiz(response);
        raiz.GetProperty("items").GetArrayLength().Should().Be(1);
        var noDisp = raiz.GetProperty("noDisponibles").EnumerateArray().ToList();
        noDisp.Should().HaveCount(2);
        noDisp.Select(n => (n.GetProperty("codigo").GetString(), n.GetProperty("motivo").GetString()))
            .Should().OnlyContain(x => x.Item1 == "no_encontrado" && x.Item2 == "No encontramos este trámite entre los seleccionados.");
    }

    [Fact]
    public async Task PorIdLegibleYPlaca_SinInstanceIds_ResuelveDentroDelAlcance()
    {
        var ts = _factory.Sembrar(TenantA, 2);
        var cuerpo = $$"""{"tramites":[{"id":"{{ts[0].ReferenceNumber}}"},{"placa":"{{ts[1].Plate}}"},{"placa":"NOEXISTE1"}]}""";

        var response = await Cliente(Gestor()).PostAsync(Ruta, new StringContent(cuerpo, Encoding.UTF8, "application/json"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var raiz = await Raiz(response);
        raiz.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("instanceId").GetGuid())
            .Should().BeEquivalentTo(ts.Select(t => t.Id));
        var n = raiz.GetProperty("noDisponibles").EnumerateArray().Should().ContainSingle().Subject;
        n.GetProperty("codigo").GetString().Should().Be("no_encontrado");
        n.GetProperty("referencia").GetString().Should().Be("NOEXISTE1");
        n.GetProperty("instanceId").ValueKind.Should().Be(JsonValueKind.Null);
        await _factory.Referencias.Received().BuscarAsync(TenantA, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SuperAdminConCompaniaElegida_200_ConPerfilSuperAdminYEsaCompania_SinElClaim()
    {
        var ts = _factory.Sembrar(TenantB, 1);
        var client = Cliente(SuperAdmin());
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());

        var response = await client.PostAsync(Ruta, Cuerpo(ts[0].Id), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        (await Raiz(response)).GetProperty("items").GetArrayLength().Should().Be(1);
        await _factory.Visibilidad.Received().ResolverVisiblesAsync(
            Arg.Is<CargaDocumentosPrincipal>(p => p.Perfil == CargaDocumentosPerfil.SuperAdmin && p.TenantId == TenantB),
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>());
    }

    // ── OT: el principal se arma igual que en el lote (defecto de la suite E2E de #15019) ──────

    [Fact]
    public async Task Ot_ArmaElPrincipalConPerfilOt_ParaQueLaVisibilidadAplique_ElAlcanceDeClientes()
    {
        var ts = _factory.Sembrar(TenantOt, 1);

        var response = await Cliente(Token(TenantOt, "OtSabanetaClonado", [Permiso])).PostAsync(Ruta, Cuerpo(ts[0].Id), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        (await Raiz(response)).GetProperty("items").GetArrayLength().Should().Be(1);
        await _factory.Visibilidad.Received().ResolverVisiblesAsync(
            Arg.Is<CargaDocumentosPrincipal>(p => p.Perfil == CargaDocumentosPerfil.Ot && p.TenantId == TenantOt && p.UsuarioId == UsuarioId),
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>());
        await _factory.Visibilidad.DidNotReceive().ResolverVisiblesAsync(
            Arg.Is<CargaDocumentosPrincipal>(p => p.Perfil == CargaDocumentosPerfil.Gestor), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Ot_UnTramiteFueraDeSuAlcance_SaleComoInexistente_SinPistas()
    {
        // La visibilidad del OT (cliente Z fuera del alcance) no lo devuelve: idéntico a un id que no existe.
        var ajeno = _factory.Sembrar(TenantB, 1).Single();

        var response = await Cliente(Token(TenantOt, "OtSabanetaClonado", [Permiso])).PostAsync(Ruta, Cuerpo(ajeno.Id, Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var raiz = await Raiz(response);
        raiz.GetProperty("items").GetArrayLength().Should().Be(0);
        raiz.GetProperty("noDisponibles").EnumerateArray()
            .Should().HaveCount(2).And.OnlyContain(n => n.GetProperty("codigo").GetString() == "no_encontrado");
    }

    // ── Contrato OpenAPI ──────────────────────────────────────────────────────────────────

    [Fact]
    public void ElContratoOpenApiDescribeLaRutaLosCodigosYLosEsquemas()
    {
        var dir = AppContext.BaseDirectory;
        string? yaml = null;
        for (var d = new DirectoryInfo(dir); d is not null; d = d.Parent)
        {
            var candidato = Path.Combine(d.FullName, "contracts", "openapi", "core-api.v1.yaml");
            if (File.Exists(candidato))
            {
                yaml = File.ReadAllText(candidato);
                break;
            }
        }

        yaml.Should().NotBeNull("el contrato vive en contracts/openapi/core-api.v1.yaml");
        yaml.Should().Contain("/api/v1/tramites/carga-documentos/faltantes:")
            .And.Contain("operationId: postCargaDocumentosFaltantes")
            .And.Contain("CargaDocumentosSeleccion:")
            .And.Contain("FaltantesDocumentalesResponse:")
            .And.Contain("FaltanteDocumental:")
            .And.Contain("excede_tope_tramites");
    }

    // ── Soporte ───────────────────────────────────────────────────────────────────────────

    private static StringContent Cuerpo(params Guid[] ids) => new(
        $$"""{"instanceIds":[{{string.Join(',', ids.Select(i => $"\"{i}\""))}}]}""", Encoding.UTF8, "application/json");

    private static async Task<JsonElement> Raiz(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone();

    private HttpClient Cliente(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Gestor() => Token(TenantA, "Radicador", [Permiso]);

    private static string SuperAdmin() => Token(null, "SuperAdmin", []);

    private static string Token(Guid? tenant, string role, IEnumerable<string> permisos)
    {
        var claims = new List<Claim>
        {
            new("sub", UsuarioId.ToString()),
            new("role", role),
            new("role_code", role),
            new("entity_type", "COMPANY"),
        };
        if (tenant is { } t)
            claims.Add(new Claim("tenant_id", t.ToString()));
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

    /// <summary>
    /// Host con permisos por módulo encendidos y solo los lectores de datos sustituidos: la visibilidad devuelve los trámites
    /// sembrados que el principal pida Y pueda ver por compañía (como lo hace la defensa real del Gestor/Super Admin).
    /// </summary>
    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly List<ProcedureInstance> _universo = [];

        public ICargaDocumentosVisibilidad Visibilidad { get; } = Substitute.For<ICargaDocumentosVisibilidad>();
        public ICargaDocumentosEstadoReader Estados { get; } = Substitute.For<ICargaDocumentosEstadoReader>();
        public ICargaDocumentosFaltantesReader Faltantes { get; } = Substitute.For<ICargaDocumentosFaltantesReader>();
        public ICargaDocumentosReferenciaReader Referencias { get; } = Substitute.For<ICargaDocumentosReferenciaReader>();
        public IResolvedChecklistMatrixProvider Matriz { get; } = Substitute.For<IResolvedChecklistMatrixProvider>();
        public IDocumentTypeCatalog Catalogo { get; } = Substitute.For<IDocumentTypeCatalog>();

        public Factory() => Reiniciar();

        public void Reiniciar()
        {
            _universo.Clear();
            foreach (var s in new object[] { Visibilidad, Estados, Faltantes, Referencias, Matriz, Catalogo })
                s.ClearSubstitute();

            // Visibilidad: lo pedido que existe y es de la compañía del principal.
            Visibilidad.ResolverVisiblesAsync(Arg.Any<CargaDocumentosPrincipal>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var p = ci.Arg<CargaDocumentosPrincipal>();
                    var ids = ci.Arg<IReadOnlyCollection<Guid>>().ToHashSet();
                    IReadOnlyList<ProcedureInstanceRef> r = _universo
                        .Where(t => ids.Contains(t.Id) && t.TenantId == p.TenantId)
                        .Select(t => new ProcedureInstanceRef(t.Id, t.TenantId, t.ReferenceNumber, t.Plate))
                        .ToList();
                    return Task.FromResult(r);
                });
            Estados.LeerEstadosAsync(Arg.Any<IReadOnlyCollection<ProcedureInstanceRef>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var ids = ci.Arg<IReadOnlyCollection<ProcedureInstanceRef>>().Select(r => r.Id).ToHashSet();
                    IReadOnlyList<TramiteEstadoLectura> r = _universo
                        .Where(t => ids.Contains(t.Id)).Select(t => new TramiteEstadoLectura(t.Id, t.Status, false)).ToList();
                    return Task.FromResult(r);
                });
            Faltantes.LeerAsync(Arg.Any<IReadOnlyCollection<ProcedureInstanceRef>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var ids = ci.Arg<IReadOnlyCollection<ProcedureInstanceRef>>().Select(r => r.Id).ToHashSet();
                    IReadOnlyList<TramiteParaFaltantes> r = _universo
                        .Where(t => ids.Contains(t.Id)).Select(t => new TramiteParaFaltantes(t, [])).ToList();
                    return Task.FromResult(r);
                });
            Referencias.BuscarAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var tenant = ci.ArgAt<Guid>(0);
                    var ids = ci.ArgAt<IReadOnlyCollection<string>>(1);
                    var placas = ci.ArgAt<IReadOnlyCollection<string>>(2);
                    IReadOnlyList<ProcedureInstanceRef> r = _universo
                        .Where(t => t.TenantId == tenant
                                    && (ids.Contains(t.ReferenceNumber.ToUpperInvariant()) || placas.Contains((t.Plate ?? string.Empty).ToUpperInvariant())))
                        .Select(t => new ProcedureInstanceRef(t.Id, t.TenantId, t.ReferenceNumber, t.Plate))
                        .ToList();
                    return Task.FromResult(r);
                });
            Matriz.GetForAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ResolvedChecklistDoc>>([new ResolvedChecklistDoc("soat", "SOAT", true, 1)]));
            Catalogo.ListSystemGeneratedCodesAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlySet<string>>(new HashSet<string>()));
            Catalogo.GetRuleAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => Task.FromResult<DocumentTypeRule?>(
                    ci.Arg<string>() == "soat" ? new DocumentTypeRule("soat", [], 0) : null));
        }

        public IReadOnlyList<ProcedureInstance> Sembrar(Guid tenant, int cantidad)
        {
            var baseN = _universo.Count;
            var nuevos = Enumerable.Range(1, cantidad).Select(i =>
            {
                var n = baseN + i;
                return new ProcedureInstance
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant,
                    ProcedureType = new ProcedureType
                    {
                        Id = Guid.Parse("00000000-0000-0000-0000-0000000000a2"),
                        Code = "TRASPASO_STANDARD",
                        Name = "Traspaso",
                        Family = "TRASPASO",
                        GateProfile = "{}",
                    },
                    ProcedureTypeId = Guid.Parse("00000000-0000-0000-0000-0000000000a2"),
                    ReferenceNumber = $"FLT-{n:000000}",
                    Plate = $"AB{n:0000}",
                    Status = TramiteEstado.Borrador,
                    ChecklistEstado = "{}",
                    CreatedAt = DateTimeOffset.UtcNow,
                };
            }).ToList();
            _universo.AddRange(nuevos);
            return nuevos;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.UseSetting("Security:ModulePermissionEnforcement:Enabled", "true");
            builder.ConfigureTestServices(services =>
            {
                var procesos = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                    && d.ImplementationType?.Name is "CargaDocumentosPurgaProcessor" or "CargaDocumentosProcessor").ToList();
                foreach (var d in procesos)
                    services.Remove(d);
                services.AddScoped(_ => Visibilidad);
                services.AddScoped(_ => Estados);
                services.AddScoped(_ => Faltantes);
                services.AddScoped(_ => Referencias);
                services.AddScoped(_ => Matriz);
                services.AddScoped(_ => Catalogo);
                services.AddScoped<ITenantScopeResolver>(_ => new SingleScope());
                // Solo TenantOt es organismo de tránsito (perfil OT); el resto se trata como Gestor, como en el lote.
                services.RemoveAll<IOtClientProcedureRepository>();
                services.AddScoped(_ =>
                {
                    var bandeja = Substitute.For<IOtClientProcedureRepository>();
                    bandeja.ResolveTransitOfficeIdAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                        .Returns(ci => Task.FromResult<Guid?>(ci.ArgAt<Guid>(0) == TenantOt ? Guid.NewGuid() : null));
                    return bandeja;
                });
                // Hermético: las verificaciones opt-in de sesión (corte e inactividad) leen la base de identidad; sin
                // registrarlas el token solo se valida por firma, que es lo que estas pruebas necesitan.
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
