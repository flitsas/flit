using System.Text.Json.Serialization;
using Flit.Diagnostico.Api.Plataforma;

namespace Flit.Diagnostico.Api.Modulos.Configuracion;

/// <summary>Contacto de liquidación del impuesto en el BFF (forma de <c>frontend-diagnostico/lib/contactosImpuesto.ts</c>).</summary>
public sealed record ContactoImpuestoDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("nombre")] string Nombre,
    [property: JsonPropertyName("aplicaTodos")] bool AplicaTodos,
    [property: JsonPropertyName("departamentos")] IReadOnlyList<string> Departamentos,
    [property: JsonPropertyName("direccion")] string? Direccion,
    [property: JsonPropertyName("correo")] string? Correo,
    [property: JsonPropertyName("telefono")] string? Telefono,
    [property: JsonPropertyName("departamentoDireccion")] string? DepartamentoDireccion,
    [property: JsonPropertyName("celular")] string? Celular)
{
    public override string ToString() => $"ContactoImpuestoDto {{ Id = {Id}, [REDACTADO: PII] }}";

    internal static ContactoImpuestoDto De(ContactoLiquidacionImpuesto c) =>
        new(c.Id, c.Nombre, c.AplicaTodos, c.Departamentos, c.Direccion, c.Correo, c.Telefono, c.DepartamentoDireccion, c.Celular);
}

/// <summary>Entrada de crear y actualizar (<c>ContactoImpuestoEntrada</c> del FE).</summary>
public sealed record ContactoImpuestoEntradaDto(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("aplicaTodos")] bool AplicaTodos,
    [property: JsonPropertyName("departamentos")] IReadOnlyList<string>? Departamentos,
    [property: JsonPropertyName("direccion")] string? Direccion,
    [property: JsonPropertyName("correo")] string? Correo,
    [property: JsonPropertyName("telefono")] string? Telefono,
    [property: JsonPropertyName("departamentoDireccion")] string? DepartamentoDireccion = null,
    [property: JsonPropertyName("celular")] string? Celular = null)
{
    public override string ToString() => $"ContactoImpuestoEntradaDto {{ Nombre = {Nombre}, [REDACTADO: PII] }}";

    internal GuardadoContactoImpuesto Guardado() =>
        new(Nombre?.Trim() ?? string.Empty, AplicaTodos, [.. (Departamentos ?? []).Select(d => d?.Trim() ?? string.Empty)], Direccion, Correo, Telefono,
            DepartamentoDireccion, Celular);
}

/// <summary>Un departamento de la cobertura con el contacto que lo cubre (null si ninguno).</summary>
public sealed record DepartamentoCoberturaImpuestoDto(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("nombre")] string Nombre,
    [property: JsonPropertyName("contactoId")] Guid? ContactoId,
    [property: JsonPropertyName("contactoNombre")] string? ContactoNombre);

/// <summary>Cobertura (<c>CoberturaContactosImpuesto</c> del FE): «N de M departamentos con contacto; K usan el contacto general».</summary>
public sealed record CoberturaContactosImpuestoDto(
    [property: JsonPropertyName("totalDepartamentos")] int TotalDepartamentos,
    [property: JsonPropertyName("conContacto")] int ConContacto,
    [property: JsonPropertyName("usanGeneral")] int UsanGeneral,
    [property: JsonPropertyName("departamentos")] IReadOnlyList<DepartamentoCoberturaImpuestoDto> Departamentos);

