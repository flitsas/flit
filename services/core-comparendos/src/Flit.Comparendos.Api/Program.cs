using System.Text.Json.Serialization;
using Flit.Api.Telemetry;
using Flit.Comparendos.Api;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Modulos;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Grpc;
using Flit.Platform.Sdk.IaConsumo;
using Flit.Platform.Sdk.Messaging;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Comparendos.Api;

/// <summary>
/// core-comparendos: Gestión de Comparendos de la FLIT Suite (Epic #12878). REST en ASPNETCORE_URLS bajo
/// <c>/api/v1/comparendos</c> (la app web llega por el gateway con el token del producto), gRPC en
/// <see cref="ServicioSettings.GrpcPortKey"/> (red interna) y bus por la outbox/bandeja del SDK. Al arrancar aplica sus
/// migraciones (solo su esquema), siembra los datos de arranque y registra su manifiesto de permisos.
/// </summary>
public static class Program
{
    public const string Prefijo = "/api/v1/comparendos";

    public static async Task Main(string[] args)
    {
        // HU #15048: ensayo de la lectura del buzón (local, sin servidor, sin migrar y sin escribir nada).
        if (args.Length > 0 && args[0] == Modulos.Buzon.Ensayo.ComandoEnsayoBuzon.Nombre)
        {
            Environment.ExitCode = await Modulos.Buzon.Ensayo.ComandoEnsayoBuzon.EjecutarAsync(args[1..], Console.Out, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var app = Build(args);
        await MigrateAsync(app).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
    }

    /// <param name="reemplazos">Pruebas: cambia servicios después de registrarlos todos (fuentes, correo, reloj).</param>
    internal static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Action<IServiceCollection>? reemplazos = null)
    {
        // QuestPDF exige la licencia antes del primer documento, sea un DP (HtmlAPdf) o un TIFF convertido (ConversorTiff).
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        ServicioSettings.Validate(builder.Configuration);
        var grpcPort = builder.Configuration.GetValue<int>(ServicioSettings.GrpcPortKey);

        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateScopes = true;
            o.ValidateOnBuild = true;
        });
        builder.AddFlitTelemetry($"flit-core-{ServicioSettings.Codigo}");

