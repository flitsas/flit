using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;

/// <summary>
/// Arma el contenido del PDF de seguimiento a partir de los datos de la pantalla: títulos y actores como la pantalla, texto libre
/// saneado, documentos y correos de terceros enmascarados, fechas en hora de Colombia, eventos del más antiguo al más reciente.
/// Es una función pura: las pruebas verifican aquí el texto sin abrir el PDF.
/// </summary>
public static partial class SeguimientoPdfConstructor
{
    /// <summary>Eventos cuyo texto trae el mensaje técnico de la plataforma de correo.</summary>
    private static readonly HashSet<string> EventosDeCorreo = new(StringComparer.Ordinal)
    {
        "ComunicacionEstado", "DpEnvioFallido", "DpEnviandoSinReaccion", "EvidenciaOmitida", "CambioContraventorSolicitado",
    };

    public static SeguimientoContenido Construir(SeguimientoDatos d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new SeguimientoContenido(
            d.Numero,
            Ficha(d),
            [.. d.Eventos.OrderBy(e => e.OcurridoEn).ThenBy(e => e.Id).Select(e => Evento(e, d.FechaInfraccion))],
            [.. d.Cambios.OrderBy(c => c.RegistradoEn).Select(Cambio)],
            [.. d.Conductores.OrderBy(h => h.RegistradoEn).Select(Conductor)],
            [.. d.Intentos.OrderBy(i => i.NumeroIntento).Select(Intento)]);
    }

    /// <summary>Datos fijos del comparendo, sin datos personales; el que no tiene valor no aparece.</summary>
    public static IReadOnlyList<(string Etiqueta, string Valor)> Ficha(SeguimientoDatos d)
    {
        var campos = new List<(string, string)> { ("Comparendo", d.Numero) };
        void Agregar(string etiqueta, string? valor)
        {
            if (!string.IsNullOrWhiteSpace(valor) && valor != "—")
                campos.Add((etiqueta, valor));
        }

        Agregar("Placa", d.Placa);
        Agregar("Fecha de infracción", d.FechaInfraccion is { } f ? FechaColombia.Fecha(f) : null);
        Agregar("Estado", EtiquetasSeguimiento.EstadoProceso.TryGetValue(d.EstadoProceso, out var e) ? e : null);
        Agregar("Organismo de tránsito", d.Organismo);
        Agregar("Empresa", d.Empresa);
        return campos;
    }

    private static TarjetaEvento Evento(EventoLinea e, DateOnly? fechaInfraccion)
    {
        var detalle = SinNombresDeArchivo(EtiquetasSeguimiento.TextoParaGestora(e.Descripcion));
        if (EventosDeCorreo.Contains(e.Tipo))
            detalle = MensajeDeCorreoNeutro(detalle);
        detalle = SeguimientoSaneo.Limpio(Privacidad.EnTexto(detalle)) ?? "";
        var quien = EtiquetasSeguimiento.NombreActor(e.ActorNombre);
        return new TarjetaEvento(
            EtiquetasSeguimiento.TituloDeEvento(e.Tipo),
            e.ActorTipo,
            FechaColombia.FechaHora(e.OcurridoEn),
            FechaColombia.NarracionDesdeInfraccion(fechaInfraccion, e.OcurridoEn),
            string.IsNullOrWhiteSpace(quien) ? "Sistema" : quien,
            string.IsNullOrWhiteSpace(detalle) ? null : detalle);
    }

    private static FilaCambio Cambio(CambioDeDato c) => new(
        FechaColombia.FechaHora(c.RegistradoEn),
        EtiquetasSeguimiento.Canal.TryGetValue(c.Canal, out var canal) ? canal : "Otra fuente",
        c.Campo.Replace('_', ' '),
        ValorDeCambio(c.Campo, c.ValorAnterior),
        ValorDeCambio(c.Campo, c.ValorNuevo),
        !c.AplicadoAMaestro);

    /// <summary>
    /// El valor de un campo cambiado: el documento y el correo van enmascarados y el teléfono o la dirección del conductor no se
    /// imprimen. Los nombres de personas y compañías no se tocan.
    /// </summary>
    internal static string ValorDeCambio(string campo, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return "—";
        var c = campo.ToLowerInvariant();
        if (c.Contains("telefono", StringComparison.Ordinal) || c.Contains("celular", StringComparison.Ordinal)
            || (c.Contains("direccion", StringComparison.Ordinal) && !c.Contains("infraccion", StringComparison.Ordinal))
            // Enlaces de la fuente (foto de la fotomulta): pueden ser firmados y traen «http»; no se imprimen.
            || c.Contains("url", StringComparison.Ordinal) || c.Contains("foto", StringComparison.Ordinal) || c.Contains("enlace", StringComparison.Ordinal))
            return "No se muestra";
        // El TIPO de documento («CC») no es un dato personal: solo el número se enmascara.
        if (!c.StartsWith("tipo_", StringComparison.Ordinal)
            && (c.Contains("documento", StringComparison.Ordinal) || c.Contains("identificacion", StringComparison.Ordinal) || c.Contains("nit", StringComparison.Ordinal)))
            return Privacidad.Documento(new string(valor.Where(char.IsLetterOrDigit).ToArray()));
        if (c.Contains("correo", StringComparison.Ordinal) || c.Contains("email", StringComparison.Ordinal))
            return Privacidad.Correo(valor);
        return Privacidad.EnTexto(valor);
    }

