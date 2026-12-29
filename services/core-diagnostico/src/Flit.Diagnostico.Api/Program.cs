using Flit.Api.Telemetry;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos;
using Flit.Diagnostico.Api.Modulos.Dictamen;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Platform.Sdk.Authentication;
using Flit.Platform.Sdk.Grpc;
using Flit.Platform.Sdk.IaConsumo;
using Flit.Platform.Sdk.Messaging;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Diagnostico.Api;

/// <summary>
/// core-diagnostico: Diagnóstico Vehicular de la FLIT Suite (HU #13721, generado con la plantilla flit-servicio). REST en
/// ASPNETCORE_URLS bajo <see cref="Prefijo"/> (la app web llega por el gateway con el token del producto), gRPC en
/// <see cref="ServicioSettings.GrpcPortKey"/> (red interna, solo HTTP/2) y bus por la outbox/bandeja del SDK. Al arrancar
/// aplica sus migraciones (solo su esquema) y registra su manifiesto de permisos en la plataforma (HU #13724).
/// </summary>
public static class Program
{
    public const string Prefijo = "/api/v1/diagnostico";

    public static async Task<int> Main(string[] args)
    {
        // HU #14582 (H-A3): `backfill-cambio-propietario --empresa <uuid> [--lote n]` corre el backfill y sale, sin arrancar el host
        // ni migrar (lo lanza infra por ambiente, con la configuración del servicio por variables de entorno). Un argumento inválido
        // escribe el uso por stderr y sale con 2, sin traza.
        if (Modulos.Trabajos.ComandoBackfillCambioPropietario.EsComando(args))
            return await Modulos.Trabajos.ComandoBackfillCambioPropietario.CorrerAsync(args, () => Build([]), Console.Error, CancellationToken.None).ConfigureAwait(false);

        var app = Build(args);
        await MigrateAsync(app).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
        return 0;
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
        builder.Services.AddDbContext<DiagnosticoDb>(o => DiagnosticoDb.Configure(o, connectionString));
        builder.Services.AddFlitPlatformAuthentication(builder.Configuration);
        // HU #13727 (ADR-0075): la empresa del scope decora la del token; los trabajos en segundo plano la fijan con Fijar.
        builder.Services.AddEmpresaDelTrabajo();
        builder.Services.AddAutorizacionDiagnostico();
        // HU #13728: auditoría de cada lectura entre compañías del backoffice (diagnostico.lecturas_backoffice).
        builder.Services.AddScoped<Modulos.Comun.AuditoriaLecturaBackoffice>();
        // HU #13741: configuración en dos niveles (operativa de la compañía y contrato del backoffice).
        builder.Services.AddSingleton<Modulos.Configuracion.DisponibilidadFuentes>();
        builder.Services.AddScoped<Modulos.Configuracion.ServicioConfiguracion>();
        builder.Services.AddSuscripcionDiagnostico(builder.Configuration);
        // HU #13742: catálogo de tipos de trámite por el gRPC de catálogos de core-api (token de svc-diagnostico).
        Modulos.Catalogos.TiposTramiteEndpoints.AddCatalogoTiposTramite(builder.Services, builder.Configuration);
        // HU #13750: crear y editar la cabecera del diagnóstico.
        builder.Services.AddScoped<Modulos.Diagnosticos.ServicioCabecera>();
        // HU #13845: listado de diagnósticos de la compañía con filtros, visibilidad y nombre del creador.
        Modulos.Diagnosticos.DiagnosticosEndpoints.AddListadoDiagnosticos(builder.Services);
        // HU #13751: Data Protection con el anillo en la base cifrado con el certificado de la configuración (fail-closed),
        // confirmación de los vehículos del lote.
        builder.Services.AddProteccionDocumentos(builder.Configuration);
        builder.Services.AddScoped<Modulos.Vehiculos.ServicioConfirmacionVehiculos>();
        // HU #13727 (ADR-0075): motor de consultas por RabbitMQ (encolador, publicador de celdas y consumidor de resultados).
        builder.Services.AddMotorConsultas(builder.Configuration);
        // HU #13753: Diagnóstico Express (cabecera + un vehículo en una transacción) y su estimado de vista previa.
        builder.Services.AddScoped<Modulos.Express.ServicioExpress>();
        // HU #14582 (SP-5, B-6, DM-2): límites de solicitudes de Express, confirmación e invitaciones (429 DEMASIADAS_SOLICITUDES)
        // y la auditoría de sondeo de declaraciones de propietario por placa y día.
        builder.Services.AddLimitesSolicitudes(builder.Configuration);
        builder.Services.AddScoped<Modulos.Vehiculos.AuditoriaSondeoPropietario>();
        // HU #13743: tablero del lote (grilla incremental, cierre del panel e historial de estados).
        Modulos.Tablero.EndpointsTablero.AddTablero(builder.Services);
        // Feature B (Oleada 5): generador de los PDF de tracking (sin estado).
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton<
            Modulos.Reportes.Tracking.IDocumentoPdfGenerador, Modulos.Reportes.Tracking.DocumentoPdfGenerador>(builder.Services);
        // HU #14576 (ADR-0087): saneamiento del cliente (marcar, desmarcar, masivo y detalle).
        Modulos.Saneamiento.SaneamientoEndpoints.AddSaneamiento(builder.Services);
        // Punto 4 (ADR-0084): «Crear trámite» individual, apagado por defecto (Diagnostico:Derivacion:Habilitada).
        Modulos.Derivacion.DerivacionEndpoints.AddDerivacion(builder.Services, builder.Configuration);
        // HU #14959 (D5, D8): contactos de liquidación del impuesto en core-impuestos (Diagnostico:Impuestos:Address, scope platform.impuestos).
        Modulos.Configuracion.ContactosImpuestoPlataforma.AddContactosImpuesto(builder.Services, builder.Configuration);
        // HU #13746: reproceso de una celda en ERROR (POST /consultas/{cid}/reprocesar).
        Modulos.Consultas.EndpointsReproceso.AddReproceso(builder.Services);
        Modulos.Consultas.EndpointsImpuesto.AddConsultasImpuesto(builder.Services);
        // HU #13800: llenado manual de una celda en ERROR desde el backoffice (PUT /backoffice/consultas/{cid}/manual).
        Modulos.Backoffice.LlenadoManualEndpoints.AddLlenadoManual(builder.Services);
        // HU #14579 (ADR-0088): reportes con PII de la compañía y, aparte, los del backoffice (consumo y restricción de {tipo}); las
        // estadísticas no registran servicios (calculadora estática).
        Modulos.Reportes.Catalogo.ReportesRegistro.AddReportesCatalogo(builder.Services, builder.Configuration);
        Modulos.Backoffice.ReportesBackofficeEndpoints.AddServicios(builder.Services);
        // HU #13861 (ADR-0075): lo que sigue en línea con core-consultas, la réplica de departamentos con impuesto.
        builder.Services.AddFuentesConsultas(builder.Configuration);
        // HU #13846: almacén de archivos (file-manager; sin él ni la bandera de pruebas, no arranca) y registro de evidencias con huella.
        builder.Services.AddEvidencias(builder.Configuration);
        // Épica #12678 (sin HU nueva): redactor con llave propia. El interruptor de emergencia es el de la HU #13741.
        builder.Services.AddRedactorDictamen(builder.Configuration);
        builder.Services.AddFlitGrpcServer();
        builder.Services.AddFlitOutbox<DiagnosticoDb>(builder.Configuration);
        // Contrato ia-consumo v1 (ADR-0090): cada llamada del redactor queda en diagnostico.ia_consumo_log.
        builder.Services.AddFlitIaConsumo<DiagnosticoDb>(builder.Configuration, aplicativo: "flit", servicio: "core-diagnostico");
        // HU #14587 (ADR-0089): usuarios de Diagnóstico delegados en el gRPC de core-api (mismo Diagnostico:Tramites:Address).
        Modulos.Usuarios.UsuariosEndpoints.AddUsuarios(builder.Services, builder.Configuration);
        builder.Services.AddExceptionHandler<ManejadorReglas>();
        builder.Services.AddExceptionHandler<Modulos.Usuarios.ManejadorReglasUsuarios>();
        builder.Services.AddProblemDetails();
        AddTokensDeServicio(builder.Services, builder.Configuration);
        builder.Services.AddHttpClient(RegistroManifiesto.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
        if (builder.Configuration.GetValue("Diagnostico:Plataforma:RegistrarManifiesto", true))
            builder.Services.AddHostedService<RegistroManifiesto>();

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
        // Punto 5 (2026-11-11): un código sin rótulo de negocio deja aviso en el log técnico (sin datos de personas).
        // Se suelta al detenerse: el estático no debe sobrevivir a la fábrica de logs de este host.
        var soltarRotulos = RotulosDiagnostico.Conectar(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Flit.Diagnostico.Rotulos"));
        app.Lifetime.ApplicationStopping.Register(soltarRotulos);
        app.UseExceptionHandler();
        app.UseFlitCorrelationId();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        // HU #14872 H-01b: corte por suspensión de producto antes del guard de suscripción.
        app.UseGuardSesionProducto(Prefijo);
        // HU #13726: toda ruta de negocio verifica la suscripción de la compañía del token (fail-closed); /health* queda fuera.
        app.UseGuardSuscripcion(Prefijo);

        app.MapGet("/health", () => Results.Ok(new { status = "alive" })).AllowAnonymous();
        app.MapGet("/health/ready", async (DiagnosticoDb db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            && !(await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false)).Any()
                ? Results.Ok(new { status = "ready" })
                : Results.Json(new { status = "not_ready" }, statusCode: StatusCodes.Status503ServiceUnavailable)).AllowAnonymous();

        // Rutas de negocio: todo lo que cuelga del prefijo exige un token del producto (audiencia diagnostico). Cada módulo
        // se mapea en Modulos.MapModulosDiagnostico; lo que todavía no existe responde 404 a quien sí está autenticado.
        app.MapModulosDiagnostico(Prefijo);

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
        await scope.ServiceProvider.GetRequiredService<DiagnosticoDb>().Database.MigrateAsync().ConfigureAwait(false);
    }

    /// <summary>Tokens de servicio de svc-diagnostico para el manifiesto (mismo registro que hace el SDK para sus clientes gRPC).</summary>
    private static void AddTokensDeServicio(IServiceCollection services, ConfigurationManager configuration)
    {
        services.Configure<PlatformServiceClientOptions>(configuration.GetSection(PlatformServiceClientOptions.SectionName));
        services.AddHttpClient(ServiceTokenProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ServiceTokenProvider>();
    }
}

/// <summary>Tipo de referencia del ensamblado para <c>WebApplicationFactory</c> (Program es estático).</summary>
public sealed class DiagnosticoApiEntryPoint;
