namespace Flit.Flotas.Api.Modulos.Pesv;

public static class NivelesPesv
{
    public const string Basico = "basico";
    public const string Estandar = "estandar";
    public const string Avanzado = "avanzado";

    /// <summary>
    /// Nivel del PESV por tamaño (Res. 40595 de 2022, capítulo I): manda el mayor entre vehículos y conductores. Null si la organización
    /// no está obligada (10 vehículos o menos y un solo conductor, o menos).
    /// </summary>
    public static string? Calcular(int misionalidad, int vehiculos, int conductores)
    {
        var (basicoV, basicoC, estandar, avanzado) = misionalidad == 1 ? (11, 2, 20, 51) : (11, 2, 50, 101);
        if (vehiculos >= avanzado || conductores >= avanzado)
            return Avanzado;
        if (Math.Max(vehiculos, conductores) >= estandar)
            return Estandar;
        return vehiculos >= basicoV || conductores >= basicoC ? Basico : null;
    }
}

/// <summary>Un paso del PESV: número, nombre, fase del ciclo PHVA y los niveles a los que aplica.</summary>
public sealed record PasoPesv(int N, string Nombre, string Fase, string[] Niveles);

/// <summary>Un indicador mínimo: fuente <c>sistema</c> (lo calcula Flotas) o <c>manual</c> (se registra por periodo).</summary>
public sealed record IndicadorPesv(int N, string Nombre, string Formula, string Frecuencia, string[] Niveles, string Fuente, string Unidad);

/// <summary>Los 24 pasos y los 13 indicadores mínimos de la Resolución 40595 de 2022 del Ministerio de Transporte. Portado de Kyverum.</summary>
public static class CatalogoPesv
{
    private static readonly string[] Todos = [NivelesPesv.Basico, NivelesPesv.Estandar, NivelesPesv.Avanzado];
    private static readonly string[] EstAv = [NivelesPesv.Estandar, NivelesPesv.Avanzado];
    private static readonly string[] Av = [NivelesPesv.Avanzado];

    public static readonly string[] EstadosPaso = ["pendiente", "en_curso", "cumplido", "no_aplica"];
    public static readonly string[] TiposActividad = ["general", "formacion", "mantenimiento", "inspeccion", "comunicacion", "simulacro", "auditoria"];
    public static readonly string[] OrigenesHallazgo = ["auditoria", "inspeccion", "siniestro", "otro"];

    /// <summary>Niveles de pérdida de la pirámide de la seguridad vial, del más grave al más leve. El hurto no es siniestro vial.</summary>
    public static readonly (string Clave, string Texto)[] NivelesPerdida =
    [
        ("fatalidad", "Con víctimas fatales"), ("heridos_graves", "Con heridos graves"), ("heridos_leves", "Con heridos leves"), ("solo_danos", "Solo daños"),
    ];

    public static readonly PasoPesv[] Pasos =
    [
        new(1, "Líder del diseño e implementación del PESV", "planear", Todos),
        new(2, "Comité de seguridad vial", "planear", EstAv),
        new(3, "Política de seguridad vial", "planear", Todos),
        new(4, "Liderazgo, compromiso y corresponsabilidad del nivel directivo", "planear", Todos),
        new(5, "Diagnóstico", "planear", Todos),
        new(6, "Caracterización, evaluación y control de riesgos", "planear", Todos),
        new(7, "Objetivos y metas", "planear", Todos),
        new(8, "Programas de gestión de riesgos críticos y factores de desempeño", "planear", Todos),
        new(9, "Plan anual de trabajo", "hacer", Todos),
        new(10, "Competencia y plan anual de formación", "hacer", Todos),
        new(11, "Responsabilidad y comportamiento seguro", "hacer", Av),
        new(12, "Plan de preparación y respuesta ante emergencias viales", "hacer", Todos),
        new(13, "Investigación interna de siniestros viales", "hacer", EstAv),
        new(14, "Vías seguras administradas por la organización", "hacer", Todos),
        new(15, "Planificación de desplazamientos laborales", "hacer", Todos),
        new(16, "Inspección de vehículos y equipos", "hacer", Todos),
        new(17, "Mantenimiento y control de vehículos seguros y equipos", "hacer", Todos),
        new(18, "Gestión del cambio y gestión de contratistas", "hacer", EstAv),
        new(19, "Archivo y retención documental", "hacer", EstAv),
        new(20, "Indicadores y reporte de autogestión", "verificar", Todos),
        new(21, "Registro y análisis estadístico de siniestros viales", "verificar", Av),
        new(22, "Auditoría anual", "verificar", Todos),
        new(23, "Mejora continua, acciones preventivas y correctivas", "actuar", Todos),
        new(24, "Mecanismos de comunicación y participación", "actuar", Todos),
    ];

