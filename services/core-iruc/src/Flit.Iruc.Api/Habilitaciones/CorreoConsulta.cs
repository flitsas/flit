using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Qué datos puede llevar el correo de una consulta: todas las compañías (solo si lo programó o envía un Super Admin sin elegir
/// una) o exactamente una. Nunca se deduce de la consulta guardada, que no sabe quién es su dueño.
/// <see cref="VeDinero"/>: si quien envía ve valores en dinero. En el envío programado sale de <see cref="ProgramacionConsulta.IncluyeDinero"/>, fijado al guardar; nulo cuenta como falso.
/// </summary>
public sealed record AlcanceEnvio(bool Global, Guid? Empresa, bool? VeDinero = null)
{
    /// <summary>El alcance de quien está guardando o enviando, con la misma regla de la consulta personalizada.</summary>
    public static AlcanceEnvio De(Alcance quien, FiltrosConsulta filtros)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(filtros);
        if (!quien.EsSuperAdmin)
            return new AlcanceEnvio(false, quien.TenantId ?? throw new InvalidOperationException("El usuario no tiene compañía."), quien.VeDinero);
        return filtros.TenantId is { } t && t != Guid.Empty ? new AlcanceEnvio(false, t, true) : new AlcanceEnvio(true, null, true);
    }

    public static AlcanceEnvio De(ProgramacionConsulta p)
    {
        ArgumentNullException.ThrowIfNull(p);
        // Fail-closed: solo lleva valores en dinero si quien la programó los veía al guardarla (las filas anteriores, no).
        return new AlcanceEnvio(p.AlcanceGlobal, p.AlcanceTenantId, p.IncluyeDinero);
    }

    /// <summary>
    /// La compañía que se consulta (nula = todas). Un alcance de una compañía ignora lo que diga hoy la consulta guardada; uno
    /// global sí puede estrecharse si la consulta ahora elige una. Sin compañía y sin ser global no se consulta nada.
    /// </summary>
    public Guid? Resolver(FiltrosConsulta filtros)
    {
        ArgumentNullException.ThrowIfNull(filtros);
        if (Global)
            return filtros.TenantId is { } t && t != Guid.Empty ? t : null;
        return Empresa is { } e && e != Guid.Empty ? e : throw new InvalidOperationException("El envío no tiene compañía.");
    }

    /// <summary>
    /// Si el envío es de un Super Admin y por eso puede llevar «Compañía»: es global, la consulta guardada eligió esa compañía
    /// (solo él puede guardarla) o la compañía no es la del dueño de la consulta. Un cliente no cumple ninguna.
    /// </summary>
    public bool EsDeSuperAdmin(Guid companiaDelDueno, FiltrosConsulta filtros)
    {
        ArgumentNullException.ThrowIfNull(filtros);
        return Global || filtros.TenantId == Empresa || Empresa != companiaDelDueno;
    }
}

/// <summary>Variables del correo de una consulta: <c>{{tabla}}</c> (solo en el cuerpo), <c>{{consulta}}</c>, <c>{{fecha}}</c>, <c>{{total}}</c>.</summary>
public static partial class VariablesConsulta
{
    public const string Tabla = "tabla";

    private static readonly string[] Conocidas = [Tabla, "consulta", "fecha", "total"];

    [GeneratedRegex(@"\{\{\s*([^{}]*?)\s*\}\}")]
    internal static partial Regex Marca();

    public static IReadOnlyList<string> Desconocidas(string? texto) =>
        [.. Marca().Matches(texto ?? string.Empty).Select(m => m.Groups[1].Value).Where(v => !Conocidas.Contains(v)).Distinct()];

    public static bool UsaTabla(string? texto) => Marca().Matches(texto ?? string.Empty).Any(m => m.Groups[1].Value == Tabla);
}

/// <summary>El «Texto sugerido»: fijo, por reglas, sin IA.</summary>
public static class TextoSugerido
{
    public const string Asunto = "Reporte IRUC: {{consulta}}";
    public const string Cuerpo =
        "Hola,\n\nEste es el resultado de la consulta «{{consulta}}» con corte al {{fecha}} (filas: {{total}}).\n\n{{tabla}}\n\nSaludos.";
}

public sealed record CorreoDeConsulta(string Asunto, string Html, int Total, int Incluidas);

