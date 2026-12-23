using System.Text.Json;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;

namespace Flit.Flotas.Api.Modulos.Verificacion;

/// <summary>
/// Regla unificada de verificación contra el RUNT (sesión única — §1.3, §2.2):
/// actualiza fechas SOAT/RTM, marca/línea, valida propiedad contra NITs configurados de la compañía
/// (clasificando Activo propio vs. otro_propietario) y guarda la ficha técnica RUNT en auditoría jsonb.
/// </summary>
internal static class ServicioVerificacion
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static async Task<(List<object> Resultados, int Ok, int SinDatos, int Errores, int Actualizados)> VerificarAsync(
        IFuenteRunt runt,
        IReadOnlyList<string> placas,
        IReadOnlyDictionary<string, Vehiculo> vehiculos,
        DateTimeOffset ahora,
        CancellationToken ct,
        HashSet<string>? nitsEmpresa = null,
        FlotasDb? db = null,
        Guid? tenantId = null,
        Guid? actorId = null)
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
                    if (r.SoatVence is not null) v.SoatVence = r.SoatVence;
                    if (r.RtmVence is not null) v.RtmVence = r.RtmVence;
                    if (r.Tecnicos is { } tec)
                    {
                        if (!string.IsNullOrWhiteSpace(tec.Marca) && tec.Marca.Length <= 40) v.Marca = tec.Marca;
                        if (!string.IsNullOrWhiteSpace(tec.Linea) && tec.Linea.Length <= 60) v.Linea = tec.Linea;
                        if (db is not null && tenantId is { } tid)
                        {
                            db.Auditoria.Add(new AuditoriaFlota
                            {
                                TenantId = tid,
                                UsuarioId = actorId ?? Guid.Empty,
                                Accion = "flota.vehiculo.runt_tecnicos",
                                Detalle = JsonSerializer.Serialize(new { placa, tecnicos = tec }, JsonOpts),
                                Fecha = ahora,
                            });
                        }
                    }

                    var resultadoPropiedad = ResultadosVerificacion.Ok;
                    if (nitsEmpresa is { Count: > 0 } && r.NitsPropietarios is { Count: > 0 })
                    {
                        var coincideNit = r.NitsPropietarios.Any(nit =>
                            nitsEmpresa.Contains(nit) || (nit.Length > 9 && nitsEmpresa.Contains(nit[..^1])));
                        if (!coincideNit)
                            resultadoPropiedad = "otro_propietario";
                    }

                    v.DocumentosOrigen = "plataforma";
                    v.DocumentosResultado = resultadoPropiedad;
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

            resultados.Add(new { placa, resultado = v.DocumentosResultado ?? r.Resultado, soatVence = r.SoatVence, rtmVence = r.RtmVence });
        }

        return (resultados, ok, sinDatos, errores, actualizados);
    }
}