    public static readonly IndicadorPesv[] Indicadores =
    [
        new(1, "Tasa de siniestros viales por nivel de pérdida", "Siniestros del periodo × 5.000.000 / kilómetros recorridos por la flota", "trimestral", Todos, "sistema", "tasa"),
        new(2, "Costo de los siniestros viales por nivel de pérdida", "Costos directos e indirectos de los siniestros del periodo", "trimestral", EstAv, "sistema", "$"),
        new(3, "Riesgos identificados y gestionados", "Diferencia entre el final y el inicio del año de los riesgos totales y de valoración alta", "anual", Todos, "manual", "riesgos"),
        new(4, "Cumplimiento de metas del PESV", "Metas alcanzadas / metas definidas × 100", "trimestral", Todos, "sistema", "%"),
        new(5, "Cumplimiento del plan anual de trabajo", "Actividades ejecutadas / actividades programadas a la fecha × 100", "trimestral", Todos, "sistema", "%"),
        new(6, "Exceso de jornada laboral de conductores", "Excesos de jornada diaria / días trabajados × 100", "mensual", Todos, "manual", "%"),
        new(7, "Cobertura del programa de gestión de la velocidad", "Vehículos en el programa / vehículos de desplazamiento laboral × 100", "mensual", EstAv, "manual", "%"),
        new(8, "Excesos de velocidad en desplazamientos laborales", "Desplazamientos con exceso / desplazamientos × 100", "mensual", Av, "manual", "%"),
        new(9, "Inspecciones preoperacionales", "Vehículos inspeccionados / vehículos que trabajan × 100", "mensual", Todos, "manual", "%"),
        new(10, "Cumplimiento del mantenimiento preventivo", "Mantenimientos preventivos ejecutados / programados × 100", "trimestral", Todos, "sistema", "%"),
        new(11, "Cumplimiento del plan de formación", "Capacitaciones ejecutadas / programadas × 100", "trimestral", Todos, "sistema", "%"),
        new(12, "Cobertura del plan de formación", "Colaboradores capacitados / colaboradores × 100", "trimestral", Todos, "manual", "%"),
        new(13, "No conformidades de auditoría cerradas", "No conformidades cerradas / identificadas × 100", "anual", Todos, "sistema", "%"),
    ];

    public static bool PasoAplica(int paso, string? nivel) => nivel is not null && paso is >= 1 and <= 24 && Pasos[paso - 1].Niveles.Contains(nivel, StringComparer.Ordinal);

    public static int TrimestreDe(DateOnly fecha) => (fecha.Month - 1) / 3 + 1;

    /// <summary>Porcentaje con un decimal; null si no hay denominador.</summary>
    public static double? Porcentaje(double numerador, double denominador) => denominador > 0 ? Math.Round(numerador / denominador * 1000, MidpointRounding.AwayFromZero) / 10 : null;

    /// <summary>TSV(n): siniestros × 5.000.000 / kilómetros, con dos decimales; null sin kilómetros.</summary>
    public static double? TasaSiniestros(int siniestros, double km) => km > 0 ? Math.Round(siniestros * 5_000_000d / km * 100, MidpointRounding.AwayFromZero) / 100 : null;
}
