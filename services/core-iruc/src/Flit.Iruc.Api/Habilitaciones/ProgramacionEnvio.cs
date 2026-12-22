using System.Globalization;
using System.Text.Json;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>El correo que escribe el usuario: sirve para guardar la programación y para «Enviar ahora».</summary>
public record SolicitudMensajeEnvio
{
    public IReadOnlyList<string>? Para { get; init; }
    public IReadOnlyList<string>? Cc { get; init; }
    public string? Asunto { get; init; }
    public string? Cuerpo { get; init; }
}

public sealed record SolicitudProgramacion : SolicitudMensajeEnvio
{
    /// <summary>«semanal» o «mensual».</summary>
    public string? Periodicidad { get; init; }

    /// <summary>1 lunes … 7 domingo (solo semanal).</summary>
    public IReadOnlyList<int>? DiasSemana { get; init; }

    /// <summary>1 a 28 (solo mensual).</summary>
    public int? DiaMes { get; init; }

    /// <summary>Hora en punto de Colombia, «HH:00».</summary>
    public string? Hora { get; init; }
}

public sealed record SolicitudVistaPrevia
{
    public string? Asunto { get; init; }
    public string? Cuerpo { get; init; }
}

public sealed record ProgramacionVista(
    Guid ConsultaId, string Periodicidad, IReadOnlyList<int> DiasSemana, int? DiaMes, string Hora, IReadOnlyList<string> Para,
    IReadOnlyList<string> Cc, string Asunto, string? Cuerpo, bool Activa, DateTimeOffset? ProximaEjecucion, DateTimeOffset? UltimoEnvio,
    bool TodasLasCompanias, Guid? TenantId);

public sealed record TextoSugeridoVista(string Asunto, string Cuerpo);

public sealed record VistaPreviaCorreo(string Asunto, string Html, int Total, int Incluidas);

/// <summary>Destinatarios ya validados, en minúsculas y sin repetidos; una copia que ya está en Para se descarta.</summary>
public sealed record MensajeValido(IReadOnlyList<string> Para, IReadOnlyList<string> Cc, string Asunto, string? Cuerpo);

public static class ReglasEnvio
{
    public const int MaximoCorreos = 10;
    public const int AsuntoMaximo = 200;
    public const int DiaMesMaximo = 28;
    public const string SinPara = "Escribe al menos un Para.";
    public const string SinDia = "Elige al menos un día.";
    public const string SistemaNoSeProgramaSinGuardar = "Para programar su envío, primero guárdala como propia.";

    public static MensajeValido? Validar(SolicitudMensajeEnvio s, Dictionary<string, string[]> errores)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(errores);
        var para = Correos(s.Para, "para", errores);
        var cc = Correos(s.Cc, "cc", errores).Except(para, StringComparer.Ordinal).ToList();
        if (para.Count == 0)
            errores["para"] = [SinPara];
        else if (para.Count + cc.Count > MaximoCorreos)
            errores["para"] = [$"Máximo {MaximoCorreos} correos entre Para y CC."];
        ValidarTexto(s.Asunto, s.Cuerpo, errores);
        return errores.Count > 0 ? null : new MensajeValido(para, cc, s.Asunto!.Trim(), string.IsNullOrWhiteSpace(s.Cuerpo) ? null : s.Cuerpo.Trim());
    }

    public static void ValidarTexto(string? asunto, string? cuerpo, Dictionary<string, string[]> errores)
    {
        ArgumentNullException.ThrowIfNull(errores);
        if (string.IsNullOrWhiteSpace(asunto) || asunto.Trim().Length > AsuntoMaximo || asunto.Any(char.IsControl))
            errores["asunto"] = [$"Escribe el asunto en una sola línea (máximo {AsuntoMaximo} caracteres)."];
        else if (VariablesConsulta.Desconocidas(asunto) is { Count: > 0 } da)
            errores["asunto"] = [Desconocida(da)];
        else if (VariablesConsulta.UsaTabla(asunto))
            errores["asunto"] = ["La variable {{tabla}} solo va en el cuerpo."];
        if (cuerpo is { Length: > ProgramacionConsulta.LargoMaximoCuerpo })
            errores["cuerpo"] = ["El cuerpo admite máximo 20000 caracteres."];
        else if (VariablesConsulta.Desconocidas(cuerpo) is { Count: > 0 } dc)
            errores["cuerpo"] = [Desconocida(dc)];
    }

    private static string Desconocida(IEnumerable<string> variables) =>
        $"Variable desconocida: {string.Join(", ", variables.Select(v => "{{" + v + "}}"))}.";

    private static List<string> Correos(IReadOnlyList<string>? correos, string campo, Dictionary<string, string[]> errores)
    {
        var limpios = (correos ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        var malos = limpios.Where(c => !AvisosHandler.CorreoValido(c)).Take(5).ToList();
        if (malos.Count > 0)
            errores[campo] = [$"Correo no válido: {string.Join(", ", malos)}."];
        return limpios;
    }
}

