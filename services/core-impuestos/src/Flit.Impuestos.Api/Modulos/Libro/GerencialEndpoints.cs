using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Modulos.Estadisticas;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Modulos.Reportes;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Flota;
using Flit.Impuestos.Domain.Libro;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Flit.Impuestos.Api.Modulos.Libro;

public sealed record PresupuestoEntradaDto(decimal? Monto);

public sealed record PresupuestoAnualDto(int Anio, decimal? Monto, string? ActualizadoPor, DateTimeOffset? ActualizadoEn);

public sealed record KpiGerencialDto(string Codigo, decimal? Valor, string Unidad, MezclaFuentesDto Mezcla);

public sealed record AlcanceGerencialDto(bool Global, ReferenciaDto? Empresa);

public sealed record CascadaDto(
    decimal? Presupuesto, decimal? LiquidadoPleno, decimal Liquidado, decimal? DescuentoCapturado, decimal? DescuentoDisponible, decimal DescuentoInformado,
    decimal? MoraRealizada, decimal? MoraEnCurso, decimal Pagado, decimal Pendiente);

public sealed record MesSerieDto(string Mes, decimal LiquidadoPlenoAcum, decimal PagadoAcum, decimal PagadoInformadoAcum, decimal PagadoInferidoAcum);

public sealed record ConteoEstadoDto(string Estado, int Placas);

public sealed record DeudaSinCuantificarDto(int Vigencias, int Placas);

public sealed record DepartamentoGerencialDto(
    string Codigo, string Nombre, int Placas, decimal? LiquidadoPleno, decimal Liquidado, decimal Pagado, decimal? DescuentoCapturado, decimal Pendiente);

public sealed record RiesgoInminenteDto(int Placas, decimal Total, decimal? Descuento);

public sealed record CoberturaDto(int Cubiertas, int Activas, decimal? Porcentaje);

public sealed record EjecucionDto(decimal? Presupuesto, decimal Comprometido, decimal? Porcentaje, decimal? Holgura);

public sealed record CostoPromedioGrupoDto(string Grupo, int Placas, decimal? Promedio);

public sealed record KpisGerencialesDto(
    int Anio, AlcanceGerencialDto Alcance, DateTimeOffset? FechaCorte, int TotalPlacas, bool SinPresupuesto, bool PresupuestoProrrateado,
    int CompaniasSinPresupuesto, IReadOnlyList<KpiGerencialDto> Kpis, CascadaDto Cascada, IReadOnlyList<MesSerieDto> SerieMensual,
    IReadOnlyList<ConteoEstadoDto> ConteoPorEstado, DeudaSinCuantificarDto DeudaSinCuantificar, IReadOnlyList<DepartamentoGerencialDto> PorDepartamento,
    RiesgoInminenteDto RiesgoInminente, CoberturaDto Cobertura, EjecucionDto Ejecucion, decimal? CostoPromedio,
    IReadOnlyList<CostoPromedioGrupoDto> CostoPromedioPorEnergia, IReadOnlyList<CostoPromedioGrupoDto> CostoPromedioPorAntiguedad);

public sealed record DescuentoDepartamentoDto(DepartamentoDto Departamento, decimal DescuentoInformado, int VigenciasSinDato, bool SinFechaLimite, bool SinDatoDescuento, int RecibosPorVencer, decimal MontoPorVencer);

public sealed record ReciboPorVencerDto(
    ReferenciaDto Empresa, string Placa, int Vigencia, DepartamentoDto? Departamento, DateOnly FechaLimite, int Dias, decimal? Total, decimal? DescuentoInformado);

public sealed record DescuentosGerencialesDto(
    int Anio, DateTimeOffset? FechaCorte, int TotalPlacas, int VentanaDias, IReadOnlyList<DescuentoDepartamentoDto> PorDepartamento, IReadOnlyList<ReciboPorVencerDto> RecibosPorVencer);

public sealed record GrupoComposicionDto(string Clave, string Etiqueta, int Placas, int PlacasGravadas, decimal? Total, decimal? PromedioPorVehiculo);

public sealed record MatrizServicioEnergiaDto(string Servicio, string Energia, int Placas, decimal? AvaluoPromedio, decimal? ImpuestoPromedio, decimal? Total);

public sealed record ComposicionFlotaDto(
    bool AtributosDisponibles, DateTimeOffset? FechaCorte, int TotalPlacas, IReadOnlyList<GrupoComposicionDto> PorDepartamento, IReadOnlyList<GrupoComposicionDto> PorServicio,
    IReadOnlyList<GrupoComposicionDto> PorEnergia, IReadOnlyList<GrupoComposicionDto> PorAntiguedad, IReadOnlyList<GrupoComposicionDto> PorClase,
    IReadOnlyList<MatrizServicioEnergiaDto> MatrizServicioEnergia, decimal? AvaluoPromedio);

public sealed record ObligacionAuditoriaDto(
    Guid Id, ReferenciaDto Empresa, string Placa, int Vigencia, DepartamentoDto? Departamento, string Estado, string? Situacion, decimal? ImpuestoPleno,
    decimal? TotalInicial, decimal? TotalUltimo, decimal? DescuentoInformado, decimal? ValorPagado, decimal? Diferencia, string? TipoDiferencia, decimal? Avaluo,
    string? Servicio, string? Energia, string? Antiguedad, string? FuentePago, DateOnly? FechaPago, DateOnly? FechaPagoDesde, string? ReglaCierre,
    DateTimeOffset AperturaEn, DateTimeOffset? CierreEn, Guid AperturaItemId, Guid? CierreItemId);

