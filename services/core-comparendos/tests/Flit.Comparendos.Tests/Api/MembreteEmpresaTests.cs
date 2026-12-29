using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, S3.1: el membrete de la empresa se trabaja en un borrador, se publica y no cambia lo que ya salió.</summary>
public sealed class MembreteEmpresaTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Ruta = "/api/v1/comparendos/membrete";
    private static readonly string[] Editor = [Permisos.ConfiguracionVer, Permisos.MembreteEditar];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(Guid Empresa, HttpClient Cliente)> EmpresaEditoraAsync()
    {
        var empresa = await EmpresaAsync(api);
        return (empresa, api.Cliente(new UsuarioDePrueba(empresa, Editor)));
    }

    /// <summary>El conjunto de Renting pide su NIT y el canal «API Renting cliente» en Trámites.</summary>
    internal static void PasarAlCanalDeRenting(ApiConFuente api, Guid empresa)
    {
        api.Empresas.Agregar(empresa, "Gestora de prueba", CanalDeTramites.NitRenting, CanalCorreo.EmpresaApi);
        api.App.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove(CanalDeTramites.ClaveCache);
    }

    /// <summary>Una imagen de verdad con las medidas dadas.</summary>
    internal static byte[] Imagen(int ancho, int alto, bool jpg = false, string color = "#1A5FB4")
    {
        HtmlAPdf.Inicializar();
        return Document.Create(d => d.Page(p =>
        {
            p.Size(ancho, alto);
            p.PageColor(color);
        })).GenerateImages(new ImageGenerationSettings { RasterDpi = 72, ImageFormat = jpg ? ImageFormat.Jpeg : ImageFormat.Png }).Single();
    }

    internal static Task<HttpResponseMessage> SubirAsync(HttpClient cliente, string pieza, byte[] contenido, string nombre = "membrete.png", string tipo = "image/png")
    {
        var archivo = new ByteArrayContent(contenido);
        archivo.Headers.ContentType = new MediaTypeHeaderValue(tipo);
        return cliente.PostAsync($"{Ruta}/borrador/imagenes/{pieza}", new MultipartFormDataContent { { archivo, "archivo", nombre } }, Ct);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await JsonAsync(r)).GetProperty("code").GetString();

    private async Task<MarcaVigente> MarcaAsync(Guid empresa, Guid? version = null)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var marca = scope.ServiceProvider.GetRequiredService<IMarcaEmpresa>();
        return version is null ? await marca.VigenteAsync(empresa, Ct) : await marca.DeVersionAsync(empresa, version, Ct);
    }

    /// <summary>Publica en la empresa una banda en JPG: en los bytes de un PDF se distingue (<c>/DCTDecode</c>) de las de FLIT (<c>/ShadingType</c>).</summary>
    internal static Task<JsonElement> PublicarBandaAsync(ApiDePrueba api, Guid empresa) =>
        PublicarAsync(api.Cliente(new UsuarioDePrueba(empresa, Editor)), Imagen(2550, 300, jpg: true));

    /// <summary>Publica en la empresa las piezas de correo (y ninguna de documento) y devuelve la clave de sus imágenes.</summary>
    internal static async Task<Guid> PublicarCorreoAsync(ApiConFuente api, Guid empresa)
    {
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Editor));
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        (await SubirAsync(cliente, "encabezado-correo", Imagen(1280, 240))).EnsureSuccessStatusCode();
        (await SubirAsync(cliente, "pie-correo", Imagen(1280, 120, jpg: true), "pie.jpg", "image/jpeg")).EnsureSuccessStatusCode();
        (await cliente.PutAsJsonAsync($"{Ruta}/borrador", new { colorCorreo = "#8A1538", textoPieCorreo = "Carrera 7 # 1-23" }, Ct)).EnsureSuccessStatusCode();
        (await PublicarBorradorAsync(cliente)).EnsureSuccessStatusCode();
        return await api.EnDbAsync(db => db.MembretesEmpresa.Where(m => m.TenantId == empresa && m.Estado == EstadoMembrete.Publicado).Select(m => m.ClavePublica).SingleAsync(Ct));
    }

    /// <summary>Publica el borrador como está ahora mismo.</summary>
    internal static async Task<HttpResponseMessage> PublicarBorradorAsync(HttpClient cliente)
    {
        var borrador = (await JsonAsync(await cliente.GetAsync(Ruta, Ct))).GetProperty("borrador");
        return await cliente.PostAsJsonAsync($"{Ruta}/borrador/publicar", new { revision = borrador.GetProperty("revision").GetString() }, Ct);
    }

    private static async Task<JsonElement> EstadoAsync(HttpClient cliente) => await JsonAsync(await cliente.GetAsync(Ruta, Ct));

    private static Task<HttpResponseMessage> DescartarAsync(HttpClient cliente, string? revision) => cliente.DeleteAsync($"{Ruta}/borrador?revision={revision}", Ct);

    private static async Task<JsonElement> PublicarAsync(HttpClient cliente, byte[] encabezado)
    {
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        (await SubirAsync(cliente, "encabezado", encabezado)).EnsureSuccessStatusCode();
        return await JsonAsync((await PublicarBorradorAsync(cliente)).EnsureSuccessStatusCode());
    }

    [Fact]
    public async Task DelBorradorALaPublicacion_YLoQueYaSalioConservaSuVersion()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaEditoraAsync();
        (await MarcaAsync(empresa)).Should().Be(new MarcaVigente(null, MembretePdf.Flit, null), "sin membrete publicado sale el de FLIT");

        var (primera, segunda) = (Imagen(1200, 140), Imagen(1200, 140, jpg: true, color: "#B4431A"));
        var borrador = await JsonAsync(await cliente.PostAsync($"{Ruta}/borrador", null, Ct));
        (await JsonAsync(await cliente.PostAsync($"{Ruta}/borrador", null, Ct))).GetProperty("id").GetGuid().Should().Be(borrador.GetProperty("id").GetGuid(), "solo hay un borrador a la vez");
        (await SubirAsync(cliente, "encabezado", primera)).EnsureSuccessStatusCode();
        var guardado = await JsonAsync(await cliente.PutAsJsonAsync($"{Ruta}/borrador", new { textoPieDocumento = "  Calle 1 # 2-3\n Bogotá ", colorCorreo = "#1a5fb4" }, Ct));
        guardado.GetProperty("textoPieDocumento").GetString().Should().Be("Calle 1 # 2-3 Bogotá");
        guardado.GetProperty("colorCorreo").GetString().Should().Be("#1A5FB4");
        (await MarcaAsync(empresa)).MembreteId.Should().BeNull("un borrador no cambia nada");

        var estado = await JsonAsync(await PublicarBorradorAsync(cliente));
        var v1 = estado.GetProperty("publicado").GetProperty("id").GetGuid();
        estado.GetProperty("borrador").ValueKind.Should().Be(JsonValueKind.Null);
        var marca = await MarcaAsync(empresa);
        marca.MembreteId.Should().Be(v1);
        marca.Documento!.BandaSuperior.Should().Equal(primera);
        marca.Documento.TextoPie.Should().Be("Calle 1 # 2-3 Bogotá");
        marca.Documento.BandaSuperiorSvg.Should().BeNull("no se mezcla con el de FLIT");

        // La segunda versión nace como copia de la publicada y la reemplaza al publicarse.
        var copia = await JsonAsync(await cliente.PostAsync($"{Ruta}/borrador", null, Ct));
        copia.GetProperty("numero").GetInt32().Should().Be(2);
        copia.GetProperty("textoPieDocumento").GetString().Should().Be("Calle 1 # 2-3 Bogotá");
        (await SubirAsync(cliente, "encabezado", segunda, "otra.jpg", "image/jpeg")).EnsureSuccessStatusCode();
        (await MarcaAsync(empresa)).Documento!.BandaSuperior.Should().Equal(primera, "cambiar la copia no toca la publicada");
        estado = await JsonAsync(await PublicarBorradorAsync(cliente));
        estado.GetProperty("historial").EnumerateArray().Select(h => h.GetProperty("estado").GetString()).Should().Equal("Publicado", "Retirado");
        (await MarcaAsync(empresa)).Documento!.BandaSuperior.Should().Equal(segunda);
        (await MarcaAsync(empresa, v1)).Documento!.BandaSuperior.Should().Equal(primera, "una carta vieja se vuelve a armar con la suya");
        var claves = await api.EnDbAsync(db => db.MembretesEmpresa.Where(m => m.TenantId == empresa).Select(m => m.ClavePublica).ToListAsync(Ct));
        claves.Should().OnlyHaveUniqueItems().And.NotContain(Guid.Empty).And.HaveCount(2);

        (await cliente.PostAsync($"{Ruta}/retirar", null, Ct)).EnsureSuccessStatusCode();
        (await MarcaAsync(empresa)).Should().Be(new MarcaVigente(null, MembretePdf.Flit, null));
        (await CodigoAsync(await cliente.PostAsync($"{Ruta}/retirar", null, Ct))).Should().Be("SIN_MEMBRETE_PUBLICADO");
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.TenantId == empresa && a.Entidad == "membrete_empresa").Select(a => a.Accion).Distinct().ToListAsync(Ct)))
            .Should().BeEquivalentTo("CREAR", "ACTUALIZAR", "PUBLICAR", "RETIRAR");
    }

    [Fact]
    public async Task SiOtraPersonaCambioElBorrador_NoSePublicaNiSeDescartaLoQueNadieVio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaEditoraAsync();
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        var visto = (await JsonAsync(await SubirAsync(cliente, "encabezado", Imagen(1200, 140)))).GetProperty("revision").GetString();
        var igual = await JsonAsync(await cliente.PutAsJsonAsync($"{Ruta}/borrador", new { }, Ct));
        igual.GetProperty("revision").GetString().Should().Be(visto, "guardar sin cambiar nada no es un cambio");

        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(1);
        var otra = Imagen(1200, 150);
        (await SubirAsync(api.Cliente(new UsuarioDePrueba(empresa, Editor)), "encabezado", otra)).EnsureSuccessStatusCode();
        foreach (var pedido in new object[] { new { revision = visto }, new { } })
        {
            var r = await cliente.PostAsJsonAsync($"{Ruta}/borrador/publicar", pedido, Ct);
            (r.StatusCode, await CodigoAsync(r)).Should().Be((HttpStatusCode.Conflict, "MEMBRETE_CAMBIO"));
        }

        foreach (var revision in new[] { visto, null })
        {
            var r = await DescartarAsync(cliente, revision);
            (r.StatusCode, await CodigoAsync(r)).Should().Be((HttpStatusCode.Conflict, "MEMBRETE_CAMBIO"));
        }

        (await MarcaAsync(empresa)).MembreteId.Should().BeNull();
        // Al actualizar ve lo de la otra persona, y eso es lo que publica.
        var ultima = (await EstadoAsync(cliente)).GetProperty("borrador").GetProperty("revision").GetString();
        (await PublicarBorradorAsync(cliente)).EnsureSuccessStatusCode();
        (await MarcaAsync(empresa)).Documento!.BandaSuperior.Should().Equal(otra);
        var publicado = await DescartarAsync(cliente, ultima);
        (publicado.StatusCode, await CodigoAsync(publicado)).Should().Be((HttpStatusCode.Conflict, "SIN_BORRADOR"), "ya sale en los documentos: decir «descartado» sería falso");
    }

    [Fact]
    public async Task LoPublicadoNoSeEdita_AunqueSePubliqueMientrasOtroGuarda()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaEditoraAsync();
        (await CodigoAsync(await SubirAsync(cliente, "pie", Imagen(1200, 140)))).Should().Be("SIN_BORRADOR");
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();

        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>();
        Task<HttpResponseMessage> guardar = Task.FromResult(new HttpResponseMessage());
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.MembretesEmpresa.Where(m => m.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoMembrete.Publicado), Ct);
            guardar = cliente.PutAsJsonAsync($"{Ruta}/borrador", new { textoPieDocumento = "Tarde" }, Ct);
            // La petición queda esperando la fila que esta transacción está publicando.
            (await Task.WhenAny(guardar, Task.Delay(700, Ct))).Should().NotBe(guardar);
            await tx.CommitAsync(Ct);
        });

        (await guardar).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await api.EnDbAsync(d => d.MembretesEmpresa.Where(m => m.TenantId == empresa).Select(m => m.TextoPieDocumento).SingleAsync(Ct))).Should().BeNull();
    }

    [Fact]
    public async Task RetirarMientrasOtroPublica_NoTocaLaNueva()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaEditoraAsync();
        await PublicarAsync(cliente, Imagen(1200, 140));
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();

        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>();
        Task<HttpResponseMessage> retirar = Task.FromResult(new HttpResponseMessage());
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.MembretesEmpresa.Where(m => m.TenantId == empresa && m.Estado == EstadoMembrete.Publicado).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoMembrete.Retirado), Ct);
            await db.MembretesEmpresa.Where(m => m.TenantId == empresa && m.Estado == EstadoMembrete.Borrador).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoMembrete.Publicado), Ct);
            retirar = cliente.PostAsync($"{Ruta}/retirar", null, Ct);
            (await Task.WhenAny(retirar, Task.Delay(700, Ct))).Should().NotBe(retirar);
            await tx.CommitAsync(Ct);
        });

        (await retirar).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await api.EnDbAsync(d => d.MembretesEmpresa.Where(m => m.TenantId == empresa).OrderBy(m => m.NumeroVersion).Select(m => m.Estado).ToListAsync(Ct)))
            .Should().Equal(EstadoMembrete.Retirado, EstadoMembrete.Publicado);
        (await api.EnDbAsync(d => d.AuditoriasConfiguracion.AnyAsync(a => a.TenantId == empresa && a.Accion == "RETIRAR", Ct))).Should().BeFalse();
    }

    [Fact]
    public async Task OtraEmpresaNoLoVe_YElSuperAdminSoloLoMira()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaEditoraAsync();
        var (otra, ajeno) = await EmpresaEditoraAsync();
        var imagen = Imagen(1200, 140);
        var publicado = (await PublicarAsync(cliente, imagen)).GetProperty("publicado");
        var ruta = $"/api/v1/comparendos{publicado.GetProperty("imagenes")[0].GetProperty("url").GetString()}";

        var propia = await cliente.GetAsync(ruta, Ct);
        (await propia.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(imagen);
        propia.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        (await ajeno.GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ajeno.GetAsync($"{Ruta}?empresa={empresa}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await JsonAsync(await ajeno.GetAsync(Ruta, Ct))).GetProperty("publicado").ValueKind.Should().Be(JsonValueKind.Null);
        (await MarcaAsync(otra, publicado.GetProperty("id").GetGuid())).Documento.Should().BeSameAs(MembretePdf.Flit, "el membrete de otra empresa no se usa ni pidiéndolo por su id");

        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        (await super.GetAsync($"/api/v1/comparendos/archivos/{publicado.GetProperty("imagenes")[0].GetProperty("archivoId").GetGuid()}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == empresa && a.Accion == "LEER" && a.EntidadId.Contains("/archivos/"), Ct)))
            .Should().Be(1, "bajar un archivo de una empresa también es leerla");
        (await super.GetAsync(ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(await super.GetAsync($"{Ruta}?empresa={empresa}", Ct))).GetProperty("puedeEditar").GetBoolean().Should().BeFalse();
        (await super.PostAsync($"{Ruta}/borrador", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var lector = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionVer]));
        (await lector.GetAsync(Ruta, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await lector.PostAsync($"{Ruta}/retirar", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Renting_ConservaLoSuyo_YUnaEmpresaConMembreteNoLoPierdePorCambiarDeCanal()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (renting, clienteRenting) = await EmpresaEditoraAsync();
        PasarAlCanalDeRenting(api, renting);
        (await MarcaAsync(renting)).Should().Be(new MarcaVigente(null, null, null), "la carta de Renting sale sin membrete, como hoy");
        (await JsonAsync(await clienteRenting.GetAsync(Ruta, Ct))).GetProperty("esRenting").GetBoolean().Should().BeTrue();
        (await CodigoAsync(await clienteRenting.PostAsync($"{Ruta}/borrador", null, Ct))).Should().Be("MEMBRETE_RENTING");

        var (empresa, cliente) = await EmpresaEditoraAsync();
        var publicado = (await PublicarAsync(cliente, Imagen(1200, 140))).GetProperty("publicado").GetProperty("id").GetGuid();
        PasarAlCanalDeRenting(api, empresa);
        (await MarcaAsync(empresa)).MembreteId.Should().Be(publicado);
        await PublicarAsync(cliente, Imagen(1200, 150)); // Ya tenía uno: lo puede cambiar.

        // Un borrador de antes de cambiar de canal no es una salida: publicarlo le pondría membrete a su carta.
        var (tarde, clienteTarde) = await EmpresaEditoraAsync();
        (await clienteTarde.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        (await SubirAsync(clienteTarde, "encabezado", Imagen(1200, 140))).EnsureSuccessStatusCode();
        PasarAlCanalDeRenting(api, tarde);
        (await CodigoAsync(await PublicarBorradorAsync(clienteTarde))).Should().Be("MEMBRETE_RENTING");
        (await MarcaAsync(tarde)).Should().Be(new MarcaVigente(null, null, null));
    }

    [Fact]
    public async Task LaHojaCompletaReemplazaLasBandas_YSinNadaNoSePublica()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, cliente) = await EmpresaEditoraAsync();
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        (await CodigoAsync(await PublicarBorradorAsync(cliente))).Should().Be("MEMBRETE_VACIO");
        (await SubirAsync(cliente, "encabezado", Imagen(1200, 140))).EnsureSuccessStatusCode();
        (await SubirAsync(cliente, "pie", Imagen(1200, 140))).EnsureSuccessStatusCode();
        var hoja = Imagen(850, 1100);
        Piezas(await JsonAsync(await SubirAsync(cliente, "fondo", hoja))).Should().Equal("fondo");
        (await cliente.PutAsJsonAsync($"{Ruta}/borrador", new { margenSuperiorMm = 35, margenInferiorMm = 25 }, Ct)).EnsureSuccessStatusCode();
        (await PublicarBorradorAsync(cliente)).EnsureSuccessStatusCode();
        var documento = (await MarcaAsync(empresa)).Documento!;
        documento.Fondo.Should().Equal(hoja);
        (documento.FondoEnCarta, documento.MargenSuperiorCm, documento.MargenInferiorCm).Should().Be((true, 3.5f, 2.5f));

        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        Piezas(await JsonAsync(await SubirAsync(cliente, "pie", Imagen(1200, 140)))).Should().Equal("pie");
        Piezas(await JsonAsync(await cliente.DeleteAsync($"{Ruta}/borrador/imagenes/pie", Ct))).Should().BeEmpty();
        (await SubirAsync(cliente, "firma", Imagen(100, 100))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DescartarAsync(cliente, (await EstadoAsync(cliente)).GetProperty("borrador").GetProperty("revision").GetString())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await JsonAsync(await cliente.GetAsync(Ruta, Ct))).GetProperty("borrador").ValueKind.Should().Be(JsonValueKind.Null);

        static IEnumerable<string?> Piezas(JsonElement m) => m.GetProperty("imagenes").EnumerateArray().Select(i => i.GetProperty("pieza").GetString());
    }

    [Theory]
    [InlineData("""{"colorCorreo":"rojo"}""", "COLOR_INVALIDO")]
    [InlineData("""{"colorCorreo":"#fff;background:url(x)"}""", "COLOR_INVALIDO")]
    [InlineData("""{"margenSuperiorMm":71}""", "MARGEN_INVALIDO")]
    [InlineData("""{"margenInferiorMm":-1}""", "MARGEN_INVALIDO")]
    public async Task DatosQueNoSirven_NoSeGuardan(string datos, string codigo)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente) = await EmpresaEditoraAsync();
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        var r = await cliente.PutAsync($"{Ruta}/borrador", new StringContent(datos, System.Text.Encoding.UTF8, "application/json"), Ct);
        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodigoAsync(r)).Should().Be(codigo);
    }

    [Fact]
    public async Task ElTipoSaleDeLosBytes_NoDelNombreNiDeLoQueDigaElNavegador()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, cliente) = await EmpresaEditoraAsync();
        (await cliente.PostAsync($"{Ruta}/borrador", null, Ct)).EnsureSuccessStatusCode();
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray();
        (await CodigoAsync(await SubirAsync(cliente, "encabezado-correo", svg))).Should().Be("IMAGEN_TIPO_INVALIDO");
        var m = await JsonAsync(await SubirAsync(cliente, "encabezado-correo", Imagen(640, 120, jpg: true), "pagina.html", "text/html"));
        var r = await cliente.GetAsync($"/api/v1/comparendos{m.GetProperty("imagenes")[0].GetProperty("url").GetString()}", Ct);
        r.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
    }
}

