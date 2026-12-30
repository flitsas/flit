using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>Una carta y su insistencia con datos inventados, para ver un texto antes de aprobarlo. Usa todos los argumentos encendidos.</summary>
internal static class EjemploCarta
{
    private static readonly (string Letras, string Codigo, int MesesAtras)[] Comparendos = [("A", "C02", 40), ("B", "C02", 60), ("CDFG", "C35", 20), ("EFGH", "C29", 1), ("FGIJ", "C29", 2)];

    private static readonly PeticionarioCarta Peticionario = new(
        "Empresa de ejemplo S.A.S.", "900123456-8", "Nombre del representante", "1000000000", "Representante legal", "respuestas@ejemplo.co", "Calle 1 # 2-3", "Bogotá", null);

    /// <param name="empresa">Nombre y NIT de quien mira. Vacío = los del ejemplo.</param>
    public static SolicitudInsistencia De(ContenidoTextoDp texto, DateOnly hoy, (string Nombre, string Nit)? empresa)
    {
        var encendidos = texto.Argumentos.Where(a => a.Activo).Select(a => a.Letra).ToHashSet();
        var renglones = Comparendos
            .Select(c => (c.Codigo, c.MesesAtras, Letras: c.Letras.Select(l => Enum.Parse<LetraArgumento>(l.ToString())).Where(encendidos.Contains).ToList()))
            .Where(c => c.Letras.Count > 0)
            .Select((c, i) => new RenglonCarta(Guid.NewGuid(), i + 1, $"1100100000000000000{i + 1}", $"ABC12{i + 1}", hoy.AddMonths(-c.MesesAtras), c.Codigo, 604_100m, ConsteNotificacion: false, AcuerdoPago: false, c.Letras))
            .ToList();
        var carta = new SolicitudCarta(
            Guid.Empty, "DP-XXXXXXXXXXXX-XXX", hoy, empresa is { } e ? Peticionario with { Nombre = e.Nombre, Documento = e.Nit } : Peticionario,
            new DestinatarioCarta("Secretaría de Movilidad de ejemplo", "Municipio de ejemplo", "Carrera 4 # 5-6", "peticiones@ejemplo.gov.co"),
            renglones, TipoFlota.Arrendada, ["Certificado de existencia y representación legal"], VistaPrevia: true);
        return new SolicitudInsistencia(carta, "IDP-XXXXXXXXXXXX-XXX", 1, hoy, "Correo electrónico", hoy.AddDays(-30), "12345", hoy.AddDays(-4), 2, [], renglones.Count);
    }

    /// <summary>
    /// La misma con lo mínimo que puede traer una de verdad: un comparendo, sin representante ni dirección, sin valor, sin saber de quién es
    /// la flota y sobre una carta sin anexo. Un bloque que solo escribe algo cuando hay datos queda vacío aquí.
    /// </summary>
    public static SolicitudInsistencia Minima(SolicitudInsistencia i) => i with
    {
        Original = i.Original with
        {
            Peticionario = i.Original.Peticionario with { RepresentanteNombre = null, RepresentanteDocumento = null, RepresentanteCargo = null, Direccion = null, Ciudad = null },
            Renglones = [i.Original.Renglones[0] with { Valor = null, ConsteNotificacion = true, AcuerdoPago = true }], Flota = null, Anexos = [],
        },
        CanalOriginal = string.Empty, RadicadoOrganismo = null, HabilesVencidos = 0, TotalCarta = 1, CartaConAnexo = false,
    };
}
