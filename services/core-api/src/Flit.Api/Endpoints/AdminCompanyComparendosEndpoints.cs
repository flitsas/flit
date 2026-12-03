using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Flit.Admin.Domain.Companies.Settings;
using Flit.Api.Authorization;
using Flit.Api.Comparendos;
using Flit.Api.Endpoints.Analytics;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// Administración de Comparendos desde la ficha de la compañía en Trámites (HU #14778, Feature #14766, Épica #12553, ADR-0094).
/// SOLO el Super Admin de FLIT (<see cref="AdminAuthorization.SuperAdminPolicy"/>: cualquier otro rol recibe 403). Es una fachada
/// delgada: cada ruta replica 1:1 una de core-comparendos (<c>/admin/empresas/{empresa}/monitoreo/nits</c> y
/// <c>/admin/empresas/{empresa}/consultas</c>), con los MISMOS cuerpos JSON (camelCase), códigos HTTP y <c>{ code, error }</c> en los
/// errores de negocio; los datos siguen en core-comparendos y el usuario de Trámites viaja para su auditoría. Sin el producto en la
/// empresa: 422 <c>PRODUCTO_NO_HABILITADO</c>. Comparendos caído o sin configurar: 503 <c>comparendos_unavailable</c>.
/// </summary>
public static partial class AdminCompanyComparendosEndpoints
{
    public const string BasePath = "/api/v1/admin/companies/{tenantId:guid}/comparendos";
    public const string ProductNotEnabledCode = "PRODUCTO_NO_HABILITADO";
    public const string UnavailableCode = DashboardActiveModulesEndpoints.ComparendosUnavailableCode;

    private const int MaxBodyBytes = 32 * 1024;

    public static IEndpointRouteBuilder MapAdminCompanyComparendosEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup(BasePath)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
            .WithTags("Admin · Compañías · Comparendos");