/// <summary>DP 2.0, S3.1: qué imágenes sirven para un membrete.</summary>
public sealed class MembreteImagenTests
{
    private static string? Codigo(byte[] contenido, bool hoja = false)
    {
        try
        {
            ImagenMembrete.Validar(contenido, hoja);
            return null;
        }
        catch (ReglaException ex)
        {
            return ex.Codigo;
        }
    }

    [Fact]
    public void PngYJpg_ConSusMedidas()
    {
        var png = ImagenMembrete.Validar(MembreteEmpresaTests.Imagen(1200, 140), false);
        (png.ContentType, png.Ancho, png.Alto).Should().Be(("image/png", 1200, 140));
        var jpg = ImagenMembrete.Validar(MembreteEmpresaTests.Imagen(850, 1100, jpg: true), true);
        (jpg.ContentType, jpg.Ancho, jpg.Alto).Should().Be(("image/jpeg", 850, 1100));
    }

    [Fact]
    public void LoQueNoSirve_SeRechazaConSuMotivo()
    {
        var png = MembreteEmpresaTests.Imagen(1200, 140);
        Codigo([]).Should().Be("IMAGEN_PESO_INVALIDO");
        Codigo([.. png, .. new byte[ImagenMembrete.MaximoBytes]]).Should().Be("IMAGEN_PESO_INVALIDO");
        Codigo("%PDF-1.7"u8.ToArray()).Should().Be("IMAGEN_TIPO_INVALIDO");
        Codigo("GIF89a"u8.ToArray()).Should().Be("IMAGEN_TIPO_INVALIDO");
        Codigo(png[..20]).Should().Be("IMAGEN_DANADA");
        Codigo([0xFF, 0xD8, 0xFF, 0xE0, 0, 0]).Should().Be("IMAGEN_DANADA");
        Codigo([.. png[..33], .. new byte[500]]).Should().Be("IMAGEN_DANADA");
        byte[] cambiado = [.. png];
        cambiado[^20] ^= 0xFF;
        Codigo(cambiado).Should().Be("IMAGEN_DANADA", "el motor la dibujaría a medias o en blanco");
        // La estructura está completa y con sus sumas bien, pero pide 3 bits por color, que no existe: solo se nota al dibujarla.
        Codigo([.. png[..8], .. Bloque("IHDR", [.. png[16..24], 3, .. png[25..29]]), .. png[33..]]).Should().Be("IMAGEN_DANADA");
        var jpg = MembreteEmpresaTests.Imagen(1200, 140, jpg: true);
        Codigo(jpg[..^40]).Should().Be("IMAGEN_DANADA", "un JPG cortado saldría a medias");
        Codigo(MembreteEmpresaTests.Imagen(1000, 1000), hoja: true).Should().Be("IMAGEN_PROPORCION_INVALIDA");
    }

