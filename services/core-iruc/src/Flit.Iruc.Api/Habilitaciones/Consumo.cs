namespace Flit.Iruc.Api.Habilitaciones;

public enum ResultadoConsumo
{
    Exitosa = 1,
    Fallida = 2,
}

/// <summary>
/// Una consulta que salió al proveedor (HU #14857). Guarda quién la hizo, desde dónde, cómo terminó y lo que se cobró.
/// El contenido de la consulta (dato y respuesta del proveedor) va cifrado en <see cref="ContenidoCifrado"/>.
/// <see cref="CostoUnitario"/> es el precio base del servicio en ese momento (referencia del costo para el margen).
/// </summary>
public sealed class Consumo
{
    private Consumo() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ServicioId { get; private set; }
    public Guid HabilitacionId { get; private set; }
    public int Ciclo { get; private set; }
    public string Usuario { get; private set; } = string.Empty;

    /// <summary>Nombre visible de quien consultó (para el historial). Puede estar vacío si el token no lo trae.</summary>
    public string NombreUsuario { get; private set; } = string.Empty;
    public string Origen { get; private set; } = string.Empty;
    public ResultadoConsumo Resultado { get; private set; }

    /// <summary>Lo cobrado al cliente: el precio pactado si salió bien, cero si falló (el cupo se devuelve).</summary>
    public decimal PrecioCobrado { get; private set; }
    public decimal CostoUnitario { get; private set; }
    public DateTimeOffset OcurridoEn { get; private set; }

    /// <summary>Dato consultado, respuesta del proveedor y datos mostrados, cifrados con el contexto <c>consumo:{Id}</c>.</summary>
    public byte[]? ContenidoCifrado { get; private set; }

    /// <summary>
    /// Placa normalizada, solo cuando el dato consultado es una placa (HU #15163). Permite filtrar el historial sin descifrarlo.
    /// Dato personal: nunca en logs.
    /// </summary>
    public string? Placa { get; private set; }

    /// <summary>Guarda la placa normalizada del dato consultado; si no es una placa, la deja nula.</summary>
    public void AsignarPlacaDe(string? dato) => Placa = PlacaConsulta.Normalizar(dato);

    public void AdjuntarContenido(byte[] cifrado)
    {
        ArgumentNullException.ThrowIfNull(cifrado);
        ContenidoCifrado = cifrado;
    }

    public static readonly string[] Origenes = ["web", "api"];

    public static Consumo Registrar(Habilitacion h, string usuario, string origen, ResultadoConsumo resultado, decimal costoUnitario, DateTimeOffset ahora, string? nombreUsuario = null)
    {
        ArgumentNullException.ThrowIfNull(h);
        if (string.IsNullOrWhiteSpace(usuario))
            throw new ArgumentException("Falta el usuario que consulta.", nameof(usuario));
        if (!Origenes.Contains(origen))
            throw new ArgumentException("El origen debe ser web o api.", nameof(origen));
        return new Consumo
        {
            Id = Guid.CreateVersion7(), TenantId = h.TenantId, ServicioId = h.ServicioId, HabilitacionId = h.Id, Ciclo = h.Ciclo,
            Usuario = usuario.Trim(), NombreUsuario = (nombreUsuario ?? string.Empty).Trim() is { Length: > 200 } n ? n[..200] : (nombreUsuario ?? string.Empty).Trim(),
            Origen = origen, Resultado = resultado,
            PrecioCobrado = resultado == ResultadoConsumo.Exitosa ? h.PrecioUnitario : 0m,
            CostoUnitario = resultado == ResultadoConsumo.Exitosa ? costoUnitario : 0m,
            OcurridoEn = ahora,
        };
    }
}

/// <summary>El origen guardado («web», «api») en lenguaje normal; es el «Desde» del historial y de los reportes.</summary>
public static class OrigenConsumo
{
    public static string Legible(string? origen) => (origen ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "web" => "Portal web",
        "api" => "Integración (API)",
        _ => origen ?? string.Empty,
    };
}

public enum EstadoAviso
{
    Pendiente = 1,
    Enviado = 2,
}

/// <summary>
/// Aviso de cupo al 80 % o al 100 % (HU #14853). Único por (habilitación, ciclo, umbral): una consulta más en el mismo ciclo no
/// lo repite. Es la cola del envío (HU #14854): nace <see cref="EstadoAviso.Pendiente"/> junto con la consulta, y el
/// despachador en segundo plano lo entrega por la outbox hacia core-notificaciones; si falla, se reintenta con espera creciente.
/// </summary>
public sealed class AvisoCupo
{
    private AvisoCupo() { }

