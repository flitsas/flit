using System.Globalization;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plazos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>
/// Reportes › Vehículos del gerente (Epic #14971, HU #14983): placas por valor, ficha de una placa y conductores
/// reincidentes. Placas: lo pendiente del alcance, como Gestión. Ficha: toda la historia de la placa (activos e inactivos,
/// como la bandeja con <c>activos=todos</c>), sin periodo. Conductores: todo lo impuesto en el periodo.
/// </summary>
public sealed partial class ServicioReportes
{
    public const int TamanoPaginaVehiculos = 20;

    /// <summary>Tope del ranking de conductores: es un ranking, no un listado completo.</summary>
    public const int TopeConductores = 50;

    /// <summary>Tope de página: más allá, <c>(pagina - 1) * 20</c> se desborda (REX). Nadie pagina 100.000 placas.</summary>
    public const int PaginaMaxima = 5000;

    private static int PaginaValida(int pagina) => Math.Clamp(pagina, 1, PaginaMaxima);

    private async Task<VehiculosGerente> CalcularVehiculosAsync(Alcance a, int pagina, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        pagina = PaginaValida(pagina);
        // Un vehículo es (empresa, placa): con «todas las empresas», la misma placa en dos empresas son dos filas (REX).
        var grupos = Pendientes(a).Where(c => c.Placa != null).GroupBy(c => new { c.TenantId, c.Placa })
            .Select(g => new { g.Key.TenantId, Placa = g.Key.Placa!, N = g.Count(), Organismos = g.Select(c => c.OrganismoTransitoId).Distinct().Count(), V = g.Sum(c => c.ValorTotal ?? 0) });
        var total = await grupos.CountAsync(ct).ConfigureAwait(false);
        // Orden total (valor, cantidad, placa, empresa): con «todas», dos filas con la misma placa no se cruzan entre páginas.
        var filas = await grupos.OrderByDescending(p => p.V).ThenByDescending(p => p.N).ThenBy(p => p.Placa).ThenBy(p => p.TenantId)
            .Skip((pagina - 1) * TamanoPaginaVehiculos).Take(TamanoPaginaVehiculos).ToListAsync(ct).ConfigureAwait(false);
        if (a.Tenant is not null)
            return new VehiculosGerente(filas.Select(p => new PlacaValor(p.Placa, p.N, p.Organismos, p.V)).ToList(), total, pagina);

        var tenants = filas.Select(p => p.TenantId).Distinct().ToList();
        var empresas = await db.ConfiguracionesEmpresa.AsNoTracking().Where(e => tenants.Contains(e.TenantId))
            .ToDictionaryAsync(e => e.TenantId, e => e.EmpresaNombre, ct).ConfigureAwait(false);
        return new VehiculosGerente(filas.Select(p => new PlacaValor(p.Placa, p.N, p.Organismos, p.V, p.TenantId, empresas.GetValueOrDefault(p.TenantId) ?? "Empresa sin nombre"))
            .ToList(), total, pagina);
    }

    private async Task<FichaPlaca?> CalcularFichaPlacaAsync(Alcance a, string placa, int pagina, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        // La misma normalización con que la bandeja compara «placas=X».
        if (NumeroComparendo.Normalizar(placa) is not { } normalizada)
            return null;
        pagina = PaginaValida(pagina);
        var todos = Comparendos(a).Where(c => c.Placa == normalizada);
        // Frente 2 (§2.5): los pendientes también cuentan lo «favorable por confirmar» aunque esté inactivo, como la deuda.
        var porConfirmar = Dps(a).Where(d => d.RespuestaSentido == SentidoRespuestaOt.FavorablePorConfirmar).Select(d => d.ComparendoId);
        var r = await todos.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(),
            NPend = g.Count(c => !c.Pagado && (c.Activo || porConfirmar.Contains(c.Id))),
            VPend = g.Sum(c => !c.Pagado && (c.Activo || porConfirmar.Contains(c.Id)) ? c.ValorTotal ?? 0 : 0),
            ConDp = g.Count(c => c.TieneDp),
            Favorables = g.Count(c => db.DerechosPeticion.Any(d => d.ComparendoId == c.Id && d.Estado == EstadoDp.Respondido && d.RespuestaSentido == SentidoRespuestaOt.Favorable)),
            // Como la bandeja con cobroCoactivo=true (activos por defecto).
            NCoactivo = g.Count(c => c.Activo && c.EnCobroCoactivo),
            VCoactivo = g.Sum(c => c.Activo && c.EnCobroCoactivo ? c.ValorTotal ?? 0 : 0),
            Organismos = g.Where(c => c.OrganismoTransitoId != null).Select(c => c.OrganismoTransitoId).Distinct().Count(),
            Primera = g.Min(c => c.FechaImposicion),
            Ultima = g.Max(c => c.FechaImposicion),
        }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (r is null)
            return null;

