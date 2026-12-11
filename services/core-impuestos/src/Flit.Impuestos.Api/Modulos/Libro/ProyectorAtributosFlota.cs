using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Flota;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>
/// Proyecta en <see cref="PlacaCompania"/> los atributos de flota (HU #14959 E4): del resultado del portal (<c>vehicle.*</c>,
/// <c>department.code</c>, avalúo de la vigencia más reciente y <c>sin_obligacion: cancelado_o_trasladado</c>) y del RUNT
/// (<c>informacionGeneral</c>: clase, modelo, fecha de matrícula, combustible y servicio). El RUNT solo se proyecta con la bandera
/// <see cref="Ejecucion.OpcionesEjecucion.ProyectarAtributosRunt"/> (G-12: apagada por defecto, encendida solo en DEV). Un dato
/// ausente conserva el anterior; nunca se escribe 0. Sin I/O: el llamador guarda.
/// </summary>
/// <example>
/// <code>
/// ProyectorAtributosFlota.DesdeResultado(placa, resultado, ahora);
/// ProyectorAtributosFlota.DesdeRunt(placa, consulta.CuerpoCompleto, ahora, opciones.ProyectarAtributosRunt);
/// </code>
/// </example>
public static class ProyectorAtributosFlota
{
    public const string MotivoTraslado = "cancelado_o_trasladado";

    public static void DesdeResultado(PlacaCompania placa, ResultadoLeido resultado, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(placa);
        ArgumentNullException.ThrowIfNull(resultado);
        if (resultado.Vehiculo is { } v)
        {
            placa.Energia = AtributosVehiculo.Energia(v.Combustible) ?? placa.Energia;
            placa.Servicio = AtributosVehiculo.Servicio(v.Servicio) ?? placa.Servicio;
            placa.Clase = Recortar(v.Clase, 40) ?? placa.Clase;
            placa.ModeloAnio = AtributosVehiculo.AnioModelo(v.Modelo) ?? placa.ModeloAnio;
        }

        if (resultado.Vehiculo?.Avaluo is > 0 and var avaluo)
        {
            placa.AvaluoUltimo = avaluo;
            placa.AvaluoFuente = "PORTAL";
        }
        else if (resultado.Periodos.Where(p => p.Avaluo is > 0).OrderByDescending(p => p.Periodo, StringComparer.Ordinal).FirstOrDefault() is { } vigencia)
        {
            placa.AvaluoUltimo = vigencia.Avaluo;
            placa.AvaluoFuente = "VIGENCIA";
        }

        placa.DepartamentoMatricula = Recortar(resultado.DepartamentoCodigo, 2) ?? placa.DepartamentoMatricula;
        if (string.Equals(resultado.ResultadoStatus, "sin_obligacion", StringComparison.Ordinal)
            && string.Equals(resultado.StatusMotivo, MotivoTraslado, StringComparison.Ordinal))
            placa.Activa = false;
        placa.AtributosActualizadosEn = ahora;
    }

    /// <summary>Proyecta <c>informacionGeneral</c> del cuerpo del RUNT; false (sin cambios) si la bandera está apagada o no hay cuerpo.</summary>
    public static bool DesdeRunt(PlacaCompania placa, string? cuerpo, DateTimeOffset ahora, bool habilitado)
    {
        ArgumentNullException.ThrowIfNull(placa);
        if (!habilitado || string.IsNullOrWhiteSpace(cuerpo))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            if (!doc.RootElement.TryGetProperty("informacionGeneral", out var info) || info.ValueKind != JsonValueKind.Object)
                return false;
            var combustible = Texto(info, "tipoCombustible");
            placa.CombustibleRunt = Recortar(combustible, 40) ?? placa.CombustibleRunt;
            // El portal distingue híbrido; el RUNT manda solo si el portal no trajo energía.
            placa.Energia ??= AtributosVehiculo.Energia(combustible);
            placa.Clase = Recortar(Texto(info, "claseVehiculo"), 40) ?? placa.Clase;
            placa.ModeloAnio = AtributosVehiculo.AnioModelo(Texto(info, "modelo")) ?? placa.ModeloAnio;
            placa.FechaMatricula = AtributosVehiculo.Fecha(Texto(info, "fechaMatricula")) ?? placa.FechaMatricula;
            placa.Servicio = AtributosVehiculo.Servicio(Texto(info, "tipoServicio")) ?? placa.Servicio;
            placa.AtributosActualizadosEn = ahora;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? Texto(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

    private static string? Recortar(string? valor, int largo) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Length <= largo ? valor : valor[..largo];
}
