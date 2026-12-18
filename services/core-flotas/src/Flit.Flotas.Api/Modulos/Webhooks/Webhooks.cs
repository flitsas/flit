using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Comun;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Modulos.Webhooks;

/// <summary>El destino de los avisos de una empresa (Fase 6): una URL https y el secreto con el que se firma cada entrega.</summary>
public sealed class WebhookEmpresa : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public bool Habilitado { get; set; }

    public string Url { get; set; } = string.Empty;

    /// <summary>Clave de la firma HMAC. Se muestra una sola vez al crearla o regenerarla; la API nunca la devuelve.</summary>
    public string Secreto { get; set; } = string.Empty;

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary>Una entrega de un aviso al webhook de la empresa, con sus reintentos.</summary>
public sealed class EntregaWebhook : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public Guid AvisoId { get; set; }

    public string Cuerpo { get; set; } = string.Empty;

    /// <summary><c>pendiente</c>, <c>entregado</c> o <c>fallido</c> (se agotaron los intentos).</summary>
    public string Estado { get; set; } = "pendiente";

    public int Intentos { get; set; }

    public DateTimeOffset ProximoIntento { get; set; }

    public int? UltimoCodigo { get; set; }

    public DateTimeOffset CreadoEn { get; set; }
}

internal sealed class WebhooksConfiguracion : IEntityTypeConfiguration<WebhookEmpresa>, IEntityTypeConfiguration<EntregaWebhook>
{
    public void Configure(EntityTypeBuilder<WebhookEmpresa> b)
    {
        b.ToTable("webhook_empresa");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        b.Property(x => x.Habilitado).HasColumnName("habilitado");
        b.Property(x => x.Url).HasColumnName("url").HasMaxLength(500);
        b.Property(x => x.Secreto).HasColumnName("secreto").HasMaxLength(100);
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
    }

    public void Configure(EntityTypeBuilder<EntregaWebhook> b)
    {
        b.ToTable("webhook_entrega");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.AvisoId).HasColumnName("aviso_id");
        b.Property(x => x.Cuerpo).HasColumnName("cuerpo");
        b.Property(x => x.Estado).HasColumnName("estado").HasMaxLength(12);
        b.Property(x => x.Intentos).HasColumnName("intentos");
        b.Property(x => x.ProximoIntento).HasColumnName("proximo_intento");
        b.Property(x => x.UltimoCodigo).HasColumnName("ultimo_codigo");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.HasIndex(x => new { x.Estado, x.ProximoIntento });
        b.HasIndex(x => new { x.TenantId, x.CreadoEn });
    }
}

/// <summary>Reglas de la firma y de los destinos permitidos.</summary>
public static class ReglasWebhook
{
    public const int MaximoIntentos = 6;
    public static readonly TimeSpan[] Esperas = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];

    /// <summary><c>sha256=</c> + HMAC-SHA256 de <c>{marca}.{cuerpo}</c> con el secreto, en hexadecimal minúscula.</summary>
    public static string Firmar(string secreto, long marca, string cuerpo)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), Encoding.UTF8.GetBytes($"{marca}.{cuerpo}"));
        return "sha256=" + Convert.ToHexStringLower(hash);
    }

    public static string NuevoSecreto() => "whsec_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>Espera antes del siguiente intento tras el fallo número <paramref name="intentos"/>; null si ya no hay más.</summary>
    public static TimeSpan? Espera(int intentos) => intentos >= MaximoIntentos ? null : Esperas[Math.Min(intentos - 1, Esperas.Length - 1)];

    /// <summary>Solo https, sin credenciales en la URL, sin IP privadas ni nombres internos (evita que la plataforma llame a su propia red).</summary>
    public static bool UrlPermitida(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > 500 || !Uri.TryCreate(texto.Trim(), UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || uri.IsLoopback)
            return false;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
            return !EsPrivada(ip);
        var host = uri.Host.ToLowerInvariant();
        return host.Contains('.', StringComparison.Ordinal) && !host.EndsWith(".local", StringComparison.Ordinal) && !host.EndsWith(".internal", StringComparison.Ordinal)
            && !host.EndsWith(".svc", StringComparison.Ordinal) && !host.EndsWith(".cluster.local", StringComparison.Ordinal) && host != "localhost";
    }

    public static bool EsPrivada(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast)
            return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;
        var b = ip.GetAddressBytes();
        return b[0] is 10 or 0 or 127 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127) || b[0] >= 224;
    }

    public static string CuerpoDeAviso(Guid id, string frente, string placa, string severidad, string titulo, DateTimeOffset creadoEn) =>
        JsonSerializer.Serialize(new { id, tipo = "aviso.creado", frente, placa, severidad, titulo, creadoEn });
}

