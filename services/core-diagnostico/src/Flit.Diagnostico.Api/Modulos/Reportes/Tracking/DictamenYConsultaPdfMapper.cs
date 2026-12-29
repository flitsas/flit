using System.Globalization;
using Flit.Diagnostico.Api.Modulos.Backoffice;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Api.Plataforma;

namespace Flit.Diagnostico.Api.Modulos.Reportes.Tracking;

/// <summary>
/// Feature B (Oleada 5) — PDF de las versiones del dictamen (back-office, <c>AuditoriaDictamen.tsx</c>): una tarjeta por versión, de la
/// más antigua a la más reciente, con origen, veredicto, «Superado por recálculo», fecha, usuario y motivo SOLO en los ajustes de FLIT
/// (el nombre del operador, nunca su id), alertamientos y eliminados. No muestra lo que la pantalla no muestra (vigente, ajuste con trámite).
/// </summary>
internal static class VersionesDictamenPdfMapper
{
    internal static readonly IReadOnlyDictionary<string, string> Origen = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [VersionesDictamenEndpoints.OrigenAutomatico] = "Automático", [VersionesDictamenEndpoints.OrigenAjusteFlit] = "Ajuste FLIT",
    };

    internal static readonly IReadOnlyDictionary<string, string> Veredicto = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["VIABLE"] = "Viable", ["BLOQUEADO"] = "Bloqueado",
    };

    internal static readonly IReadOnlyDictionary<string, string> Efecto = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["BLOQUEA"] = "Bloquea el trámite", ["ADVIERTE"] = "Advertencia",
    };

    internal static readonly IReadOnlyDictionary<string, string> Ajuste = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AGREGADO"] = "Agregado", ["EDITADO"] = "Editado",
    };

    /// <summary>Código del alertamiento libre que escribe FLIT (<c>CODIGO_AJUSTE_FLIT</c> de la pantalla).</summary>
    internal const string CodigoAjusteFlit = "AJUSTE_FLIT";

    public static string NombreArchivo(Guid vid) => $"versiones-dictamen-{DocumentoPdfRespuestas.Corto(vid)}";

    public static DocumentoPdf Mapear(IReadOnlyList<VersionDictamenDto> versiones, string? placa)
    {
        ArgumentNullException.ThrowIfNull(versiones);
        var ficha = new List<CampoFicha>();
        DocumentoPdfTexto.Campo(ficha, "Placa", placa);
        DocumentoPdfTexto.Campo(ficha, "Versiones", versiones.Count.ToString(CultureInfo.InvariantCulture));
        var actual = versiones.OrderByDescending(v => v.Version).FirstOrDefault();
        DocumentoPdfTexto.Campo(ficha, "Veredicto de la última versión", actual is null ? null : DocumentoPdfTexto.DeListaBlanca(Veredicto, actual.Veredicto));

        var tarjetas = versiones.OrderBy(v => v.Version).Select(Tarjeta).ToList();
        return new DocumentoPdf("Diagnóstico vehicular · Back-office", "Versiones del dictamen",
            DocumentoPdfTexto.Presente(placa) is { } p ? $"Placa {p}" : "Vehículo sin placa", ficha,
            [new SeccionLinea("Versiones", tarjetas, "Este vehículo aún no tiene dictamen.")]);
    }

    internal static TarjetaPdf Tarjeta(VersionDictamenDto v)
    {
        var ajusteFlit = v.Origen == VersionesDictamenEndpoints.OrigenAjusteFlit;
        var veredicto = DocumentoPdfTexto.DeListaBlanca(Veredicto, v.Veredicto);
        var campos = new List<CampoTarjeta>();
        DocumentoPdfTexto.Campo(campos, "Fecha", FechaColombia.FechaHora(v.En));
        DocumentoPdfTexto.Campo(campos, "Origen", DocumentoPdfTexto.DeListaBlanca(Origen, v.Origen));
        DocumentoPdfTexto.Campo(campos, "Veredicto", veredicto);
        if (v.SuperadoPorRecalculo)
            DocumentoPdfTexto.Campo(campos, "Estado", "Superado por recálculo");
        if (ajusteFlit)
        {
            DocumentoPdfTexto.Campo(campos, "Usuario", DocumentoPdfTexto.Presente(v.Usuario?.Nombre) ?? "Usuario no disponible");
            DocumentoPdfTexto.Campo(campos, "Motivo", DocumentoPdfTexto.Libre(v.Motivo) ?? "Sin motivo registrado");
        }

        for (var i = 0; i < v.Alertamientos.Count; i++)
            DocumentoPdfTexto.Campo(campos, i == 0 ? "Alertamientos" : "", Alerta(v.Alertamientos[i], ajusteFlit));
        for (var i = 0; i < v.Eliminados.Count; i++)
            DocumentoPdfTexto.Campo(campos, i == 0 ? "Eliminados" : "", Alerta(v.Eliminados[i], conAjuste: false));
        return new TarjetaPdf($"Versión {v.Version.ToString(CultureInfo.InvariantCulture)}", campos, veredicto,
            v.Veredicto == "BLOQUEADO", ajusteFlit ? "#557eff" : "#546b7d");
    }

    /// <summary>«Título · Efecto · Ajuste: texto», con el título por catálogo (el libre de FLIT es «Alertamiento libre»).</summary>
    internal static string Alerta(AlertaVersionDto a, bool conAjuste)
    {
        var titulo = a.Codigo == CodigoAjusteFlit ? "Alertamiento libre" : RotulosDiagnostico.DeAlerta(a.Codigo, a.Fuente);
        var partes = new List<string> { titulo };
        if (DocumentoPdfTexto.DeListaBlanca(Efecto, a.Efecto) is { } e)
            partes.Add(e);
        if (conAjuste && a.Ajuste is { } aj && DocumentoPdfTexto.DeListaBlanca(Ajuste, aj) is { } ajuste)
            partes.Add(ajuste);
        var texto = DocumentoPdfTexto.Libre(a.Texto);
        return texto is null ? string.Join(" · ", partes) : $"{string.Join(" · ", partes)}: {texto}";
    }
}

