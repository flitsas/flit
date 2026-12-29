using System.Diagnostics;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.Seguimiento;
using Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.SeguimientoPdf;

/// <summary>
/// Feature B, HU 1 — PDF de seguimiento del comparendo: contenido (texto saneado, personas enmascaradas, orden, etiquetas de la
/// pantalla) y generador. Sin base de datos: <see cref="SeguimientoPdfConstructor"/> es una función pura.
/// </summary>
public sealed class SeguimientoPdfContenidoTests
{
    private static readonly byte[] PdfMagic = [0x25, 0x50, 0x44, 0x46];
    private static readonly DateTimeOffset T0 = new(2026, 10, 12, 15, 0, 0, TimeSpan.Zero); // 10:00 en Colombia
    private static readonly DateOnly Infraccion = new(2026, 9, 28);
    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    internal static EventoLinea Ev(string tipo, string descripcion, int minutos = 0, string actor = "Sistema", string nombre = "Sistema") =>
        new(Guid.CreateVersion7(), tipo, T0.AddMinutes(minutos), actor, nombre, descripcion, null, null, null);

    internal static SeguimientoDatos Datos(
        IReadOnlyList<EventoLinea>? eventos = null, IReadOnlyList<CambioDeDato>? cambios = null,
        IReadOnlyList<CambioDeConductor>? conductores = null, IReadOnlyList<IntentoCambio>? intentos = null) =>
        new("C-1234567", "ABC123", Infraccion, "SECRETARIA DISTRITAL DE MOVILIDAD · Bogotá", "SinProcesar", "GESTORA DE PRUEBA S.A.S.",
            eventos ?? [], cambios ?? [], conductores ?? [], intentos ?? []);

    /// <summary>Páginas del PDF contando los objetos <c>/Type /Page</c> (QuestPDF los escribe sin comprimir); no hay lector de PDF en este proyecto.</summary>
    private static int Paginas(byte[] pdf) =>
        Regex.Count(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![A-Za-z])");

