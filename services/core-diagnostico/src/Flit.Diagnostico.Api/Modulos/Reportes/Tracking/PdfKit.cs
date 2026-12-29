using Flit.Diagnostico.Api.Modulos.Reportes.Marca;
using QuestPDF.Infrastructure;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// Base de los PDF de tracking de Diagnóstico (Feature B, Oleada 5). A diferencia de core-ict y core-impuestos, NO embebe fuentes ni
/// membrete propios: reutiliza los del servicio (<see cref="FuentesFlit"/>, <see cref="BrandingAssets"/>, <see cref="FlitDocumentTheme"/>),
/// así el generador portado (<see cref="DocumentoPdfGenerador"/>) queda igual al de los otros servicios.
/// </summary>
internal static class PdfKit
{
    public const float MargenMembreteCm = FlitDocumentTheme.MarginCm;

    public static string BandaSuperiorSvg => BrandingAssets.MembreteHeaderSvg;

    public static string BandaInferiorSvg => BrandingAssets.MembreteFooterSvg;

    /// <summary>Licencia Community y fuentes Poppins del servicio (registro idempotente y seguro ante concurrencia).</summary>
    public static void Inicializar()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        FuentesFlit.Registrar();
    }
}
