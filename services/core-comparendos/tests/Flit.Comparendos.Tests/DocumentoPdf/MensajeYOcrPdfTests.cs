using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.Documento;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.PdfDocumentos;

/// <summary>
/// Feature B (Oleada 3) — texto de los PDF de un mensaje y de un documento OCR (mappers puros) y el PDF real con pdftotext: listas
/// blancas, correos y documentos enmascarados, nada técnico (cuerpo, ids, proveedor/modelo, mensajes crudos), orden cronológico.
/// </summary>
public sealed partial class MensajeYOcrPdfTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 15, 0, 0, TimeSpan.Zero); // 10:00 en Colombia

    private static readonly string[] Prohibidas =
    [
        "kyverum", "proveedor", "modelo-prueba", "prompt", "llm", "anthropic", "smtp", "http", "json", "timeout", "429", "tokens",
        "entrega-", "consola-", "<html", "pixel", ".gif", "sin guion", "error de red", "pedido por",
    ];

    private static string Todo(DocumentoPdf d) =>
        string.Join("\n", new[] { d.Modulo, d.Titulo, d.Referencia }
            .Concat(d.Ficha.SelectMany(c => new[] { c.Etiqueta, c.Valor }))
            .Concat(d.Secciones.SelectMany(s => new[] { s.Titulo, s.Vacio, s.Nota ?? "" }.Concat(s switch
            {
                SeccionLinea l => l.Tarjetas.SelectMany(t => new[] { t.Titulo, t.Marca ?? "" }.Concat(t.Campos.SelectMany(c => new[] { c.Etiqueta, c.Valor }))),
                SeccionTabla t => t.Columnas.Select(c => c.Encabezado).Concat(t.Filas.SelectMany(f => f)),
                _ => [],
            }))));

    private static void Limpio(string texto)
    {
        CorreoCompleto().IsMatch(texto).Should().BeFalse("los correos van enmascarados");
        Uuid().IsMatch(texto).Should().BeFalse("un identificador interno no se imprime");
        texto.Should().NotContain("_");
        foreach (var p in Prohibidas)
            texto.ToLowerInvariant().Should().NotContain(p, $"«{p}» no debe salir en el PDF");
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]{3,}@[A-Za-z0-9\-]+\.")]
    private static partial Regex CorreoCompleto();

    [GeneratedRegex(@"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-", RegexOptions.IgnoreCase)]
    private static partial Regex Uuid();

    // ── Mensaje ───────────────────────────────────────────────────────────

    private static ComunicacionSaliente Correo(EstadoComunicacion estado = EstadoComunicacion.Enviado, string? resultado = "ENVIADO", bool desviado = false,
        DateTimeOffset? abierto = null, string destinatarios = """{"para":[{"email":"ana.conductora@correo.com","nombre":"Ana Conductora"}],"cc":["jefe@empresa.com"],"bcc":["auditoria@empresa.com"]}""") => new()
    {
        Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), ComparendoId = Guid.NewGuid(), Tipo = TipoComunicacion.Aviso1, CanalCorreo = CanalCorreo.EmpresaApi,
        Remitente = "notificaciones@empresa.com", RemitenteNombre = "Transportes Ejemplo S.A.S.", Destinatarios = destinatarios,
        Asunto = "Aviso del comparendo 11001000000045678901 · CC 1023456789", PlantillaClave = "comparendos.aviso_1", Estado = estado,
        ResultadoPlataforma = resultado, EntregaIdPlataforma = "consola-123", MotivoFallo = "SMTP 550 relay denied by proveedor", Desviado = desviado,
        AbiertoEn = abierto, Aperturas = abierto is null ? 0 : 2, CreadoEn = T0, EnviadoEn = T0.AddMinutes(1), ProximoIntentoEn = null,
    };

    private static ComunicacionIntento Intento(short n, string? resultado, int minuto, string? mensaje = "Error de red: timeout del proveedor http") =>
        new() { Id = Guid.NewGuid(), Numero = n, ResultadoPlataforma = resultado, Mensaje = mensaje, DuracionMs = 300, IntentadoEn = T0.AddMinutes(minuto) };

    [Fact]
    public void Mensaje_TodoTipoDeCorreoTieneSuNombre_YElQueNoSalioDicePorQue()
    {
        Enum.GetNames<TipoComunicacion>().Should().OnlyContain(t => MensajePdfMapper.Tipo.ContainsKey(t));
        MensajePdfMapper.Motivo(new ComunicacionSaliente { Estado = EstadoComunicacion.Fallido, ResultadoPlataforma = "YA_NO_APLICA" }, []).Should().StartWith("No salió: lo que decía ya no era cierto");
    }

    [Fact]
    public void Mensaje_Ficha_ConEtiquetas_DestinatariosEnmascarados_YSinTecnica()
    {
        var c = Correo(abierto: T0.AddHours(3));
        var d = MensajePdfMapper.Mapear(c, [Intento(1, "ENVIADO", 1)], adjuntos: 2, numeroComparendo: "11001000000045678901");

        string F(string etiqueta) => d.Ficha.Single(x => x.Etiqueta == etiqueta).Valor;
        F("Tipo").Should().Be("Aviso 1 al conductor");
        F("Estado").Should().Be("Enviado");
        F("Cuenta de salida").Should().Be("Cuenta de la empresa");
        F("Remitente").Should().Be("Transportes Ejemplo S.A.S.");
        F("Para").Should().Be("Ana Conductora <an***@correo.com>");
        F("CC").Should().Be("je***@empresa.com");
        F("CCO").Should().Be("au***@empresa.com");
        F("Asunto").Should().Be("Aviso del comparendo 11001000000045678901 · CC ****6789");
        F("Comparendo").Should().Be("11001000000045678901");
        F("Apertura").Should().Be("Posiblemente abierto el 02/11/2026 13:00 (2 veces). Dato informativo: no constituye prueba de notificación.");
        F("Adjuntos").Should().Be("2 adjuntos");
        d.Ficha.Should().NotContain(x => x.Etiqueta == "Motivo" || x.Etiqueta == "Aviso");
        Limpio(Todo(d));
        Todo(d).Should().NotContain("notificaciones@").And.NotContain("relay").And.NotContain("aviso_1");
    }

    [Fact]
    public void Mensaje_Linea_RegistroIntentosYApertura_EnOrden_SinElMensajeCrudo()
    {
        var c = Correo(abierto: T0.AddHours(3));
        // Los dos con el número 1: al reenviarlo a mano la cuenta guardada vuelve a empezar.
        var t = MensajePdfMapper.Linea(c, [Intento(1, "TIEMPO_AGOTADO", 1), Intento(1, "ENVIADO", 11)]);

        t.Select(x => x.Titulo).Should().Equal("Correo registrado", "Intento de envío 1", "Intento de envío 2", "Apertura registrada");
        t[1].Marca.Should().Be("No se envió");
        t[1].MarcaDeAlerta.Should().BeTrue();
        t[1].Campos.Single(x => x.Etiqueta == "Resultado").Valor.Should().Be("El envío tardó demasiado y no se completó");
        t[2].Marca.Should().BeNull();
        t[3].Campos.Single(x => x.Etiqueta == "Nota").Valor.Should().Be(MensajePdfMapper.AvisoApertura);
        MensajePdfMapper.Linea(c, [Intento(1, "CODIGO_NUEVO", 1)])[1].Campos.Single(x => x.Etiqueta == "Resultado").Valor.Should().Be("Resultado no reconocido");
        MensajePdfMapper.Linea(c, [Intento(1, null, 1)])[1].Campos.Single(x => x.Etiqueta == "Resultado").Valor.Should().Be("Sin respuesta registrada");
    }

    [Theory]
    [InlineData(EstadoComunicacion.Fallido, "AUTENTICACION_FALLIDA", "La cuenta de salida no aceptó el envío")]
    [InlineData(EstadoComunicacion.Fallido, "CODIGO_NUEVO", DocumentoPdfTexto.MotivoNoMostrable)]
    [InlineData(EstadoComunicacion.Rebotado, "DESTINATARIO_RECHAZADO", "Rebotó: la dirección no existe. Hay que corregir el correo del destinatario en vez de reintentar.")]
    [InlineData(EstadoComunicacion.Enviado, "ENVIADO", null)]
    public void Mensaje_Motivo_PorListaBlanca_NuncaElCrudo(EstadoComunicacion estado, string resultado, string? esperado) =>
        MensajePdfMapper.Motivo(Correo(estado, resultado), []).Should().Be(esperado);

    [Fact]
    public void Mensaje_Desviado_LoAdvierte_YSinApertura_DiceSinRegistro()
    {
        var d = MensajePdfMapper.Mapear(Correo(desviado: true), [], 0, null);

        d.Ficha.Single(x => x.Etiqueta == "Aviso").Valor.Should().Contain("dirección de pruebas");
        d.Ficha.Single(x => x.Etiqueta == "Apertura").Valor.Should().StartWith("Sin registro.");
        d.Ficha.Should().NotContain(x => x.Etiqueta == "Adjuntos" || x.Etiqueta == "Comparendo");
    }

    [Theory]
    [InlineData("""{"para":["a.b@x.co"],"cc":[],"bcc":null}""", "a.***@x.co", null)]
    [InlineData("ana@x.co, beto@y.co", "an***@x.co, be***@y.co", null)]
    [InlineData("""["ana@x.co"]""", "an***@x.co", null)]
    [InlineData("{}", null, null)]
    [InlineData("""{"para":[{"email":"ana@x.co","nombre":"soporte.interno@flit.co"}]}""", "so***@flit.co <an***@x.co>", null)]
    [InlineData("""{"para":[{"email":"ana@x.co","nombre":"Juan Pérez 1023456789"}]}""", "Juan Pérez ****6789 <an***@x.co>", null)]
    public void Mensaje_Destinatarios_TodasLasFormas_Enmascarados(string json, string? para, string? cc)
    {
        var (p, c, _) = MensajePdfMapper.Destinatarios(json);
        p.Should().Be(para);
        c.Should().Be(cc);
    }

    // ── Documento OCR ─────────────────────────────────────────────────────

    private static DocumentoOcr Documento(EstadoDocumentoOcr estado = EstadoDocumentoOcr.Completo, TipoFalloOcr? fallo = null) => new()
    {
        Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), PaqueteId = Guid.NewGuid(), NombreArchivo = "comparendo CC 1023456789 escaneo 20261102.pdf",
        Estado = estado, ProveedorModelo = "proveedor/modelo-prueba", RespuestaLlm = "{\"json\":1}", NumeroComparendoExtraido = "11001000000045678901",
        TipoFallo = fallo, MensajeError = "Error de red: timeout http 429", ProcesadoEn = T0.AddMinutes(5), RevisadoEn = T0.AddHours(1),
        MotivoDescarte = null, Reprocesos = 1,
    };

    private static DocumentoOcrCampo Campo(string nombre, string? valor, string? corregido = null, bool esNull = false) =>
        new() { Id = Guid.NewGuid(), NombreCampo = nombre, ValorExtraido = valor, ValorCorregido = corregido, ValorFinal = corregido ?? valor, EsNull = esNull };

    [Theory]
    [InlineData("numero_documento_infractor", "1.023.456.789", "****6789")]
    [InlineData("direccion", "Calle 10 # 20-30", "No se muestra")]
    [InlineData("es_fotomulta", "true", "Sí, fotomulta")]
    [InlineData("es_fotomulta", "no", "No, comparendo físico")]
    [InlineData("es_fotomulta", "quizás", "No se sabe")]
    [InlineData("tipo_documento_infractor", "NIT", "NIT (Persona jurídica)")]
    [InlineData("tipo_documento_infractor", "XX", "No reconocido")]
    [InlineData("placa", "ABC123", "ABC123")]
    [InlineData("nombre_infractor", "Ana Conductora", "Ana Conductora")]
    [InlineData("numero_comparendo", "11001000000045678901", "11001000000045678901")]
    [InlineData("descripcion_infraccion", "Conducir sin licencia; cédula 1023456789", "Conducir sin licencia; cédula ****6789")]
    [InlineData("placa", null, null)]
    // MENOR 8o: fechas leídas en dd/mm/aaaa.
    [InlineData("fecha_infraccion", "2026-10-02", "02/10/2026")]
    [InlineData("fecha_notificacion", "2026-10-02T08:30:00", "02/10/2026")]
    [InlineData("fecha_infraccion", "02/10/2026", "02/10/2026")]
    // MENOR 8q: nombres, placa y secretaría sin el saneo de jerga (un apellido como «Kyverum», que el saneo reemplaza siempre, no se toca); el nombre sí sin cifras largas.
    [InlineData("nombre_infractor", "Laura Kyverum", "Laura Kyverum")]
    [InlineData("nombre_infractor", "Ana 1023456789", "Ana ****6789")]
    [InlineData("secretaria", "Secretaría Kyverum", "Secretaría Kyverum")]
    public void Ocr_Valor_PorClaveDelCampo(string campo, string? valor, string? esperado) =>
        DocumentoOcrPdfMapper.Valor(campo, valor).Should().Be(esperado);

    [Theory]
    [InlineData("1.023.456.789.pdf", "****6789.pdf")]
    [InlineData("C.C. 1.023.456", "C.C. ****3456")]
    [InlineData("NIT 900.123.456-7 lote", "NIT ****4567 lote")]
    [InlineData("escaneo 1 023 456 789", "escaneo ****6789")]
    [InlineData("Lote octubre 2026", "Lote octubre 2026")]
    [InlineData("comparendo 004", "comparendo 004")]
    public void Ocr_TextoLibre_EnmascaraDocumentosConPuntosEspaciosYNit(string entrada, string esperado) =>
        DocumentoOcrPdfMapper.TextoLibre(entrada).Should().Be(esperado);

    [Fact]
    public void Ocr_Documento_FichaCamposEHistorial_SinTecnicaNiDatosPersonales()
    {
        var d = DocumentoOcrPdfMapper.Mapear(Documento(), "Lote octubre 1023456789", "11001000000045678901",
            [Campo("numero_documento_infractor", "1023456789"), Campo("direccion", "Calle 10 # 20-30"), Campo("placa", "ABC123", "ABC124"),
             Campo("campo_nuevo_del_modelo", "x"), Campo("valor", null, esNull: true), Campo("numero_comparendo", "11001000000045678901")],
            [new DocumentoOcrEdicion { Id = Guid.NewGuid(), Campo = "numero_documento_infractor", ValorAnterior = "1023456789", ValorNuevo = "1023456780",
                UsuarioNombre = "operadora@empresa.com", EditadoEn = T0.AddMinutes(30), Motivo = "Leído del original, CC 1023456780" }],
            [new DocumentoOcrIntento { Id = Guid.NewGuid(), Numero = 1, Resultado = "ERROR", TipoError = TipoFalloOcr.Timeout, MensajeError = "El proveedor no respondió en 30 s.", IntentadoEn = T0.AddMinutes(2), ProximoReintentoEn = T0.AddMinutes(7) },
             new DocumentoOcrIntento { Id = Guid.NewGuid(), Numero = 2, Resultado = "EXITO", IntentadoEn = T0.AddMinutes(7) },
             new DocumentoOcrIntento { Id = Guid.NewGuid(), Numero = 0, Resultado = "REPROCESO", MensajeError = "Reproceso 1 de 3, pedido por operadora@empresa.com", IntentadoEn = T0.AddMinutes(40) }],
            maximoReprocesos: 3);

        string F(string etiqueta) => d.Ficha.Single(x => x.Etiqueta == etiqueta).Valor;
        F("Documento").Should().Be("11001000000045678901");
        F("Estado").Should().Be("Completo");
        F("Archivo").Should().Be("comparendo CC ****6789 escaneo ****1102.pdf");
        F("Paquete").Should().Be("Lote octubre ****6789");
        F("Reprocesos").Should().Be("1 de 3");
        var tabla = d.Secciones.OfType<SeccionTabla>().Single();
        tabla.Filas.Select(f => string.Join("|", f)).Should().Equal(
            "Número de comparendo|11001000000045678901|",
            "Número de documento del infractor|****6789|",
            "Placa|ABC124|Corregido",
            "Valor|—|No leído",
            "Dirección|No se muestra|");
        var linea = d.Secciones.OfType<SeccionLinea>().Single().Tarjetas;
        linea.Select(t => t.Titulo).Should().Equal("Lectura 1", "Lectura 2", "Corrección: Número de documento del infractor", "Reproceso pedido");
        linea[0].Campos.Single(c => c.Etiqueta == "Detalle").Valor.Should().Be("La lectura tardó demasiado");
        var correccion = linea[2].Campos.ToDictionary(c => c.Etiqueta, c => c.Valor);
        correccion["Antes"].Should().Be("****6789");
        correccion["Ahora"].Should().Be("****6780");
        correccion["Quién"].Should().Be("op***@empresa.com");
        correccion["Motivo"].Should().Be("Leído del original, CC ****6780");
        Limpio(Todo(d));
        Todo(d).Should().NotContain("1023456789").And.NotContain("Calle 10").And.NotContain("30 s");
    }

    [Fact]
    public void Ocr_Fallido_ConTipoDeFallo_YEdicionDeUnCampoDesconocido()
    {
        var d = DocumentoOcrPdfMapper.Mapear(Documento(EstadoDocumentoOcr.Fallido, TipoFalloOcr.RateLimit), null, null, [],
            [new DocumentoOcrEdicion { Id = Guid.NewGuid(), Campo = "campo_raro", ValorAnterior = "a", ValorNuevo = "b", UsuarioNombre = null, EditadoEn = T0 }], [], 3);

        d.Ficha.Single(x => x.Etiqueta == "Fallo").Valor.Should().Be("La lectura está ocupada en este momento");
        var t = d.Secciones.OfType<SeccionLinea>().Single().Tarjetas.Single();
        t.Titulo.Should().Be("Corrección de un campo");
        t.Campos.Single(c => c.Etiqueta == "Quién").Valor.Should().Be("Usuario");
        d.Secciones.OfType<SeccionTabla>().Single().Filas.Should().BeEmpty();
        Limpio(Todo(d));
    }

    [Fact]
    public void Ocr_MotivoQueNoSePuedeMostrar_LoDiceAsi_NuncaSinMotivo()
    {
        // «Worker:» es jerga que el saneo quita entera: hay motivo, pero no queda nada que mostrar.
        var doc = Documento(EstadoDocumentoOcr.Descartado);
        doc.MotivoDescarte = "Worker:";
        var d = DocumentoOcrPdfMapper.Mapear(doc, null, null, [],
            [new DocumentoOcrEdicion { Id = Guid.NewGuid(), Campo = "placa", ValorAnterior = "A", ValorNuevo = "B", UsuarioNombre = "Ana", EditadoEn = T0, Motivo = "Worker:" }], [], 3);

        d.Ficha.Single(x => x.Etiqueta == "Motivo del descarte").Valor.Should().Be(DocumentoPdfTexto.MotivoNoMostrable);
        d.Secciones.OfType<SeccionLinea>().Single().Tarjetas.Single().Campos.Single(c => c.Etiqueta == "Motivo").Valor.Should().Be(DocumentoPdfTexto.MotivoNoMostrable);
    }

    // ── PDF real ──────────────────────────────────────────────────────────

    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    internal static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null;
        var dir = Directory.CreateTempSubdirectory("documento-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, [archivo, "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static (DocumentoPdf Mensaje, DocumentoPdf Ocr, DocumentoPdf Fallido) Muestras()
    {
        var mensaje = MensajePdfMapper.Mapear(Correo(EstadoComunicacion.Fallido, "LIMITE_ALCANZADO", abierto: null),
            [Intento(1, "TIEMPO_AGOTADO", 1), Intento(2, "LIMITE_ALCANZADO", 11), Intento(3, "LIMITE_ALCANZADO", 31)], 1, "11001000000045678901");
        var campos = new[]
        {
            Campo("numero_comparendo", "11001000000045678901"), Campo("tipo_documento_infractor", "CC"), Campo("numero_documento_infractor", "1023456789"),
            Campo("nombre_infractor", "Ana Conductora"), Campo("codigo_infraccion", "C29"), Campo("fecha_infraccion", "2026-10-02"),
            Campo("placa", "ABC123", "ABC124"), Campo("secretaria", "Secretaría de Movilidad de Bogotá"), Campo("valor", "604.100"),
            Campo("descripcion_infraccion", "Conducir a velocidad superior a la máxima permitida"), Campo("fecha_notificacion", null, esNull: true),
            Campo("es_fotomulta", "true"), Campo("direccion", "Calle 10 # 20-30"),
        };
        var ocr = DocumentoOcrPdfMapper.Mapear(Documento(), "Lote octubre", "11001000000045678901", campos,
            [new DocumentoOcrEdicion { Id = Guid.NewGuid(), Campo = "placa", ValorAnterior = "ABC123", ValorNuevo = "ABC124", UsuarioNombre = "operadora@empresa.com", EditadoEn = T0.AddMinutes(30), Motivo = "Leído del original" }],
            [new DocumentoOcrIntento { Id = Guid.NewGuid(), Numero = 1, Resultado = "ERROR", TipoError = TipoFalloOcr.Http5xx, MensajeError = "El proveedor respondió 503.", IntentadoEn = T0.AddMinutes(2), ProximoReintentoEn = T0.AddMinutes(7) },
             new DocumentoOcrIntento { Id = Guid.NewGuid(), Numero = 2, Resultado = "EXITO", IntentadoEn = T0.AddMinutes(7) }], 3);
        var fallido = DocumentoOcrPdfMapper.Mapear(Documento(EstadoDocumentoOcr.Fallido, TipoFalloOcr.Ilegible) , "Lote octubre", null, [], [],
            [new DocumentoOcrIntento { Id = Guid.NewGuid(), Numero = 1, Resultado = "ERROR", TipoError = TipoFalloOcr.Ilegible, MensajeError = "El modelo no quiso leer el documento.", IntentadoEn = T0 }], 3);
        return (mensaje, ocr, fallido);
    }

    [Fact]
    public void PdfReal_MensajeYOcr_TraenSuContenido_YNadaSensible()
    {
        var (mensaje, ocr, _) = Muestras();
        var g = new DocumentoPdfGenerador();
        var tm = Pdftotext(g.Generar(mensaje, T0));
        var to = Pdftotext(g.Generar(ocr, T0));
        Assert.SkipWhen(tm is null || to is null, "pdftotext no está instalado en esta máquina");

        tm.Should().Contain("Aviso 1 al conductor").And.Contain("Intento de envío 3").And.Contain("an***@correo.com").And.Contain("Se alcanzó el límite");
        to.Should().Contain("Documento escaneado").And.Contain("****6789").And.Contain("No se muestra").And.Contain("Corrección: Placa");
        Limpio(tm!);
        Limpio(to!);
        tm.Should().NotContain("1023456789");
        to.Should().NotContain("1023456789").And.NotContain("Calle 10");
    }

    // Uso manual: COMPARENDOS_PDF_OUT=/ruta/dir dotnet test --filter MensajeYOcrPdfTests.Muestra
    [Fact]
    public void Muestra_EscribeLosPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("COMPARENDOS_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con COMPARENDOS_PDF_OUT");
        Directory.CreateDirectory(dir!);
        var (mensaje, ocr, fallido) = Muestras();
        var g = new DocumentoPdfGenerador();
        File.WriteAllBytes(Path.Combine(dir!, "mensaje-fallido.pdf"), g.Generar(mensaje, T0));
        File.WriteAllBytes(Path.Combine(dir!, "mensaje-abierto.pdf"), g.Generar(
            MensajePdfMapper.Mapear(Correo(abierto: T0.AddHours(3), desviado: true), [Intento(1, "ENVIADO", 1)], 0, "11001000000045678901"), T0));
        File.WriteAllBytes(Path.Combine(dir!, "documento-ocr.pdf"), g.Generar(ocr, T0));
        File.WriteAllBytes(Path.Combine(dir!, "documento-ocr-fallido.pdf"), g.Generar(fallido, T0));
    }
}
