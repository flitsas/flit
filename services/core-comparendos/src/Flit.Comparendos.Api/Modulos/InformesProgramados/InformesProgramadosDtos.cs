namespace Flit.Comparendos.Api.Modulos.InformesProgramados;

/// <summary>
/// Frente 6 (contrato congelado en F0): cuerpo de <c>POST /reportes/informes-programados</c>. <see cref="Hora"/> en «HH:mm» de Colombia;
/// <see cref="DiasSemana"/> ISO (1 = lunes … 7 = domingo, solo semanal); <see cref="DiaMes"/> 1..28 (solo mensual). Con <see cref="Id"/> edita.
/// </summary>
public sealed record GuardarInformeProgramadoRequest(
    Guid? Id,
    string? Periodicidad,
    int? DiaMes,
    IReadOnlyList<int>? DiasSemana,
    string? Hora,
    IReadOnlyList<string>? Destinatarios,
    IReadOnlyList<string>? Cc = null,
    string? Asunto = null,
    string? Cuerpo = null,
    bool Activa = true);

/// <summary>Un informe programado tal como lo ve la UI. <see cref="PeriodoTexto"/> es la regla de periodo en palabras («Los últimos 7 días», «Los últimos 30 días»).</summary>
public sealed record InformeProgramadoDto(
    Guid Id,
    string Periodicidad,
    int? DiaMes,
    IReadOnlyList<int> DiasSemana,
    string Hora,
    IReadOnlyList<string> Destinatarios,
    IReadOnlyList<string> Cc,
    string? Asunto,
    string? Cuerpo,
    bool Activa,
    string PeriodoTexto,
    DateTimeOffset? UltimaEjecucion,
    DateTimeOffset? ProximaEjecucion,
    string? UltimoResultado,
    string? ProgramadoPor = null);
