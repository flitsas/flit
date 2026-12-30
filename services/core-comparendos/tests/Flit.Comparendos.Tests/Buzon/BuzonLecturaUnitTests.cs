using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Buzon;

/// <summary>Épica #14915 (HUs #15038, #15040, #15042): lector simulado, clasificación, filtros de adjuntos y lector real con un HTTP falso.</summary>
public sealed class BuzonLecturaUnitTests
{
    internal static byte[] Pdf(string texto = "hola") => Encoding.ASCII.GetBytes($"%PDF-1.4\n1 0 obj\n<< /T ({texto}) >>\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n");

    private static MensajeBuzon Mensaje(string remitente, string asunto, string? cuerpo = null) =>
        new("<m@x>", remitente, asunto, DateTimeOffset.UnixEpoch, cuerpo, []);

    private static readonly ClasificadorReglas Clasificador = new(new OpcionesBuzon());

    // ---------- Muestras y buzón simulado ----------

    [Fact]
    public async Task Las_muestras_se_clasifican_como_se_espera()
    {
        var buzon = BuzonSimulado.DesdeMuestrasIncrustadas();
        var lectura = await buzon.LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Mensajes.Should().HaveCount(7);
        var porId = lectura.Mensajes.ToDictionary(m => m.MessageId, m => Clasificador.Clasificar(m));
        porId["<muestra-01-itagui@flit.test>"].Should().Be(ClasificacionCorreo.AcuseRadicacion, "«Recibimos tu solicitud» con el radicado");
        porId["<muestra-02-itagui@flit.test>"].Should().Be(ClasificacionCorreo.EnEstudio, "la PQRSDF fue actualizada (cambio de tipo)");
        porId["<muestra-03-medellin@flit.test>"].Should().Be(ClasificacionCorreo.AcuseRadicacion, "número de verificación de la radicación");
        porId["<muestra-04-girardota@flit.test>"].Should().Be(ClasificacionCorreo.AcuseRadicacion, "radicación exitosa");
        porId["<muestra-05-medellin@flit.test>"].Should().Be(ClasificacionCorreo.RespuestaFondo, "«da respuesta a su radicado»");
        porId["<muestra-06-dmarc-pass@flit.test>"].Should().Be(ClasificacionCorreo.RespuestaFondo);
        porId["<muestra-07-dmarc-fail@flit.test>"].Should().Be(ClasificacionCorreo.RespuestaFondo, "la suplantación se ve igual: la distingue la autenticación");
    }

