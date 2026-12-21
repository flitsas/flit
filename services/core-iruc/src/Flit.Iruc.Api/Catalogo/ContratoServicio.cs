using System.Text.Json.Nodes;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Códigos de error de la consulta. Los comparten el contrato anunciado y la respuesta real (HU #15205), para que no se separen.
/// </summary>
public static class CodigosErrorConsulta
{
    public const string DatoRequerido = "dato_requerido";
    public const string PaseVencido = "pase_vencido";
    public const string NoHabilitado = "no_habilitado";
    public const string CupoAgotado = "cupo_agotado";
    public const string ProveedorNoResponde = "proveedor_no_responde";
}

/// <summary>
/// Contrato de un servicio tal como lo ve quien lo consume (HUs #15196 y #15197): la solicitud que debe enviar a FLIT, la
/// respuesta correcta y los errores fijos. Nunca lleva la URL, la credencial ni datos del proveedor: los valores son de
/// ejemplo (teórico) o están enmascarados (probado).
/// </summary>
public static class GeneradorContrato
{
    public const string RutaConsulta = "/api/v1/external/iruc/consultas/";
    public const string CampoDatoRespaldo = "dato";
    public const string TextoEjemplo = "texto";

    /// <summary>Contrato derivado del mapeo, sin llamar al proveedor. Puro: la misma entrada da el mismo resultado.</summary>
    public static string Teorico(string codigo, IReadOnlyList<ParametroServicio> parametros, IReadOnlyList<CampoMapeo> mapeo)
    {
        ArgumentNullException.ThrowIfNull(mapeo);
        var datos = new JsonObject();
        foreach (var c in mapeo)
            datos[c.CampoIruc.Trim()] = TextoEjemplo;
        return Construir(codigo, parametros, datos);
    }

    /// <summary>Arma el contrato con el contenido de <c>datos</c> de la respuesta correcta (de ejemplo o ya enmascarado).</summary>
    public static string Construir(string codigo, IReadOnlyList<ParametroServicio> parametros, JsonNode? datos)
    {
        ArgumentNullException.ThrowIfNull(parametros);
        var clave = parametros.FirstOrDefault(p => p.Origen == ParametroServicio.OrigenUsuario)?.Nombre.Trim() is { Length: > 0 } n ? n : CampoDatoRespaldo;
        var etiqueta = parametros.FirstOrDefault(p => p.Origen == ParametroServicio.OrigenUsuario)?.Etiqueta;
        var cod = (codigo ?? string.Empty).Trim().ToUpperInvariant();

        var contrato = new JsonObject
        {
            ["solicitud"] = new JsonObject
            {
                ["metodo"] = "POST",
                ["ruta"] = RutaConsulta + cod,
                ["cabeceras"] = new JsonObject
                {
                    ["Authorization"] = "Bearer <accessToken>",
                    ["Content-Type"] = "application/json",
                },
                ["cuerpo"] = new JsonObject { [clave] = string.IsNullOrWhiteSpace(etiqueta) ? "<dato a consultar>" : $"<{etiqueta.Trim()}>" },
            },
            ["respuestaCorrecta"] = new JsonObject
            {
                ["estado"] = 200,
                ["cuerpo"] = new JsonObject
                {
                    ["mensaje"] = "Consulta realizada.",
                    ["cupoRestante"] = 0,
                    ["datos"] = datos?.DeepClone() ?? new JsonObject(),
                },
            },
            ["errores"] = new JsonArray(
                Error(400, CodigosErrorConsulta.DatoRequerido, $"Falta el dato a consultar: envíe el campo «{clave}»."),
                Error(401, CodigosErrorConsulta.PaseVencido, "El token de acceso venció o no es válido. Solicite uno nuevo y reintente."),
                Error(404, CodigosErrorConsulta.NoHabilitado, "El servicio no está habilitado para su compañía."),
                Error(409, CodigosErrorConsulta.CupoAgotado, "El cupo de este servicio se agotó."),
                Error(502, CodigosErrorConsulta.ProveedorNoResponde, "El proveedor no respondió.", "No descuenta cupo ni se cobra.")),
        };
        return contrato.ToJsonString();
    }

    private static JsonObject Error(int estado, string codigo, string mensaje, string? nota = null)
    {
        var e = new JsonObject { ["estado"] = estado, ["codigo"] = codigo, ["mensaje"] = mensaje };
        if (nota is not null)
            e["nota"] = nota;
        return e;
    }
}

/// <summary>Contrato listo para responder: su contenido, de dónde sale y, si se probó, cuándo.</summary>
public sealed record ContratoVista(string Origen, DateTimeOffset? ProbadoEn, JsonNode? Contenido)
{
    public static ContratoVista De(ServicioCatalogo s)
    {
        ArgumentNullException.ThrowIfNull(s);
        // Servicios anteriores a la columna: se arma como teórico al leer.
        var json = s.Contrato ?? GeneradorContrato.Teorico(s.Codigo, s.Parametros, s.Mapeo);
        var origen = s.Contrato is null ? OrigenContrato.Teorico : s.ContratoOrigen ?? OrigenContrato.Teorico;
        return new ContratoVista(origen == OrigenContrato.Probado ? "probado" : "teorico",
            origen == OrigenContrato.Probado ? s.ContratoProbadoEn : null, ConTextosVigentes(s, JsonNode.Parse(json)));
    }

    // Los errores y la cabecera los redacta FLIT, no el proveedor: un contrato ya guardado se muestra con los textos actuales.
    private static JsonNode? ConTextosVigentes(ServicioCatalogo s, JsonNode? contenido)
    {
        if (s.Contrato is null || contenido is not JsonObject contrato)
            return contenido;
        var vigente = JsonNode.Parse(GeneradorContrato.Construir(s.Codigo, s.Parametros, null))!;
        contrato["errores"] = vigente["errores"]!.DeepClone();
        if (contrato["solicitud"]?["cabeceras"] is JsonObject cabeceras)
            cabeceras["Authorization"] = vigente["solicitud"]!["cabeceras"]!["Authorization"]!.DeepClone();
        return contrato;
    }
}
