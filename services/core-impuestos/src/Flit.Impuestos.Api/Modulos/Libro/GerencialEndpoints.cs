using System.Globalization;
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

public sealed record CascadaDto(decimal? Presupuesto, decimal Liquidado, decimal DescuentoInformado, decimal Pagado, decimal Pendiente);

public sealed record MesSerieDto(string Mes, decimal Liquidado, decimal Pagado, decimal PagadoInferido);

public sealed record KpisGerencialesDto(int Anio, AlcanceGerencialDto Alcance, bool SinPresupuesto, IReadOnlyList<KpiGerencialDto> Kpis, CascadaDto Cascada, IReadOnlyList<MesSerieDto> SerieMensual);

public sealed record DescuentoDepartamentoDto(DepartamentoDto Departamento, decimal DescuentoInformado, int VigenciasSinDato, bool SinFechaLimite, bool SinDatoDescuento, int RecibosPorVencer, decimal MontoPorVencer);

public sealed record ReciboPorVencerDto(ReferenciaDto Empresa, string Placa, int Vigencia, DepartamentoDto? Departamento, DateOnly FechaLimite, int Dias, decimal? Total);

public sealed record DescuentosGerencialesDto(int Anio, int VentanaDias, IReadOnlyList<DescuentoDepartamentoDto> PorDepartamento, IReadOnlyList<ReciboPorVencerDto> RecibosPorVencer);

public sealed record GrupoComposicionDto(string Clave, string Etiqueta, int Placas, decimal? Total);

public sealed record ComposicionFlotaDto(bool AtributosDisponibles, int TotalPlacas, IReadOnlyList<GrupoComposicionDto> PorDepartamento, IReadOnlyList<GrupoComposicionDto> PorServicio, IReadOnlyList<GrupoComposicionDto> PorEnergia, IReadOnlyList<GrupoComposicionDto> PorAntiguedad, decimal? AvaluoPromedio);

public sealed record ObligacionAuditoriaDto(
    Guid Id, ReferenciaDto Empresa, string Placa, int Vigencia, DepartamentoDto? Departamento, string Estado, string? Situacion, decimal? TotalInicial,
    decimal? TotalUltimo, decimal? DescuentoInformado, decimal? ValorPagado, string? FuentePago, DateOnly? FechaPago, DateOnly? FechaPagoDesde,
    string? ReglaCierre, DateTimeOffset AperturaEn, DateTimeOffset? CierreEn, Guid AperturaItemId, Guid? CierreItemId);

public sealed record PaginaAuditoriaDto(IReadOnlyList<ObligacionAuditoriaDto> Items, int Total, int Page, int PageSize);

