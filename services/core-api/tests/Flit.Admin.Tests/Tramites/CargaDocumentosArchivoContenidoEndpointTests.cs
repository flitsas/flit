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
using Flit.Tramites.Application.UseCases.CargaDocumentos.Revision;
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
/// Épica #14676 (ruta «ver archivo» de la revisión) — <c>GET /lotes/{id}/archivos/{archivoId}/contenido</c>: 401 sin token, 403 sin
/// <c>tramites.create</c>, 404 indistinguible, 410 sin temporales, 415 por tipo, y en el 200 los encabezados que impiden que el
/// archivo ejecute nada (<c>nosniff</c>, <c>no-store</c>, <c>inline</c>, <c>sandbox</c>) más la traza <c>archivo_abierto</c>.
/// Pipeline REAL; solo los repositorios, los temporales (sin bucket) y la bandeja OT están sustituidos.
/// </summary>
public sealed class CargaDocumentosArchivoContenidoEndpointTests : IClassFixture<CargaDocumentosArchivoContenidoEndpointTests.Factory>
{
    private const string Base = "/api/v1/tramites/carga-documentos/lotes";
    private const string Permiso = "tramites.create";
    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000014676");
    private static readonly Guid UsuarioId = Guid.Parse("14676000-0000-4000-8000-000000000001");
    private static readonly Guid Otro = Guid.Parse("14676000-0000-4000-8000-000000000002");
    private static readonly Guid LoteId = Guid.Parse("14676000-0000-4000-8000-0000000000b1");
    private static readonly Guid ArchivoId = Guid.Parse("14676000-0000-4000-8000-0000000000d1");
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 contenido de prueba");

    private readonly Factory _factory;

    public CargaDocumentosArchivoContenidoEndpointTests(Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ruta(Guid? lote = null, Guid? archivo = null) => $"{Base}/{lote ?? LoteId}/archivos/{archivo ?? ArchivoId}/contenido";

    private Task<HttpResponseMessage> Pedir(string? token, Guid? lote = null, Guid? archivo = null, Guid? tenantHeader = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, Ruta(lote, archivo));
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (tenantHeader is { } t)
            req.Headers.Add("X-Tenant-Id", t.ToString());
        return _factory.CreateClient().SendAsync(req, Ct);
    }

    private static async Task<string?> Codigo(HttpResponseMessage r)
    {
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
    }

    [Fact]
    public async Task SinToken_401_YNoSeTocaNingunRepositorio()
    {
        var r = await Pedir(null);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task SinElPermiso_403_YNoSeTocaNingunRepositorio()
    {
        var r = await Pedir(Token(["tramites.read"]));

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden, await r.Content.ReadAsStringAsync(Ct));
        _factory.SinLlamadas();
    }

