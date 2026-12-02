using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Catalogo;

public enum EstadoServicio
{
    Activo = 1,
    Inactivo = 2,
}

/// <summary>Un servicio ofrecido en el catálogo, con código único (HU #14838). Catálogo global: sin tenant.</summary>
public sealed partial class ServicioCatalogo
{
    private ServicioCatalogo() { }

    public Guid Id { get; private set; }

    /// <summary>Código único, normalizado a MAYÚSCULAS (p. ej. <c>CONSULTA-RUNT</c>).</summary>
    public string Codigo { get; private set; } = string.Empty;
    public string Nombre { get; private set; } = string.Empty;
    public string Categoria { get; private set; } = string.Empty;
    public EstadoServicio Estado { get; private set; }
    public Guid ProveedorId { get; private set; }
    public Proveedor? Proveedor { get; private set; }

    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{1,49}$")]
    private static partial Regex CodigoValido();

    public static string NormalizarCodigo(string? codigo) => (codigo ?? string.Empty).Trim().ToUpperInvariant();

    public static ServicioCatalogo Crear(string codigo, string nombre, string categoria, Guid proveedorId, string creadoPor, DateTimeOffset ahora)
    {
        var cod = NormalizarCodigo(codigo);
        if (!CodigoValido().IsMatch(cod))
            throw new ArgumentException("El código debe tener 2 a 50 caracteres: letras, números, guion o guion bajo.", nameof(codigo));
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200)
            throw new ArgumentException("El nombre es obligatorio (máximo 200 caracteres).", nameof(nombre));
        if (string.IsNullOrWhiteSpace(categoria) || categoria.Trim().Length > 100)
            throw new ArgumentException("La categoría es obligatoria (máximo 100 caracteres).", nameof(categoria));
        if (proveedorId == Guid.Empty)
            throw new ArgumentException("El proveedor es obligatorio.", nameof(proveedorId));
        if (string.IsNullOrWhiteSpace(creadoPor))
            throw new ArgumentException("Falta quién crea el registro.", nameof(creadoPor));

        return new ServicioCatalogo
        {
            Id = Guid.CreateVersion7(),
            Codigo = cod,
            Nombre = nombre.Trim(),
            Categoria = categoria.Trim(),
            Estado = EstadoServicio.Activo,
            ProveedorId = proveedorId,
            CreadoEn = ahora,
            CreadoPor = creadoPor.Trim(),
        };
    }
}
