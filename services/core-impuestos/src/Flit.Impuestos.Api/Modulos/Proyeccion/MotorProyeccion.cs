using System.Globalization;

namespace Flit.Impuestos.Api.Modulos.Proyeccion;

public sealed record TarifaProyeccion(decimal Desde, decimal? Hasta, decimal Milaje)
{
    public bool Contiene(decimal avaluo) => avaluo >= Desde && (Hasta is null || avaluo < Hasta);

    public string Rango => Hasta is { } h
        ? string.Create(CultureInfo.InvariantCulture, $"{Desde:0}-{h:0}")
        : string.Create(CultureInfo.InvariantCulture, $"{Desde:0}+");
}

public sealed record BeneficioProyeccion(string Codigo, decimal Porcentaje);

public sealed record CatalogoProyeccion(
    IReadOnlyList<TarifaProyeccion> Tarifas, IReadOnlyList<BeneficioProyeccion> Beneficios, decimal IpcOptimista, decimal IpcBase, decimal IpcConservador,
    decimal Depreciacion);

public sealed record VehiculoProyeccion(string Placa, decimal Avaluo, string? Energia);

public sealed record EscenarioDto(string Escenario, decimal Total, int Placas);

public sealed record AcantiladoDto(string Placa, decimal AvaluoProyectado, string RangoAnterior, string RangoNuevo);

public sealed record ProyeccionAnualDto(int Anio, string Rotulo, IReadOnlyList<EscenarioDto> Escenarios, IReadOnlyList<AcantiladoDto> VehiculosAcantilado);

/// <summary>
/// Proyección del impuesto del año siguiente (HU #14959 G2; plan D.4 vista 5): por vehículo, avalúo proyectado = avalúo × (1 −
/// depreciación) × (1 + IPC del escenario); impuesto = avalúo proyectado × tarifa por mil del rango × (1 − beneficio de su energía).
/// Escenarios OPTIMISTA, BASE y CONSERVADOR; sin descuento por pronto pago (D3=c). Marca el efecto acantilado cuando el avalúo
/// proyectado (escenario base) cae en otro rango de tarifa que el actual. Es una estimación, nunca una liquidación.
/// </summary>
/// <example>
/// <code>
/// var r = MotorProyeccion.Proyectar(catalogo, [new VehiculoProyeccion("ABC123", 49_000_000m, "COMBUSTION")]);
/// </code>
/// </example>
public static class MotorProyeccion
{
    public const string Rotulo = "Estimación, no es una liquidación";

    public static (IReadOnlyList<EscenarioDto> Escenarios, IReadOnlyList<AcantiladoDto> VehiculosAcantilado) Proyectar(
        CatalogoProyeccion catalogo, IReadOnlyList<VehiculoProyeccion> vehiculos)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(vehiculos);
        var escenarios = new[] { ("OPTIMISTA", catalogo.IpcOptimista), ("BASE", catalogo.IpcBase), ("CONSERVADOR", catalogo.IpcConservador) }
            .Select(e => new EscenarioDto(e.Item1, Math.Round(vehiculos.Sum(v => Impuesto(catalogo, v, e.Item2)), 0), vehiculos.Count))
            .ToList();
        var acantilado = new List<AcantiladoDto>();
        foreach (var v in vehiculos)
        {
            var proyectado = Proyectado(catalogo, v.Avaluo, catalogo.IpcBase);
            if (Tarifa(catalogo, v.Avaluo) is { } antes && Tarifa(catalogo, proyectado) is { } despues && antes != despues)
                acantilado.Add(new AcantiladoDto(v.Placa, Math.Round(proyectado, 0), antes.Rango, despues.Rango));
        }

        return (escenarios, acantilado);
    }

    private static decimal Proyectado(CatalogoProyeccion c, decimal avaluo, decimal ipc) => avaluo * (1m - c.Depreciacion) * (1m + ipc);

    private static TarifaProyeccion? Tarifa(CatalogoProyeccion c, decimal avaluo) => c.Tarifas.FirstOrDefault(t => t.Contiene(avaluo));

    private static decimal Impuesto(CatalogoProyeccion c, VehiculoProyeccion v, decimal ipc)
    {
        var proyectado = Proyectado(c, v.Avaluo, ipc);
        var tarifa = Tarifa(c, proyectado);
        if (tarifa is null)
            return 0m;
        var beneficio = c.Beneficios.FirstOrDefault(b => string.Equals(b.Codigo, v.Energia, StringComparison.Ordinal))?.Porcentaje ?? 0m;
        return proyectado * tarifa.Milaje / 1000m * (1m - (beneficio / 100m));
    }
}
