using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Flit.Comparendos.Api.Modulos.Buzon;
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

    [Fact]
    public void Una_respuesta_de_fondo_gana_a_las_palabras_de_radicacion()
    {
        var m = Mensaje("respuestas@transito.gov.co", "Respuesta radicado 2025-1",
            "En respuesta a su petición con número de radicado 2025-1 le informamos que se decretó la prescripción.");
        Clasificador.Clasificar(m).Should().Be(ClasificacionCorreo.RespuestaFondo);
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
            opciones ?? new OpcionesBuzon { TenantId = "tenant", ClientId = "cliente", ClientSecret = "secreto", Buzon = "tramitesvehiculos@flitsas.com" }, TimeProvider.System);

    [Fact]
    public async Task El_real_lee_por_paginas_y_devuelve_el_enlace_delta_como_cursor_solo_con_GET()
    {
        var http = new HttpFalso();
        http.Responder("messages/delta?", """
            { "value": [
                { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "Radicación exitosa", "receivedDateTime": "2026-12-10T15:00:00Z",
                  "from": { "emailAddress": { "address": "pqr@transito.gov.co", "name": "PQR" } }, "body": { "content": "texto" }, "hasAttachments": true },
                { "id": "BBB", "@removed": { "reason": "deleted" } }
              ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/0000-guid/mailFolders/inbox/messages/delta?$skiptoken=p2" }
            """);
        http.Responder("$skiptoken=p2", """
            { "value": [ { "id": "CCC", "internetMessageId": "<dos@org>", "subject": "Respuesta", "receivedDateTime": "2026-12-11T15:00:00Z",
                           "from": { "emailAddress": { "address": "otro@transito.gov.co" } }, "hasAttachments": false } ],
              "@odata.deltaLink": "https://graph.microsoft.com/v1.0/users/0000-guid/mailFolders/inbox/messages/delta?$deltatoken=d1" }
            """);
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

        lectura.Cursor.Should().EndWith("$deltatoken=d1");
        lectura.Mensajes.Select(m => m.MessageId).Should().Equal("<uno@org>", "<dos@org>");
        var uno = lectura.Mensajes[0];
        uno.Remitente.Should().Be("pqr@transito.gov.co");
        uno.Adjuntos.Should().ContainSingle().Which.IdEnBuzon.Should().Be("AAA|AT1");
        (await buzon.DescargarAdjuntoAsync(uno.MessageId, uno.Adjuntos[0].IdEnBuzon, TestContext.Current.CancellationToken)).Should().Equal(Pdf());

        http.Pedidos.Where(p => p.Url.StartsWith("https://graph.microsoft.com/", StringComparison.Ordinal))
            .Should().OnlyContain(p => p.Metodo == "GET", "el buzón lo comparte V1: nunca se mueve, marca ni borra");
        http.Pedidos.Should().ContainSingle(p => p.Metodo == "POST").Which.Url.Should().Contain("login.microsoftonline.com/tenant/");
        http.Pedidos[1].Url.Should().StartWith(Base + "mailFolders/inbox/messages/delta?").And.Contain("receivedDateTime+ge+");
        http.Pedidos[1].Autorizacion.Should().Be("Bearer token-falso");
    }

    [Fact]
    public async Task El_real_toma_la_primera_cabecera_de_autenticacion_recortada_y_null_si_no_hay()
    {
        var http = new HttpFalso();
        http.Responder("messages/delta?", """
            { "value": [
                { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false },
                { "id": "BBB", "internetMessageId": "<dos@org>", "subject": "s", "receivedDateTime": "2026-12-10T16:00:00Z", "hasAttachments": false }
              ],
              "@odata.deltaLink": "https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=d" }
            """);
        var larga = "spf=pass; dmarc=pass header.from=transito.gov.co; " + new string('x', 1200);
        http.Responder("messages/AAA?$select=internetMessageHeaders", $$"""
            { "internetMessageHeaders": [
                { "name": "Received", "value": "from x" },
                { "name": "authentication-results", "value": "{{larga}}" },
                { "name": "Authentication-Results", "value": "atacante.test; dmarc=pass" }
              ] }
            """);

        var lectura = await Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);

        var uno = lectura.Mensajes.Single(m => m.MessageId == "<uno@org>").AutenticacionRemitente;
        uno.Should().HaveLength(1000).And.StartWith("spf=pass; dmarc=pass header.from=transito.gov.co").And.NotContain("atacante");
        lectura.Mensajes.Single(m => m.MessageId == "<dos@org>").AutenticacionRemitente.Should().BeNull();
        http.Pedidos.Where(p => p.Url.Contains("internetMessageHeaders", StringComparison.Ordinal)).Should().OnlyContain(p => p.Metodo == "GET");
    }

    [Fact]
    public async Task El_real_sigue_un_cursor_valido_y_descarta_uno_que_apunte_a_otro_servidor()
    {
        var http = new HttpFalso();
        http.Responder("messages/delta", """{ "value": [], "@odata.deltaLink": "https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=d2" }""");
        var buzon = Graph(http);
        var ct = TestContext.Current.CancellationToken;

        await buzon.LeerNuevosAsync("https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=d1", ct);
        await buzon.LeerNuevosAsync("https://atacante.test/v1.0/users/g/messages/delta", ct);
        await buzon.LeerNuevosAsync("https://graph.microsoft.com:8443/v1.0/users/g/messages/delta", ct);

        var gets = http.Pedidos.Where(p => p.Metodo == "GET").Select(p => p.Url).ToList();
        gets[0].Should().EndWith("$deltatoken=d1");
        gets[1].Should().StartWith(Base, "un cursor de otro servidor se ignora y se lee desde el principio");
        gets[2].Should().StartWith(Base);
        const string configurado = "tramitesvehiculos@flitsas.com";
        BuzonGraph.CursorValido("http://graph.microsoft.com/v1.0/users/g/messages", configurado).Should().BeFalse();
        BuzonGraph.CursorValido("https://user:clave@graph.microsoft.com/v1.0/users/g/messages", configurado).Should().BeFalse();
        BuzonGraph.CursorValido("https://graph.microsoft.com/v1.0/users/g/drive/items/messages", configurado).Should().BeFalse();
        BuzonGraph.CursorValido("https://graph.microsoft.com/v1.0/users/gerente%40flitsas.com/messages/delta?$deltatoken=x", configurado).Should().BeFalse("otro buzón");
        BuzonGraph.CursorValido("https://graph.microsoft.com/v1.0/users/tramitesvehiculos%40flitsas.com/mailFolders/inbox/messages/delta?$deltatoken=x", configurado).Should().BeTrue();
        BuzonGraph.CursorValido("https://graph.microsoft.com/v1.0/users/0000-guid/mailFolders('inbox')/messages/delta?$skiptoken=x", configurado).Should().BeTrue();
    }

    [Fact]
    public async Task Si_el_cursor_caduco_vuelve_a_leer_la_ventana_inicial()
    {
        var http = new HttpFalso();
        http.Responder("$deltatoken=viejo", "{}", HttpStatusCode.Gone);
        http.Responder("receivedDateTime+ge+", """{ "value": [], "@odata.deltaLink": "https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=nuevo" }""");

        var lectura = await Graph(http).LeerNuevosAsync("https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=viejo", TestContext.Current.CancellationToken);

        lectura.Cursor.Should().EndWith("$deltatoken=nuevo");
    }

    [Fact]
    public async Task El_real_falla_entero_si_la_api_responde_error_y_reusa_el_token()
    {
        var http = new HttpFalso();
        http.Responder("messages/delta", "{}", HttpStatusCode.TooManyRequests);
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
        http.Responder("messages/delta", """{ "value": [], "@odata.deltaLink": "https://graph.microsoft.com/v1.0/users/g/messages/delta?$deltatoken=d" }""");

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

    [Fact]
    public async Task El_real_al_agotar_las_paginas_deja_el_siguiente_enlace_como_cursor_y_sigue_desde_ahi()
    {
        var http = new HttpFalso();
        http.Responder("messages/delta?", """
            { "value": [ { "id": "AAA", "internetMessageId": "<uno@org>", "subject": "s", "receivedDateTime": "2026-12-10T15:00:00Z", "hasAttachments": false } ],
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$skiptoken=p2" }
            """);
        http.Responder("$skiptoken=p2", """
            { "value": [ { "id": "BBB", "subject": "sin id de internet", "hasAttachments": false } ],
              "@odata.deltaLink": "https://graph.microsoft.com/v1.0/users/g/mailFolders/inbox/messages/delta?$deltatoken=d1" }
            """);
        var buzon = Graph(http, new OpcionesBuzon { TenantId = "t", ClientId = "c", ClientSecret = "s", PaginasPorLectura = 1, Buzon = "tramitesvehiculos@flitsas.com" });
        var ct = TestContext.Current.CancellationToken;

        var primera = await buzon.LeerNuevosAsync(null, ct);
        var segunda = await buzon.LeerNuevosAsync(primera.Cursor, ct);

        primera.Mensajes.Select(m => m.MessageId).Should().Equal("<uno@org>");
        primera.Cursor.Should().EndWith("$skiptoken=p2");
        segunda.Mensajes.Should().ContainSingle().Which.MessageId.Should().Be("<graph-BBB>", "sin Message-ID se usa el id del buzón para no duplicar");
        segunda.Cursor.Should().EndWith("$deltatoken=d1");
    }

    [Fact]
    public async Task El_real_falla_si_una_pagina_no_trae_punto_de_avance_valido()
    {
        var http = new HttpFalso();
        http.Responder("messages/delta", """{ "value": [], "@odata.deltaLink": "https://atacante.test/v1.0/users/g/messages/delta" }""");
        var leer = () => Graph(http).LeerNuevosAsync(null, TestContext.Current.CancellationToken);
        await leer.Should().ThrowAsync<InvalidOperationException>();
    }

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

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var cuerpo = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Pedidos.Add((request.Method.Method, url, request.Headers.Authorization?.ToString(), cuerpo));
        if (url.Contains("login.microsoftonline.com", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{ "access_token": "token-falso", "expires_in": 3600 }""") };
        var r = _respuestas.LastOrDefault(x => url.Contains(x.Fragmento, StringComparison.Ordinal));
        if (r.Cuerpo is null && url.Contains("$select=internetMessageHeaders", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{ "internetMessageHeaders": [] }""") };
        return r.Cuerpo is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(r.Estado) { Content = new ByteArrayContent(r.Cuerpo) };
    }
}
