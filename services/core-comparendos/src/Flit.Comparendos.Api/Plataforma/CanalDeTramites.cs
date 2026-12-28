using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Grpc.Core;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Comparendos.Api.Plataforma;

/// <summary>
/// HU #13882: el canal de correo de una empresa es el «Enrutamiento de notificaciones» que eligió en Trámites, no uno
/// propio de Comparendos. «API Renting cliente» = la API de correo de la empresa; «Colas FLIT» (o sin política) = el correo de
/// FLIT. Los textos y el membrete de Renting son solo de Renting: otra empresa con su propia API sale con los de FLIT. La lista de
/// Identidad se guarda 5 minutos: un cambio en Trámites se nota en ese plazo.
/// </summary>
public sealed partial class CanalDeTramites(IEmpresasPlataforma plataforma, IMemoryCache cache, ILogger<CanalDeTramites> logger)
{
    public const string ClaveCache = "canales-tramites";

    /// <summary>El NIT de Renting Colombia, sin dígito de verificación.</summary>
    public const string NitRenting = "811011779";

    /// <summary>
    /// El canal de la empresa y su juego de plantillas. Null si no se puede saber (sin Identidad, Identidad no responde o no informa el
    /// canal): entonces se conserva lo último conocido, para no frenar la operación por una caída de Identidad. Con el juego vacío pasa lo
    /// mismo: falta el NIT para decidirlo y se conserva el guardado.
    /// </summary>
    public async Task<(CanalCorreo Canal, ConjuntoPlantillas? Conjunto)?> DeAsync(Guid tenantId, CancellationToken ct)
    {
        if (!cache.TryGetValue(ClaveCache, out IReadOnlyList<EmpresaPlataforma>? empresas))
        {
            try
            {
                empresas = await plataforma.ListarAsync(ct).ConfigureAwait(false);
            }
            catch (RpcException ex)
            {
                LogNoSePudo(logger, ex.StatusCode);
                empresas = null;
            }

            // Un fallo se recuerda poco tiempo, para volver a preguntar pronto.
            cache.Set(ClaveCache, empresas, empresas is null ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(5));
        }

        if (empresas is null)
            return null;
        // Una empresa que Identidad no lista no tiene el producto encendido; si llegara a enviar algo, va por FLIT.
        if (empresas.FirstOrDefault(e => e.Id == tenantId) is not { } empresa)
            return (CanalCorreo.FlitSmtp, ConjuntoPlantillas.Flit);
        return empresa.Canal is { } canal ? (canal, ConjuntoDe(canal, empresa.NitBase)) : null;
    }

    /// <summary>
    /// El juego de Renting pide las dos cosas: su propia API de correo y ser Renting. Cualquier otra empresa sale con el de FLIT. Null si
    /// tiene API propia y no se conoce su NIT. El NIT vale también con el dígito de verificación pegado.
    /// </summary>
    internal static ConjuntoPlantillas? ConjuntoDe(CanalCorreo canal, string? nitBase) => canal != CanalCorreo.EmpresaApi ? ConjuntoPlantillas.Flit
        : nitBase is null ? null
        : Nit.Variantes(NitRenting).Contains(nitBase) ? ConjuntoPlantillas.Renting : ConjuntoPlantillas.Flit;

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer el canal de correo de Trámites en Identidad ({Codigo}): se conserva el último conocido.")]
    private static partial void LogNoSePudo(ILogger logger, StatusCode codigo);
}