    private static byte[] Bloque(string tipo, byte[] datos)
    {
        var largo = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(largo, datos.Length);
        byte[] contenido = [.. System.Text.Encoding.ASCII.GetBytes(tipo), .. datos];
        var suma = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(suma, ImagenMembrete.SumaPng(contenido));
        return [.. largo, .. contenido, .. suma];
    }

    private static byte[] Segmento(byte marca, byte[] datos) => [0xFF, marca, (byte)((datos.Length + 2) >> 8), (byte)(datos.Length + 2), .. datos];

    /// <summary>
    /// Auditoría de S3.1: estas marcas no traen largo. Si se toman por un segmento, el validador salta a unas medidas pequeñas escondidas
    /// en un comentario y el motor abre las de verdad.
    /// </summary>
    [Theory]
    [InlineData(0x00)]
    [InlineData(0x01)]
    [InlineData(0xD0)]
    [InlineData(0xD7)]
    [InlineData(0xD8)]
    public void UnJpgQueEscondeSusMedidas_SeRechaza(byte marca)
    {
        var jpg = MembreteEmpresaTests.Imagen(1200, 140, jpg: true);
        // Tras la marca viene un comentario (FF FE): leído como largo, salta 65.536 bytes y cae en estas medidas falsas de 100 por 100.
        byte[] falsas = [.. Segmento(0xC0, [8, 0, 100, 0, 100, 1, 1, 0x11, 0]), .. Segmento(0xDA, [1, 1, 0, 0, 63, 0]), 0xFF, 0xD9];
        const int primero = 60_000, destino = 2 + 65_536;
        var hastaFalsas = destino - (2 + 2 + primero + 4) - 4;
        byte[] ataque = [.. jpg[..2], 0xFF, marca, .. Segmento(0xFE, new byte[primero]), .. Segmento(0xFE, [.. new byte[hastaFalsas], .. falsas]), .. jpg[2..]];
        ataque.AsSpan(destino, 2).ToArray().Should().Equal((byte)0xFF, (byte)0xC0);

        ImagenMembrete.Leer(ataque).Should().BeNull();
        Codigo(ataque).Should().Be("IMAGEN_DANADA");
        var sinMarca = ImagenMembrete.Leer([.. ataque[..2], .. ataque[4..]])!;
        (sinMarca.Ancho, sinMarca.Alto).Should().Be((1200, 140));
    }