    [Fact]
    public async Task Las_muestras_no_traen_datos_personales_de_las_originales()
    {
        var lectura = await BuzonSimulado.DesdeMuestrasIncrustadas().LeerNuevosAsync(null, TestContext.Current.CancellationToken);
        var todo = string.Join("\n", lectura.Mensajes.Select(m => $"{m.Remitente} {m.Asunto} {m.Cuerpo}")).ToLowerInvariant();

        todo.Should().NotContain("gmail.com").And.NotContain("@flitsas.com>").And.NotContain("token=");
        lectura.Mensajes.Should().OnlyContain(m => m.Cuerpo!.Contains("[Muestra ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task El_simulado_lee_por_cursor_y_entrega_el_pdf_adjunto()
    {
        var buzon = BuzonSimulado.DesdeMuestrasIncrustadas();
        var ct = TestContext.Current.CancellationToken;

        var primera = await buzon.LeerNuevosAsync(null, ct);
        var segunda = await buzon.LeerNuevosAsync(primera.Cursor, ct);

        primera.Cursor.Should().Be("7");
        segunda.Mensajes.Should().BeEmpty();
        segunda.Cursor.Should().Be("7");
        primera.Mensajes.Select(m => m.RecibidoEn).Should().BeInAscendingOrder();

        var conPdf = primera.Mensajes.Single(m => m.MessageId == "<muestra-01-itagui@flit.test>");
        conPdf.Adjuntos.Should().ContainSingle();
        conPdf.Remitente.Should().Be("webmaster@itagui.gov.co");
        var bytes = await buzon.DescargarAdjuntoAsync(conPdf.MessageId, conPdf.Adjuntos[0].IdEnBuzon, ct);
        FiltroAdjuntos.MotivoContenido(bytes).Should().BeNull();
        FiltroAdjuntos.MotivoPrevio(conPdf.Adjuntos[0]).Should().BeNull();
    }

    [Fact]
    public async Task El_simulado_lee_la_autenticacion_del_servidor_receptor_y_null_en_las_muestras_sin_ella()
    {
        var lectura = await BuzonSimulado.DesdeMuestrasIncrustadas().LeerNuevosAsync(null, TestContext.Current.CancellationToken);
        var porId = lectura.Mensajes.ToDictionary(m => m.MessageId);

        porId["<muestra-06-dmarc-pass@flit.test>"].AutenticacionRemitente.Should().Contain("dmarc=pass").And.Contain("header.from=movilidad.ejemplo.gov.co");
        porId["<muestra-07-dmarc-fail@flit.test>"].AutenticacionRemitente.Should().StartWith("spf=fail").And.Contain("dmarc=fail")
            .And.NotContain("atacante", "la cabecera de más abajo la puso quien envió el correo");
        lectura.Mensajes.Where(m => m.MessageId.Contains("dmarc", StringComparison.Ordinal) is false)
            .Should().OnlyContain(m => m.AutenticacionRemitente == null);
    }

    [Fact]
    public async Task Sin_credenciales_el_buzon_no_esta_conectado_y_no_lee_nada()
    {
        var buzon = new BuzonNoConectado();
        buzon.Conectado.Should().BeFalse();
        (await buzon.LeerNuevosAsync("x", TestContext.Current.CancellationToken)).Mensajes.Should().BeEmpty();
        new OpcionesBuzon { TenantId = "t", ClientId = "c", Buzon = "pruebas@flitsas.com" }.TieneCredenciales.Should().BeFalse();
        new OpcionesBuzon { TenantId = "t", ClientId = "c", ClientSecret = "s", Buzon = "pruebas@flitsas.com" }.TieneCredenciales.Should().BeTrue();
        new OpcionesBuzon { TenantId = "t", ClientId = "c", ClientSecret = "s" }.TieneCredenciales.Should().BeFalse("HU #15050: sin dirección del buzón no se conecta");
        new OpcionesBuzon().Buzon.Should().BeEmpty("los valores por defecto van vacíos");
    }

    // ---------- HU #15050: configuración por ambiente ----------

    private static IBuzonCorreo BuzonRegistrado(Dictionary<string, string?> valores, bool simulacion = false)
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(valores).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddBuzon(configuracion, simulacion);
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IBuzonCorreo>();
    }

    private static Dictionary<string, string?> Credenciales(string buzon, bool? produccion = null)
    {
        var d = new Dictionary<string, string?>
        {
            ["Comparendos:Buzon:TenantId"] = "t", ["Comparendos:Buzon:ClientId"] = "c", ["Comparendos:Buzon:ClientSecret"] = "s", ["Comparendos:Buzon:Buzon"] = buzon,
        };
        if (produccion is { } p)
            d["Comparendos:Buzon:Produccion"] = p ? "true" : "false";
        return d;
    }

    [Fact]
    public void Dev_y_QA_no_leen_el_buzon_de_produccion_sin_la_marca()
    {
        BuzonRegistrado(Credenciales("tramitesvehiculos@flitsas.com")).Should().BeOfType<BuzonNoConectado>();
        BuzonRegistrado(Credenciales("TramitesVehiculos@FlitSAS.com ", produccion: false)).Should().BeOfType<BuzonNoConectado>();
        BuzonRegistrado(Credenciales("tramitesvehiculos@flitsas.com", produccion: true)).Should().BeOfType<BuzonGraph>("solo PDN lleva la marca");
        BuzonRegistrado(Credenciales("pruebas-buzon@flitsas.com")).Should().BeOfType<BuzonGraph>("QA/DEV leen su buzón de pruebas");
    }

    [Fact]
    public void QA_y_DEV_leen_el_buzon_real_solo_con_SoloRemitentes()
    {
        var conLista = Credenciales("tramitesvehiculos@flitsas.com");
        conLista["Comparendos:Buzon:SoloRemitentes:0"] = "samuel.cardenas@flitsas.com";
        BuzonRegistrado(conLista).Should().BeOfType<BuzonGraph>();
        var listaVacia = Credenciales("tramitesvehiculos@flitsas.com");
        listaVacia["Comparendos:Buzon:SoloRemitentes:0"] = " ";
        BuzonRegistrado(listaVacia).Should().BeOfType<BuzonNoConectado>("una lista en blanco no cuenta");
    }

    [Fact]
    public void Con_SoloRemitentes_solo_el_probador_no_es_ruido_y_sin_lista_flitsas_sigue_siendo_ruido()
    {
        var qa = new ClasificadorReglas(new OpcionesBuzon { SoloRemitentes = ["samuel.cardenas@flitsas.com"] });
        MensajeBuzon M(string de, string asunto, string cuerpo) => new($"<{Guid.NewGuid():N}@x>", de, asunto, DateTimeOffset.UtcNow, cuerpo, []);
        qa.Clasificar(M("pqrs@medellin.gov.co", "Respuesta a su derecho de petición", "Se da respuesta de fondo")).Should().Be(ClasificacionCorreo.Ruido);
        qa.Clasificar(M("Samuel.Cardenas@flitsas.com", "RE: DP", "Se da respuesta de fondo")).Should().Be(ClasificacionCorreo.RespuestaFondo);
        qa.Clasificar(M("samuel.cardenas@flitsas.com", "Trámite FT1-0000123", "hola")).Should().Be(ClasificacionCorreo.Otro, "el probador no pasa por los filtros de ruido");
        qa.Clasificar(M("otro@flitsas.com", "RE: DP", "Se da respuesta de fondo")).Should().Be(ClasificacionCorreo.Ruido);
        var pdn = new ClasificadorReglas(new OpcionesBuzon());
        pdn.Clasificar(M("samuel.cardenas@flitsas.com", "RE: DP", "Se da respuesta de fondo")).Should().Be(ClasificacionCorreo.Ruido, "en PDN una respuesta de prueba nunca entra");
    }

    [Fact]
    public void Sin_configuracion_queda_no_conectado_o_simulado_en_local()
    {
        BuzonRegistrado(new()).Should().BeOfType<BuzonNoConectado>();
        BuzonRegistrado(new(), simulacion: true).Should().BeOfType<BuzonSimulado>();
        BuzonRegistrado(new Dictionary<string, string?> { ["Comparendos:Buzon:TenantId"] = "t", ["Comparendos:Buzon:ClientId"] = "c", ["Comparendos:Buzon:ClientSecret"] = "s" })
            .Should().BeOfType<BuzonNoConectado>("sin dirección del buzón");
    }

    // ---------- Clasificación por reglas ----------

    [Theory]
    [InlineData("MAILER-DAEMON@correo.test", "Undeliverable: Derecho de petición", ClasificacionCorreo.AcuseEntrega)]
    [InlineData("postmaster@transito.gov.co", "Entregado: Derecho de petición FT-1", ClasificacionCorreo.AcuseEntrega)]
    [InlineData("organismo@transito.gov.co", "Leído: Derecho de petición", ClasificacionCorreo.AcuseEntrega)]
    [InlineData("asesor@flitsas.com", "Radicado de su petición", ClasificacionCorreo.Ruido)]
    [InlineData("cliente@empresa.test", "Trámite FT1-0000927 traspaso", ClasificacionCorreo.Ruido)]
    [InlineData("boletin@tienda.test", "Ofertas de la semana", ClasificacionCorreo.Ruido)]
    [InlineData("postmaster@correo.test", "Undeliverable: Trámite FT1-0000927", ClasificacionCorreo.Ruido)]
    [InlineData("organismo@transito.gov.co", "Leído: Trámite FT2-0000745", ClasificacionCorreo.Ruido)]
    [InlineData("pqr@movilidad.test", "Comparendo 123: su caso", ClasificacionCorreo.Otro)]
    [InlineData("contacto@municipio.gov.co", "Saludo", ClasificacionCorreo.Otro)]
    public void Clasifica_avisos_del_servidor_ruido_y_otros(string remitente, string asunto, ClasificacionCorreo esperado) =>
        Clasificador.Clasificar(Mensaje(remitente, asunto)).Should().Be(esperado);

    [Fact]
    public void El_ruido_de_V1_gana_al_aviso_del_servidor_aunque_el_tramite_venga_en_el_cuerpo()
    {
        var rebote = Mensaje("MAILER-DAEMON@correo.test", "Undeliverable: Notificación", "No se pudo entregar su mensaje sobre el trámite FT1-0000927.");
        Clasificador.Clasificar(rebote).Should().Be(ClasificacionCorreo.Ruido);
    }

    /// <summary>
    /// Un acuse y una decisión pueden usar las mismas palabras. Si las hay, lo lee una persona: ni pasa por acuse (nadie lo vería) ni por
    /// respuesta (impediría insistir).
    /// </summary>
    [Theory]
    [InlineData("el comparendo 123 se\narchivó.", true)]
    [InlineData("el comparendo 123 fue archivado por caducidad.", true)]
    [InlineData("la solicitud sobre el comparendo 123 se niega.", true)]
    [InlineData("no se accede a lo solicitado frente al comparendo 123.", true)]
    [InlineData("no es procedente acceder a lo que pide.", true)]
    [InlineData("se decreta la prescripción del comparendo 123.", true)]
    [InlineData("se declara probada la caducidad del comparendo 123.", true)]
    [InlineData("se ordena el archivo del comparendo 123.", true)]
    [InlineData("si en un mes no aporta los documentos, se archiva la solicitud.", true)]
    [InlineData("para conocer el estado se accede a su solicitud con ese número.", true)]
    [InlineData("los datos personales se archivan según la Ley 1581.", true)]
    [InlineData("si el conductor se niega a firmar el comparendo, lo firma un testigo.", true)]
    [InlineData("se archivará si no la completa en diez días.", false)]
    [InlineData("al portal se accede con su usuario.", false)]
    [InlineData("la entidad se exonera de cualquier responsabilidad por virus.", false)]
    [InlineData("usted solicita que se archive el comparendo 123 y se revoque la sanción.", false)]
    public void Un_acuse_que_parece_decidir_lo_lee_una_persona(string cuerpo, bool dudoso)
    {
        var mensaje = Mensaje("pqr@movilidad.test", "Comparendo 123", $"Su petición quedó con el número de radicado 20261234: {cuerpo}");
        var esperado = dudoso ? ClasificacionCorreo.Otro : ClasificacionCorreo.AcuseRadicacion;
        Clasificador.Clasificar(mensaje).Should().Be(esperado);
        new ClasificadorReglas(new OpcionesBuzon { SoloRemitentes = ["pqr@movilidad.test"] }).Clasificar(mensaje).Should().Be(esperado, "DEV y QA leen igual");
    }

    [Theory]
    [InlineData("Hemos recibido su correo.\n> El término para resolverlo venció el 4 de enero sin respuesta de fondo respecto del comparendo 123.", ClasificacionCorreo.AcuseRadicacion)]
    [InlineData("Hemos recibido su correo.\n> El término venció sin respuesta\n> de fondo respecto del comparendo 123.", ClasificacionCorreo.AcuseRadicacion)]
    [InlineData("En relación con su insistencia, en la que afirma que la petición sigue sin respuesta de fondo, ya fue atendida con el oficio 2026-55. Número de radicado 123.", ClasificacionCorreo.RespuestaFondo)]
    [InlineData("Esta es la respuesta de fondo.\n> El término venció sin respuesta de fondo respecto del comparendo 123.", ClasificacionCorreo.RespuestaFondo)]
    public void Nuestra_insistencia_citada_no_es_una_respuesta(string cuerpo, ClasificacionCorreo esperado) =>
        Clasificador.Clasificar(Mensaje("pqr@movilidad.test", "RE: Insistencia", cuerpo)).Should().Be(esperado);

    [Fact]
    public void Una_respuesta_de_fondo_gana_a_las_palabras_de_radicacion()
    {
        var m = Mensaje("respuestas@transito.gov.co", "Respuesta radicado 2025-1",
            "En respuesta a su petición con número de radicado 2025-1 le informamos que se decretó la prescripción.");
        Clasificador.Clasificar(m).Should().Be(ClasificacionCorreo.RespuestaFondo);
    }

    [Theory]
    [InlineData("tramitesvehiculos@rentingcolombia.com", "Respuesta a su petición", "Se da respuesta de fondo")]
    [InlineData("avisos@otra.com", "Información sobre la fotomulta N° 05001000000012345678 asociada al vehículo con placa ABC123", "Hola")]
    [InlineData("avisos@otra.com", "Segundo aviso fotomulta N° 0500100000001234 asociada al vehículo con placa ABC123", "Hola")]
    [InlineData("avisos@otra.com", "Recordatorio pago fotomulta N° 0500100000001234", "Hola")]
    [InlineData("avisos@otra.com", "Último aviso de fotomulta", "Hola")]
    public void Los_avisos_de_fotomulta_a_conductores_son_ruido_por_defecto(string remitente, string asunto, string cuerpo) =>
        Clasificador.Clasificar(new MensajeBuzon($"<{Guid.NewGuid():N}@x>", remitente, asunto, DateTimeOffset.UtcNow, cuerpo, [])).Should().Be(ClasificacionCorreo.Ruido);

    [Fact]
    public void Una_respuesta_del_organismo_que_menciona_la_fotomulta_no_es_ruido()
    {
        var m = new MensajeBuzon("<r@x>", "pqrs@medellin.gov.co", "Respuesta a su derecho de petición sobre la fotomulta N° 0500100000001234", DateTimeOffset.UtcNow,
            "En respuesta a su petición, se resuelve de fondo.", []);
        Clasificador.Clasificar(m).Should().Be(ClasificacionCorreo.RespuestaFondo);
        Clasificador.Clasificar(m with { Asunto = "RE: Segundo aviso fotomulta N° 0500100000001234" }).Should().Be(ClasificacionCorreo.RespuestaFondo,
            "solo el asunto que EMPIEZA con la plantilla es ruido");
    }

    [Fact]
    public void Una_expresion_de_ruido_que_se_pasa_del_tiempo_no_tumba_la_lectura()
    {
        var lenta = new ClasificadorReglas(new OpcionesBuzon { AsuntosRuido = [@"^(a+)+$"] });
        var m = new MensajeBuzon("<l@x>", "pqrs@medellin.gov.co", new string('a', 40) + "!", DateTimeOffset.UtcNow, "Se da respuesta de fondo.", []);
        lenta.Clasificar(m).Should().Be(ClasificacionCorreo.RespuestaFondo);
    }

    [Fact]
    public void El_ruido_se_puede_configurar_por_direccion_y_asunto()
    {
        var clasificador = new ClasificadorReglas(new OpcionesBuzon { RemitentesRuido = ["v1@otro.test"], AsuntosRuido = [@"^\[V1\]"] });
        clasificador.Clasificar(Mensaje("v1@otro.test", "Petición radicada")).Should().Be(ClasificacionCorreo.Ruido);
        clasificador.Clasificar(Mensaje("x@transito.gov.co", "[V1] petición")).Should().Be(ClasificacionCorreo.Ruido);
        clasificador.Clasificar(Mensaje("asesor@flitsas.com", "Petición radicada")).Should().NotBe(ClasificacionCorreo.Ruido, "la lista por defecto se reemplazó");
    }

    // ---------- Filtros de adjuntos (JULES) ----------

    [Theory]
    [InlineData("respuesta.pdf", "application/pdf", 1000, null)]
    [InlineData("RESPUESTA.PDF", "application/octet-stream", 1000, null)]
    [InlineData("respuesta.zip", "application/zip", 1000, "tipo-prohibido")]
    [InlineData("reenviado.eml", "message/rfc822", 1000, "tipo-prohibido")]
    [InlineData("correo.msg", "application/vnd.ms-outlook", 1000, "tipo-prohibido")]
    [InlineData("foto.jpg", "image/jpeg", 1000, "no-pdf")]
    [InlineData("disfrazado.pdf", "text/html", 1000, "no-pdf")]
    [InlineData("grande.pdf", "application/pdf", FiltroAdjuntos.MaximoBytes + 1, "muy-grande")]
    public void Filtra_adjuntos_antes_de_descargar(string nombre, string tipo, long tamano, string? motivo) =>
        FiltroAdjuntos.MotivoPrevio(new AdjuntoBuzon("1|1", nombre, tipo, tamano)).Should().Be(motivo);

    [Fact]
    public void Filtra_adjuntos_por_su_contenido()
    {
        FiltroAdjuntos.MotivoContenido(Pdf()).Should().BeNull();
        FiltroAdjuntos.MotivoContenido(Array.Empty<byte>()).Should().Be("vacio");
        FiltroAdjuntos.MotivoContenido("PK\u0003\u0004 zip disfrazado"u8).Should().Be("firma-no-pdf");
        FiltroAdjuntos.MotivoContenido("<html>%PDF-</html>"u8.ToArray().Concat(new byte[2000]).ToArray()).Should().BeNull("la firma está dentro de los primeros 1024 bytes");
        FiltroAdjuntos.MotivoContenido(new byte[1100].Concat("%PDF-1.4"u8.ToArray()).ToArray()).Should().Be("firma-no-pdf");
        FiltroAdjuntos.MotivoContenido(Encoding.ASCII.GetBytes("%PDF-1.7\ntrailer << /Encrypt 5 0 R >>")).Should().Be("cifrado");
        FiltroAdjuntos.MotivoContenido(Encoding.ASCII.GetBytes("%PDF-1.7\n<< /Type /EmbeddedFile >>")).Should().Be("contenido-activo");
        FiltroAdjuntos.MotivoContenido(Encoding.ASCII.GetBytes("%PDF-1.7\n<< /S /JavaScript /JS (app.alert(1)) >>")).Should().Be("contenido-activo");
        FiltroAdjuntos.MotivoContenido(Encoding.ASCII.GetBytes("%PDF-1.7\n<< /S /Launch /F (x.exe) >>")).Should().Be("contenido-activo");
        var grande = new byte[FiltroAdjuntos.MaximoBytes + 1];
        "%PDF-"u8.CopyTo(grande);
        FiltroAdjuntos.MotivoContenido(grande).Should().Be("muy-grande");
    }

    [Fact]
    public void El_nombre_guardado_no_trae_rutas_ni_caracteres_raros()
    {
        FiltroAdjuntos.NombreSeguro("../../etc/passwd.pdf").Should().Be("passwd.pdf");
        FiltroAdjuntos.NombreSeguro("a\u0000b?.pdf").Should().Be("a_b_.pdf");
        FiltroAdjuntos.NombreSeguro("").Should().Be("adjunto.pdf");
        FiltroAdjuntos.NombreSeguro("factura\u202Efdp.exe").Should().Be("factura_fdp.exe", "U+202E invierte el texto en pantalla");
        FiltroAdjuntos.NombreSeguro(new string('x', 400) + ".pdf").Should().HaveLength(255).And.EndWith(".pdf");
    }

    // ---------- Lector real con HTTP falso ----------

    private const string Base = "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/";

    private static BuzonGraph Graph(HttpFalso http, OpcionesBuzon? opciones = null) =>
        new(new HttpClient(http), new TokenGraph(TimeProvider.System),
            opciones ?? new OpcionesBuzon { TenantId = "tenant", ClientId = "cliente", ClientSecret = "secreto", Buzon = "tramitesvehiculos@flitsas.com", EsperaReintentoMs = 1 }, TimeProvider.System);

    /// <summary>
    /// Buzón de prueba: bandeja (6), Archivo con la subcarpeta «Avisos Renting», y las excluidas por nombre conocido (Enviados,
    /// No deseado con 4.608 y Eliminados con una carpeta borrada adentro).
    /// </summary>
    private static void Carpetas(HttpFalso http)
    {
        http.Responder("mailFolders/sentitems?", """{ "id": "F-SENT", "displayName": "Elementos enviados" }""");
        http.Responder("mailFolders/drafts?", """{ "id": "F-DRAFT", "displayName": "Borradores" }""");
        http.Responder("mailFolders/deleteditems?", """{ "id": "F-DEL", "displayName": "Elementos eliminados" }""");
        http.Responder("mailFolders/junkemail?", """{ "id": "F-JUNK", "displayName": "Correo no deseado" }""");
        http.Responder("mailFolders?$select=", """
            { "value": [
                { "id": "F-INBOX", "displayName": "Bandeja de entrada", "childFolderCount": 0, "totalItemCount": 6 },
                { "id": "F-ARCH", "displayName": "Archivo", "childFolderCount": 1, "totalItemCount": 193 },
                { "id": "F-SENT", "displayName": "Elementos enviados", "childFolderCount": 0, "totalItemCount": 50 },
                { "id": "F-JUNK", "displayName": "Correo no deseado", "childFolderCount": 0, "totalItemCount": 4608 },
                { "id": "F-DEL", "displayName": "Elementos eliminados", "childFolderCount": 1, "totalItemCount": 10 }
              ] }
            """);
        http.Responder("mailFolders/F-ARCH/childFolders?", """{ "value": [ { "id": "F-RENT", "displayName": "Avisos Renting", "childFolderCount": 0, "totalItemCount": 3 } ] }""");
        http.Responder("mailFolders/F-DEL/childFolders?", """{ "value": [ { "id": "F-BORRADA", "displayName": "Carpeta borrada", "childFolderCount": 0, "totalItemCount": 2 } ] }""");
        foreach (var id in new[] { "F-INBOX", "F-ARCH", "F-RENT" })
            http.Responder($"mailFolders/{id}/messages?", """{ "value": [] }""");
    }

    private static string Cursor(string desde) => System.Text.Json.JsonSerializer.Serialize(new { desde });

    /// <summary>
    /// Instante reciente, siempre posterior al arranque sin cursor (hoy menos los días iniciales).
    /// Un literal fijo queda detrás de esa ventana en cuanto pasa el reloj y la marca no avanza.
    /// </summary>
    private static DateTimeOffset Reciente(int horasAtras)
    {
        var t = DateTimeOffset.UtcNow.AddHours(-horasAtras);
        return new DateTimeOffset(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, TimeSpan.Zero);
    }

    private static string Iso(DateTimeOffset instante) =>
        instante.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task El_real_lee_solo_las_carpetas_que_se_leen_por_paginas_y_solo_con_GET()
    {
        var http = new HttpFalso();
        Carpetas(http);
        var recibidoBandeja = Reciente(2);
        var recibidoRenting = Reciente(1);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [
                { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "Radicación exitosa", "receivedDateTime": "«bandeja»",
                  "from": { "emailAddress": { "address": "pqr@transito.gov.co", "name": "PQR" } }, "body": { "content": "texto" }, "hasAttachments": true }
              ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages?$skiptoken=p2" }
            """.Replace("«bandeja»", Iso(recibidoBandeja), StringComparison.Ordinal));
        http.Responder("mailFolders/F-INBOX/messages?$skiptoken=p2", """{ "value": [] }""");
        http.Responder("mailFolders/F-RENT/messages?", """
            { "value": [ { "id": "CCC", "internetMessageId": "<dos@org>", "subject": "Respuesta", "receivedDateTime": "«renting»",
                           "from": { "emailAddress": { "address": "otro@transito.gov.co" } }, "hasAttachments": false } ] }
            """.Replace("«renting»", Iso(recibidoRenting), StringComparison.Ordinal));
        http.Responder("messages/AAA/attachments?", """
            { "value": [
                { "@odata.type": "#microsoft.graph.fileAttachment", "id": "AT1", "name": "respuesta.pdf", "contentType": "application/pdf", "size": 1234, "isInline": false },
                { "@odata.type": "#microsoft.graph.fileAttachment", "id": "AT2", "name": "logo.png", "contentType": "image/png", "size": 10, "isInline": true },
                { "@odata.type": "#microsoft.graph.itemAttachment", "id": "AT3", "name": "reenviado", "size": 99, "isInline": false }
              ] }
            """);
        http.Responder("attachments/AT1/$value", Pdf());

        var buzon = Graph(http);
        var lectura = await buzon.LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Mensajes.Select(m => (m.MessageId, m.Carpeta)).Should().Equal(("<uno@org>", "Bandeja de entrada"), ("<dos@org>", "Avisos Renting"));
        lectura.Excluidos.Should().BeEquivalentTo(new Dictionary<string, int> { ["Elementos enviados"] = 50, ["Correo no deseado"] = 4608, ["Elementos eliminados"] = 12 },
            "las excluidas solo se cuentan con el total de la carpeta (la borrada suma a Eliminados)");
        lectura.Pendiente.Should().BeFalse();
        BuzonGraph.LeerCursor(lectura.Cursor)!.Desde.Should().Be(recibidoRenting, "la marca es el correo más reciente visto");
        var uno = lectura.Mensajes[0];
        uno.Adjuntos.Should().ContainSingle().Which.IdEnBuzon.Should().Be("AAA|AT1");
        (await buzon.DescargarAdjuntoAsync(uno.MessageId, uno.Adjuntos[0].IdEnBuzon, TestContext.Current.CancellationToken)).Should().Equal(Pdf());

        http.Pedidos.Where(p => p.Url.StartsWith("https://graph.microsoft.com/", StringComparison.Ordinal))
            .Should().OnlyContain(p => p.Metodo == "GET", "el buzón lo comparte V1: nunca se mueve, marca ni borra");
        foreach (var excluida in new[] { "F-SENT", "F-JUNK", "F-DEL", "F-BORRADA" })
            http.Pedidos.Should().NotContain(p => p.Url.Contains($"mailFolders/{excluida}/messages", StringComparison.Ordinal), "ronda 4: las excluidas no se recorren");
        foreach (var conocida in BuzonGraph.CarpetasExcluidas)
            http.Pedidos.Should().Contain(p => p.Url.StartsWith(Base + "mailFolders/" + conocida + "?", StringComparison.Ordinal), "se resuelven por nombre conocido, no por texto");
        http.Pedidos.First(p => p.Url.Contains("mailFolders/F-INBOX/messages?", StringComparison.Ordinal)).Url
            .Should().Contain("receivedDateTime+ge+").And.Contain("$orderby=receivedDateTime+asc");
    }

    [Fact]
    public async Task La_marca_solo_avanza_hasta_donde_todas_las_carpetas_quedaron_al_dia_y_se_repite_el_solape()
    {
        var http = new HttpFalso();
        Carpetas(http);
        // La bandeja trae más páginas de las que caben en una lectura; Archivo termina con un correo más nuevo.
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [ { "id": "A", "internetMessageId": "<a@x>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages?$skiptoken=p2" }
            """);
        http.Responder("mailFolders/F-ARCH/messages?", """{ "value": [ { "id": "B", "internetMessageId": "<b@x>", "subject": "s", "receivedDateTime": "2026-12-12T09:00:00Z", "hasAttachments": false } ] }""");
        var buzon = Graph(http, new OpcionesBuzon { TenantId = "t", ClientId = "c", ClientSecret = "s", PaginasPorLectura = 1, Buzon = "tramitesvehiculos@flitsas.com", SolapeMinutos = 60 });
        var ct = TestContext.Current.CancellationToken;

        var primera = await buzon.LeerNuevosAsync(Cursor("2026-12-09T00:00:00Z"), ct);

        primera.Pendiente.Should().BeTrue();
        primera.Mensajes.Select(m => m.MessageId).Should().BeEquivalentTo("<a@x>", "<b@x>");
        BuzonGraph.LeerCursor(primera.Cursor)!.Desde.Should().Be(DateTimeOffset.Parse("2026-12-10T15:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            "la bandeja no terminó: la marca no pasa de lo que se leyó en ella, aunque Archivo llegó más lejos");
        http.Pedidos.Should().NotContain(p => p.Url.Contains("$skiptoken=p2", StringComparison.Ordinal), "el tope es por carpeta y por lectura");
        http.Pedidos.First(p => p.Url.Contains("mailFolders/F-INBOX/messages?", StringComparison.Ordinal)).Url.Should().Contain("ge+2026-12-08T23:00:00Z", "repite el solape");

        await buzon.LeerNuevosAsync(primera.Cursor, ct);
        http.Pedidos.Last(p => p.Url.Contains("mailFolders/F-INBOX/messages?$select", StringComparison.Ordinal)).Url
            .Should().Contain("ge+2026-12-10T14:00:00Z", "sigue desde lo ya leído menos el solape: avanza aunque nunca termine");
    }

    [Fact]
    public async Task Una_rafaga_dentro_del_solape_no_deja_la_marca_quieta()
    {
        var http = new HttpFalso();
        Carpetas(http);
        // Tres páginas con fecha anterior a la marca (dentro del solape) y una cuarta más nueva: con tope 1 igual se llega.
        const string ruta = "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages";
        string Pagina(string id, string fecha, string? siguiente)
        {
            var valor = new { id, internetMessageId = $"<{id}@x>", subject = "s", receivedDateTime = fecha, hasAttachments = false };
            return siguiente is null
                ? System.Text.Json.JsonSerializer.Serialize(new { value = new[] { valor } })
                : System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["value"] = new[] { valor }, ["@odata.nextLink"] = $"{ruta}?$skiptoken={siguiente}" });
        }
        http.Responder("mailFolders/F-INBOX/messages?$select", Pagina("p1", "2026-12-10T11:10:00Z", "s2"));
        http.Responder("$skiptoken=s2", Pagina("p2", "2026-12-10T11:20:00Z", "s3"));
        http.Responder("$skiptoken=s3", Pagina("p3", "2026-12-10T11:30:00Z", "s4"));
        http.Responder("$skiptoken=s4", Pagina("p4", "2026-12-10T12:30:00Z", "s5"));
        http.Responder("$skiptoken=s5", Pagina("p5", "2026-12-10T12:40:00Z", null));
        var buzon = Graph(http, new OpcionesBuzon { TenantId = "t", ClientId = "c", ClientSecret = "s", PaginasPorLectura = 1, Buzon = "tramitesvehiculos@flitsas.com", SolapeMinutos = 60 });

        var lectura = await buzon.LeerNuevosAsync(Cursor("2026-12-10T12:00:00Z"), TestContext.Current.CancellationToken);

        lectura.Mensajes.Select(m => m.MessageId).Should().Equal("<p1@x>", "<p2@x>", "<p3@x>", "<p4@x>");
        BuzonGraph.LeerCursor(lectura.Cursor)!.Desde.Should().Be(DateTimeOffset.Parse("2026-12-10T12:30:00Z", System.Globalization.CultureInfo.InvariantCulture), "la marca avanza");
        http.Pedidos.Should().NotContain(p => p.Url.Contains("$skiptoken=s5", StringComparison.Ordinal), "el tope cuenta desde que se pasa la marca");
    }

    [Fact]
    public async Task El_listado_de_carpetas_sigue_sus_paginas()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders?$select=", """
            { "value": [ { "id": "F-INBOX", "displayName": "Bandeja de entrada", "childFolderCount": 0, "totalItemCount": 6 } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders?$skiptoken=c2" }
            """);
        http.Responder("mailFolders?$skiptoken=c2", """{ "value": [ { "id": "F-251", "displayName": "Carpeta 251", "childFolderCount": 0, "totalItemCount": 1 } ] }""");
        http.Responder("mailFolders/F-251/messages?", """{ "value": [ { "id": "Z", "internetMessageId": "<z@x>", "subject": "s", "receivedDateTime": "2026-12-10T12:30:00Z", "hasAttachments": false } ] }""");

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Mensajes.Should().ContainSingle().Which.Carpeta.Should().Be("Carpeta 251");
    }

    [Fact]
    public async Task Un_cursor_viejo_o_sin_desde_vuelve_a_la_ventana_inicial_y_una_pagina_a_otra_ruta_no_se_sigue()
    {
        var http = new HttpFalso();
        Carpetas(http);
        var ct = TestContext.Current.CancellationToken;
        await Graph(http).LeerNuevosAsync("https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=viejo", ct);
        http.Pedidos.Last(p => p.Url.Contains("mailFolders/F-INBOX/messages?", StringComparison.Ordinal)).Url
            .Should().Contain($"ge+{DateTimeOffset.UtcNow.AddDays(-7):yyyy-MM-dd}", "un cursor delta de antes vuelve a la ventana inicial de 7 días");
        BuzonGraph.LeerCursor("{}").Should().BeNull("sin «desde» no se lee desde el año 1");
        BuzonGraph.LeerCursor("""{"pagina":"x"}""").Should().BeNull();

        const string consulta = "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages?$filter=x";
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages?$skiptoken=2", consulta).Should().BeTrue();
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/0000-guid/mailFolders('AAMkAD=')/messages?$skiptoken=2", consulta).Should().BeTrue("ronda 5: la API reescribe el usuario y la carpeta con sus ids");
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/messages?$skiptoken=2", consulta).Should().BeFalse("no es una carpeta");
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users('0000-guid')/mailFolders('AAMkAD=')/messages?$skip=50", consulta).Should().BeTrue("GIA: forma canónica de la API");
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users(%270000-guid%27)/mailFolders(%27AAMkAD%3D%27)/messages?$skip=50", consulta).Should().BeTrue("con %27");
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users('0000-guid')/mailFolders('AAMk')/childFolders?$skip=1", consulta, BuzonGraph.TipoEnlace.Carpetas).Should().BeTrue();
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users('gerente@flitsas.com')/mailFolders('AAMk')/messages", consulta).Should().BeFalse("otro buzón por dirección");
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/g/mailFolders/F/messages/F2/attachments", consulta).Should().BeFalse();
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/g/mailFolders/F/childFolders?$skiptoken=1", consulta, BuzonGraph.TipoEnlace.Carpetas).Should().BeTrue();
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/g/mailFolders?$skiptoken=1", consulta, BuzonGraph.TipoEnlace.Carpetas).Should().BeTrue();
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/g/mailFolders/F/messages", consulta, BuzonGraph.TipoEnlace.Carpetas).Should().BeFalse();
        BuzonGraph.SiguienteValido("https://graph.microsoft.com/v1.0/users/gerente%40flitsas.com/mailFolders/F-INBOX/messages", consulta).Should().BeFalse("otro buzón");
        BuzonGraph.SiguienteValido("https://atacante.test/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages", consulta).Should().BeFalse();
        BuzonGraph.SiguienteValido("http://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages", consulta).Should().BeFalse();
        BuzonGraph.SiguienteValido("https://u:p@graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/F-INBOX/messages", consulta).Should().BeFalse();

        var otra = new HttpFalso();
        Carpetas(otra);
        otra.Responder("mailFolders/F-INBOX/messages?", """{ "value": [], "@odata.nextLink": "https://atacante.test/v1.0/users/g/mailFolders/F/messages?$skiptoken=x" }""");
        var lectura = await Graph(otra).LeerNuevosAsync(null, ct);
        lectura.Fallas.Should().ContainSingle().Which.Should().Contain("enlace de página con forma inesperada", "ronda 5: no tumba la lectura; queda el diagnóstico");
        otra.Pedidos.Should().NotContain(p => p.Url.Contains("atacante", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Correos_y_carpetas_con_datos_nulos_o_de_otra_forma_no_tumban_la_lectura()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders?$select=", """
            { "value": [
                { "id": "F-INBOX", "displayName": "Bandeja de entrada", "childFolderCount": "x", "totalItemCount": null },
                { "id": "F-BUSQ", "displayName": null, "@odata.type": "#microsoft.graph.mailSearchFolder" },
                { "displayName": "sin id" },
                "no es un objeto"
              ] }
            """);
        http.Responder("mailFolders/F-BUSQ/messages?", """{ "value": null }""");
        var recibido = Reciente(1);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [
                { "id": "A", "internetMessageId": "<a@x>", "subject": null, "receivedDateTime": null, "from": null, "body": "texto", "hasAttachments": "sí" },
                { "id": "B", "internetMessageId": "<b@x>", "receivedDateTime": "«recibido»", "from": { "emailAddress": null } },
                { "id": "C", "internetMessageId": "<c@x>", "receivedDateTime": 12345, "from": { "emailAddress": { "address": null } } },
                42
              ] }
            """.Replace("«recibido»", Iso(recibido), StringComparison.Ordinal));
        http.Responder("messages/A?$select=internetMessageHeaders", """{ "internetMessageHeaders": [ null, { "name": 1, "value": [] } ] }""");

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Fallas.Should().BeEmpty();
        lectura.Mensajes.Select(m => (m.MessageId, m.Remitente)).Should().BeEquivalentTo(new[] { ("<a@x>", ""), ("<b@x>", ""), ("<c@x>", "") },
            "sin «from», con «emailAddress» nulo o con «address» nulo cuentan como «sin remitente»; lo que no es objeto se ignora");
        lectura.Mensajes.Single(m => m.MessageId == "<a@x>").Adjuntos.Should().BeEmpty();
        BuzonGraph.LeerCursor(lectura.Cursor)!.Desde.Should().Be(recibido);
    }

    [Fact]
    public async Task Un_429_o_5xx_a_mitad_se_reintenta_y_si_sigue_la_carpeta_queda_incompleta_sin_tumbar_las_demas()
    {
        var http = new HttpFalso();
        Carpetas(http);
        const string p2 = "https://graph.microsoft.com/v1.0/users/0000-guid/mailFolders('AAMkINBOX')/messages?$skiptoken=p2";
        http.Responder("mailFolders/F-INBOX/messages?", $$"""
            { "value": [ { "id": "A", "internetMessageId": "<a@x>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false } ],
              "@odata.nextLink": "{{p2}}" }
            """);
        http.Responder("$skiptoken=p2", "{}", HttpStatusCode.ServiceUnavailable);
        http.Responder("mailFolders/F-ARCH/messages?", """{ "value": [ { "id": "B", "internetMessageId": "<b@x>", "subject": "s", "receivedDateTime": "2026-12-12T09:00:00Z", "hasAttachments": false } ] }""");
        http.ResponderUnaVez("mailFolders/F-ARCH/messages?", "{}", HttpStatusCode.TooManyRequests);

        var lectura = await Graph(http).LeerNuevosAsync(Cursor("2026-12-09T00:00:00Z"), TestContext.Current.CancellationToken);

        lectura.Mensajes.Select(m => m.MessageId).Should().BeEquivalentTo("<a@x>", "<b@x>");
        http.Pedidos.Count(p => p.Url.Contains("$skiptoken=p2", StringComparison.Ordinal)).Should().Be(BuzonGraph.MaxReintentos + 1);
        lectura.Fallas.Should().ContainSingle().Which.Should().Be("El buzón respondió 503 en users/{buzón}/mailFolders/{id}/messages (página siguiente).");
        lectura.Fallas[0].Should().NotContain("tramitesvehiculos").And.NotContain("AAMk");
        lectura.Pendiente.Should().BeTrue();
        BuzonGraph.LeerCursor(lectura.Cursor)!.Desde.Should().Be(DateTimeOffset.Parse("2026-12-10T15:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            "la marca no pasa de la carpeta que falló, aunque Archivo llegó más lejos");
    }

    [Fact]
    public async Task Una_pagina_siguiente_a_otro_usuario_o_a_una_carpeta_excluida_no_se_sigue()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [], "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/guid-buzon/mailFolders/F-INBOX/messages?$skiptoken=a" }
            """);
        http.Responder("$skiptoken=a", """
            { "value": [], "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/guid-OTRO/mailFolders/F-INBOX/messages?$skiptoken=b" }
            """);
        http.Responder("mailFolders/F-ARCH/messages?", """
            { "value": [], "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/guid-buzon/mailFolders('F-JUNK')/messages?$skiptoken=c" }
            """);

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Fallas.Should().HaveCount(2).And.Contain(f => f.StartsWith("enlace de página a otro usuario", StringComparison.Ordinal))
            .And.Contain(f => f.StartsWith("enlace de página a una carpeta excluida", StringComparison.Ordinal));
        http.Pedidos.Should().NotContain(p => p.Url.Contains("$skiptoken=b", StringComparison.Ordinal) || p.Url.Contains("$skiptoken=c", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Las_paginas_en_forma_canonica_se_siguen_en_mensajes_y_en_el_listado_de_carpetas()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders?$select=", """
            { "value": [ { "id": "F-INBOX", "displayName": "Bandeja de entrada", "childFolderCount": 0, "totalItemCount": 6 } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users('guid-buzon')/mailFolders?$skip=1" }
            """);
        http.Responder("mailFolders?$skip=1", """{ "value": [ { "id": "F-ARCH", "displayName": "Archivo", "childFolderCount": 0, "totalItemCount": 1 } ] }""");
        var recibidoPrimero = Reciente(2);
        var recibidoSegundo = Reciente(1);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [ { "id": "A", "internetMessageId": "<a@x>", "subject": "s", "receivedDateTime": "«primero»", "hasAttachments": false } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users('guid-buzon')/mailFolders('F-INBOX')/messages?$skip=50" }
            """.Replace("«primero»", Iso(recibidoPrimero), StringComparison.Ordinal));
        http.Responder("messages?$skip=50", """{ "value": [ { "id": "B", "internetMessageId": "<b@x>", "subject": "s", "receivedDateTime": "«segundo»", "hasAttachments": false } ] }"""
            .Replace("«segundo»", Iso(recibidoSegundo), StringComparison.Ordinal));
        http.Responder("mailFolders/F-ARCH/messages?", """{ "value": [] }""");

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Fallas.Should().BeEmpty();
        lectura.Pendiente.Should().BeFalse();
        lectura.Mensajes.Select(m => m.MessageId).Should().Equal("<a@x>", "<b@x>");
        BuzonGraph.LeerCursor(lectura.Cursor)!.Desde.Should().Be(recibidoSegundo, "la marca avanza");
    }

    [Fact]
    public async Task Un_mensaje_que_ya_no_existe_no_corta_la_carpeta()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [ { "id": "A", "internetMessageId": "<a@x>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": true },
                         { "id": "B", "internetMessageId": "<b@x>", "subject": "s", "receivedDateTime": "2026-12-11T15:00:00Z", "hasAttachments": false } ] }
            """);
        http.Responder("messages/A/attachments?", "{}", HttpStatusCode.NotFound);
        http.Responder("messages/A?$select=internetMessageHeaders", "{}", HttpStatusCode.NotFound);

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Fallas.Should().BeEmpty();
        lectura.Mensajes.Select(m => m.MessageId).Should().Equal("<a@x>", "<b@x>");
        lectura.Mensajes[0].Adjuntos.Should().BeEmpty();
    }

    [Fact]
    public async Task Por_mensaje_no_se_reintenta_la_carpeta_queda_incompleta()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """{ "value": [ { "id": "A", "internetMessageId": "<a@x>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": true } ] }""");
        http.Responder("messages/A/attachments?", "{}", HttpStatusCode.TooManyRequests);

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        http.Pedidos.Count(p => p.Url.Contains("messages/A/attachments", StringComparison.Ordinal)).Should().Be(1);
        lectura.Fallas.Should().ContainSingle().Which.Should().StartWith("El buzón respondió 429 en users/{buzón}/messages/");
        lectura.Pendiente.Should().BeTrue();
    }

    [Fact]
    public async Task Una_carpeta_que_falla_tres_lecturas_seguidas_deja_de_frenar_la_marca()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", "{}", HttpStatusCode.Forbidden);
        http.Responder("mailFolders/F-ARCH/messages?", """{ "value": [ { "id": "B", "internetMessageId": "<b@x>", "subject": "s", "receivedDateTime": "2026-12-12T09:00:00Z", "hasAttachments": false } ] }""");
        var buzon = Graph(http);
        var ct = TestContext.Current.CancellationToken;
        var inicio = DateTimeOffset.Parse("2026-12-09T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

        var l1 = await buzon.LeerNuevosAsync(Cursor("2026-12-09T00:00:00Z"), ct);
        var l2 = await buzon.LeerNuevosAsync(l1.Cursor, ct);
        BuzonGraph.LeerCursor(l2.Cursor)!.Desde.Should().Be(inicio, "dos fallas seguidas: todavía se espera a la carpeta");
        l2.CarpetasSaltadas.Should().Be(0);

        var l3 = await buzon.LeerNuevosAsync(l2.Cursor, ct);
        l3.CarpetasSaltadas.Should().Be(1);
        l3.Fallas.Should().ContainSingle().Which.Should().StartWith("una carpeta falla desde hace 3 lecturas seguidas y ya no frena el avance; correos de esa carpeta pueden quedar sin leer (El buzón respondió 403");
        BuzonGraph.LeerCursor(l3.Cursor)!.Desde.Should().Be(DateTimeOffset.Parse("2026-12-12T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "las demás siguen");
        BuzonGraph.LeerCursor(l3.Cursor)!.Fallas.Should().ContainKey("F-INBOX");
    }

    [Theory]
    [InlineData("tramitesvehiculos@rentingcolombia.com", "Respuesta a su petición")]
    [InlineData("avisos@otra.com", "Segundo aviso fotomulta N° 0500100000001234")]
    [InlineData("v1@flitsas.com", "Trámite FT1-0000123")]
    [InlineData("pqrs@medellin.gov.co", "Respuesta a su derecho de petición")]
    [InlineData("postmaster@flitsas.com", "Undeliverable: Derecho de petición")]
    [InlineData("MicrosoftExchange329e@flitsas.com", "Undeliverable: Trámite FT1-0000123")]
    public void Si_el_filtro_previo_dice_ruido_la_clasificacion_tambien(string remitente, string asunto)
    {
        // GIA: el filtro sin cuerpo nunca puede declarar ruido algo que la clasificación completa guardaría.
        var opciones = new OpcionesBuzon();
        var porEncabezado = new ClasificadorReglas(opciones).EsRuidoPorEncabezado(remitente, asunto);
        foreach (var cuerpo in new[] { "", "Se da respuesta de fondo al derecho de petición DA-261009090000-006." })
        {
            if (porEncabezado)
                new ClasificadorReglas(opciones).Clasificar(new MensajeBuzon("<x@y>", remitente, asunto, DateTimeOffset.UtcNow, cuerpo, [])).Should().Be(ClasificacionCorreo.Ruido);
        }
    }

    [Fact]
    public async Task Un_cursor_sin_fallas_se_acepta_y_una_carpeta_que_se_recupera_sale_del_conteo()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-ARCH/messages?", """{ "value": [ { "id": "B", "internetMessageId": "<b@x>", "subject": "s", "receivedDateTime": "2026-12-12T09:00:00Z", "hasAttachments": false } ] }""");
        var ct = TestContext.Current.CancellationToken;
        var cursorConFallas = System.Text.Json.JsonSerializer.Serialize(new { desde = "2026-12-09T00:00:00Z", fallas = new Dictionary<string, int> { ["F-INBOX"] = 2 } });

        var lectura = await Graph(http).LeerNuevosAsync(cursorConFallas, ct);

        BuzonGraph.LeerCursor(lectura.Cursor)!.Fallas.Should().BeNull("la bandeja se leyó bien: sale del conteo");
        BuzonGraph.LeerCursor("""{"desde":"2026-12-09T00:00:00Z"}""")!.Fallas.Should().BeNull("el cursor de la ronda anterior sigue sirviendo");
    }

    [Fact]
    public async Task No_se_piden_cabeceras_ni_adjuntos_del_ruido_por_encabezado()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [ { "id": "R", "internetMessageId": "<r@x>", "subject": "Segundo aviso fotomulta N° 1", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": true,
                           "from": { "emailAddress": { "address": "tramitesvehiculos@rentingcolombia.com" } } },
                         { "id": "O", "internetMessageId": "<o@x>", "subject": "Respuesta", "receivedDateTime": "2026-12-10T16:00:00Z", "hasAttachments": true,
                           "from": { "emailAddress": { "address": "pqrs@org.gov.co" } } } ] }
            """);
        http.Responder("messages/O/attachments?", """{ "value": [] }""");
        var opciones = new OpcionesBuzon { TenantId = "t", ClientId = "c", ClientSecret = "s", Buzon = "tramitesvehiculos@flitsas.com", EsperaReintentoMs = 1 };
        var buzon = new BuzonGraph(new HttpClient(http), new TokenGraph(TimeProvider.System), opciones, TimeProvider.System, new FiltroPrevioBuzon(opciones));

        var lectura = await buzon.LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        lectura.Mensajes.Should().HaveCount(2, "el ruido igual se entrega: lo descarta la clasificación");
        http.Pedidos.Should().NotContain(p => p.Url.Contains("messages/R/", StringComparison.Ordinal) || p.Url.Contains("messages/R?", StringComparison.Ordinal));
        http.Pedidos.Should().Contain(p => p.Url.Contains("messages/O/attachments", StringComparison.Ordinal));
    }

