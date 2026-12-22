using System.Net.Mail;

namespace Flit.Iruc.Api.Habilitaciones;

public enum Periodicidad
{
    Diaria = 1,
    Semanal = 2,
    Mensual = 3,
}

public enum EstadoEnvioConsulta
{
    Pendiente = 1,
    Enviado = 2,
    Fallido = 3,
    /// <summary>No salió correo: la consulta no tenía filas o la programación estaba pausada.</summary>
    Omitido = 4,
}

/// <summary>
/// Programación del envío por correo de una consulta guardada (HU #15171, Feature #15170). El correo lleva la tabla en el cuerpo,
/// con tope de <see cref="TopeFilas"/> filas y sin Excel adjunto. Habeas Data: los correos van en columnas propias y no se guarda
/// el cuerpo ya armado ni las filas enviadas; <see cref="Cuerpo"/> es solo el mensaje que escribe el usuario.
/// </summary>
public sealed class ProgramacionConsulta
{
    public const int TopeFilas = 200;
    public const int MaximoDestinatarios = 20;
    public const int LargoMaximoCuerpo = 20_000;

    private ProgramacionConsulta() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ConsultaId { get; private set; }
    public Periodicidad Periodicidad { get; private set; }
    /// <summary>Días ISO (1 lunes … 7 domingo); solo en la periodicidad semanal.</summary>
    public IReadOnlyList<int> DiasSemana { get; private set; } = [];
    /// <summary>Día del mes (1 a 31); solo en la periodicidad mensual.</summary>
    public int? DiaMes { get; private set; }
    public TimeOnly Hora { get; private set; }
    public IReadOnlyList<string> Para { get; private set; } = [];
    public IReadOnlyList<string> Cc { get; private set; } = [];
    public string Asunto { get; private set; } = string.Empty;
    /// <summary>Mensaje opcional del usuario; no incluye la tabla (esa se arma al enviar).</summary>
    public string? Cuerpo { get; private set; }
    public bool Activa { get; private set; }
    public DateTimeOffset? ProximaEjecucion { get; private set; }
    public DateTimeOffset? UltimoEnvio { get; private set; }

    /// <summary>
    /// Alcance de datos resuelto al guardar (HU #15172): <c>true</c> solo si quien la programó era Super Admin y no eligió
    /// compañía. La consulta guardada no lo registra, así que sin esto no se sabría si «sin compañía» significa todas o la suya.
    /// </summary>
    public bool AlcanceGlobal { get; private set; }

    /// <summary>La única compañía cuyos datos puede llevar el correo; nula solo con <see cref="AlcanceGlobal"/>.</summary>
    public Guid? AlcanceTenantId { get; private set; }

    /// <summary>
    /// Si quien la programó veía valores en dinero (fijado al guardar). Falso por defecto: una programación anterior o de quien no ve
    /// dinero nunca manda «Valor cobrado» ni «Total cobrado».
    /// </summary>
    public bool IncluyeDinero { get; private set; }

