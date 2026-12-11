using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Plataforma;

namespace Flit.Impuestos.Api.Modulos.Contactos;

/// <summary>
/// <c>/configuracion/contactos</c> (HU #14959 D2; impuestos.v1.yaml 1.4.0; la 1.7.0 suma `departamentoDireccion` y `celular` al cuerpo y a la respuesta): listar y cobertura con
/// <c>impuestos.configuracion.ver</c>; crear, actualizar y borrar con <c>impuestos.configuracion.editar</c>. El Super Admin elige la
/// compañía con <c>?empresa</c> (lectura auditada), con la regla de <see cref="EmpresaExplicita"/>.
/// </summary>
/// <example>
/// <code>
/// ContactosEndpoints.Map(api); // api = app.MapGroup(Program.Prefijo).RequireAuthorization()
/// </code>
/// </example>
internal static class ContactosEndpoints
{
    public const string Ruta = ConfiguracionEndpoints.Ruta + "/contactos";

    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet(Ruta, ListarAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("ListarContactosLiquidacion");
        api.MapGet(Ruta + "/cobertura", CoberturaAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("CoberturaContactosLiquidacion");
        api.MapPost(Ruta, CrearAsync).RequirePermiso(Permisos.ConfiguracionEditar).CuerpoAcotado().WithName("CrearContactoLiquidacion");
        api.MapPut(Ruta + "/{contactoId:guid}", ActualizarAsync).RequirePermiso(Permisos.ConfiguracionEditar).CuerpoAcotado().WithName("ActualizarContactoLiquidacion");
        api.MapDelete(Ruta + "/{contactoId:guid}", EliminarAsync).RequirePermiso(Permisos.ConfiguracionEditar).WithName("EliminarContactoLiquidacion");
    }

    private static async Task<IResult> ListarAsync(
        HttpContext http, ServicioContactos contactos, ServicioConfiguracion configuracion, UsuarioActual usuario, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var empresa = await ConfiguracionEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, auditoria, ct).ConfigureAwait(false);
        return Results.Ok(new { items = await contactos.ListarAsync(empresa, ct).ConfigureAwait(false) });
    }

    private static async Task<IResult> CoberturaAsync(
        HttpContext http, ServicioContactos contactos, ServicioConfiguracion configuracion, UsuarioActual usuario, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var empresa = await ConfiguracionEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, auditoria, ct).ConfigureAwait(false);
        return Results.Ok(await contactos.CoberturaAsync(empresa, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CrearAsync(
        HttpContext http, ContactoEntrada entrada, ServicioContactos contactos, ServicioConfiguracion configuracion, UsuarioActual usuario,
        INombreActor nombres, CancellationToken ct)
    {
        var empresa = await EmpresaDeEscrituraAsync(http, configuracion, usuario, ct).ConfigureAwait(false);
        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        var creado = await contactos.GuardarAsync(empresa, null, entrada, actor, ct).ConfigureAwait(false);
        return Results.Created($"{Program.Prefijo}{Ruta}/{creado.Id}", creado);
    }

    private static async Task<IResult> ActualizarAsync(
        Guid contactoId, HttpContext http, ContactoEntrada entrada, ServicioContactos contactos, ServicioConfiguracion configuracion,
        UsuarioActual usuario, INombreActor nombres, CancellationToken ct)
    {
        var empresa = await EmpresaDeEscrituraAsync(http, configuracion, usuario, ct).ConfigureAwait(false);
        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        return Results.Ok(await contactos.GuardarAsync(empresa, contactoId, entrada, actor, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> EliminarAsync(
        Guid contactoId, HttpContext http, ServicioContactos contactos, ServicioConfiguracion configuracion, UsuarioActual usuario, CancellationToken ct)
    {
        var empresa = await EmpresaDeEscrituraAsync(http, configuracion, usuario, ct).ConfigureAwait(false);
        await contactos.EliminarAsync(empresa, contactoId, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<Guid> EmpresaDeEscrituraAsync(HttpContext http, ServicioConfiguracion configuracion, UsuarioActual usuario, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        if (EmpresaExplicita.Opcional(usuario.EsSuperAdmin, http.Request.Query[EmpresaExplicita.Parametro]) is { } elegida)
        {
            await configuracion.ExigirConImpuestosAsync(elegida, ct).ConfigureAwait(false);
            empresa = elegida;
        }

        return empresa;
    }
}
