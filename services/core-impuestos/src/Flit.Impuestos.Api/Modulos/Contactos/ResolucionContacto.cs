using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Contactos;

/// <summary>Contacto de liquidación descifrado que se aplica a una placa (D3, D4). Solo vive en memoria; no se imprime.</summary>
public sealed record ContactoAplicable(
    Guid Id, string Nombre, string? Direccion, string? MunicipioCodigo, string? DepartamentoDireccion, string? Correo, string? Telefono,
    string? Celular)
{
    public override string ToString() => $"ContactoAplicable {{ Id = {Id}, [REDACTADO: PII] }}";
}

/// <summary>
/// Resolución del contacto de una placa (HU #14959 D3, D7=b): el contacto que tiene el departamento del vehículo; si no hay, el
/// general (<c>aplica_todos</c>); si no hay ninguno, null. El contexto lleva la compañía fijada: nunca devuelve el de otra.
/// </summary>
/// <example>
/// <code>
/// var contacto = await ResolucionContacto.ResolverAsync(db, proteccion, "05", ct); // «Sede Antioquia» o «General»
/// </code>
/// </example>
public static class ResolucionContacto
{
    public static async Task<ContactoAplicable?> ResolverAsync(ImpuestosDb db, IProteccionImpuestos proteccion, string? departamento, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(proteccion);
        ContactoLiquidacion? fila = null;
        if (!string.IsNullOrEmpty(departamento))
        {
            fila = await db.Set<ContactoLiquidacion>().AsNoTracking()
                .Where(c => db.Set<ContactoLiquidacionDepartamento>().Any(d => d.ContactoId == c.Id && d.DepartamentoCodigo == departamento))
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        }

        fila ??= await db.Set<ContactoLiquidacion>().AsNoTracking().FirstOrDefaultAsync(c => c.AplicaTodos, ct).ConfigureAwait(false);
        return fila is null ? null : Descifrar(fila, proteccion);
    }

    internal static ContactoAplicable Descifrar(ContactoLiquidacion c, IProteccionImpuestos proteccion) => new(
        c.Id, c.Nombre, Texto(c.DireccionCifrada, proteccion), c.MunicipioCodigo, c.DepartamentoDireccion,
        Texto(c.CorreoCifrado, proteccion), Texto(c.TelefonoCifrado, proteccion),
        Texto(c.CelularCifrado, proteccion));

    private static string? Texto(byte[]? cifrado, IProteccionImpuestos proteccion) => cifrado is null ? null : proteccion.DesprotegerPii(cifrado);
}
