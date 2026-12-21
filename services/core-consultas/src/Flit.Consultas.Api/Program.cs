using Flit.Api.Telemetry;
using Flit.Consultas.Api.Avisos;
using Flit.Consultas.Api.Configuracion;
using Flit.Consultas.Api.Grpc;
using Flit.Consultas.Api.Impuesto.Avisos;
using Flit.Infrastructure.Consultations.Avaluos;
using Flit.Modules.Consultas;
using Flit.Modules.Consultas.KyverumVerify;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Consultas.Api;
using Flit.Consultas.Api.Persistence;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Grpc;
using Flit.Platform.Sdk.Messaging;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Consultas.Api;

/// <summary>
/// core-consultas (consultas de servicio de plataforma, Epic #13316, HU #13340). REST en ASPNETCORE_URLS (solo salud por
/// ahora; lo que entra desde fuera de FLIT va por el gateway), gRPC en <see cref="ServicioSettings.GrpcPortKey"/> (red
/// interna, solo HTTP/2) y bus por la outbox/bandeja del SDK. Al arrancar aplica sus migraciones (solo su esquema).
/// </summary>
public static class Program
{
    public static async Task Main(string[] args)
    {
        var app = Build(args);
        if (ConsultaExternaDeIrucHabilitada(app.Configuration) && !HayLlaveDeCredencialExterna(app.Configuration))
            LlaveDeCredencialFaltante(app.Logger, null);
        await MigrateAsync(app).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
    }

