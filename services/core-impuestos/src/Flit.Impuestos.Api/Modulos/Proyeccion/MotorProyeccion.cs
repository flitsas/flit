using System.Globalization;
using Flit.Impuestos.Domain.Flota;

namespace Flit.Impuestos.Api.Modulos.Proyeccion;

/// <summary>Un tramo del catálogo: avalúo desde y hasta, ambos inclusivos (C6); <c>Hasta</c> null en el último.</summary>
public sealed record TarifaProyeccion(decimal Desde, decimal? Hasta, decimal Milaje)
{
    public bool Contiene(decimal avaluo) => avaluo >= Desde && (Hasta is null || avaluo <= Hasta);
}

public sealed record BeneficioProyeccion(string Codigo, decimal Porcentaje);

/// <summary>
/// Catálogo validado del año. <c>Depreciacion</c> queda informativa desde la 1.5.0: la proyección usa
/// <see cref="MotorProyeccion.DepreciacionHasta3Anios"/> y <see cref="MotorProyeccion.DepreciacionDesde4Anios"/>.
/// </summary>
public sealed record CatalogoProyeccion(
    IReadOnlyList<TarifaProyeccion> Tarifas, IReadOnlyList<BeneficioProyeccion> Beneficios, decimal IpcOptimista, decimal IpcBase, decimal IpcConservador,
    decimal Depreciacion);

/// <summary>Un vehículo proyectable: avalúo actual, energía, departamento y edad (años desde la matrícula en el año en curso; null sin dato).</summary>
public sealed record VehiculoProyeccion(string Placa, decimal Avaluo, string? Energia, string? Departamento = null, int? Edad = null);

/// <summary>Parámetros del simulador (G-8): IPC en puntos porcentuales (agrega el escenario SIMULADO), vehículos nuevos y % de eléctricos.</summary>
public sealed record SimulacionProyeccion(decimal? Ipc = null, int VehiculosNuevos = 0, decimal PorcentajeElectricos = 0m);

public sealed record EscenarioDto(string Escenario, string Nombre, decimal Ipc, decimal Total, int Placas, decimal? VariacionVsCierre);

public sealed record EnergiaProyeccionDto(string Energia, decimal Actual, decimal Proyectado);

public sealed record AcantiladoEcoDto(string Placa, string Energia, int Edad);

public sealed record ResultadoProyeccion(
    IReadOnlyList<EscenarioDto> Escenarios, IReadOnlyList<EnergiaProyeccionDto> PorEnergia, IReadOnlyList<AcantiladoEcoDto> VehiculosAcantiladoEco, decimal AhorroBeneficios);

/// <summary>
/// Proyección del impuesto del año siguiente (HU #14959 G2; analisis_impuestos_flota.md §2.1 y §6; plan de revisión C6–C8, C16, C23;
/// G-3, G-8). Por vehículo: avalúo × (1 − depreciación por edad: 8,5 % hasta 3 años, 4,5 % después) × (1 + IPC); tarifa del tramo
/// inclusivo + 2 por mil en Bogotá (11) y Cundinamarca (25), con tope de 10 por mil para eléctricos; × (1 − beneficio eco) solo en 11, 25 y
/// 05 y si el año proyectado no pasa de 5 años de matrícula; redondeo a miles por vehículo. Escenarios = IPC bajo, medio y alto del
/// catálogo con nombre «IPC x %» y SIMULADO con el IPC del simulador; sin pronto pago (D3=c). Es una estimación, nunca una liquidación.
/// </summary>
/// <example>
/// <code>
/// var r = MotorProyeccion.Proyectar(catalogo, [new VehiculoProyeccion("ABC123", 49_000_000m, "COMBUSTION", "11", 4)], new(), 0m, new Dictionary&lt;string, decimal&gt;());
/// </code>
/// </example>
public static class MotorProyeccion
{
    public const string Rotulo = "Estimación, no es una liquidación";

    /// <summary>Depreciación anual hasta 3 años de edad (md §6.1; supuesto del diseño del HTML).</summary>
    public const decimal DepreciacionHasta3Anios = 0.085m;

    /// <summary>Depreciación anual desde 4 años de edad (md §6.1; supuesto del diseño del HTML).</summary>
    public const decimal DepreciacionDesde4Anios = 0.045m;

    /// <summary>Recargo de Bogotá y Cundinamarca: +0,2 % = 2 por mil (md §2.1).</summary>
    public const decimal RecargoMilaje = 2m;

