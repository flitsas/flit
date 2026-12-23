using System.Globalization;
using System.Text.Json;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Tiempo;

namespace Flit.Comparendos.Api.Modulos.Camaras;

/// <summary>DP 2.0 (S3.5): convierte el archivo público (<c>sast.json</c>) en las filas que se guardan.</summary>
internal static class LectorRegistro
{
    /// <exception cref="FormatException">El archivo no tiene la forma de siempre.</exception>
    /// <exception cref="JsonException">No es JSON.</exception>
    public static (DateTimeOffset Corte, IReadOnlyList<CamaraAutorizada> Camaras) Leer(byte[] archivo, DateTimeOffset ahora)
    {
        using var doc = JsonDocument.Parse(archivo);
        var raiz = doc.RootElement;
        if (raiz.ValueKind != JsonValueKind.Object || !raiz.TryGetProperty("results", out var solicitudes) || solicitudes.ValueKind != JsonValueKind.Array)
            throw new FormatException("El archivo no trae la lista de solicitudes.");
        // Sin fecha declarada vale la de la descarga.
        var corte = raiz.TryGetProperty("timestamp", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetDouble(out var segundos) && segundos > 0 && segundos < ahora.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds((long)segundos)
            : ahora;
        var camaras = solicitudes.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object).SelectMany(s => Ubicaciones(s, ColombiaTime.DayOf(corte))).ToList();
        if (camaras.Count == 0)
            throw new FormatException("El archivo no trae ubicaciones.");
        if (camaras.DistinctBy(c => c.Id).Count() != camaras.Count)
            throw new FormatException("El archivo repite ubicaciones.");
        return (corte, camaras);
    }

    private static IEnumerable<CamaraAutorizada> Ubicaciones(JsonElement s, DateOnly corte)
    {
        if (!s.TryGetProperty("ubicaciones", out var lista) || lista.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var u in lista.EnumerateArray())
        {
            if (u.ValueKind != JsonValueKind.Object || !u.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var numero))
                continue;
            yield return new CamaraAutorizada
            {
                Id = numero,
                Solicitud = Texto(s, "codigo_solicitud", 60) ?? string.Empty,
                Departamento = Texto(s, "departamento", 100) ?? string.Empty,
                Municipio = Texto(s, "municipio", 100) ?? string.Empty,
                Jurisdiccion = Texto(s, "jurisdiccion", 60) ?? string.Empty,
                Solicitante = Texto(s, "tercero_solicitante", 300) ?? string.Empty,
                Aprobada = Fecha(s, "fecha_aprobacion"),
                CodigoUnico = Texto(u, "codigo_unico", 60),
                Direccion = Texto(u, "direccion", 500) ?? string.Empty,
                Codigo = Texto(u, "codigo", 60),
                Tecnologia = Texto(u, "tipo_tecnologia", 100),
                EstadoOperacion = Texto(u, "estado_operacion", 100) ?? string.Empty,
                Infracciones = Infracciones(u),
                Inicio = Fecha(u, "ops_fecha_inicio_operacion"),
                Vence = Fecha(u, "ops_fecha_vencimiento"),
                Prorroga = Fecha(u, "fecha_finalizacion_prorroga") ?? FinDeLaRenovacion(u, corte),
                VelocidadMaxima = Texto(u, "velocidad_maxima_permitida", 20),
            };
        }
    }

    /// <summary>
    /// Quien pidió renovar antes de vencer siguió cubierto hasta que le contestaron, aunque el registro no lo anote como prórroga. Sin respuesta,
    /// hasta la fecha del archivo. Pedirlo después de vencer no cubre nada.
    /// </summary>
    private static DateOnly? FinDeLaRenovacion(JsonElement u, DateOnly corte) =>
        Fecha(u, "fecha_radicacion_renovacion") is not { } pedida || pedida > Fecha(u, "ops_fecha_vencimiento") ? null : Fecha(u, "fecha_aprobacion_final") ?? corte;

    /// <summary>Vacío = no restringe. Si algo de la lista no se entiende, tampoco: no se puede decir que una infracción no esté.</summary>
    private static List<string> Infracciones(JsonElement u)
    {
        if (!u.TryGetProperty("lista_infracciones", out var lista) || lista.ValueKind != JsonValueKind.Array)
            return [];
        var codigos = lista.EnumerateArray().Select(x => ReglasCamaras.Codigos(x.ValueKind == JsonValueKind.String ? x.GetString() : null)).ToList();
        return codigos.Any(c => c.Count == 0) ? [] : [.. codigos.SelectMany(c => c).Distinct()];
    }

    /// <summary>La fuente escribe «None» cuando no hay dato.</summary>
    private static string? Texto(JsonElement x, string campo, int largo)
    {
        var valor = !x.TryGetProperty(campo, out var v) ? null : v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null;
        return valor is null or "" or "None" ? null : valor.Length > largo ? valor[..largo] : valor;
    }

    /// <summary>«10/12/2018» o «10/12/2018 - 18:41».</summary>
    private static DateOnly? Fecha(JsonElement x, string campo) =>
        Texto(x, campo, 10) is { } texto && DateOnly.TryParseExact(texto, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia) ? dia : null;
}