public interface IProgramacionesRepositorio
{
    Task<ProgramacionConsulta?> ObtenerPorConsultaAsync(Guid consultaId, CancellationToken ct);

    void Agregar(ProgramacionConsulta programacion);

    /// <summary>Da por omitidos los envíos pendientes (incluidos los que esperan reintento): ya no salen.</summary>
    Task OmitirPendientesAsync(Guid programacionId, CancellationToken ct);

    /// <summary>
    /// Programaciones de una compañía con el nombre de su consulta y el resultado del último envío, en una sola consulta.
    /// Con <paramref name="todas"/> falso, solo las de <paramref name="propietario"/>. Nunca devuelve correos, solo cuántos.
    /// </summary>
    Task<IReadOnlyList<FilaProgramacion>> ListarAsync(Guid tenantId, string propietario, bool todas, int tope, CancellationToken ct);

    /// <returns>Falso si otra petición programó la misma consulta al mismo tiempo.</returns>
    Task<bool> GuardarAsync(CancellationToken ct);
}

/// <summary>
/// Programación del envío de una consulta propia (HU #15172). Solo su dueño la ve o la cambia. Al guardar se fija el alcance de
/// datos de quien la programa (<see cref="AlcanceEnvio"/>); el despachador no lo recalcula.
/// </summary>
public sealed class ProgramacionEnvioHandler(
    IConsultasGuardadasRepositorio consultas, IProgramacionesRepositorio programaciones, ArmadorCorreoConsulta armador, TimeProvider reloj)
{
    private const string SinProgramacion = "La consulta no tiene envío programado.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ResultadoOperacion<ProgramacionVista>> ObtenerAsync(Alcance quien, string id, CancellationToken ct)
    {
        var (consulta, falla) = await ConsultaPropiaAsync<ProgramacionVista>(consultas, quien, id, ct).ConfigureAwait(false);
        if (consulta is null)
            return falla!;
        return await programaciones.ObtenerPorConsultaAsync(consulta.Id, ct).ConfigureAwait(false) is { } p
            ? ResultadoOperacion<ProgramacionVista>.Ok(Vista(p))
            : ResultadoOperacion<ProgramacionVista>.Falla(EstadoOperacion.NoEncontrado, "programacion", SinProgramacion);
    }

    public async Task<ResultadoOperacion<ProgramacionVista>> GuardarAsync(Alcance quien, string id, SolicitudProgramacion solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (consulta, falla) = await ConsultaPropiaAsync<ProgramacionVista>(consultas, quien, id, ct).ConfigureAwait(false);
        if (consulta is null)
            return falla!;

        var errores = new Dictionary<string, string[]>();
        var (periodicidad, dias, diaMes, hora) = ValidarCalendario(solicitud, errores);
        var mensaje = ReglasEnvio.Validar(solicitud, errores);
        if (mensaje is null || errores.Count > 0)
            return new ResultadoOperacion<ProgramacionVista>(EstadoOperacion.Invalido, default, errores);

        var alcance = AlcanceEnvio.De(quien, Filtros(consulta));
        var nueva = ProgramacionConsulta.Crear(
            consulta.TenantId, consulta.Id, periodicidad, dias, diaMes, hora, mensaje.Para, mensaje.Cc, mensaje.Asunto, mensaje.Cuerpo,
            CalculoProximaEjecucion.Siguiente(periodicidad, dias, diaMes, hora, reloj.GetUtcNow()), alcance.Global, alcance.Empresa, alcance.VeDinero == true);
        var actual = await programaciones.ObtenerPorConsultaAsync(consulta.Id, ct).ConfigureAwait(false);
        if (actual is null)
            programaciones.Agregar(actual = nueva);
        else
            actual.Reemplazar(nueva);

        return await programaciones.GuardarAsync(ct).ConfigureAwait(false)
            ? ResultadoOperacion<ProgramacionVista>.Ok(Vista(actual))
            : ResultadoOperacion<ProgramacionVista>.Falla(EstadoOperacion.Conflicto, "programacion", "La programación cambió mientras guardabas. Intenta de nuevo.");
    }

    /// <summary>Detiene los envíos: ni los programados ni los reintentos pendientes salen. Repetirlo no falla.</summary>
    public async Task<ResultadoOperacion<ProgramacionVista>> PausarAsync(Alcance quien, string id, CancellationToken ct)
    {
        var (programacion, falla) = await ProgramacionPropiaAsync(quien, id, ct).ConfigureAwait(false);
        if (programacion is null)
            return falla!;

        // Primero la pausa: así el despachador no materializa otro envío después de omitir los pendientes.
        programacion.Pausar();
        await programaciones.GuardarAsync(ct).ConfigureAwait(false);
        await programaciones.OmitirPendientesAsync(programacion.Id, ct).ConfigureAwait(false);
        return ResultadoOperacion<ProgramacionVista>.Ok(Vista(programacion));
    }

    /// <summary>Reactiva desde ahora, sin enviar lo atrasado. Si ya está activa no cambia nada.</summary>
    public async Task<ResultadoOperacion<ProgramacionVista>> ReanudarAsync(Alcance quien, string id, CancellationToken ct)
    {
        var (p, falla) = await ProgramacionPropiaAsync(quien, id, ct).ConfigureAwait(false);
        if (p is null)
            return falla!;

        if (!p.Activa)
        {
            await programaciones.OmitirPendientesAsync(p.Id, ct).ConfigureAwait(false);
            p.Reanudar(CalculoProximaEjecucion.Siguiente(p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, reloj.GetUtcNow()));
            await programaciones.GuardarAsync(ct).ConfigureAwait(false);
        }

        return ResultadoOperacion<ProgramacionVista>.Ok(Vista(p));
    }

    private async Task<(ProgramacionConsulta? Programacion, ResultadoOperacion<ProgramacionVista>? Falla)> ProgramacionPropiaAsync(
        Alcance quien, string id, CancellationToken ct)
    {
        var (consulta, falla) = await ConsultaPropiaAsync<ProgramacionVista>(consultas, quien, id, ct).ConfigureAwait(false);
        if (consulta is null)
            return (null, falla);
        return await programaciones.ObtenerPorConsultaAsync(consulta.Id, ct).ConfigureAwait(false) is { } p
            ? (p, null)
            : (null, ResultadoOperacion<ProgramacionVista>.Falla(EstadoOperacion.NoEncontrado, "programacion", SinProgramacion));
    }

    /// <summary>Cómo queda el correo con los datos de hoy, sin guardar ni enviar nada.</summary>
    public async Task<ResultadoOperacion<VistaPreviaCorreo>> VistaPreviaAsync(Alcance quien, string id, SolicitudVistaPrevia solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        var (consulta, falla) = await ConsultaPropiaAsync<VistaPreviaCorreo>(consultas, quien, id, ct).ConfigureAwait(false);
        if (consulta is null)
            return falla!;
        var errores = new Dictionary<string, string[]>();
        ReglasEnvio.ValidarTexto(solicitud.Asunto, solicitud.Cuerpo, errores);
        if (errores.Count > 0)
            return new ResultadoOperacion<VistaPreviaCorreo>(EstadoOperacion.Invalido, default, errores);

        var correo = await armador
            .ArmarAsync(consulta, AlcanceEnvio.De(quien, Filtros(consulta)), solicitud.Asunto!.Trim(), solicitud.Cuerpo, ct).ConfigureAwait(false);
        return ResultadoOperacion<VistaPreviaCorreo>.Ok(new VistaPreviaCorreo(correo.Asunto, correo.Html, correo.Total, correo.Incluidas));
    }

    internal static FiltrosConsulta Filtros(ConsultaGuardada consulta) =>
        JsonSerializer.Deserialize<FiltrosConsulta>(consulta.Filtros, Json) ?? new FiltrosConsulta();

    /// <summary>La consulta, solo si es propia de quien pide; las del sistema no tienen calendario.</summary>
    internal static async Task<(ConsultaGuardada? Consulta, ResultadoOperacion<T>? Falla)> ConsultaPropiaAsync<T>(
        IConsultasGuardadasRepositorio consultas, Alcance quien, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        static (ConsultaGuardada?, ResultadoOperacion<T>?) Mal(EstadoOperacion estado, string campo, string error) =>
            (null, ResultadoOperacion<T>.Falla(estado, campo, error));

        if (MisConsultasHandler.Dueno(quien) is not { } dueno)
            return Mal(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");
        if (MisConsultasHandler.EsDelSistema(id))
            return Mal(EstadoOperacion.Conflicto, "id", ReglasEnvio.SistemaNoSeProgramaSinGuardar);
        var consulta = Guid.TryParse(id, out var guid)
            ? await consultas.ObtenerAsync(guid, dueno.Tenant, dueno.Propietario, ct).ConfigureAwait(false)
            : null;
        return consulta is null ? Mal(EstadoOperacion.NoEncontrado, "id", "La consulta no existe.") : (consulta, null);
    }

    private static (Periodicidad, IReadOnlyList<int>, int?, TimeOnly) ValidarCalendario(SolicitudProgramacion s, Dictionary<string, string[]> errores)
    {
        Periodicidad? periodicidad = s.Periodicidad?.Trim().ToLowerInvariant() switch
        {
            "semanal" => Periodicidad.Semanal,
            "mensual" => Periodicidad.Mensual,
            _ => null,
        };
        if (periodicidad is null)
            errores["periodicidad"] = ["La periodicidad debe ser semanal o mensual."];

        List<int> dias = [];
        int? diaMes = null;
        if (periodicidad == Periodicidad.Semanal)
        {
            dias = [.. (s.DiasSemana ?? []).Distinct().Order()];
            if (dias.Count == 0)
                errores["diasSemana"] = [ReglasEnvio.SinDia];
            else if (dias.Any(d => d is < 1 or > 7))
                errores["diasSemana"] = ["Los días van de 1 (lunes) a 7 (domingo)."];
        }
        else if (periodicidad == Periodicidad.Mensual)
        {
            diaMes = s.DiaMes;
            if (diaMes is null or < 1 or > ReglasEnvio.DiaMesMaximo)
                errores["diaMes"] = [$"Elige un día del mes entre 1 y {ReglasEnvio.DiaMesMaximo}."];
        }

        if (!TimeOnly.TryParseExact(s.Hora?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora) || hora.Minute != 0)
            errores["hora"] = ["Elige una hora en punto (HH:00)."];
        return (periodicidad ?? Periodicidad.Semanal, dias, diaMes, hora);
    }

    private static ProgramacionVista Vista(ProgramacionConsulta p) => new(
        p.ConsultaId, p.Periodicidad.ToString().ToLowerInvariant(), p.DiasSemana, p.DiaMes, p.Hora.ToString("HH:mm", CultureInfo.InvariantCulture),
        p.Para, p.Cc, p.Asunto, p.Cuerpo, p.Activa, p.Activa ? p.ProximaEjecucion : null, p.UltimoEnvio, p.AlcanceGlobal, p.AlcanceTenantId);
}
