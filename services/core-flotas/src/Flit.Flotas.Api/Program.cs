using Flit.Api.Telemetry;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Conductores;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Modulos.Pesv;
using Flit.Flotas.Api.Modulos.Alertas;
using Flit.Flotas.Api.Modulos.Configuracion;
using Flit.Flotas.Api.Modulos.Seguimiento;
using Flit.Flotas.Api.Modulos.Verificacion;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Monitores;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Modulos.SoloFlotas;
using Flit.Flotas.Api.Modulos.Webhooks;
using Flit.Flotas.Api.Modulos.Reportes;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Grpc;
using Flit.Platform.Sdk.Messaging;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Flotas.Api;

/// <summary>
/// core-flotas (flotas de servicio de plataforma, Epic #13316, HU #13340). REST en ASPNETCORE_URLS (solo salud por
/// ahora; lo que entra desde fuera de FLIT va por el gateway), gRPC en <see cref="ServicioSettings.GrpcPortKey"/> (red
/// interna, solo HTTP/2) y bus por la outbox/bandeja del SDK. Al arrancar aplica sus migraciones (solo su esquema).
/// </summary>
public static class Program
{
    /// <summary>Prefijo de toda la API de negocio de Flotas; el gateway enruta <c>/api/v1/flotas/*</c> a este servicio.</summary>
    public const string Prefijo = "/api/v1/flotas";

    public static async Task Main(string[] args)
    {
        var app = Build(args);
        await MigrateAsync(app).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
    }

    internal static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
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
        builder.Services.AddDbContext<FlotasDb>(o => FlotasDb.Configure(o, connectionString));
        builder.Services.AddFlitPlatformAuthentication(builder.Configuration);
        builder.Services.AddAutorizacionFlotas();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddFuenteComparendos(builder.Configuration);
        builder.Services.AddFuenteImpuestos(builder.Configuration);
        builder.Services.TryAddScoped<IFuenteDeImpuestos, SinImpuestos>();
        builder.Services.TryAddScoped<IFuentesDeSenales, SinSenales>();
        builder.Services.AddScoped<CalculadoraRiesgo>();
        builder.Services.TryAddScoped<IFuenteDeComparendos, SinComparendos>();
        builder.Services.AddScoped<ServicioRecobro>();
        builder.Services.AddPilares(); // Fase 1 de los monitores: comparendos e impuesto por placa, solo lectura y apagado por defecto
        builder.Services.AddFuenteRunt(builder.Configuration);
        builder.Services.AddSingleton<ColaVerificacionInicial>();
        if (builder.Configuration.GetValue(TrabajadorVerificacionInicial.ClaveTrabajador, true))
            builder.Services.AddHostedService<TrabajadorVerificacionInicial>();
        builder.Services.AddWebhooks(builder.Configuration); // Fase 6: entrega firmada de avisos a la URL de la empresa, apagado por defecto
        builder.Services.AddSoloFlotas(builder.Configuration); // Fase 5: comparendos por placa vía core-consultas, apagado por defecto
        builder.Services.AddAlertasVencimientos(builder.Configuration); // F5: resumen diario por correo, apagado por empresa hasta configurarlo
        if (builder.Configuration.GetValue(TrabajadorAlertasVencimientos.ClaveTrabajador, true))
            builder.Services.AddHostedService<TrabajadorInformeMensualDia7>();
        builder.Services.AddVerificacionNocturna(builder.Configuration); // F5, ADR-0059: apagada hasta habilitarla en verificacion_programada
        builder.Services.AddExceptionHandler<ManejadorReglas>();
        builder.Services.AddProblemDetails();
        builder.Services.AddFlitGrpcServer();
        builder.Services.AddFlitOutbox<FlotasDb>(builder.Configuration);
        builder.Services.AddSuscripcionFlotas(builder.Configuration);
        // Tokens de servicio de svc-flotas para registrar el manifiesto (mismo registro que hace el SDK para sus clientes gRPC).
        builder.Services.Configure<PlatformServiceClientOptions>(builder.Configuration.GetSection(PlatformServiceClientOptions.SectionName));
        builder.Services.AddHttpClient(ServiceTokenProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        builder.Services.TryAddSingleton<ServiceTokenProvider>();
        builder.Services.AddHttpClient(RegistroManifiesto.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
        builder.Services.AddHttpClient("FileManager", c => c.Timeout = TimeSpan.FromSeconds(20));
        if (builder.Configuration.GetValue(RegistroManifiesto.RegistrarKey, true))
        {
            builder.Services.AddHostedService<RegistroManifiesto>();
        }

        // h2c necesita un endpoint solo HTTP/2: se vuelven a declarar las URLs del REST (Kestrel ignora ASPNETCORE_URLS
        // cuando se declaran endpoints por código) y se suma el del gRPC.
        builder.WebHost.ConfigureKestrel((context, options) =>
        {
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
        app.UseFlitCorrelationId();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseGuardSuscripcion(Prefijo);

        app.MapGet("/health", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
        app.MapGet("/health/ready", async (FlotasDb db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            && !(await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false)).Any()
                ? Results.Ok(new { status = "ready" })
                : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();

        // API de negocio: autenticada y detrás del guard de suscripción. F0 solo expone el estado del producto; Flota, Activos,
        // Contratos, Conductores y PESV se montan aquí en las fases F1 a F4 (docs/flotas/plan-implementacion-flotas.md).
        var api = app.MapGroup(Prefijo).RequireAuthorization();
        api.MapGet("/estado", () => Results.Ok(new { producto = ServicioSettings.Codigo, fase = "F4" }));
        SesionEndpoints.Map(api);
        FlotaEndpoints.Map(api);
        ReportesEndpoints.Map(api);
        InformesPendientesEndpoints.Map(api);
        MonitoresEndpoints.Map(api);
        ActivosEndpoints.Map(api);
        Ficha360Endpoints.Map(api);
        Ficha360ExtendidaEndpoints.Map(api);
        ContratosEndpoints.Map(api);
        ConductoresEndpoints.Map(api);
        PesvEndpoints.Map(api);
        VerificacionEndpoints.Map(api);
        AlertasEndpoints.Map(api);
        AvisosEndpoints.Map(api);
        SoloFlotasEndpoints.Map(api);
        WebhooksEndpoints.Map(api);
        ConfiguracionNitsEndpoints.Map(api);
        DetallePilaresEndpoints.Map(api);
        SeguimientoEndpoints.Map(api);

        // gRPC solo en su puerto: los servicios gRPC del dominio se mapean aquí con .RequireHost(grpcHost).
        var grpcHost = $"*:{grpcPort}";
        app.MapFlitGrpcPlatform(app.Environment, grpcHost);
        return app;
    }

    /// <summary>Aplica las migraciones pendientes del esquema del servicio (EF las serializa entre réplicas).</summary>
    internal static async Task MigrateAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.GetValue("Servicio:MigrateOnStartup", true))
            return;

        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FlotasDb>().Database.MigrateAsync().ConfigureAwait(false);
    }
}

/// <summary>Tipo de referencia del ensamblado para <c>WebApplicationFactory</c> (Program es estático).</summary>
public sealed class FlotasApiEntryPoint;
