using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Saneamiento;

namespace Flit.Diagnostico.Api.Modulos.Saneamiento;

/// <summary>
/// Mapa cerrado de la reconsulta (HU #14810, ADR-0095): qué celda se reconsulta por cada fuente de saneamiento (SOAT y RTM comparten
/// la RUNT; el impuesto es la celda IMPUESTO_DEPARTAMENTAL) y la clave de su nodo en el jsonb. La clave sale siempre de la fuente de la
/// celda (servidor), nunca de un mensaje.
/// </summary>
internal static class MapaReconsulta
{
    private static readonly Fuente[] Celdas = [Fuente.Runt, Fuente.SimitVehiculo, Fuente.SimitPropietario, Fuente.SimitLocatario, Fuente.ImpuestoDepartamental];

    /// <summary>La celda que se reconsulta para <paramref name="fuente"/>; <see cref="FuenteSaneamiento.Otro"/> no tiene celda.</summary>
    public static Fuente CeldaDe(FuenteSaneamiento fuente) => fuente switch
    {
        FuenteSaneamiento.SimitVehiculo => Fuente.SimitVehiculo,
        FuenteSaneamiento.SimitPropietario => Fuente.SimitPropietario,
        FuenteSaneamiento.SimitLocatario => Fuente.SimitLocatario,
        FuenteSaneamiento.Impuesto => Fuente.ImpuestoDepartamental,
        FuenteSaneamiento.Soat or FuenteSaneamiento.Rtm => Fuente.Runt,
        _ => throw new ArgumentOutOfRangeException(nameof(fuente), fuente, "La fuente no tiene celda que reconsultar."),
    };

    /// <summary>Verdadero si la celda de <paramref name="fuente"/> puede tener reconsulta.</summary>
    public static bool EsCelda(Fuente fuente) => Celdas.Contains(fuente);

    /// <summary>Fuentes de saneamiento que cubre la celda. SOAT y RTM comparten la RUNT.</summary>
    public static IReadOnlyList<FuenteSaneamiento> FuentesDe(Fuente celda) => celda switch
    {
        Fuente.Runt => [FuenteSaneamiento.Soat, FuenteSaneamiento.Rtm],
        Fuente.SimitVehiculo => [FuenteSaneamiento.SimitVehiculo],
        Fuente.SimitPropietario => [FuenteSaneamiento.SimitPropietario],
        Fuente.SimitLocatario => [FuenteSaneamiento.SimitLocatario],
        Fuente.ImpuestoDepartamental => [FuenteSaneamiento.Impuesto],
        _ => throw new ArgumentOutOfRangeException(nameof(celda), celda, "La celda no admite reconsulta."),
    };

    /// <summary>La clave del nodo de la celda en <c>consultas</c>; lanza si la fuente está fuera del mapa (antes de escribir nada).</summary>
    public static string Clave(Fuente celda) =>
        EsCelda(celda) ? CodigosDeEnum.Codigo(celda) : throw new ArgumentOutOfRangeException(nameof(celda), celda, "La celda no admite reconsulta.");
}

/// <summary>
/// El jsonb <c>diagnostico.saneamientos.reconsulta</c> completo (HU #14810; forma cerrada por <c>ck_saneamientos_reconsulta_forma</c>):
/// versión, inicio, plazo y un nodo por celda consultada. Solo lo leen y escriben <see cref="LanzadorReconsulta"/>,
/// <see cref="ManejadorReconsulta"/> y la cancelación del DELETE; las lecturas de la API usan <see cref="LecturaReconsulta"/>, que no
/// materializa los campos internos. Nunca va a logs.
/// </summary>
internal sealed record ReconsultaGuardada(int V, DateTimeOffset IniciadaEn, DateTimeOffset VenceEn, Dictionary<string, NodoReconsulta> Consultas)
{
    public const int Version = 1;

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public string Serializar() => JsonSerializer.Serialize(this, Json);

    /// <summary>El jsonb leído; null si no hay o no tiene la forma esperada.</summary>
    public static ReconsultaGuardada? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<ReconsultaGuardada>(json, Json) is { Consultas: not null } leida ? leida : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>El nodo cuyo <c>trabajo_id</c> es <paramref name="trabajo"/> en la celda <paramref name="clave"/>; null si no es de este trabajo.</summary>
    public NodoReconsulta? NodoDe(string clave, Guid trabajo) =>
        Consultas.TryGetValue(clave, out var nodo) && nodo.TrabajoId == trabajo ? nodo : null;

