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
    /// <summary>
    /// SOLO los eventos que de verdad llevan el mensaje CRUDO de la plataforma de correo: el fallo de envío del DP
    /// («No se pudo enviar el derecho de petición X: {mensaje}»), y el fallo de un aviso o de la solicitud al OT en
    /// <c>ComunicacionEstado</c> («…al OT: {mensaje}», «(falló: {mensaje}; …)»). Los demás tipos llevan «: » sin ser técnicos
    /// («Documento asociado: no se envió correo… Motivo: …», «Se abrió el correo «Aviso 1: comparendo X»») y conservan su texto.
    /// </summary>
    private static readonly HashSet<string> EventosConMensajeCrudo = new(StringComparer.Ordinal) { "ComunicacionEstado", "DpEnvioFallido" };

    public static SeguimientoContenido Construir(SeguimientoDatos d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new SeguimientoContenido(
            d.Numero,
            Ficha(d),
            [.. d.Eventos.OrderBy(e => e.OcurridoEn).ThenBy(e => e.Id).Select(e => Evento(e, d.FechaInfraccion))],
            // La consulta ya viene con desempate por Id; OrderBy es estable y conserva ese orden entre cambios del mismo instante.
            [.. d.Cambios.OrderBy(c => c.RegistradoEn).Select(Cambio)],
            [.. d.Conductores.OrderBy(h => h.RegistradoEn).ThenBy(h => h.Id).Select(Conductor)],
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
        if (e.Tipo == "DatosActualizados")
            detalle = NombreDeColumna().Replace(detalle, m => EtiquetasSeguimiento.EtiquetaDeCampo(m.Value));
        if (EventosConMensajeCrudo.Contains(e.Tipo))
            detalle = MensajeDeCorreoNeutro(e.Tipo, detalle);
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
        EtiquetasSeguimiento.EtiquetaDeCampo(c.Campo),
        ValorDeCambio(c.Campo, c.ValorAnterior),
        ValorDeCambio(c.Campo, c.ValorNuevo),
        !c.AplicadoAMaestro);

    /// <summary>
    /// El valor de un campo cambiado. Se decide por PALABRA del nombre del campo (no por subcadena: «monitoreada» no es «nit»): el
    /// documento y el correo van enmascarados y el teléfono, la dirección del conductor y los enlaces no se imprimen. El texto de
    /// los demás campos pasa por el saneo, salvo los que llevan un NOMBRE de persona o de compañía, que no se tocan.
    /// </summary>
    internal static string ValorDeCambio(string campo, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return "—";
        var palabras = campo.ToLowerInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries);
        bool Tiene(params string[] buscadas) => palabras.Intersect(buscadas).Any();

        if (Tiene("telefono", "celular", "movil")
            || (Tiene("direccion") && !Tiene("infraccion"))
            // Enlaces de la fuente (foto de la fotomulta): pueden ser firmados y traen «http»; no se imprimen.
            || Tiene("url", "foto", "enlace", "link"))
            return "No se muestra";
        // El TIPO de documento («CC») no es un dato personal: solo el número se enmascara.
        if (palabras[0] != "tipo" && Tiene("documento", "identificacion", "nit", "cedula"))
            return Privacidad.Documento(new string(valor.Where(char.IsLetterOrDigit).ToArray()));
        if (Tiene("correo", "email"))
            return Privacidad.Correo(valor);
        var enmascarado = Privacidad.EnTexto(valor);
        return Tiene("nombre", "razon", "titular", "propietario") ? enmascarado : SeguimientoSaneo.Limpio(enmascarado) ?? enmascarado;
    }

    // DECISIÓN: el NOMBRE del conductor se imprime (como la pantalla); el documento y el correo van enmascarados, y teléfono y
    // dirección no se imprimen.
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
    private const string ReintentoNeutro = "se reintentará automáticamente";

    /// <summary>
    /// Reemplaza el mensaje CRUDO de la plataforma de correo (SMTP, códigos, identificadores, remitente técnico) de los eventos de
    /// fallo; el resto del texto no se toca. Solo se llama con tipos de <see cref="EventosConMensajeCrudo"/>. Tres pasos:
    /// 1) «(falló: …)» hasta el cierre REAL del paréntesis (con conteo de profundidad: un «;» o un «)» dentro del mensaje no lo corta);
    /// 2) las dos plantillas conocidas de «…: {mensaje}» (DP y solicitud al OT), conservando la frase final «Se puede reintentar…»;
    /// 3) red de seguridad: si aún queda una marca técnica en el texto de un fallo, el texto entero se reemplaza por uno neutro.
    /// </summary>
    internal static string MensajeDeCorreoNeutro(string tipo, string texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;
        var t = SustituirFalloEntreParentesis(texto);
        t = ReintentoDelProceso().Replace(t, ReintentoNeutro);

        var dp = DpFallido().Match(t);
        if (dp.Success)
        {
            var reintento = ReintentoFinal().Match(dp.Groups["resto"].Value);
            t = $"{dp.Groups["cabeza"].Value}. {CorreoNoEntregado}.{(reintento.Success ? " " + reintento.Value.Trim() : "")}";
        }
        else
        {
            var ot = SolicitudAlOt().Match(t);
            if (ot.Success)
                t = $"{ot.Groups["cabeza"].Value}. {CorreoNoEntregado}.";
        }

        if ((tipo == "DpEnvioFallido" || EsFallo().IsMatch(t)) && MarcaTecnica().IsMatch(t))
        {
            var reintento = ReintentoFinal().Match(t);
            t = tipo == "DpEnvioFallido"
                ? $"El derecho de petición no pudo enviarse.{(reintento.Success ? " " + reintento.Value.Trim() : "")}"
                : $"{CorreoNoEntregado}.";
        }

        return t;
    }

    /// <summary>Reemplaza «(falló: …)» completo, hasta el paréntesis de cierre que le corresponde (profundidad), por texto neutro.</summary>
    private static string SustituirFalloEntreParentesis(string texto)
    {
        var inicio = FalloAbierto().Match(texto);
        if (!inicio.Success)
            return texto;
        var abre = inicio.Index;
        var profundidad = 0;
        var cierre = -1;
        for (var i = abre; i < texto.Length; i++)
        {
            if (texto[i] == '(')
                profundidad++;
            else if (texto[i] == ')' && --profundidad == 0)
            {
                cierre = i;
                break;
            }
        }

        // Un «)» DESBALANCEADO dentro del mensaje crudo («falló: … 1) …») cierra la cuenta antes de tiempo: el paréntesis del aviso
        // cierra la oración, así que se consume hasta el último «)» del texto.
        var ultimo = texto.LastIndexOf(')');
        if (ultimo > cierre && ultimo > abre)
            cierre = ultimo;

        var fin = cierre < 0 ? texto.Length : cierre + 1;
        return $"{texto[..abre]}(no pudo entregarse; {ReintentoNeutro}){(cierre < 0 ? "" : texto[fin..])}";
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

    // «(falló:» : el paréntesis que abre el mensaje de fallo del aviso.
    [GeneratedRegex(@"\(\s*fall[oó]:", RegexOptions.IgnoreCase)]
    private static partial Regex FalloAbierto();

    [GeneratedRegex(@"el (?:scheduler|programador) lo reintentar[aá]", RegexOptions.IgnoreCase)]
    private static partial Regex ReintentoDelProceso();

    // «No se pudo enviar el derecho de petición DP-2026-1: {mensaje crudo}. Se puede reintentar con el mismo radicado.»
    [GeneratedRegex(@"^(?<cabeza>No se pudo enviar el derecho de petición\s+[^\s:]+):\s*(?<resto>[\s\S]*)$", RegexOptions.IgnoreCase)]
    private static partial Regex DpFallido();

    // «No se pudo enviar la solicitud de cambio de contraventor al OT: {mensaje crudo}.»
    [GeneratedRegex(@"^(?<cabeza>No se pudo enviar la solicitud de cambio de contraventor al OT):\s*[\s\S]*$", RegexOptions.IgnoreCase)]
    private static partial Regex SolicitudAlOt();

    // Un evento de fallo: la apertura de un correo («Se abrió el correo «Conexión»…») no es un fallo aunque el asunto suene técnico.
    [GeneratedRegex(@"no se pudo|no pudo|no lleg[oó]|no se envi[oó]|fall[oó]|\bfallo\b|error|rebot|\b[45]\d\d[ -][2-5]\.\d", RegexOptions.IgnoreCase)]
    private static partial Regex EsFallo();

    // SMTP, códigos de respuesta (550, 5.1.1), identificadores de mensaje, direcciones técnicas y verbos del protocolo: red de seguridad.
    [GeneratedRegex(@"\bsmtp\b|\b[2-5]\d\d[ -][2-5]\.\d{1,3}\.\d{1,3}\b|\b[2-5]\.\d{1,3}\.\d{1,3}\b|\b[45]\d\d\b|message-?id|<[^>\s]+@[^>\s]+>|mail from|rcpt to|\bbounce|relay|\bdsn\b|mailer-daemon|remitente t[eé]cnico|\bssl\b|\btls\b|\bauth(entication)?\b|\bhost\b|socket|conexi[oó]n rechazada|quota|mailbox|timed out|connection|transport|unavailable|refused|denied|rejected", RegexOptions.IgnoreCase)]
    private static partial Regex MarcaTecnica();

    // «La fuente actualizó: numero_documento_infractor, foto_evidencia_url»: los nombres de columna se dicen en español.
    [GeneratedRegex(@"\b[a-z]+(?:_[a-z]+)+\b")]
    private static partial Regex NombreDeColumna();

    [GeneratedRegex(@",\s*archivo\s+[^)]*", RegexOptions.IgnoreCase)]
    private static partial Regex ArchivoConPalabra();

    [GeneratedRegex(@"\s*\([^()]*\.(?:pdf|jpe?g|png|tiff?|docx?|xlsx?|zip)\)", RegexOptions.IgnoreCase)]
    private static partial Regex ParentesisConArchivo();

    [GeneratedRegex(@"\S+\.(?:pdf|jpe?g|png|tiff?|docx?|xlsx?|zip)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NombreDeArchivo();
}
