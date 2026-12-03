using System.Globalization;
using Flit.Admin.Application.Plataforma.Mandatos;
using Flit.Admin.Domain.Plataforma.PersonaNatural;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 2) — PDF de los historiales de versiones de configuración, en tabla compacta y del más antiguo al más
/// reciente: tarifas del portal (Plataforma y OT), publicaciones del contenido de Persona Natural, versiones del formato de mandato
/// y cambios del tiempo para anular un cobro de caja. Cada uno lee la MISMA fuente que su pantalla. Nunca se imprimen
/// identificadores, huellas (sha256), el texto de la plantilla ni códigos internos: el autor va por su nombre o «Usuario».
/// </summary>
internal static class HistorialesPdfMapper
{
    public const string ModuloPlataforma = "Plataforma";

    private static readonly Dictionary<string, string> Concepto = new(StringComparer.Ordinal)
    {
        ["DERECHOS_TRANSITO"] = "Derechos de tránsito",
        ["SERVICIO_FLIT"] = "Servicio digital",
        ["CAMBIO_COLOR"] = "Cambio de color",
        ["CONVERSION_COMBUSTIBLE"] = "Conversión de combustible",
        ["CAMBIO_CARROCERIA"] = "Cambio de carrocería",
        ["ENVIO_DOCUMENTO"] = "Envío del documento",
    };

    private static readonly Dictionary<string, string> EstadoTarifa = new(StringComparer.Ordinal)
    {
        ["vigente"] = "Vigente",
        ["futura"] = "Próxima",
        ["cerrada"] = "Anterior",
    };

    // ── Tarifas ────────────────────────────────────────────────────────────

    public static string NombreArchivoTarifa(Guid id) => $"historial-tarifa-{id}";

    /// <summary>Historial de un ámbito de tarifa (concepto, tipo y organismo). Se ordena del más antiguo al más reciente.</summary>
    public static TrackingDocumento Tarifa(IReadOnlyList<TarifaPnView> versiones, string modulo)
    {
        ArgumentNullException.ThrowIfNull(versiones);
        var orden = versiones.OrderBy(v => v.VigenteDesde).ThenBy(v => v.CreadaEn).ThenBy(v => v.Id).ToList();
        var una = orden.FirstOrDefault();
        var concepto = una is null ? null : TrackingDocumentoTexto.DeListaBlanca(Concepto, una.Concepto) ?? "Cargo";
        var ficha = new List<CampoFicha>();
        TrackingDocumentoTexto.Campo(ficha, "Cargo", concepto);
        TrackingDocumentoTexto.Campo(ficha, "Trámite", una is null ? null : TrackingDocumentoTexto.Presente(una.TipoTramiteNombre) ?? "Todos los trámites");
        TrackingDocumentoTexto.Campo(ficha, "Organismo de tránsito", una is null ? null : TrackingDocumentoTexto.Presente(una.OrganismoNombre) ?? "Todos los organismos");
        ficha.Add(new CampoFicha("Versiones", TrackingDocumentoTexto.Miles(orden.Count)));

        var filas = orden.Select(v => (IReadOnlyList<string>)
        [
            Dia(v.VigenteDesde),
            v.VigenteHasta is { } h ? Dia(h) : "Sin fecha de cierre",
            Pesos(v.ValorCop),
            TrackingDocumentoTexto.DeListaBlanca(EstadoTarifa, v.Estado) ?? TrackingDocumentoTexto.Vacio,
            FlitDocumentDate.Format(v.CreadaEn),
            TrackingDocumentoTexto.Presente(v.CreadaPorNombre) ?? TrackingDocumentoTexto.Vacio,
        ]).ToList();

        return new TrackingDocumento(modulo, "Historial de la tarifa", concepto ?? "Tarifa", ficha,
        [
            new SeccionTabla("Versiones", [
                new ColumnaTabla("Vigente desde", 1f), new ColumnaTabla("Hasta", 1.1f), new ColumnaTabla("Valor", 1f),
                new ColumnaTabla("Estado", 0.8f), new ColumnaTabla("Registrada el", 1.1f), new ColumnaTabla("Registrada por", 1.4f),
            ], filas, "Esta tarifa todavía no tiene cambios registrados."),
        ]);
    }