        var pag = await todos.OrderByDescending(c => c.FechaImposicion).ThenBy(c => c.NumeroNormalizado)
            .Skip((pagina - 1) * TamanoPaginaVehiculos).Take(TamanoPaginaVehiculos)
            .Select(c => new { c, Organismo = db.OrganismosTransito.Where(o => o.Id == c.OrganismoTransitoId).Select(o => o.Nombre).FirstOrDefault() })
            .ToListAsync(ct).ConfigureAwait(false);
        var motor = new MotorDePlazos(await calendario.ActualAsync(ct).ConfigureAwait(false));
        var hoy = reloj.Hoy;
        var comparendos = pag.Select(x => new ComparendoFicha(x.c.Id, x.c.Numero, x.Organismo, x.c.CodigoInfraccion, x.c.FechaImposicion,
            // Lo resuelto dice cómo se resolvió; lo pendiente, su estado legal de hoy (el de la bandeja).
            !x.c.Activo ? "Inactivo" : x.c.Pagado ? "Pagado" : motor.Evaluar(Plazos.Fechas(x.c), hoy).Estado.ToString(),
            x.c.TieneDp, x.c.Activo, x.c.ValorTotal)).ToList();

        return new FichaPlaca(normalizada, new Monto(r.NPend, r.VPend), r.Total - r.NPend, r.ConDp, r.Favorables, new Monto(r.NCoactivo, r.VCoactivo),
            r.Organismos, r.Primera, r.Ultima, comparendos, pagina, r.Total);
    }

    private async Task<ConductoresGerente> CalcularConductoresAsync(Alcance a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        var periodo = Comparendos(a).Where(c => c.FechaImposicion >= a.Desde && c.FechaImposicion <= a.Hasta);
        var sinConductor = await periodo.CountAsync(c => c.Contraventor == null || c.Contraventor.NumeroDocumento == null, ct).ConfigureAwait(false);

        // Conductor = tipo + número de documento DENTRO de una empresa: con el SuperAdmin en «todas», el mismo documento en
        // dos empresas son dos filas (JULES: nada cruza la frontera de la empresa, tampoco al agrupar).
        var conConductor = periodo.Where(c => c.Contraventor != null && c.Contraventor.NumeroDocumento != null);
        var grupos = await conConductor
            .GroupBy(c => new { c.TenantId, c.Contraventor!.TipoDocumento, c.Contraventor.NumeroDocumento })
            .Where(g => g.Count() >= 2)
            .Select(g => new
            {
                g.Key.TenantId,
                g.Key.TipoDocumento,
                Numero = g.Key.NumeroDocumento!,
                Ref = g.OrderBy(c => c.FechaImposicion).ThenBy(c => c.NumeroNormalizado).Select(c => c.Id).First(),
                Nombre = g.Max(c => c.Contraventor!.Nombres),
                N = g.Count(),
                V = g.Sum(c => c.ValorTotal ?? 0),
            })
            .OrderByDescending(x => x.N).ThenByDescending(x => x.V).ThenBy(x => x.Numero).Take(TopeConductores)
            .ToListAsync(ct).ConfigureAwait(false);

        // El código más frecuente de cada uno (en empate, el menor), en una sola consulta para los del ranking.
        var numeros = grupos.Select(x => x.Numero).Distinct().ToList();
        var codigos = await conConductor.Where(c => numeros.Contains(c.Contraventor!.NumeroDocumento!) && c.CodigoInfraccion != null)
            .GroupBy(c => new { c.TenantId, c.Contraventor!.TipoDocumento, Numero = c.Contraventor.NumeroDocumento!, Codigo = c.CodigoInfraccion! })
            .Select(g => new { g.Key.TenantId, g.Key.TipoDocumento, g.Key.Numero, g.Key.Codigo, N = g.Count() })
            .ToListAsync(ct).ConfigureAwait(false);

        var conductores = grupos.Select(x => new ConductorReincidente(
            x.Ref,
            x.TipoDocumento?.ToString(),
            Enmascarar(x.Numero),
            NombreCorto(x.Nombre),
            x.N,
            x.V,
            codigos.Where(c => c.TenantId == x.TenantId && c.TipoDocumento == x.TipoDocumento && c.Numero == x.Numero)
                .OrderByDescending(c => c.N).ThenBy(c => c.Codigo, StringComparer.Ordinal).Select(c => c.Codigo).FirstOrDefault())).ToList();
        return new ConductoresGerente(sinConductor, conductores);
    }

    /// <summary>Documento enmascarado: solo los 4 últimos dígitos («···4521»); si tiene 4 o menos, nada.</summary>
    public static string Enmascarar(string? numero)
    {
        var limpio = new string((numero ?? string.Empty).Where(char.IsLetterOrDigit).ToArray());
        return limpio.Length > 4 ? $"···{limpio[^4..]}" : "···";
    }

    /// <summary>Nombre abreviado: el primero completo y las iniciales del resto («JUAN PÉREZ ROJAS» → «Juan P. R.»).</summary>
    public static string NombreCorto(string? nombre)
    {
        var partes = (nombre ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (partes.Length == 0)
            return "Sin nombre";
        var primero = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(partes[0].ToLowerInvariant());
        return string.Join(' ', [primero, .. partes.Skip(1).Select(p => $"{char.ToUpperInvariant(p[0])}.")]);
    }
}