    /// <param name="reemplazos">Solo pruebas: corre después de todo el registro, para reemplazar un servicio.</param>
    internal static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Action<IServiceCollection>? reemplazos = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        ServicioSettings.Validate(builder.Configuration);
        ProveedoresSettings.Validate(builder.Configuration); // HU #13347: modo real sin su secreto no arranca
        var grpcPort = builder.Configuration.GetValue<int>(ServicioSettings.GrpcPortKey);

        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateScopes = true;
            o.ValidateOnBuild = true;
        });
        builder.AddFlitTelemetry($"flit-core-{ServicioSettings.Codigo}");

        var connectionString = builder.Configuration.GetConnectionString("Servicio")!;
        builder.Services.AddDbContext<ConsultasDb>(o => ConsultasDb.Configure(o, connectionString));
        builder.Services.AddFlitPlatformAuthentication(builder.Configuration);
        builder.Services.AddAuthorization();
        var grpcServer = builder.Services.AddFlitGrpcServer()
            .RequireServiceToken<ConsultasGrpcService>(ConsultasGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas)
            .RequireServiceToken<ConsultasAdminGrpcService>(ConsultasAdminGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas)
            .RequireServiceToken<ValidacionIdentidadGrpcService>(ValidacionIdentidadGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas)
            .RequireServiceToken<Comparendos.FuentesComparendosGrpcService>(ConsultasGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas)
            .RequireServiceToken<RuntIntempo.RuntIntempoGrpcService>(ConsultasGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas);
        builder.Services.AddFlitOutbox<ConsultasDb>(builder.Configuration);

        // Épica #14780 (opción B): consulta al proveedor para IRUC. Encendida por defecto: una compañía habilitada consulta.
        // Se apaga solo con Consultas:ConsultaExterna:Habilitado=false. Sin la llave de cifrado el proceso arranca (el resto
        // de FLIT no depende de esto) y la consulta al proveedor no abre la credencial.
        if (ConsultaExternaDeIrucHabilitada(builder.Configuration))
        {
            builder.Services.AddSingleton<ConsultaExterna.ICifradorCredencialesExternas, ConsultaExterna.CifradorCredencialesExternas>();
            builder.Services.AddScoped<ConsultaExterna.IConsultaExternaRepositorio, ConsultaExterna.ConsultaExternaRepositorio>();
            builder.Services.AddScoped<ConsultaExterna.ConsultaExternaHandler>();
            builder.Services.AddScoped<ConsultaExterna.ConsultaExternaGrpcService>();
            builder.Services.AddHttpClient<ConsultaExterna.IEnvioProveedorExterno, ConsultaExterna.ProveedorExternoHttp>(
                    ConsultaExterna.ProveedorExternoHttp.ClienteNombre, c =>
                    {
                        c.Timeout = TimeSpan.FromSeconds(20);
                        c.MaxResponseContentBufferSize = 1024 * 1024;
                    })
                .ConfigurePrimaryHttpMessageHandler(sp =>
                    ConsultaExterna.GuardaDestinoExterno.CrearHandler(
                        sp.GetRequiredService<IConfiguration>().GetValue(ConsultaExterna.GuardaDestinoExterno.ClavePermitirRedesPrivadas, false)));
            grpcServer.RequireServiceToken<ConsultaExterna.ConsultaExternaGrpcService>(ConsultaExterna.ConsultaExternaGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas);
        }

        // Épica #14780 (HU #14848): contador atómico de cupos para IRUC. Encendido por defecto: sin él la consulta no reserva
        // cupo y responde 503. Se apaga solo con Consultas:Cupos:Habilitado=false.
        if (CuposDeIrucHabilitados(builder.Configuration))
        {
            builder.Services.AddScoped<Cupos.ContadorCupos>();
            builder.Services.AddScoped<Cupos.CuposGrpcService>();
            grpcServer.RequireServiceToken<Cupos.CuposGrpcService>(Cupos.CuposGrpcService.Scope, Flit.Api.Identity.ServiceAudiences.Consultas);
        }

        // HU #13343 (ADR-0065): los proveedores del módulo, con sus modos mock|real y credenciales (las mismas claves de
        // configuración que core-api), y los puentes sobre el esquema propio.
        builder.Services.TryAddSingleton(TimeProvider.System);
        ConsultasModuleExtensions.ConfigureKyverumRunt(builder.Services, builder.Configuration);
        builder.Services.AddConsultationProviders(builder.Configuration);
        builder.Services.AddClientesDeDocumentos(builder.Configuration); // HU #13348: impronta, RUES y RUNT crudo
        builder.Services.AddScoped<IConsultationTenantOverrideProvider, ConsultasTenantOverrideProvider>();
        builder.Services.AddSingleton<IFuenteContingenciaRunt, FuenteContingenciaRuntDb>();
        builder.Services.AddSingleton<ContingenciaRuntVigente>(); // Épica #14644 (HU #14647): contingencia de proveedor RUNT, con caché corta
        builder.Services.AddScoped<IAvaluoProviderPolicy, ConsultasAvaluoPolicy>();
        builder.Services.AddScoped<IAvaluoMockValueSource, ValoresMockDeAvaluo>(); // HU #13348
        builder.Services.AddScoped<ConsumoRecorder>(); // HU #13345

        // HU #13876 (ADR-0075): los trabajos del diagnóstico llegan por el bus y se atienden con los mismos *Core de los servicios
        // gRPC (registrados en el contenedor para que el ejecutor los use con el llamador del sobre). Dos colas con su propio
        // consumidor (lotes y Express, D1/brecha 3), solo para mensajes que publicó el usuario «diagnostico» del broker (Q3 = 3a).
        // HU #13727 (U3 = a): la simulación de LOCAL y DEV vive aquí; en otro ambiente el servicio no arranca con ella.
        var consumidores = Bus.OpcionesConsumidoresDiagnostico.Desde(builder.Configuration);
        builder.Services.AddSingleton(consumidores);
        builder.Services.AddSingleton(Simulacion.OpcionesSimulacion.Desde(builder.Configuration));
        builder.Services.AddSingleton<Simulacion.SimuladorConsultas>();
        builder.Services.AddScoped<ConsultasGrpcService>();
        builder.Services.AddScoped<RuntIntempo.RuntIntempoGrpcService>();
        builder.Services.AddScoped<Bus.EjecutorTrabajo>();
        builder.Services.AddScoped<Bus.PublicadorResultado>();
        builder.Services.AddFlitConsumer<ConsultasDb, Bus.ConsumidorTrabajosLote, Bus.TrabajoConsultaDiagnostico>(
            builder.Configuration, Bus.TrabajoConsultaDiagnostico.ColaLote, ServicioSettings.Codigo, [Bus.TrabajoConsultaDiagnostico.Patron(esExpress: false)],
            o => consumidores.Lote.Aplicar(o, consumidores.ProductoresPermitidos));
        builder.Services.AddFlitConsumer<ConsultasDb, Bus.ConsumidorTrabajosExpress, Bus.TrabajoConsultaDiagnostico>(
            builder.Configuration, Bus.TrabajoConsultaDiagnostico.ColaExpress, ServicioSettings.Codigo, [Bus.TrabajoConsultaDiagnostico.Patron(esExpress: true)],
            o => consumidores.Express.Aplicar(o, consumidores.ProductoresPermitidos));
        builder.Services.AddFlitConsumer<ConsultasDb, Bus.ConsumidorTrabajosImpuesto, Bus.TrabajoConsultaDiagnostico>(
            builder.Configuration, Bus.TrabajoConsultaDiagnostico.ColaImpuesto, ServicioSettings.Codigo, [Bus.TrabajoConsultaDiagnostico.PatronImpuesto(esExpress: false)],
            o => consumidores.Impuesto.Aplicar(o, consumidores.ProductoresPermitidos));
        builder.Services.AddFlitConsumer<ConsultasDb, Bus.ConsumidorTrabajosImpuestoExpress, Bus.TrabajoConsultaDiagnostico>(
            builder.Configuration, Bus.TrabajoConsultaDiagnostico.ColaImpuestoExpress, ServicioSettings.Codigo, [Bus.TrabajoConsultaDiagnostico.PatronImpuesto(esExpress: true)],
            o => consumidores.ImpuestoExpress.Aplicar(o, consumidores.ProductoresPermitidos));
        // Enmienda Q-RUNT (ADR-0075): el RUNT de vehículo de los lotes en su cola, para que el limitador de Intempo no retenga los
        // espacios del Lote. El consumidor Lote sigue atendiendo los RUNT que quedaron en consultas.diagnostico.
        builder.Services.AddFlitConsumer<ConsultasDb, Bus.ConsumidorTrabajosRunt, Bus.TrabajoConsultaDiagnostico>(
            builder.Configuration, Bus.TrabajoConsultaDiagnostico.ColaRunt, ServicioSettings.Codigo, [Bus.TrabajoConsultaDiagnostico.PatronRunt()],
            o => consumidores.Runt.Aplicar(o, consumidores.ProductoresPermitidos));

        // HU #13520: fuentes de Gestión de Comparendos (separadas de ConsultarMultas). Verifik SIMIT con las mismas
        // credenciales de Trámites; el simulado solo en DEV (Development o Consultations:ComparendosSimulados=true).
        builder.Services.AddHttpClient(Comparendos.ProveedorVerifikSimit.HttpClientName, (sp, c) =>
        {
            var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Flit.Infrastructure.Consultations.VerifikOptions>>().Value;
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
        });
        builder.Services.AddScoped<Comparendos.IProveedorComparendos, Comparendos.ProveedorVerifikSimit>();
        builder.Services.AddScoped<Comparendos.IProveedorResoluciones>(sp => (Comparendos.ProveedorVerifikSimit)sp.GetServices<Comparendos.IProveedorComparendos>().First(p => p is Comparendos.ProveedorVerifikSimit));
        // SmartCloud = los SOAP del SIMIT y la API municipal, con el contrato del BackCrudSmartCloud de V1 (HU #13465-#13467).
        var smartCloud = Comparendos.SmartCloudOpciones.Desde(builder.Configuration);
        // SMARTCLOUD_PROXY_URL: proxy solo para los clientes del SIMIT, este y el de FCM (en PDN, flit-egress de la 177; ver SmartCloudOpciones).
        builder.Services.AddHttpClient(Comparendos.ProveedorSmartCloud.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(smartCloud.TimeoutSegundos))
            .ConfigurePrimaryHttpMessageHandler(smartCloud.CrearManejador);
        builder.Services.AddSingleton<Comparendos.IProveedorComparendos>(sp => new Comparendos.ProveedorSmartCloud(sp.GetRequiredService<IHttpClientFactory>(), smartCloud));
        var fcmHabilitado = builder.Configuration.GetValue<bool>("Comparendos:Fcm:Habilitado");
        if (fcmHabilitado)
        {
            builder.Services.AddHttpClient(Comparendos.ConexionEstadoCuentaFcmHttp.HttpClientName, c =>
            {
                c.Timeout = Timeout.InfiniteTimeSpan;
                c.DefaultRequestHeaders.Add("Origin", "https://www.fcm.org.co");
                c.DefaultRequestHeaders.Referrer = new Uri("https://www.fcm.org.co/");
                c.DefaultRequestHeaders.UserAgent.ParseAdd("Flit-Comparendos/1.0");
                c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            }).ConfigurePrimaryHttpMessageHandler(() =>
            {
                // Mismo WAF del SIMIT que SmartCloud: en PDN sale por el mismo proxy (SMARTCLOUD_PROXY_URL).
                var manejador = smartCloud.CrearManejador();
                manejador.AllowAutoRedirect = false;
                manejador.UseCookies = false;
                return manejador;
            });
            builder.Services.AddSingleton<Comparendos.IConexionEstadoCuentaFcm>(sp =>
                new Comparendos.ConexionEstadoCuentaFcmHttp(sp.GetRequiredService<IHttpClientFactory>(), TimeProvider.System));
        }
        else
        {
            builder.Services.AddSingleton<Comparendos.IConexionEstadoCuentaFcm, Comparendos.ConexionEstadoCuentaFcmNoDisponible>();
        }

        builder.Services.AddSingleton<Comparendos.IProveedorComparendos>(sp => new Comparendos.ProveedorFcmSimit(
            sp.GetRequiredService<Comparendos.IConexionEstadoCuentaFcm>(), fcmHabilitado));
        var municipal = Comparendos.MunicipalOpciones.Desde(builder.Configuration);
        builder.Services.AddHttpClient(Comparendos.ProveedorMunicipal.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(municipal.TimeoutSegundos));
        builder.Services.AddSingleton<Comparendos.IProveedorComparendos>(sp => new Comparendos.ProveedorMunicipal(sp.GetRequiredService<IHttpClientFactory>(), municipal));
        // HU #13712: API de contratos de Renting (mismo APIM, certificado y login que el canal de correo de Renting).
        var renting = Comparendos.RentingContratosOpciones.Desde(builder.Configuration);
        var (certificadoRenting, motivoCertificado) = renting.AbrirCertificado();
        builder.Services.AddHttpClient(Comparendos.ProveedorContratosRenting.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(renting.TimeoutSegundos))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                SslOptions = { ClientCertificates = certificadoRenting is null ? null : new System.Security.Cryptography.X509Certificates.X509Certificate2Collection(certificadoRenting) },
            });
        builder.Services.AddSingleton(sp => new Comparendos.ProveedorContratosRenting(sp.GetRequiredService<IHttpClientFactory>(), renting, motivoCertificado,
            sp.GetRequiredService<TimeProvider>()));
        // HU #13876 (F10-H4): RUNT por Intempo (API nativa, sin autenticación). Sin INTEMPO_API_BASE_URL queda no conectado
        // (FailedPrecondition con el nombre de la variable) y el servicio arranca igual.
        var intempo = RuntIntempo.IntempoOpciones.Desde(builder.Configuration);
        builder.Services.AddHttpClient(RuntIntempo.ProveedorRuntIntempo.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(intempo.TimeoutSegundos));
        // HU #14752 (D5 = a): tope hacia Intempo por instancia (1 concurrente y 4 por segundo por defecto), para el bus y el gRPC.
        builder.Services.AddSingleton(sp => new RuntIntempo.LimitadorIntempo(intempo));
        builder.Services.AddSingleton(sp => new RuntIntempo.ProveedorRuntIntempo(sp.GetRequiredService<IHttpClientFactory>(), intempo,
            sp.GetRequiredService<RuntIntempo.LimitadorIntempo>(), sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<RuntIntempo.ProveedorRuntIntempo>>()));
        var impuesto = Impuesto.OpcionesImpuesto.Desde(builder.Configuration);
        builder.Services.AddSingleton(impuesto);
        builder.Services.AddMemoryCache();
        builder.Services.AddHttpClient(Impuesto.TransporteImpuestoHttp.HttpClientName, c =>
            c.Timeout = TimeSpan.FromSeconds(Impuesto.OpcionesImpuesto.TimeoutPeticionSegundos));
        builder.Services.AddSingleton<Impuesto.ISeguimientoImpuesto, Impuesto.SeguimientoImpuestoBd>();
        builder.Services.AddSingleton<Impuesto.ITransporteImpuesto>(sp =>
        {
            var simulacion = sp.GetRequiredService<Simulacion.OpcionesSimulacion>();
            if (simulacion.Simula(Bus.FuentesBus.Impuesto))
                return new Impuesto.TransporteImpuestoSimulado();
            return new Impuesto.TransporteImpuestoHttp(
                sp.GetRequiredService<IHttpClientFactory>(), impuesto, sp.GetRequiredService<ILogger<Impuesto.TransporteImpuestoHttp>>());
        });
        if (impuesto.IdentidadAddress is not null)
        {
            builder.Services.AddFlitGrpcClient<Flit.Identidad.Grpc.V1.CredencialesProductoService.CredencialesProductoServiceClient>(
                builder.Configuration, impuesto.IdentidadAddress, Impuesto.Credencial.FuenteCredencialImpuestoPlataforma.Scope,
                o => o.Deadline = TimeSpan.FromSeconds(5));
            builder.Services.AddSingleton<Impuesto.Credencial.FuenteCredencialImpuestoPlataforma>();
        }

        builder.Services.AddSingleton<Impuesto.IFuenteCredencialImpuesto>(sp =>
        {
            var simulacion = sp.GetRequiredService<Simulacion.OpcionesSimulacion>();
            if (simulacion.Simula(Bus.FuentesBus.Impuesto) || impuesto.IdentidadAddress is null)
                return new Impuesto.Credencial.FuenteCredencialImpuestoSimulada();
            return sp.GetRequiredService<Impuesto.Credencial.FuenteCredencialImpuestoPlataforma>();
        });
        builder.Services.AddScoped<Impuesto.CatalogoDepartamentosImpuesto>();
        builder.Services.AddScoped<Impuesto.ICatalogoDepartamentosImpuesto>(sp => sp.GetRequiredService<Impuesto.CatalogoDepartamentosImpuesto>());

        // HU #14711: aviso del proveedor de impuesto. callbackUrl con token opaco por empresa (Consultas:Impuesto:AvisoBaseUrl y
        // AvisoTokenKey), secreto del webhook por gRPC con su scope propio, receptor POST /api/v1/impuesto/avisos/{token} con límites,
        // deduplicación en el esquema propio (purga a 7 días) y buzón en memoria hacia el sondeo, que sigue de respaldo.
        builder.Services.AddSingleton(Impuesto.Avisos.OpcionesAvisoImpuesto.Desde(builder.Configuration));
        if (impuesto.IdentidadAddress is not null)
        {
            builder.Services.AddFlitGrpcClient<Impuesto.Avisos.ClienteSecretoWebhookImpuesto>(
                builder.Configuration, impuesto.IdentidadAddress, Impuesto.Avisos.FuenteSecretoWebhookImpuesto.Scope,
                o => o.Deadline = TimeSpan.FromSeconds(5));
            builder.Services.AddSingleton<Impuesto.Avisos.FuenteSecretoWebhookImpuesto>();
        }

        builder.Services.AddSingleton<Impuesto.Avisos.IFuenteSecretoWebhookImpuesto>(sp =>
        {
            var simulacion = sp.GetRequiredService<Simulacion.OpcionesSimulacion>();
            if (simulacion.Simula(Bus.FuentesBus.Impuesto) || impuesto.IdentidadAddress is null)
                return new Impuesto.Avisos.FuenteSecretoWebhookImpuestoSimulada();
            return sp.GetRequiredService<Impuesto.Avisos.FuenteSecretoWebhookImpuesto>();
        });
        // N-1: el aviso no recogido vence con el presupuesto máximo del sondeo más el margen, no a los 10 min.
        builder.Services.AddSingleton(sp => new Impuesto.Avisos.BuzonAvisosImpuesto(
            sp.GetRequiredService<TimeProvider>(), Impuesto.Avisos.BuzonAvisosImpuesto.RetencionPara(impuesto.TimeoutSegundos)));
        builder.Services.AddSingleton<Impuesto.Avisos.CallbackAvisoImpuesto>();
        builder.Services.AddSingleton<Impuesto.Avisos.IRegistroAvisosImpuesto, Impuesto.Avisos.RegistroAvisosImpuestoBd>();
        builder.Services.AddSingleton<Impuesto.Avisos.ProcesadorAvisoImpuesto>();
        builder.Services.AddHostedService<Impuesto.Avisos.PurgaAvisosImpuesto>();
        builder.Services.AddLimitesAvisosImpuesto();
        builder.Services.AddScoped(sp =>
        {
            var simulacion = sp.GetRequiredService<Simulacion.OpcionesSimulacion>();
            var plan = simulacion.Simula(Bus.FuentesBus.Impuesto)
                ? Impuesto.PlanSondeoImpuesto.Simulado(impuesto.PresupuestoSimuladoSegundos)
                : Impuesto.PlanSondeoImpuesto.Real(impuesto.TimeoutSegundos);
            return new Impuesto.ProveedorImpuesto(
                sp.GetRequiredService<Impuesto.ITransporteImpuesto>(),
                sp.GetRequiredService<Impuesto.OpcionesImpuesto>(),
                sp.GetRequiredService<Impuesto.ICatalogoDepartamentosImpuesto>(),
                sp.GetRequiredService<Impuesto.IFuenteCredencialImpuesto>(),
                sp.GetRequiredService<Impuesto.ISeguimientoImpuesto>(),
                plan,
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<Impuesto.ProveedorImpuesto>>(),
                sp.GetRequiredService<Impuesto.Avisos.CallbackAvisoImpuesto>(),
                sp.GetRequiredService<Impuesto.Avisos.BuzonAvisosImpuesto>());
        });
        var simulados = bool.TryParse(builder.Configuration["Consultations:ComparendosSimulados"], out var sim) ? sim : builder.Environment.IsDevelopment();
        builder.Services.AddSingleton<Comparendos.IProveedorComparendos>(sp => new Comparendos.ProveedorSimulado(sp.GetRequiredService<TimeProvider>(), simulados));

        // HU #13351 (ADR-0065 §6-7): Kyverum Verify por Consultas. Mismas variables que core-api (la de entorno primero);
        // KYVERUM_WEBHOOK_CALLBACK_URL apunta al receptor de Consultas (AvisosKyverumEndpoints.Ruta sin el id). Las llaves
        // de Data Protection que cifran los secretos de los avisos viven en el esquema propio.
        string? EnvPrimero(string key, string env) =>
            Environment.GetEnvironmentVariable(env) is { Length: > 0 } v ? v : builder.Configuration[key];
        builder.Services.AddKyverumVerifyClients(o =>
        {
            o.BaseUrl = EnvPrimero("Kyverum:BaseUrl", "KYVERUM_BASE_URL") ?? "https://verify.kyverum.com";
            o.ApiKey = EnvPrimero("Kyverum:ApiKey", "KYVERUM_API_KEY") ?? "";
            o.AuthScheme = EnvPrimero("Kyverum:AuthScheme", "KYVERUM_AUTH_SCHEME") ?? "Bearer";
            o.TimeoutSeconds = int.TryParse(EnvPrimero("Kyverum:TimeoutSeconds", "KYVERUM_TIMEOUT_SECONDS"), out var t) ? t : 30;
            o.WebhookCallbackUrl = EnvPrimero("Kyverum:WebhookCallbackUrl", "KYVERUM_WEBHOOK_CALLBACK_URL") ?? "";
        });
        builder.Services.AddDataProtection()
            .PersistKeysToDbContext<ConsultasDb>()
            .SetApplicationName($"flit-core-{ServicioSettings.Codigo}");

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

        reemplazos?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseFlitCorrelationId();
        app.UseFlitErrores(); // los errores no controlados responden sin detalle interno
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter(); // HU #14711: solo lo usa el receptor de avisos del impuesto

        app.MapGet("/health", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
        app.MapGet("/health/ready", async (ConsultasDb db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            && !(await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false)).Any()
                ? Results.Ok(new { status = "ready" })
                : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();

        // gRPC solo en su puerto: los servicios gRPC del dominio se mapean aquí con .RequireHost(grpcHost).
        var grpcHost = $"*:{grpcPort}";
        app.MapGrpcService<ConsultasGrpcService>().RequireHost(grpcHost);
        app.MapGrpcService<ConsultasAdminGrpcService>().RequireHost(grpcHost);
        app.MapGrpcService<ValidacionIdentidadGrpcService>().RequireHost(grpcHost);
        app.MapGrpcService<Comparendos.FuentesComparendosGrpcService>().RequireHost(grpcHost);
        app.MapGrpcService<RuntIntempo.RuntIntempoGrpcService>().RequireHost(grpcHost);
        if (ConsultaExternaDeIrucHabilitada(app.Configuration))
            app.MapGrpcService<ConsultaExterna.ConsultaExternaGrpcService>().RequireHost(grpcHost); // Épica #14780, opción B
        if (CuposDeIrucHabilitados(app.Configuration))
            app.MapGrpcService<Cupos.CuposGrpcService>().RequireHost(grpcHost); // HU #14848
        app.MapAvisosKyverum(); // HU #13351: receptor público de avisos (lo expone el gateway)
        app.MapAvisosImpuesto(); // HU #14711: receptor público del aviso del proveedor de impuesto (lo expone el gateway)
        app.MapFlitGrpcPlatform(app.Environment, grpcHost);
        return app;
    }

    private static readonly Action<ILogger, Exception?> LlaveDeCredencialFaltante =
        LoggerMessage.Define(LogLevel.Warning, new EventId(14865, "IrucSinLlaveDeCredencial"),
            "IRUC: la consulta al proveedor está encendida y falta Consultas__Credenciales__Llaves__1 (base64 de 32 bytes). Sin esa llave no se abre la credencial del proveedor.");

    /// <summary>Cupo de IRUC. Nace encendido: sin contador la consulta de una compañía habilitada responde 503.</summary>
    internal static bool CuposDeIrucHabilitados(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue(Cupos.ContadorCupos.ClaveHabilitado, true);
    }

    /// <summary>Llamada al proveedor de IRUC. Nace encendida. <c>false</c> la apaga.</summary>
    internal static bool ConsultaExternaDeIrucHabilitada(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue(ConsultaExterna.ConsultaExternaFlags.ClaveHabilitado, true);
    }

    /// <summary>Hay al menos una llave de cifrado de credenciales de proveedor. El valor no se lee aquí.</summary>
    internal static bool HayLlaveDeCredencialExterna(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetSection(ConsultaExterna.CifradorCredencialesExternas.SeccionLlaves).GetChildren()
            .Any(c => !string.IsNullOrWhiteSpace(c.Value));
    }

    /// <summary>Aplica las migraciones pendientes del esquema del servicio (EF las serializa entre réplicas).</summary>
    internal static async Task MigrateAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.GetValue("Servicio:MigrateOnStartup", true))
            return;

        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ConsultasDb>().Database.MigrateAsync().ConfigureAwait(false);
    }
}

/// <summary>Tipo de referencia del ensamblado para <c>WebApplicationFactory</c> (Program es estático).</summary>
public sealed class ConsultasApiEntryPoint;
