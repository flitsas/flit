using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence.Modelo;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>DP 2.0 (S3.2 y S3.3): una carta de muestra de dos páginas y un correo de muestra, para ver el membrete antes de publicarlo.</summary>
internal static class EjemploMembrete
{
    private const string Carta = """
        <p>Bogotá, 1 de enero de 2027</p>
        <p>Señores<br/><strong>Organismo de tránsito de ejemplo</strong><br/>Calle 1 # 2-3</p>
        <h2>Asunto: derecho de petición (documento de muestra)</h2>
        <p>Esta carta sirve para revisar cómo se ve el membrete de la empresa. El texto es de relleno: no tiene datos reales y no se envía a nadie.</p>
        """;

    private const string Parrafo = "<p>Este párrafo ocupa el espacio que tendría el texto de una carta. Revisa que el logo se lea bien, que el membrete no tape el texto y que el pie quede completo, tanto en esta página como en la siguiente.</p>";

    public const string Asunto = "Correo de muestra con el membrete de la empresa";

    public static string Correo(ConfiguracionEmpresa empresa, MarcaCorreo? marca, string appUrl) =>
        HtmlCorreo.DeEmpresa(empresa.ConjuntoPlantillas, "Correo de muestra",
            "<p>Así se ven los correos que salen a nombre de la empresa. El texto es de relleno y no se envía a nadie.</p>" + HtmlCorreo.Boton("Botón de muestra", appUrl, marca?.Color),
            empresa.EmpresaNombre, $"{appUrl}/assets/correo", marca);

    public static byte[] Pdf(MembretePdf? membrete) =>
        HtmlAPdf.Generar(Carta + string.Concat(Enumerable.Repeat(Parrafo, 16)) + "<p>Atentamente,</p><p><strong>Representante legal de ejemplo</strong></p>", "VISTA PREVIA", "Vista previa del membrete", membrete);
}