/// <summary>
/// Arma el correo de una consulta guardada (HUs #15172 a #15174): la corre con el alcance dado y pone en el cuerpo una tabla con
/// solo los campos marcados, hasta <see cref="ProgramacionConsulta.TopeFilas"/> filas. Todo valor va codificado para HTML.
/// </summary>
public sealed class ArmadorCorreoConsulta(IConsumosRepositorio consumos, TimeProvider reloj, EmailAssetsConfig? assets = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, string> Encabezados = new(StringComparer.Ordinal)
    {
        [CamposConsulta.Fecha] = "Fecha",
        [CamposConsulta.Servicio] = "Servicio",
        [CamposConsulta.Resultado] = "Resultado",
        [CamposConsulta.QuienConsulto] = "Quién consultó",
        [CamposConsulta.Placa] = "Placa",
        [CamposConsulta.Compania] = "Compañía",
        [CamposConsulta.ValorCobrado] = "Valor cobrado",
        [CamposConsulta.Desde] = "Desde",
        [CamposConsulta.Motivo] = "Motivo",
        [CamposConsulta.Ciclo] = "Ciclo",
        [CamposConsulta.Duracion] = "Duración",
        [CamposConsulta.Proveedor] = "Proveedor",
        [CamposConsulta.CostoProveedor] = "Costo del proveedor",
        [CamposConsulta.Margen] = "Margen",
    };

    public async Task<CorreoDeConsulta> ArmarAsync(
        ConsultaGuardada consulta, AlcanceEnvio alcance, string asunto, string? cuerpo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(consulta);
        ArgumentNullException.ThrowIfNull(alcance);
        ArgumentNullException.ThrowIfNull(asunto);
        var filtros = JsonSerializer.Deserialize<FiltrosConsulta>(consulta.Filtros, Json) ?? new FiltrosConsulta();
        var (campos, errorCampos) = ReglasConsulta.Campos(JsonSerializer.Deserialize<List<string>>(consulta.Columnas, Json));
        var ahora = reloj.GetUtcNow();
        var esSuper = alcance.EsDeSuperAdmin(consulta.TenantId, filtros);
        var veDinero = alcance.VeDinero ?? false;
        var (criterio, _, _, _, error) = ReglasConsulta.Criterio(filtros, ahora, veDinero, esSuper);
        if (criterio is null || errorCampos is not null)
            throw new InvalidOperationException(error ?? errorCampos);
        campos = CamposConsulta.Visibles(campos, esSuper, veDinero);

        var (total, filas) = await consumos
            .BuscarAsync(alcance.Resolver(filtros), criterio, 0, ProgramacionConsulta.TopeFilas, ct).ConfigureAwait(false);

        // Suma de TODO el filtro (no solo las filas del correo), solo si el correo lleva la columna de dinero.
        decimal? totalCobrado = campos.Contains(CamposConsulta.ValorCobrado)
            ? await consumos.TotalCobradoAsync(alcance.Resolver(filtros), criterio, ct).ConfigureAwait(false)
            : null;

        var valores = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["consulta"] = consulta.Nombre,
            ["fecha"] = Fecha(ahora),
            ["total"] = total.ToString(CultureInfo.InvariantCulture),
        };
        var asuntoFinal = VariablesConsulta.Marca()
            .Replace(asunto, m => valores.GetValueOrDefault(m.Groups[1].Value, string.Empty))
            .Replace('\r', ' ').Replace('\n', ' ').Trim();
        var html = FlitEmailLayout.Documento(
            assets?.BaseUrl,
            FlitEmailLayout.Titulo(consulta.Nombre, antetituloHtml: "IRUC · Servicio de consultas"),
            Cuerpo(cuerpo, valores, Tabla(campos, filas, total, totalCobrado)) + FlitEmailLayout.Parrafo(
                "Este correo lo envía IRUC, el servicio de consultas de FLIT, porque un usuario pidió este envío. " +
                "Si no esperabas este mensaje, escribe a soporte.",
                centrado: false, margen: "16px 0 0"),
            FlitEmailLayout.PieFlit(assets?.BaseUrl, FlitEmailLayout.SoporteEstandarHtml, politicaPrivacidad: true),
            asuntoFinal);
        return new CorreoDeConsulta(asuntoFinal, html, total, filas.Count);
    }

    /// <summary>El mensaje es texto plano: se codifica por tramos y la tabla entra en la primera marca o, sin marca, al final.</summary>
    private static string Cuerpo(string? texto, Dictionary<string, string> valores, string tabla)
    {
        var html = new StringBuilder();
        var puesta = false;
        // Split con grupo de captura: en las posiciones impares queda el nombre de cada variable.
        var partes = VariablesConsulta.Marca().Split(texto ?? string.Empty);
        for (var i = 0; i < partes.Length; i++)
        {
            if (i % 2 == 0)
            {
                html.Append(FlitEmailLayout.Enc(partes[i]).Replace("&#13;", string.Empty, StringComparison.Ordinal)
                    .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("&#10;", "<br/>", StringComparison.Ordinal)
                    .Replace("\n", "<br/>", StringComparison.Ordinal));
            }
            else if (partes[i] == VariablesConsulta.Tabla)
            {
                if (!puesta)
                    html.Append(tabla);
                puesta = true;
            }
            else
            {
                html.Append(FlitEmailLayout.Enc(valores.GetValueOrDefault(partes[i], string.Empty)));
            }
        }

        if (!puesta)
            html.Append(tabla);
        return html.ToString();
    }

    private static string Tabla(IReadOnlyList<string> campos, IReadOnlyList<FilaConsultaPersonalizada> filas, int total, decimal? totalCobrado)
    {
        if (filas.Count == 0)
            return FlitEmailLayout.Parrafo("La consulta no tiene filas.", centrado: false);

        var t = new StringBuilder("<table width=\"100%\" cellpadding=\"4\" cellspacing=\"0\" border=\"0\" style=\"margin:12px 0;font-size:12px;text-align:left\"><tr>");
        foreach (var campo in campos)
            t.Append("<th style=\"border-bottom:2px solid #162744;text-align:left\">").Append(FlitEmailLayout.Enc(Encabezados[campo])).Append("</th>");
        t.Append("</tr>");
        foreach (var fila in filas)
        {
            t.Append("<tr>");
            foreach (var campo in campos)
                t.Append("<td style=\"border-bottom:1px solid #e5e7eb\">").Append(FlitEmailLayout.Enc(Valor(fila, campo))).Append("</td>");
            t.Append("</tr>");
        }

        t.Append("</table>");
        if (totalCobrado is { } cobrado)
            t.Append(FlitEmailLayout.Parrafo(FlitEmailLayout.Enc($"Total cobrado: {Dinero(cobrado)}"), centrado: false));
        if (total > filas.Count)
        {
            t.Append(FlitEmailLayout.Parrafo(
                FlitEmailLayout.Enc($"Se muestran {filas.Count} de {total} filas. Entra a FLIT para ver el resto en Excel."), centrado: false));
        }

        return t.ToString();
    }

    private static string Valor(FilaConsultaPersonalizada f, string campo) => campo switch
    {
        CamposConsulta.Fecha => Fecha(f.OcurridoEn),
        CamposConsulta.Servicio => f.ServicioNombre,
        CamposConsulta.Resultado => f.Resultado.ToString(),
        CamposConsulta.QuienConsulto => f.NombreUsuario.Length > 0 ? f.NombreUsuario : f.Compania,
        CamposConsulta.Placa => f.Placa ?? string.Empty,
        CamposConsulta.ValorCobrado => Dinero(f.ValorCobrado),
        CamposConsulta.Desde => f.Desde,
        CamposConsulta.Motivo => f.Motivo ?? string.Empty,
        CamposConsulta.Ciclo => f.Ciclo.ToString(CultureInfo.InvariantCulture),
        CamposConsulta.Duracion => f.DuracionMs is { } ms ? ms.ToString(CultureInfo.InvariantCulture) + " ms" : string.Empty,
        CamposConsulta.Proveedor => f.Proveedor,
        CamposConsulta.CostoProveedor => Dinero(f.CostoProveedor),
        CamposConsulta.Margen => Dinero(f.Margen),
        _ => f.Compania,
    };

    private static string Dinero(decimal valor) => "$ " + valor.ToString("#,##0.##", CultureInfo.InvariantCulture).Replace(',', '\u0001').Replace('.', ',').Replace('\u0001', '.');

    private static string Fecha(DateTimeOffset instante) =>
        instante.ToOffset(ReglasConsulta.ZonaColombia).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}
