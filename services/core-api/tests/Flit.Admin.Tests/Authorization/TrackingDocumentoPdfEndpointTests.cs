using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Api.Authorization;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Platform.Domain.Access;
using Flit.Modules.Quipux.Domain.LogQx;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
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
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>
/// Feature B (Oleada 1) — alcance HTTP de los PDF de LOG QX (<c>/admin/log-qx/{id}/pdf</c>), Confirmación RUNT
/// (<c>/admin/runt-confirmation/attempts/{id}/pdf</c>) e historial por placa (<c>/tramites/instances/plate-history/pdf</c>): el
/// mismo permiso que la pantalla (sin él → 403), Super Admin por bypass, inexistente → 404 H-2, fallo de lectura o de armado → 500
/// H-1 sin detalle interno, tope → H-1, y en la placa el MISMO alcance por compañía que la pantalla y todas las páginas en orden
/// ascendente. Host real sin PostgreSQL (patrón de <c>TrackingPdfEndpointTests</c>).
/// </summary>
public sealed class TrackingDocumentoPdfEndpointTests : IClassFixture<TrackingDocumentoPdfEndpointTests.DocumentoFactory>
{
    private static readonly Guid TenantA = Guid.Parse("d3000000-0000-4000-8000-0000000000a1");
    private static readonly Guid UsuarioId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 14, 0, 0, TimeSpan.Zero);

    private const string LogQxH1 = "No se pudo generar el PDF del LOG QX: fallo al armar el archivo.";
    private const string LogQxH2 = "No puedes descargar el LOG QX de esta radicación: está fuera de tu alcance.";
    private const string RuntH1 = "No se pudo generar el PDF del intento de confirmación RUNT: fallo al armar el archivo.";
    private const string RuntH2 = "No puedes descargar este intento de confirmación RUNT: está fuera de tu alcance.";
    private const string PlacaH1 = "No se pudo generar el PDF del historial de la placa: fallo al armar el archivo.";

    private readonly DocumentoFactory _factory;

    public TrackingDocumentoPdfEndpointTests(DocumentoFactory factory)
    {
        _factory = factory;
        _factory.Reset();
    }

    // ── LOG QX ─────────────────────────────────────────────────────────────

    private static string UrlLogQx(Guid id) => $"/api/v1/admin/log-qx/{id}/pdf";

    private void Radicacion(Guid id, int eventos = 3)
    {
        _factory.Quipux.GetRadicacionAsync(id, Arg.Any<CancellationToken>()).Returns(new QuipuxTrazabilidadRadicacion
        {
            Id = id, ProcedureInstanceId = Guid.NewGuid(), ReferenceNumber = "FT1-0000777", Plate = "ABC123",
            ProcedureTypeName = "Traspaso", ClientTenantId = TenantA, ClientTenantName = "Empresa A", TransitOfficeName = "Medellín",
            DocumentoQx = "DOC-1", Status = "aprobado", CreatedAt = T0, CompletedAt = T0.AddDays(2), Intento = 1, TotalIntentos = 1,
        });
        // Etapas que NO son latido: cada evento es un hito (sin agrupar).
        _factory.Quipux.ListEventosParaHitosAsync(id, Arg.Any<CancellationToken>()).Returns(
            Enumerable.Range(0, eventos)
                .Select(i => new QuipuxEventoResumen("registro_error", "error_transitorio", T0.AddMinutes(i), 120, 72, null, null, null))
                .ToList());
    }

    [Fact]
    public async Task LogQx_ConElPermisoDeLaPantalla_200_PdfConNombreDeArchivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id);

        var response = await Client(Token("Soporte", TenantA, "logqx.read")).GetAsync(UrlLogQx(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("logqx-FT1-0000777.pdf");
        (await response.Content.ReadAsByteArrayAsync(ct)).Take(4).Should().Equal(0x25, 0x50, 0x44, 0x46);
        _factory.Capturados.Should().ContainSingle().Which.Secciones.Should().ContainSingle()
            .Which.Should().BeOfType<SeccionLinea>().Which.Tarjetas.Should().HaveCount(3);
    }

    [Fact]
    public async Task LogQx_SinElPermiso_403_YNoLeeLaRadicacion()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id);

        var response = await Client(Token("AdminCompany", TenantA, "tramites.read")).GetAsync(UrlLogQx(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _factory.Quipux.DidNotReceiveWithAnyArgs().GetRadicacionAsync(default, default);
    }

    [Fact]
    public async Task LogQx_SuperAdminSinSlug_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id);

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlLogQx(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task LogQx_Anonimo_401()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _factory.CreateClient().GetAsync(UrlLogQx(Guid.NewGuid()), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task LogQx_Inexistente_404_ConElTextoH2()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlLogQx(Guid.NewGuid()), ct);

        await DebeSerProblema(response, HttpStatusCode.NotFound, LogQxH2, ct);
    }

    [Fact]
    public async Task LogQx_MasHitosQueElTope_500_ConElTextoH1_SinPdfParcial()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id, eventos: 5001);

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlLogQx(id), ct);

        await DebeSerProblema(response, HttpStatusCode.InternalServerError, LogQxH1, ct);
        _factory.Capturados.Should().BeEmpty();
    }

    [Fact]
    public async Task LogQx_JustoEnElTope_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id, eventos: 5000);
        _factory.GeneradorReal = false; // el armado real de 5 000 tarjetas no es lo que se prueba aquí

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlLogQx(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        ((SeccionLinea)_factory.Capturados.Single().Secciones[0]).Tarjetas.Should().HaveCount(5000);
    }

    [Fact]
    public async Task LogQx_FalloDeLectura_500_ConElTextoH1_SinDetalleInterno()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.Quipux.GetRadicacionAsync(id, Arg.Any<CancellationToken>())
            .Returns<QuipuxTrazabilidadRadicacion?>(_ => throw new InvalidOperationException("db caída"));

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlLogQx(id), ct);

        var body = await DebeSerProblema(response, HttpStatusCode.InternalServerError, LogQxH1, ct);
        body.Should().NotContain("db caída");
    }

    [Fact]
    public async Task LogQx_FalloDelGenerador_500_ConElTextoH1_SinDetalleInterno()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id);
        _factory.Falla = true;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlLogQx(id), ct);

        var body = await DebeSerProblema(response, HttpStatusCode.InternalServerError, LogQxH1, ct);
        body.Should().NotContain("detalle interno");
    }

    [Fact]
    public async Task LogQx_RadicacionDeOtraCompania_200_IgualQueLaPantalla()
    {
        // LOG QX es una consola de plataforma (soporte): la pantalla no acota por compañía, y el PDF hereda EXACTAMENTE eso.
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Radicacion(id); // ClientTenantId = TenantA
        var otra = Guid.Parse("d3000000-0000-4000-8000-0000000000b2");
        var client = Client(Token("Soporte", otra, "logqx.read"));

        var pantalla = await client.GetAsync($"/api/v1/admin/log-qx/{id}/hitos", ct);
        var pdf = await client.GetAsync(UrlLogQx(id), ct);

        pantalla.StatusCode.Should().Be(HttpStatusCode.OK);
        pdf.StatusCode.Should().Be(HttpStatusCode.OK, await pdf.Content.ReadAsStringAsync(ct));
    }

    // ── Confirmación RUNT ──────────────────────────────────────────────────

    private static string UrlRunt(Guid id) => $"/api/v1/admin/runt-confirmation/attempts/{id}/pdf";

    private void Intento(Guid id)
    {
        var fila = new RuntConfirmationAttemptRow(
            id, T0, Guid.NewGuid(), "FT2-0000123", "TRASPASO", "Traspaso", "TRASPASO", "XYZ987", null, TenantA, "Empresa A",
            "kyverum_runt", "plate_pair", 2, "discrepancy", "El proveedor no encontró el vehículo con el documento del propietario del expediente.",
            "v3", Guid.NewGuid(), null, "discrepancia", HasRaw: true);
        _factory.Runt.GetAttemptAsync(id, Arg.Any<CancellationToken>())
            .Returns(new RuntConfirmationAttemptDetail(fila, Guid.NewGuid(), null, null, "aprobado", null, 2, "discrepancia"));
    }

    [Fact]
    public async Task Runt_ConElPermisoDeLaPantalla_200_SinLeerLaRespuestaCruda()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Intento(id);

        var response = await Client(Token("Soporte", TenantA, "runt_confirmation.history.read")).GetAsync(UrlRunt(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("confirmacion-runt-FT2-0000123-intento-2.pdf");
        // La respuesta cruda (endpoint /raw) no se toca: el PDF no la lleva.
        await _factory.RuntStore.DidNotReceiveWithAnyArgs().GetPayloadJsonAsync(default, default);
        await _factory.RuntStore.DidNotReceiveWithAnyArgs().GetAttemptAsync(default, default);
    }

    [Fact]
    public async Task Runt_SinElPermiso_403()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Intento(id);

        var response = await Client(Token("AdminCompany", TenantA, "logqx.read")).GetAsync(UrlRunt(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _factory.Runt.DidNotReceiveWithAnyArgs().GetAttemptAsync(default, default);
    }

    [Fact]
    public async Task Runt_SuperAdmin_200()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Intento(id);

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlRunt(id), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task Runt_Inexistente_404_ConElTextoH2()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlRunt(Guid.NewGuid()), ct);

        await DebeSerProblema(response, HttpStatusCode.NotFound, RuntH2, ct);
    }

    [Fact]
    public async Task Runt_FalloDelGenerador_500_ConElTextoH1()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Intento(id);
        _factory.Falla = true;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlRunt(id), ct);

        (await DebeSerProblema(response, HttpStatusCode.InternalServerError, RuntH1, ct)).Should().NotContain("detalle interno");
    }

    [Fact]
    public async Task Runt_FalloDeLectura_500_ConElTextoH1()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        _factory.Runt.GetAttemptAsync(id, Arg.Any<CancellationToken>())
            .Returns<RuntConfirmationAttemptDetail?>(_ => throw new InvalidOperationException("db caída"));

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlRunt(id), ct);

        (await DebeSerProblema(response, HttpStatusCode.InternalServerError, RuntH1, ct)).Should().NotContain("db caída");
    }

    [Fact]
    public async Task Runt_IntentoDeOtraCompania_200_IgualQueLaPantalla_YAnonimo401()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        Intento(id); // TenantId = TenantA
        var client = Client(Token("Soporte", Guid.Parse("d3000000-0000-4000-8000-0000000000b2"), "runt_confirmation.history.read"));

        (await client.GetAsync($"/api/v1/admin/runt-confirmation/attempts/{id}", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync(UrlRunt(id), ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _factory.CreateClient().GetAsync(UrlRunt(id), ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── Historial por placa ────────────────────────────────────────────────

    private const string UrlPlaca = "/api/v1/tramites/instances/plate-history/pdf?placa=%20abc123%20";

    private static ProcedureInstance Tramite(int i, Guid tenant) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenant, ReferenceNumber = $"FT1-{i:0000000}", Plate = "ABC123", Status = "aprobado",
        CreatedAt = T0.AddDays(i), CreatedByUserId = UsuarioId,
        ProcedureType = new ProcedureType { Id = Guid.NewGuid(), Code = "TRASPASO", Name = "Traspaso", Family = "TRASPASO" },
    };

    /// <summary>El repositorio responde por páginas desde un universo de <paramref name="total"/> trámites, en orden.</summary>
    private void Universo(int total)
    {
        var todos = Enumerable.Range(1, total).Select(i => Tramite(i, TenantA)).ToList();
        _factory.Repo.ListWithSummaryGraphFilteredAsync(
                Arg.Any<Guid?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ProcedureInstanceListFilter>(),
                Arg.Any<ProcedureInstanceSortBy>(), Arg.Any<SortDirection>(), Arg.Any<CancellationToken>())
            .Returns(ci => ((IReadOnlyList<ProcedureInstance>)todos.Skip(ci.ArgAt<int>(1)).Take(ci.ArgAt<int>(2)).ToList(), total));
    }

    [Fact]
    public async Task Placa_UsuarioDeCompania_SoloSuCompania_TodasLasPaginas_Ascendente()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(450);
        _factory.GeneradorReal = false;

        var response = await Client(Token("AdminCompany", TenantA, "historial-placa.read")).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().MatchRegex(@"^historial-placa-\d{8}\.pdf$").And.NotContain("ABC123");
        // Descarga segura (REX), como DescargaSegura de los demás servicios.
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Headers.Pragma.ToString().Should().Be("no-cache");
        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        // El alcance lo fija PlateHistoryScope: la compañía del usuario, nunca null (todas), en orden ascendente por creación.
        var llamadas = _factory.Repo.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IProcedureInstanceRepository.ListWithSummaryGraphFilteredAsync))
            .Select(c => c.GetArguments()).ToList();
        llamadas.Select(a => (int)a[1]!).Should().Equal(0, 200, 400);
        llamadas.Should().OnlyContain(a => (Guid?)a[0] == TenantA);
        llamadas.Should().OnlyContain(a => (SortDirection)a[5]! == SortDirection.Ascending);
        llamadas.Should().OnlyContain(a => ((ProcedureInstanceListFilter)a[3]!).Placa == "ABC123");
        var tabla = (SeccionTabla)_factory.Capturados.Single().Secciones.Single();
        tabla.Filas.Should().HaveCount(450);
        tabla.Filas[0][0].Should().Be("FT1-0000001");
        tabla.Filas[^1][0].Should().Be("FT1-0000450");
        tabla.Columnas.Select(c => c.Encabezado).Should().NotContain("Compañía", "fuera del alcance global la pantalla no muestra la compañía");
    }

    [Fact]
    public async Task Placa_SuperAdmin_AlcanceGlobal_ConColumnaDeCompania()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(3);

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        // null = todas las compañías: SOLO lo produce PlateHistoryScope para Super Admin.
        await _factory.Repo.Received().ListWithSummaryGraphFilteredAsync(
            Arg.Is<Guid?>(t => t == null), Arg.Is(0), Arg.Any<int>(), Arg.Any<ProcedureInstanceListFilter>(), Arg.Any<ProcedureInstanceSortBy>(),
            Arg.Is(SortDirection.Ascending), Arg.Any<CancellationToken>());
        ((SeccionTabla)_factory.Capturados.Single().Secciones.Single()).Columnas.Select(c => c.Encabezado).Should().Contain("Compañía");
    }

    [Fact]
    public async Task Placa_SinTramites_200_ConSinRegistros_NoEs404()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(0);

        var response = await Client(Token("AdminCompany", TenantA, "historial-placa.read")).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        ((SeccionTabla)_factory.Capturados.Single().Secciones.Single()).Filas.Should().BeEmpty();
    }

    [Fact]
    public async Task Placa_SinElPermiso_403_YNoConsulta()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(3);

        var response = await Client(Token("AdminCompany", TenantA, "tramites.read")).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _factory.Repo.DidNotReceiveWithAnyArgs().ListWithSummaryGraphFilteredAsync(
            (Guid?)default, default, default, default!, default, default, default);
    }

    [Fact]
    public async Task Placa_SinPlaca_400_ConElTextoDeLaPantalla()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await Client(Token("AdminCompany", TenantA, "historial-placa.read"))
            .GetAsync("/api/v1/tramites/instances/plate-history/pdf?placa=%20", ct);

        await DebeSerProblema(response, HttpStatusCode.BadRequest, "Indique la placa cuyo historial quiere consultar (parámetro 'placa').", ct);
    }

    [Fact]
    public async Task Placa_UniversoMayorQueElTope_500_ConElTextoH1_YNoSigueLeyendo()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(5001);

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        await DebeSerProblema(response, HttpStatusCode.InternalServerError, PlacaH1, ct);
        _factory.Repo.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IProcedureInstanceRepository.ListWithSummaryGraphFilteredAsync))
            .Should().Be(1);
        _factory.Capturados.Should().BeEmpty();
    }

    [Fact]
    public async Task Placa_FalloDelGenerador_500_ConElTextoH1()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(2);
        _factory.Falla = true;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        (await DebeSerProblema(response, HttpStatusCode.InternalServerError, PlacaH1, ct)).Should().NotContain("detalle interno");
    }

    [Fact]
    public async Task Placa_UsuarioSinCompania_403_ComoLaPantalla_YNoConsulta()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(2);

        var response = await Client(Token("AdminCompany", null, "historial-placa.read")).GetAsync(UrlPlaca, ct);

        // Igual que GET /instances/plate-history: el TenantEnforcementMiddleware responde 403 ANTES del endpoint (por eso el
        // texto H-2 del endpoint, que cubre la misma rama de PlateHistoryScope, no es alcanzable aquí; queda como defensa).
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var pantalla = await Client(Token("AdminCompany", null, "historial-placa.read"))
            .GetAsync("/api/v1/tramites/instances/plate-history?placa=ABC123", ct);
        pantalla.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(ct)).Should().Be(await pantalla.Content.ReadAsStringAsync(ct));
        await _factory.Repo.DidNotReceiveWithAnyArgs().ListWithSummaryGraphFilteredAsync(
            (Guid?)default, default, default, default!, default, default, default);
    }

    [Fact]
    public async Task Placa_ConExigenciaDeFamilia_SoloLasFamiliasLegibles_LleganALaConsulta()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(2);
        _factory.Gate.ReadableFamilyCodes().Returns(["MATRICULAS"]);

        var response = await Client(Token("AdminCompany", TenantA, "historial-placa.read")).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        await _factory.Repo.Received().ListWithSummaryGraphFilteredAsync(
            Arg.Any<Guid?>(), Arg.Any<int>(), Arg.Any<int>(),
            Arg.Is<ProcedureInstanceListFilter>(f => f.AllowedFamilies != null && f.AllowedFamilies.SequenceEqual(new[] { "MATRICULAS" })),
            Arg.Any<ProcedureInstanceSortBy>(), Arg.Any<SortDirection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Placa_FalloDeLectura_500_ConElTextoH1_SinDetalleInterno()
    {
        var ct = TestContext.Current.CancellationToken;
        _factory.Repo.ListWithSummaryGraphFilteredAsync(
                Arg.Any<Guid?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ProcedureInstanceListFilter>(),
                Arg.Any<ProcedureInstanceSortBy>(), Arg.Any<SortDirection>(), Arg.Any<CancellationToken>())
            .Returns<(IReadOnlyList<ProcedureInstance>, int)>(_ => throw new InvalidOperationException("db caída"));

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        (await DebeSerProblema(response, HttpStatusCode.InternalServerError, PlacaH1, ct)).Should().NotContain("db caída");
    }

    [Fact]
    public async Task Placa_JustoEnElTope_200_ConLas5000Filas()
    {
        var ct = TestContext.Current.CancellationToken;
        Universo(5000);
        _factory.GeneradorReal = false;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        ((SeccionTabla)_factory.Capturados.Single().Secciones.Single()).Filas.Should().HaveCount(5000);
    }

    [Fact]
    public async Task Placa_TotalQueNoCuadra_500_H1_NuncaUnPdfParcial()
    {
        // El COUNT dice 450 pero solo quedan 300 (se borraron trámites mientras se leía) y no se estabiliza: H-1, nunca 300 filas (REX).
        var ct = TestContext.Current.CancellationToken;
        var todos = Enumerable.Range(1, 300).Select(i => Tramite(i, TenantA)).ToList();
        _factory.Repo.ListWithSummaryGraphFilteredAsync(
                Arg.Any<Guid?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ProcedureInstanceListFilter>(),
                Arg.Any<ProcedureInstanceSortBy>(), Arg.Any<SortDirection>(), Arg.Any<CancellationToken>())
            .Returns(ci => ((IReadOnlyList<ProcedureInstance>)todos.Skip(ci.ArgAt<int>(1)).Take(ci.ArgAt<int>(2)).ToList(), 450));
        _factory.GeneradorReal = false;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await response.Content.ReadAsStringAsync(ct)).Should().Contain(Flit.Api.Endpoints.TrackingDocumentoPdfEndpoints.Mensajes.PlacaFallo);
        _factory.Capturados.Should().BeEmpty();
    }

    [Fact]
    public async Task Placa_ListaQueCambiaUnaVez_SeReleeYSaleCompleta()
    {
        // La primera lectura ve 450 y luego 449 (se borró uno entre páginas); la relectura es estable: 449 filas, ninguna saltada.
        var ct = TestContext.Current.CancellationToken;
        var todos = Enumerable.Range(1, 449).Select(i => Tramite(i, TenantA)).ToList();
        var llamada = 0;
        _factory.Repo.ListWithSummaryGraphFilteredAsync(
                Arg.Any<Guid?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ProcedureInstanceListFilter>(),
                Arg.Any<ProcedureInstanceSortBy>(), Arg.Any<SortDirection>(), Arg.Any<CancellationToken>())
            .Returns(ci => ((IReadOnlyList<ProcedureInstance>)todos.Skip(ci.ArgAt<int>(1)).Take(ci.ArgAt<int>(2)).ToList(),
                Interlocked.Increment(ref llamada) == 1 ? 450 : 449));
        _factory.GeneradorReal = false;

        var response = await Client(Token("SuperAdmin", TenantA)).GetAsync(UrlPlaca, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        ((SeccionTabla)_factory.Capturados.Single().Secciones.Single()).Filas.Should().HaveCount(449);
    }

    [Fact]
    public async Task Placa_Anonimo_401()
    {
        var ct = TestContext.Current.CancellationToken;

        (await _factory.CreateClient().GetAsync(UrlPlaca, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── Utilidades ─────────────────────────────────────────────────────────

    private static async Task<string> DebeSerProblema(HttpResponseMessage response, HttpStatusCode status, string detalle, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(status, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("detail").GetString().Should().Be(detalle);
        return body;
    }

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Token(string role, Guid? tenantId, params string[] permisos)
    {
        var claims = new List<Claim> { new("sub", UsuarioId.ToString()), new("role", role), new("role_code", role) };
        if (tenantId is { } t)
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

    private sealed class FixedSingleScopeResolver : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }

    /// <summary>Generador de prueba: guarda el documento recibido y, según el caso, pinta de verdad, devuelve un PDF mínimo o falla.</summary>
    private sealed class GeneradorEspia(DocumentoFactory factory) : ITrackingDocumentoPdfGenerator
    {
        private static readonly byte[] PdfMinimo = "%PDF-1.4\n%%EOF"u8.ToArray();

        public byte[] Generate(TrackingDocumento documento, DateTimeOffset generado)
        {
            if (factory.Falla)
                throw new InvalidOperationException("detalle interno");
            factory.Capturados.Add(documento);
            return factory.GeneradorReal ? new TrackingDocumentoPdfGenerator().Generate(documento, generado) : PdfMinimo;
        }
    }

    public sealed class DocumentoFactory : WebApplicationFactory<Program>
    {
        public IProcedureInstanceRepository Repo { get; private set; } = null!;
        public IQuipuxTrazabilidadRepository Quipux { get; private set; } = null!;
        public IRuntConfirmationHistoryReader Runt { get; private set; } = null!;
        public IRuntConfirmationStore RuntStore { get; private set; } = null!;
        public IProcedureFamilyPermissionGate Gate { get; private set; } = null!;
        internal List<TrackingDocumento> Capturados { get; } = [];
        public bool Falla { get; set; }
        public bool GeneradorReal { get; set; } = true;

        public DocumentoFactory() => Reset();

        public void Reset()
        {
            Repo = Substitute.For<IProcedureInstanceRepository>();
            Quipux = Substitute.For<IQuipuxTrazabilidadRepository>();
            Runt = Substitute.For<IRuntConfirmationHistoryReader>();
            RuntStore = Substitute.For<IRuntConfirmationStore>();
            Gate = Substitute.For<IProcedureFamilyPermissionGate>();
            Gate.IsActive.Returns(false);
            Gate.CanRead(Arg.Any<ProcedureFamily>()).Returns(true);
            Capturados.Clear();
            Falla = false;
            GeneradorReal = true;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IProcedureInstanceRepository>();
                services.AddScoped(_ => Repo);
                services.RemoveAll<IQuipuxTrazabilidadRepository>();
                services.AddScoped(_ => Quipux);
                services.RemoveAll<IRuntConfirmationHistoryReader>();
                services.AddScoped(_ => Runt);
                services.RemoveAll<IRuntConfirmationStore>();
                services.AddScoped(_ => RuntStore);
                services.RemoveAll<IProcedureFamilyPermissionGate>();
                services.AddScoped(_ => Gate);
                services.RemoveAll<ITrackingDocumentoPdfGenerator>();
                services.AddSingleton<ITrackingDocumentoPdfGenerator>(_ => new GeneradorEspia(this));
                services.AddScoped<ITenantScopeResolver>(_ => new FixedSingleScopeResolver());
                services.RemoveAll<IReviewerDirectory>();
                services.AddScoped(_ => Substitute.For<IReviewerDirectory>());
                services.RemoveAll<ITransitOfficeTenantProbe>();
                services.AddScoped(_ => Substitute.For<ITransitOfficeTenantProbe>());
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
}