/// <summary>Envía las entregas pendientes: firma, plazo corto, sin seguir redirecciones y con reintentos crecientes. Apagado por defecto.</summary>
internal sealed partial class TrabajadorWebhooks(IServiceProvider servicios, TimeProvider reloj, IHttpClientFactory http, ILogger<TrabajadorWebhooks> log) : BackgroundService
{
    public const string ClaveHabilitado = "Flotas:Webhooks:Habilitado";
    public const string ClaveSondeoSegundos = "Flotas:Webhooks:SondeoSegundos";
    public const string Cliente = "flotas-webhooks";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sondeo = TimeSpan.FromSeconds(Math.Clamp(servicios.GetRequiredService<IConfiguration>().GetValue(ClaveSondeoSegundos, 30), 5, 600));
        using var temporizador = new PeriodicTimer(sondeo);
        try
        {
            do
            {
                try
                {
                    await EnviarPendientesAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    FalloCiclo(log, ex);
                }
            }
            while (await temporizador.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Apagado del servicio.
        }
    }

    /// <summary>Una vuelta; devuelve cuántas entregas se hicieron bien.</summary>
    internal async Task<int> EnviarPendientesAsync(CancellationToken ct)
    {
        await using var scope = servicios.CreateAsyncScope();
        var opciones = scope.ServiceProvider.GetRequiredService<DbContextOptions<FlotasDb>>();
        await using var db = new FlotasDb(opciones, new EmpresaDelProceso(null));
        var ahora = reloj.GetUtcNow();
        var vencidas = await db.Entregas.IgnoreQueryFilters().Where(e => e.Estado == "pendiente" && e.ProximoIntento <= ahora).AsNoTracking().OrderBy(e => e.ProximoIntento).Take(20).ToListAsync(ct).ConfigureAwait(false);
        var bien = 0;
        foreach (var e in vencidas)
        {
            var destino = await db.Webhooks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(w => w.TenantId == e.TenantId, ct).ConfigureAwait(false);
            int? codigo = null;
            var entregado = false;
            if (destino is { Habilitado: true } && ReglasWebhook.UrlPermitida(destino.Url) && await DestinoPublicoAsync(destino.Url, ct).ConfigureAwait(false))
            {
                try
                {
                    var marca = ahora.ToUnixTimeSeconds();
                    using var peticion = new HttpRequestMessage(HttpMethod.Post, destino.Url) { Content = new StringContent(e.Cuerpo, Encoding.UTF8, "application/json") };
                    peticion.Headers.Add("X-Flotas-Timestamp", marca.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    peticion.Headers.Add("X-Flotas-Signature", ReglasWebhook.Firmar(destino.Secreto, marca, e.Cuerpo));
                    peticion.Headers.Add("X-Flotas-Delivery", e.Id.ToString());
                    var respuesta = await http.CreateClient(Cliente).SendAsync(peticion, ct).ConfigureAwait(false);
                    codigo = (int)respuesta.StatusCode;
                    entregado = respuesta.IsSuccessStatusCode;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    codigo = null;
                }
            }

            var intentos = e.Intentos + 1;
            var siguiente = e.ProximoIntento;
            var estado = entregado ? "entregado" : "pendiente";
            if (entregado)
            {
                bien++;
            }
            else if (ReglasWebhook.Espera(intentos) is { } espera)
            {
                siguiente = ahora + espera;
            }
            else
            {
                estado = "fallido";
            }

            // Sin seguimiento de cambios: este contexto no tiene empresa (atiende a todas) y el guardado normal lo rechazaría.
            await db.Entregas.IgnoreQueryFilters().Where(x => x.Id == e.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Intentos, intentos).SetProperty(x => x.UltimoCodigo, codigo).SetProperty(x => x.Estado, estado).SetProperty(x => x.ProximoIntento, siguiente), ct).ConfigureAwait(false);
        }

        return bien;
    }