/// <summary>
/// Vistas gerenciales (HU #14959 F1, F3–F6; impuestos.v1.yaml 1.4.0): <c>/gerencial/kpis</c>, <c>/descuentos</c>, <c>/composicion</c>,
/// <c>/auditoria</c>, su exportación y el presupuesto anual. Permiso <c>impuestos.gerencial.ver</c> (solo <c>admin_impuestos</c> y el
/// Super Admin, 11b); el Super Admin sin <c>?empresa</c> ve todas las compañías con lectura auditada (recurso <c>gerencial</c>) y el admin
/// toda su compañía (D11). Reemplaza <c>/gerencial/resumen</c> y <c>/gerencial/vigencias</c> (retiradas en F4).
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
    private const int PageSizeMaximo = 100;

    private static readonly Dictionary<string, string> EtiquetasServicio = new(StringComparer.Ordinal)
    {
        ["PARTICULAR"] = "Particular", ["PUBLICO"] = "Público", ["OFICIAL"] = "Oficial", ["OTRO"] = "Otro", [ServicioGerencial.ExentoSinObligacion] = "Exento / Sin obligación",
        ["SIN_DATO"] = "Sin dato",
    };

    private static readonly Dictionary<string, string> EtiquetasEnergia = new(StringComparer.Ordinal)
    {
        [AtributosVehiculo.Combustion] = "Combustión", [AtributosVehiculo.Hibrido] = "Híbrido", [AtributosVehiculo.Electrico] = "Eléctrico",
        [AtributosVehiculo.Otro] = "Otro", ["SIN_DATO"] = "Sin dato",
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
        var anio = Entero(q, "anio", hoy.Year, 2100, 2000);
        var departamento = Unico(q, "departamento");
        if (departamento is not null && !DosDigitos().IsMatch(departamento))
            throw ErroresLiquidaciones.Filtro("departamento");
        var servicio = Codigo(q, "servicio", ["PARTICULAR", "PUBLICO", "OFICIAL", "OTRO"]);
        var energia = Codigo(q, "energia", [AtributosVehiculo.Combustion, AtributosVehiculo.Hibrido, AtributosVehiculo.Electrico, AtributosVehiculo.Otro]);
        var antiguedad = Codigo(q, "antiguedad", ["0-5", "6-10", "11-20", "21+"]);
        var alcance = await d.Filtro.ResolverAsync(q[EmpresaExplicita.Parametro], Recurso, ct).ConfigureAwait(false);
        var fuente = FuenteLiquidaciones.Abrir(alcance, d.Almacen, d.Lectura);
        var deptos = await ServicioGerencial.NombresDepartamentosAsync(fuente.Db, ct).ConfigureAwait(false);
        return new Contexto(alcance, fuente, new FiltrosGerenciales(anio, departamento, servicio, energia, antiguedad), hoy, deptos);
    }

    private static async Task<IResult> KpisAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        var presupuesto = await ServicioGerencial.PresupuestoAsync(c.Fuente.Db, c.Alcance, c.Filtros.Anio, ct).ConfigureAwait(false);
        return Results.Ok(Kpis(c.Alcance, c.Filtros.Anio, filas, placas, presupuesto, c.Hoy));
    }

    internal static KpisGerencialesDto Kpis(AlcanceLectura alcance, int anio, IReadOnlyList<FilaGerencial> filas, IReadOnlyList<PlacaGerencial> placas, decimal? presupuesto, DateOnly hoy)
    {
        var vivas = filas.Where(f => f.Estado is EstadosObligacion.Abierta or EstadosObligacion.Pagada).ToList();
        var pagadas = filas.Where(f => f.Estado == EstadosObligacion.Pagada).ToList();
        var abiertas = filas.Where(f => f.Estado == EstadosObligacion.Abierta).ToList();
        var (liquidado, liquidadoSinDato) = CalculadoraLibro.SumaConDato(vivas.Select(f => f.TotalInicial));
        var (pagado, pagadoSinDato) = CalculadoraLibro.SumaConDato(pagadas.Select(f => f.ValorPagado));
        var (pendiente, pendienteSinDato) = CalculadoraLibro.SumaConDato(abiertas.Select(f => f.TotalUltimo));
        var descuentos = CalculadoraLibro.Descuentos(filas.Select(f => f.Obligacion()));
        var (moraSinDato, desvio) = (vivas.Count(f => CalculadoraLibro.SobrecostoMora(f.Obligacion()) is null),
            CalculadoraLibro.SumaConDato(pagadas.Select(f => CalculadoraLibro.Desviacion(f.Obligacion()))));
        var riesgo = CalculadoraLibro.SumaConDato(abiertas.Where(f => ServicioGerencial.EnVentana(f, hoy)).Select(f => f.TotalUltimo));
        var conDeuda = filas.Where(f => f.Estado is EstadosObligacion.Abierta or EstadosObligacion.NoLiquidable or EstadosObligacion.Indeterminada)
            .Select(f => f.PlacaId).ToHashSet();
        var cobertura = placas.Count == 0 ? (decimal?)null : Math.Round(100m * placas.Count(p => !conDeuda.Contains(p.Id)) / placas.Count, 1);
        var placasConObligacion = vivas.Select(f => f.PlacaId).Distinct().Count();
        MezclaFuentesDto M(int sinDato) => ServicioGerencial.Mezcla(pagadas, sinDato);
        List<KpiGerencialDto> kpis =
        [
            new("EJECUCION_PRESUPUESTAL", presupuesto is { } p && p > 0 ? Math.Round(100m * (pagado + pendiente) / p, 1) : null, "PORCENTAJE", M(pagadoSinDato + pendienteSinDato)),
            new("DESVIACION", desvio.Suma, "PESOS", M(desvio.SinDato)),
            new("DESCUENTO_INFORMADO", descuentos.DescuentoInformado, "PESOS", M(descuentos.VigenciasSinDato)),
            new("SOBRECOSTO_MORA", descuentos.SobrecostoMora, "PESOS", M(moraSinDato)),
            new("COBERTURA_FLOTA", cobertura, "PORCENTAJE", M(0)),
            new("RIESGO_INMINENTE", riesgo.Suma, "PESOS", M(riesgo.SinDato)),
            new("COSTO_PROMEDIO_VEHICULO", placasConObligacion == 0 ? null : Math.Round(liquidado / placasConObligacion, 2), "PESOS", M(liquidadoSinDato)),
        ];
        var serie = Enumerable.Range(1, 12).Select(m =>
        {
            var mes = string.Create(CultureInfo.InvariantCulture, $"{anio:D4}-{m:D2}");
            return new MesSerieDto(
                mes,
                vivas.Where(f => ServicioGerencial.Mes(RangoDias.DiaDe(f.PrimeraObservacion)) == mes).Sum(f => f.TotalInicial ?? 0m),
                pagadas.Where(f => f.Fuente != FuentesPago.Inferido && f.FechaPago is { } fp && ServicioGerencial.Mes(fp) == mes).Sum(f => f.ValorPagado ?? 0m),
                pagadas.Where(f => f.Fuente == FuentesPago.Inferido && f.FechaPago is { } fp && ServicioGerencial.Mes(fp) == mes).Sum(f => f.ValorPagado ?? 0m));
        }).ToList();
        var empresa = alcance.Global ? null : alcance.Referencia(alcance.Empresas[0]);
        return new KpisGerencialesDto(anio, new AlcanceGerencialDto(alcance.Global, empresa), presupuesto is null, kpis,
            new CascadaDto(presupuesto, liquidado, descuentos.DescuentoInformado, pagado, pendiente), serie);
    }

    private static async Task<IResult> DescuentosAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        return Results.Ok(Descuentos(c, filas));
    }

    private static DescuentosGerencialesDto Descuentos(Contexto c, List<FilaGerencial> filas)
    {
        var porDepto = filas.Where(f => f.Departamento is not null).GroupBy(f => f.Departamento!).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var vivas = g.Where(f => f.Estado is EstadosObligacion.Abierta or EstadosObligacion.Pagada).ToList();
            var abiertas = g.Where(f => f.Estado == EstadosObligacion.Abierta).ToList();
            var r = CalculadoraLibro.Descuentos(g.Select(f => f.Obligacion()));
            var porVencer = abiertas.Where(f => ServicioGerencial.EnVentana(f, c.Hoy)).ToList();
            return new DescuentoDepartamentoDto(
                ServicioGerencial.Departamento(g.Key, c.Deptos)!, r.DescuentoInformado, g.Count(f => f.Descuento is null),
                abiertas.Count > 0 && abiertas.All(f => f.Vencimiento is null), g.All(f => f.Descuento is null),
                porVencer.Select(f => f.PlacaId).Distinct().Count(), porVencer.Sum(f => f.TotalUltimo ?? 0m));
        }).ToList();
        var recibos = filas.Where(f => ServicioGerencial.EnVentana(f, c.Hoy)).OrderBy(f => f.Vencimiento).ThenBy(f => f.Placa, StringComparer.Ordinal)
            .Select(f => new ReciboPorVencerDto(c.Alcance.Referencia(f.TenantId), f.Placa, f.Vigencia, ServicioGerencial.Departamento(f.Departamento, c.Deptos),
                f.Vencimiento!.Value, f.Vencimiento.Value.DayNumber - c.Hoy.DayNumber, f.TotalUltimo))
            .ToList();
        var ventana = c.Alcance.Global ? ConfiguracionEmpresa.VentanaPorDefecto : filas.Count > 0 ? filas[0].Ventana : ConfiguracionEmpresa.VentanaPorDefecto;
        return new DescuentosGerencialesDto(c.Filtros.Anio, ventana, porDepto, recibos);
    }

    private static async Task<IResult> ComposicionAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
        return Results.Ok(Composicion(c, filas, placas, d.Opciones.Value.ProyectarAtributosRunt));
    }

    private static ComposicionFlotaDto Composicion(Contexto c, List<FilaGerencial> filas, List<PlacaGerencial> placas, bool atributos)
    {
        var liquidado = filas.GroupBy(f => f.PlacaId).ToDictionary(g => g.Key, g => g.Where(f => f.TotalInicial is not null).Select(f => f.TotalInicial!.Value).DefaultIfEmpty().Sum());
        var exentas = filas.Where(f => f.Estado == EstadosObligacion.SinObligacion).Select(f => f.PlacaId).ToHashSet();
        List<GrupoComposicionDto> Agrupar(Func<PlacaGerencial, string> clave, Func<string, string> etiqueta) =>
            [.. placas.GroupBy(clave).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new GrupoComposicionDto(g.Key, etiqueta(g.Key), g.Count(), g.Any(p => liquidado.ContainsKey(p.Id)) ? g.Sum(p => liquidado.GetValueOrDefault(p.Id)) : null))];
        var porServicio = Agrupar(p => exentas.Contains(p.Id) || p.Servicio == "PUBLICO" ? ServicioGerencial.ExentoSinObligacion : p.Servicio ?? "SIN_DATO",
            k => EtiquetasServicio.GetValueOrDefault(k, k));
        var porDepto = Agrupar(p => p.Departamento ?? "SIN_DATO", k => c.Deptos.GetValueOrDefault(k, k == "SIN_DATO" ? "Sin dato" : k));
        var avaluos = placas.Where(p => p.Avaluo is not null).Select(p => p.Avaluo!.Value).ToList();
        return new ComposicionFlotaDto(
            atributos, placas.Count, porDepto, porServicio,
            atributos ? Agrupar(p => p.Energia ?? "SIN_DATO", k => EtiquetasEnergia.GetValueOrDefault(k, k)) : [],
            atributos ? Agrupar(p => AtributosVehiculo.RangoAntiguedad(p.ModeloAnio, c.Filtros.Anio) ?? "SIN_DATO", k => k == "SIN_DATO" ? "Sin dato" : $"{k} años") : [],
            avaluos.Count == 0 ? null : Math.Round(avaluos.Average(), 2));
    }

    private static async Task<IResult> AuditoriaAsync(HttpContext http, [AsParameters] Dependencias d, CancellationToken ct)
    {
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var (placa, estado) = FiltrosAuditoria(http.Request.Query);
        var page = Entero(http.Request.Query, "page", 1, int.MaxValue, 1);
        var pageSize = Entero(http.Request.Query, "pageSize", 20, PageSizeMaximo, 1);
        var filas = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, placa, estado, ct).ConfigureAwait(false);
        var items = filas.Skip((page - 1) * pageSize).Take(pageSize).Select(f => Auditoria(c, f)).ToList();
        return Results.Ok(new PaginaAuditoriaDto(items, filas.Count, page, pageSize));
    }

    private static ObligacionAuditoriaDto Auditoria(Contexto c, FilaGerencial f) => new(
        f.Id, c.Alcance.Referencia(f.TenantId), f.Placa, f.Vigencia, ServicioGerencial.Departamento(f.Departamento, c.Deptos), f.Estado,
        SituacionesObligacion.De(f.Estado, f.Vencimiento, c.Hoy, f.Ventana), f.TotalInicial, f.TotalUltimo, f.Descuento, f.ValorPagado, f.Fuente, f.FechaPago,
        f.Fuente == FuentesPago.Inferido ? RangoDias.DiaDe(f.UltimaObservacionDeuda) : null, f.Regla, f.PrimeraObservacion, f.CierreEn, f.AperturaItemId, f.CierreItemId);

    private static async Task<IResult> ExportarAsync(string vista, bool excel, HttpContext http, Dependencias d, CancellationToken ct)
    {
        if (vista is not ("descuentos" or "composicion" or "auditoria"))
            throw CatalogoReportes.NoEncontrado();
        await using var c = await AbrirAsync(http, d, ct).ConfigureAwait(false);
        var filasLibro = await ServicioGerencial.ObligacionesAsync(c.Fuente.Db, c.Alcance, c.Filtros, null, null, ct).ConfigureAwait(false);
        List<ColumnaReporteDto> columnas;
        List<object> filas;
        switch (vista)
        {
            case "auditoria":
                columnas = [new("empresa", "Compañía"), new("placa", "Placa"), new("vigencia", "Vigencia"), new("estado", "Estado"), new("situacion", "Situación"),
                    new("totalInicial", "Liquidado inicial"), new("totalUltimo", "Último total"), new("descuentoInformado", "Descuento informado por el portal"),
                    new("valorPagado", "Pagado"), new("fuentePago", "Fuente del pago"), new("fechaPago", "Fecha de pago"), new("reglaCierre", "Regla de cierre")];
                filas = [.. filasLibro.Select(f => (object)Auditoria(c, f))];
                break;
            case "descuentos":
                columnas = [new("departamento", "Departamento"), new("descuentoInformado", "Descuento informado por el portal"), new("vigenciasSinDato", "Vigencias sin dato"),
                    new("recibosPorVencer", "Placas con recibo por vencer"), new("montoPorVencer", "Total a desembolsar")];
                filas = [.. Descuentos(c, filasLibro).PorDepartamento.Cast<object>()];
                break;
            default:
                var placas = await ServicioGerencial.PlacasAsync(c.Fuente.Db, c.Alcance, c.Filtros, ct).ConfigureAwait(false);
                columnas = [new("clave", "Grupo"), new("etiqueta", "Etiqueta"), new("placas", "Placas"), new("total", "Liquidado")];
                var comp = Composicion(c, filasLibro, placas, d.Opciones.Value.ProyectarAtributosRunt);
                filas = [.. comp.PorDepartamento.Concat(comp.PorServicio).Concat(comp.PorEnergia).Concat(comp.PorAntiguedad).Cast<object>()];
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

    private static (string? Placa, string? Estado) FiltrosAuditoria(IQueryCollection q)
    {
        var placa = Unico(q, "placa")?.ToUpperInvariant();
        if (placa is { Length: > 10 } || (placa is not null && !placa.All(char.IsLetterOrDigit)))
            throw ErroresLiquidaciones.Filtro("placa");
        return (placa, Codigo(q, "estado", [.. EstadosObligacion.Todos]));
    }

    private static string? Codigo(IQueryCollection q, string campo, string[] validos) =>
        Unico(q, campo) is { } v ? (validos.Contains(v, StringComparer.Ordinal) ? v : throw ErroresLiquidaciones.Filtro(campo)) : null;

    private static string? Unico(IQueryCollection q, string campo)
    {
        var valores = q[campo];
        if (valores.Count > 1)
            throw ErroresLiquidaciones.Filtro(campo);
        return valores.Count == 0 || string.IsNullOrWhiteSpace(valores[0]) ? null : valores[0]!.Trim();
    }

    private static int Entero(IQueryCollection q, string campo, int porDefecto, int maximo, int minimo)
    {
        if (Unico(q, campo) is not { } v)
            return porDefecto;
        return int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= minimo && n <= maximo ? n : throw ErroresLiquidaciones.Filtro(campo);
    }

    [GeneratedRegex("^[0-9]{2}$")]
    private static partial Regex DosDigitos();
}