    /// <summary>Tope legal de eléctricos: 1 % = 10 por mil (Ley 1964/2019, md §2.1).</summary>
    public const decimal TopeElectricoMilaje = 10m;

    /// <summary>Años de matrícula con beneficio eco (md §2.1 y §6.3).</summary>
    public const int AniosBeneficioEco = 5;

    /// <summary>Impuesto promedio de un vehículo nuevo eléctrico (supuesto del diseño, dashboard_impuestos_flota.html).</summary>
    public const decimal NuevoElectrico = 1_450_000m;

    /// <summary>Impuesto promedio de un vehículo nuevo de combustión (supuesto del diseño, dashboard_impuestos_flota.html).</summary>
    public const decimal NuevoCombustion = 3_150_000m;

    /// <summary>Descuento sobre el impuesto de un vehículo nuevo eléctrico (supuesto del diseño).</summary>
    public const decimal DescuentoNuevoElectrico = 0.09m;

    /// <summary>Departamentos con recargo de 0,2 %: Bogotá y Cundinamarca.</summary>
    public static readonly IReadOnlySet<string> DepartamentosConRecargo = new HashSet<string>(StringComparer.Ordinal) { "11", "25" };

    /// <summary>Departamentos que otorgan beneficio eco: Bogotá, Cundinamarca y Antioquia (diseño del HTML).</summary>
    public static readonly IReadOnlySet<string> DepartamentosConBeneficioEco = new HashSet<string>(StringComparer.Ordinal) { "11", "25", "05" };

    public static ResultadoProyeccion Proyectar(
        CatalogoProyeccion catalogo, IReadOnlyList<VehiculoProyeccion> vehiculos, SimulacionProyeccion simulacion, decimal cierreActual,
        IReadOnlyDictionary<string, decimal> actualPorEnergia)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(vehiculos);
        ArgumentNullException.ThrowIfNull(simulacion);
        ArgumentNullException.ThrowIfNull(actualPorEnergia);
        var definiciones = new List<(string Codigo, decimal Ipc)> { ("OPTIMISTA", catalogo.IpcOptimista), ("BASE", catalogo.IpcBase), ("CONSERVADOR", catalogo.IpcConservador) };
        if (simulacion.Ipc is { } ipcSimulado)
            definiciones.Add(("SIMULADO", ipcSimulado / 100m));
        var electricos = (int)Math.Round(simulacion.VehiculosNuevos * simulacion.PorcentajeElectricos / 100m, MidpointRounding.AwayFromZero);
        var combustion = simulacion.VehiculosNuevos - electricos;
        var nuevosElectricos = electricos * NuevoElectrico * (1m - DescuentoNuevoElectrico);
        var nuevosCombustion = combustion * NuevoCombustion;

        var escenarios = new List<EscenarioDto>();
        Dictionary<string, decimal> porEnergia = new(StringComparer.Ordinal);
        var ahorro = 0m;
        foreach (var (codigo, ipc) in definiciones)
        {
            var total = nuevosElectricos + nuevosCombustion;
            var energias = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var ahorroEscenario = 0m;
            foreach (var v in vehiculos)
            {
                var (conBeneficio, sinBeneficio) = Impuesto(catalogo, v, ipc);
                total += conBeneficio;
                ahorroEscenario += sinBeneficio - conBeneficio;
                var e = v.Energia ?? "SIN_DATO";
                energias[e] = energias.GetValueOrDefault(e) + conBeneficio;
            }

            if (electricos > 0)
                energias[AtributosVehiculo.Electrico] = energias.GetValueOrDefault(AtributosVehiculo.Electrico) + nuevosElectricos;
            if (combustion > 0)
                energias[AtributosVehiculo.Combustion] = energias.GetValueOrDefault(AtributosVehiculo.Combustion) + nuevosCombustion;
            escenarios.Add(new EscenarioDto(codigo, Nombre(ipc * 100m), Math.Round(ipc * 100m, 2), total, vehiculos.Count + simulacion.VehiculosNuevos,
                cierreActual > 0 ? Math.Round(100m * (total - cierreActual) / cierreActual, 1) : null));
            if (codigo == "BASE" || codigo == "SIMULADO")
            {
                porEnergia = energias;
                ahorro = ahorroEscenario;
            }
        }

