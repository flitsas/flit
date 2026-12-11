using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using Microsoft.EntityFrameworkCore;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Reportes;

/// <summary>Escenarios de la reportería del gerente (Epic #14971): empresa con DP, tipología habilitada y conductores.</summary>
public static class EscenarioGerente
{
    public const string Base = "/api/v1/comparendos";

    public static readonly string[] Operador =
    [
        Permisos.BandejaVer, Permisos.BandejaExportar, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpResponder, Permisos.RepresentantesGestionar,
        Permisos.PagosRegistrar, Permisos.ReportesVer,
    ];

    public static HttpClient Super(ApiConFuente api) => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    public static async Task<Guid> TipologiaAsync(ApiConFuente api, string codigo) =>
        (await Super(api).GetFromJsonAsync<JsonElement>($"{Base}/admin/tipologias")).EnumerateArray()
            .Single(t => t.GetProperty("codigo").GetString() == codigo).GetProperty("id").GetGuid();

    /// <summary>
    /// Empresa con DP y reportes, la tipología DA habilitada y un representante con firma. Devuelve el cliente de una
    /// operadora con todos los permisos de la bandeja, DP y reportes.
    /// </summary>
    public static async Task<(Guid Empresa, HttpClient Cliente, Guid Da)> EmpresaConDpAsync(ApiConFuente api, CancellationToken ct)
    {
        var super = Super(api);
        (await super.PatchAsJsonAsync($"{Base}/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { "radicacion@movilidad.test" } }, ct)).EnsureSuccessStatusCode();
        var empresa = await EmpresaAsync(api, dp: true, reportes: true);
        var da = await TipologiaAsync(api, "DA");
        (await super.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/tipologias/{da}", new { habilitada = true }, ct)).EnsureSuccessStatusCode();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, Operador));
        var rl = await (await cliente.PostAsJsonAsync($"{Base}/representantes", new
        {
            alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "María Gómez", correo = "rl@gestora.test", cargo = "Representante legal",
            direccionNotificacion = "Calle 100 # 9A-45", permisoEnvioDp = true, permisoCambioContraventor = true,
        }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        using var firma = new MultipartFormDataContent { { new ByteArrayContent(Convert.FromBase64String(png)) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }, "archivo", "firma.png" } };
        (await cliente.PostAsync($"{Base}/representantes/{rl.GetProperty("id").GetGuid()}/documentos/firma", firma, ct)).EnsureSuccessStatusCode();
        return (empresa, cliente, da);
    }

    /// <summary>Envía el DP con la tipología dada y, si llega <paramref name="sentido"/>, registra la respuesta del organismo en <paramref name="fecha"/>.</summary>
    public static async Task DpAsync(HttpClient cliente, Guid comparendo, Guid tipologia, string? sentido, string fecha, CancellationToken ct)
    {
        (await cliente.PostAsJsonAsync($"{Base}/comparendos/{comparendo}/dp", new { tipologiaId = tipologia }, ct)).EnsureSuccessStatusCode();
        if (sentido is null)
            return;
        using var respuesta = new MultipartFormDataContent
        {
            { new StringContent($"OT-{comparendo:N}"[..12]), "radicadoOt" }, { new StringContent(fecha), "fecha" }, { new StringContent(sentido), "sentido" },
            { new ByteArrayContent("%PDF-1.4"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "archivo", "respuesta.pdf" },
        };
        (await cliente.PostAsync($"{Base}/comparendos/{comparendo}/dp/respuesta", respuesta, ct)).EnsureSuccessStatusCode();
    }

    /// <summary>Contraventor puesto directo en la base (el flujo de asignación tiene sus propias pruebas).</summary>
    public static Task ConductorAsync(ApiConFuente api, Guid empresa, Guid comparendo, TipoDocumento? tipo, string? numero, string nombres) =>
        api.EnDbAsync(async db =>
        {
            db.Contraventores.Add(new Contraventor
            {
                ComparendoId = comparendo, TenantId = empresa, TipoDocumento = tipo, NumeroDocumento = numero, Nombres = nombres, Origen = OrigenContraventor.Manual,
                DeclaracionTratamientoDatos = true, CreadoEn = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            return 0;
        });

    /// <summary>El total de la bandeja con esos parámetros (la cifra que ve quien hace clic).</summary>
    public static async Task<int> TotalBandejaAsync(HttpClient cliente, string query, CancellationToken ct) =>
        (await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos?{query}", ct)).GetProperty("total").GetInt32();
}