    [Fact]
    public void La_ruta_del_diagnostico_no_lleva_buzon_ids_ni_consulta()
    {
        BuzonGraph.RutaSegura("https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/AAMkADgxMzQ1ZjQ1LTk0YzktNGE=/messages?$filter=receivedDateTime+ge+x&$skiptoken=abc")
            .Should().Be("users/{buzón}/mailFolders/{id}/messages (página siguiente)");
        BuzonGraph.RutaSegura("https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/junkemail/messages?$select=from")
            .Should().Be("users/{buzón}/mailFolders/junkemail/messages");
        BuzonGraph.Diagnostico(new InvalidOperationException("The requested operation requires an element of type 'String', but the target element has type 'Null'."), "https://graph.microsoft.com/v1.0/users/x%40y.com/mailFolders/junkemail/messages")
            .Should().Be("InvalidOperationException leyendo users/{buzón}/mailFolders/junkemail/messages: The requested operation requires an element of type 'String', but the target element has type 'Null'.");
    }

    [Fact]
    public async Task El_perfil_no_es_todo_o_nada_si_falla_a_mitad_devuelve_lo_que_alcanzo()
    {
        var http = new HttpFalso();
        http.Responder("mailFolders/junkemail/messages?", """
            { "value": [ { "from": null }, { "from": { "emailAddress": { "address": "a@spam.com" } } } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/0000-guid/mailFolders('AAMkJUNK')/messages?$skiptoken=2" }
            """);
        http.Responder("$skiptoken=2", "{}", HttpStatusCode.InternalServerError);

        var (total, remitentes, truncado, falla) = await Graph(http).RemitentesDeCarpetaAsync("junkemail", DateTimeOffset.UnixEpoch, 5, TestContext.Current.CancellationToken);

        (total, truncado).Should().Be((2, true));
        remitentes.Should().Equal("", "a@spam.com");
        falla.Should().Be("El buzón respondió 500 en users/{buzón}/mailFolders/{id}/messages (página siguiente).");
    }

