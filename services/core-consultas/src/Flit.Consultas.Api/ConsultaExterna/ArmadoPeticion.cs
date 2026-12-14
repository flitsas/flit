using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>Tipo de autenticación del proveedor, tal como lo configura IRUC.</summary>
public enum TipoAutenticacionExterna
{
    Ninguna,
    ApiKey,
    Bearer,
    Basic,
    OAuth2,
}

/// <summary>Parámetro ya resuelto: el valor final que se envía al proveedor.</summary>
public sealed record ParametroEnvio(string Nombre, string Valor, bool EnUrl);

/// <summary>
/// Arma la petición al proveedor: parámetros en la URL o en el cuerpo JSON, y la credencial en el encabezado que corresponde al
/// tipo de autenticación. Función pura: no hace red, así se prueba sin proveedor. Lanza <see cref="ArgumentException"/> si la
/// combinación no sirve (por ejemplo, parámetros en el cuerpo con GET).
/// </summary>
public static class ArmadoPeticion
{
    public static HttpRequestMessage Construir(Uri urlBase, string metodo, IReadOnlyList<ParametroEnvio> parametros, TipoAutenticacionExterna tipo, string? credencial)
    {
        ArgumentNullException.ThrowIfNull(urlBase);
        ArgumentNullException.ThrowIfNull(parametros);
        var verbo = metodo.Trim().ToUpperInvariant() switch
        {
            "GET" => HttpMethod.Get,
            "POST" => HttpMethod.Post,
            _ => throw new ArgumentException("El método debe ser GET o POST.", nameof(metodo)),
        };

        var enCuerpo = parametros.Where(p => !p.EnUrl).ToList();
        if (enCuerpo.Count > 0 && verbo == HttpMethod.Get)
            throw new ArgumentException("Los parámetros en el cuerpo requieren método POST.", nameof(parametros));

        var url = new UriBuilder(urlBase);
        var consulta = string.Join("&", parametros.Where(p => p.EnUrl).Select(p => $"{Uri.EscapeDataString(p.Nombre)}={Uri.EscapeDataString(p.Valor)}"));
        if (consulta.Length > 0)
            url.Query = string.IsNullOrEmpty(url.Query) ? consulta : url.Query.TrimStart('?') + "&" + consulta;

        var peticion = new HttpRequestMessage(verbo, url.Uri);
        peticion.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (enCuerpo.Count > 0)
        {
            var cuerpo = enCuerpo.ToDictionary(p => p.Nombre, p => p.Valor);
            peticion.Content = new StringContent(JsonSerializer.Serialize(cuerpo), Encoding.UTF8, "application/json");
        }

        Autenticar(peticion, tipo, credencial);
        return peticion;
    }

    private static void Autenticar(HttpRequestMessage peticion, TipoAutenticacionExterna tipo, string? credencial)
    {
        if (tipo == TipoAutenticacionExterna.Ninguna)
            return;
        if (string.IsNullOrEmpty(credencial))
            throw new ArgumentException("Falta la credencial para este tipo de autenticación.", nameof(credencial));

        switch (tipo)
        {
            case TipoAutenticacionExterna.ApiKey:
                peticion.Headers.TryAddWithoutValidation("X-API-Key", credencial);
                break;
            case TipoAutenticacionExterna.Bearer:
            case TipoAutenticacionExterna.OAuth2:
                peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credencial);
                break;
            case TipoAutenticacionExterna.Basic:
                if (!credencial.Contains(':', StringComparison.Ordinal))
                    throw new ArgumentException("Para autenticación Basic la credencial debe tener la forma usuario:clave.", nameof(credencial));
                peticion.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credencial)));
                break;
        }
    }
}
