using Flit.Iruc.Api.Catalogo;
using System.Globalization;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Una programación de envío tal como sale de la base, lista para armar la vista. Nunca trae correos: solo cuántos son
/// (Habeas Data). <see cref="UltimoEstado"/> es el del último envío que terminó (entregado o fallido).
/// </summary>
public sealed record FilaProgramacion(
    Guid ConsultaId, string Nombre, Periodicidad Periodicidad, IReadOnlyList<int> DiasSemana, int? DiaMes, TimeOnly Hora, bool Activa,
    DateTimeOffset? ProximaEjecucion, int Destinatarios, EstadoEnvioConsulta? UltimoEstado, DateTimeOffset? UltimaFecha, bool EsMia);

public sealed record UltimoEnvioVista(DateTimeOffset Fecha, bool Entregado);

/// <summary>
/// Una programación en el Inicio. <see cref="Frecuencia"/> es legible («Lunes 8:00», «Día 1 de cada mes, 8:00»); <see cref="Estado"/>,
/// «Activa» o «En pausa». <see cref="ProximoEnvio"/> es nulo si está en pausa; <see cref="Destinatarios"/> es solo la cantidad.
/// </summary>
public sealed record ProgramacionResumen(
    Guid ConsultaId, string Nombre, string Periodicidad, string Frecuencia, string Hora, bool Activa, string Estado,
    UltimoEnvioVista? UltimoEnvio, DateTimeOffset? ProximoEnvio, int Destinatarios, bool EsMia);

public sealed record ListaProgramaciones(int Total, int Activas, int EnPausa, IReadOnlyList<ProgramacionResumen> Programaciones);

/// <summary>
/// Envíos programados de la compañía para el Inicio (<c>GET /reportes/programaciones</c>). Cada usuario ve las suyas (es lo que hoy
/// puede ver y crear); el administrador de la compañía y el Super Admin que elige una compañía ven las de toda la compañía.
/// Una sola consulta a la base, sin leer lo enviado.
/// </summary>
public sealed class ProgramacionesListaHandler(IProgramacionesRepositorio programaciones)
{
    public const int Tope = 200;

    public async Task<ResultadoOperacion<ListaProgramaciones>> ListarAsync(Alcance quien, Guid? tenantPedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        var (permitido, tenant) = quien.Resolver(tenantPedido);
        if (!permitido || !quien.Valido)
            return ResultadoOperacion<ListaProgramaciones>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");

        var compania = tenant ?? quien.TenantId ?? MisConsultasHandler.CompaniaPlataforma;
        var todas = quien.EsAdminCompania || (quien.EsSuperAdmin && tenantPedido is not null);
        var filas = await programaciones.ListarAsync(compania, quien.Usuario.Trim(), todas, Tope, ct).ConfigureAwait(false);
        var vistas = filas.Select(Vista).ToList();
        return ResultadoOperacion<ListaProgramaciones>.Ok(new ListaProgramaciones(
            vistas.Count, vistas.Count(v => v.Activa), vistas.Count(v => !v.Activa), vistas));
    }

    private static ProgramacionResumen Vista(FilaProgramacion f) => new(
        f.ConsultaId, f.Nombre, f.Periodicidad.ToString().ToLowerInvariant(), Frecuencia(f.Periodicidad, f.DiasSemana, f.DiaMes, f.Hora),
        f.Hora.ToString("HH:mm", CultureInfo.InvariantCulture), f.Activa, f.Activa ? "Activa" : "En pausa",
        f.UltimoEstado is { } e && f.UltimaFecha is { } fecha ? new UltimoEnvioVista(fecha, e == EstadoEnvioConsulta.Enviado) : null,
        f.Activa ? f.ProximaEjecucion : null, f.Destinatarios, f.EsMia);

    private static readonly string[] Dias = ["lunes", "martes", "miércoles", "jueves", "viernes", "sábado", "domingo"];

    /// <summary>«Lunes 8:00», «Lunes y jueves 8:00», «Día 1 de cada mes, 8:00»: la hora es la de Colombia, sin cero a la izquierda.</summary>
    public static string Frecuencia(Periodicidad periodicidad, IReadOnlyList<int> diasSemana, int? diaMes, TimeOnly hora)
    {
        ArgumentNullException.ThrowIfNull(diasSemana);
        var h = $"{hora.Hour}:{hora.Minute:00}";
        switch (periodicidad)
        {
            case Periodicidad.Mensual:
                return $"Día {diaMes ?? 1} de cada mes, {h}";
            case Periodicidad.Semanal:
                var nombres = diasSemana.Distinct().Order().Where(d => d is >= 1 and <= 7).Select(d => Dias[d - 1]).ToList();
                var lista = nombres.Count switch
                {
                    0 => "Cada semana",
                    1 => nombres[0],
                    _ => string.Join(", ", nombres.Take(nombres.Count - 1)) + " y " + nombres[^1],
                };
                return $"{char.ToUpperInvariant(lista[0])}{lista[1..]} {h}";
            default:
                return $"Todos los días {h}";
        }
    }
}