    /// <summary>Fecha de calendario «dd/MM/yyyy» (como <c>formatFechaCalendario</c>: sin zona horaria, es un día).</summary>
    internal static string Dia(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>«$ 1.250.000», como <c>formatPesos</c> de la pantalla.</summary>
    internal static string Pesos(long valor) => $"$ {TrackingDocumentoTexto.Miles(valor)}";

    // ── Contenido de Persona Natural ───────────────────────────────────────

    public const string NombreArchivoContenido = "versiones-contenido-pn";

    public static TrackingDocumento ContenidoPn(IReadOnlyList<ResumenVersionContenidoPn> versiones)
    {
        ArgumentNullException.ThrowIfNull(versiones);
        var orden = versiones.OrderBy(v => v.Version).ToList();
        var filas = orden.Select(v => (IReadOnlyList<string>)
        [
            v.Version.ToString(CultureInfo.InvariantCulture),
            FlitDocumentDate.Format(v.PublicadoEn),
            TrackingDocumentoTexto.Miles(v.Preguntas),
            TrackingDocumentoTexto.Miles(v.Banners),
        ]).ToList();
        return new TrackingDocumento(ModuloPlataforma, "Publicaciones del contenido de Persona Natural", "Contenido del portal",
            [new CampoFicha("Publicaciones", TrackingDocumentoTexto.Miles(orden.Count))],
            [
                new SeccionTabla("Publicaciones", [
                    new ColumnaTabla("N.º", 0.6f), new ColumnaTabla("Publicada el", 1.4f), new ColumnaTabla("Preguntas", 1f), new ColumnaTabla("Banners", 1f),
                ], filas, "Todavía no se ha publicado nada."),
            ]);
    }

    // ── Formato de mandato ─────────────────────────────────────────────────

    public static string NombreArchivoFormato(string code) => $"versiones-formato-mandato-{code}";

    /// <param name="nombres">Nombres de los autores (id → nombre); sin nombre, «Usuario»; sin autor, «Sistema» (como la pantalla).</param>
    public static TrackingDocumento FormatoMandato(MandateFormatDetailView detalle, IReadOnlyDictionary<Guid, string> nombres)
    {
        ArgumentNullException.ThrowIfNull(detalle);
        ArgumentNullException.ThrowIfNull(nombres);
        var orden = detalle.Versions.OrderBy(v => v.VersionNumber).ToList();
        var ficha = new List<CampoFicha> { new("Formato", detalle.Format.Name, 2) };
        if (detalle.Format.CurrentVersion > 0)
            ficha.Add(new CampoFicha("Versión vigente", $"v{detalle.Format.CurrentVersion.ToString(CultureInfo.InvariantCulture)}"));
        ficha.Add(new CampoFicha("Versiones", TrackingDocumentoTexto.Miles(orden.Count)));
        var filas = orden.Select(v => (IReadOnlyList<string>)
        [
            $"v{v.VersionNumber.ToString(CultureInfo.InvariantCulture)}",
            v.CreatedBy is { } id ? (nombres.TryGetValue(id, out var n) ? TrackingDocumentoTexto.Presente(n) ?? "Usuario" : "Usuario") : "Sistema",
            FlitDocumentDate.Format(v.CreatedAt),
        ]).ToList();
        return new TrackingDocumento(ModuloPlataforma, "Versiones del formato de mandato", detalle.Format.Name, ficha,
            [
                new SeccionTabla("Versiones", [new ColumnaTabla("Versión", 0.7f), new ColumnaTabla("Autor", 1.6f), new ColumnaTabla("Fecha", 1.2f)],
                    filas, "Este formato aún no tiene versiones publicadas."),
            ]);
    }

    // ── Tiempo para anular un cobro de caja ────────────────────────────────

    public const string NombreArchivoCaja = "historial-anulacion-caja";

    /// <param name="cambios">Los que devuelve la pantalla (los últimos <paramref name="maximo"/>), en cualquier orden.</param>
    public static TrackingDocumento CajaAnulacion(IReadOnlyList<CambioVentanaAnulacionView> cambios, int maximo)
    {
        ArgumentNullException.ThrowIfNull(cambios);
        // Desempate explícito (MENOR 8i): la vista no trae id; minutos y actor dejan el orden estable y repetible.
        var orden = cambios.OrderBy(c => c.CambiadoEn).ThenBy(c => c.MinutosAntes).ThenBy(c => c.MinutosDespues)
            .ThenBy(c => c.ActorNombre, StringComparer.Ordinal).ToList();
        var filas = orden.Select(c => (IReadOnlyList<string>)
        [
            FlitDocumentDate.Format(c.CambiadoEn),
            TrackingDocumentoTexto.Presente(c.ActorNombre) ?? TrackingDocumentoTexto.Vacio,
            TrackingDocumentoTexto.Miles(c.MinutosAntes),
            TrackingDocumentoTexto.Miles(c.MinutosDespues),
        ]).ToList();
        var nota = orden.Count >= maximo
            ? $"Se muestran los últimos {maximo.ToString(CultureInfo.InvariantCulture)} cambios, los mismos de la pantalla."
            : null;
        return new TrackingDocumento("Portal de Persona Natural", "Historial del tiempo para anular un cobro de caja", "Tiempo para anular",
            [new CampoFicha("Cambios", TrackingDocumentoTexto.Miles(orden.Count))],
            [
                new SeccionTabla("Cambios", [
                    new ColumnaTabla("Fecha y hora", 1.2f), new ColumnaTabla("Persona", 1.8f), new ColumnaTabla("Antes (min)", 0.8f), new ColumnaTabla("Después (min)", 0.8f),
                ], filas, "Aún no se ha cambiado este tiempo.", nota),
            ]);
    }
}