public sealed record PaginaAuditoriaDto(DateTimeOffset? FechaCorte, int TotalPlacas, IReadOnlyList<ObligacionAuditoriaDto> Items, int Total, int Page, int PageSize);

/// <summary>
/// Vistas gerenciales (HU #14959 F1, F3–F6; impuestos.v1.yaml 1.5.0, plan de revisión 2026-12-11 y decisiones G-1 a G-6):
/// <c>/gerencial/kpis</c>, <c>/descuentos</c>, <c>/composicion</c>, <c>/auditoria</c>, su exportación y el presupuesto anual. Permiso
/// <c>impuestos.gerencial.ver</c> (solo <c>admin_impuestos</c> y el Super Admin, 11b); el Super Admin sin <c>?empresa</c> ve todas las
/// compañías con lectura auditada (recurso <c>gerencial</c>) y el admin toda su compañía (D11). Las cifras usan el impuesto pleno
/// (G-1), separan descuento capturado y disponible y mora realizada y en curso, y el presupuesto se prorratea con filtros (G-2).
/// </summary>
/// <example>
/// <code>
/// GerencialEndpoints.Map(api);
/// </code>
/// </example>
internal static partial class GerencialEndpoints
{
    public const string Recurso = "gerencial";
    public const string PresupuestoInvalido = "PRESUPUESTO_INVALIDO";
    public const string LiteralPresupuestoInvalido = "El presupuesto debe ser mayor que cero";
    public const string SinDato = "SIN_DATO";
    private const int PageSizeMaximo = 100;

    /// <summary>Orden y códigos de <c>conteoPorEstado</c> (contrato 1.5.0).</summary>
    public static readonly string[] EstadosConteo =
        ["PAGADA_CON_DESCUENTO", "PAGADA", "PAGADA_CON_MORA", "PENDIENTE_EN_VENTANA", "PENDIENTE", "SIN_OBLIGACION", "SIN_LIQUIDAR", "DEUDA_SIN_CUANTIFICAR", "INDETERMINADA"];

    private static readonly Dictionary<string, string> EtiquetasServicio = new(StringComparer.Ordinal)
    {
        ["PARTICULAR"] = "Particular", ["PUBLICO"] = "Público", ["OFICIAL"] = "Oficial", ["OTRO"] = "Otro", [ServicioGerencial.ExentoSinObligacion] = "Exento / Sin obligación",
        [SinDato] = "Sin dato",
    };

