using Flit.Api.Telemetry;
using Flit.Iruc.Api;
using Flit.Consultas.Grpc.V1;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Grpc;
using Flit.Platform.Sdk.Messaging;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;

namespace Flit.Iruc.Api;

/// <summary>
/// core-iruc (iruc de servicio de plataforma, Epic #13316, HU #13340). REST en ASPNETCORE_URLS (solo salud por
/// ahora; lo que entra desde fuera de FLIT va por el gateway), gRPC en <see cref="ServicioSettings.GrpcPortKey"/> (red
/// interna, solo HTTP/2) y bus por la outbox/bandeja del SDK. Al arrancar aplica sus migraciones (solo su esquema).
/// </summary>
public static class Program
{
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
        builder.Services.AddDbContext<IrucDb>(o => IrucDb.Configure(o, connectionString));
        builder.Services.AddScoped<Flit.Iruc.Api.Catalogo.ICatalogoRepositorio, CatalogoRepositorio>();
        // La llave de cifrado sale de la configuración (secreto del despliegue); se lee al primer uso, no al arrancar.
        builder.Services.AddSingleton<ICifradorCredenciales>(sp => new CifradorCredenciales(sp.GetRequiredService<IConfiguration>()));
        builder.Services.AddScoped<ICredencialesProveedor, CredencialesProveedor>();
        builder.Services.AddFlitPlatformAuthentication(builder.Configuration);
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(PoliticaSuperAdmin.Nombre, p => p.RequireAuthenticatedUser().RequireAssertion(c => PoliticaSuperAdmin.Cumple(c.User)))
            .AddPolicy(PoliticaUsuarioIruc.Nombre, p => p.RequireAuthenticatedUser().RequireAssertion(c => PoliticaUsuarioIruc.Cumple(c.User)));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<AltaServicioHandler>();
        builder.Services.AddScoped<ProbarConexionHandler>();
        builder.Services.AddScoped<IPreciosRepositorio, PreciosRepositorio>();
        builder.Services.AddScoped<PreciosHandler>();
        builder.Services.AddScoped<IPreciosPactadosRepositorio, PreciosPactadosRepositorio>();
        builder.Services.AddScoped<PreciosPactadosHandler>();
        builder.Services.AddScoped<IHabilitacionesRepositorio, HabilitacionesRepositorio>();
        builder.Services.AddScoped<HabilitacionesHandler>();
        builder.Services.AddScoped<ICredencialesClienteRepositorio, CredencialesClienteRepositorio>();
        builder.Services.AddScoped<CredencialesClienteHandler>();
        builder.Services.AddScoped<IAvisosRepositorio, AvisosRepositorio>();
        builder.Services.AddScoped<IEmisorAvisos, EmisorAvisosOutbox>();
        builder.Services.AddScoped<AvisosHandler>();
        builder.Services.AddScoped<IConsumosRepositorio, ConsumosRepositorio>();
        builder.Services.AddScoped<ConsultaServicioHandler>();
        builder.Services.AddScoped<HistorialHandler>();
        builder.Services.AddScoped<ReportesHandler>();
        builder.Services.AddHttpClient<IProveedorConsulta, ProveedorConsultaHttp>(ProveedorConsultaHttp.ClienteNombre, c =>
            {
                c.Timeout = TimeSpan.FromSeconds(20);
                c.MaxResponseContentBufferSize = 1024 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(sp =>
                GuardaDestino.CrearHandler(sp.GetRequiredService<IConfiguration>().GetValue(GuardaDestino.ClavePermitirRedesPrivadas, false)));
        builder.Services.AddHostedService<DespachadorAvisosServicio>(); // HU #14854: reintento en segundo plano
        // Contador atómico de cupos en core-consultas (HU #14848). Sin dirección configurada no se reserva nada (falla cerrado).
        if (Uri.TryCreate(builder.Configuration[ContadorCuposGrpc.ClaveAddress], UriKind.Absolute, out var consultasUri))
        {
            builder.Services.AddFlitGrpcClient<CuposConsultaService.CuposConsultaServiceClient>(
                builder.Configuration, consultasUri, ContadorCuposGrpc.Scope, o => o.Deadline = TimeSpan.FromSeconds(5));
            builder.Services.AddScoped<IContadorCupos, ContadorCuposGrpc>();
        }
        else
        {
            builder.Services.AddSingleton<IContadorCupos, ContadorCuposNoConfigurado>();
        }

        builder.Services.AddHttpClient<IProbadorConexion, ProbadorConexionHttp>(ProbadorConexionHttp.ClienteNombre, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(sp =>
                GuardaDestino.CrearHandler(sp.GetRequiredService<IConfiguration>().GetValue(GuardaDestino.ClavePermitirRedesPrivadas, false)));
        builder.Services.AddFlitGrpcServer();
        builder.Services.AddFlitOutbox<IrucDb>(builder.Configuration);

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
        app.UseFlitCorrelationId();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/health", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
        app.MapGet("/health/ready", async (IrucDb db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            && !(await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false)).Any()
                ? Results.Ok(new { status = "ready" })
                : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();

        CatalogoEndpoints.Map(app);
        PreciosEndpoints.Map(app);
        PreciosPactadosEndpoints.Map(app);
        HabilitacionesEndpoints.Map(app);
        AvisosEndpoints.Map(app);
        ConsultasEndpoints.Map(app);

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
        await scope.ServiceProvider.GetRequiredService<IrucDb>().Database.MigrateAsync().ConfigureAwait(false);
    }
}

/// <summary>Tipo de referencia del ensamblado para <c>WebApplicationFactory</c> (Program es estático).</summary>
public sealed class IrucApiEntryPoint;
