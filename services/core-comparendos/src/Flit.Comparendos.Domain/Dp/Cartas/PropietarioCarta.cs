using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Domain.Dp.Cartas;

/// <summary>
/// De quién es un comparendo, en una sola forma: solo dígitos, sin ceros a la izquierda y, si es NIT, sin el de verificación. Las fuentes
/// lo traen de las dos maneras y una carta es de UN propietario: sin esto, el mismo dueño daría dos cartas.
/// </summary>
public static class PropietarioCarta
{
    /// <returns>Vacío si no se sabe de quién es: no entra a ninguna carta.</returns>
    public static string? Documento(TipoDocumento? tipo, string? numeroDocumentoInfractor, string? nitConsultado)
    {
        var numero = Digitos(numeroDocumentoInfractor);
        var nit = Digitos(nitConsultado);
        if (numero.Length == 0)
            return nit.Length == 0 ? null : nit;
        if (!PropietarioJuridico.Es(tipo, numeroDocumentoInfractor, nitConsultado))
            return numero;
        // Un NIT de empresa tiene nueve dígitos: solo el décimo puede ser el de verificación, y solo si corresponde (el NIT de una
        // persona natural es su cédula y también puede tener diez).
        return numero.Length == 10 && Nit.DigitoVerificacion(numero[..9]) == numero[9] - '0' ? numero[..9] : numero;
    }

    private static string Digitos(string? texto) => new string((texto ?? string.Empty).Where(char.IsAsciiDigit).ToArray()).TrimStart('0');
}
