using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

public enum EstadoHabilitacion
{
    Activa = 1,
    Pausada = 2,
}

/// <summary>Estado que ve el cliente y el administrador: sale del consumo del cupo, no se guarda (HU #14850).</summary>
public enum EstadoCalculado
{
    Activa,
    PorAgotarse,
    Agotada,
    Pausada,
    Vencida,
}

public static class EstadoDeCupo
{
    /// <summary>Consumo desde el cual el servicio se considera por agotarse (80 %).</summary>
    public const int UmbralPorAgotarse = 80;

    /// <summary>Consumo en el que el cupo se agota (100 %).</summary>
    public const int UmbralAgotada = 100;

    /// <summary>Porcentaje entero consumido (hacia abajo). Sin cupo total, 100.</summary>
    public static int Porcentaje(long total, long consumido) =>
        total <= 0 ? 100 : (int)Math.Min(100, consumido * 100 / total);

    public static bool Alcanza(long total, long consumido, int umbral) =>
        total <= 0 || consumido * 100 >= total * umbral;

    /// <summary>Pausada y vencida mandan sobre el consumo: un servicio pausado no se consulta aunque le quede cupo.</summary>
    public static EstadoCalculado Calcular(bool pausada, bool vigente, long total, long consumido)
    {
        if (pausada)
            return EstadoCalculado.Pausada;
        if (!vigente)
            return EstadoCalculado.Vencida;
        if (Alcanza(total, consumido, UmbralAgotada))
            return EstadoCalculado.Agotada;
        return Alcanza(total, consumido, UmbralPorAgotarse) ? EstadoCalculado.PorAgotarse : EstadoCalculado.Activa;
    }
}

/// <summary>
/// Servicio habilitado a un cliente (HU #14847): precio pactado, cupo comprado, periodo y estado. Lo consumido NO se guarda
/// aquí: vive en el contador atómico de core-consultas. <see cref="Ciclo"/> sube con cada recarga y delimita "una sola vez
/// por ciclo" de los avisos de cupo.
/// </summary>
public sealed class Habilitacion
{
    private Habilitacion() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string NombreCliente { get; private set; } = string.Empty;
    public Guid ServicioId { get; private set; }
    public decimal PrecioUnitario { get; private set; }
    public long CupoTotal { get; private set; }
    public decimal SaldoAFavor { get; private set; }
    public int Ciclo { get; private set; } = 1;
    public DateOnly PeriodoInicio { get; private set; }
    public DateOnly? PeriodoFin { get; private set; }
    public EstadoHabilitacion Estado { get; private set; }
    public string? CorreoAvisos { get; private set; }
    public DateTimeOffset CreadoEn { get; private set; }
    public string CreadoPor { get; private set; } = string.Empty;
    public DateTimeOffset? ActualizadoEn { get; private set; }
    public string? ActualizadoPor { get; private set; }

    /// <summary>Referencia opaca del econtrato en el almacén de adjuntos (HU #15179). <c>null</c>: la habilitación no tiene econtrato.</summary>
    public string? EcontratoClave { get; private set; }
    /// <summary>Nombre del archivo, saneado: sin rutas ni caracteres de control.</summary>
    public string? EcontratoNombre { get; private set; }
    public long? EcontratoTamano { get; private set; }
    public DateTimeOffset? EcontratoCargadoEn { get; private set; }

    public bool TieneEcontrato => EcontratoClave is not null;

    /// <summary>Deja solo el nombre del archivo: sin directorios, sin caracteres de control, máximo 255 caracteres.</summary>
    public static string SanearNombreArchivo(string? nombre)
    {
        var texto = (nombre ?? string.Empty).Replace('\\', '/');
        texto = texto[(texto.LastIndexOf('/') + 1)..];
        texto = new string(texto.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (texto.Length > 255)
        {
            var extension = Path.GetExtension(texto);
            texto = extension.Length is > 0 and < 20 ? texto[..(255 - extension.Length)] + extension : texto[..255];
        }
        return texto;
    }

    /// <summary>Guarda la referencia del econtrato; reemplaza la anterior si la había.</summary>
    public void RegistrarEcontrato(string clave, string nombreArchivo, long tamano, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(clave) || clave.Length > 300)
            throw new ArgumentException("La referencia del econtrato es obligatoria (máximo 300 caracteres).", nameof(clave));
        var nombre = SanearNombreArchivo(nombreArchivo);
        if (nombre.Length == 0)
            throw new ArgumentException("El nombre del archivo es obligatorio.", nameof(nombreArchivo));
        if (tamano <= 0)
            throw new ArgumentException("El tamaño del econtrato debe ser mayor que cero.", nameof(tamano));
        EcontratoClave = clave.Trim();
        EcontratoNombre = nombre;
        EcontratoTamano = tamano;
        EcontratoCargadoEn = ahora;
    }