    public static ProgramacionConsulta Crear(
        Guid tenantId, Guid consultaId, Periodicidad periodicidad, IEnumerable<int>? diasSemana, int? diaMes, TimeOnly hora,
        IEnumerable<string> para, IEnumerable<string>? cc, string asunto, string? cuerpo, DateTimeOffset? proximaEjecucion,
        bool alcanceGlobal = false, Guid? alcanceTenantId = null, bool incluyeDinero = false)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("La compañía es obligatoria.", nameof(tenantId));
        if (consultaId == Guid.Empty)
            throw new ArgumentException("La consulta es obligatoria.", nameof(consultaId));
        if (!Enum.IsDefined(periodicidad))
            throw new ArgumentException("La periodicidad no es válida.", nameof(periodicidad));
        // Sin alcance explícito, el más estrecho: la compañía de la propia programación.
        if (alcanceGlobal && alcanceTenantId is not null || alcanceTenantId == Guid.Empty)
            throw new ArgumentException("El alcance no es válido.", nameof(alcanceTenantId));
        var dias = (diasSemana ?? []).Distinct().Order().ToList();
        if (periodicidad == Periodicidad.Semanal && (dias.Count == 0 || dias.Any(d => d is < 1 or > 7)))
            throw new ArgumentException("Elija al menos un día de la semana (1 a 7).", nameof(diasSemana));
        if (periodicidad != Periodicidad.Semanal && dias.Count > 0)
            throw new ArgumentException("Los días de la semana solo aplican a la periodicidad semanal.", nameof(diasSemana));
        if (periodicidad == Periodicidad.Mensual && diaMes is null or < 1 or > 31)
            throw new ArgumentException("Elija el día del mes (1 a 31).", nameof(diaMes));
        if (periodicidad != Periodicidad.Mensual && diaMes is not null)
            throw new ArgumentException("El día del mes solo aplica a la periodicidad mensual.", nameof(diaMes));
        var destinatarios = NormalizarCorreos(para);
        if (destinatarios.Count is 0 or > MaximoDestinatarios)
            throw new ArgumentException($"Indique entre 1 y {MaximoDestinatarios} destinatarios válidos.", nameof(para));
        var copia = NormalizarCorreos(cc ?? []);
        if (copia.Count > MaximoDestinatarios)
            throw new ArgumentException($"La copia admite máximo {MaximoDestinatarios} correos.", nameof(cc));
        if (string.IsNullOrWhiteSpace(asunto) || asunto.Trim().Length > 200)
            throw new ArgumentException("El asunto es obligatorio (máximo 200 caracteres).", nameof(asunto));
        if (cuerpo is { Length: > LargoMaximoCuerpo })
            throw new ArgumentException("El mensaje admite máximo 20000 caracteres.", nameof(cuerpo));
        return new ProgramacionConsulta
        {
            Id = Guid.CreateVersion7(), TenantId = tenantId, ConsultaId = consultaId, Periodicidad = periodicidad, DiasSemana = dias,
            DiaMes = diaMes, Hora = hora, Para = destinatarios, Cc = copia, Asunto = asunto.Trim(),
            Cuerpo = string.IsNullOrWhiteSpace(cuerpo) ? null : cuerpo.Trim(), Activa = true, ProximaEjecucion = proximaEjecucion,
            AlcanceGlobal = alcanceGlobal, AlcanceTenantId = alcanceGlobal ? null : alcanceTenantId ?? tenantId, IncluyeDinero = incluyeDinero,
        };
    }

    /// <summary>Reemplaza las reglas y el correo con los de <paramref name="nueva"/> (ya validada) y la deja activa.</summary>
    public void Reemplazar(ProgramacionConsulta nueva)
    {
        ArgumentNullException.ThrowIfNull(nueva);
        if (nueva.ConsultaId != ConsultaId || nueva.TenantId != TenantId)
            throw new ArgumentException("La programación es de otra consulta.", nameof(nueva));
        Periodicidad = nueva.Periodicidad;
        DiasSemana = nueva.DiasSemana;
        DiaMes = nueva.DiaMes;
        Hora = nueva.Hora;
        Para = nueva.Para;
        Cc = nueva.Cc;
        Asunto = nueva.Asunto;
        Cuerpo = nueva.Cuerpo;
        ProximaEjecucion = nueva.ProximaEjecucion;
        AlcanceGlobal = nueva.AlcanceGlobal;
        AlcanceTenantId = nueva.AlcanceTenantId;
        IncluyeDinero = nueva.IncluyeDinero;
        Activa = true;
    }

    private static List<string> NormalizarCorreos(IEnumerable<string> correos)
    {
        var resultado = new List<string>();
        foreach (var correo in correos)
        {
            var limpio = (correo ?? string.Empty).Trim().ToLowerInvariant();
            if (limpio.Length is 0 or > 320 || !MailAddress.TryCreate(limpio, out var dir) || dir.Address != limpio)
                throw new ArgumentException("Hay un correo que no es válido.", nameof(correos));
            if (!resultado.Contains(limpio))
                resultado.Add(limpio);
        }
        return resultado;
    }

    public void Pausar() { Activa = false; }

    public void Reanudar(DateTimeOffset proximaEjecucion)
    {
        Activa = true;
        ProximaEjecucion = proximaEjecucion;
    }

    public void Avanzar(DateTimeOffset siguiente) => ProximaEjecucion = siguiente;

    /// <summary>Registra el envío hecho y deja lista la siguiente ejecución.</summary>
    public void RegistrarEnvio(DateTimeOffset enviadoEn, DateTimeOffset? siguiente)
    {
        UltimoEnvio = enviadoEn;
        ProximaEjecucion = siguiente;
    }
}

/// <summary>
/// Un envío de una programación: una fila por ejecución (<see cref="ProgramadaPara"/>), única por programación, así un reintento
/// no duplica el correo. <see cref="ClaimHasta"/> es el arrendamiento de quien lo está enviando: vencido, otro proceso lo toma.
/// </summary>
public sealed class EnvioConsulta
{
    public const int IntentosMaximos = 5;

    /// <summary>Espera antes de cada reintento, creciente.</summary>
    private static readonly TimeSpan[] Esperas = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];

    private EnvioConsulta() { }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ProgramacionId { get; private set; }
    public DateTimeOffset ProgramadaPara { get; private set; }
    public EstadoEnvioConsulta Estado { get; private set; }
    public int Intentos { get; private set; }
    public DateTimeOffset? ClaimHasta { get; private set; }
    public DateTimeOffset? EnviadoEn { get; private set; }

    public static EnvioConsulta Crear(ProgramacionConsulta programacion, DateTimeOffset programadaPara)
    {
        ArgumentNullException.ThrowIfNull(programacion);
        return new EnvioConsulta
        {
            Id = Guid.CreateVersion7(), TenantId = programacion.TenantId, ProgramacionId = programacion.Id,
            ProgramadaPara = programadaPara, Estado = EstadoEnvioConsulta.Pendiente,
        };
    }

    /// <summary>Toma el envío por <paramref name="duracion"/>; falla si otro proceso lo tiene vigente.</summary>
    public bool TomarArrendamiento(DateTimeOffset ahora, TimeSpan duracion)
    {
        if (Estado != EstadoEnvioConsulta.Pendiente || (ClaimHasta is { } hasta && hasta > ahora))
            return false;
        ClaimHasta = ahora + duracion;
        Intentos++;
        return true;
    }

    public void MarcarEnviado(DateTimeOffset ahora)
    {
        Estado = EstadoEnvioConsulta.Enviado;
        EnviadoEn = ahora;
        ClaimHasta = null;
    }

    public void MarcarOmitido()
    {
        Estado = EstadoEnvioConsulta.Omitido;
        ClaimHasta = null;
    }

    /// <summary>
    /// El intento falló: queda pendiente y <see cref="ClaimHasta"/> marca desde cuándo se puede reintentar. Al agotar
    /// <see cref="IntentosMaximos"/> queda fallido.
    /// </summary>
    public void RegistrarFallo(DateTimeOffset ahora)
    {
        if (Intentos >= IntentosMaximos)
            MarcarFallido();
        else
            ClaimHasta = ahora + Esperas[Math.Clamp(Intentos - 1, 0, Esperas.Length - 1)];
    }

    public void MarcarFallido()
    {
        Estado = EstadoEnvioConsulta.Fallido;
        ClaimHasta = null;
    }
}