    private static TarjetaConductor Conductor(CambioDeConductor h)
    {
        var anterior = ConductorDeFoto(h.DatosAnteriores);
        var nuevo = ConductorDeFoto(h.DatosNuevos);
        var cambio = anterior is null ? $"Asignado: {nuevo ?? "—"}" : $"{anterior} → {nuevo ?? "—"}";
        var motivo = string.IsNullOrWhiteSpace(h.Motivo) ? null : SeguimientoSaneo.Limpio(Privacidad.EnTexto(EtiquetasSeguimiento.TextoParaGestora(h.Motivo)));
        var quien = EtiquetasSeguimiento.NombreActor(h.ActorNombre);
        return new TarjetaConductor(
            FechaColombia.FechaHora(h.RegistradoEn),
            EtiquetasSeguimiento.OrigenConductor.TryGetValue(h.Origen, out var o) ? o : "Otro",
            string.IsNullOrWhiteSpace(quien) ? null : quien,
            cambio,
            motivo);
    }

    /// <summary>«Nombre (CC ****5678)» desde la foto JSON del conductor; correo, teléfono y dirección nunca salen.</summary>
    internal static string? ConductorDeFoto(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            string? Leer(string nombre)
            {
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (string.Equals(p.Name, nombre, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                        return p.Value.GetString();
                return null;
            }

            var nombres = Leer("nombres");
            var numero = Leer("numeroDocumento");
            var tipo = Leer("tipoDocumento");
            var documento = string.IsNullOrWhiteSpace(numero) ? null : $"({(string.IsNullOrWhiteSpace(tipo) ? "" : tipo + " ")}{Privacidad.Documento(numero)})";
            var texto = string.Join(" ", new[] { nombres, documento }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return texto.Length == 0 ? null : texto;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TarjetaIntento Intento(IntentoCambio i) => new(
        $"Intento {i.NumeroIntento}",
        EtiquetasSeguimiento.EstadoSolicitud.TryGetValue(i.Estado, out var e) ? e : "En proceso",
        FechaColombia.FechaHora(i.SolicitadoEn),
        i.FechaRespuestaOt is { } f ? FechaColombia.Fecha(f) : null,
        string.IsNullOrWhiteSpace(i.CausalRechazo) ? null : SeguimientoSaneo.Limpio(Privacidad.EnTexto(i.CausalRechazo)));

    // ── Mensajes técnicos de la plataforma de correo ───────────────────────────────────────────────────────────────────

    private const string CorreoNoEntregado = "El correo no pudo entregarse";

    /// <summary>
    /// LISTA BLANCA: en los eventos de correo y de envío, detrás de «: » viene el mensaje crudo de la plataforma de correo
    /// (SMTP, códigos, identificadores, remitente técnico, textos en inglés). Nunca se intenta reconocer lo técnico: de ese texto
    /// solo se conserva la primera frase y la final «Se puede reintentar…», y el resto se cambia por «El correo no pudo
    /// entregarse». También cubre el mensaje que va entre paréntesis («falló: …; el scheduler lo reintentará»).
    /// </summary>
    internal static string MensajeDeCorreoNeutro(string texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;
        var t = FalloEntreParentesis().Replace(texto, "no pudo entregarse");
        t = ReintentoDelProceso().Replace(t, "se reintentará automáticamente");

        var corte = PrimerDosPuntosFueraDeParentesis(t);
        if (corte < 0)
            return t;
        var reintento = ReintentoFinal().Match(t);
        var cabeza = t[..corte].Trim();
        var cola = reintento.Success ? $" {reintento.Value.Trim()}" : "";
        var resto = t[(corte + 2)..];
        if (reintento.Success)
            resto = resto.Replace(reintento.Value, "", StringComparison.Ordinal);
        // «Estado: Entregado» y similares sin contenido técnico: lo que sobra es solo lo que ya dice la cabeza.
        return string.IsNullOrWhiteSpace(resto)
            ? t
            : $"{cabeza}. {CorreoNoEntregado}.{cola}";
    }

    private static int PrimerDosPuntosFueraDeParentesis(string t)
    {
        var profundidad = 0;
        for (var i = 0; i < t.Length - 1; i++)
        {
            if (t[i] == '(')
                profundidad++;
            else if (t[i] == ')' && profundidad > 0)
                profundidad--;
            else if (t[i] == ':' && t[i + 1] == ' ' && profundidad == 0)
                return i;
        }

        return -1;
    }

    /// <summary>Nombres de archivo (pueden traer un documento personal: «cedula_1234567890.pdf»): no se imprimen.</summary>
    internal static string SinNombresDeArchivo(string texto)
    {
        if (string.IsNullOrEmpty(texto))
            return texto;
        var t = ArchivoConPalabra().Replace(texto, "");
        t = ParentesisConArchivo().Replace(t, "");
        t = NombreDeArchivo().Replace(t, "el archivo");
        return t.Trim();
    }

    [GeneratedRegex(@"\bSe puede reintentar[^.]*\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReintentoFinal();

    [GeneratedRegex(@"fall[oó]:\s*[^;)]*", RegexOptions.IgnoreCase)]
    private static partial Regex FalloEntreParentesis();

    [GeneratedRegex(@"el (?:scheduler|programador) lo reintentar[aá]", RegexOptions.IgnoreCase)]
    private static partial Regex ReintentoDelProceso();

    [GeneratedRegex(@",\s*archivo\s+[^)]*", RegexOptions.IgnoreCase)]
    private static partial Regex ArchivoConPalabra();

    [GeneratedRegex(@"\s*\([^()]*\.(?:pdf|jpe?g|png|tiff?|docx?|xlsx?|zip)\)", RegexOptions.IgnoreCase)]
    private static partial Regex ParentesisConArchivo();

    [GeneratedRegex(@"\S+\.(?:pdf|jpe?g|png|tiff?|docx?|xlsx?|zip)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NombreDeArchivo();
}
