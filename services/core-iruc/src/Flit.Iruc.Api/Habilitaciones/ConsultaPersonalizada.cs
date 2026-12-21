using System.Globalization;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Filtros de la consulta personalizada (HU #15164), los mismos que se guardan en «Mis consultas» (HU #15165). Los campos se
/// combinan con Y; varios valores de un mismo campo, con O. <see cref="Periodo"/> es relativo (se resuelve al ejecutar, en hora
/// de Colombia); <see cref="Desde"/> y <see cref="Hasta"/> solo aplican cuando el periodo es «propio» o no se envía.
/// </summary>
public sealed record FiltrosConsulta
{
    /// <summary>Solo lo atiende el Super Admin; para cualquier otro usuario se ignora (ve su compañía).</summary>
    public Guid? TenantId { get; init; }
    public string? Periodo { get; init; }
    public DateOnly? Desde { get; init; }
    public DateOnly? Hasta { get; init; }
    public IReadOnlyList<string>? Servicios { get; init; }
    public IReadOnlyList<string>? Resultados { get; init; }

    /// <summary>Lista pegada tal cual: placas separadas por coma, punto y coma, espacio o salto de línea.</summary>
    public string? Placas { get; init; }

    /// <summary>«fecha» (por defecto, la más reciente primero) o «servicio».</summary>
    public string? Orden { get; init; }
}

public sealed record SolicitudConsultaPersonalizada
{
    public FiltrosConsulta? Filtros { get; init; }
    public IReadOnlyList<string>? Campos { get; init; }
    public int? Pagina { get; init; }
    public int? Tamano { get; init; }
}

/// <summary>Lista cerrada de campos que puede llevar el resultado.</summary>
public static class CamposConsulta
{
    public const string Fecha = "fecha";
    public const string Servicio = "servicio";
    public const string Resultado = "resultado";
    public const string QuienConsulto = "quienConsulto";
    public const string Placa = "placa";
    public const string Compania = "compania";

    /// <summary>Lo cobrado por la consulta (cero si falló). Solo lo ve quien ve dinero.</summary>
    public const string ValorCobrado = "valorCobrado";

    /// <summary>De dónde se hizo la consulta: «Portal web» o «Integración (API)». Lo ven todos.</summary>
    public const string Desde = "desde";

    public static readonly IReadOnlyList<string> Todos = [Fecha, Servicio, Resultado, QuienConsulto, Placa, Compania, ValorCobrado, Desde];

    /// <summary>
    /// «Compañía» es solo del Super Admin y «Valor cobrado», de quien ve dinero (Super Admin o administrador de la compañía): a
    /// cualquier otro usuario se le quitan, también de lo guardado antes o del sistema. Si no le queda ningún campo, recibe todos
    /// los demás que sí puede ver.
    /// </summary>
    public static IReadOnlyList<string> Visibles(IReadOnlyList<string> campos, bool veCompania, bool veDinero)
    {
        ArgumentNullException.ThrowIfNull(campos);
        bool Permitido(string c) => (veCompania || c != Compania) && (veDinero || c != ValorCobrado);
        List<string> visibles = [.. campos.Where(Permitido)];
        return visibles.Count > 0 ? visibles : [.. Todos.Where(Permitido)];
    }
}

/// <summary>Filtros ya validados y normalizados, listos para la base de datos. <see cref="HastaExclusivo"/> no se incluye.</summary>
public sealed record CriterioConsulta(
    DateTimeOffset? Desde, DateTimeOffset? HastaExclusivo, IReadOnlyList<string> Servicios, IReadOnlyList<ResultadoConsumo> Resultados,
    IReadOnlyList<string> Placas, bool PorServicio);

/// <summary>Una fila de la base, sin el contenido cifrado.</summary>
public sealed record FilaConsultaPersonalizada(
    Guid Id, DateTimeOffset OcurridoEn, string ServicioNombre, ResultadoConsumo Resultado, string NombreUsuario, string? Placa, string Compania,
    decimal ValorCobrado = 0m, string Origen = "")
{
    public string Desde => OrigenConsumo.Legible(Origen);
}

/// <summary>
/// Cada fila trae «id» y solo los campos pedidos. <c>Desde</c> y <c>Hasta</c> son las fechas que se aplicaron (nulas = sin acotar).
/// <c>TotalCobrado</c> suma todas las filas del filtro (no solo la página) y es nulo para quien no ve dinero.
/// </summary>
public sealed record ResultadoConsultaPersonalizada(
    int Total, int Pagina, int Tamano, DateOnly? Desde, DateOnly? Hasta, IReadOnlyList<string> Campos,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Filas, decimal? TotalCobrado = null);

/// <summary>Validación y normalización de filtros y campos; la comparten la consulta y el guardado.</summary>
public static class ReglasConsulta
{
    public const int PlacasMaximas = 500;
    public const int LargoMaximoPlacas = 10_000;
    public const int ServiciosMaximos = 50;
    public const string SinColumnas = "Deja al menos una columna.";

    /// <summary>Colombia no tiene horario de verano: UTC-5 fijo.</summary>
    public static readonly TimeSpan ZonaColombia = TimeSpan.FromHours(-5);

    private static readonly string[] Periodos = ["hoy", "7dias", "30dias", "todo", "propio"];
    private static readonly string[] Ordenes = ["fecha", "servicio"];
    private static readonly char[] Separadores = [' ', ',', ';', '\n', '\r', '\t'];

    /// <summary>Campos pedidos en el orden de <see cref="CamposConsulta.Todos"/> y sin repetidos.</summary>
    public static (IReadOnlyList<string> Campos, string? Error) Campos(IReadOnlyList<string>? pedidos)
    {
        if (pedidos is null || pedidos.Count == 0)
            return ([], SinColumnas);
        if (pedidos.Any(p => !CamposConsulta.Todos.Contains(p, StringComparer.Ordinal)))
            return ([], $"Campo no permitido. Los campos son: {string.Join(", ", CamposConsulta.Todos)}.");
        return ([.. CamposConsulta.Todos.Where(c => pedidos.Contains(c, StringComparer.Ordinal))], null);
    }

    /// <summary>Placas normalizadas y sin repetidos. Una entrada que no sea placa es un error: ignorarla ampliaría el resultado.</summary>
    public static (IReadOnlyList<string> Placas, string? Error) Placas(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return ([], null);
        if (texto.Length > LargoMaximoPlacas)
            return ([], $"Escribe máximo {PlacasMaximas} placas.");
        var placas = new HashSet<string>(StringComparer.Ordinal);
        var malas = new List<string>();
        foreach (var parte in texto.Split(Separadores, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (PlacaConsulta.Normalizar(parte) is { } placa)
                placas.Add(placa);
            else
                malas.Add(parte.Length > PlacaConsulta.LongitudMaxima ? parte[..PlacaConsulta.LongitudMaxima] : parte);
        }

        if (malas.Count > 0)
            return ([], $"Estas placas no son válidas: {string.Join(", ", malas.Take(5))}.");
        return placas.Count > PlacasMaximas ? ([], $"Escribe máximo {PlacasMaximas} placas.") : ([.. placas], null);
    }

    public static (CriterioConsulta? Criterio, DateOnly? Desde, DateOnly? Hasta, string Campo, string? Error) Criterio(FiltrosConsulta f, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(f);
        (CriterioConsulta?, DateOnly?, DateOnly?, string, string?) Mal(string campo, string error) => (null, null, null, campo, error);

        var periodo = string.IsNullOrWhiteSpace(f.Periodo) ? "propio" : f.Periodo.Trim().ToLowerInvariant();
        if (!Periodos.Contains(periodo))
            return Mal("periodo", $"El periodo debe ser: {string.Join(", ", Periodos)}.");
        var hoy = DateOnly.FromDateTime(ahora.ToOffset(ZonaColombia).DateTime);
        var (desde, hasta) = periodo switch
        {
            "hoy" => ((DateOnly?)hoy, (DateOnly?)hoy),
            "7dias" => (hoy.AddDays(-6), hoy),
            "30dias" => (hoy.AddDays(-29), hoy),
            "todo" => (null, null),
            _ => (f.Desde, f.Hasta),
        };
        if (desde is { } d && hasta is { } h && d > h)
            return Mal("desde", "La fecha inicial no puede ser posterior a la final.");
        if (hasta == DateOnly.MaxValue)
            return Mal("hasta", "La fecha final no es válida.");

        var servicios = (f.Servicios ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(ServicioCatalogo.NormalizarCodigo).Distinct().ToList();
        if (servicios.Count > ServiciosMaximos)
            return Mal("servicios", $"Elige máximo {ServiciosMaximos} servicios.");

        var resultados = new List<ResultadoConsumo>();
        foreach (var texto in f.Resultados ?? [])
        {
            var valido = Enum.GetValues<ResultadoConsumo>().Where(v => string.Equals(v.ToString(), texto, StringComparison.OrdinalIgnoreCase)).ToList();
            if (valido.Count != 1)
                return Mal("resultados", "El resultado debe ser Exitosa o Fallida.");
            resultados.Add(valido[0]);
        }

        var (placas, errorPlacas) = Placas(f.Placas);
        if (errorPlacas is not null)
            return Mal("placas", errorPlacas);

        var orden = string.IsNullOrWhiteSpace(f.Orden) ? "fecha" : f.Orden.Trim().ToLowerInvariant();
        if (!Ordenes.Contains(orden))
            return Mal("orden", "El orden debe ser fecha o servicio.");

        var criterio = new CriterioConsulta(
            Instante(desde), Instante(hasta?.AddDays(1)), servicios, [.. resultados.Distinct()], placas, orden == "servicio");
        return (criterio, desde, hasta, string.Empty, null);
    }

    // Npgsql solo compara instantes en UTC: la medianoche de Colombia se convierte antes de consultar.
    private static DateTimeOffset? Instante(DateOnly? dia) =>
        dia is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), ZonaColombia).ToUniversalTime() : null;
}

/// <summary>
/// Consulta personalizada (HU #15164). El cliente solo ve su compañía aunque pida otra; el Super Admin, la que elija o todas.
/// Nunca toca el contenido cifrado.
/// </summary>
public sealed class ConsultaPersonalizadaHandler(IConsumosRepositorio consumos, TimeProvider reloj)
{
    public const int TamanoPorDefecto = 20;
    private static readonly int[] Tamanos = [10, 20, 30, 50];

    public async Task<ResultadoOperacion<ResultadoConsultaPersonalizada>> EjecutarAsync(
        Alcance quien, SolicitudConsultaPersonalizada solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(solicitud);
        static ResultadoOperacion<ResultadoConsultaPersonalizada> Mal(string campo, string error) =>
            ResultadoOperacion<ResultadoConsultaPersonalizada>.Falla(EstadoOperacion.Invalido, campo, error);

        if (!quien.EsSuperAdmin && quien.TenantId is null)
            return ResultadoOperacion<ResultadoConsultaPersonalizada>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");

        var (campos, errorCampos) = ReglasConsulta.Campos(solicitud.Campos);
        if (errorCampos is not null)
            return Mal("campos", errorCampos);

        campos = CamposConsulta.Visibles(campos, quien.EsSuperAdmin, quien.VeDinero);

        var pagina = solicitud.Pagina ?? 1;
        var tamano = solicitud.Tamano ?? TamanoPorDefecto;
        if (!Tamanos.Contains(tamano))
            return Mal("tamano", "El tamaño de página debe ser 10, 20, 30 o 50.");
        if (pagina < 1 || pagina > int.MaxValue / tamano)
            return Mal("pagina", "La página no es válida.");

        var filtros = solicitud.Filtros ?? new FiltrosConsulta();
        var (criterio, desde, hasta, campo, error) = ReglasConsulta.Criterio(filtros, reloj.GetUtcNow());
        if (criterio is null)
            return Mal(campo, error!);

        var tenant = quien.EsSuperAdmin ? (filtros.TenantId == Guid.Empty ? null : filtros.TenantId) : quien.TenantId;
        var (total, filas) = await consumos.BuscarAsync(tenant, criterio, (pagina - 1) * tamano, tamano, ct).ConfigureAwait(false);
        decimal? totalCobrado = quien.VeDinero ? await consumos.TotalCobradoAsync(tenant, criterio, ct).ConfigureAwait(false) : null;
        return ResultadoOperacion<ResultadoConsultaPersonalizada>.Ok(new ResultadoConsultaPersonalizada(
            total, pagina, tamano, desde, hasta, campos, [.. filas.Select(f => Proyectar(f, campos))], totalCobrado));
    }

    private static Dictionary<string, object?> Proyectar(FilaConsultaPersonalizada f, IReadOnlyList<string> campos)
    {
        var fila = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = f.Id.ToString("D", CultureInfo.InvariantCulture) };
        foreach (var campo in campos)
        {
            fila[campo] = campo switch
            {
                CamposConsulta.Fecha => f.OcurridoEn,
                CamposConsulta.Servicio => f.ServicioNombre,
                CamposConsulta.Resultado => f.Resultado.ToString(),
                // Sin nombre en el token, igual que el historial: se muestra la compañía.
                CamposConsulta.QuienConsulto => f.NombreUsuario.Length > 0 ? f.NombreUsuario : f.Compania,
                CamposConsulta.Placa => f.Placa,
                CamposConsulta.ValorCobrado => f.ValorCobrado,
                CamposConsulta.Desde => f.Desde,
                _ => f.Compania,
            };
        }

        return fila;
    }
}