    [Fact]
    public async Task ElDueno_200_ConElContenidoYLosEncabezadosQueImpidenEjecutarNada()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, UsuarioId);

        var r = await Pedir(Token([Permiso]));

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await r.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(Pdf);
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        r.Content.Headers.ContentDisposition!.DispositionType.Should().Be("inline");
        r.Content.Headers.ContentDisposition.FileName.Should().Be("soat _.pdf", "el filename ASCII de respaldo no lleva la eñe");
        r.Content.Headers.GetValues("Content-Disposition").Single().Should().Contain("filename*=UTF-8''soat%20%C3%B1.pdf");
        r.Content.Headers.ContentDisposition.FileNameStar.Should().Be("soat ñ.pdf");
        r.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        r.Headers.GetValues("Cache-Control").Should().Equal("no-store, private");
        r.Headers.GetValues("Content-Security-Policy").Should().Equal("sandbox");
        r.Headers.Contains("Accept-Ranges").Should().BeFalse("sin rangos: cada rango descifraría y auditaría de nuevo");

        await _factory.Lotes.Received(1).RegistrarAuditoriaAsync(
            TenantA, LoteId, CargaDocumentosAuditEvento.ArchivoAbierto, UsuarioId,
            Arg.Is<string>(d => d == $"{{\"archivoId\":\"{ArchivoId:D}\"}}"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ElSuperAdmin_conXTenantId_200_DentroDeLaCompaniaQueAcota()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.Analizando, UsuarioId);

        var r = await Pedir(Token([], "SuperAdmin"), tenantHeader: TenantA);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await _factory.Lotes.Received(1).RegistrarAuditoriaAsync(
            TenantA, LoteId, CargaDocumentosAuditEvento.ArchivoAbierto, UsuarioId, Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ElSuperAdminSinXTenantId_404()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, UsuarioId);

        var r = await Pedir(Token([], "SuperAdmin"));

        r.StatusCode.Should().Be(HttpStatusCode.NotFound, await r.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task UnLoteDeOtraPersona_404_IgualQueUnoInexistente()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, Otro);

        var ajeno = await Pedir(Token([Permiso]));
        var inexistente = await Pedir(Token([Permiso]), lote: Guid.NewGuid());

        ajeno.StatusCode.Should().Be(HttpStatusCode.NotFound);
        inexistente.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Codigo(ajeno)).Should().Be("lote_no_encontrado").And.Be(await Codigo(inexistente));
        await _factory.Lotes.DidNotReceive().RegistrarAuditoriaAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnArchivoQueNoEsDelLote_404()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, UsuarioId);

        var r = await Pedir(Token([Permiso]), archivo: Guid.NewGuid());

        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Codigo(r)).Should().Be("lote_no_encontrado");
    }

    [Theory]
    [InlineData(CargaDocumentosLoteEstado.Cancelado)]
    [InlineData(CargaDocumentosLoteEstado.Completado)]
    [InlineData(CargaDocumentosLoteEstado.Expirado)]
    public async Task ConElLoteCerrado_410_archivoNoDisponible(string estado)
    {
        _factory.PonerLote(estado, UsuarioId);

        var r = await Pedir(Token([Permiso]));

        r.StatusCode.Should().Be(HttpStatusCode.Gone, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("archivo_no_disponible");
        r.Headers.Contains("Content-Security-Policy").Should().BeFalse("un error no es un archivo");
    }

    [Fact]
    public async Task ConDemasiadasAperturas_429_demasiadasAperturas_SinLeerNiAuditar()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, UsuarioId);
        _factory.Gate.TryAcquireAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IAperturaLease?>(null));

        var r = await Pedir(Token([Permiso]));

        r.StatusCode.Should().Be((HttpStatusCode)429, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("demasiadas_aperturas");
        (await r.Content.ReadAsStringAsync(Ct)).Should().Contain("Estás abriendo muchos archivos a la vez. Espera un momento.");
        await _factory.Temporales.DidNotReceiveWithAnyArgs().LeerAsync(default, default, default, default!, default!, default);
        await _factory.Lotes.DidNotReceiveWithAnyArgs().RegistrarAuditoriaAsync(default, default, default!, default, default, default);
    }

    [Fact]
    public async Task UnTipoNoPermitido_415_archivoTipoNoVisible()
    {
        _factory.PonerLote(CargaDocumentosLoteEstado.ListoRevision, UsuarioId, "text/html");

        var r = await Pedir(Token([Permiso]));

        r.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType, await r.Content.ReadAsStringAsync(Ct));
        (await Codigo(r)).Should().Be("archivo_tipo_no_visible");
    }

    private static string Token(IEnumerable<string> permisos, string rol = "Radicador")
    {
        var claims = new List<Claim>
        {
            new("sub", UsuarioId.ToString()),
            new("role", rol),
            new("role_code", rol),
            new("entity_type", "COMPANY"),
        };
        if (rol != "SuperAdmin")
            claims.Add(new Claim("tenant_id", TenantA.ToString()));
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
        public ICargaDocumentosArchivoLector Archivos { get; } = Substitute.For<ICargaDocumentosArchivoLector>();
        public ICargaDocumentosTemporales Temporales { get; } = Substitute.For<ICargaDocumentosTemporales>();
        public IAperturasArchivoGate Gate { get; } = Substitute.For<IAperturasArchivoGate>();

        public Factory() => Reiniciar();

        public void Reiniciar()
        {
            Lotes.ClearReceivedCalls();
            Archivos.ClearReceivedCalls();
            Temporales.ClearReceivedCalls();
            Gate.ClearReceivedCalls();
            Lotes.ClearSubstitute(ClearOptions.ReturnValues);
            Archivos.ClearSubstitute(ClearOptions.ReturnValues);
            Temporales.ClearSubstitute(ClearOptions.ReturnValues);
            Gate.ClearSubstitute(ClearOptions.ReturnValues);
            Gate.TryAcquireAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IAperturaLease?>(Substitute.For<IAperturaLease>()));
            Lotes.ObtenerDelPrincipalAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(null));
            Archivos.ObtenerParaAbrirAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosFile?>(null));
        }

        public void SinLlamadas()
        {
            Lotes.ReceivedCalls().Should().BeEmpty();
            Archivos.ReceivedCalls().Should().BeEmpty();
            Temporales.ReceivedCalls().Should().BeEmpty();
        }

        /// <summary>Un lote de <paramref name="dueno"/> en el estado pedido con UN archivo cuyo contenido (PDF) devuelven los temporales falsos.</summary>
        public void PonerLote(string estado, Guid dueno, string mime = "application/pdf")
        {
            var lote = new CargaDocumentosBatch
            {
                Id = LoteId, TenantId = TenantA, PrincipalKey = dueno, RequestedByUserId = dueno,
                Status = estado, DekWrapped = [1, 2, 3], FilesCount = 1,
            };
            Lotes.ObtenerDelPrincipalAsync(LoteId, TenantA, UsuarioId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosBatch?>(dueno == UsuarioId ? lote : null));
            Archivos.ObtenerParaAbrirAsync(LoteId, TenantA, ArchivoId, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CargaDocumentosFile?>(new CargaDocumentosFile
                {
                    Id = ArchivoId, TenantId = TenantA, BatchId = LoteId, OriginalName = "soat ñ.pdf", Mimetype = mime,
                    SizeBytes = Pdf.Length, StoragePath = "tmp/archivo",
                }));
            Temporales.LeerAsync(Arg.Any<byte[]?>(), LoteId, ArchivoId, "tmp/archivo", Arg.Any<Stream>(), Arg.Any<CancellationToken>())
                .Returns(async ci =>
                {
                    await ci.ArgAt<Stream>(4).WriteAsync(Pdf, ci.ArgAt<CancellationToken>(5));
                    return true;
                });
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
                services.AddScoped(_ => Lotes);
                services.AddScoped(_ => Archivos);
                services.AddScoped(_ => Temporales);
                services.RemoveAll<IAperturasArchivoGate>();
                services.AddSingleton(_ => Gate);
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