    private static readonly Dictionary<string, string> EtiquetasEnergia = new(StringComparer.Ordinal)
    {
        [AtributosVehiculo.Combustion] = "Combustión", [AtributosVehiculo.Hibrido] = "Híbrido", [AtributosVehiculo.Electrico] = "Eléctrico",
        [AtributosVehiculo.Otro] = "Otro", [SinDato] = "Sin dato",
    };

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/gerencial").SinCacheEnRespuesta();
        g.MapGet("/kpis", KpisAsync).RequirePermiso(Permisos.GerencialVer).WithName("GerencialKpis");
        g.MapGet("/descuentos", DescuentosAsync).RequirePermiso(Permisos.GerencialVer).WithName("GerencialDescuentos");
        g.MapGet("/composicion", ComposicionAsync).RequirePermiso(Permisos.GerencialVer).WithName("GerencialComposicion");
        g.MapGet("/auditoria", AuditoriaAsync).RequirePermiso(Permisos.GerencialVer).WithName("GerencialAuditoria");
        g.MapGet("/{vista}/excel", (string vista, HttpContext http, [AsParameters] Dependencias d, CancellationToken ct) => ExportarAsync(vista, excel: true, http, d, ct))
            .RequirePermiso(Permisos.GerencialVer).WithName("GerencialExportarExcel");
        g.MapGet("/{vista}/pdf", (string vista, HttpContext http, [AsParameters] Dependencias d, CancellationToken ct) => ExportarAsync(vista, excel: false, http, d, ct))
            .RequirePermiso(Permisos.GerencialVer).WithName("GerencialExportarPdf");
        g.MapGet("/presupuestos/{anio:int}", PresupuestoAsync).RequirePermiso(Permisos.GerencialVer).WithName("ObtenerPresupuestoAnual");
        g.MapPut("/presupuestos/{anio:int}", GuardarPresupuestoAsync).RequirePermiso(Permisos.GerencialPresupuestoEditar).CuerpoAcotado().WithName("GuardarPresupuestoAnual");
    }

    internal sealed record Dependencias(
        UsuarioActual Usuario, FiltroEstadisticas Filtro, AlmacenCredenciales Almacen, LecturaEntreEmpresas Lectura, TimeProvider Reloj,
        IOptions<OpcionesEjecucion> Opciones);

    private sealed record Contexto(AlcanceLectura Alcance, FuenteLiquidaciones Fuente, FiltrosGerenciales Filtros, DateOnly Hoy, IReadOnlyDictionary<string, string> Deptos)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Fuente.DisposeAsync();
    }

    private static async Task<Contexto> AbrirAsync(HttpContext http, Dependencias d, CancellationToken ct)
    {
        var q = http.Request.Query;
        FiltroEstadisticas.ValidarEmpresa(d.Usuario, q[EmpresaExplicita.Parametro]);
        var hoy = RangoDias.Hoy(d.Reloj);
        var filtros = LeerFiltros(q, hoy.Year);
        var alcance = await d.Filtro.ResolverAsync(q[EmpresaExplicita.Parametro], Recurso, ct).ConfigureAwait(false);
        var fuente = FuenteLiquidaciones.Abrir(alcance, d.Almacen, d.Lectura);
        var deptos = await ServicioGerencial.NombresDepartamentosAsync(fuente.Db, ct).ConfigureAwait(false);
        return new Contexto(alcance, fuente, filtros, hoy, deptos);
    }

    /// <summary>Año (por defecto <paramref name="anioPorDefecto"/>), departamento, servicio, energía y antigüedad (G-6); 400 FILTRO_INVALIDO si no valen.</summary>
    internal static FiltrosGerenciales LeerFiltros(IQueryCollection q, int anioPorDefecto)
    {
        var anio = Entero(q, "anio", anioPorDefecto, 2100, 2000);
        var departamento = Unico(q, "departamento");
        if (departamento is not null && !DosDigitos().IsMatch(departamento))
            throw ErroresLiquidaciones.Filtro("departamento");
        var servicio = Codigo(q, "servicio", ["PARTICULAR", "PUBLICO", "OFICIAL", "OTRO"]);
        var energia = Codigo(q, "energia", [AtributosVehiculo.Combustion, AtributosVehiculo.Hibrido, AtributosVehiculo.Electrico, AtributosVehiculo.Otro]);
        var antiguedad = Codigo(q, "antiguedad", [.. AtributosVehiculo.RangosAntiguedad]);
        return new FiltrosGerenciales(anio, departamento, servicio, energia, antiguedad);
    }

    private static async Task<IResult> KpisAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        var presupuestos = await ServicioGerencial.PresupuestosAsync(c.Fuente.Db, c.Alcance, c.Filtros.Anio, ct).ConfigureAwait(false);
        return Results.Ok(Kpis(c.Alcance, c.Filtros, filas, placas, presupuestos, c.Hoy, c.Deptos));
    }

    internal static KpisGerencialesDto Kpis(
        AlcanceLectura alcance, FiltrosGerenciales f, IReadOnlyList<FilaGerencial> filas, IReadOnlyList<PlacaGerencial> placas, PresupuestosGerenciales presupuestos,
        DateOnly hoy, IReadOnlyDictionary<string, string> deptos)
    {
        var vivas = filas.Where(Viva).ToList();
        var pagadas = filas.Where(x => x.Estado == EstadosObligacion.Pagada).ToList();
        var abiertas = filas.Where(x => x.Estado == EstadosObligacion.Abierta).ToList();
        var (pleno, plenoSinDato) = SumaNula(vivas.Select(x => x.ImpuestoPleno));
        var (liquidado, liquidadoSinDato) = CalculadoraLibro.SumaConDato(vivas.Select(x => x.TotalInicial));
        var (pagado, pagadoSinDato) = CalculadoraLibro.SumaConDato(pagadas.Select(x => x.ValorPagado));
        var (pendiente, pendienteSinDato) = CalculadoraLibro.SumaConDato(abiertas.Select(x => x.TotalUltimo));
        var (capturado, capturadoSinDato) = SumaNula(pagadas.Select(Capturado));
        var (disponible, _) = SumaNula(abiertas.Select(x => x.Descuento));
        var (moraRealizada, moraSinDato) = SumaNula(pagadas.Select(x => x.Mora));
        var (moraEnCurso, _) = SumaNula(abiertas.Select(x => x.Mora));
        var riesgo = Riesgo(abiertas, hoy);
        var cobertura = Cobertura(filas, placas);
        var ejecucion = Ejecucion(alcance, f, pagadas, abiertas, placas, presupuestos);
        var costo = CostoPorPlaca(vivas);
        MezclaFuentesDto M(int sinDato) => ServicioGerencial.Mezcla(pagadas, sinDato);
        List<KpiGerencialDto> kpis =
        [
            new("EJECUCION_PRESUPUESTAL", ejecucion.Porcentaje, "PORCENTAJE", M(pagadoSinDato + pendienteSinDato)),
            new("DESVIACION", pleno is { } p ? p - pagado : null, "PESOS", M(plenoSinDato + pagadoSinDato)),
            new("DESCUENTO_INFORMADO", capturado, "PESOS", M(capturadoSinDato)),
            new("SOBRECOSTO_MORA", moraRealizada, "PESOS", M(moraSinDato)),
            new("COBERTURA_FLOTA", cobertura.Porcentaje, "PORCENTAJE", M(0)),
            new("RIESGO_INMINENTE", riesgo.Total, "PESOS", M(0)),
            new("COSTO_PROMEDIO_VEHICULO", Promedio(costo.Values), "PESOS", M(vivas.Select(x => x.PlacaId).Distinct().Count() - costo.Count)),
        ];
        var empresa = alcance.Global ? null : alcance.Referencia(alcance.Empresas[0]);
        var porPlaca = vivas.GroupBy(x => x.PlacaId).ToDictionary(g => g.Key, g => g.First());
        List<CostoPromedioGrupoDto> CostoPor(Func<FilaGerencial, string?> grupo) =>
            [.. costo.GroupBy(kv => grupo(porPlaca[kv.Key]) ?? SinDato).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new CostoPromedioGrupoDto(g.Key, g.Count(), Promedio(g.Select(kv => kv.Value))))];
        return new KpisGerencialesDto(
            f.Anio, new AlcanceGerencialDto(alcance.Global, empresa), ServicioGerencial.FechaCorte(filas, placas), placas.Count, ejecucion.Presupuesto is null,
            f.ConFiltros, alcance.Empresas.Count(e => !presupuestos.PorEmpresa.ContainsKey(e)), kpis,
            new CascadaDto(ejecucion.Presupuesto, pleno, liquidado, capturado, disponible, capturado ?? 0m, moraRealizada, moraEnCurso, pagado, pendiente),
            Serie(f.Anio, vivas, pagadas), Conteo(filas, placas, hoy),
            new DeudaSinCuantificarDto(filas.Count(x => x.Estado == EstadosObligacion.NoLiquidable),
                filas.Where(x => x.Estado == EstadosObligacion.NoLiquidable).Select(x => x.PlacaId).Distinct().Count()),
            PorDepartamento(filas, deptos), riesgo, cobertura, ejecucion, Promedio(costo.Values),
            CostoPor(x => x.Energia), CostoPor(x => AtributosVehiculo.RangoAntiguedad(x.ModeloAnio, f.Anio)));
    }

    private static bool Viva(FilaGerencial f) => f.Estado is EstadosObligacion.Abierta or EstadosObligacion.Pagada;

    /// <summary>Pagó con mora: sanción o intereses mayores que 0 (con el dato que haya).</summary>
    private static bool ConMora(FilaGerencial f) => (f.Sancion ?? 0m) + (f.Intereses ?? 0m) > 0m;

    /// <summary>Descuento capturado de una PAGADA: el informado si pagó sin mora; 0 si pagó con mora; null sin dato.</summary>
    private static decimal? Capturado(FilaGerencial f) => f.Descuento is { } d ? (ConMora(f) ? 0m : d) : null;

    /// <summary>Suma con la regla de null: 0 sin filas; null si todas las filas son «sin dato»; si no, Σ de las que tienen dato.</summary>
    internal static (decimal? Suma, int SinDato) SumaNula(IEnumerable<decimal?> montos)
    {
        var lista = montos.ToList();
        var (suma, sinDato) = CalculadoraLibro.SumaConDato(lista);
        return (lista.Count > 0 && sinDato == lista.Count ? null : suma, sinDato);
    }

    private static decimal? Promedio(IEnumerable<decimal> valores)
    {
        var lista = valores.ToList();
        return lista.Count == 0 ? null : Math.Round(lista.Sum() / lista.Count, 2);
    }

    /// <summary>Σ impuesto pleno por placa con dato (los null no entran en el denominador del costo promedio, C11).</summary>
    private static Dictionary<Guid, decimal> CostoPorPlaca(IEnumerable<FilaGerencial> vivas) =>
        vivas.Where(x => x.ImpuestoPleno is not null).GroupBy(x => x.PlacaId).ToDictionary(g => g.Key, g => g.Sum(x => x.ImpuestoPleno!.Value));

    private static RiesgoInminenteDto Riesgo(IEnumerable<FilaGerencial> abiertas, DateOnly hoy)
    {
        var enVentana = abiertas.Where(x => ServicioGerencial.EnVentana(x, hoy)).ToList();
        return new RiesgoInminenteDto(enVentana.Select(x => x.PlacaId).Distinct().Count(), CalculadoraLibro.SumaConDato(enVentana.Select(x => x.TotalUltimo)).Suma,
            SumaNula(enVentana.Select(x => x.Descuento)).Suma);
    }

    /// <summary>
    /// Cobertura (C4): placas activas con una ejecución exitosa y sin deuda del año (pagadas, exentas verificadas o sin deuda en la última
    /// ejecución exitosa) sobre las activas del filtro. Una placa nunca liquidada o solo con ejecuciones fallidas no está cubierta.
    /// </summary>
    private static CoberturaDto Cobertura(IEnumerable<FilaGerencial> filas, IReadOnlyCollection<PlacaGerencial> placas)
    {
        var conDeuda = filas.Where(x => x.Estado is EstadosObligacion.Abierta or EstadosObligacion.NoLiquidable or EstadosObligacion.Indeterminada)
            .Select(x => x.PlacaId).ToHashSet();
        var cubiertas = placas.Count(p => p.Liquidada && !conDeuda.Contains(p.Id));
        return new CoberturaDto(cubiertas, placas.Count, placas.Count == 0 ? null : Math.Round(100m * cubiertas / placas.Count, 1));
    }

    /// <summary>
    /// Ejecución presupuestal (C5, G-2): solo las compañías con presupuesto, en numerador y denominador. Con filtros, el presupuesto de
    /// cada compañía se prorratea por sus placas del filtro sobre sus placas activas. Holgura negativa = sobregiro.
    /// </summary>
    private static EjecucionDto Ejecucion(
        AlcanceLectura alcance, FiltrosGerenciales f, IEnumerable<FilaGerencial> pagadas, IEnumerable<FilaGerencial> abiertas, IReadOnlyCollection<PlacaGerencial> placas,
        PresupuestosGerenciales p)
    {
        var con = alcance.Empresas.Where(e => p.PorEmpresa.ContainsKey(e)).ToHashSet();
        var comprometido = pagadas.Where(x => con.Contains(x.TenantId)).Sum(x => x.ValorPagado ?? 0m)
            + abiertas.Where(x => con.Contains(x.TenantId)).Sum(x => x.TotalUltimo ?? 0m);
        if (con.Count == 0)
            return new EjecucionDto(null, comprometido, null, null);
        var presupuesto = Math.Round(con.Sum(e =>
        {
            var monto = p.PorEmpresa[e];
            if (!f.ConFiltros)
                return monto;
            var activas = p.PlacasActivas.GetValueOrDefault(e);
            return activas == 0 ? 0m : monto * placas.Count(x => x.TenantId == e) / activas;
        }), 2);
        return new EjecucionDto(presupuesto, comprometido, presupuesto > 0 ? Math.Round(100m * comprometido / presupuesto, 1) : null, presupuesto - comprometido);
    }

    /// <summary>Serie ACUMULADA (C12): pleno por mes de la primera observación y pagado por mes de pago; lo de otro año va al primer o último mes.</summary>
    private static List<MesSerieDto> Serie(int anio, IReadOnlyCollection<FilaGerencial> vivas, IReadOnlyCollection<FilaGerencial> pagadas)
    {
        int MesDe(DateOnly? fecha) => fecha is not { } d ? 12 : d.Year < anio ? 1 : d.Year > anio ? 12 : d.Month;
        var serie = new List<MesSerieDto>(12);
        for (var m = 1; m <= 12; m++)
        {
            var mes = m;
            var pleno = vivas.Where(x => MesDe(RangoDias.DiaDe(x.PrimeraObservacion)) <= mes).Sum(x => x.ImpuestoPleno ?? 0m);
            var hasta = pagadas.Where(x => MesDe(x.FechaPago) <= mes).ToList();
            var inferido = hasta.Where(x => x.Fuente == FuentesPago.Inferido).Sum(x => x.ValorPagado ?? 0m);
            var informado = hasta.Where(x => x.Fuente != FuentesPago.Inferido).Sum(x => x.ValorPagado ?? 0m);
            serie.Add(new MesSerieDto(string.Create(CultureInfo.InvariantCulture, $"{anio:D4}-{m:D2}"), pleno, informado + inferido, informado, inferido));
        }

        return serie;
    }

    /// <summary>Estado de cada placa activa en el año (contrato 1.5.0 <c>conteoPorEstado</c>); suma <c>totalPlacas</c>.</summary>
    private static List<ConteoEstadoDto> Conteo(IEnumerable<FilaGerencial> filas, IEnumerable<PlacaGerencial> placas, DateOnly hoy)
    {
        var porPlaca = filas.GroupBy(x => x.PlacaId).ToDictionary(g => g.Key, g => g.ToList());
        var estados = placas.Select(p => porPlaca.TryGetValue(p.Id, out var fs)
            ? fs.Select(x => EstadoDe(x, hoy)).OrderBy(e => Array.IndexOf(EstadosConteo, e)).Last()
            : p.Liquidada ? "SIN_OBLIGACION" : "SIN_LIQUIDAR").ToList();
        return [.. EstadosConteo.Select(e => new ConteoEstadoDto(e, estados.Count(x => x == e))).Where(c => c.Placas > 0)];
    }

    internal static string EstadoDe(FilaGerencial f, DateOnly hoy) => f.Estado switch
    {
        EstadosObligacion.Pagada when ConMora(f) => "PAGADA_CON_MORA",
        EstadosObligacion.Pagada when f.Descuento > 0m => "PAGADA_CON_DESCUENTO",
        EstadosObligacion.Pagada => "PAGADA",
        EstadosObligacion.Abierta when ServicioGerencial.EnVentana(f, hoy) => "PENDIENTE_EN_VENTANA",
        EstadosObligacion.Abierta => "PENDIENTE",
        EstadosObligacion.NoLiquidable => "DEUDA_SIN_CUANTIFICAR",
        EstadosObligacion.Indeterminada => "INDETERMINADA",
        _ => "SIN_OBLIGACION",
    };

    private static List<DepartamentoGerencialDto> PorDepartamento(IEnumerable<FilaGerencial> filas, IReadOnlyDictionary<string, string> deptos) =>
        [.. filas.GroupBy(x => x.Departamento ?? SinDato).Select(g =>
        {
            var vivas = g.Where(Viva).ToList();
            var pagadas = g.Where(x => x.Estado == EstadosObligacion.Pagada).ToList();
            return new DepartamentoGerencialDto(
                g.Key, g.Key == SinDato ? "Sin dato" : deptos.GetValueOrDefault(g.Key, g.Key), g.Select(x => x.PlacaId).Distinct().Count(),
                SumaNula(vivas.Select(x => x.ImpuestoPleno)).Suma, vivas.Sum(x => x.TotalInicial ?? 0m), pagadas.Sum(x => x.ValorPagado ?? 0m),
                SumaNula(pagadas.Select(Capturado)).Suma, g.Where(x => x.Estado == EstadosObligacion.Abierta).Sum(x => x.TotalUltimo ?? 0m));
        }).OrderByDescending(d => d.LiquidadoPleno ?? 0m).ThenBy(d => d.Codigo, StringComparer.Ordinal)];

    private static async Task<IResult> DescuentosAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        return Results.Ok(Descuentos(c, filas, placas));
    }

    private static DescuentosGerencialesDto Descuentos(Contexto c, List<FilaGerencial> filas, List<PlacaGerencial> placas)
    {
        var porDepto = filas.Where(f => f.Departamento is not null).GroupBy(f => f.Departamento!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var abiertas = g.Where(f => f.Estado == EstadosObligacion.Abierta).ToList();
            var r = CalculadoraLibro.Descuentos(g.Select(f => f.Obligacion()));
            var porVencer = abiertas.Where(f => ServicioGerencial.EnVentana(f, c.Hoy)).ToList();
            return new DescuentoDepartamentoDto(
                ServicioGerencial.Departamento(g.Key, c.Deptos)!, r.DescuentoInformado, g.Count(f => f.Descuento is null),
                abiertas.Count > 0 && abiertas.All(f => f.Vencimiento is null), g.All(f => f.Descuento is null),
                porVencer.Select(f => f.PlacaId).Distinct().Count(), porVencer.Sum(f => f.TotalUltimo ?? 0m));
        }).ToList();
        var enVentana = filas.Where(f => ServicioGerencial.EnVentana(f, c.Hoy)).ToList();
        var recibos = enVentana
            .Select(f => new ReciboPorVencerDto(c.Alcance.Referencia(f.TenantId), f.Placa, f.Vigencia, ServicioGerencial.Departamento(f.Departamento, c.Deptos),
                f.Vencimiento!.Value, f.Vencimiento.Value.DayNumber - c.Hoy.DayNumber, f.TotalUltimo, f.Descuento))
            .OrderBy(r => r.Dias).ThenBy(r => r.Placa, StringComparer.Ordinal)
            .ToList();
        // C22: en la vista global la ventana es la de cada compañía; la cabecera muestra la mayor de las que tienen recibos.
        var ventana = c.Alcance.Global
            ? (enVentana.Count > 0 ? enVentana.Max(f => f.Ventana) : ConfiguracionEmpresa.VentanaPorDefecto)
            : filas.Count > 0 ? filas[0].Ventana : ConfiguracionEmpresa.VentanaPorDefecto;
        return new DescuentosGerencialesDto(c.Filtros.Anio, ServicioGerencial.FechaCorte(filas, placas), placas.Count, ventana, porDepto, recibos);
    }

    private static async Task<IResult> ComposicionAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        return Results.Ok(Composicion(c.Filtros, filas, placas, d.Opciones.Value.ProyectarAtributosRunt, c.Deptos));
    }

    /// <summary>
    /// Composición (C19, C20, C24): por grupo, placas, placas gravadas (con impuesto pleno de ABIERTA o PAGADA), total (null si ningún
    /// dato) y promedio por vehículo gravado; matriz servicio × energía con avalúo e impuesto promedio. El total cuadra con la cascada.
    /// </summary>
    internal static ComposicionFlotaDto Composicion(
        FiltrosGerenciales f, IReadOnlyList<FilaGerencial> filas, IReadOnlyList<PlacaGerencial> placas, bool atributos, IReadOnlyDictionary<string, string> deptos)
    {
        var pleno = CostoPorPlaca(filas.Where(Viva));
        var exentas = filas.Where(x => x.Estado == EstadosObligacion.SinObligacion).Select(x => x.PlacaId).ToHashSet();
        GrupoComposicionDto Grupo(string clave, string etiqueta, IReadOnlyCollection<PlacaGerencial> g)
        {
            var gravadas = g.Where(p => pleno.ContainsKey(p.Id)).ToList();
            decimal? total = gravadas.Count == 0 ? null : gravadas.Sum(p => pleno[p.Id]);
            return new GrupoComposicionDto(clave, etiqueta, g.Count, gravadas.Count, total, total is { } t ? Math.Round(t / gravadas.Count, 2) : null);
        }

        List<GrupoComposicionDto> Agrupar(Func<PlacaGerencial, string> clave, Func<string, string> etiqueta) =>
            [.. placas.GroupBy(clave).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Grupo(g.Key, etiqueta(g.Key), [.. g]))];
        var porServicio = Agrupar(p => exentas.Contains(p.Id) || p.Servicio == "PUBLICO" ? ServicioGerencial.ExentoSinObligacion : p.Servicio ?? SinDato,
            k => EtiquetasServicio.GetValueOrDefault(k, k));
        var porDepto = Agrupar(p => p.Departamento ?? SinDato, k => deptos.GetValueOrDefault(k, k == SinDato ? "Sin dato" : k));
        var matriz = placas.GroupBy(p => (Servicio: p.Servicio ?? SinDato, Energia: p.Energia ?? SinDato))
            .OrderBy(g => g.Key.Servicio, StringComparer.Ordinal).ThenBy(g => g.Key.Energia, StringComparer.Ordinal)
            .Select(g =>
            {
                var grupo = Grupo(g.Key.Servicio, g.Key.Servicio, [.. g]);
                return new MatrizServicioEnergiaDto(g.Key.Servicio, g.Key.Energia, grupo.Placas, Promedio(g.Where(p => p.Avaluo is not null).Select(p => p.Avaluo!.Value)),
                    grupo.PromedioPorVehiculo, grupo.Total);
            }).ToList();
        return new ComposicionFlotaDto(
            atributos, ServicioGerencial.FechaCorte(filas, placas), placas.Count, porDepto, porServicio,
            atributos ? Agrupar(p => p.Energia ?? SinDato, k => EtiquetasEnergia.GetValueOrDefault(k, k)) : [],
            atributos ? Agrupar(p => AtributosVehiculo.RangoAntiguedad(p.ModeloAnio, f.Anio) ?? SinDato, k => k == SinDato ? "Sin dato" : $"{k} años") : [],
            atributos ? Agrupar(p => p.Clase ?? SinDato, k => k == SinDato ? "Sin dato" : k) : [],
            atributos ? matriz : [],
            Promedio(placas.Where(p => p.Avaluo is not null).Select(p => p.Avaluo!.Value)));
    }

    private static async Task<IResult> AuditoriaAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var (placa, estado, q) = FiltrosAuditoria(http.Request.Query);
        var page = Entero(http.Request.Query, "page", 1, int.MaxValue, 1);
        var pageSize = Entero(http.Request.Query, "pageSize", 20, PageSizeMaximo, 1);
        var filas = Buscar(await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, placa, estado, ct).ConfigureAwait(false), q, c.Deptos);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        var items = filas.Skip((page - 1) * pageSize).Take(pageSize).Select(f => Auditoria(c, f)).ToList();
        return Results.Ok(new PaginaAuditoriaDto(ServicioGerencial.FechaCorte(filas, placas), placas.Count, items, filas.Count, page, pageSize));
    }

    /// <summary>Búsqueda de la auditoría (D-3): prefijo de placa, código o nombre de departamento, o servicio; sin distinguir mayúsculas ni tildes.</summary>
    internal static List<FilaGerencial> Buscar(IEnumerable<FilaGerencial> filas, string? q, IReadOnlyDictionary<string, string> deptos)
    {
        if (string.IsNullOrWhiteSpace(q))
            return [.. filas];
        var t = Normalizar(q);
        return [.. filas.Where(f => Normalizar(f.Placa).StartsWith(t, StringComparison.Ordinal)
            || (f.Departamento is { } d && (d.StartsWith(t, StringComparison.Ordinal) || Normalizar(deptos.GetValueOrDefault(d, d)).StartsWith(t, StringComparison.Ordinal)))
            || (f.Servicio is { } s && Normalizar(s).StartsWith(t, StringComparison.Ordinal)))];
    }

    private static string Normalizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var ch in texto.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }

    /// <summary>Diferencia de la auditoría: impuesto pleno − valor pagado con ambos datos; AHORRO si es positiva, MORA si es negativa.</summary>
    internal static (decimal? Diferencia, string? Tipo) Diferencia(FilaGerencial f)
    {
        if (f.ValorPagado is not { } pagado || f.ImpuestoPleno is not { } pleno)
            return (null, null);
        var d = pleno - pagado;
        return (d, d > 0 ? "AHORRO" : d < 0 ? "MORA" : null);
    }

    private static ObligacionAuditoriaDto Auditoria(Contexto c, FilaGerencial f)
    {
        var (diferencia, tipo) = Diferencia(f);
        return new(
            f.Id, c.Alcance.Referencia(f.TenantId), f.Placa, f.Vigencia, ServicioGerencial.Departamento(f.Departamento, c.Deptos), f.Estado,
            SituacionesObligacion.De(f.Estado, f.Vencimiento, c.Hoy, f.Ventana), f.ImpuestoPleno, f.TotalInicial, f.TotalUltimo, f.Descuento, f.ValorPagado,
            diferencia, tipo, f.Avaluo, f.Servicio, f.Energia, AtributosVehiculo.RangoAntiguedad(f.ModeloAnio, c.Filtros.Anio), f.Fuente, f.FechaPago,
            f.Fuente == FuentesPago.Inferido ? RangoDias.DiaDe(f.UltimaObservacionDeuda) : null, f.Regla, f.PrimeraObservacion, f.CierreEn, f.AperturaItemId,
            f.CierreItemId);
    }

    private static async Task<IResult> ExportarAsync(string vista, bool excel, HttpContext http, Dependencias d, CancellationToken ct)
    {
        if (vista is not ("descuentos" or "composicion" or "auditoria"))
            throw CatalogoReportes.NoEncontrado();
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var (placa, estado, q) = vista == "auditoria" ? FiltrosAuditoria(http.Request.Query) : (null, null, null);
        var filasLibro = Buscar(await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, placa, estado, ct).ConfigureAwait(false), q, c.Deptos);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        List<ColumnaReporteDto> columnas;
        List<object> filas;
        switch (vista)
        {
            case "auditoria":
                columnas = [new("empresa", "Compañía"), new("placa", "Placa"), new("vigencia", "Vigencia"), new("estado", "Estado"), new("situacion", "Situación"),
                    new("impuestoPleno", "Impuesto pleno"), new("totalInicial", "Liquidado inicial"), new("totalUltimo", "Último total"),
                    new("descuentoInformado", "Descuento informado por el portal"), new("valorPagado", "Pagado"), new("diferencia", "Diferencia"),
                    new("tipoDiferencia", "Tipo de diferencia"), new("fuentePago", "Fuente del pago"), new("fechaPago", "Fecha de pago"), new("reglaCierre", "Regla de cierre")];
                filas = [.. filasLibro.Select(f => (object)Auditoria(c, f))];
                break;
            case "descuentos":
                columnas = [new("departamento", "Departamento"), new("descuentoInformado", "Descuento informado por el portal"), new("vigenciasSinDato", "Vigencias sin dato"),
                    new("recibosPorVencer", "Placas con recibo por vencer"), new("montoPorVencer", "Total a desembolsar")];
                filas = [.. Descuentos(c, filasLibro, placas).PorDepartamento.Cast<object>()];
                break;
            default:
                columnas = [new("clave", "Grupo"), new("etiqueta", "Etiqueta"), new("placas", "Placas"), new("placasGravadas", "Placas gravadas"), new("total", "Impuesto pleno"),
                    new("promedioPorVehiculo", "Promedio por vehículo")];
                var comp = Composicion(c.Filtros, filasLibro, placas, d.Opciones.Value.ProyectarAtributosRunt, c.Deptos);
                filas = [.. comp.PorDepartamento.Concat(comp.PorServicio).Concat(comp.PorEnergia).Concat(comp.PorAntiguedad).Concat(comp.PorClase).Cast<object>()];
                break;
        }

        if (!excel)
            ExportacionFlota.ExigirPdf(filas.Count);
        var definicion = new DefinicionReporte(TipoReporte.FlotaPagos, $"gerencial-{vista}", $"Gerencial · {vista}", columnas);
        var rango = new RangoDias(new DateOnly(c.Filtros.Anio, 1, 1), new DateOnly(c.Filtros.Anio, 12, 31));
        var archivo = ArchivoReporte.Armar(definicion, rango, columnas, filas);
        if (!excel)
            return Results.File(PdfReporte.Generar(archivo, ct), PdfReporte.ContentType, archivo.NombreArchivo("pdf"));
        var id = Guid.CreateVersion7();
        var exportado = ExportacionFlota.Excel(definicion.Codigo, columnas, archivo.Filas, archivo.Filas.Count, id, ct);
        http.Response.Headers[ExportacionFlota.CabeceraId] = id.ToString();
        return Results.File(exportado.Contenido, exportado.ContentType, exportado.Nombre);
    }

    private static async Task<IResult> PresupuestoAsync(
        int anio, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, AuditoriaLecturaBackoffice auditoria,
        AlmacenCredenciales almacen, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var p = await db.Set<PresupuestoAnual>().AsNoTracking().SingleOrDefaultAsync(x => x.Anio == anio, ct).ConfigureAwait(false);
        return Results.Ok(new PresupuestoAnualDto(anio, p?.Monto, p?.ActualizadoPor, p?.ActualizadoEn));
    }

    private static async Task<IResult> GuardarPresupuestoAsync(
        int anio, PresupuestoEntradaDto? entrada, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AlmacenCredenciales almacen, INombreActor nombres, TimeProvider reloj, CancellationToken ct)
    {
        if (anio is < 2000 or > 2100)
            throw ErroresLiquidaciones.Filtro("anio");
        if (entrada?.Monto is not { } monto || monto <= 0)
            throw new ReglaException(PresupuestoInvalido, LiteralPresupuestoInvalido, StatusCodes.Status400BadRequest) { Campo = "monto" };
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        await using var db = almacen.ContextoDe(empresa);
        var p = await db.Set<PresupuestoAnual>().SingleOrDefaultAsync(x => x.Anio == anio, ct).ConfigureAwait(false);
        if (p is null)
        {
            p = new PresupuestoAnual { TenantId = empresa, Anio = anio };
            db.Add(p);
        }

        p.Monto = monto;
        p.ActualizadoPor = actor.Length <= 200 ? actor : actor[..200];
        p.ActualizadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new PresupuestoAnualDto(anio, p.Monto, p.ActualizadoPor, p.ActualizadoEn));
    }

    private static (string? Placa, string? Estado, string? Q) FiltrosAuditoria(IQueryCollection q)
    {
        var placa = Unico(q, "placa")?.ToUpperInvariant();
        if (placa is { Length: > 10 } || (placa is not null && !placa.All(char.IsLetterOrDigit)))
            throw ErroresLiquidaciones.Filtro("placa");
        var busqueda = Unico(q, "q");
        if (busqueda is { Length: > 40 })
            throw ErroresLiquidaciones.Filtro("q");
        return (placa, Codigo(q, "estado", [.. EstadosObligacion.Todos]), busqueda);
    }

    private static string? Codigo(IQueryCollection q, string campo, string[] validos) =>
        Unico(q, campo) is { } v ? (validos.Contains(v, StringComparer.Ordinal) ? v : throw ErroresLiquidaciones.Filtro(campo)) : null;

    internal static string? Unico(IQueryCollection q, string campo)
    {
        var valores = q[campo];
        if (valores.Count > 1)
            throw ErroresLiquidaciones.Filtro(campo);
        return valores.Count == 0 || string.IsNullOrWhiteSpace(valores[0]) ? null : valores[0]!.Trim();
    }

    internal static int Entero(IQueryCollection q, string campo, int porDefecto, int maximo, int minimo)
    {
        if (Unico(q, campo) is not { } v)
            return porDefecto;
        return int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= minimo && n <= maximo ? n : throw ErroresLiquidaciones.Filtro(campo);
    }

    [GeneratedRegex("^[0-9]{2}$")]
    private static partial Regex DosDigitos();
}
