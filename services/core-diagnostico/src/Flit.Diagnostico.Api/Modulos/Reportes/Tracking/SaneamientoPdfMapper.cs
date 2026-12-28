using System.Globalization;
using Flit.Diagnostico.Api.Modulos.Backoffice;
using Flit.Diagnostico.Api.Modulos.Saneamiento;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// Feature B (Oleada 5) — PDF del saneamiento de un vehículo, en sus dos vistas y con EXACTAMENTE lo que muestra cada pantalla:
/// <list type="bullet">
///   <item>Compañía (<c>PanelDeudaSaneamiento.tsx</c>, vista reducida): ficha (estado, solicitado, por, tomado, cerrado, observación y
///   motivos de FLIT), conceptos y el historial de los 11 eventos que la pantalla pinta, con el actor sin nombre («FLIT», «Tú», «Otro
///   usuario de la compañía», «Tu compañía»).</item>
///   <item>Back-office (<c>HistorialSaneamiento.tsx</c>): todos los eventos con estado anterior → nuevo (deducidos como la pantalla),
///   concepto y actor («Tú», «Otro operador de FLIT», «FLIT», «Usuario de la compañía»), nunca un id.</item>
/// </list>
/// LISTA BLANCA en estados, eventos, conceptos, hallazgos y resultados; un código desconocido no se imprime. Nunca el nombre del archivo
/// de la evidencia (JULES): «Con evidencia». Los motivos, la nota y la observación los escribe FLIT y se imprimen como en la pantalla
/// (decisión E3, ya validados sin caracteres de control).
/// </summary>
internal static class SaneamientoPdfMapper
{
    /// <summary>Texto de los eventos que pinta la compañía (<c>TEXTO_EVENTO</c>); los demás no se pintan.</summary>
    internal static readonly IReadOnlyDictionary<string, string> EventoCompania = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SOLICITADO"] = "Se solicitó el saneamiento",
        ["DESMARCADO"] = "Se quitó la solicitud",
        ["TOMADO"] = "FLIT empezó el saneamiento",
        ["RENGLON_AGREGADO"] = "FLIT agregó un concepto",
        ["RENGLON_QUITADO"] = "FLIT quitó un concepto",
        ["EVIDENCIA_CARGADA"] = "FLIT cargó una evidencia",
        ["EVIDENCIA_QUITADA"] = "FLIT quitó una evidencia",
        ["CERRADO_SANEADO"] = "FLIT cerró el saneamiento como saneado",
        ["CERRADO_NO_PROCEDE"] = "FLIT cerró el saneamiento: no procede",
        ["REABIERTO"] = "FLIT reabrió el saneamiento",
        ["ANULADO_FLIT"] = "FLIT anuló el saneamiento",
    };

    /// <summary>Texto de los 13 eventos del back-office (<c>TEXTO</c>).</summary>
    internal static readonly IReadOnlyDictionary<string, string> EventoBackoffice = new Dictionary<string, string>(EventoCompania, StringComparer.Ordinal)
    {
        ["RENGLON_ACTUALIZADO"] = "Se actualizó el concepto",
        ["OBSERVACION_EDITADA"] = "Se editó la observación",
    };

    /// <summary>Estado al que lleva cada evento de transición (<c>DESTINO</c> de la pantalla); los demás no cambian el estado.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Destino = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SOLICITADO"] = "SOLICITADO",
        ["DESMARCADO"] = "ANULADO",
        ["TOMADO"] = "EN_GESTION",
        ["CERRADO_SANEADO"] = "SANEADO",
        ["CERRADO_NO_PROCEDE"] = "NO_PROCEDE",
        ["REABIERTO"] = "EN_GESTION",
        ["ANULADO_FLIT"] = "ANULADO",
    };

    internal static readonly IReadOnlyDictionary<string, string> Estado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SOLICITADO"] = "Saneamiento solicitado",
        ["EN_GESTION"] = "En saneamiento",
        ["SANEADO"] = "Saneado",
        ["NO_PROCEDE"] = "Saneamiento no procede",
        ["ANULADO"] = "Anulado",
    };

    internal static readonly IReadOnlyDictionary<string, string> Fuente = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SIMIT_VEHICULO"] = "SIMIT del vehículo",
        ["SIMIT_PROPIETARIO"] = "SIMIT del propietario",
        ["SIMIT_LOCATARIO"] = "SIMIT del locatario",
        ["IMPUESTO"] = "Impuesto vehicular",
        ["SOAT"] = "SOAT",
        ["RTM"] = "Revisión técnico-mecánica",
        ["OTRO"] = "Otro",
    };

    internal static readonly IReadOnlyDictionary<string, string> Hallazgo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["DEUDA"] = "Con deuda", ["NO_VIGENTE"] = "No vigente", ["SIN_VERIFICAR"] = "Sin verificar",
    };

    internal static readonly IReadOnlyDictionary<string, string> Resultado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PENDIENTE"] = "Pendiente", ["SANEADO"] = "Saneado", ["NO_PROCEDE"] = "No procede",
    };

    public static string NombreArchivo(Guid id) => $"saneamiento-{DocumentoPdfRespuestas.Corto(id)}";

    // ── Compañía ──────────────────────────────────────────────────────────

    public static DocumentoPdf Compania(SaneamientoClienteDto s, string? placa)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ficha = new List<CampoFicha>();
        DocumentoPdfTexto.Campo(ficha, "Placa", placa);
        // Para la compañía un ANULADO es «sin saneamiento» (D-06): nunca llega aquí, y si llegara no se rotula.
        DocumentoPdfTexto.Campo(ficha, "Estado", s.Estado == "ANULADO" ? null : DocumentoPdfTexto.DeListaBlanca(Estado, s.Estado));
        DocumentoPdfTexto.Campo(ficha, "Solicitado", Dia(s.SolicitadoEn));
        DocumentoPdfTexto.Campo(ficha, "Por", s.SolicitadoPorMi ? "Tú" : "Otro usuario de la compañía");
        DocumentoPdfTexto.Campo(ficha, "Tomado por FLIT", s.TomadoEn is { } t ? Dia(t) : null);
        DocumentoPdfTexto.Campo(ficha, "Cerrado", s.CerradoEn is { } c ? Dia(c) : null);
        DocumentoPdfTexto.Campo(ficha, "Observación de FLIT", DocumentoPdfTexto.Libre(s.ObservacionFlit), 3);
        DocumentoPdfTexto.Campo(ficha, "Motivo del cierre", DocumentoPdfTexto.Libre(s.MotivoCierre), 3);
        DocumentoPdfTexto.Campo(ficha, "Motivo de la anulación", DocumentoPdfTexto.Libre(s.MotivoAnulacion), 3);

        var tarjetas = s.Historial
            .Where(e => EventoCompania.ContainsKey(e.Evento))
            .Select(e =>
            {
                var campos = new List<CampoTarjeta>();
                DocumentoPdfTexto.Campo(campos, "Fecha", Dia(e.OcurridoEn));
                DocumentoPdfTexto.Campo(campos, "Por", ActorCompania(e.Actor, e.Evento, s.SolicitadoPorMi));
                DocumentoPdfTexto.Campo(campos, "Motivo", DocumentoPdfTexto.Libre(e.Motivo));
                return new TarjetaPdf(EventoCompania[e.Evento], campos, null, false, e.Actor == "FLIT" ? "#557eff" : "#546b7d");
            })
            .ToList();

        return new DocumentoPdf("Diagnóstico vehicular", "Saneamiento del vehículo", Referencia(placa), ficha,
        [
            Conceptos(s.Renglones, "FLIT aún no registra conceptos."),
            new SeccionLinea("Historial", tarjetas, "Sin registros"),
        ]);
    }

    /// <summary>
    /// Actor de un evento para la compañía (<c>actorEvento</c>): FLIT; el SOLICITADO es «Tú» u «Otro usuario de la compañía»; el resto de
    /// la compañía queda «Tu compañía», sin saber quién.
    /// </summary>
    /// <summary>La compañía ve solo la fecha (dd/mm/aaaa, hora de Colombia), como <c>fechaColombia</c> de su pantalla (MENOR de la oleada 5).</summary>
    internal static string Dia(DateTimeOffset instante) => FechaColombia.Fecha(FechaColombia.Dia(instante));

    internal static string ActorCompania(string actor, string evento, bool solicitadoPorMi)
    {
        if (actor == "FLIT")
            return "FLIT";
        if (evento == "SOLICITADO")
            return solicitadoPorMi ? "Tú" : "Otro usuario de la compañía";
        return "Tu compañía";
    }

    // ── Back-office ───────────────────────────────────────────────────────

    public static DocumentoPdf Backoffice(SaneamientoBackofficeDto s, Guid usuarioSesion)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ficha = new List<CampoFicha>();
        DocumentoPdfTexto.Campo(ficha, "Placa", s.Placa);
        DocumentoPdfTexto.Campo(ficha, "Estado", DocumentoPdfTexto.DeListaBlanca(Estado, s.Estado));
        DocumentoPdfTexto.Campo(ficha, "Diagnóstico", s.DiagnosticoNombre);
        DocumentoPdfTexto.Campo(ficha, "Solicitado", FechaColombia.FechaHora(s.SolicitadoEn));
        DocumentoPdfTexto.Campo(ficha, "Tomado", s.TomadoEn is { } t ? FechaColombia.FechaHora(t) : null);
        DocumentoPdfTexto.Campo(ficha, "Cerrado", s.CerradoEn is { } c ? FechaColombia.FechaHora(c) : null);

        // Como la pantalla: se recorre del más antiguo al más reciente deduciendo el estado; el PDF lo deja en ese orden (contrato).
        string? estado = null;
        var tarjetas = new List<TarjetaPdf>();
        foreach (var e in s.Historial.Select((e, i) => (e, i)).OrderBy(x => x.e.OcurridoEn).ThenBy(x => x.i).Select(x => x.e))
        {
            var destino = Destino.TryGetValue(e.Evento, out var d) ? d : null;
            var campos = new List<CampoTarjeta>();
            DocumentoPdfTexto.Campo(campos, "Fecha", FechaColombia.FechaHora(e.OcurridoEn));
            if (destino is not null)
                // Como la pantalla: «anterior → nuevo»; sin estado anterior, solo el nuevo.
                DocumentoPdfTexto.Campo(campos, "Estado", estado is null
                    ? DocumentoPdfTexto.DeListaBlanca(Estado, destino)
                    : $"{DocumentoPdfTexto.DeListaBlanca(Estado, estado) ?? "Sin clasificar"} → {DocumentoPdfTexto.DeListaBlanca(Estado, destino)}");
            DocumentoPdfTexto.Campo(campos, "Concepto", e.Fuente is { } f ? DocumentoPdfTexto.DeListaBlanca(Fuente, f) : null);
            DocumentoPdfTexto.Campo(campos, "Por", ActorBackoffice(e.Actor, e.UsuarioId, usuarioSesion));
            DocumentoPdfTexto.Campo(campos, "Motivo", DocumentoPdfTexto.Libre(e.Motivo));
            if (destino is not null)
                estado = destino;
            tarjetas.Add(new TarjetaPdf(TituloBackoffice(e.Evento, e.Fuente), campos, null, false, e.Actor == "FLIT" ? "#557eff" : "#546b7d"));
        }

        return new DocumentoPdf("Diagnóstico vehicular · Back-office", "Historial del saneamiento", Referencia(s.Placa), ficha,
            [new SeccionLinea("Historial", tarjetas, "Sin eventos.")]);
    }

    internal static string TituloBackoffice(string evento, string? fuente)
    {
        var concepto = fuente is null ? null : DocumentoPdfTexto.DeListaBlanca(Fuente, fuente);
        if (evento == "RENGLON_ACTUALIZADO" && concepto is not null)
            return $"{EventoBackoffice[evento]} {concepto}";
        return DocumentoPdfTexto.DeListaBlanca(EventoBackoffice, evento) ?? "Evento del saneamiento";
    }

    /// <summary>
    /// Actor de un evento del back-office (<c>actorHistorial</c>): la compañía es «Usuario de la compañía»; FLIT sin usuario (uuid vacío)
    /// es «FLIT»; el usuario de la sesión es «Tú»; cualquier otro, «Otro operador de FLIT». Nunca el id.
    /// </summary>
    internal static string ActorBackoffice(string actor, Guid usuarioId, Guid usuarioSesion)
    {
        if (actor != "FLIT")
            return "Usuario de la compañía";
        if (usuarioId == Guid.Empty)
            return "FLIT";
        return usuarioSesion != Guid.Empty && usuarioId == usuarioSesion ? "Tú" : "Otro operador de FLIT";
    }

    // ── Comunes ───────────────────────────────────────────────────────────

    private static SeccionTabla Conceptos(IReadOnlyList<RenglonClienteDto> renglones, string vacio) =>
        new("Conceptos",
            [new ColumnaTabla("Concepto", 1.6f), new ColumnaTabla("Hallazgo"), new ColumnaTabla("Resultado"), new ColumnaTabla("Nota", 1.8f), new ColumnaTabla("Evidencia")],
            [.. renglones.Select(r => (IReadOnlyList<string>)
            [
                Concepto(r.Fuente, r.Descripcion),
                r.Hallazgo is { } h ? DocumentoPdfTexto.DeListaBlanca(Hallazgo, h) ?? DocumentoPdfTexto.Vacio : DocumentoPdfTexto.Vacio,
                DocumentoPdfTexto.DeListaBlanca(Resultado, r.Resultado) ?? Resultado["PENDIENTE"],
                DocumentoPdfTexto.Libre(r.Nota) ?? DocumentoPdfTexto.Vacio,
                r.Evidencia is null ? DocumentoPdfTexto.Vacio : "Con evidencia",
            ])],
            vacio);

    /// <summary>La fuente, o «Otro: {descripción}» (<c>rotuloConcepto</c>).</summary>
    internal static string Concepto(string fuente, string? descripcion)
    {
        var nombre = DocumentoPdfTexto.DeListaBlanca(Fuente, fuente) ?? Fuente["OTRO"];
        return fuente == "OTRO" && DocumentoPdfTexto.Libre(descripcion) is { } d ? $"{nombre}: {d}" : nombre;
    }

    private static string Referencia(string? placa) =>
        DocumentoPdfTexto.Presente(placa) is { } p ? $"Placa {p}" : "Vehículo sin placa";

    internal static string Tope(int n) => n.ToString(CultureInfo.InvariantCulture);
}