/// <summary>
/// Feature B (Oleada 5) — PDF de la «Auditoría de consulta» de una celda, vista de la COMPAÑÍA (<c>DetalleCelda.tsx</c>, <c>Auditoria</c> y
/// <c>AuditoriaIntentos</c>): fuente, estado, fecha y hora de la consulta (con la nota de reutilizada), inicio, fin, duración, número de
/// intentos y la tabla de intentos (N.º, inicio, duración, resultado con el tipo de error por LISTA BLANCA, disparador). Solo los intentos
/// que ve la compañía (<see cref="AuditoriaConsultaCliente.Desde"/> oculta los manuales y los del saneamiento). NUNCA la respuesta de la
/// fuente ni los datos de las personas (JULES).
/// </summary>
internal static class AuditoriaConsultaPdfMapper
{
    internal static readonly IReadOnlyDictionary<string, string> ResultadoIntento = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["EXITOSO"] = "Exitoso", ["ERROR"] = "Error",
    };

    internal static readonly IReadOnlyDictionary<string, string> Disparador = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AUTOMATICO"] = "Automático", ["REPROCESO"] = "Reproceso",
    };

    /// <summary>
    /// Tipo de error del intento: el catálogo del servicio (<see cref="RotulosDiagnostico.TiposError"/>, el mismo texto de la pantalla)
    /// salvo los que nombran la tecnología, reescritos; un código desconocido es el genérico de la pantalla, nunca crudo.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> TipoError = new Dictionary<string, string>(RotulosDiagnostico.TiposError, StringComparer.Ordinal)
    {
        ["AUTENTICACION"] = "La fuente rechazó el acceso de FLIT.",
        ["LIMITE_PROVEEDOR"] = "La fuente limitó las consultas por ahora.",
        ["NO_CONECTADO"] = "Esta fuente no está disponible.",
        ["FUENTE_INACTIVA"] =
            "El portal del departamento está temporalmente deshabilitado. Se reintentó automáticamente sin éxito; intenta de nuevo más tarde.",
    };

    internal const string ErrorGenerico = "La fuente respondió con un error.";

    public static string NombreArchivo(string fuente, Guid vid) =>
        $"auditoria-consulta-{fuente.ToLowerInvariant().Replace('_', '-')}-{DocumentoPdfRespuestas.Corto(vid)}";

    public static DocumentoPdf Mapear(
        string fuente, string rotuloIdentificador, string? identificador, string estado, string? motivoNa, DateTimeOffset? datoObtenidoEn, bool reutilizada,
        AuditoriaConsulta? auditoria)
    {
        var nombreFuente = RotulosDiagnostico.DeFuente(fuente);
        var ficha = new List<CampoFicha>();
        DocumentoPdfTexto.Campo(ficha, rotuloIdentificador, identificador);
        DocumentoPdfTexto.Campo(ficha, "Fuente", nombreFuente, 2);
        var estadoTexto = DocumentoPdfTexto.DeListaBlanca(RotulosDiagnostico.EstadosCelda, estado);
        if (estado == "NA" && motivoNa is not null && DocumentoPdfTexto.DeListaBlanca(RotulosDiagnostico.MotivosNa, motivoNa) is { } na)
            estadoTexto = estadoTexto is null ? na : $"{estadoTexto} · {na}";
        DocumentoPdfTexto.Campo(ficha, "Estado", estadoTexto);
        DocumentoPdfTexto.Campo(ficha, "Fecha y hora de la consulta",
            datoObtenidoEn is { } d ? FechaColombia.FechaHora(d) + (reutilizada ? " (fecha del dato original: reutilizado de una consulta del mismo día)" : "") : null, 2);
        if (auditoria is not null)
        {
            DocumentoPdfTexto.Campo(ficha, "Inicio", FechaColombia.FechaHora(auditoria.Inicio));
            DocumentoPdfTexto.Campo(ficha, "Fin", FechaColombia.FechaHora(auditoria.Fin));
            DocumentoPdfTexto.Campo(ficha, "Duración", Duracion(auditoria.DuracionMs));
            DocumentoPdfTexto.Campo(ficha, "Intentos", auditoria.Intentos.ToString(CultureInfo.InvariantCulture));
        }

        var filas = (auditoria?.IntentosDetalle ?? []).Select(i => (IReadOnlyList<string>)
        [
            i.N.ToString(CultureInfo.InvariantCulture),
            FechaColombia.FechaHora(i.Inicio),
            Duracion(i.DuracionMs),
            Resultado(i.Resultado, i.TipoError),
            DocumentoPdfTexto.DeListaBlanca(Disparador, i.Disparador) ?? DocumentoPdfTexto.Vacio,
        ]).ToList();

        return new DocumentoPdf("Diagnóstico vehicular", "Auditoría de consulta",
            $"{nombreFuente} · {(DocumentoPdfTexto.Presente(identificador) is { } p ? $"{rotuloIdentificador} {p}" : "vehículo sin identificar")}", ficha,
            [new SeccionTabla("Intentos de la consulta",
                [new ColumnaTabla("N.º", 0.45f), new ColumnaTabla("Inicio", 1.2f), new ColumnaTabla("Duración", 0.8f), new ColumnaTabla("Resultado", 2.2f), new ColumnaTabla("Disparador", 0.9f)],
                filas, "Sin intentos")]);
    }

    internal static string Resultado(string resultado, string? tipoError)
    {
        var texto = DocumentoPdfTexto.DeListaBlanca(ResultadoIntento, resultado) ?? DocumentoPdfTexto.Vacio;
        if (resultado != "ERROR" || DocumentoPdfTexto.Presente(tipoError) is not { } codigo)
            return texto;
        return $"{texto}: {DocumentoPdfTexto.DeListaBlanca(TipoError, codigo) ?? ErrorGenerico}";
    }

    /// <summary>
    /// Como <c>textoDuracion</c> de la pantalla (<c>toLocaleString("es-CO", { maximumFractionDigits: 1 })</c>): «850 ms», «2,3 s» (redondeo
    /// hacia afuera, como el navegador) y punto de miles («1.234,6 s»).
    /// </summary>
    internal static string Duracion(long ms)
    {
        if (ms < 1000)
            return $"{ms.ToString(CultureInfo.InvariantCulture)} ms";
        var invariante = Math.Round(ms / 1000m, 1, MidpointRounding.AwayFromZero).ToString("#,0.#", CultureInfo.InvariantCulture);
        return string.Concat(invariante.Select(c => c switch { ',' => '.', '.' => ',', _ => c })) + " s";
    }
}