    /// <summary>Resuelve el nombre y descarta destinos que apunten a la red interna (DNS que cambia después del registro).</summary>
    private static async Task<bool> DestinoPublicoAsync(string url, CancellationToken ct)
    {
        try
        {
            var host = new Uri(url).Host;
            var ips = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            return ips.Length > 0 && !ips.Any(ReglasWebhook.EsPrivada);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 138040, Level = LogLevel.Error, Message = "Falló un ciclo de entrega de webhooks")]
    private static partial void FalloCiclo(ILogger logger, Exception ex);
}

internal static class WebhooksEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/webhooks", LeerAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("LeerWebhook");
        api.MapPut("/webhooks", GuardarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("GuardarWebhook");
        api.MapGet("/webhooks/entregas", EntregasAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("EntregasWebhook");
    }

    public sealed record GuardarRequest(bool? Habilitado, string? Url, bool? RegenerarSecreto);

    private static bool Disponible(IConfiguration c) => c.GetValue(TrabajadorWebhooks.ClaveHabilitado, false);

    private static async Task<IResult> LeerAsync(FlotasDb db, IConfiguration config, UsuarioActual usuario, CancellationToken ct)
    {
        _ = usuario.EmpresaPropia();
        var w = await db.Webhooks.AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { disponible = Disponible(config), habilitado = w?.Habilitado ?? false, url = w?.Url, tieneSecreto = !string.IsNullOrEmpty(w?.Secreto) });
    }

    private static async Task<IResult> GuardarAsync(GuardarRequest? cuerpo, FlotasDb db, IConfiguration config, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var habilitado = cuerpo?.Habilitado ?? false;
        if (habilitado && !Disponible(config))
            throw new ReglaException("NO_DISPONIBLE", "Los webhooks no están disponibles en este ambiente.");
        var url = cuerpo?.Url?.Trim();
        if (habilitado && !ReglasWebhook.UrlPermitida(url))
            throw Validacion.Invalido("La URL debe ser https y pública (sin IP internas ni credenciales).", "url");
        var ahora = reloj.GetUtcNow();
        var fila = await db.Webhooks.SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (fila is null)
            db.Webhooks.Add(fila = new WebhookEmpresa { TenantId = empresa });
        if (!string.IsNullOrEmpty(url) && ReglasWebhook.UrlPermitida(url))
            fila.Url = url;
        string? secretoNuevo = null;
        if (string.IsNullOrEmpty(fila.Secreto) || cuerpo?.RegenerarSecreto == true)
            fila.Secreto = secretoNuevo = ReglasWebhook.NuevoSecreto();
        fila.Habilitado = habilitado;
        fila.ActualizadoEn = ahora;
        Auditoria.Registrar(db, empresa, usuario.UsuarioPropio(), "webhook.guardado", new { habilitado, secretoNuevo = secretoNuevo is not null }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { habilitado = fila.Habilitado, url = fila.Url, secreto = secretoNuevo });
    }

    private static async Task<IResult> EntregasAsync(FlotasDb db, UsuarioActual usuario, CancellationToken ct)
    {
        _ = usuario.EmpresaPropia();
        var filas = await db.Entregas.AsNoTracking().OrderByDescending(e => e.CreadoEn).Take(50)
            .Select(e => new { e.Id, e.AvisoId, e.Estado, e.Intentos, e.UltimoCodigo, e.CreadoEn }).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { filas });
    }
}

internal static class RegistroWebhooks
{
    public static IServiceCollection AddWebhooks(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddHttpClient(TrabajadorWebhooks.Cliente, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        if (configuration.GetValue(TrabajadorWebhooks.ClaveHabilitado, false))
            services.AddHostedService<TrabajadorWebhooks>();
        return services;
    }
}