        group.MapGet("/nits", ListNitsAsync)
            .WithName("AdminCompanyComparendosNitsList")
            .WithSummary("NITs monitoreados de la compañía en Comparendos (query buscar, activo)");
        group.MapPost("/nits", CreateNitAsync)
            .WithName("AdminCompanyComparendosNitsCreate")
            .WithSummary("Registra un NIT (o documento) a monitorear, o reactiva uno dado de baja");
        group.MapPatch("/nits/{id:guid}", UpdateNitAsync)
            .WithName("AdminCompanyComparendosNitsUpdate")
            .WithSummary("Activa o desactiva un NIT y/o cambia su titular");
        group.MapDelete("/nits/{id:guid}", DeleteNitAsync)
            .WithName("AdminCompanyComparendosNitsDelete")
            .WithSummary("Baja lógica de un NIT: deja de consultarse y de listarse; conserva el historial");
        group.MapGet("/consultas", GetQueriesAsync)
            .WithName("AdminCompanyComparendosQueriesGet")
            .WithSummary("Agenda de consultas de la compañía: canales, estado y proveedores disponibles");
        group.MapPut("/consultas/canales/{canal}", SaveChannelAsync)
            .WithName("AdminCompanyComparendosQueriesSaveChannel")
            .WithSummary("Guarda un canal de consulta: encendido, proveedor y agenda");
        group.MapPost("/consultas/activar", ActivateQueriesAsync)
            .WithName("AdminCompanyComparendosQueriesActivate")
            .WithSummary("Activa la configuración de consultas de la compañía");
        group.MapPost("/consultas/pausar", PauseQueriesAsync)
            .WithName("AdminCompanyComparendosQueriesPause")
            .WithSummary("Pausa la configuración de consultas de la compañía");
        return app;
    }

    private static Task<IResult> ListNitsAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct,
        [FromQuery] string? buscar = null, [FromQuery] bool? activo = null) =>
        RunAsync(tenantId, http, products, logs, actor => client.ListarNitsAsync(tenantId, actor, buscar, activo, ct), ct);

    private static Task<IResult> CreateNitAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunWithBodyAsync(tenantId, http, products, logs, (actor, body) => client.CrearNitAsync(tenantId, actor, body, ct), ct);

    private static Task<IResult> UpdateNitAsync(
        Guid tenantId, Guid id, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunWithBodyAsync(tenantId, http, products, logs, (actor, body) => client.EditarNitAsync(tenantId, actor, id, body, ct), ct);

    private static Task<IResult> DeleteNitAsync(
        Guid tenantId, Guid id, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunAsync(tenantId, http, products, logs, actor => client.EliminarNitAsync(tenantId, actor, id, ct), ct);

    private static Task<IResult> GetQueriesAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunAsync(tenantId, http, products, logs, actor => client.ObtenerConsultasAsync(tenantId, actor, ct), ct);

    private static Task<IResult> SaveChannelAsync(
        Guid tenantId, string canal, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunWithBodyAsync(tenantId, http, products, logs, (actor, body) => client.GuardarCanalConsultaAsync(tenantId, actor, canal, body, ct), ct);

    private static Task<IResult> ActivateQueriesAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunAsync(tenantId, http, products, logs, actor => client.ActivarConsultasAsync(tenantId, actor, ct), ct);

    private static Task<IResult> PauseQueriesAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, IComparendosAdminClient client, ILoggerFactory logs, CancellationToken ct) =>
        RunAsync(tenantId, http, products, logs, actor => client.PausarConsultasAsync(tenantId, actor, ct), ct);

    private static async Task<IResult> RunWithBodyAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, ILoggerFactory logs,
        Func<ComparendosActor, string, Task<ComparendosAdminRespuesta>> call, CancellationToken ct)
    {
        // El cuerpo se valida como JSON en el borde; su forma y sus reglas son de Comparendos (mismos códigos que su REST).
        string body;
        try
        {
            using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct).ConfigureAwait(false);
            body = doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return Error(StatusCodes.Status400BadRequest, "CUERPO_INVALIDO", "El cuerpo de la petición no es un JSON válido.");
        }

        return await RunAsync(tenantId, http, products, logs, actor => call(actor, body), ct).ConfigureAwait(false);
    }

    private static async Task<IResult> RunAsync(
        Guid tenantId, HttpContext http, ITenantProductFlags products, ILoggerFactory logs,
        Func<ComparendosActor, Task<ComparendosAdminRespuesta>> call, CancellationToken ct)
    {
        var sub = http.User.FindFirstValue("sub") ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var actorId))
            return Error(StatusCodes.Status401Unauthorized, "USUARIO_NO_IDENTIFICADO", "No se pudo identificar al usuario.");

        if (!(await products.GetAsync(tenantId, ct).ConfigureAwait(false)).Comparendos)
            return Error(StatusCodes.Status422UnprocessableEntity, ProductNotEnabledCode, "La empresa no tiene el producto Comparendos habilitado.");

        var actor = new ComparendosActor(actorId, http.User.FindFirstValue("email") ?? http.User.FindFirstValue(ClaimTypes.Email));
        try
        {
            var respuesta = await call(actor).ConfigureAwait(false);
            if (respuesta.Estado == StatusCodes.Status201Created
                && TryGetCreatedId(respuesta.Json) is { } created
                && http.Request.Path.Value is { } path)
            {
                http.Response.Headers.Location = $"{path.TrimEnd('/')}/{created}";
            }

            return string.IsNullOrEmpty(respuesta.Json)
                ? Results.StatusCode(respuesta.Estado)
                : Results.Text(respuesta.Json, "application/json", Encoding.UTF8, respuesta.Estado);
        }
        catch (ComparendosUnavailableException ex)
        {
            // Error controlado: solo esta pantalla se queda sin datos; no se loguea la empresa ni el cuerpo.
            LogUnavailable(logs.CreateLogger(typeof(AdminCompanyComparendosEndpoints)), ex.Message);
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Comparendos no disponible",
                detail: "No se pudo comunicar con Comparendos. Intenta de nuevo en unos minutos.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = UnavailableCode,
                    ["error"] = "No se pudo comunicar con Comparendos. Intenta de nuevo en unos minutos.",
                });
        }
    }

    private static string? TryGetCreatedId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? id.GetGuid().ToString("D", CultureInfo.InvariantCulture)
                : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Misma forma de error que Comparendos: <c>{ code, error }</c>.</summary>
    private static IResult Error(int status, string code, string message) => Results.Json(new { code, error = message }, statusCode: status);

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Administración de Comparendos no disponible: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}