    /// <summary>La reconsulta con el nodo <paramref name="clave"/> reemplazado.</summary>
    public ReconsultaGuardada Con(string clave, NodoReconsulta nodo) =>
        this with { Consultas = new Dictionary<string, NodoReconsulta>(Consultas, StringComparer.Ordinal) { [clave] = nodo } };

    /// <summary>
    /// DELETE de la compañía (HU #14810): las consultas sin terminar quedan NO_CONFIRMADO / CANCELADA, sin parcial ni reintento pendiente;
    /// conservan su <c>trabajo_id</c> para reconocer (y registrar como consumo) un resultado tardío. Devuelve cuántas canceló.
    /// </summary>
    public (ReconsultaGuardada Reconsulta, int Canceladas) Cancelar(DateTimeOffset ahora)
    {
        var canceladas = 0;
        var consultas = new Dictionary<string, NodoReconsulta>(StringComparer.Ordinal);
        foreach (var (clave, nodo) in Consultas)
        {
            if (nodo.Terminado)
            {
                consultas[clave] = nodo;
                continue;
            }

            canceladas++;
            consultas[clave] = nodo.Cerrar(_ => EstadoFuenteReconsulta.NoConfirmado, MotivoReconsulta.Cancelada, ahora);
        }

        return (this with { Consultas = consultas }, canceladas);
    }
}

/// <summary>
/// Una celda consultada dentro de la reconsulta: el estado de cada fuente que cubre (SOAT y RTM en la RUNT), el motivo si no se pudo
/// confirmar, el reintento (<c>intentos_auto</c>, <c>disponible_desde</c>), el trabajo vigente, cuándo salió y terminó, y lo que ya
/// respondieron las personas mientras faltan otras (<c>payload_parcial</c>, null al terminar).
/// </summary>
internal sealed record NodoReconsulta(
    Dictionary<string, string> Fuentes, string? Motivo, int IntentosAuto, Guid? TrabajoId, DateTimeOffset? DisponibleDesde, DateTimeOffset? LanzadaEn,
    DateTimeOffset? TerminadaEn, JsonElement? PayloadParcial)
{
    [JsonIgnore]
    public bool Terminado => TerminadaEn is not null;

    /// <summary>Nodo en curso de un trabajo recién publicado.</summary>
    public static NodoReconsulta EnCurso(IEnumerable<FuenteSaneamiento> fuentes, Guid trabajo, DateTimeOffset ahora, string? parcial) =>
        new(Todas(fuentes, EstadoFuenteReconsulta.EnCurso), null, 0, trabajo, null, ahora, null, Parcial(parcial));

    /// <summary>Nodo que no salió (nada que consultar): ya terminado, NO_CONFIRMADO / ERROR_DEFINITIVO.</summary>
    public static NodoReconsulta SinConsulta(IEnumerable<FuenteSaneamiento> fuentes, DateTimeOffset ahora) =>
        new(Todas(fuentes, EstadoFuenteReconsulta.NoConfirmado), CodigosDeEnum.Codigo(MotivoReconsulta.ErrorDefinitivo), 0, null, null, null, ahora, null);

    /// <summary>
    /// El nodo terminado: cada fuente con su estado, el motivo solo si alguna quedó NO_CONFIRMADO, sin parcial ni espera; el
    /// <c>trabajo_id</c> se conserva para reconocer un resultado tardío.
    /// </summary>
    public NodoReconsulta Cerrar(Func<string, EstadoFuenteReconsulta> estado, MotivoReconsulta? motivo, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(estado);
        var fuentes = Fuentes.Keys.ToDictionary(f => f, f => CodigosDeEnum.Codigo(estado(f)), StringComparer.Ordinal);
        var sinConfirmar = fuentes.ContainsValue(CodigosDeEnum.Codigo(EstadoFuenteReconsulta.NoConfirmado));
        return this with
        {
            Fuentes = fuentes,
            Motivo = sinConfirmar ? CodigosDeEnum.Codigo(motivo ?? MotivoReconsulta.ErrorDefinitivo) : null,
            DisponibleDesde = null,
            TerminadaEn = ahora,
            PayloadParcial = null,
        };
    }

    /// <summary>El <c>payload_parcial</c> (objeto JSON) de un payload de personas; null si no hay.</summary>
    public static JsonElement? Parcial(string? payload) => string.IsNullOrWhiteSpace(payload) ? null : JsonElement.Parse(payload);

    /// <summary>El <c>payload_parcial</c> como texto, para el ejecutor (<c>ContextoCelda.Previo</c>).</summary>
    [JsonIgnore]
    public string? ParcialTexto => PayloadParcial is { ValueKind: JsonValueKind.Object } parcial ? parcial.GetRawText() : null;

    private static Dictionary<string, string> Todas(IEnumerable<FuenteSaneamiento> fuentes, EstadoFuenteReconsulta estado) =>
        fuentes.Distinct().OrderBy(f => f).ToDictionary(CodigosDeEnum.Codigo, _ => CodigosDeEnum.Codigo(estado), StringComparer.Ordinal);
}