        var connectionString = builder.Configuration.GetConnectionString("Servicio")!;
        builder.Services.AddDbContext<ComparendosDb>(o => ComparendosDb.Configure(o, connectionString));
        builder.Services.AddFlitPlatformAuthentication(builder.Configuration);
        builder.Services.AddAutorizacionComparendos();
        // HU #14761 (ADR-0094): métricas por NIT. HU #14778: administración de NITs y agenda desde Trámites, con su propio scope (escribir no es leer métricas).
        builder.Services.AddFlitGrpcServer()
            .RequireServiceToken<ComparendosGrpcService>(ComparendosGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Comparendos)
            .RequireServiceToken<ComparendosAdminGrpcService>(ComparendosAdminGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Comparendos)
            // ADR-0102 (F5): comparendos por placa para Flotas, con su propio scope (leer por placa no es leer métricas por NIT).
            .RequireServiceToken<ComparendosPlacasGrpcService>(ComparendosPlacasGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Comparendos);
        builder.Services.AddFlitOutbox<ComparendosDb>(builder.Configuration);
        // Contrato ia-consumo v1 (ADR-0090): cada llamada al OCR con IA queda en comparendos.ia_consumo_log.
        builder.Services.AddFlitIaConsumo<ComparendosDb>(builder.Configuration, aplicativo: "flit", servicio: "core-comparendos");
        AddTokensDeServicio(builder.Services, builder.Configuration);

        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        });
        builder.Services.AddExceptionHandler<ManejadorReglas>();
        builder.Services.AddProblemDetails();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<Reloj>();
        builder.Services.AddSingleton<CalendarioService>();
        builder.Services.AddScoped<Capacidades>();
        builder.Services.AddScoped<CanalDeTramites>();
        builder.Services.AddAlmacenArchivos(builder.Configuration);
        builder.Services.AddModulosComparendos(builder.Configuration, builder.Environment);
        builder.Services.AddHttpClient(RegistroManifiesto.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
        if (builder.Configuration.GetValue("Comparendos:Plataforma:RegistrarManifiesto", true))
            builder.Services.AddHostedService<RegistroManifiesto>();
        reemplazos?.Invoke(builder.Services);

        // h2c necesita un endpoint solo HTTP/2: se vuelven a declarar las URLs del REST (Kestrel ignora ASPNETCORE_URLS
        // cuando se declaran endpoints por código) y se suma el del gRPC.
        builder.WebHost.ConfigureKestrel((context, options) =>
        {
            options.Limits.MaxRequestBodySize = 512L * 1024 * 1024;
            foreach (var raw in (context.Configuration[WebHostDefaults.ServerUrlsKey] ?? "http://localhost:5000")
                         .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var uri = new Uri(raw.Replace("://+", "://0.0.0.0", StringComparison.Ordinal).Replace("://*", "://0.0.0.0", StringComparison.Ordinal));
                if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
                    options.ListenLocalhost(uri.Port, lo => lo.Protocols = HttpProtocols.Http1AndHttp2);
                else
                    options.ListenAnyIP(uri.Port, lo => lo.Protocols = HttpProtocols.Http1AndHttp2);
            }

            options.ListenAnyIP(grpcPort, lo => lo.Protocols = HttpProtocols.Http2);
        });

        var app = builder.Build();
        app.UseExceptionHandler();
        app.Use(LimitarCargaOcr);
        app.UseFlitCorrelationId();
        app.UseAuthentication();
        app.UseAuthorization();
app.UseMiddleware<LecturasSuperAdmin>();
        app.UseRateLimiter();

        app.MapGet("/health", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
        app.MapGet("/health/ready", async (ComparendosDb db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            && !(await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false)).Any()
                ? Results.Ok(new { status = "ready" })
                : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();

        app.MapModulosComparendos(Prefijo);
        Modulos.ConsultasPersonalizadas.ConsultasPersonalizadasEndpoints.MapConsultasPersonalizadas(app, Prefijo);
        Modulos.InformesProgramados.InformesProgramadosEndpoints.MapInformesProgramados(app, Prefijo);

        // gRPC solo en su puerto: los servicios gRPC del dominio se mapean aquí con .RequireHost(grpcHost).
        var grpcHost = $"*:{grpcPort}";
        app.MapGrpcService<ComparendosGrpcService>().RequireHost(grpcHost);
        app.MapGrpcService<ComparendosAdminGrpcService>().RequireHost(grpcHost);
        app.MapGrpcService<ComparendosPlacasGrpcService>().RequireHost(grpcHost);
        app.MapFlitGrpcPlatform(app.Environment, grpcHost);
        return app;
    }

    /// <summary>
    /// GDC punto 10: la carga de paquetes OCR admite 100 MB de archivos + 1 MB de sobre multipart (mismo valor que el
    /// gateway y el proxy de Next); el resto de rutas sigue con el límite general de Kestrel. Por encima, un 413 con
    /// <c>{ code, error }</c> que la pantalla puede mostrar, en vez del error genérico de la lectura del formulario.
    /// El <c>FormOptions</c> por defecto no estorba: 128 MB de multipart y 1024 valores (el paquete trae hasta 200).
    /// </summary>
    public const long LimiteCargaOcrBytes = 101L * 1024 * 1024;

    private static async Task LimitarCargaOcr(HttpContext context, RequestDelegate next)
    {
        if (!HttpMethods.IsPost(context.Request.Method)
            || !string.Equals(context.Request.Path.Value?.TrimEnd('/'), $"{Prefijo}/ocr/paquetes", StringComparison.OrdinalIgnoreCase))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limite)
            limite.MaxRequestBodySize = LimiteCargaOcrBytes;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await context.Response.WriteAsJsonAsync(new
            {
                code = "PAQUETE_DEMASIADO_GRANDE",
                error = "El paquete supera 100 MB. Pártelo en dos paquetes y cárgalos por separado.",
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Aplica las migraciones pendientes del esquema del servicio (EF las serializa entre réplicas) y siembra.</summary>
    internal static async Task MigrateAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.GetValue("Servicio:MigrateOnStartup", true))
            return;

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        // El índice concurrente del log de migración puede recorrer una tabla grande y esperar transacciones abiertas.
        var timeoutOriginal = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
        await db.Database.MigrateAsync().ConfigureAwait(false);
        db.Database.SetCommandTimeout(timeoutOriginal);
        await Semillas.Semillas.SembrarAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>(), CancellationToken.None,
            Modulos.Modulos.SimulacionHabilitada(app.Configuration, app.Environment), Modulos.Modulos.UsaCorreosReales(app.Configuration)).ConfigureAwait(false);
        Semillas.AvisoCorreosReales.Revisar(app.Logger, app.Configuration);
        await Modulos.Comparendos.CorreccionFechaVacia.AplicarAsync(db, scope.ServiceProvider.GetRequiredService<Modulos.Calendario.CalendarioService>(),
            scope.ServiceProvider.GetRequiredService<Modulos.Comparendos.Timeline>(), scope.ServiceProvider.GetRequiredService<Reloj>(), CancellationToken.None).ConfigureAwait(false);
        await Modulos.DerechosPeticion.Cartas.DatosAnteriores.CompletarAsync(db, app.Logger, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Tokens de servicio de svc-comparendos (mismo registro que hace el SDK para sus clientes gRPC).</summary>
    private static void AddTokensDeServicio(IServiceCollection services, ConfigurationManager configuration)
    {
        services.Configure<PlatformServiceClientOptions>(configuration.GetSection(PlatformServiceClientOptions.SectionName));
        services.AddHttpClient(ServiceTokenProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ServiceTokenProvider>();
    }
}

/// <summary>Tipo de referencia del ensamblado para <c>WebApplicationFactory</c> (Program es estático).</summary>
public sealed class ComparendosApiEntryPoint;