    private static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null; // Solo local: en CI el texto se verifica con Construir().
        var dir = Directory.CreateTempSubdirectory("seguimiento-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            using var p = Process.Start(new ProcessStartInfo(exe, ["-layout", archivo, "-"]) { RedirectStandardOutput = true })!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static string TodoElTexto(SeguimientoContenido c) =>
        string.Join("\n", c.Ficha.Select(f => $"{f.Etiqueta} {f.Valor}")
            .Concat(c.Eventos.SelectMany(e => new[] { e.Titulo, e.Quien, e.Narracion, e.Detalle }.OfType<string>()))
            .Concat(c.Cambios.SelectMany(x => new[] { x.Campo, x.Antes, x.Ahora }))
            .Concat(c.Conductores.SelectMany(x => new[] { x.Origen, x.Cambio, x.Motivo, x.Quien }.OfType<string>()))
            .Concat(c.Intentos.SelectMany(x => new[] { x.Titulo, x.Estado, x.Causal }.OfType<string>())));

    // ── Orden, títulos, actores ────────────────────────────────────────────

    [Fact]
    public void LaLineaDeTiempo_VaDelMasAntiguoAlMasReciente_AunqueLleguePorOrdenInverso()
    {
        var eventos = new[] { Ev("PagoRegistrado", "Pago", 30), Ev("Ingreso", "Ingresó", 0), Ev("AvisoEnviado", "Aviso 1", 10) };

        var c = SeguimientoPdfConstructor.Construir(Datos(eventos));

        c.Eventos.Select(e => e.Titulo).Should().Equal("Ingreso", "Aviso enviado", "Pago");
        c.Eventos.Select(e => e.Fecha).Should().BeInAscendingOrder().And.StartWith("12/10/2026 10:00");
    }

    [Fact]
    public void Narracion_DiceCuantosDiasPasaronDesdeLaInfraccion_ComoLaPantalla()
    {
        FechaColombia.NarracionDesdeInfraccion(Infraccion, new DateTimeOffset(2026, 9, 28, 20, 0, 0, TimeSpan.Zero)).Should().Be("el mismo día de la infracción");
        FechaColombia.NarracionDesdeInfraccion(Infraccion, new DateTimeOffset(2026, 9, 29, 15, 0, 0, TimeSpan.Zero)).Should().Be("1 día después de la infracción");
        FechaColombia.NarracionDesdeInfraccion(Infraccion, T0).Should().Be("14 días después de la infracción");
        FechaColombia.NarracionDesdeInfraccion(new DateOnly(2022, 1, 1), T0).Should().Be("1.745 días después de la infracción");
        FechaColombia.NarracionDesdeInfraccion(Infraccion, new DateTimeOffset(2026, 9, 1, 15, 0, 0, TimeSpan.Zero)).Should().BeNull("el evento es anterior a la infracción");
        FechaColombia.NarracionDesdeInfraccion(null, T0).Should().BeNull();
        // 23:30 en Colombia del 28-sep es ya 29-sep en UTC: cuenta el día de Colombia.
        FechaColombia.NarracionDesdeInfraccion(Infraccion, new DateTimeOffset(2026, 9, 29, 4, 30, 0, TimeSpan.Zero)).Should().Be("el mismo día de la infracción");
    }

    [Theory]
    [InlineData("Scheduler", "Automático")]
    [InlineData("API de contratos", "Consulta automática")]
    [InlineData("operador@empresa.test", "operador@empresa.test")]
    public void ElNombreDelActor_SeLeeComoLaGestora_YElCorreoDelUsuarioInternoVaTalCual(string guardado, string esperado)
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("NotaManual", "Llamé al conductor", 0, "Usuario", guardado)]));

        c.Eventos.Single().Quien.Should().Be(esperado);
    }

    [Fact]
    public void ElPuntoDeCadaActor_TieneElColorDeLaPantalla()
    {
        EtiquetasSeguimiento.ColorDeActor("Usuario").Should().Be("#557eff");
        EtiquetasSeguimiento.ColorDeActor("Sistema").Should().Be("#546b7d");
        EtiquetasSeguimiento.ColorDeActor("Scheduler").Should().Be("#8b6000");
        EtiquetasSeguimiento.ColorDeActor("ApiExterna").Should().Be("#00dbd5");
        EtiquetasSeguimiento.ColorDeActor("Conductor").Should().Be("#bd3a00");
        SeguimientoPdfSvg.Fila(500, 100, true, false, "#bd3a00", 12).Should().Contain("fill=\"#bd3a00\"").And.NotContain("#1d53ff");
    }

    // ── Etiquetas: todos los tipos, y deriva contra la pantalla ────────────

    [Fact]
    public void TodosLosTiposDeEventoTienenEtiquetaEnEspanol()
    {
        foreach (var tipo in Enum.GetNames<TipoEventoTimeline>())
        {
            EtiquetasSeguimiento.Evento.Should().ContainKey(tipo);
            // Nunca un nombre técnico compuesto («DpEnvioFallido»): la etiqueta es texto en español claro.
            Regex.IsMatch(EtiquetasSeguimiento.TituloDeEvento(tipo), "[a-z][A-Z]").Should().BeFalse(tipo);
            EtiquetasSeguimiento.TituloDeEvento(tipo).Should().NotBeNullOrWhiteSpace();
        }

        EtiquetasSeguimiento.Evento.Keys.Should().BeEquivalentTo(Enum.GetNames<TipoEventoTimeline>());
        EtiquetasSeguimiento.TituloDeEvento("TipoNuevoQueNoExiste").Should().Be("Movimiento");
    }

    [Fact]
    public void LasEtiquetasNoSeDesvianDeLaPantalla_SiElArchivoDelFrontendExiste()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        FileInfo? ts = null;
        while (dir is not null && ts is null)
        {
            var candidato = Path.Combine(dir.FullName, "frontend-comparendos", "lib", "etiquetas.ts");
            if (File.Exists(candidato))
                ts = new FileInfo(candidato);
            dir = dir.Parent;
        }

        Assert.SkipWhen(ts is null, "frontend-comparendos/lib/etiquetas.ts no está en este checkout: la deriva solo se comprueba en el monorepo.");

        var texto = File.ReadAllText(ts!.FullName);
        var pantalla = Bloque(texto, "EVENTO_TIMELINE");
        pantalla.Should().NotBeEmpty();
        EtiquetasSeguimiento.Evento.Where(kv => EtiquetasSeguimiento.EnLaPantalla.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value)
            .Should().BeEquivalentTo(pantalla, "el PDF dice lo mismo que la pantalla en los tipos que la pantalla ya etiqueta");
        EtiquetasSeguimiento.EnLaPantalla.Should().BeEquivalentTo(pantalla.Keys);
        EtiquetasSeguimiento.Canal.Should().BeEquivalentTo(Bloque(texto, "CANAL", "texto"));
        EtiquetasSeguimiento.EstadoSolicitud.Should().BeEquivalentTo(Bloque(texto, "ESTADO_SOLICITUD", "texto"));
        EtiquetasSeguimiento.EstadoProceso.Should().BeEquivalentTo(Bloque(texto, "ESTADO_PROCESO", "texto"));
        Bloque(texto, "TIPO_COMUNICACION").Keys.Should().BeEquivalentTo(Enum.GetNames<TipoComunicacion>(), "sin etiqueta, el Centro de Mensajes muestra el nombre interno");
    }

    /// <summary>Lee <c>export const NOMBRE… = { Clave: "texto", … }</c> o <c>{ Clave: { texto: "…" } }</c> del etiquetas.ts.</summary>
    private static Dictionary<string, string> Bloque(string ts, string nombre, string? propiedad = null)
    {
        var inicio = ts.IndexOf($"export const {nombre}", StringComparison.Ordinal);
        inicio.Should().BeGreaterThanOrEqualTo(0, nombre);
        var cuerpo = ts[inicio..];
        cuerpo = cuerpo[(cuerpo.IndexOf('{', StringComparison.Ordinal) + 1)..];
        cuerpo = cuerpo[..cuerpo.IndexOf("\n};", StringComparison.Ordinal)];
        var regex = propiedad is null
            ? new Regex(@"(\w+):\s*""([^""]+)""")
            : new Regex(@"(\w+):\s*\{\s*" + propiedad + @":\s*""([^""]+)""");
        return regex.Matches(cuerpo).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    }

    [Theory]
    [InlineData("La consulta a la API de contratos falló: timeout 30s", "No se pudo consultar el conductor: se reintenta más tarde o se asigna a mano.")]
    [InlineData("Se usó la API de contratos", "Se usó la consulta automática")]
    [InlineData("Conductor asignado (API)", "Conductor asignado (automático)")]
    [InlineData("Recordatorio enviado por el scheduler", "Recordatorio enviado automáticamente")]
    public void TextoParaGestora_EsLaMismaTraduccionDeLaPantalla(string guardado, string esperado) =>
        EtiquetasSeguimiento.TextoParaGestora(guardado).Should().Be(esperado);

    // ── Saneo: la tecnología no se ve ──────────────────────────────────────

    [Fact]
    public void ElTextoLibreNuncaNombraLaTecnologia()
    {
        var sucios = new[]
        {
            Ev("DatosActualizados", "Validación manual simulada migrada de Kyverum por el proveedor (migración V1)", 0),
            Ev("ContraventorConsultado", "Worker: aún pendiente; webhook con JSON y timeout; HTTP 500 en la cola", 1),
            Ev("AvisoEnviado", "Enviado por el scheduler vía SMTP; outbox y polling con retry", 2),
            Ev("NotaManual", "Respuesta de la API con prompt de Anthropic y el LLM", 3),
            Ev("ContraventorAsignado", "La API de contratos asignó el conductor", 4),
        };

        var texto = TodoElTexto(SeguimientoPdfConstructor.Construir(Datos(sucios)));

        foreach (var p in SeguimientoSaneo.PalabrasProhibidas)
            texto.Should().NotContainEquivalentOf(p);
    }

    [Fact]
    public void SIMIT_SeConserva_NoEsProveedor()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("Ingreso", "Ingresó por SIMIT por NIT")]));

        c.Eventos.Single().Detalle.Should().Be("Ingresó por SIMIT por NIT");
    }

    [Theory]
    [InlineData("Manualidades S.A.S.")]
    [InlineData("Proveedora ABC S.A.S.")]
    [InlineData("Mockus")]
    [InlineData("Inmigración Ltda")]
    public void LosNombresDePersonasYCompanias_NoSeAlteran(string nombre)
    {
        var c = SeguimientoPdfConstructor.Construir(Datos(
            [Ev("NotaManual", "Nota", 0, "Usuario", nombre)],
            conductores: [new CambioDeConductor(Guid.NewGuid(), "Manual", null, null, $$"""{"nombres":"{{nombre}}"}""", nombre, T0)]));

        c.Eventos.Single().Quien.Should().Be(nombre);
        c.Conductores.Single().Quien.Should().Be(nombre);
        c.Conductores.Single().Cambio.Should().Be($"Asignado: {nombre}");
    }

    // ── Datos personales ───────────────────────────────────────────────────

    [Fact]
    public void LosCorreosDeTercerosYLosDocumentosVanEnmascarados_EnElTextoDeLosEventos()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos(
        [
            Ev("AvisoEnviado", "Aviso 1 enviado a juan.perez@dominio.com y a copia@otro.org", 0),
            Ev("ContraventorAsignado", "Conductor asignado: Juan Pérez (CC 1234567890), NIT: 900.123.456-7", 1),
        ]));

        var texto = TodoElTexto(c);
        texto.Should().Contain("ju***@dominio.com").And.Contain("co***@otro.org").And.Contain("CC ****7890").And.Contain("NIT: ****4567");
        texto.Should().NotContain("juan.perez").And.NotContain("1234567890").And.NotContain("900.123.456");
    }

    [Fact]
    public void ElHistorialDeConductor_EnmascaraElDocumento_YNoImprimeCorreoTelefonoNiDireccion()
    {
        var anterior = """{"nombres":"Ana Gómez","tipoDocumento":"CC","numeroDocumento":"52111222","correo":"ana@x.com","telefono":"3001234567","direccion":"Calle 1 # 2-3"}""";
        var nuevo = """{"nombres":"Beto Ruiz","tipoDocumento":"CE","numeroDocumento":"99887766","correo":"beto@x.com","telefono":"3109998888","direccion":"Carrera 9 # 8-7"}""";

        var c = SeguimientoPdfConstructor.Construir(Datos(conductores: [new CambioDeConductor(Guid.NewGuid(), "Manual", "Error de captura", anterior, nuevo, "Carla", T0)]));

        c.Conductores.Single().Cambio.Should().Be("Ana Gómez (CC ****1222) → Beto Ruiz (CE ****7766)");
        c.Conductores.Single().Origen.Should().Be("Asignado por un usuario");
        var texto = TodoElTexto(c);
        texto.Should().NotContain("52111222").And.NotContain("ana@x.com").And.NotContain("3001234567").And.NotContain("Calle 1").And.NotContain("beto@x.com");
    }

    [Theory]
    [InlineData("numero_documento_infractor", "900123456", "****3456")]
    [InlineData("tipo_documento_infractor", "CC", "CC")]
    [InlineData("tipo_documento", "CC 1234567", "CC ****4567")]
    [InlineData("foto_evidencia_url", "https://fuente.gov.co/fotos/abc?firma=XYZ123", "No se muestra")]
    [InlineData("enlace_documento", "http://x.co/a", "No se muestra")]
    [InlineData("correo_notificacion", "juan.perez@dominio.com", "ju***@dominio.com")]
    [InlineData("telefono_contacto", "3001234567", "No se muestra")]
    [InlineData("direccion_conductor", "Calle 1 # 2-3", "No se muestra")]
    [InlineData("direccion_infraccion", "Autopista Norte km 4", "Autopista Norte km 4")]
    [InlineData("nombre_infractor", "Manualidades S.A.S.", "Manualidades S.A.S.")]
    public void LosCambiosDeDatos_EnmascaranDocumentoYCorreo_YNoImprimenTelefono(string campo, string valor, string esperado) =>
        SeguimientoPdfConstructor.ValorDeCambio(campo, valor).Should().Be(esperado);

    [Fact]
    public void LaFicha_NoLlevaDatosPersonales_YOcultaLoVacio()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos() with { Organismo = null, Empresa = null, Placa = null });

        c.Ficha.Select(f => f.Etiqueta).Should().Equal("Comparendo", "Fecha de infracción", "Estado");
        c.Ficha.Single(f => f.Etiqueta == "Estado").Valor.Should().Be("Sin procesar");
        Construir_FichaCompleta().Select(f => f.Etiqueta).Should().Equal("Comparendo", "Placa", "Fecha de infracción", "Estado", "Organismo de tránsito", "Empresa");
    }

    private static IReadOnlyList<(string Etiqueta, string Valor)> Construir_FichaCompleta() => SeguimientoPdfConstructor.Construir(Datos()).Ficha;

    // ── Mensajes técnicos de la plataforma de correo ───────────────────────

    [Theory]
    [InlineData(
        "DpEnvioFallido",
        "No se pudo enviar el derecho de petición DP-2026-1: 550 5.1.1 <ana@x.com> User unknown; smtp; message-id <abc123@mail.srv>. Se puede reintentar con el mismo radicado.",
        "No se pudo enviar el derecho de petición DP-2026-1. El correo no pudo entregarse. Se puede reintentar con el mismo radicado.")]
    [InlineData(
        "ComunicacionEstado",
        "No se pudo enviar la solicitud de cambio de contraventor al OT: SMTP error 554 relay denied desde remitente técnico noreply@flit.srv.",
        "No se pudo enviar la solicitud de cambio de contraventor al OT. El correo no pudo entregarse.")]
    [InlineData("ComunicacionEstado", "Se abrió el correo «Aviso 1» (apertura informativa).", "Se abrió el correo «Aviso 1» (apertura informativa).")]
    // El reemplazo es SOLO del mensaje crudo de los eventos de fallo; lo demás conserva su texto.
    // El «;» y el «)» dentro del mensaje crudo no cortan el paréntesis: se consume hasta el cierre real.
    [InlineData("ComunicacionEstado", "Aviso 1 no llegó a ana@x.com (falló: 554 5.7.1 Service unavailable; rejected (policy 12); el scheduler lo reintentará).", "Aviso 1 no llegó a an***@x.com (no pudo entregarse; se reintentará automáticamente).")]
    [InlineData("ComunicacionEstado", "Aviso 3 no llegó a ana@x.com (falló: Error (550) user unknown; el scheduler lo reintentará); revisa el correo.", "Aviso 3 no llegó a an***@x.com (no pudo entregarse; se reintentará automáticamente); revisa el correo.")]
    [InlineData("DpEnvioFallido", "No se pudo enviar el derecho de petición DP-1: Error (550) user unknown. Se puede reintentar con el mismo radicado.", "No se pudo enviar el derecho de petición DP-1. El correo no pudo entregarse. Se puede reintentar con el mismo radicado.")]
    // Mensaje técnico SIN «: » en un evento de fallo: el texto entero se reemplaza.
    [InlineData("DpEnvioFallido", "550 5.1.1 user unknown", "El derecho de petición no pudo enviarse.")]
    // La red de seguridad NO adivina fallos en ComunicacionEstado: sin «(falló:» ni la plantilla del OT, el texto se conserva.
    [InlineData("ComunicacionEstado", "Se abrió el correo «Fallo del comparendo C-1234567 Tránsito y Transporte» (apertura informativa).", "Se abrió el correo «Fallo del comparendo C-1234567 Tránsito y Transporte» (apertura informativa).")]
    [InlineData("ComunicacionEstado", "Aviso 1 no llegó a transporte@x.co (rebotó: corrige el correo del conductor).", "Aviso 1 no llegó a tr***@x.co (rebotó: corrige el correo del conductor).")]
    [InlineData("ComunicacionEstado", "Aviso 1 no llegó a auth@x.co (falló: 554 5.7.1 denied; el scheduler lo reintentará).", "Aviso 1 no llegó a au***@x.co (no pudo entregarse; se reintentará automáticamente).")]
    // El radicado no se examina: «DP-2026-500» no es un código de respuesta.
    [InlineData("DpEnvioFallido", "No se pudo enviar el derecho de petición DP-2026-500: 554 5.7.1 rejected. Se puede reintentar con el mismo radicado.", "No se pudo enviar el derecho de petición DP-2026-500. El correo no pudo entregarse. Se puede reintentar con el mismo radicado.")]
    // Fallo de DP SIN la plantilla (p. ej. radicado vacío): nunca se imprime el texto crudo, aunque no traiga una marca reconocible.
    [InlineData("DpEnvioFallido", "No se pudo enviar el derecho de petición : Relay access denied", "El derecho de petición no pudo enviarse.")]
    [InlineData("DpEnvioFallido", "Connection refused por el servidor remoto. Se puede reintentar con el mismo radicado.", "El derecho de petición no pudo enviarse. Se puede reintentar con el mismo radicado.")]
    // La plantilla del OT gana aunque su mensaje traiga «(falló:».
    [InlineData("ComunicacionEstado", "No se pudo enviar la solicitud de cambio de contraventor al OT: error (falló: 550 5.1.1 user unknown) en el relay.", "No se pudo enviar la solicitud de cambio de contraventor al OT. El correo no pudo entregarse.")]
    // Textos REALES que llevan «: » sin ser un mensaje técnico: se conservan (con su motivo).
    [InlineData("ComunicacionEstado", "Se abrió el correo «Aviso 1: comparendo C-1234567» (apertura informativa).", "Se abrió el correo «Aviso 1: comparendo C-1234567» (apertura informativa).")]
    [InlineData("EvidenciaOmitida", "Documento asociado: no se envió correo al conductor. Motivo: el conductor no tiene correo registrado.", "Documento asociado: no se envió correo al conductor. Motivo: el conductor no tiene correo registrado.")]
    [InlineData("EvidenciaEnviada", "Correo con el documento del comparendo registrado para envío a ana@x.com.", "Correo con el documento del comparendo registrado para envío a an***@x.com.")]
    [InlineData("ComunicacionEstado", "Aviso 1 no llegó a juan.perez@dominio.com (falló: Connection timed out; el scheduler lo reintentará).", "Aviso 1 no llegó a ju***@dominio.com (no pudo entregarse; se reintentará automáticamente).")]
    [InlineData("ComunicacionEstado", "Aviso 1 no llegó a juan.perez@dominio.com (rebotó: corrige el correo del conductor).", "Aviso 1 no llegó a ju***@dominio.com (rebotó: corrige el correo del conductor).")]
    public void LosMensajesTecnicosDelCorreo_SeReemplazanPorTextoNeutro(string tipo, string guardado, string esperado)
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev(tipo, guardado)]));

        c.Eventos.Single().Detalle.Should().Be(esperado);
        TodoElTexto(c).Should().NotContainEquivalentOf("smtp").And.NotContainEquivalentOf("message-id").And.NotContain("550").And.NotContain("noreply");
    }

    [Theory]
    [InlineData("DocumentoConductorCargado", "Se cargó la cédula del conductor (cedula_1234567890.pdf).", "Se cargó la cédula del conductor.")]
    [InlineData("DocumentoAsociadoOcr", "Se reemplazó el documento del comparendo por el escaneado (paquete «Lote 7», archivo 1234567890-escaneo.pdf).", "Se reemplazó el documento del comparendo por el escaneado (paquete «Lote 7»).")]
    [InlineData("DocumentoConductorCargado", "Se cargó el soporte foto_1234567890.jpg del conductor", "Se cargó el soporte el archivo del conductor")]
    public void LosNombresDeArchivo_NoSeImprimen_PuedenTraerUnDocumentoPersonal(string tipo, string guardado, string esperado)
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev(tipo, guardado)]));

        c.Eventos.Single().Detalle.Should().Be(esperado);
        TodoElTexto(c).Should().NotContain("1234567890");
    }

    [Theory]
    [InlineData("Se abrió el correo «Oficio C-450 de la secretaría» (apertura informativa).")]
    [InlineData("Se abrió el correo «Aviso 503: comparendo X» (apertura informativa).")]
    public void LaAperturaDeUnCorreo_NoSeTomaPorFallo_AunqueElAsuntoTraigaUnNumeroComoUnCodigo(string texto)
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("ComunicacionEstado", texto)]));

        c.Eventos.Single().Detalle.Should().Be(texto);
    }

    [Fact]
    public void UnParentesisDesbalanceadoDentroDelMensajeCrudo_NoDejaPasarLaCola()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("ComunicacionEstado", "Aviso 1 no llegó a ana@x.com (falló: 550 5.7.1 intento 1) rechazado por la política; el scheduler lo reintentará).")]));

        c.Eventos.Single().Detalle.Should().Be("Aviso 1 no llegó a an***@x.com (no pudo entregarse; se reintentará automáticamente).");
    }

    [Fact]
    public void LasPalabrasNumeroYPlaca_NoSeTraducenEnUnTextoLibreDeActualizacion()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("DatosActualizados", "Se corrigió el numero y la placa del organismo")]));

        c.Eventos.Single().Detalle.Should().Be("Se corrigió el numero y la placa del organismo");
    }

    [Fact]
    public void LosCamposDeUnaSolaPalabra_TambienSeTraducen_PorPalabraCompleta()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("DatosActualizados", "La fuente actualizó: numero, PLACA y placas especiales.")]));

        c.Eventos.Single().Detalle.Should().Be("La fuente actualizó: Número del comparendo, Placa y placas especiales.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("___")]
    [InlineData("_")]
    public void UnCampoVacioOSoloGuionesBajos_NoLanza(string campo) =>
        SeguimientoPdfConstructor.ValorDeCambio(campo, "valor").Should().Be("valor");

    [Fact]
    public void Privacidad_ConUnTextoLargoSinArroba_NoCuesta_YUnaCorridaPatologicaFallaCerrado()
    {
        var largo = new string('a', 20_000);
        var reloj = Stopwatch.StartNew();
        Privacidad.EnTexto(largo).Should().Be(largo, "sin «@» no hay correo: el precorte lo evita");
        reloj.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(250));

        // Con un «@» al final (sin dominio) tampoco cuesta: o devuelve el texto intacto (no hay correo) o, si la revisión se pasara del
        // tiempo máximo, el texto NO se imprime (falla cerrado); nunca se queda colgado.
        reloj.Restart();
        var resultado = Privacidad.EnTexto(largo + "@");
        reloj.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        resultado.Should().BeOneOf(largo + "@", "No se muestra");
    }

    [Fact]
    public void LosNombresDeColumnaDeUnaActualizacion_SeDicenEnEspanol()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("DatosActualizados", "La fuente actualizó: numero_documento_infractor, foto_evidencia_url y valor_total.")]));

        c.Eventos.Single().Detalle.Should().Be("La fuente actualizó: Documento del infractor, Foto de evidencia y Valor total.");
    }

    [Fact]
    public void EvidenciaOmitida_NoSeFalsifica_ConservaElMotivo_Y_LaAperturaConAsuntoConDosPuntos()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos(
        [
            Ev("EvidenciaOmitida", "Documento asociado: no se envió correo al conductor. Motivo: el conductor no tiene correo registrado.", 0),
            Ev("ComunicacionEstado", "Se abrió el correo «Aviso 1: comparendo X» (apertura informativa).", 1),
        ]));

        c.Eventos[0].Detalle.Should().Contain("no se envió correo al conductor").And.Contain("Motivo: el conductor no tiene correo registrado");
        c.Eventos[0].Detalle.Should().NotContain("no pudo entregarse", "el correo no se intentó: decir que no pudo entregarse sería falso");
        c.Eventos[1].Detalle.Should().Be("Se abrió el correo «Aviso 1: comparendo X» (apertura informativa).");
    }

    [Theory]
    [InlineData("Respuesta enviada a Steve Jobs por el área comercial")]
    [InlineData("Se notificó a Distribuidora Proveedores del Norte S.A.S.")]
    [InlineData("Conductor asignado: Manuel Proveedor")]
    public void LosNombresPropiosEnElTextoDeUnMovimiento_NoSeReescriben(string texto)
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("NotaManual", texto)]));

        c.Eventos.Single().Detalle.Should().Be(texto);
    }

    [Fact]
    public void LaJergaEnMinusculas_SiSeSanea_AunqueHayaNombresPropiosEnLaMismaFrase()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("NotaManual", "Lo confirmó Steve Jobs; el proveedor respondió por webhook")]));

        c.Eventos.Single().Detalle.Should().Be("Lo confirmó Steve Jobs; el servicio externo respondió por notificación");
    }

    [Theory]
    [InlineData("documento 2024-05-01", "documento 2024-05-01")]
    [InlineData("CC 01/05/2024", "CC 01/05/2024")]
    [InlineData("documento 1234567890", "documento ****7890")]
    [InlineData("Llamar al teléfono 3001234567", "Llamar al teléfono ****4567")]
    [InlineData("celular: 300 123 4567", "celular: ****4567")]
    [InlineData("Comparendo 11001000000012345678 por $604.100", "Comparendo 11001000000012345678 por $604.100")]
    public void Privacidad_EnmascaraDocumentoYTelefonoTrasPalabraClave_NoFechasNiNumerosSueltos(string texto, string esperado) =>
        Privacidad.EnTexto(texto).Should().Be(esperado);

    [Theory]
    [InlineData("placa_monitoreada", "ABC123", "ABC123")]
    [InlineData("es_fotomulta", "true", "true")]
    [InlineData("estado_fuente", "Pendiente por proveedor manual", "Pendiente por servicio externo de revisión")]
    [InlineData("nombre_infractor", "Distribuidora Proveedores del Norte", "Distribuidora Proveedores del Norte")]
    public void ValorDeCambio_DecidePorPalabraDelCampo_YSaneaElTextoSalvoLosNombres(string campo, string valor, string esperado) =>
        SeguimientoPdfConstructor.ValorDeCambio(campo, valor).Should().Be(esperado);

    [Theory]
    [InlineData("es_fotomulta", "Es fotomulta")]
    [InlineData("codigo_infraccion", "Código de infracción")]
    [InlineData("secretaria_texto", "Secretaría")]
    [InlineData("numero_documento_infractor", "Documento del infractor")]
    [InlineData("campo_nuevo_de_la_fuente", "Campo nuevo de la fuente")]
    public void ElNombreDelCampo_SeImprimeEnEspanol_ConRespaldoNeutro(string campo, string esperado)
    {
        var fila = SeguimientoPdfConstructor.Construir(Datos(cambios: [new CambioDeDato("SimitNit", campo, "a", "b", true, T0)])).Cambios.Single();

        fila.Campo.Should().Be(esperado);
        fila.Campo.Should().NotContain("_");
    }

    [Fact]
    public void ConRegistrosEnElMismoInstante_ElOrdenEsSiempreElMismo()
    {
        var a = Guid.Parse("00000000-0000-7000-8000-000000000001");
        var b = Guid.Parse("00000000-0000-7000-8000-000000000002");
        CambioDeConductor Cond(Guid id, string nombre) => new(id, "Api", null, null, $$"""{"nombres":"{{nombre}}"}""", "Sistema", T0);
        var eventoA = new EventoLinea(a, "NotaManual", T0, "Usuario", "u", "A", null, null, null);
        var eventoB = new EventoLinea(b, "NotaManual", T0, "Usuario", "u", "B", null, null, null);

        var alRevesC = SeguimientoPdfConstructor.Construir(Datos(conductores: [Cond(b, "Beto"), Cond(a, "Ana")]));
        var alRevesE = SeguimientoPdfConstructor.Construir(Datos([eventoB, eventoA]));

        alRevesC.Conductores.Select(x => x.Cambio).Should().Equal("Asignado: Ana", "Asignado: Beto");
        alRevesE.Eventos.Select(x => x.Detalle).Should().Equal("A", "B");
    }

    [Fact]
    public void ElNombreDelUsuarioInterno_SeImprimeTalCual_DecisionExplicita()
    {
        // DECISIÓN: el actor de un movimiento hecho por un usuario es su correo, y se imprime como la pantalla (no se enmascara).
        // Los correos de TERCEROS (conductor, organismo, destinatarios) sí se enmascaran en el texto del movimiento.
        var c = SeguimientoPdfConstructor.Construir(Datos([Ev("AvisoEnviado", "Aviso enviado a ana@conductor.com", 0, "Usuario", "ana.gestora@gestora.test")]));

        c.Eventos.Single().Quien.Should().Be("ana.gestora@gestora.test");
        c.Eventos.Single().Detalle.Should().Be("Aviso enviado a an***@conductor.com");
    }

    // ── Solicitudes de cambio de contraventor ──────────────────────────────

    [Fact]
    public void LasSolicitudes_ImprimenIntentoEstadoFechasYCausal_SinArchivos()
    {
        var c = SeguimientoPdfConstructor.Construir(Datos(intentos:
        [
            new IntentoCambio(Guid.NewGuid(), 2, "RechazadoOt", "No coincide el documento, escribir a ot@secretaria.gov.co", new DateOnly(2026, 10, 20), T0.AddDays(1), T0.AddDays(8), Guid.NewGuid(), Guid.NewGuid()),
            new IntentoCambio(Guid.NewGuid(), 1, "EnvioFallido", null, null, T0, null, Guid.NewGuid(), null),
        ]));

        c.Intentos.Select(i => i.Titulo).Should().Equal("Intento 1", "Intento 2");
        c.Intentos[1].Estado.Should().Be("Rechazado OT");
        c.Intentos[1].RespuestaDelOt.Should().Be("20/10/2026");
        c.Intentos[1].Causal.Should().Contain("ot***@secretaria.gov.co");
        c.Intentos[0].Estado.Should().Be("Envío fallido");
    }

    // ── Generador ──────────────────────────────────────────────────────────

    [Fact]
    public void ElGenerador_ProduceUnPdfValido_ConLasCuatroSeccionesYSinRegistros()
    {
        var vacio = SeguimientoPdfConstructor.Construir(Datos());
        var pdf = new SeguimientoPdfGenerador().Generar(vacio, T0);

        pdf.Take(4).Should().Equal(PdfMagic);
        var texto = Pdftotext(pdf);
        Assert.SkipWhen(texto is null, "pdftotext no está instalado: el texto del PDF real solo se comprueba donde existe.");
        texto!.Should().Contain("Seguimiento del comparendo").And.Contain("Línea de tiempo").And.Contain("Cambios de datos")
            .And.Contain("Conductor").And.Contain("Solicitudes de cambio de contraventor");
        Regex.Count(texto, "Sin registros").Should().Be(4, "ninguna sección se omite: cada una sin datos dice «Sin registros»");
        texto.Should().Contain("C-1234567").And.Contain("Generado: 12/10/2026 10:00");
    }

    [Fact]
    public void ElPdfReal_TraeLaFicha_LasTarjetasEnOrdenAscendente_YLasSecciones()
    {
        var datos = Datos(
            [Ev("PagoRegistrado", "Pago registrado", 60, "Usuario", "operador@empresa.test"), Ev("Ingreso", "Ingresó por SIMIT por NIT", 0), Ev("AvisoEnviado", "Aviso 1 a ju***@x.com", 30, "Scheduler", "Scheduler")],
            [new CambioDeDato("SimitNit", "valor_total", "100", "120", true, T0)],
            [new CambioDeConductor(Guid.NewGuid(), "Api", null, null, """{"nombres":"Ana","tipoDocumento":"CC","numeroDocumento":"52111222"}""", "Consulta automática", T0)]);

        var extraido = Pdftotext(new SeguimientoPdfGenerador().Generar(SeguimientoPdfConstructor.Construir(datos), T0));
        Assert.SkipWhen(extraido is null, "pdftotext no está instalado: el texto del PDF real solo se comprueba donde existe.");
        var texto = extraido!;

        string[] enOrden = ["Comparendo", "Línea de tiempo", "Ingreso", "Aviso enviado", "Pago", "Cambios de datos", "Valor total", "Conductor", "Ana (CC ****1222)", "Solicitudes"];
        var desde = 0;
        foreach (var h in enOrden)
        {
            var pos = texto.IndexOf(h, desde, StringComparison.Ordinal);
            pos.Should().BeGreaterThanOrEqualTo(0, $"«{h}» debe aparecer después de lo anterior");
            desde = pos;
        }

        texto.Should().Contain("Automático").And.Contain("14 días después de la infracción").And.NotContain("Vigente");
    }

    [Fact]
    public void MasDeCienEventos_NoSeCortan_SaleEnVariasPaginas()
    {
        var eventos = Enumerable.Range(0, 380).Select(i => Ev("DatosActualizados", $"Cambio {i}", i)).ToList();

        var pdf = new SeguimientoPdfGenerador().Generar(SeguimientoPdfConstructor.Construir(Datos(eventos)), T0);

        Paginas(pdf).Should().BeGreaterThan(30);
        var c = SeguimientoPdfConstructor.Construir(Datos(eventos));
        c.Eventos.Should().HaveCount(380);
        c.Eventos.Select(e => e.Detalle).Distinct().Should().HaveCount(380);
    }

    [Fact]
    public void TextosPatologicos_GeneranUnPdfValido_SinExcepcion()
    {
        var generador = new SeguimientoPdfGenerador();
        var casos = new Dictionary<string, SeguimientoDatos>
        {
            ["una tarjeta con ~1 MB de texto"] = Datos([Ev("NotaManual", string.Join(" ", Enumerable.Repeat("Observación larga del operador con muchas palabras.", 20_000)))]),
            ["palabra de 20 000 caracteres"] = Datos([Ev("NotaManual", new string('a', 20_000))]),
            ["800 saltos de línea"] = Datos([Ev("NotaManual", string.Join("\n", Enumerable.Repeat("línea", 800)))]),
            ["campo cambiado de 9 000 caracteres"] = Datos(cambios: [new CambioDeDato("SimitNit", "observaciones", "x", new string('v', 9_000), true, T0)]),
            ["motivo de conductor de 5 000 caracteres"] = Datos(conductores: [new CambioDeConductor(Guid.NewGuid(), "Manual", new string('m', 5_000), null, "{}", "Ana", T0)]),
        };

        foreach (var (nombre, datos) in casos)
        {
            var pdf = generador.Generar(SeguimientoPdfConstructor.Construir(datos), T0);
            pdf.Take(4).Should().Equal(PdfMagic, nombre);
        }

        Paginas(generador.Generar(SeguimientoPdfConstructor.Construir(casos["una tarjeta con ~1 MB de texto"]), T0)).Should().BeGreaterThan(1);
    }

    // ── Muestras (solo si se piden) ────────────────────────────────────────

    // Uso manual: COMPARENDOS_PDF_OUT=/ruta dotnet test --filter Muestra → deja los PDF REALES para revisarlos a ojo.
    [Fact]
    public void Muestra_EscribeLosPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("COMPARENDOS_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con COMPARENDOS_PDF_OUT");
        Directory.CreateDirectory(dir!);
        var g = new SeguimientoPdfGenerador();
        var motivoLargo = string.Join(" ", Enumerable.Repeat(
            "El organismo de tránsito rechazó la solicitud porque el documento del conductor no coincide con el registrado en el formato y pidió corregir la información y presentarla de nuevo dentro del plazo.", 4));
        var eventos = new List<EventoLinea>
        {
            Ev("Ingreso", "Ingresó por SIMIT por NIT.", 0, "ApiExterna", "Consulta automática"),
            Ev("PlazosCalculados", "Se calcularon los plazos: caducidad 28/03/2027, prescripción 28/09/2029.", 1),
            Ev("ContraventorConsultado", "La consulta a la API de contratos falló: timeout 30s; se reintenta.", 60 * 24, "Scheduler", "Scheduler"),
            Ev("ContraventorAsignado", "Conductor asignado (API): Juan Pérez (CC 1234567890).", 60 * 25, "ApiExterna", "API de contratos"),
            Ev("AvisoEnviado", "Aviso 1 enviado a juan.perez@dominio.com con el descuento del 50 %.", 60 * 26, "Scheduler", "Scheduler"),
            Ev("ComunicacionEstado", "Se abrió el correo «Aviso 1: comparendo C-1234567» (apertura informativa).", 60 * 27),
            Ev("ComunicacionEstado", "Se abrió el correo «Fallo del comparendo C-1234567 Tránsito y Transporte» (apertura informativa).", 60 * 27 + 30),
            Ev("DpEnvioFallido", "No se pudo enviar el derecho de petición DP-2026-500: 550 5.1.1 <ot@x.gov.co> User unknown; smtp. Se puede reintentar con el mismo radicado.", 60 * 27 + 45),
            Ev("EvidenciaOmitida", "Documento asociado: no se envió correo al conductor. Motivo: el conductor no tiene correo registrado.", 60 * 28, "Usuario", "ana.gestora@gestora.test"),
            Ev("ComunicacionEstado", "Aviso 2 no llegó a juan.perez@dominio.com (falló: 554 5.7.1 Service unavailable; rejected (policy 12); el scheduler lo reintentará).", 60 * 29),
            Ev("PortalAbierto", "El conductor abrió el enlace de su portal.", 60 * 30, "Conductor", "Conductor"),
            Ev("CambioContraventorSolicitado", "Se solicitó al organismo el cambio de contraventor (intento 1).", 60 * 40, "Usuario", "ana.gestora@gestora.test"),
            Ev("ComunicacionEstado", "No se pudo enviar la solicitud de cambio de contraventor al OT: SMTP error 554 5.7.1 relay denied; message-id <x1@mail.srv>.", 60 * 41),
            Ev("CambioContraventorRechazado", motivoLargo, 60 * 90, "Usuario", "ana.gestora@gestora.test"),
            Ev("NotaManual", "Llamé al conductor y confirmó que enviará el formato corregido.", 60 * 91, "Usuario", "ana.gestora@gestora.test"),
            Ev("DpEnvioFallido", "No se pudo enviar el derecho de petición DP-2026-0042: 550 5.1.1 <ot@x.gov.co> User unknown. Se puede reintentar con el mismo radicado.", 60 * 100),
            Ev("DpEnviado", "Derecho de petición DP-2026-0042 enviado a ot***@secretaria.gov.co.", 60 * 101, "Usuario", "ana.gestora@gestora.test"),
            Ev("DpRespuestaRegistrada", "Respuesta del organismo: favorable, radicado ST-889.", 60 * 24 * 12, "Usuario", "ana.gestora@gestora.test"),
            Ev("PagoRegistrado", "Pago registrado por $604.100 (comprobante cargado).", 60 * 24 * 13, "Usuario", "ana.gestora@gestora.test"),
        };
        var cambios = new List<CambioDeDato>
        {
            new("SimitNit", "valor_total", "604100", "604100", true, T0),
            new("MunicipalPlaca", "estado_fuente", "Pendiente de pago", "Con acuerdo de pago", false, T0.AddDays(3)),
            new("SimitNit", "numero_documento_infractor", "900123456", "9001234568", true, T0.AddDays(5)),
        };
        var conductores = new List<CambioDeConductor>
        {
            new(Guid.NewGuid(), "Api", null, null, """{"nombres":"Juan Pérez","tipoDocumento":"CC","numeroDocumento":"1234567890","correo":"juan@x.com","telefono":"3001234567"}""", "API de contratos", T0.AddDays(1)),
            new(Guid.NewGuid(), "Manual", "El conductor real era otro empleado de la compañía.", """{"nombres":"Juan Pérez","tipoDocumento":"CC","numeroDocumento":"1234567890"}""", """{"nombres":"Luis Ortiz","tipoDocumento":"CC","numeroDocumento":"80123456"}""", "ana.gestora@gestora.test", T0.AddDays(6)),
        };
        var intentos = new List<IntentoCambio>
        {
            new(Guid.NewGuid(), 1, "RechazadoOt", "El documento del conductor no coincide con el registrado.", new DateOnly(2026, 11, 5), T0.AddDays(2), T0.AddDays(9), Guid.NewGuid(), Guid.NewGuid()),
            new(Guid.NewGuid(), 2, "Solicitado", null, null, T0.AddDays(10), null, Guid.NewGuid(), null),
        };

        var completo = Datos(eventos, cambios, conductores, intentos);
        File.WriteAllBytes(Path.Combine(dir!, "con-movimientos.pdf"), g.Generar(SeguimientoPdfConstructor.Construir(completo), T0.AddDays(14)));
        File.WriteAllBytes(Path.Combine(dir!, "vacio.pdf"), g.Generar(SeguimientoPdfConstructor.Construir(Datos()), T0));
        File.WriteAllBytes(Path.Combine(dir, "largo-380.pdf"), g.Generar(SeguimientoPdfConstructor.Construir(Datos(
            Enumerable.Range(0, 380).Select(i => Ev("DatosActualizados", $"Se actualizó el valor del comparendo ({i}).", i * 90)).ToList())), T0));
        File.WriteAllBytes(Path.Combine(dir, "tarjeta-enorme.pdf"), g.Generar(SeguimientoPdfConstructor.Construir(Datos(
            [Ev("Ingreso", "Ingresó."), Ev("NotaManual", string.Join(" ", Enumerable.Repeat(motivoLargo, 12)), 5, "Usuario", "ana.gestora@gestora.test"), Ev("Reactivado", "Reapareció en la fuente.", 9)])), T0));
    }
}