    /// <summary>Quita la referencia: la habilitación vuelve a no tener econtrato.</summary>
    public void QuitarEcontrato()
    {
        EcontratoClave = null;
        EcontratoNombre = null;
        EcontratoTamano = null;
        EcontratoCargadoEn = null;
    }

    /// <summary>Deja quién y cuándo tocó la habilitación (auditoría de la carga del econtrato).</summary>
    public void RegistrarActualizacion(string usuario, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién actualiza la habilitación.", nameof(usuario));
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
    }

    public bool Vigente(DateOnly hoy) => hoy >= PeriodoInicio && (PeriodoFin is null || hoy <= PeriodoFin);

    public static Habilitacion Crear(
        Guid tenantId, string nombreCliente, Guid servicioId, decimal precio, long cupo, DateOnly inicio, DateOnly? fin,
        string? correoAvisos, string usuario, DateTimeOffset ahora)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("El cliente es obligatorio.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(nombreCliente) || nombreCliente.Trim().Length > 200)
            throw new ArgumentException("El nombre del cliente es obligatorio (máximo 200 caracteres).", nameof(nombreCliente));
        if (servicioId == Guid.Empty)
            throw new ArgumentException("El servicio es obligatorio.", nameof(servicioId));
        if (precio <= 0)
            throw new ArgumentException("El precio pactado debe ser mayor que cero.", nameof(precio));
        Dinero.Validar(precio, nameof(precio));
        if (cupo <= 0)
            throw new ArgumentException("El cupo debe ser mayor que cero.", nameof(cupo));
        if (fin is { } f && f < inicio)
            throw new ArgumentException("El fin del periodo no puede ser anterior al inicio.", nameof(fin));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién habilita el servicio.", nameof(usuario));
        return new Habilitacion
        {
            Id = Guid.CreateVersion7(), TenantId = tenantId, NombreCliente = nombreCliente.Trim(), ServicioId = servicioId,
            PrecioUnitario = precio, CupoTotal = cupo, PeriodoInicio = inicio, PeriodoFin = fin, Estado = EstadoHabilitacion.Activa,
            CorreoAvisos = string.IsNullOrWhiteSpace(correoAvisos) ? null : correoAvisos.Trim(),
            CreadoEn = ahora, CreadoPor = usuario.Trim(),
        };
    }

    public void CambiarEstado(EstadoHabilitacion estado, string usuario, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién cambia el estado.", nameof(usuario));
        Estado = estado;
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
    }

    /// <summary>
    /// Convierte un pago en cupos al precio pactado: con el saldo a favor que ya había, los cupos son el entero de
    /// (valor + saldo) / precio y el sobrante queda como nuevo saldo. Abre un ciclo nuevo.
    /// </summary>
    /// <exception cref="ArgumentException">El valor pagado no alcanza para un cupo.</exception>
    public Recarga Recargar(decimal valor, string usuario, DateTimeOffset ahora)
    {
        if (valor < PrecioUnitario)
            throw new ArgumentException("El valor es menor al precio pactado.", nameof(valor));
        Dinero.Validar(valor, nameof(valor));
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta quién recarga.", nameof(usuario));
        var disponible = valor + SaldoAFavor;
        var cupos = (long)decimal.Floor(disponible / PrecioUnitario);
        var saldoNuevo = disponible - (cupos * PrecioUnitario);
        var recarga = Recarga.Registrar(this, valor, cupos, SaldoAFavor, saldoNuevo, usuario, ahora);
        CupoTotal += cupos;
        SaldoAFavor = saldoNuevo;
        Ciclo++;
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
        return recarga;
    }
}

/// <summary>Una recarga de cupos, solo se agrega: valor pagado, cupos sumados y saldo antes y después.</summary>
public sealed class Recarga
{
    private Recarga() { }

    public Guid Id { get; private set; }
    public Guid HabilitacionId { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ServicioId { get; private set; }
    public decimal ValorPagado { get; private set; }
    public decimal PrecioUnitario { get; private set; }
    public long Cupos { get; private set; }
    public decimal SaldoAnterior { get; private set; }
    public decimal SaldoNuevo { get; private set; }
    public string RecargadoPor { get; private set; } = string.Empty;
    public DateTimeOffset RecargadoEn { get; private set; }

    internal static Recarga Registrar(Habilitacion h, decimal valor, long cupos, decimal saldoAnterior, decimal saldoNuevo, string usuario, DateTimeOffset ahora) =>
        new()
        {
            Id = Guid.CreateVersion7(), HabilitacionId = h.Id, TenantId = h.TenantId, ServicioId = h.ServicioId, ValorPagado = valor,
            PrecioUnitario = h.PrecioUnitario, Cupos = cupos, SaldoAnterior = saldoAnterior, SaldoNuevo = saldoNuevo,
            RecargadoPor = usuario.Trim(), RecargadoEn = ahora,
        };
}
