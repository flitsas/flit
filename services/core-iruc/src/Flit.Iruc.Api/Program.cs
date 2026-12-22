using Flit.Api.Telemetry;
using Flit.Iruc.Api;
using Flit.Consultas.Grpc.V1;
using Flit.Identidad.Grpc.V1;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Integraciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Grpc;
using Flit.Platform.Sdk.Messaging;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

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
            .AddPolicy(PoliticaUsuarioIruc.Nombre, p => p.RequireAuthenticatedUser().RequireAssertion(c => PoliticaUsuarioIruc.Cumple(c.User)))
            .AddPolicy(PoliticaConsumoExternoIruc.Nombre, p => p.RequireAuthenticatedUser().RequireAssertion(c => PoliticaConsumoExternoIruc.Cumple(c.User)));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<AltaServicioHandler>();
        builder.Services.AddScoped<ProbarConexionHandler>();
        // HU #15197: «Probar con un dato de ejemplo». El cifrador se pide al usar el comprobante, no antes.
        builder.Services.AddSingleton<LimiteDePruebas>();
        builder.Services.AddScoped(sp => new SelloPruebaContrato(() => sp.GetRequiredService<ICifradorCredenciales>(), sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddScoped<ProbarContratoHandler>();
        builder.Services.AddScoped<IPreciosRepositorio, PreciosRepositorio>();
        builder.Services.AddScoped<PreciosHandler>();
        builder.Services.AddScoped<IPreciosPactadosRepositorio, PreciosPactadosRepositorio>();
        builder.Services.AddScoped<PreciosPactadosHandler>();
        builder.Services.AddScoped<IHabilitacionesRepositorio, HabilitacionesRepositorio>();
        builder.Services.AddScoped<HabilitacionesHandler>();
        builder.Services.AddScoped<MiCupoHandler>();
        builder.Services.AddScoped<ICredencialesClienteRepositorio, CredencialesClienteRepositorio>();
        builder.Services.AddScoped<CredencialesClienteHandler>();
        builder.Services.AddScoped<IAvisosRepositorio, AvisosRepositorio>();
        builder.Services.AddScoped<IEmisorAvisos, EmisorAvisosOutbox>();
        builder.Services.AddSingleton(new EmailAssetsConfig(builder.Configuration["Notifications:EmailAssets:BaseUrl"]));
        builder.Services.AddScoped<AvisosHandler>();
        builder.Services.AddScoped<IAvisosRecargaRepositorio, AvisosRecargaRepositorio>();
        builder.Services.AddScoped<AvisosRecargaHandler>();
        builder.Services.AddScoped<DestinatariosSugeridosHandler>();
        builder.Services.AddScoped<IAvisosEnviadosRepositorio, AvisosEnviadosRepositorio>();
        builder.Services.AddScoped<AvisosEnviadosHandler>();
        builder.Services.AddScoped<ProgramacionesListaHandler>();
        builder.Services.AddScoped<RecargasRecientesHandler>();
        builder.Services.AddScoped<IConsumosRepositorio, ConsumosRepositorio>();
        builder.Services.AddScoped<ConsultaServicioHandler>();
        builder.Services.AddScoped<HistorialHandler>();
        builder.Services.AddScoped<ReportesHandler>();
        builder.Services.AddScoped<ConsultaPersonalizadaHandler>();
        builder.Services.AddScoped<IConsultasGuardadasRepositorio, ConsultasGuardadasRepositorio>();
        builder.Services.AddScoped<MisConsultasHandler>();
        builder.Services.AddScoped<IProgramacionesRepositorio, ProgramacionesRepositorio>();
        builder.Services.AddScoped<ArmadorCorreoConsulta>();
        builder.Services.AddScoped<ProgramacionEnvioHandler>();
        builder.Services.AddScoped<IColaEnvios, ColaEnvios>();
        builder.Services.AddScoped<IEmisorConsultas, EmisorConsultasOutbox>();
        builder.Services.AddScoped<DespachadorEnviosHandler>();
        builder.Services.AddHostedService<DespachadorEnviosServicio>(); // HU #15173: envíos programados
        builder.Services.AddSingleton<LimiteEnviarAhora>(); // HU #15174: tope de «Enviar ahora»
        builder.Services.AddScoped<EnviarAhoraHandler>();
        builder.Services.AddScoped<BackfillPlacas>();
        builder.Services.AddHostedService<BackfillPlacasServicio>(); // HU #15163: apagado salvo Iruc:Backfill:Placas=true
        builder.Services.AddHostedService<DespachadorAvisosServicio>(); // HU #14854: reintento en segundo plano
        builder.Services.AddHostedService<DespachadorAvisosRecargaServicio>(); // HU #15185
        // Compañías con IRUC encendido, de Identidad (EmpresasService). Sin dirección no hay lista: el selector lo informa.
        if (Uri.TryCreate(builder.Configuration[CompaniasPlataformaIdentidad.ClaveAddress], UriKind.Absolute, out var identidadUri))
        {
            builder.Services.AddFlitGrpcClient<EmpresasService.EmpresasServiceClient>(
                builder.Configuration, identidadUri, CompaniasPlataformaIdentidad.Scope, o => o.Deadline = TimeSpan.FromSeconds(15));
            builder.Services.AddScoped<ICompaniasPlataforma, CompaniasPlataformaIdentidad>();
        }
        else
        {
            builder.Services.AddSingleton<ICompaniasPlataforma, CompaniasNoConfiguradas>();
        }
        // Contador atómico de cupos en core-consultas (HU #14848). Sin dirección configurada no se reserva nada (falla cerrado).
        if (Uri.TryCreate(builder.Configuration[ContadorCuposGrpc.ClaveAddress], UriKind.Absolute, out var consultasUri))
        {
            builder.Services.AddFlitGrpcClient<CuposConsultaService.CuposConsultaServiceClient>(
                builder.Configuration, consultasUri, ContadorCuposGrpc.Scope, o => o.Deadline = TimeSpan.FromSeconds(5));
            builder.Services.AddScoped<IContadorCupos, ContadorCuposGrpc>();
            // Consultas externas (ADR-0065): core-consultas guarda la credencial de cada empresa y hace la llamada al proveedor.
            // Scope propio de consultas externas (core-consultas lo exige en ConsultaExternaService); no el de cupos.
            builder.Services.AddFlitGrpcClient<ConsultaExternaService.ConsultaExternaServiceClient>(
                builder.Configuration, consultasUri, ConsultaExternaGrpc.Scope, o => o.Deadline = TimeSpan.FromSeconds(25));
            builder.Services.AddScoped<IProveedorConsulta, ConsultaExternaGrpc>();
            builder.Services.AddScoped<IGuardaCredencialProveedor, ConsultaExternaGrpc>();
        }
        else
        {
            builder.Services.AddSingleton<IContadorCupos, ContadorCuposNoConfigurado>();
            builder.Services.AddSingleton<IProveedorConsulta, ConsultaExternaNoConfigurada>();
            builder.Services.AddSingleton<IGuardaCredencialProveedor, ConsultaExternaNoConfigurada>();
        }

        builder.Services.AddHttpClient<IProbadorConexion, ProbadorConexionHttp>(ProbadorConexionHttp.ClienteNombre, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(sp =>
                GuardaDestino.CrearHandler(sp.GetRequiredService<IConfiguration>().GetValue(GuardaDestino.ClavePermitirRedesPrivadas, false)));
        // Épica #14780 — gestión de clientes de API de IRUC: core-iruc llama a core-api con su token svc-iruc (scope propio).
        builder.Services.AddSingleton(sp => new ServiceTokenProvider(
            sp.GetRequiredService<IHttpClientFactory>(),
            Options.Create(builder.Configuration.GetSection("Platform:ServiceClient").Get<PlatformServiceClientOptions>() ?? new PlatformServiceClientOptions()),
            sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddHttpClient<IIntegracionesApi, IntegracionesApiCliente>(c =>
        {
            if (Uri.TryCreate(builder.Configuration[IntegracionesApiCliente.ClaveBaseUrl], UriKind.Absolute, out var coreApi))
            {
                c.BaseAddress = coreApi;
            }
        });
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
        app.UseFlitErrores(); // los errores no controlados responden sin detalle interno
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
        ProgramacionEndpoints.Map(app);
        IntegracionesIrucEndpoints.Map(app);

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
