using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// HU #14998 (Épica #14676, Feature #14995) — <c>POST /api/v1/tramites/carga-documentos/plantilla</c>: 401 / 403 / 400 / 422 y el zip
/// real (carpetas <c>ID_placa/</c> y <c>faltantes.txt</c>) con el pipeline REAL, sobre el mismo host de pruebas de
/// <c>/faltantes</c> (solo los lectores de datos están sustituidos). Un trámite ajeno no deja carpeta ni pista.
/// </summary>
public sealed class CargaDocumentosPlantillaEndpointTests : IClassFixture<CargaDocumentosFaltantesEndpointTests.Factory>
{
    private const string Ruta = "/api/v1/tramites/carga-documentos/plantilla";
    private const string Permiso = "tramites.create";

    private static readonly Guid TenantA = Guid.Parse("c0000000-0000-4000-8000-000000014998");
    private static readonly Guid TenantB = Guid.Parse("c0000000-0000-4000-8000-0000000149b8");
    private static readonly Guid UsuarioId = Guid.Parse("14998000-0000-4000-8000-000000000001");

    private readonly CargaDocumentosFaltantesEndpointTests.Factory _factory;

    public CargaDocumentosPlantillaEndpointTests(CargaDocumentosFaltantesEndpointTests.Factory factory)
    {
        _factory = factory;
        _factory.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SinToken_401()
    {
        var response = await _factory.CreateClient().PostAsync(Ruta, Cuerpo(Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SinElPermiso_403_YNoSeLeeNada()
    {
        var response = await Cliente(Token(TenantA, "Radicador", ["tramites.read"])).PostAsync(Ruta, Cuerpo(Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _factory.Visibilidad.DidNotReceiveWithAnyArgs().ResolverVisiblesAsync(default!, default!, default);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"instanceIds":[],"tramites":[]}""")]
    public async Task SeleccionVacia_400(string json)
    {
        var response = await Cliente(Gestor()).PostAsync(Ruta, new StringContent(json, Encoding.UTF8, "application/json"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Raiz(response)).GetProperty("error").GetString().Should().Be("seleccion_vacia");
    }

    [Fact]
    public async Task Mas_de_100_400_IndicaElMaximo_SinCalcularNada()
    {
        var response = await Cliente(Gestor()).PostAsync(Ruta, Cuerpo([.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())]), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var raiz = await Raiz(response);
        raiz.GetProperty("error").GetString().Should().Be("excede_tope_tramites");
        raiz.GetProperty("detail").GetString().Should().Contain("100");
        await _factory.Faltantes.DidNotReceiveWithAnyArgs().LeerAsync(default!, default, default);
    }

    [Fact]
    public async Task SuperAdminSinCompaniaElegida_400()
    {
        var response = await Cliente(Token(null, "SuperAdmin", [])).PostAsync(Ruta, Cuerpo(Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Raiz(response)).GetProperty("error").GetString().Should().Be("compania_requerida");
    }

    [Fact]
    public async Task Gestor_con_3_tramites_recibe_un_zip_con_carpeta_y_faltantes_txt_por_tramite_y_el_principal_sale_del_token()
    {
        var ts = _factory.Sembrar(TenantA, 3);
        var client = Cliente(Gestor());
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString()); // el servidor usa la compañía del token

        var response = await client.PostAsync(Ruta, Cuerpo([.. ts.Select(t => t.Id)]), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
        response.Content.Headers.ContentDisposition!.FileName.Should().Be("plantilla-carga.zip");
        using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)), ZipArchiveMode.Read);
        foreach (var t in ts)
        {
            var carpeta = $"{t.ReferenceNumber}_{t.Plate}";
            zip.Entries.Select(e => e.FullName).Should().Contain([$"{carpeta}/", $"{carpeta}/faltantes.txt"]);
            using var r = new StreamReader(zip.GetEntry($"{carpeta}/faltantes.txt")!.Open(), Encoding.UTF8);
            r.ReadToEnd().Should().Contain("soat.pdf - SOAT (obligatorio)");
        }

        zip.Entries.Count(e => e.Name == "faltantes.txt").Should().Be(3);
        await _factory.Visibilidad.DidNotReceive().ResolverVisiblesAsync(
            Arg.Is<Flit.Tramites.Application.UseCases.CargaDocumentos.CargaDocumentosPrincipal>(p => p.TenantId == TenantB),
            Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Un_id_de_otra_compania_no_deja_carpeta_ni_pista()
    {
        var propio = _factory.Sembrar(TenantA, 1).Single();
        var ajeno = _factory.Sembrar(TenantB, 1).Single();

        var response = await Cliente(Gestor()).PostAsync(Ruta, Cuerpo(propio.Id, ajeno.Id), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        zip.Entries.Should().OnlyContain(e => e.FullName.StartsWith($"{propio.ReferenceNumber}_", StringComparison.Ordinal));
        using var todo = new MemoryStream();
        foreach (var e in zip.Entries.Where(e => e.Length > 0))
            e.Open().CopyTo(todo);
        Encoding.UTF8.GetString(todo.ToArray()).Should().NotContain(ajeno.ReferenceNumber).And.NotContain(ajeno.Plate!);
    }

    [Fact]
    public async Task Si_ninguno_es_visible_422_con_el_mismo_texto_para_ajeno_e_inexistente()
    {
        var ajeno = _factory.Sembrar(TenantB, 1).Single();

        var response = await Cliente(Gestor()).PostAsync(Ruta, Cuerpo(ajeno.Id, Guid.NewGuid()), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var raiz = await Raiz(response);
        raiz.GetProperty("error").GetString().Should().Be("sin_tramites_elegibles");
        (await response.Content.ReadAsStringAsync(Ct)).Should().NotContain(ajeno.ReferenceNumber);
    }

    [Fact]
    public void ElContratoOpenApiDescribeLaRutaYElZip()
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

        yaml.Should().NotBeNull();
        yaml.Should().Contain("/api/v1/tramites/carga-documentos/plantilla:")
            .And.Contain("operationId: postCargaDocumentosPlantilla")
            .And.Contain("application/zip:")
            .And.Contain("plantilla-carga.zip")
            .And.Contain("sin_tramites_elegibles");
    }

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
}