/// <summary>
/// BFF de los contactos de liquidación del impuesto (HU #14959 D8, D8=a; diagnostico.v1.yaml 1.10.0; 1.12.0 suma departamentoDireccion y celular). Los contactos viven en
/// core-impuestos y se leen y escriben por gRPC (<see cref="IClienteContactosImpuesto"/>) con la compañía del token, nunca la de un
/// parámetro. <c>GET /configuracion/contactos-impuesto</c> y <c>GET …/cobertura</c> con <c>diagnostico.configuracion.ver</c>;
/// <c>POST</c>, <c>PUT …/{id}</c> y <c>DELETE …/{id}</c> con <c>diagnostico.configuracion.editar</c> (sin él, 403 antes de llamar al
/// rpc). Errores: 409 <c>DEPARTAMENTO_YA_CONFIGURADO</c> (con <c>departamentos</c>) o <c>CONTACTO_GENERAL_EXISTE</c>, 422 de las
/// reglas del contacto (CELULAR_INVALIDO con <c>campo</c> celular), 404 <c>CONTACTO_NO_ENCONTRADO</c> y 503 <c>IMPUESTOS_NO_DISPONIBLE</c>.
/// </summary>
/// <example>
/// <code>
/// ContactosImpuestoEndpoints.Map(api); // api = app.MapGroup(Program.Prefijo).RequireAuthorization()
/// </code>
/// </example>
internal static class ContactosImpuestoEndpoints
{
    public const string Ruta = ConfiguracionEndpoints.Ruta + "/contactos-impuesto";

    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet(Ruta, ListarAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("ListarContactosImpuesto");
        api.MapGet(Ruta + "/cobertura", CoberturaAsync).RequirePermiso(Permisos.ConfiguracionVer).WithName("CoberturaContactosImpuesto");
        api.MapPost(Ruta, CrearAsync).RequirePermiso(Permisos.ConfiguracionEditar).WithName("CrearContactoImpuesto");
        api.MapPut(Ruta + "/{contactoId:guid}", ActualizarAsync).RequirePermiso(Permisos.ConfiguracionEditar).WithName("ActualizarContactoImpuesto");
        api.MapDelete(Ruta + "/{contactoId:guid}", EliminarAsync).RequirePermiso(Permisos.ConfiguracionEditar).WithName("EliminarContactoImpuesto");
    }

    private static async Task<IResult> ListarAsync(IClienteContactosImpuesto contactos, UsuarioActual usuario, CancellationToken ct) =>
        Results.Ok((await contactos.ListarAsync(usuario.EmpresaPropia(), ct).ConfigureAwait(false)).Select(ContactoImpuestoDto.De).ToList());

    private static async Task<IResult> CoberturaAsync(IClienteContactosImpuesto contactos, UsuarioActual usuario, CancellationToken ct)
    {
        var c = await contactos.CoberturaAsync(usuario.EmpresaPropia(), ct).ConfigureAwait(false);
        return Results.Ok(new CoberturaContactosImpuestoDto(
            c.Habilitados, c.ConContacto, c.UsanGeneral, [.. c.Departamentos.Select(d => new DepartamentoCoberturaImpuestoDto(d.Codigo, d.Nombre, d.ContactoId, d.ContactoNombre))]));
    }

    private static async Task<IResult> CrearAsync(ContactoImpuestoEntradaDto entrada, IClienteContactosImpuesto contactos, UsuarioActual usuario, CancellationToken ct)
    {
        var creado = await contactos.GuardarAsync(usuario.EmpresaPropia(), null, entrada.Guardado(), Actor(usuario), ct).ConfigureAwait(false);
        return Results.Created($"{Program.Prefijo}{Ruta}/{creado.Id}", ContactoImpuestoDto.De(creado));
    }

    private static async Task<IResult> ActualizarAsync(
        Guid contactoId, ContactoImpuestoEntradaDto entrada, IClienteContactosImpuesto contactos, UsuarioActual usuario, CancellationToken ct) =>
        Results.Ok(ContactoImpuestoDto.De(await contactos.GuardarAsync(usuario.EmpresaPropia(), contactoId, entrada.Guardado(), Actor(usuario), ct).ConfigureAwait(false)));

    private static async Task<IResult> EliminarAsync(Guid contactoId, IClienteContactosImpuesto contactos, UsuarioActual usuario, CancellationToken ct)
    {
        await contactos.EliminarAsync(usuario.EmpresaPropia(), contactoId, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>Quién guarda, para <c>actualizado_por</c> en core-impuestos: el correo del token o, sin él, el uuid del usuario.</summary>
    private static string Actor(UsuarioActual usuario) =>
        string.IsNullOrWhiteSpace(usuario.Email) ? usuario.Id.ToString() : usuario.Email;
}
