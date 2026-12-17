using Flit.Flotas.Api.Modulos.Flota;

namespace Flit.Flotas.Api.Modulos.Activos;

public enum Nivel
{
    Bajo,
    Medio,
    Alto,
}

/// <summary>Un motivo de riesgo: clave estable (filtrable), nivel (alto o medio) y el texto para la persona.</summary>
public sealed record Motivo(string Clave, string Nivel, string Texto);

/// <summary>
/// Señales que otros productos conocen de una placa (comparendos, impuesto). Flotas no lee sus tablas (ADR-0064): las pide por gRPC
/// o las recibe por eventos (F5). Hasta entonces <see cref="SinSenales"/> responde vacío y el riesgo solo usa lo propio de Flotas.
/// </summary>
public sealed record SenalesDePlaca(int Pendientes = 0, decimal ValorPendiente = 0, int EnCobroCoactivo = 0, int ImpuestoMora = 0, int ImpuestoCobro = 0);

public interface IFuentesDeSenales
{
    Task<IReadOnlyDictionary<string, SenalesDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct);
}

/// <summary>Puerto sin adaptadores todavía: ninguna placa trae señales de otros productos.</summary>
internal sealed class SinSenales : IFuentesDeSenales
{
    public Task<IReadOnlyDictionary<string, SenalesDePlaca>> ParaPlacasAsync(IReadOnlyCollection<string> placas, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, SenalesDePlaca>>(new Dictionary<string, SenalesDePlaca>());
}

public sealed record DatosRiesgo(
    string Estado,
    bool OtroPropietario,
    DateOnly? Soat,
    DateOnly? Rtm,
    DateOnly Hoy,
    int Pendientes,
    int EnCobroCoactivo,
    int ImpuestoMora,
    int ImpuestoCobro,
    int Siniestros12,
    int SiniestrosGraves12,
    bool UsaContratos,
    bool ContratoVigente);

/// <summary>
/// Qué riesgo tiene hoy un vehículo para la empresa y por qué. Alto: algo que ya genera multa, pérdida o responsabilidad (documento
/// vencido, cobro coactivo, siniestro grave, vehículo que ya no figura a su nombre sin conciliar). Medio: algo que hay que atender
/// pronto. Bajo: nada pendiente. Port de <c>riesgoDelActivo</c> de Kyverum (función pura).
/// </summary>
public static class RiesgoActivo
{
    public const string ClaveSinConciliar = "sin_conciliar";
    public const string ClaveSoatVencido = "soat_vencido";
    public const string ClaveRtmVencida = "rtm_vencida";
    public const string ClaveCobroCoactivo = "cobro_coactivo";
    public const string ClaveImpuestoCobro = "impuesto_cobro";
    public const string ClaveSiniestroGrave = "siniestro_grave";
    public const string ClavePorAclarar = "por_aclarar";
    public const string ClaveSoatPorVencer = "soat_por_vencer";
    public const string ClaveRtmPorVencer = "rtm_por_vencer";
    public const string ClaveSinContrato = "sin_contrato";
    public const string ClavePendientes = "pendientes";
    public const string ClaveImpuestoMora = "impuesto_mora";
    public const string ClaveSiniestros = "siniestros";
    public const string ClaveFueraConPendientes = "fuera_con_pendientes";

    private const string Alto = "alto";
    private const string Medio = "medio";

    public static (Nivel Nivel, IReadOnlyList<Motivo> Motivos) Calcular(DatosRiesgo d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var motivos = new List<Motivo>();
        var fuera = EstadosActivo.FueraDelInventario.Contains(d.Estado);
        if (fuera)
        {
            if (d.Pendientes > 0)
                motivos.Add(new Motivo(ClaveFueraConPendientes, Medio, $"Salió del inventario y tiene {Plural(d.Pendientes, "comparendo pendiente", "comparendos pendientes")}"));
        }
        else
        {
            if (d.OtroPropietario && d.Estado == EstadosActivo.Activo)
                motivos.Add(new Motivo(ClaveSinConciliar, Alto, "Ya no figura a nombre de la empresa en el registro de tránsito y no se ha conciliado"));
            if (d.Estado == EstadosActivo.PorAclarar)
                motivos.Add(new Motivo(ClavePorAclarar, Medio, "Su situación en el inventario está por aclarar"));
            Documento(motivos, "El seguro obligatorio", d.Soat, d.Hoy, ClaveSoatVencido, ClaveSoatPorVencer);
            Documento(motivos, "La revisión técnico-mecánica", d.Rtm, d.Hoy, ClaveRtmVencida, ClaveRtmPorVencer);
            if (d.UsaContratos && !d.ContratoVigente)
                motivos.Add(new Motivo(ClaveSinContrato, Medio, "No tiene contrato vigente cargado: no se sabe a quién cobrarle lo que genere"));
        }

        if (d.EnCobroCoactivo > 0)
            motivos.Add(new Motivo(ClaveCobroCoactivo, Alto, Plural(d.EnCobroCoactivo, "comparendo en cobro coactivo", "comparendos en cobro coactivo")));
        if (d.ImpuestoCobro > 0)
            motivos.Add(new Motivo(ClaveImpuestoCobro, Alto, $"Impuesto vehicular en cobro coactivo ({Plural(d.ImpuestoCobro, "vigencia", "vigencias")})"));
        if (d.SiniestrosGraves12 > 0)
            motivos.Add(new Motivo(ClaveSiniestroGrave, Alto, $"{Plural(d.SiniestrosGraves12, "siniestro grave", "siniestros graves")} en los últimos 12 meses"));
        var pendientesSinCobro = d.Pendientes - d.EnCobroCoactivo;
        if (pendientesSinCobro > 0 && !fuera)
            motivos.Add(new Motivo(ClavePendientes, Medio, Plural(pendientesSinCobro, "comparendo pendiente", "comparendos pendientes")));
        if (d.ImpuestoMora > 0)
            motivos.Add(new Motivo(ClaveImpuestoMora, Medio, $"Impuesto vehicular en mora ({Plural(d.ImpuestoMora, "vigencia", "vigencias")})"));
        var leves = d.Siniestros12 - d.SiniestrosGraves12;
        if (leves > 0)
            motivos.Add(new Motivo(ClaveSiniestros, Medio, $"{Plural(leves, "siniestro", "siniestros")} en los últimos 12 meses"));

        var nivel = motivos.Any(m => m.Nivel == Alto) ? Nivel.Alto : motivos.Count > 0 ? Nivel.Medio : Nivel.Bajo;
        return (nivel, [.. motivos.Where(m => m.Nivel == Alto), .. motivos.Where(m => m.Nivel == Medio)]);
    }

    public static string Codigo(Nivel nivel) => nivel switch { Nivel.Alto => "alto", Nivel.Medio => "medio", _ => "bajo" };

    private static void Documento(List<Motivo> motivos, string nombre, DateOnly? fecha, DateOnly hoy, string vencido, string porVencer)
    {
        if (fecha is not { } vence)
            return;
        var faltan = vence.DayNumber - hoy.DayNumber;
        if (faltan < 0)
            motivos.Add(new Motivo(vencido, Alto, $"{nombre} venció hace {Plural(-faltan, "día", "días")}"));
        else if (faltan <= Vencimientos.AvisoDias)
            motivos.Add(new Motivo(porVencer, Medio, faltan == 0 ? $"{nombre} vence hoy" : $"{nombre} vence en {Plural(faltan, "día", "días")}"));
    }

    private static string Plural(int n, string uno, string varios) => $"{n} {(n == 1 ? uno : varios)}";
}