/// <summary>
/// Lectura de la reconsulta para la API (HU #14810, SP-4): deserializa en un tipo de vista que no tiene <c>payload_parcial</c>,
/// <c>trabajo_id</c> ni <c>intentos_auto</c> (nunca se materializan) y deriva el agregado, <c>terminada_en</c> y la conversión a
/// VENCIDA con el reloj del servidor: no escribe.
/// </summary>
internal static class LecturaReconsulta
{
    private static readonly string EnCurso = CodigosDeEnum.Codigo(EstadoFuenteReconsulta.EnCurso);
    private static readonly string NoConfirmado = CodigosDeEnum.Codigo(EstadoFuenteReconsulta.NoConfirmado);
    private static readonly string NoSaneado = CodigosDeEnum.Codigo(EstadoFuenteReconsulta.NoSaneado);
    private static readonly string Saneado = CodigosDeEnum.Codigo(EstadoFuenteReconsulta.Saneado);
    private static readonly string Vencida = CodigosDeEnum.Codigo(MotivoReconsulta.Vencida);

    /// <summary>El bloque <c>reconsulta</c> del contrato; null sin reconsulta o sin fuentes.</summary>
    public static ReconsultaSaneamientoDto? Dto(string? json, DateTimeOffset ahora)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        Vista? vista;
        try
        {
            vista = JsonSerializer.Deserialize<Vista>(json, ReconsultaGuardada.Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (vista?.Consultas is not { Count: > 0 } consultas)
            return null;
        var vencida = ahora > vista.VenceEn;
        var fuentes = new List<(int Orden, ReconsultaFuenteDto Fuente, DateTimeOffset? Fin)>();
        foreach (var (celda, nodo) in consultas)
        {
            foreach (var (fuente, estado) in nodo.Fuentes ?? [])
            {
                var (final, motivo, fin) = estado == EnCurso && vencida
                    ? (NoConfirmado, Vencida, (DateTimeOffset?)vista.VenceEn)
                    : (estado, estado == NoConfirmado ? nodo.Motivo : null, nodo.TerminadaEn);
                var orden = CodigosDeEnum.TryLeer<FuenteSaneamiento>(fuente, out var f) ? (int)f : int.MaxValue;
                fuentes.Add((orden, new ReconsultaFuenteDto(fuente, celda, final, motivo), fin));
            }
        }

        if (fuentes.Count == 0)
            return null;
        var estados = fuentes.Select(f => f.Fuente.Estado).ToList();
        var agregado = estados.Contains(EnCurso) ? EnCurso
            : estados.Contains(NoConfirmado) ? NoConfirmado
            : estados.Contains(NoSaneado) ? NoSaneado
            : Saneado;
        DateTimeOffset? terminada = agregado == EnCurso ? null : fuentes.Max(f => f.Fin);
        return new ReconsultaSaneamientoDto(
            agregado, vista.IniciadaEn, vista.VenceEn, terminada,
            [.. fuentes.OrderBy(f => f.Orden).ThenBy(f => f.Fuente.Celda, StringComparer.Ordinal).Select(f => f.Fuente)]);
    }

    /// <summary>Vista sin campos internos: lo que no está aquí no se lee.</summary>
    private sealed record Vista(DateTimeOffset IniciadaEn, DateTimeOffset VenceEn, Dictionary<string, NodoVista>? Consultas);

    private sealed record NodoVista(Dictionary<string, string>? Fuentes, string? Motivo, DateTimeOffset? TerminadaEn);
}
