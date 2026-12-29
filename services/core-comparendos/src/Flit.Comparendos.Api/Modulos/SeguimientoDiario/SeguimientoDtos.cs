using System.Text.Json.Serialization;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>Cómo quedó una consulta programada o hecha a mano.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EstadoRonda>))]
public enum EstadoRonda
{
    Bien,
    ConFallas,
    NoRespondio,
    EnCurso,
    Pendiente,
    NoCorrio,
}

/// <summary>Una consulta del periodo, tal como sale en la tabla.</summary>
/// <param name="Tecnico">El texto de la fuente, para Soporte. Solo existe en esta pestaña (R3).</param>
public sealed record RondaSeguimiento(DateTimeOffset Cuando, string Fuente, EstadoRonda Estado, bool Manual, string Detalle, string? Tecnico, Guid? CicloId);

/// <summary>Un comparendo que entró o salió. <paramref name="Motivo"/>: por qué, en palabras.</summary>
public sealed record MovimientoSeguimiento(Guid Id, string? Placa, string Numero, string Organismo, decimal? Valor, DateTimeOffset Cuando, string Motivo, [property: JsonIgnore] bool PorUsuario = false);

/// <summary>Un descuento que vence pronto. <paramref name="Porcentaje"/>: 50 o 25.</summary>
public sealed record DescuentoSeguimiento(Guid Id, string? Placa, string Numero, string Organismo, decimal? Valor, int Porcentaje, DateOnly Vence);

/// <summary>Una falla del periodo: de un municipio, de una de las consultas del SIMIT o de toda la consulta de municipios.</summary>
/// <param name="Vigente">La última consulta también falló. Si no, ya respondió.</param>
public sealed record FallaSeguimiento(string Fuente, bool EsMunicipio, bool EsSimit, DateTimeOffset Desde, string Motivo, bool Vigente);

/// <param name="Corrieron">Consultas terminadas en el periodo, con y sin fallas.</param>
/// <param name="Municipios">Cuántos municipios se consultaron.</param>
/// <param name="Proxima">La próxima consulta programada de hoy, si queda alguna.</param>
/// <param name="CorrioHoy">Ya corrió alguna del último día del periodo.</param>
/// <param name="HayProgramadas">La empresa tiene consultas programadas.</param>
/// <param name="EnCurso">Las que seguían corriendo al final del periodo. Su resultado sale en el siguiente.</param>
public sealed record ConsultasSeguimiento(
    int Corrieron,
    int SinFallas,
    int Pendientes,
    int NoCorrieron,
    int Municipios,
    bool ConSimit,
    bool CorrioHoy,
    bool HayProgramadas,
    DateTimeOffset? Proxima,
    IReadOnlyList<FallaSeguimiento> Fallas,
    int EnCurso = 0);

public sealed record EmpresaSeguimiento(Guid Id, string Nombre);

/// <summary>Todo el seguimiento de una empresa en un periodo. La pantalla, el mensaje que se copia y el correo salen de aquí.</summary>
/// <param name="EnRevision">Comparendos que dejaron de aparecer al mismo tiempo y siguen activos hasta que alguien lo confirme.</param>
public sealed record DatosSeguimiento(
    EmpresaSeguimiento Empresa,
    PeriodoSeguimiento Periodo,
    ConsultasSeguimiento Consultas,
    IReadOnlyList<RondaSeguimiento> Rondas,
    int ActivosAlInicio,
    int Activos,
    IReadOnlyList<MovimientoSeguimiento> Entraron,
    IReadOnlyList<MovimientoSeguimiento> Salieron,
    IReadOnlyList<DescuentoSeguimiento> Descuentos,
    int EnRevision);