        var claves = porEnergia.Keys.Concat(actualPorEnergia.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var acantilado = vehiculos
            .Where(v => v.Edad == AniosBeneficioEco && EsEco(v.Energia) && v.Departamento is { } d && DepartamentosConBeneficioEco.Contains(d))
            .Select(v => new AcantiladoEcoDto(v.Placa, v.Energia!, v.Edad!.Value)).ToList();
        return new ResultadoProyeccion(
            escenarios, [.. claves.Select(e => new EnergiaProyeccionDto(e, actualPorEnergia.GetValueOrDefault(e), porEnergia.GetValueOrDefault(e)))], acantilado, ahorro);
    }

    /// <summary>
    /// Tarifa por mil de un avalúo: el tramo inclusivo que lo contiene (entre tramos contiguos, el último con <c>desde</c> ≤ avalúo, así no
    /// hay hueco por decimales); + 2 por mil en 11 y 25; tope de 10 por mil para eléctricos. null si el catálogo no tiene tramos.
    /// </summary>
    public static decimal? Milaje(CatalogoProyeccion catalogo, decimal avaluo, string? departamento, string? energia)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        var tramo = catalogo.Tarifas.OrderBy(t => t.Desde).LastOrDefault(t => t.Desde <= avaluo) ?? catalogo.Tarifas.OrderBy(t => t.Desde).FirstOrDefault();
        if (tramo is null)
            return null;
        var milaje = tramo.Milaje + (departamento is { } d && DepartamentosConRecargo.Contains(d) ? RecargoMilaje : 0m);
        return energia == AtributosVehiculo.Electrico ? Math.Min(milaje, TopeElectricoMilaje) : milaje;
    }

    /// <summary>Tramos inclusivos válidos (C6): el primero desde 0, cada uno empieza justo después del anterior (sin huecos ni solapes) y solo el último abierto.</summary>
    public static bool TramosValidos(IReadOnlyList<(decimal Desde, decimal? Hasta)> tramos)
    {
        ArgumentNullException.ThrowIfNull(tramos);
        var orden = tramos.OrderBy(t => t.Desde).ToList();
        if (orden.Count == 0 || orden[0].Desde != 0m)
            return false;
        for (var i = 0; i < orden.Count; i++)
        {
            if (orden[i].Hasta is { } h && h < orden[i].Desde)
                return false;
            if (i == orden.Count - 1)
                break;
            if (orden[i].Hasta is not { } hasta || orden[i + 1].Desde <= hasta || orden[i + 1].Desde > hasta + 1m)
                return false;
        }

        return true;
    }

    /// <summary>Impuesto proyectado de un vehículo con y sin beneficio eco, redondeados a miles (C23).</summary>
    public static (decimal ConBeneficio, decimal SinBeneficio) Impuesto(CatalogoProyeccion catalogo, VehiculoProyeccion v, decimal ipc)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(v);
        var depreciacion = v.Edad is { } edad && edad <= 3 ? DepreciacionHasta3Anios : DepreciacionDesde4Anios;
        var proyectado = v.Avaluo * (1m - depreciacion) * (1m + ipc);
        if (Milaje(catalogo, proyectado, v.Departamento, v.Energia) is not { } milaje)
            return (0m, 0m);
        var pleno = proyectado * milaje / 1000m;
        var beneficio = TieneBeneficioEco(v)
            ? catalogo.Beneficios.FirstOrDefault(b => string.Equals(b.Codigo, v.Energia, StringComparison.Ordinal))?.Porcentaje ?? 0m
            : 0m;
        return (Miles(pleno * (1m - (beneficio / 100m))), Miles(pleno));
    }

    /// <summary>Beneficio eco: híbrido o eléctrico, en 11, 25 o 05, y que en el año proyectado no pase de 5 años de matrícula.</summary>
    private static bool TieneBeneficioEco(VehiculoProyeccion v) =>
        EsEco(v.Energia) && v.Departamento is { } d && DepartamentosConBeneficioEco.Contains(d) && v.Edad is { } edad && edad + 1 <= AniosBeneficioEco;

    private static bool EsEco(string? energia) => energia is AtributosVehiculo.Hibrido or AtributosVehiculo.Electrico;

    private static decimal Miles(decimal valor) => Math.Round(valor / 1000m, MidpointRounding.AwayFromZero) * 1000m;

    /// <summary>«IPC 3 %», «IPC 4,5 %» (coma decimal de es-CO sin depender de ICU).</summary>
    private static string Nombre(decimal ipcPorcentaje) =>
        "IPC " + Math.Round(ipcPorcentaje, 2).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + " %";
}