    [Fact]
    public void SeGuardaUnaCopiaLimpia_SinMetadatosNiNadaPegadoAlFinal()
    {
        var secreto = "GPS 4.7110,-74.0721"u8.ToArray();
        var (jpg, png) = (MembreteEmpresaTests.Imagen(1200, 140, jpg: true), MembreteEmpresaTests.Imagen(1200, 140));
        byte[][] sucias =
        [
            [.. jpg[..2], .. Segmento(0xE1, [.. "Exif\0\0"u8, .. secreto]), .. Segmento(0xED, secreto), .. Segmento(0xE2, [.. "MPF\0"u8, .. secreto]), .. Segmento(0xFE, secreto), .. jpg[2..], .. secreto],
            [.. png[..33], .. Bloque("tEXt", secreto), .. Bloque("eXIf", secreto), .. png[33..], .. secreto],
        ];
        foreach (var sucia in sucias)
        {
            var limpia = ImagenMembrete.Validar(sucia, false);
            limpia.Contenido.AsSpan().IndexOf(secreto).Should().Be(-1);
            limpia.Contenido.Length.Should().BeLessThan(sucia.Length);
            (limpia.Ancho, limpia.Alto).Should().Be((1200, 140));
        }
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(6, "IMAGEN_GIRADA")]
    public void UnaFotoGuardadaDeLado_SeAvisa(byte orientacion, string? codigo)
    {
        var jpg = MembreteEmpresaTests.Imagen(1200, 140, jpg: true);
        byte[] exif = [.. "Exif\0\0II*\0"u8, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, orientacion, 0, 0, 0, 0, 0, 0, 0];
        Codigo([.. jpg[..2], .. Segmento(0xE1, exif), .. jpg[2..]]).Should().Be(codigo);
    }

    [Theory]
    [InlineData(60_000, 60_000)] // pocos KB que al abrirse ocuparían 14 GB
    [InlineData(5001, 100)]
    [InlineData(3000, 2001)]
    public void UnaImagenGigante_SeRechazaSinAbrirla(int ancho, int alto)
    {
        var png = MembreteEmpresaTests.Imagen(100, 100);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), ancho);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), alto);
        Codigo([.. png[..8], .. Bloque("IHDR", png[16..29]), .. png[33..]]).Should().Be("IMAGEN_MEDIDAS_INVALIDAS");
    }
}
