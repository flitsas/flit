using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Modulos.Monitoreo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Grpc.V1;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// <c>flit.comparendos.v1.ComparendosAdminService</c> (HU #14778, ADR-0094): el SuperAdmin de Trámites administra los NITs
/// monitoreados y la agenda de consultas de una empresa. Es una fachada: cada método ejecuta EXACTAMENTE la misma lógica que el
/// REST del Admin FLIT (<c>/admin/empresas/{empresa}/monitoreo/nits</c> y <c>/admin/empresas/{empresa}/consultas</c>), así que las
/// validaciones, los códigos de error y la auditoría son los mismos. El resultado del dominio (<see cref="IResult"/> o
/// <see cref="ReglaException"/>) se serializa como lo haría el REST y viaja con su estado HTTP.
/// Quién llama y por qué empresa lo valida el interceptor del SDK (token de servicio, audiencia <c>comparendos</c>, scope
/// <see cref="Scope"/>, empresa en <c>x-flit-tenant-id</c>); quién hizo el cambio viaja en <c>x-flit-actor-id</c> y se vuelve el
/// usuario de la petición (<see cref="UsuarioActual.ActuarComo"/>), de modo que la auditoría registra a la persona de Trámites.
/// </summary>
internal sealed class ComparendosAdminGrpcService(
    IServiceProvider servicios, UsuarioActual usuario, ComparendosDb db, Auditoria auditoria, Reloj reloj, IProductosHabilitados productos,
    RegistroEmpresaBajoDemanda registro, IFuenteComparendos fuente, CalendarioService calendario, IOptions<JsonOptions> json)
    : ComparendosAdminService.ComparendosAdminServiceBase
{
    public const string Scope = "platform.comparendos.admin";
    public const string ActorIdMetadata = "x-flit-actor-id";
    public const string ActorEmailMetadata = "x-flit-actor-email";

    public override async Task<ListarNitsResponse> ListarNits(ListarNitsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
        {
            usuario.AnotarLectura(empresa); // §2.4: la lectura entre empresas queda en la auditoría, a nombre de quien la hizo en Trámites
            return await MonitoreoEndpoints.ListarNitsDe(empresa, request.Buscar, request.HasActivo ? request.Activo : null, db, context.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return new ListarNitsResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<CrearNitResponse> CrearNit(CrearNitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
        {
            var pedido = Cuerpo<MonitoreoEndpoints.NuevoNit>(request.Json);
            await registro.AsegurarAsync(empresa, context.CancellationToken).ConfigureAwait(false);
            return await MonitoreoEndpoints.CrearNitAdmin(empresa, pedido, usuario, db, auditoria, reloj, productos, context.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return new CrearNitResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<EditarNitResponse> EditarNit(EditarNitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = Identificador(request.NitId, nameof(request.NitId));
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
            await MonitoreoEndpoints.CambiarNitAdmin(empresa, id, Cuerpo<MonitoreoEndpoints.CambioNit>(request.Json), usuario, db, auditoria, reloj, context.CancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        return new EditarNitResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<EliminarNitResponse> EliminarNit(EliminarNitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = Identificador(request.NitId, nameof(request.NitId));
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
            await MonitoreoEndpoints.EliminarNitAdmin(empresa, id, usuario, db, auditoria, reloj, context.CancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        return new EliminarNitResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<ObtenerConsultasResponse> ObtenerConsultas(ObtenerConsultasRequest request, ServerCallContext context)
    {
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
        {
            usuario.AnotarLectura(empresa);
            // Sin registrar la empresa: leer no escribe. Una empresa que aún no está en Comparendos se ve «Borrador» y sin canales.
            return Microsoft.AspNetCore.Http.Results.Ok(await ConsultasEmpresaEndpoints.VistaAsync(db, empresa, conProveedores: true, fuente, productos, calendario, reloj, context.CancellationToken).ConfigureAwait(false));
        }).ConfigureAwait(false);
        return new ObtenerConsultasResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<GuardarCanalConsultaResponse> GuardarCanalConsulta(GuardarCanalConsultaRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
        {
            var cambio = Cuerpo<ConsultasEmpresaEndpoints.CambioCanal>(request.Json);
            await registro.AsegurarAsync(empresa, context.CancellationToken).ConfigureAwait(false);
            return await ConsultasEmpresaEndpoints.GuardarCanal(empresa, request.Canal, cambio, db, fuente, auditoria, usuario, reloj, context.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return new GuardarCanalConsultaResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<ActivarConsultasResponse> ActivarConsultas(ActivarConsultasRequest request, ServerCallContext context)
    {
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
        {
            await registro.AsegurarAsync(empresa, context.CancellationToken).ConfigureAwait(false);
            return await ConsultasEmpresaEndpoints.Activar(empresa, db, fuente, productos, auditoria, usuario, reloj, context.CancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return new ActivarConsultasResponse { Estado = estado, Json = cuerpo };
    }

    public override async Task<PausarConsultasResponse> PausarConsultas(PausarConsultasRequest request, ServerCallContext context)
    {
        var (estado, cuerpo) = await EjecutarAsync(context, async empresa =>
            await ConsultasEmpresaEndpoints.Pausar(empresa, db, auditoria, usuario, reloj, context.CancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        return new PausarConsultasResponse { Estado = estado, Json = cuerpo };
    }

    /// <summary>
    /// Fija el actor (metadata <c>x-flit-actor-id</c>, obligatoria: todo cambio y toda lectura entre empresas queda a nombre de una
    /// persona) y corre <paramref name="accion"/> con la empresa de la metadata, como lo haría un endpoint.
    /// </summary>
    private async Task<(int Estado, string Json)> EjecutarAsync(ServerCallContext context, Func<Guid, Task<IResult>> accion)
    {
        ArgumentNullException.ThrowIfNull(context);
        var empresa = PlatformServiceCaller.From(context).TenantId;
        if (!Guid.TryParse(context.RequestHeaders.GetValue(ActorIdMetadata), out var actor) || actor == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Falta la metadata {ActorIdMetadata} con el id del usuario que hace el cambio."));
        usuario.ActuarComo(actor, context.RequestHeaders.GetValue(ActorEmailMetadata)?.Trim() ?? string.Empty);
        return await ResultadoComoRest.EjecutarAsync(servicios, () => accion(empresa)).ConfigureAwait(false);
    }

    private static Guid Identificador(string valor, string campo) =>
        Guid.TryParse(valor, out var id) ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{campo} no es un uuid."));

    /// <summary>El cuerpo como lo leería el REST (mismas opciones JSON); vacío o ilegible es 400 como en el REST.</summary>
    private T Cuerpo<T>(string texto)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(texto, json.Value.SerializerOptions)
                ?? throw new ReglaException("CUERPO_INVALIDO", "El cuerpo de la petición es obligatorio.", StatusCodes.Status400BadRequest);
        }
        catch (JsonException)
        {
            throw new ReglaException("CUERPO_INVALIDO", "El cuerpo de la petición no es un JSON válido.", StatusCodes.Status400BadRequest);
        }
    }
}

/// <summary>
/// Ejecuta el <see cref="IResult"/> de un endpoint contra una respuesta en memoria y devuelve su estado y su cuerpo tal como los
/// vería un cliente REST; una <see cref="ReglaException"/> sale como <c>{ code, error }</c> igual que <see cref="ManejadorReglas"/>.
/// Cualquier otra excepción se propaga (gRPC INTERNAL).
/// </summary>
internal static class ResultadoComoRest
{
    public static async Task<(int Estado, string Json)> EjecutarAsync(IServiceProvider servicios, Func<Task<IResult>> accion)
    {
        ArgumentNullException.ThrowIfNull(accion);
        await using var cuerpo = new MemoryStream();
        var http = new DefaultHttpContext { RequestServices = servicios };
        http.Response.Body = cuerpo;
        try
        {
            await (await accion().ConfigureAwait(false)).ExecuteAsync(http).ConfigureAwait(false);
        }
        catch (ReglaException regla)
        {
            cuerpo.SetLength(0);
            http.Response.StatusCode = regla.Status;
            await http.Response.WriteAsJsonAsync(new { code = regla.Codigo, error = regla.Message }).ConfigureAwait(false);
        }

        return (http.Response.StatusCode, Encoding.UTF8.GetString(cuerpo.ToArray()));
    }
}
