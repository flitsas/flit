using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Flota;

namespace Flit.Flotas.Api.Modulos.Verificacion;

/// <summary>
/// Regla de la verificación contra el RUNT, compartida por el endpoint manual y la corrida nocturna (F5): con resultado <c>ok</c> actualiza las fechas
/// (sin borrar la que el RUNT no trae) y marca el origen <c>plataforma</c>; con <c>sin_datos</c> solo deja el resultado; ante un error no toca nada.
/// No guarda: quien llama lo hace con su contexto (la empresa ya viene en el filtro del contexto de los vehículos).
/// </summary>
internal static class ServicioVerificacion
{
    public static async Task<(List<object> Resultados, int Ok, int SinDatos, int Errores, int Actualizados)> VerificarAsync(
        IFuenteRunt runt, IReadOnlyList<string> placas, IReadOnlyDictionary<string, Vehiculo> vehiculos, DateTimeOffset ahora, CancellationToken ct)
    {
        var resultados = new List<object>();
        int ok = 0, sinDatos = 0, errores = 0, actualizados = 0;
        foreach (var placa in placas)
        {
            if (!vehiculos.TryGetValue(placa, out var v))
            {
                resultados.Add(new { placa, resultado = "fuera_de_flota" });
                continue;
            }

            var r = await runt.ConsultarAsync(placa, ct).ConfigureAwait(false);
            switch (r.Resultado)
            {
                case ResultadosVerificacion.Ok:
                    ok++;
                    if (r.SoatVence is not null)
                        v.SoatVence = r.SoatVence;
                    if (r.RtmVence is not null)
                        v.RtmVence = r.RtmVence;
                    v.DocumentosOrigen = "plataforma";
                    v.DocumentosResultado = ResultadosVerificacion.Ok;
                    v.DocumentosAt = ahora;
                    actualizados++;
                    break;
                case ResultadosVerificacion.SinDatos:
                    sinDatos++;
                    v.DocumentosResultado = ResultadosVerificacion.SinDatos;
                    v.DocumentosAt = ahora;
                    break;
                default:
                    errores++;
                    break;
            }

            resultados.Add(new { placa, resultado = r.Resultado, soatVence = r.SoatVence, rtmVence = r.RtmVence });
        }

        return (resultados, ok, sinDatos, errores, actualizados);
    }
}
