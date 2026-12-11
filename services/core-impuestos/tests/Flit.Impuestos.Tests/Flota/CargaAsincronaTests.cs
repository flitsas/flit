using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Flit.Impuestos.Api;
using Flit.Impuestos.Api.Infraestructura.Archivos;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Liquidaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 — carga masiva asíncrona: estado del trabajo con mensaje amigable (A4), archivo en el almacén y no en la columna
/// (A3), y carga por tandas con avance, reanudación e idempotencia (A2). El procesador en segundo plano corre en la API de
/// prueba; las pruebas esperan a que el trabajo quede LISTA.
/// </summary>
public sealed class CargaAsincronaTests
{
    private const string Trabajos = Program.Prefijo + "/liquidaciones/masiva/trabajos";
    private static readonly string[] Encabezado = ["placa"];
    private static readonly string[] Gestor = [Permisos.LiquidacionesVer, Permisos.LiquidacionesCrear];

    [Fact]
    public async Task A4_el_estado_del_trabajo_trae_progreso_y_liquidacion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var trabajo = await SembrarTrabajoAsync(flota, CargaMasivaTrabajo.Procesando, procesadas: 12_000, total: 35_000, codigo: null, ct);

        var r = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: Gestor)).GetAsync($"{Trabajos}/{trabajo.Id}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
        json.GetProperty("estado").GetString().Should().Be("PROCESANDO");
        json.GetProperty("procesadas").GetInt32().Should().Be(12_000);
        json.GetProperty("total").GetInt32().Should().Be(35_000);
        json.GetProperty("liquidacionId").GetGuid().Should().Be(trabajo.LiquidacionId);
        json.GetProperty("mensajeAmigable").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A4_un_trabajo_en_error_trae_el_mensaje_amigable_del_mapa_de_codigos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var trabajo = await SembrarTrabajoAsync(flota, CargaMasivaTrabajo.Error, 0, 35_000, "CARGA_ARCHIVO_ILEGIBLE", ct);

        var json = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: Gestor)).GetFromJsonAsync<JsonElement>($"{Trabajos}/{trabajo.Id}", ct);

        json.GetProperty("estado").GetString().Should().Be("ERROR");
        json.GetProperty("codigoError").GetString().Should().Be("CARGA_ARCHIVO_ILEGIBLE");
        json.GetProperty("mensajeAmigable").GetString().Should().Be("No pudimos leer el archivo. Revisa que no esté dañado y vuelve a subirlo.");
    }

    [Fact]
    public async Task A4_el_trabajo_de_otra_compania_responde_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var otra = await EntornoFlota.CrearAsync(api, ct, "XYZ987");
        var trabajo = await SembrarTrabajoAsync(otra, CargaMasivaTrabajo.Procesando, 1, 2, null, ct);

        var r = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: Gestor)).GetAsync($"{Trabajos}/{trabajo.Id}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A3_A2_encolar_guarda_el_archivo_en_el_almacen_carga_por_tandas_y_lo_borra_al_quedar_lista()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var archivo = ArchivoDe(2_500);

        var r = await api.Cliente(api.Token(empresa: flota.Empresa, permisos: Gestor))
            .PostAsync(Trabajos, EntornoMasiva.Archivo(archivo, "flota.csv"), ct);

        r.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        var final = await EsperarListaAsync(flota, id, ct);
        final.Contenido.Should().BeNull("el archivo va al almacén, no a la columna");
        final.ReferenciaArchivo.Should().BeNull("al quedar LISTA se borra del almacén");
        final.Procesadas.Should().Be(2_500);
        final.UltimaFila.Should().Be(2_501);
        var items = await flota.ItemsDeLoteAsync(final.LiquidacionId, ct);
        items.Should().HaveCount(2_500);
    }

    [Fact]
    public async Task A2_un_trabajo_procesando_vencido_se_reanuda_desde_la_ultima_fila_sin_duplicar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var trabajo = await SembrarConArchivoAsync(flota, CargaMasivaTrabajo.Procesando, yaCargadas: 1_000, ultimaFila: 1_001, reclamadaHace: TimeSpan.FromMinutes(10), ct);

        var final = await EsperarListaAsync(flota, trabajo.Id, ct);

        var items = await flota.ItemsDeLoteAsync(final.LiquidacionId, ct);
        items.Should().HaveCount(2_500);
        items.Select(i => i.Fila).Should().OnlyHaveUniqueItems();
        final.Procesadas.Should().Be(2_500);
    }

    [Fact]
    public async Task A2_una_tanda_repetida_deja_un_item_por_fila()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var trabajo = await SembrarConArchivoAsync(flota, CargaMasivaTrabajo.Pendiente, yaCargadas: 1_000, ultimaFila: 0, reclamadaHace: null, ct);

        var final = await EsperarListaAsync(flota, trabajo.Id, ct);

        var items = await flota.ItemsDeLoteAsync(final.LiquidacionId, ct);
        items.Should().HaveCount(2_500);
        items.Select(i => i.Fila).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task A3_un_trabajo_en_error_conserva_el_archivo_7_dias_y_luego_se_borra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoMasiva.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        var almacen = api.App.Services.GetRequiredService<IAlmacenArchivos>();
        var viejo = await SembrarTrabajoAsync(flota, CargaMasivaTrabajo.Error, 0, 1, "CARGA_ERROR_INTERNO", ct, terminadaHace: TimeSpan.FromDays(8), almacen: almacen);
        var reciente = await SembrarTrabajoAsync(flota, CargaMasivaTrabajo.Error, 0, 1, "CARGA_ERROR_INTERNO", ct, terminadaHace: TimeSpan.FromDays(6), almacen: almacen);
        var procesador = api.App.Services.GetServices<IHostedService>().OfType<ProcesadorCargaMasiva>().Single();

        await procesador.PurgarArchivosAsync(ct);

        await using var db = flota.Contexto();
        var v = await db.Set<CargaMasivaTrabajo>().SingleAsync(t => t.Id == viejo.Id, ct);
        var n = await db.Set<CargaMasivaTrabajo>().SingleAsync(t => t.Id == reciente.Id, ct);
        v.ReferenciaArchivo.Should().BeNull();
        (await almacen.LeerAsync(viejo.ReferenciaArchivo!, ct)).Should().BeNull();
        n.ReferenciaArchivo.Should().Be(reciente.ReferenciaArchivo);
        (await almacen.LeerAsync(reciente.ReferenciaArchivo!, ct)).Should().NotBeNull();
    }

    private static byte[] ArchivoDe(int n) => EntornoMasiva.Csv([.. Encabezado.Concat(Placas(n))]);

    private static IEnumerable<string> Placas(int n) => Enumerable.Range(1, n).Select(i => $"Q{i:D6}");

    private static async Task<CargaMasivaTrabajo> SembrarTrabajoAsync(
        EntornoFlota flota, string estado, int procesadas, int total, string? codigo, CancellationToken ct, TimeSpan? terminadaHace = null,
        IAlmacenArchivos? almacen = null)
    {
        var lote = await flota.LoteAsync(TipoLiquidacion.Masiva, ct);
        string? referencia = null;
        if (almacen is not null)
            referencia = (await almacen.GuardarAsync(flota.Empresa, "carga-masiva", "flota.csv", "text/csv", [1, 2, 3], ct)).Referencia;
        await using var db = flota.Contexto();
        var trabajo = new CargaMasivaTrabajo
        {
            TenantId = flota.Empresa,
            LiquidacionId = lote,
            Estado = estado,
            NombreArchivo = "flota.csv",
            ReferenciaArchivo = referencia,
            Procesadas = procesadas,
            Total = total,
            CodigoError = codigo,
            CreadaPor = Guid.NewGuid(),
            CreadaEn = DateTimeOffset.UtcNow.AddDays(-9),
            // Un PROCESANDO real siempre tiene el latido del reclamo (ColaCargaMasiva.ReclamarAsync). Sin él, el procesador en
            // segundo plano de la API de prueba lo toma como huérfano, no encuentra archivo y lo deja en ERROR antes del GET.
            ReclamadaEn = estado == CargaMasivaTrabajo.Procesando ? DateTimeOffset.UtcNow : null,
            TerminadaEn = terminadaHace is { } h ? DateTimeOffset.UtcNow - h : null,
        };
        db.Add(trabajo);
        await db.SaveChangesAsync(ct);
        return trabajo;
    }

    /// <summary>Trabajo con su archivo de 2 500 placas en el almacén y las primeras <paramref name="yaCargadas"/> ya convertidas en ítems.</summary>
    private static async Task<CargaMasivaTrabajo> SembrarConArchivoAsync(
        EntornoFlota flota, string estado, int yaCargadas, int ultimaFila, TimeSpan? reclamadaHace, CancellationToken ct)
    {
        var almacen = flota.Api.App.Services.GetRequiredService<IAlmacenArchivos>();
        var contenido = ArchivoDe(2_500);
        var referencia = (await almacen.GuardarAsync(flota.Empresa, "carga-masiva", "flota.csv", "text/csv", contenido, ct)).Referencia;
        var lote = await flota.LoteAsync(TipoLiquidacion.Masiva, ct);
        await using var db = flota.Contexto();
        var primeras = Placas(yaCargadas).Select((p, i) => ((int?)(i + 2), p)).ToList();
        await ServicioHistorialPlaca.MaterializarAsync(db, flota.Empresa, lote, primeras, manual: false, DateTimeOffset.UtcNow, ct);
        var trabajo = new CargaMasivaTrabajo
        {
            TenantId = flota.Empresa,
            LiquidacionId = lote,
            Estado = estado,
            NombreArchivo = "flota.csv",
            ReferenciaArchivo = referencia,
            Procesadas = ultimaFila == 0 ? 0 : yaCargadas,
            UltimaFila = ultimaFila,
            Total = 2_500,
            ReclamadaEn = reclamadaHace is { } h ? DateTimeOffset.UtcNow - h : null,
            CreadaPor = Guid.NewGuid(),
            CreadaEn = DateTimeOffset.UtcNow,
        };
        db.Add(trabajo);
        await db.SaveChangesAsync(ct);
        return trabajo;
    }

    private static async Task<CargaMasivaTrabajo> EsperarListaAsync(EntornoFlota flota, Guid id, CancellationToken ct)
    {
        var limite = DateTimeOffset.UtcNow.AddSeconds(90);
        while (true)
        {
            await using var db = flota.Contexto();
            var t = await db.Set<CargaMasivaTrabajo>().AsNoTracking().SingleAsync(x => x.Id == id, ct);
            if (t.Estado is CargaMasivaTrabajo.Lista or CargaMasivaTrabajo.Error || DateTimeOffset.UtcNow > limite)
            {
                t.Estado.Should().Be(CargaMasivaTrabajo.Lista, $"el trabajo terminó con código {t.CodigoError}");
                return t;
            }

            await Task.Delay(300, ct);
        }
    }
}
