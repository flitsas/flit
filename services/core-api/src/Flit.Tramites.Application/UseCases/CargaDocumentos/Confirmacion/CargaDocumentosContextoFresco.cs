using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.Confirmacion;

/// <summary>
/// Épica #14676 (HU #15004) — foto del lote para la CONFIRMACIÓN: la misma carga en bloque que el análisis (una por lote, sin N+1)
/// pero con vigencia corta, porque adjuntar exige el estado actual del trámite y no el de hace dos minutos. Singleton propio para no
/// compartir la foto de 2 minutos del análisis (<see cref="CargaDocumentosContextoCache"/>).
/// </summary>
public sealed class CargaDocumentosContextoFresco(TimeProvider? reloj = null, TimeSpan? vigencia = null)
{
    public static readonly TimeSpan VigenciaPredeterminada = TimeSpan.FromSeconds(10);

    public CargaDocumentosContextoCache Cache { get; } = new(reloj, vigencia ?? VigenciaPredeterminada);
}