    [Fact]
    public async Task El_perfil_del_no_deseado_pide_solo_remitente_y_fecha()
    {
        var http = new HttpFalso();
        http.Responder("mailFolders/junkemail/messages?", """
            { "value": [ { "from": { "emailAddress": { "address": "a@spam.com" } }, "receivedDateTime": "2026-12-10T15:00:00Z" },
                         { "receivedDateTime": "2026-12-10T16:00:00Z" } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/junkemail/messages?$skiptoken=2" }
            """);
        http.Responder("mailFolders/junkemail/messages?$skiptoken=2", """{ "value": [ { "from": { "emailAddress": { "address": "b@movilidad.gov.co" } } } ] }""");

        var (total, remitentes, truncado, falla) = await Graph(http).RemitentesDeCarpetaAsync("junkemail", DateTimeOffset.UnixEpoch, 5, TestContext.Current.CancellationToken);

        (total, truncado, falla).Should().Be((3, false, (string?)null));
        remitentes.Should().Equal("a@spam.com", "", "b@movilidad.gov.co");
        var pedido = http.Pedidos.First(p => p.Url.Contains("junkemail/messages?$select=", StringComparison.Ordinal)).Url;
        pedido.Should().Contain("$select=from,receivedDateTime&").And.NotContain("body").And.NotContain("subject");
        http.Pedidos.Should().NotContain(p => p.Url.Contains("attachments", StringComparison.Ordinal) || p.Url.Contains("internetMessageHeaders", StringComparison.Ordinal));
    }

