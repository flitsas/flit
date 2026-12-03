using System.Globalization;
using System.Text.RegularExpressions;
using Flit.Ict.Domain.Trazabilidad;

namespace Flit.Ict.Api.Pdf;

/// <summary>
/// Feature B (Oleada 4) — PDF del trámite de la integración (pantalla <c>DetalleTramiteIct</c>): ficha, recorrido (hitos) y consultas
/// al RUNT, con las MISMAS lecturas que <c>/recorrido</c> y <c>/consultas-fuente</c>. NUNCA el log técnico (<c>/log</c>), los datos
/// revelados (<c>/datos/revelar</c>) ni la respuesta JSON de la fuente.
/// <para>
/// LISTA BLANCA: etapa, resultado, estado, nivel y tipo de consulta por diccionario. La novedad (<c>mensajeNovedad</c> /
/// <c>hito.mensaje</c>) es texto crudo de validación que puede traer un mensaje de excepción (JULES): se parte por «;» y cada
/// fragmento solo se imprime si está en el catálogo cerrado de frases que escriben los productores (SP de negocio, validador de
/// fuentes, mensajes de core-api, documentos pendientes); los demás se resumen como «otras observaciones», sin texto crudo.
/// </para>
/// </summary>
public static partial class TramiteIctPdfMapper
{
    public const string SinNovedadLegible = "El sistema registró una novedad.";

