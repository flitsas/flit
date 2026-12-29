using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Consultas.Grpc.V1;
using Flit.Diagnostico.Api.Modulos.Configuracion;

namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>
/// De dónde salió el contacto del propietario en la consulta de impuesto (HU #14959 D5, D7=b). Se guarda en
/// <c>consultas.contacto_impuesto</c> y lo muestra el detalle de la celda (<c>contacto_impuesto</c>). Nunca lleva los datos de contacto:
/// <list type="bullet">
/// <item><c>estado</c>: <see cref="Aplicado"/> (la compañía tiene contacto para el departamento o el general),
/// <see cref="SinConfiguracion"/> o <see cref="NoDisponible"/> (core-impuestos no respondió en el plazo o no está configurado).</item>
/// <item><c>contacto</c>: nombre del contacto de la configuración (p. ej. «General»); null si no es <see cref="Aplicado"/>.</item>
/// <item><c>direccion</c>, <c>correo</c>, <c>telefono</c>: <see cref="Runt"/> si el RUNT trae el dato (siempre gana),
/// <see cref="Configuracion"/> si lo completó el contacto de la compañía, <see cref="Ninguno"/> si nadie lo trae. Sin teléfono del RUNT,
/// el contacto completa con su celular y, si no lo tiene, con su teléfono fijo (1.12.0).</item>
/// <item><c>departamento</c> (1.12.0): el departamento del propietario, con los mismos valores; el contacto lo completa con el nombre
/// del departamento de su dirección. Lo guardado antes de 1.12.0 no lo trae: se lee null y no se escribe.</item>
/// </list>
/// </summary>
/// <example>
/// <code>
/// var origen = ContactoAplicadoImpuesto.Completar(solicitud, contactoRunt, resolucion); // completa la solicitud y dice el origen
/// celda.ContactoImpuesto = origen.Json();
/// </code>
/// </example>
public sealed record ContactoAplicadoImpuesto(
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("contacto")] string? Contacto,
    [property: JsonPropertyName("direccion")] string Direccion,
    [property: JsonPropertyName("correo")] string Correo,
    [property: JsonPropertyName("telefono")] string Telefono,
    [property: JsonPropertyName("departamento"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Departamento = null)
{
    public const string Aplicado = "APLICADO";
    public const string SinConfiguracion = "SIN_CONFIGURACION";
    public const string NoDisponible = "NO_DISPONIBLE";
    public const string Runt = "RUNT";
    public const string Configuracion = "CONFIGURACION";
    public const string Ninguno = "NINGUNO";

    /// <summary>
    /// Completa en <paramref name="solicitud"/> SOLO la dirección, el correo, el teléfono y el departamento que el RUNT no trae, con el
    /// contacto de la compañía si se encontró (D7=b), y devuelve el origen de cada campo. Lo del RUNT ya está en la solicitud y no se
    /// toca. El teléfono se completa con el celular del contacto y, si no tiene, con su teléfono fijo: core-consultas manda como
    /// celular del propietario un número de 10 dígitos que empieza por 3.
    /// </summary>
    internal static ContactoAplicadoImpuesto Completar(
        ConsultarImpuestoVehicularRequest solicitud, LectorContactoPropietario.ContactoRunt? runt, ResolucionContactoImpuesto resolucion)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        ArgumentNullException.ThrowIfNull(resolucion);
        var encontrado = resolucion.Estado == EstadoResolucionContacto.Encontrado;
        var direccion = Origen(runt?.Direccion, encontrado ? resolucion.Direccion : null, v => solicitud.PropietarioDireccion = v);
        var correo = Origen(runt?.Correo, encontrado ? resolucion.Correo : null, v => solicitud.PropietarioCorreo = v);
        var telefonoContacto = string.IsNullOrWhiteSpace(resolucion.Celular) ? resolucion.Telefono : resolucion.Celular;
        var telefono = Origen(runt?.Telefono, encontrado ? telefonoContacto : null, v => solicitud.PropietarioTelefono = v);
        var departamento = Origen(runt?.Departamento, encontrado ? resolucion.DepartamentoNombre : null, v => solicitud.PropietarioDepartamento = v);
        var estado = resolucion.Estado switch
        {
            EstadoResolucionContacto.Encontrado => Aplicado,
            EstadoResolucionContacto.SinConfiguracion => SinConfiguracion,
            _ => NoDisponible,
        };
        return new ContactoAplicadoImpuesto(estado, encontrado ? resolucion.Nombre : null, direccion, correo, telefono, departamento);
    }

    public string Json() => JsonSerializer.Serialize(this);

    /// <summary>El origen guardado en <c>consultas.contacto_impuesto</c>; null si no hay o no se puede leer.</summary>
    public static ContactoAplicadoImpuesto? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<ContactoAplicadoImpuesto>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Origen(string? delRunt, string? deLaConfiguracion, Action<string> completar)
    {
        if (!string.IsNullOrWhiteSpace(delRunt))
            return Runt;
        if (string.IsNullOrWhiteSpace(deLaConfiguracion))
            return Ninguno;
        completar(deLaConfiguracion.Trim());
        return Configuracion;
    }
}
