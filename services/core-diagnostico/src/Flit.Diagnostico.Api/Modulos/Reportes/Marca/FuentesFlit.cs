using QuestPDF.Drawing;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Marca;

/// <summary>
/// Registro idempotente de Poppins Regular, Medium y Bold en QuestPDF (HU #13848). Copia recortada de
/// <c>services/core-api/src/Flit.Infrastructure/Documents/Branding/FlitFonts.cs</c>: solo <see cref="FontManager"/> (aquí no hay
/// PdfSharpCore). Las fuentes son de Google Fonts con licencia SIL OFL 1.1, embebida junto a ellas
/// (<c>Marca/Assets/OFL-LICENSE.txt</c>).
/// </summary>
internal static class FuentesFlit
{
    internal static readonly string[] Archivos = ["Poppins-Regular.ttf", "Poppins-Medium.ttf", "Poppins-Bold.ttf"];

    private static readonly object Candado = new();
    private static volatile bool _registradas;

    /// <summary>
    /// Registra las tres fuentes una sola vez por proceso. La bandera se levanta DESPUÉS de registrarlas y bajo candado: un segundo hilo
    /// espera a que el primero termine (antes, un Interlocked.Exchange la levantaba primero y una petición simultánea podía armar el
    /// PDF sin Poppins; REX, Feature B oleada 5).
    /// </summary>
    public static void Registrar()
    {
        if (_registradas)
            return;
        lock (Candado)
        {
            if (_registradas)
                return;
            foreach (var archivo in Archivos)
            {
                using var stream = BrandingAssets.Abrir(archivo);
                FontManager.RegisterFont(stream);
            }

            _registradas = true;
        }
    }
}