    [Fact]
    public async Task El_real_toma_la_primera_cabecera_de_autenticacion_recortada_y_null_si_no_hay()
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [
                { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false },
                { "id": "BBB", "internetMessageId": "<dos@org>", "subject": "s", "receivedDateTime": "2026-12-10T16:00:00Z", "hasAttachments": false }
              ] }
            """);
        var larga = "spf=pass; dmarc=pass header.from=transito.gov.co; " + new string('x', 1200);
        http.Responder("messages/AAA?$select=internetMessageHeaders", $$"""
            { "internetMessageHeaders": [
                { "name": "Received", "value": "from x" },
                { "name": "authentication-results", "value": "{{larga}}" },
                { "name": "Authentication-Results", "value": "atacante.test; dmarc=pass" }
              ] }
            """);
        http.Responder("messages/BBB?$select=internetMessageHeaders", """{ "internetMessageHeaders": [ { "name": "Received", "value": "from x" } ] }""");

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        var uno = lectura.Mensajes.Single(m => m.MessageId == "<uno@org>").AutenticacionRemitente;
        uno.Should().HaveLength(1000).And.StartWith("spf=pass; dmarc=pass header.from=transito.gov.co").And.NotContain("atacante");
        lectura.Mensajes.Single(m => m.MessageId == "<dos@org>").AutenticacionRemitente.Should().BeNull();
        http.Pedidos.Where(p => p.Url.Contains("internetMessageHeaders", StringComparison.Ordinal)).Should().OnlyContain(p => p.Metodo == "GET");
    }

    /// <summary>JULES: sin saber qué anotó el servidor, un rebote «nuestro» no puede pasar por interno.</summary>
    [Theory]
    [InlineData("{}", HttpStatusCode.NotFound)]
    [InlineData("{}", HttpStatusCode.OK)]
    [InlineData("""{ "internetMessageHeaders": null }""", HttpStatusCode.OK)]
    [InlineData("""{ "internetMessageHeaders": [] }""", HttpStatusCode.OK)]
    [InlineData("""{ "internetMessageHeaders": [ null, { "name": 1 } ] }""", HttpStatusCode.OK)]
    public async Task El_real_marca_las_cabeceras_que_no_pudo_leer(string respuesta, HttpStatusCode estado)
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [ { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false } ] }
            """);
        http.Responder("messages/AAA?$select=internetMessageHeaders", respuesta, estado);

        var guardada = (await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken)).Mensajes.Single().AutenticacionRemitente;

        guardada.Should().Be(AutenticacionCorreo.NoLeida);
        AsociadorRespuesta.EntroDeAdentro(guardada, "MAILER-DAEMON@mx.flitsas.com").Should().BeFalse();
        AsociadorRespuesta.ResultadoDmarc(guardada, "a@transito.gov.co").Should().Be(AsociadorRespuesta.Dmarc.Falla, "tampoco puede pasar por el de un organismo");
    }

    [Theory]
    [InlineData("Anonymous", 0, "authas=Anonymous; spf=pass; dmarc=pass header.from=flitsas.com")]
    [InlineData("Internal", 0, "authas=Internal; spf=pass; dmarc=pass header.from=flitsas.com")]
    [InlineData("Anonymous", 1200, "authas=Anonymous; spf=pass; dmarc=pass header.from=flitsas.com")] // recortar no le quita por dónde entró
    [InlineData("Internal", -1, "authas=Internal; ")] // sin la otra cabecera
    public async Task El_real_guarda_tambien_por_donde_entro_el_correo(string entrada, int relleno, string esperado)
    {
        var http = new HttpFalso();
        Carpetas(http);
        http.Responder("mailFolders/F-INBOX/messages?", """
            { "value": [ { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false } ] }
            """);
        var otra = relleno < 0 ? string.Empty : $$"""{ "name": "Authentication-Results", "value": "spf=pass; dmarc=pass header.from=flitsas.com{{new string('x', relleno)}}" },""";
        http.Responder("messages/AAA?$select=internetMessageHeaders", $$"""
            { "internetMessageHeaders": [ {{otra}} { "name": "x-ms-exchange-organization-authas", "value": "{{entrada}}" } ] }
            """);

        var guardada = (await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken)).Mensajes.Single().AutenticacionRemitente;

        guardada.Should().StartWith(esperado);
        guardada!.Length.Should().Be(relleno > 0 ? 1000 : esperado.Length);
    }

    [Fact]
    public async Task El_real_falla_entero_si_la_api_responde_error_y_reusa_el_token()
    {
        var http = new HttpFalso();
        http.Responder("mailFolders?$select=", "{}", HttpStatusCode.TooManyRequests);
        var buzon = Graph(http);

        var leer = () => buzon.LeerNuevosAsync(null, TestContext.Current.CancellationToken);
        await leer.Should().ThrowAsync<HttpRequestException>();
        await leer.Should().ThrowAsync<HttpRequestException>();
        http.Pedidos.Count(p => p.Metodo == "POST").Should().Be(1, "el token se guarda en memoria hasta que vence");
    }

    [Fact]
    public async Task El_real_rechaza_un_adjunto_mas_grande_de_20_MB_al_descargarlo()
    {
        var http = new HttpFalso();
        http.Responder("attachments/AT1/$value", new byte[FiltroAdjuntos.MaximoBytes + 10]);
        var descargar = () => Graph(http).DescargarAdjuntoAsync("<x>", "AAA|AT1", TestContext.Current.CancellationToken);
        await descargar.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Con_certificado_pide_el_token_con_una_asercion_firmada_y_sin_secreto()
    {
        using var rsa = RSA.Create(2048);
        using var cert = new CertificateRequest("CN=buzon-prueba", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pfx = Convert.ToBase64String(cert.Export(X509ContentType.Pkcs12, "clave"));
        var http = new HttpFalso();
        Carpetas(http);

        await Graph(http, new OpcionesBuzon { TenantId = "t", ClientId = "c", CertificadoBase64 = pfx, CertificadoClave = "clave", Buzon = "tramitesvehiculos@flitsas.com" })
            .LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        var post = http.Pedidos.Single(p => p.Metodo == "POST").Cuerpo!;
        post.Should().Contain("client_assertion_type=urn%3Aietf%3Aparams%3Aoauth%3Aclient-assertion-type%3Ajwt-bearer").And.NotContain("client_secret");
        var asercion = Uri.UnescapeDataString(post.Split('&').Single(p => p.StartsWith("client_assertion=", StringComparison.Ordinal))["client_assertion=".Length..]);
        var partes = asercion.Split('.');
        partes.Should().HaveCount(3);
        var firmado = Encoding.ASCII.GetBytes(partes[0] + "." + partes[1]);
        rsa.VerifyData(firmado, Base64UrlDecode(partes[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).Should().BeTrue();
    }

    // ---------- Registro según la configuración ----------

    private static IBuzonCorreo Resolver(bool simulacion, params (string Clave, string Valor)[] config)
    {
        var configuracion = new ConfigurationBuilder()
            .AddInMemoryCollection(config.Select(c => new KeyValuePair<string, string?>($"{RegistroBuzon.Seccion}:{c.Clave}", c.Valor)))
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddBuzon(configuracion, simulacion);
        using var proveedor = services.BuildServiceProvider();
        using var scope = proveedor.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IBuzonCorreo>();
    }

    [Fact]
    public void Con_credenciales_usa_el_buzon_real_aunque_haya_simulacion()
    {
        Resolver(true, ("TenantId", "t"), ("ClientId", "c"), ("ClientSecret", "s"), ("Buzon", "pruebas@flitsas.com")).Should().BeOfType<BuzonGraph>();
        Resolver(false, ("TenantId", "t"), ("ClientId", "c"), ("CertificadoBase64", "AAAA"), ("Buzon", "pruebas@flitsas.com")).Should().BeOfType<BuzonGraph>();
    }

    [Fact]
    public void Sin_credenciales_simula_con_las_muestras_o_queda_no_conectado()
    {
        var simulado = Resolver(true, ("TenantId", "t"), ("ClientId", "c"));
        simulado.Should().BeOfType<BuzonSimulado>().Which.Total.Should().Be(7);
        Resolver(false).Should().BeOfType<BuzonNoConectado>();
        Resolver(false, ("TenantId", ""), ("ClientId", "c"), ("ClientSecret", "s")).Should().BeOfType<BuzonNoConectado>();
    }

    // ---------- Lector .eml del simulado ----------

    [Theory]
    [InlineData("=?UTF-8?Q?Actualizaci=C3=B3n_de_la_PQRSDF?=", "Actualización de la PQRSDF")]
    [InlineData("=?utf-8?Q?Radicaci?= =?utf-8?Q?=C3=B3n?= exitosa", "Radicación exitosa")]
    [InlineData("=?utf-8?Q?Radicaci=C3?=\r\n =?utf-8?Q?=B3n?=", "Radicación")]
    [InlineData("=?utf-8?B?UmFkaWNhY2nDs24=?=", "Radicación")]
    [InlineData("=?iso-8859-1?Q?Petici=F3n?=", "Petición")]
    [InlineData("Fwd: =?utf-8?Q?a?= y =?utf-8?Q?b?=", "Fwd: a y b")]
    [InlineData("sin codificar", "sin codificar")]
    public void Decodifica_cabeceras_RFC_2047(string cabecera, string esperado) =>
        LectorEml.Decodificar(cabecera).Should().Be(esperado);

    // ---------- Lector real: páginas y casos raros ----------

    [Theory]
    [InlineData("sin-separador")]
    [InlineData("|solo-adjunto")]
    [InlineData("solo-mensaje|")]
    public async Task El_real_rechaza_un_id_de_adjunto_mal_formado(string id)
    {
        var descargar = () => Graph(new HttpFalso()).DescargarAdjuntoAsync("<x>", id, TestContext.Current.CancellationToken);
        await descargar.Should().ThrowAsync<ArgumentException>();
    }

    private static byte[] Base64UrlDecode(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b.PadRight(b.Length + ((4 - (b.Length % 4)) % 4), '='));
    }
}

/// <summary>HTTP falso: responde por fragmento de URL y guarda cada pedido (método, URL, autorización y cuerpo).</summary>
public sealed class HttpFalso : HttpMessageHandler
{
    private readonly List<(string Fragmento, byte[] Cuerpo, HttpStatusCode Estado)> _respuestas = [];

    public List<(string Metodo, string Url, string? Autorizacion, string? Cuerpo)> Pedidos { get; } = [];

    public void Responder(string fragmento, string json, HttpStatusCode estado = HttpStatusCode.OK) => _respuestas.Add((fragmento, Encoding.UTF8.GetBytes(json), estado));

    public void Responder(string fragmento, byte[] cuerpo) => _respuestas.Add((fragmento, cuerpo, HttpStatusCode.OK));

    private readonly List<(string Fragmento, byte[] Cuerpo, HttpStatusCode Estado)> _unaVez = [];

    /// <summary>Ronda 5: responde esto UNA vez (antes que lo registrado con <see cref="Responder(string, string, HttpStatusCode)"/>).</summary>
    public void ResponderUnaVez(string fragmento, string json, HttpStatusCode estado) => _unaVez.Add((fragmento, Encoding.UTF8.GetBytes(json), estado));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var cuerpo = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Pedidos.Add((request.Method.Method, url, request.Headers.Authorization?.ToString(), cuerpo));
        if (url.Contains("login.microsoftonline.com", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{ "access_token": "token-falso", "expires_in": 3600 }""") };
        var i = _unaVez.FindIndex(x => url.Contains(x.Fragmento, StringComparison.Ordinal));
        if (i >= 0)
        {
            var u = _unaVez[i];
            _unaVez.RemoveAt(i);
            return new HttpResponseMessage(u.Estado) { Content = new ByteArrayContent(u.Cuerpo) };
        }

        var r = _respuestas.LastOrDefault(x => url.Contains(x.Fragmento, StringComparison.Ordinal));
        if (r.Cuerpo is null && url.Contains("$select=internetMessageHeaders", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{ "internetMessageHeaders": [] }""") };
        return r.Cuerpo is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(r.Estado) { Content = new ByteArrayContent(r.Cuerpo) };
    }
}
