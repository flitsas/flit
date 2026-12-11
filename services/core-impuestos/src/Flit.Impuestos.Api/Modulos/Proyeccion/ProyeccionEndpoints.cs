using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Estadisticas;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Proyeccion;

public sealed record TarifaDto(decimal AvaluoDesde, decimal? AvaluoHasta, decimal TarifaMilaje, string Fuente);

public sealed record BeneficioDto(string Codigo, string Descripcion, decimal Porcentaje, string Fuente);

public sealed record IpcDto(decimal Optimista, decimal Base, decimal Conservador);

public sealed record CatalogoTarifasEntradaDto(IReadOnlyList<TarifaDto>? Tarifas, IReadOnlyList<BeneficioDto>? Beneficios, IpcDto? Ipc, decimal? Depreciacion);

public sealed record CatalogoTarifasDto(
    int Anio, IReadOnlyList<TarifaDto> Tarifas, IReadOnlyList<BeneficioDto> Beneficios, IpcDto Ipc, decimal Depreciacion, bool Validado, string? ValidadoPor,
    DateTimeOffset? ValidadoEn);

/// <summary>
/// Catálogo de tarifas (HU #14959 G1, solo Super Admin: <c>/backoffice/tarifas/{anio}</c> y <c>/validar</c>) y proyección del año
/// siguiente (G2, <c>/gerencial/proyeccion</c>, permiso <c>impuestos.gerencial.ver</c>, vista global del Super Admin auditada).
/// </summary>
/// <example>
/// <code>
/// ProyeccionEndpoints.Map(api);
/// </code>
/// </example>
internal static class ProyeccionEndpoints
{
    public const string FuenteRequerida = "FUENTE_REQUERIDA";
    public const string TarifaInvalida = "TARIFA_INVALIDA";
    public const string CatalogoNoValidado = "CATALOGO_NO_VALIDADO";
    public const string CatalogoVacio = "CATALOGO_VACIO";

    public static void Map(RouteGroupBuilder api)
    {
        var bo = api.MapGroup("/backoffice/tarifas").RequireAuthorization(PoliticaBackoffice.Nombre).SinCacheEnRespuesta();
        bo.MapGet("/{anio:int}", ObtenerAsync).RequirePermiso(Permisos.BackofficeVer).WithName("ObtenerCatalogoTarifas");
        bo.MapPut("/{anio:int}", GuardarAsync).RequirePermiso(Permisos.BackofficeVer).CuerpoAcotado().WithName("GuardarCatalogoTarifas");
        bo.MapPost("/{anio:int}/validar", ValidarAsync).RequirePermiso(Permisos.BackofficeVer).WithName("ValidarCatalogoTarifas");
        api.MapGet("/gerencial/proyeccion", ProyectarAsync).RequirePermiso(Permisos.GerencialVer).SinCacheEnRespuesta().WithName("GerencialProyeccion");
    }

    private static async Task<IResult> ObtenerAsync(int anio, ImpuestosDb db, CancellationToken ct) =>
        await LeerAsync(db, anio, ct).ConfigureAwait(false) is { } c ? Results.Ok(c) : Results.Ok(new CatalogoTarifasDto(anio, [], [], new IpcDto(0, 0, 0), 0, false, null, null));