    internal static readonly IReadOnlyDictionary<string, string> Etapa = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["recibido"] = "Recibido por la integración",
        ["en_validacion_negocio"] = "Validación de negocio",
        ["en_validacion_externa"] = "Consulta a fuentes externas",
        ["borrador_creado"] = "Borrador de trámite creado",
        ["anulado"] = "Anulado",
        ["sin_avanzar"] = "Sin avanzar desde entonces",
    };

    internal static readonly IReadOnlyDictionary<string, (string Texto, bool Alerta)> Resultado = new Dictionary<string, (string, bool)>(StringComparer.Ordinal)
    {
        ["ok"] = ("Completado", false),
        ["error"] = ("Con novedad", true),
        ["espera"] = ("En espera", false),
        ["anulado"] = ("Anulado", true),
        ["pendiente"] = ("Pendiente", false),
    };

    internal static readonly IReadOnlyDictionary<string, string> Estado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["recibido"] = "Recibido",
        ["en_validacion_negocio"] = "Validando negocio",
        ["en_validacion_externa"] = "Consultando fuentes",
        ["procesado"] = "Procesado",
        ["borrador_creado"] = "Borrador creado",
        ["con_novedades"] = "Con novedades",
        ["anulado"] = "Anulado",
    };

    private static readonly Dictionary<string, string> Nivel = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MAIN"] = "Principal", ["LERE"] = "Representante legal", ["VEHI"] = "Vehículo",
    };

    private static readonly Dictionary<string, string> TipoConsulta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DRIVER"] = "Conductor", ["VEHICLE"] = "Vehículo", ["VIDEN"] = "Validación de identidad", ["VIN"] = "VIN",
    };

    /// <summary>
    /// Catálogo cerrado de fragmentos de novedad (texto exacto que escriben los productores, sin el «;») → texto para el PDF.
    /// SP de negocio (<c>05-ICT-sp-business.sql</c>), validador de fuentes (<c>ExternalSourceValidators</c>), mensajes de core-api
    /// (<c>MaterializacionNovedades.MensajeError</c>, sin el código entre paréntesis) y la nota de documentos pendientes.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> Novedad = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Ya existe un tramite activo de este tipo para la placa"] = "Ya existe un trámite activo de este tipo para la placa",
        ["Ya existe un tramite activo para el VIN"] = "Ya existe un trámite activo para el VIN",
        ["Ya existe un tramite activo para la placa"] = "Ya existe un trámite activo para la placa",
        ["buyer/document_number invalido"] = "Documento del comprador inválido",
        ["buyer/email formato invalido"] = "Correo del comprador con formato inválido",
        ["buyer/name no puede estar vacio"] = "Falta el nombre del comprador",
        ["buyer/phone excede 50 caracteres"] = "El teléfono del comprador es demasiado largo",
        ["company_manager_document no corresponde a la compania"] = "El documento del gestor no corresponde a la compañía",
        ["delivery_address no debe ir vacio"] = "Falta la dirección de entrega",
        ["legal_representative/document_number invalido"] = "Documento del representante legal inválido",
        ["lessee/document_number invalido"] = "Documento del arrendatario inválido",
        ["lessee/email formato invalido"] = "Correo del arrendatario con formato inválido",
        ["lessee/first_last_name no puede estar vacio"] = "Falta el primer apellido del arrendatario",
        ["lessee/name no puede estar vacio"] = "Falta el nombre del arrendatario",
        ["lessee/phone excede 50 caracteres"] = "El teléfono del arrendatario es demasiado largo",
        ["manager_mail vacio o invalido"] = "Correo del gestor vacío o inválido",
        ["modo prueba: sin consultar fuentes externas"] = "No se consultaron fuentes externas",
        ["plate tiene un formato errado"] = "La placa tiene un formato errado",
        ["principal_mandante/document_number invalido"] = "Documento del mandante principal inválido",
        ["related_company_company_document invalido"] = "Documento de la compañía relacionada inválido",
        ["related_company_company_name no debe estar vacio"] = "Falta el nombre de la compañía relacionada",
        ["seller/document_number invalido"] = "Documento del vendedor inválido",
        ["seller/email formato invalido"] = "Correo del vendedor con formato inválido",
        ["seller/first_last_name no puede estar vacio"] = "Falta el primer apellido del vendedor",
        ["seller/name no puede estar vacio"] = "Falta el nombre del vendedor",
        ["seller/phone excede 50 caracteres"] = "El teléfono del vendedor es demasiado largo",
        ["selling_date vacio o formato no valido (dd-mm-yyyy)"] = "Fecha de venta vacía o con formato inválido",
        ["selling_price no debe ir vacio o en cero"] = "Falta el precio de venta",
        ["traffic_secretary_code no es valido o no esta activo"] = "El organismo de tránsito no es válido o no está activo",
        ["traffic_secretary_code no esta habilitado para la compania"] = "El organismo de tránsito no está habilitado para la compañía",
        ["traffic_secretary_code corresponde a un organismo de transito que no esta operativo"] = "El organismo de tránsito no está operativo",
        ["transaction_operation invalido"] = "Operación del trámite inválida",
        ["transaction_type invalido"] = "Tipo de trámite inválido",
        ["vin tiene caracteres no validos"] = "El VIN tiene caracteres no válidos",
        ["Actor sin paz y salvo: presenta multas pendientes con los organismos de tránsito"] = "Actor sin paz y salvo: presenta multas pendientes con los organismos de tránsito",
        ["El actor presenta multas pendientes; el organismo de tránsito no aprobará la solicitud hasta resolverlas (paz y salvo)"] = "El actor presenta multas pendientes; el organismo de tránsito no aprobará la solicitud hasta resolverlas (paz y salvo)",
        ["El actor tiene sanciones o medidas correctivas activas (RNMC)"] = "El actor tiene sanciones o medidas correctivas activas (RNMC)",
        ["No se pudo verificar el vehículo en el RUNT (el traspaso requiere un vehículo registrado)"] = "No se pudo verificar el vehículo en el RUNT (el traspaso requiere un vehículo registrado)",
        ["Revisión técnico-mecánica (RTM) no vigente"] = "Revisión técnico-mecánica (RTM) no vigente",
        ["SOAT no vigente"] = "SOAT no vigente",
        ["El organismo de tránsito del vehículo según el RUNT no está activo o no está habilitado para la compañía"] = "El organismo de tránsito del vehículo según el RUNT no está activo o no está habilitado para la compañía",
        ["El organismo de tránsito no está habilitado para la compañía"] = "El organismo de tránsito no está habilitado para la compañía",
        ["El organismo de tránsito no está habilitado u operativo para este tipo de trámite"] = "El organismo de tránsito no está habilitado u operativo para este tipo de trámite",
        ["La compañía u organismo de tránsito no está activo"] = "La compañía u organismo de tránsito no está activo",
        ["La red del organismo de tránsito no está activa"] = "La red del organismo de tránsito no está activa",
        ["La placa enviada no pertenece al rango asignado por el organismo de tránsito a la compañía o ya no está disponible"] = "La placa enviada no pertenece al rango asignado por el organismo de tránsito a la compañía o ya no está disponible",
        ["No se pudo validar la placa del rango porque no se conoce el organismo de tránsito del trámite"] = "No se pudo validar la placa del rango porque no se conoce el organismo de tránsito del trámite",
        ["No se ha procesado porque no se han terminado de cargar los documentos adjuntos."] = NotasRecorrido.DocumentosPendientes,
        ["No se ha procesado porque no se han terminado de cargar los documentos adjuntos"] = NotasRecorrido.DocumentosPendientes,
    };

    /// <summary>
    /// Avisos de «borrador creado en FLIT con novedades» (<c>MaterializacionNovedades.Mensaje</c>): «prefijo: TEXTO (código), código2…»,
    /// con textos que pueden llevar «;» adentro. Texto exacto del productor → texto del PDF (sin el código).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> AvisoBorrador = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["La carrocería enviada no corresponde al catálogo para la clase del vehículo consultado; el gestor debe elegirla"] =
            "La carrocería enviada no corresponde al catálogo para la clase del vehículo; el gestor debe elegirla",
        ["El color enviado no corresponde al catálogo de colores; el gestor debe elegirlo"] =
            "El color enviado no corresponde al catálogo de colores; el gestor debe elegirlo",
        ["El combustible enviado no tiene equivalencia en el catálogo; el gestor debe elegirlo"] =
            "El combustible enviado no tiene equivalencia en el catálogo; el gestor debe elegirlo",
        ["El vehículo no tiene carrocería registrada en el RUNT; el cambio de carrocería no aplica y no se incluyó en el trámite"] =
            "El vehículo no tiene carrocería registrada en el RUNT; el cambio de carrocería no aplica y no se incluyó en el trámite",
    };

    public const string BorradorConNovedades = "El borrador se creó con novedades";

    private static readonly KeyValuePair<string, string>[] ConPuntoYComa = [.. Novedad.Where(n => n.Key.Contains(';', StringComparison.Ordinal))];

    public static string NombreArchivo(long numero) => $"tramite-ict-{numero.ToString(CultureInfo.InvariantCulture)}";

    public static DocumentoPdf Mapear(RecorridoTramite r, IReadOnlyList<ConsultaFuente> consultas)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(consultas);
        var numero = r.Numero.ToString(CultureInfo.InvariantCulture);
        var ficha = new List<CampoFicha> { new("Trámite", numero) };
        DocumentoPdfTexto.Campo(ficha, "Estado", DocumentoPdfTexto.DeListaBlanca(Estado, r.Estado));
        DocumentoPdfTexto.Campo(ficha, "Placa", r.Placa);
        DocumentoPdfTexto.Campo(ficha, "Tipo de trámite", r.TipoTramite, 2);
        DocumentoPdfTexto.Campo(ficha, "VIN", r.Vin);
        DocumentoPdfTexto.Campo(ficha, "Operación", r.Operacion, 2);
        DocumentoPdfTexto.Campo(ficha, "Referencia del cliente", Referencia(r.ReferenciaCliente));
        DocumentoPdfTexto.Campo(ficha, "Compañía", r.Compania, 2);
        DocumentoPdfTexto.Campo(ficha, "Organismo de tránsito", Organismo(r.OrganismoTransito, r.CodigoOrganismoTransito), 2);
        DocumentoPdfTexto.Campo(ficha, "Tiempo total", Duracion(r.Tiempos.SegundosTotal));
        DocumentoPdfTexto.Campo(ficha, "Hasta activar", Duracion(r.Tiempos.SegundosHastaActivar));
        DocumentoPdfTexto.Campo(ficha, "Hasta crear el borrador", Duracion(r.Tiempos.SegundosHastaCrearBorrador));

        var tarjetas = r.Hitos.Select(Tarjeta).ToList();
        var filas = consultas.Select(c => (IReadOnlyList<string>)
        [
            DocumentoPdfTexto.DeListaBlanca(Nivel, c.NivelActor) ?? "Sin especificar",
            DocumentoPdfTexto.DeListaBlanca(TipoConsulta, c.TipoConsulta) ?? "Sin especificar",
            Identificador(c),
            c.Consultada ? "Sí" : "No",
            c.Valida ? "Sí" : "No",
            c.Intentos.ToString(CultureInfo.InvariantCulture),
            FechaColombia.FechaHora(Utc(c.CreadaEn)),
        ]).ToList();
        var vacioConsultas = r.Estado is "recibido" or "en_validacion_negocio"
            ? "Este trámite todavía no ha llegado a la etapa de consulta a fuentes externas."
            : "El trámite pasó por esta etapa, pero no quedó registrada ninguna consulta a fuentes externas.";

        return new DocumentoPdf("Integración ICT", "Trámite de la integración", $"Trámite {numero}", ficha,
        [
            new SeccionLinea("Recorrido", tarjetas, "Sin registros"),
            new SeccionTabla("Consultas al RUNT", [
                // Anchos para que ningún encabezado se parta a mitad de palabra en Carta («Consultada», «Intentos», «Registrada»).
                new ColumnaTabla("Nivel", 1.0f), new ColumnaTabla("Consulta", 1.1f), new ColumnaTabla("Documento o placa", 1.3f),
                new ColumnaTabla("Consultada", 1.05f), new ColumnaTabla("Válida", 0.7f), new ColumnaTabla("Intentos", 0.85f), new ColumnaTabla("Registrada", 1.2f),
            ], filas, vacioConsultas, "Las respuestas de la fuente no se incluyen en este documento."),
        ]);
    }

    public static TarjetaPdf Tarjeta(HitoTrazabilidad h)
    {
        var campos = new List<CampoTarjeta>();
        DocumentoPdfTexto.Campo(campos, "Fecha y hora", h.Ocurrido is { } o ? FechaColombia.FechaHora(Utc(o)) : "Sin registrar");
        DocumentoPdfTexto.Campo(campos, "Duración", Duracion(h.SegundosDesdeAnterior) is { } d ? (h.EsTramoMasLento ? $"{d} · el tramo más lento" : d) : null);
        DocumentoPdfTexto.Campo(campos, "Novedad", NovedadLegible(h.Mensaje));
        var (marca, alerta) = DocumentoPdfTexto.Presente(h.Resultado) is { } c && Resultado.TryGetValue(c, out var res) ? res : ("Sin clasificar", false);
        return new TarjetaPdf(DocumentoPdfTexto.DeListaBlanca(Etapa, h.Etapa) ?? "Etapa del recorrido", campos, marca, alerta, alerta ? "#bd3a00" : "#546b7d");
    }

    /// <summary>
    /// La novedad por catálogo cerrado: cada fragmento (separado por «;») conocido con su texto; el fallo de fuentes externas con
    /// su prefijo y sin el mensaje de la excepción; los demás se cuentan como «otras observaciones». Sin fragmentos conocidos:
    /// <see cref="SinNovedadLegible"/>. Vacío: <c>null</c>.
    /// </summary>
    public static string? NovedadLegible(string? mensaje)
    {
        if (DocumentoPdfTexto.Presente(mensaje) is not { } m)
            return null;
        var texto = Prefijos().Replace(m, "");
        var conocidos = new List<string>();
        var otros = 0;
        // Aviso de borrador creado con novedades (MENOR 8ag): se reconoce ANTES de partir por «;», porque sus textos llevan «;» y sus
        // partes van unidas por «, ». Los códigos sin texto (p. ej. «actors_warning:…») se cuentan como observaciones, nunca crudos.
        if (BorradorPrefijo().Match(texto) is { Success: true } borrador)
        {
            conocidos.Add(BorradorConNovedades);
            texto = texto.Remove(borrador.Index, borrador.Length);
            foreach (var (clave, valor) in AvisoBorrador)
            {
                var conCodigo = new Regex(Regex.Escape(clave) + @"\s*(\([a-z_]+:[a-z_]+\))?", RegexOptions.None, TimeSpan.FromMilliseconds(250));
                if (conCodigo.IsMatch(texto))
                {
                    conocidos.Add(valor);
                    texto = conCodigo.Replace(texto, "");
                }
            }

            otros += CodigoAviso().Count(texto);
            texto = CodigoAviso().Replace(texto, "");
            texto = string.Join(";", texto.Split(';').Select(f => f.Trim().Trim(',').Trim()));
        }

        // Las frases del catálogo que llevan «;» adentro (la advertencia de multas pendientes) se reconocen antes de partir.
        foreach (var (clave, valor) in ConPuntoYComa)
        {
            if (texto.Contains(clave, StringComparison.OrdinalIgnoreCase))
            {
                conocidos.Add(valor.TrimEnd('.'));
                texto = texto.Replace(clave, "", StringComparison.OrdinalIgnoreCase);
            }
        }

        foreach (var fragmento in texto.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // Primero el fragmento completo (p. ej. «… activas (RNMC)» es la frase exacta del validador); solo si no está, sin el código
            // de core-api entre paréntesis («… (network_inactive)», «… (OT_NOT_AUTHORIZED_FOR_TYPE)») (REX).
            var sinCodigo = CodigoFinal().Replace(fragmento, "").Trim();
            if (Novedad.TryGetValue(fragmento, out var legible) || Novedad.TryGetValue(sinCodigo, out legible))
                conocidos.Add(legible.TrimEnd('.'));
            else if (FuentesNoDisponibles().Match(sinCodigo) is { Success: true } f)
                conocidos.Add($"Las fuentes externas no estuvieron disponibles tras {f.Groups["n"].Value} intentos");
            else
                otros++;
        }

        var lista = conocidos.Distinct().ToList();
        if (otros > 0 && lista.Count > 0)
            lista.Add(otros == 1 ? "otra observación" : $"{otros.ToString(CultureInfo.InvariantCulture)} observaciones más");
        // Unidas por «;», las frases que siguen a la primera van en minúscula, salvo una sigla al inicio («SOAT», «RTM», «VIN»).
        return lista.Count == 0 ? SinNovedadLegible : string.Join("; ", lista.Select((f, i) => i == 0 ? f : EnMinuscula(f))) + ".";
    }

    private static string EnMinuscula(string frase)
    {
        var primera = frase.Split(' ', 2)[0];
        var esSigla = primera.Length > 1 && primera.All(c => !char.IsLetter(c) || char.IsUpper(c));
        return esSigla || frase.Length == 0 ? frase : char.ToLowerInvariant(frase[0]) + frase[1..];
    }

    /// <summary>
    /// El identificador de la consulta tal como lo trae la pantalla: la placa y el VIN completos a propósito (la ficha también los
    /// muestra); un documento ya viene enmascarado y, por si no, se le ocultan las cifras largas (REX).
    /// </summary>
    public static string Identificador(ConsultaFuente c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var esVehiculo = string.Equals(c.TipoConsulta, "VEHICLE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.TipoConsulta, "VIN", StringComparison.OrdinalIgnoreCase);
        return (esVehiculo ? DocumentoPdfTexto.Presente(c.Identificador) : DocumentoPdfTexto.SinCifrasLargas(c.Identificador)) ?? DocumentoPdfTexto.Vacio;
    }

    /// <summary>La referencia la pone el cliente (texto libre): saneada, con cifras largas ocultas y recortada.</summary>
    public static string? Referencia(string? referencia)
    {
        if (DocumentoPdfTexto.SinCifrasLargas(Privacidad.EnTexto(referencia)) is not { } r)
            return null;
        var limpio = PdfSaneo.Limpio(r);
        return DocumentoPdfTexto.Presente(limpio is { Length: > 80 } l ? l[..80] + "…" : limpio);
    }

    private static string? Organismo(string? nombre, string? codigo) =>
        DocumentoPdfTexto.Presente(nombre) is { } n ? (DocumentoPdfTexto.Presente(codigo) is { } c ? $"{n} ({c})" : n) : null;

    /// <summary>Como <c>formatearDuracion</c> de la pantalla: «45 s», «4 min 25 s», «4 h 12 min», «2 d 3 h».</summary>
    public static string? Duracion(long? segundos)
    {
        if (segundos is not { } s || s < 0)
            return null;
        if (s < 60)
            return $"{s} s";
        if (s < 3600)
            return s % 60 == 0 ? $"{s / 60} min" : $"{s / 60} min {s % 60} s";
        if (s < 86400)
            return (s % 3600) / 60 == 0 ? $"{s / 3600} h" : $"{s / 3600} h {(s % 3600) / 60} min";
        return (s % 86400) / 3600 == 0 ? $"{s / 86400} d" : $"{s / 86400} d {(s % 86400) / 3600} h";
    }

    private static DateTimeOffset Utc(DateTime d) => new(DateTime.SpecifyKind(d, d.Kind == DateTimeKind.Local ? DateTimeKind.Local : DateTimeKind.Utc));

    [GeneratedRegex(@"CON NOVEDADES (VALIDANDO REGLAS DE NEGOCIO|EN FUENTES EXTERNAS)\s*:\s*", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex Prefijos();

    [GeneratedRegex(@"\s*\([a-zA-Z_]+\)\s*$", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex CodigoFinal();

    [GeneratedRegex(@"borrador creado en FLIT con novedades:\s*", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 250)]
    private static partial Regex BorradorPrefijo();

    [GeneratedRegex(@"\b[a-z]+_warning:[a-z_]+\b", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex CodigoAviso();

    [GeneratedRegex(@"^Fuentes externas no disponibles tras (?<n>\d+) intentos", RegexOptions.None, matchTimeoutMilliseconds: 250)]
    private static partial Regex FuentesNoDisponibles();
}
