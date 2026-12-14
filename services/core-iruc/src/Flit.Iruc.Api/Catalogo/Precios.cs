using System.Text.RegularExpressions;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>Reglas de un valor monetario del catálogo: COP, 2 decimales, no negativo, cabe en numeric(15,2).</summary>
public static class Dinero
{
    public const string Moneda = "COP";
    public const decimal Maximo = 9_999_999_999_999.99m;

    /// <summary>Motivo si el valor no sirve como precio; <c>null</c> si es válido.</summary>
    public static string? Motivo(decimal valor)
    {
        if (valor < 0)
            return "El precio no puede ser negativo.";
        if (valor > Maximo)
            return "El precio supera el máximo permitido.";
        if (decimal.Round(valor, 2) != valor)
            return "El precio admite máximo 2 decimales.";
        return null;
    }

    public static void Validar(decimal valor, string parametro)
    {
        if (Motivo(valor) is { } motivo)
            throw new ArgumentException(motivo, parametro);
    }
}

/// <summary>Precio base de un servicio (un registro por servicio). Se cambia con <see cref="Cambiar"/>, que devuelve el valor anterior para la auditoría.</summary>
public sealed class PrecioBase
{
    private PrecioBase() { }

    public Guid Id { get; private set; }
    public Guid ServicioId { get; private set; }
    public decimal Valor { get; private set; }
    public string Moneda { get; private set; } = Dinero.Moneda;
    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    public static PrecioBase Crear(Guid servicioId, decimal valor, string usuario, DateTimeOffset ahora)
    {
        if (servicioId == Guid.Empty)
            throw new ArgumentException("El servicio es obligatorio.", nameof(servicioId));
        Dinero.Validar(valor, nameof(valor));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién fija el precio.", nameof(usuario));
        return new PrecioBase { Id = Guid.CreateVersion7(), ServicioId = servicioId, Valor = valor, CreadoEn = ahora, CreadoPor = usuario.Trim() };
    }

    /// <returns>El valor que tenía antes.</returns>
    public decimal Cambiar(decimal nuevo, string usuario, DateTimeOffset ahora)
    {
        Dinero.Validar(nuevo, nameof(nuevo));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién cambia el precio.", nameof(usuario));
        var anterior = Valor;
        Valor = nuevo;
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
        return anterior;
    }
}

public enum EstadoPlan
{
    Activo = 1,
    Inactivo = 2,
}

/// <summary>Plan comercial de un servicio: un paquete de <see cref="Cupos"/> consultas por un <see cref="Precio"/>.</summary>
public sealed partial class PlanServicio
{
    private PlanServicio() { }

    public Guid Id { get; private set; }
    public Guid ServicioId { get; private set; }
    public string Codigo { get; private set; } = string.Empty;
    public string Nombre { get; private set; } = string.Empty;
    public int Cupos { get; private set; }
    public decimal Precio { get; private set; }
    public string Moneda { get; private set; } = Dinero.Moneda;
    public EstadoPlan Estado { get; private set; }
    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{1,29}$")]
    private static partial Regex CodigoValido();

    public static string NormalizarCodigo(string? codigo) => (codigo ?? string.Empty).Trim().ToUpperInvariant();

    public static PlanServicio Crear(Guid servicioId, string codigo, string nombre, int cupos, decimal precio, string usuario, DateTimeOffset ahora)
    {
        var cod = NormalizarCodigo(codigo);
        if (servicioId == Guid.Empty)
            throw new ArgumentException("El servicio es obligatorio.", nameof(servicioId));
        if (!CodigoValido().IsMatch(cod))
            throw new ArgumentException("El código del plan debe tener 2 a 30 caracteres: letras, números, guion o guion bajo.", nameof(codigo));
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200)
            throw new ArgumentException("El nombre del plan es obligatorio (máximo 200 caracteres).", nameof(nombre));
        if (cupos is < 1 or > 100_000_000)
            throw new ArgumentException("Los cupos del plan deben estar entre 1 y 100.000.000.", nameof(cupos));
        Dinero.Validar(precio, nameof(precio));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién crea el plan.", nameof(usuario));

        return new PlanServicio
        {
            Id = Guid.CreateVersion7(),
            ServicioId = servicioId,
            Codigo = cod,
            Nombre = nombre.Trim(),
            Cupos = cupos,
            Precio = precio,
            Estado = EstadoPlan.Activo,
            CreadoEn = ahora,
            CreadoPor = usuario.Trim(),
        };
    }

    /// <returns>El valor que tenía antes.</returns>
    public decimal CambiarPrecio(decimal nuevo, string usuario, DateTimeOffset ahora)
    {
        Dinero.Validar(nuevo, nameof(nuevo));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién cambia el precio.", nameof(usuario));
        var anterior = Precio;
        Precio = nuevo;
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
        return anterior;
    }
}

/// <summary>
/// Un cambio de precio, para siempre (solo se agrega, nunca se edita): quién, cuándo, el valor anterior y el nuevo. El valor
/// anterior es <c>null</c> cuando es la primera vez que se fija. <see cref="PlanId"/> nulo = precio base del servicio.
/// </summary>
public sealed class HistorialPrecio
{
    private HistorialPrecio() { }

    public Guid Id { get; private set; }
    public Guid ServicioId { get; private set; }
    public Guid? PlanId { get; private set; }
    public decimal? ValorAnterior { get; private set; }
    public decimal ValorNuevo { get; private set; }
    public string CambiadoPor { get; private set; } = string.Empty;
    public DateTimeOffset CambiadoEn { get; private set; }

    public static HistorialPrecio Registrar(Guid servicioId, Guid? planId, decimal? anterior, decimal nuevo, string usuario, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién cambia el precio.", nameof(usuario));
        return new HistorialPrecio
        {
            Id = Guid.CreateVersion7(),
            ServicioId = servicioId,
            PlanId = planId,
            ValorAnterior = anterior,
            ValorNuevo = nuevo,
            CambiadoPor = usuario.Trim(),
            CambiadoEn = ahora,
        };
    }
}

/// <summary>
/// Cupos comprados por un cliente (tenant). Guarda una FOTO de lo comprado —cupos y precio pagado— en el momento de la compra:
/// si después se edita el precio del plan, esta fila no cambia (HU #14844). Solo se agrega.
/// </summary>
public sealed class CompraCupos
{
    private CompraCupos() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ServicioId { get; private set; }
    public Guid PlanId { get; private set; }
    public int Cupos { get; private set; }
    public decimal PrecioPagado { get; private set; }
    public string Moneda { get; private set; } = Dinero.Moneda;
    public DateTimeOffset CompradoEn { get; private set; }
    public string CompradoPor { get; private set; } = string.Empty;

    /// <param name="precioAplicado">El precio con el que se vende en este momento (el del plan, o uno pactado para el cliente).</param>
    public static CompraCupos Registrar(Guid tenantId, PlanServicio plan, decimal precioAplicado, string usuario, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (tenantId == Guid.Empty)
            throw new ArgumentException("El cliente es obligatorio.", nameof(tenantId));
        Dinero.Validar(precioAplicado, nameof(precioAplicado));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién registra la compra.", nameof(usuario));
        return new CompraCupos
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            ServicioId = plan.ServicioId,
            PlanId = plan.Id,
            Cupos = plan.Cupos,
            PrecioPagado = precioAplicado,
            CompradoEn = ahora,
            CompradoPor = usuario.Trim(),
        };
    }
}