    private static async Task<IResult> GuardarAsync(int anio, CatalogoTarifasEntradaDto? entrada, ImpuestosDb db, UsuarioActual usuario, INombreActor nombres, TimeProvider reloj, CancellationToken ct)
    {
        Validar(anio, entrada);
        var actor = Recortar(await nombres.NombreAsync(usuario, ct).ConfigureAwait(false));
        var catalogo = await db.Set<CatalogoTarifas>().SingleOrDefaultAsync(c => c.Anio == anio, ct).ConfigureAwait(false);
        if (catalogo is null)
        {
            catalogo = new CatalogoTarifas { Anio = anio };
            db.Add(catalogo);
        }
        else
        {
            db.RemoveRange(await db.Set<TarifaVigencia>().Where(t => t.Anio == anio).ToListAsync(ct).ConfigureAwait(false));
            db.RemoveRange(await db.Set<BeneficioVigencia>().Where(t => t.Anio == anio).ToListAsync(ct).ConfigureAwait(false));
        }

        catalogo.IpcOptimista = entrada!.Ipc!.Optimista;
        catalogo.IpcBase = entrada.Ipc.Base;
        catalogo.IpcConservador = entrada.Ipc.Conservador;
        catalogo.Depreciacion = entrada.Depreciacion!.Value;
        catalogo.Validado = false;
        catalogo.ValidadoPor = null;
        catalogo.ValidadoEn = null;
        catalogo.ActualizadoPor = actor;
        catalogo.ActualizadoEn = reloj.GetUtcNow();
        foreach (var t in entrada.Tarifas!)
            db.Add(new TarifaVigencia { Anio = anio, AvaluoDesde = t.AvaluoDesde, AvaluoHasta = t.AvaluoHasta, TarifaMilaje = t.TarifaMilaje, Fuente = t.Fuente.Trim() });
        foreach (var b in entrada.Beneficios ?? [])
            db.Add(new BeneficioVigencia { Anio = anio, Codigo = b.Codigo.Trim(), Descripcion = b.Descripcion.Trim(), Porcentaje = b.Porcentaje, Fuente = b.Fuente.Trim() });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(await LeerAsync(db, anio, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> ValidarAsync(int anio, ImpuestosDb db, UsuarioActual usuario, INombreActor nombres, TimeProvider reloj, CancellationToken ct)
    {
        var catalogo = await db.Set<CatalogoTarifas>().SingleOrDefaultAsync(c => c.Anio == anio, ct).ConfigureAwait(false);
        if (catalogo is null || !await db.Set<TarifaVigencia>().AnyAsync(t => t.Anio == anio, ct).ConfigureAwait(false))
            throw new ReglaException(CatalogoVacio, "El catálogo no tiene tarifas.", StatusCodes.Status409Conflict);
        catalogo.Validado = true;
        catalogo.ValidadoPor = Recortar(await nombres.NombreAsync(usuario, ct).ConfigureAwait(false));
        catalogo.ValidadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(await LeerAsync(db, anio, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> ProyectarAsync(
        HttpContext http, UsuarioActual usuario, FiltroEstadisticas filtro, AlmacenCredenciales almacen, LecturaEntreEmpresas lectura, ImpuestosDb db,
        TimeProvider reloj, CancellationToken ct)
    {
        var q = http.Request.Query;
        FiltroEstadisticas.ValidarEmpresa(usuario, q[EmpresaExplicita.Parametro]);
        var anio = int.TryParse(q["anio"], out var a) && a is >= 2000 and <= 2100 ? a
            : q["anio"].Count == 0 ? RangoDias.Hoy(reloj).Year + 1 : throw ErroresLiquidaciones.Filtro("anio");
        var departamento = q["departamento"].Count == 0 ? null : q["departamento"][0];
        var catalogo = await LeerAsync(db, anio, ct).ConfigureAwait(false);
        if (catalogo is not { Validado: true })
            throw new ReglaException(CatalogoNoValidado, $"El catálogo {anio} no está validado", StatusCodes.Status409Conflict);
        var alcance = await filtro.ResolverAsync(q[EmpresaExplicita.Parametro], Libro.GerencialEndpoints.Recurso, ct).ConfigureAwait(false);
        await using var fuente = FuenteLiquidaciones.Abrir(alcance, almacen, lectura);
        var placas = await Libro.ServicioGerencial.PlacasAsync(fuente.Db, alcance, new Libro.FiltrosGerenciales(anio, departamento, null, null, null), ct).ConfigureAwait(false);
        var vehiculos = placas.Where(p => p.Avaluo is > 0 && p.Servicio != "PUBLICO")
            .Select(p => new VehiculoProyeccion(p.Placa, p.Avaluo!.Value, p.Energia)).ToList();
        var motor = new CatalogoProyeccion(
            [.. catalogo.Tarifas.Select(t => new TarifaProyeccion(t.AvaluoDesde, t.AvaluoHasta, t.TarifaMilaje))],
            [.. catalogo.Beneficios.Select(b => new BeneficioProyeccion(b.Codigo, b.Porcentaje))], catalogo.Ipc.Optimista, catalogo.Ipc.Base,
            catalogo.Ipc.Conservador, catalogo.Depreciacion);
        var (escenarios, acantilado) = MotorProyeccion.Proyectar(motor, vehiculos);
        return Results.Ok(new ProyeccionAnualDto(anio, MotorProyeccion.Rotulo, escenarios, acantilado));
    }

    private static void Validar(int anio, CatalogoTarifasEntradaDto? e)
    {
        if (anio is < 2000 or > 2100 || e?.Tarifas is not { Count: > 0 } tarifas || e.Ipc is null || e.Depreciacion is not { } d || d is < -1 or >= 1)
            throw new ReglaException(TarifaInvalida, "Una tarifa no es válida.", StatusCodes.Status400BadRequest);
        if (tarifas.Any(t => string.IsNullOrWhiteSpace(t.Fuente)) || (e.Beneficios ?? []).Any(b => string.IsNullOrWhiteSpace(b.Fuente)))
            throw new ReglaException(FuenteRequerida, "La fuente es obligatoria", StatusCodes.Status400BadRequest) { Campo = "fuente" };
        if (tarifas.Any(t => t.AvaluoDesde < 0 || t.TarifaMilaje < 0 || (t.AvaluoHasta is { } h && h <= t.AvaluoDesde) || t.Fuente.Length > 200)
            || tarifas.GroupBy(t => t.AvaluoDesde).Any(g => g.Count() > 1)
            || (e.Beneficios ?? []).Any(b => string.IsNullOrWhiteSpace(b.Codigo) || b.Codigo.Length > 40 || b.Porcentaje is < 0 or > 100 || b.Fuente.Length > 200))
            throw new ReglaException(TarifaInvalida, "Una tarifa no es válida.", StatusCodes.Status400BadRequest);
    }

    private static async Task<CatalogoTarifasDto?> LeerAsync(ImpuestosDb db, int anio, CancellationToken ct)
    {
        var c = await db.Set<CatalogoTarifas>().AsNoTracking().SingleOrDefaultAsync(x => x.Anio == anio, ct).ConfigureAwait(false);
        if (c is null)
            return null;
        var tarifas = await db.Set<TarifaVigencia>().AsNoTracking().Where(t => t.Anio == anio).OrderBy(t => t.AvaluoDesde)
            .Select(t => new TarifaDto(t.AvaluoDesde, t.AvaluoHasta, t.TarifaMilaje, t.Fuente)).ToListAsync(ct).ConfigureAwait(false);
        var beneficios = await db.Set<BeneficioVigencia>().AsNoTracking().Where(t => t.Anio == anio).OrderBy(t => t.Codigo)
            .Select(b => new BeneficioDto(b.Codigo, b.Descripcion, b.Porcentaje, b.Fuente)).ToListAsync(ct).ConfigureAwait(false);
        return new CatalogoTarifasDto(anio, tarifas, beneficios, new IpcDto(c.IpcOptimista, c.IpcBase, c.IpcConservador), c.Depreciacion, c.Validado, c.ValidadoPor, c.ValidadoEn);
    }

    private static string Recortar(string texto) => texto.Length <= 200 ? texto : texto[..200];
}