    public Guid Id { get; private set; }
    public Guid HabilitacionId { get; private set; }
    public Guid TenantId { get; private set; }
    public int Ciclo { get; private set; }
    public int Umbral { get; private set; }

    /// <summary>Lo consumido cuando se generó el aviso (foto: el correo dice lo que pasó, no lo de ahora).</summary>
    public long Consumido { get; private set; }
    public EstadoAviso Estado { get; private set; }
    public int Intentos { get; private set; }
    public DateTimeOffset ProximoIntento { get; private set; }
    public string? UltimoError { get; private set; }
    public DateTimeOffset CreadoEn { get; private set; }
    public DateTimeOffset? EnviadoEn { get; private set; }

    public static AvisoCupo Crear(Habilitacion h, int umbral, long consumido, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(h);
        if (umbral is not (EstadoDeCupo.UmbralPorAgotarse or EstadoDeCupo.UmbralAgotada))
            throw new ArgumentException("El umbral debe ser 80 o 100.", nameof(umbral));
        return new AvisoCupo
        {
            Id = Guid.CreateVersion7(), HabilitacionId = h.Id, TenantId = h.TenantId, Ciclo = h.Ciclo, Umbral = umbral, Consumido = consumido,
            Estado = EstadoAviso.Pendiente, ProximoIntento = ahora, CreadoEn = ahora,
        };
    }

    public void MarcarEnviado(DateTimeOffset ahora)
    {
        Estado = EstadoAviso.Enviado;
        EnviadoEn = ahora;
        Intentos++;
        UltimoError = null;
    }

    /// <summary>El envío falló: sigue pendiente y se reintenta con espera creciente (1, 2, 4… minutos, tope 60).</summary>
    public void RegistrarFallo(string motivo, DateTimeOffset ahora)
    {
        Intentos++;
        UltimoError = motivo.Length > 200 ? motivo[..200] : motivo;
        ProximoIntento = ahora.AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(Intentos - 1, 6))));
    }
}

/// <summary>
/// Plantilla del aviso de cupo para un umbral (HU #14852): asunto y cuerpo con variables <c>{{nombre}}</c> y los correos de
/// operaciones que lo reciben (el del cliente sale de la habilitación).
/// </summary>
public sealed class PlantillaAviso
{
    private PlantillaAviso() { }

    public Guid Id { get; private set; }
    public int Umbral { get; private set; }
    public string Asunto { get; private set; } = string.Empty;
    public string Cuerpo { get; private set; } = string.Empty;

    /// <summary>Correos de operaciones separados por coma.</summary>
    public string Destinatarios { get; private set; } = string.Empty;
    public DateTimeOffset ActualizadoEn { get; private set; }
    public string ActualizadoPor { get; private set; } = string.Empty;

    public static PlantillaAviso Crear(int umbral, string asunto, string cuerpo, IEnumerable<string> destinatarios, string usuario, DateTimeOffset ahora)
    {
        var p = new PlantillaAviso { Id = Guid.CreateVersion7(), Umbral = umbral };
        p.Actualizar(asunto, cuerpo, destinatarios, usuario, ahora);
        return p;
    }

    public void Actualizar(string asunto, string cuerpo, IEnumerable<string> destinatarios, string usuario, DateTimeOffset ahora)
    {
        Asunto = asunto.Trim();
        Cuerpo = cuerpo.Trim();
        Destinatarios = string.Join(',', destinatarios);
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
    }

    public IReadOnlyList<string> ListaDestinatarios => Destinatarios.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// Credencial propia de un cliente ante un proveedor (HU #14865), cifrada con la misma llave que las del proveedor y atada a
/// (cliente, proveedor): copiada a otra fila no se abre. Sin credencial del cliente la consulta no sale al proveedor.
/// </summary>
public sealed class CredencialCliente
{
    private CredencialCliente() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ProveedorId { get; private set; }
    public byte[] Cifrada { get; private set; } = [];
    public DateTimeOffset ActualizadoEn { get; private set; }
    public string ActualizadoPor { get; private set; } = string.Empty;

    public static CredencialCliente Crear(Guid tenantId, Guid proveedorId) =>
        new() { Id = Guid.CreateVersion7(), TenantId = tenantId, ProveedorId = proveedorId };

    public void Asignar(byte[] cifrada, string usuario, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(cifrada);
        if (cifrada.Length == 0)
            throw new ArgumentException("La credencial cifrada no puede estar vacía.", nameof(cifrada));
        Cifrada = cifrada;
        ActualizadoEn = ahora;
        ActualizadoPor = usuario.Trim();
    }
}
