using Flit.Api.Endpoints;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Quipux.Application.UseCases.ConsultarTrazabilidad;
using Flit.Modules.Quipux.Domain.LogQx;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using Flit.Tramites.Application.UseCases.RuntConfirmation;
using FluentAssertions;
using PdfSharpCore.Pdf.IO;
using Xunit;

namespace Flit.Infrastructure.Tests.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 1) — texto de los PDF de LOG QX, Confirmación RUNT e historial por placa (sin abrir el PDF: mappers) y una
/// verificación con pdftotext sobre el PDF real del generador genérico. Las rutas HTTP (alcance, H-1/H-2, tope) se prueban en
/// <c>Flit.Admin.Tests/Authorization/TrackingDocumentoPdfEndpointTests</c>.
/// </summary>
public sealed class TrackingDocumentoPdfTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 15, 0, 0, TimeSpan.Zero); // 10:00 en Colombia
    private static readonly Guid Tenant = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    /// <summary>Lo que NUNCA debe leerse en estos PDF (tecnología, modo manual, proveedores, jerga de colas).</summary>
    private static readonly string[] Prohibidas =
    [
        .. TrackingPdfSaneo.PalabrasProhibidas,
        "verifik", "dead-letter", "dead letter", "dead_letter", "claimed", "s3_", "queue", "mostrarsolicitudes", "smtp", "stack",
        "kyverum_runt", "raw", "payload",
    ];

    // ── Datos de prueba ───────────────────────────────────────────────────

    private static QuipuxRadicacionView Radicacion(
        string status = "aprobado", string? motivo = null, string? placa = "ABC123", double? horas = null, string referencia = "FT1-0000777",
        int pollCount = 12, int total = 1) =>
        new(
            Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"), Guid.NewGuid(), referencia, placa, "Traspaso", Tenant, "Empresa Uno S.A.S.",
            "Medellín", "05001", "DOC-QX-0099", status, 2, pollCount, 81, status == "aprobado" ? 2 : null, motivo,
            T0, T0.AddHours(1), T0.AddHours(30), status is "aprobado" or "rechazado" ? T0.AddDays(2) : null, T0.AddDays(2),
            horas is null ? null : T0, horas, 1, total, []);

    private static QuipuxHitoView Hito(string stage, string outcome, int minuto, int? codigo = null, long? ms = null, string? mensaje = null, int? estado = null) =>
        new(QuipuxHitoTipo.Hito, stage, outcome, T0.AddMinutes(minuto), null, ms, codigo, estado, mensaje, null, null, null);

    private static QuipuxHitoView Sondeo(int minuto, int consultas, long? media = 640) =>
        new(QuipuxHitoTipo.Sondeo, "consulta_respuesta", "ok", T0.AddMinutes(minuto), T0.AddMinutes(minuto + (consultas * 10)), null, 81, 1, null, null, consultas, media);

    private static ConsultarHitosQuipuxResult LogQx(string status = "aprobado", int hitosExtra = 0, string? motivo = null) =>
        new(Radicacion(status, motivo), [
            Hito("consolidado_generado", "ok", 0),
            Hito("s3_subido", "ok", 1, ms: 850),
            Hito("registro_enviado", "ok", 2),
            Hito("registro_respuesta", "ok", 3, codigo: 81, ms: 1250),
            Sondeo(10, 1065),
            .. Enumerable.Range(0, hitosExtra).Select(i => Hito("consulta_error", "error_transitorio", 20000 + i, codigo: 72, ms: 30000, mensaje: "Timeout del worker al consultar")),
            Hito(status == "rechazado" ? "rechazado" : "aprobado", "ok", 30000, estado: status == "rechazado" ? 3 : 2),
        ]);

    private static RuntConfirmationAttemptDetail Runt(
        string verdict = "discrepancy", string razon = "El proveedor no encontró el vehículo con el documento del propietario del expediente; se reintenta en la siguiente corrida.",
        string provider = "kyverum_runt", string queryKind = "plate_pair", Guid? runId = null, Guid? requestedBy = null, string? flag = "discrepancia",
        DateTimeOffset? confirmado = null, string? runtFlag = null, string? estado = "aprobado") =>
        new(
            new RuntConfirmationAttemptRow(
                Guid.NewGuid(), T0, Guid.NewGuid(), "FT2-0000123", "TRASPASO", "Traspaso", "TRASPASO", "XYZ987", "9BWZZZ377VT004251",
                Tenant, "Empresa Uno S.A.S.", provider, queryKind, 2, verdict, razon, "v3", runId ?? Guid.NewGuid(), requestedBy, flag, true),
            Guid.NewGuid(), null, null, estado, confirmado, 2, runtFlag);

    private static InstanceSummaryDto Tramite(int i, string? compania = "Empresa Uno S.A.S.", string estado = "aprobado", string? tipo = "Traspaso", string modalidad = "traspaso") =>
        new(Guid.NewGuid(), $"FT1-{i:0000000}", modalidad, estado, "ABC123", null, null, null, "Comprador Secreto", "1010101010", "Medellín", 6, 6,
            T0.AddDays(i), Tenant, compania, UpdatedAt: T0.AddDays(i).AddHours(3), GestorNombre: "Ana Gestora", TipoNombre: tipo);

    /// <summary>Todo el texto que el PDF imprime (ficha, secciones, tarjetas, tablas, notas), para buscar palabras prohibidas.</summary>
    private static IEnumerable<string> Textos(TrackingDocumento d)
    {
        yield return d.Modulo;
        yield return d.Titulo;
        yield return d.Referencia;
        foreach (var c in d.Ficha)
        {
            yield return c.Etiqueta;
            yield return c.Valor;
        }

        foreach (var s in d.Secciones)
        {
            yield return s.Titulo;
            yield return s.Vacio;
            if (s.Nota is { } n)
                yield return n;
            if (s is SeccionLinea l)
                foreach (var t in l.Tarjetas)
                {
                    yield return t.Titulo;
                    if (t.Marca is { } m)
                        yield return m;
                    foreach (var c in t.Campos)
                    {
                        yield return c.Etiqueta;
                        yield return c.Valor;
                    }
                }

            if (s is SeccionTabla tabla)
            {
                foreach (var col in tabla.Columnas)
                    yield return col.Encabezado;
                foreach (var f in tabla.Filas)
                    foreach (var v in f)
                        yield return v;
            }
        }
    }

    private static void SinProhibidas(IEnumerable<string> textos)
    {
        var todo = string.Join("\n", textos).ToLowerInvariant();
        foreach (var p in Prohibidas)
            todo.Should().NotContain(p.ToLowerInvariant(), $"«{p}» no debe salir en el PDF");
    }

    private static SeccionLinea Linea(TrackingDocumento d) => d.Secciones.OfType<SeccionLinea>().Single();

    private static string Campo(TarjetaDocumento t, string etiqueta) => t.Campos.Single(c => c.Etiqueta == etiqueta).Valor;

    // ── LOG QX ────────────────────────────────────────────────────────────

    [Fact]
    public void LogQx_Ficha_DatosFijosUnaVez_SinVaciosYConElQuePaso()
    {
        var d = LogQxPdfMapper.Mapear(LogQx());

        d.Modulo.Should().Be("LOG QX");
        d.Referencia.Should().Be("Radicado FT1-0000777");
        d.Ficha.Select(c => c.Etiqueta).Should().Equal(
            "Radicado", "Placa", "Estado", "Trámite", "Documento QX", "Empresa", "Consultas", "Organismo de tránsito", "Código registro",
            "Estado en QX", "Qué pasó");
        d.Ficha.Single(c => c.Etiqueta == "Estado").Valor.Should().Be("Aprobado");
        d.Ficha.Single(c => c.Etiqueta == "Código registro").Valor.Should().Be("81 · Almacenado correctamente");
        d.Ficha.Single(c => c.Etiqueta == "Qué pasó").Valor.Should().Be(
            "Radicado en Quipux el 02/11/2026 11:00 como DOC-QX-0099, y la Secretaría de Medellín lo aprobó el 04/11/2026 10:00.");
        d.Ficha.Should().NotContain(c => c.Etiqueta == "Esperando", "una radicación resuelta no acumula espera");
    }

    [Fact]
    public void LogQx_FichaSinPlacaNiIntentos_NoPintaEsosDatos_YConVariosIntentosDiceCual()
    {
        var sin = LogQxPdfMapper.Ficha(Radicacion(placa: null));
        sin.Should().NotContain(c => c.Etiqueta == "Placa" || c.Etiqueta == "Radicación");

        var varios = LogQxPdfMapper.Ficha(Radicacion(total: 3));
        varios.Single(c => c.Etiqueta == "Radicación").Valor.Should().Be("Intento 1 de 3");
    }

    [Theory]
    [InlineData("pendiente", 5.5, "Está en cola para radicarse en Quipux, esperando desde hace 5 h. Todavía no se ha enviado a la Secretaría de Medellín.")]
    [InlineData("registrado", 50.0, "Radicado en Quipux el 02/11/2026 11:00 como DOC-QX-0099. La Secretaría de Medellín todavía no lo resuelve: llevamos 2 d 2 h esperando, con 1.234 consultas de estado realizadas, la última el 03/11/2026 16:00.")]
    [InlineData("fallido", null, "La radicación falló tras 2 intentos. Este documento nunca llegó a la Secretaría de Medellín.")]
    [InlineData("rechazado", null, "Radicado en Quipux el 02/11/2026 11:00 como DOC-QX-0099. La Secretaría de Medellín lo rechazó el 04/11/2026 10:00 sin dejar un motivo registrado.")]
    public void LogQx_QuePaso_ReplicaLaPantallaPorEstado(string status, double? horas, string esperado) =>
        LogQxPdfMapper.Resumen(Radicacion(status, horas: horas, pollCount: 1234)).Should().Be(esperado);

    [Fact]
    public void LogQx_MotivoDeRechazo_SaneadoYEnmascarado_SinTocarLaSecretaria()
    {
        var r = Radicacion("rechazado", motivo: "El proveedor Kyverum devolvió timeout; revisión manual del propietario CC 1234567890 (juan.perez@correo.com).");

        var resumen = LogQxPdfMapper.Resumen(r);

        resumen.Should().Contain("Motivo: El servicio de consulta la validación devolvió tiempo de espera; revisión del propietario CC ****7890 (ju***@correo.com)");
        resumen.Should().Contain("La Secretaría de Medellín lo rechazó", "el nombre de la secretaría no se sanea");
        SinProhibidas([resumen]);
    }

    [Fact]
    public void LogQx_Hitos_EnElOrdenDeLaPantalla_ConElUltimoVigente()
    {
        var d = LogQxPdfMapper.Mapear(LogQx());

        var linea = Linea(d);
        linea.MarcarVigente.Should().BeTrue();
        linea.Tarjetas.Select(t => t.Titulo).Should().Equal(
            "Consolidado generado", "Documento subido a Quipux", "Radicación enviada", "Radicado en Quipux",
            "Consultando estado del trámite", "Aprobado por la secretaría");
        linea.Nota.Should().BeNull();
    }

    [Fact]
    public void LogQx_DesdeLosEventosReales_ElSondeoSeAgrupaComoEnPantalla_YElOrdenEsAscendente()
    {
        // Misma regla que la pantalla (ConsultarHitosQuipuxHandler.Agrupar): 3 latidos consecutivos → un bloque.
        var eventos = new List<QuipuxEventoResumen>
        {
            new("registro_respuesta", "ok", T0, 900, 81, null, null, null),
            new("consulta_respuesta", "ok", T0.AddMinutes(10), 500, 81, 1, null, null),
            new("consulta_respuesta", "ok", T0.AddMinutes(20), 700, 81, 1, null, null),
            new("consulta_respuesta", "ok", T0.AddMinutes(30), 600, 81, 1, null, null),
            new("rechazado", "ok", T0.AddMinutes(40), null, null, 3, "Falta el SOAT", null),
        };

        var d = LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(Radicacion("rechazado"), ConsultarHitosQuipuxHandler.Agrupar(eventos)));

        var t = Linea(d).Tarjetas;
        t.Select(x => x.Titulo).Should().Equal("Radicado en Quipux", "Consultando estado del trámite", "Rechazado por la secretaría");
        Campo(t[1], "Consultas").Should().Be("3 consultas · todas sin novedad");
        Campo(t[1], "Desde").Should().Be("02/11/2026 10:10");
        Campo(t[1], "Última").Should().Be("02/11/2026 10:30");
        Campo(t[1], "Duración media").Should().Be("600 ms");
        t[1].Atenuada.Should().BeTrue();
        Campo(t[2], "Detalle").Should().Be("Falta el SOAT");
        Campo(t[2], "Estado en QX").Should().Be("Rechazado");
    }

    [Fact]
    public void LogQx_TarjetaDeHito_ResultadoCodigoYDuracionComoEnPantalla()
    {
        var error = LogQxPdfMapper.Tarjeta(Hito("registro_error", "error_definitivo", 0, codigo: 76, ms: 1250));
        error.Titulo.Should().Be("Error al radicar");
        error.Marca.Should().Be("Error definitivo");
        error.MarcaDeAlerta.Should().BeTrue();
        Campo(error, "Código").Should().Be("76 · Error interno de la secretaría");
        Campo(error, "Duración").Should().Be("1,25 s");
        Campo(error, "Fecha y hora").Should().Be("02/11/2026 10:00");

        var ok = LogQxPdfMapper.Tarjeta(Hito("s3_subido", "ok", 1, ms: 850));
        ok.Marca.Should().BeNull("un resultado correcto no lleva marca, como en pantalla");
        Campo(ok, "Duración").Should().Be("850 ms");
        ok.Campos.Should().NotContain(c => c.Etiqueta == "Código" || c.Etiqueta == "Detalle", "un dato vacío no se pinta");

        var omitido = LogQxPdfMapper.Tarjeta(Hito("claimed", "omitido", 2));
        omitido.Marca.Should().Be("Omitido");
        omitido.MarcaDeAlerta.Should().BeFalse();
        LogQxPdfMapper.Codigo(99).Should().Be("99");
    }

    [Theory]
    [InlineData("registro_respuesta", "error_definitivo", "No se pudo radicar en Quipux")]
    [InlineData("s3_subido", "error_transitorio", "No se pudo subir el documento a Quipux")]
    [InlineData("consolidado_generado", "error_definitivo", "No se pudo generar el consolidado")]
    [InlineData("registro_enviado", "resultado_nuevo", "No se pudo enviar la radicación")]
    [InlineData("registro_respuesta", "ok", "Radicado en Quipux")]
    [InlineData("consolidado_generado", "omitido", "Consolidado generado")]
    [InlineData("registro_error", "error_definitivo", "Error al radicar")]
    public void LogQx_ConError_ElTituloNoAfirmaElExitoDeLaEtapa(string stage, string outcome, string titulo)
    {
        LogQxPdfMapper.Tarjeta(Hito(stage, outcome, 0, codigo: 76)).Titulo.Should().Be(titulo);
        SinProhibidas(LogQxPdfMapper.EtapaConError.Values);
        LogQxPdfMapper.EtapaConError.Keys.Should().OnlyContain(k => LogQxPdfMapper.Etapa.ContainsKey(k));
    }

    [Fact]
    public void LogQx_LaEsperaSeEscribeIgualEnLaFichaYEnElQuePaso()
    {
        var r = Radicacion("pendiente", horas: 5.5);

        var ficha = LogQxPdfMapper.Ficha(r).Single(c => c.Etiqueta == "Esperando").Valor;
        ficha.Should().Be("5 h");
        LogQxPdfMapper.Resumen(r).Should().Contain($"esperando desde hace {ficha}.");
        LogQxPdfMapper.Duracion(850).Should().Be("850 ms");
        LogQxPdfMapper.Duracion(1250).Should().Be("1,25 s");
    }

    [Fact]
    public void LogQx_EtiquetasDeEtapa_NoNombranLaTecnologiaNiElModoManual()
    {
        SinProhibidas(LogQxPdfMapper.Etapa.Values);
        LogQxPdfMapper.EtapaDe("dead_letter").Should().Be("Reintentos agotados");
        LogQxPdfMapper.EtapaDe("reintento_manual").Should().Be("Reintento solicitado por un usuario");
        LogQxPdfMapper.EtapaDe("cancelado_manual").Should().Be("Cancelado por un usuario");
        LogQxPdfMapper.EtapaDe("claimed").Should().Be("Tomado para procesar");
    }

    [Fact]
    public void LogQx_EtapaOResultadoDesconocidos_NoSeImprimenCrudos_ElTextoLibreSiSeSanea()
    {
        var t = LogQxPdfMapper.Tarjeta(Hito("reintento_worker_manual", "fallo_webhook", 0, mensaje: "Worker: HTTP 503 del proveedor; mock del timeout"));

        t.Titulo.Should().Be("Movimiento");
        t.Marca.Should().Be("Con novedad");
        t.MarcaDeAlerta.Should().BeTrue();
        Campo(t, "Detalle").Should().Be("Código 503 del servicio de consulta; de prueba del tiempo de espera");
        SinProhibidas([t.Titulo, t.Marca!, .. t.Campos.Select(c => c.Valor)]);
    }

    public static TheoryData<string> MotivosReales() => [.. LogQxPdfMapper.Motivos.Keys];

    [Theory]
    [MemberData(nameof(MotivosReales))]
    public void LogQx_MotivoReal_SeTraduceConLaListaBlanca_SinCodigos(string motivo)
    {
        var t = LogQxPdfMapper.Tarjeta(Hito("registro_error", "error_transitorio", 0, mensaje: motivo));

        var detalle = Campo(t, "Detalle");
        detalle.Should().Be(LogQxPdfMapper.Motivos[motivo]);
        detalle.Should().NotContain("_");
        SinProhibidas([detalle]);
    }

    [Fact]
    public void LogQx_ListaBlanca_CubreTodosLosMotivosDeLosProductores()
    {
        // Si un productor de quipux_submission_events agrega un motivo, esta prueba lo exige en la lista blanca.
        var productores = new[]
        {
            typeof(Flit.Modules.Quipux.Application.UseCases.RegistrarDocumento.RegistrarDocumentoQuipuxMotivos),
            typeof(Flit.Modules.Quipux.Application.UseCases.ConsultarEstado.ConsultarEstadoQuipuxMotivos),
            typeof(Flit.Modules.Quipux.Application.UseCases.EncolarEnvio.EncolarEnvioQuipuxMotivos),
        };
        var codigos = productores
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Append("consulta_previa_a_reintento") // literal en RegistrarDocumentoQuipuxHandler
            .Distinct()
            .ToList();

        codigos.Should().HaveCountGreaterThan(15);
        codigos.Should().OnlyContain(c => LogQxPdfMapper.Motivos.ContainsKey(c));
    }

    private const string NoMostrable = "El motivo registrado no se puede mostrar en este documento.";

    [Theory]
    [InlineData("motivo_nuevo_desconocido", NoMostrable)]
    [InlineData("timeout", NoMostrable)]
    [InlineData("max_attempts alcanzado", "[dato interno] alcanzado")]
    [InlineData("Falló por subida_s3_fallida en el reintento", "Falló por [dato interno] en el reintento")]
    [InlineData("Falta el archivo FORMULARIO_SOLICITUD.pdf", "Falta el archivo [dato interno]")]
    [InlineData("ILEGIBLE", "ILEGIBLE")]
    [InlineData("DUPLICADO", "DUPLICADO")]
    [InlineData("SOAT vencido", "SOAT vencido")]
    [InlineData("TIMEOUT", "Tiempo de espera")]
    public void LogQx_Detalle_CodigoSoloPorListaBlanca_TextoDeTerceroConTokensSustituidos_NuncaDiceSinMotivo(string valor, string esperado)
    {
        LogQxPdfMapper.Detalle(valor).Should().Be(esperado);
        Campo(LogQxPdfMapper.Tarjeta(Hito("registro_error", "error_definitivo", 0, mensaje: valor)), "Detalle").Should().Be(esperado);
    }

    [Theory]
    [InlineData("Falta el archivo FORMULARIO_SOLICITUD.pdf", ". Motivo: Falta el archivo [dato interno].")]
    [InlineData("ILEGIBLE", ". Motivo: ILEGIBLE.")]
    [InlineData("SOAT vencido", ". Motivo: SOAT vencido.")]
    [InlineData("motivo_que_nadie_conoce", ". El motivo registrado no se puede mostrar en este documento.")]
    [InlineData(null, " sin dejar un motivo registrado.")]
    [InlineData("   ", " sin dejar un motivo registrado.")]
    public void LogQx_Rechazo_SoloDiceSinMotivoCuandoNoHayMotivo(string? motivo, string final) =>
        LogQxPdfMapper.Resumen(Radicacion("rechazado", motivo: motivo)).Should().Be(
            "Radicado en Quipux el 02/11/2026 11:00 como DOC-QX-0099. La Secretaría de Medellín lo rechazó el 04/11/2026 10:00" + final);

    [Theory]
    [InlineData("Documento consolidado ilegible", "Documento consolidado ilegible")]
    [InlineData("Se ha excedido el tiempo máximo de espera", "Se ha excedido el tiempo máximo de espera")]
    [InlineData("Información no disponible (error interno del organismo de tránsito)", "Información no disponible (error interno del organismo de tránsito)")]
    public void LogQx_TextoLibreDeQuipuxODeLaSecretaria_SeConserva(string valor, string esperado) =>
        LogQxPdfMapper.Detalle(valor).Should().Be(esperado);

    [Fact]
    public void LogQx_RadicacionFallidaConMotivoCodigo_ElQuePasoUsaLaListaBlanca()
    {
        LogQxPdfMapper.Resumen(Radicacion("fallido", motivo: "subida_s3_fallida")).Should()
            .Be("La radicación falló tras 2 intentos. No se pudo subir el documento. Este documento nunca llegó a la Secretaría de Medellín.");
        LogQxPdfMapper.Resumen(Radicacion("fallido", motivo: "motivo_que_nadie_conoce")).Should()
            .Be("La radicación falló tras 2 intentos. El motivo registrado no se puede mostrar en este documento. Este documento nunca llegó a la Secretaría de Medellín.");
        LogQxPdfMapper.Resumen(Radicacion("fallido")).Should()
            .Be("La radicación falló tras 2 intentos. Este documento nunca llegó a la Secretaría de Medellín.");
        LogQxPdfMapper.Resumen(Radicacion("estado_raro")).Should().Be("La radicación está en un estado no reconocido ante la Secretaría de Medellín.");
        LogQxPdfMapper.Ficha(Radicacion("estado_raro")).Should().NotContain(c => c.Etiqueta == "Estado");
        LogQxPdfMapper.Resumen(Radicacion() with { DocumentoQx = "" }).Should()
            .Be("Radicado en Quipux el 02/11/2026 11:00, y la Secretaría de Medellín lo aprobó el 04/11/2026 10:00.");
    }

    [Fact]
    public void LogQx_SinEventos_DiceQueNoHayEventos_YRegistradoDejaLaNotaDeEspera()
    {
        var d = LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(Radicacion("registrado", horas: 3), []));

        var linea = Linea(d);
        linea.Tarjetas.Should().BeEmpty();
        linea.Vacio.Should().Be("Esta radicación todavía no tiene eventos registrados.");
        linea.Nota.Should().Be("Esperando la decisión de la Secretaría de Medellín. Se sigue consultando periódicamente.");
    }

    [Theory]
    [InlineData("Secretaría de Movilidad de Bogotá", "la Secretaría de Movilidad de Bogotá")]
    [InlineData("secretaria de tránsito de Envigado", "la secretaria de tránsito de Envigado")]
    [InlineData("Medellín", "la Secretaría de Medellín")]
    [InlineData("", "la secretaría de tránsito")]
    public void LogQx_Secretaria_ComoLaPantalla(string nombre, string esperado) =>
        LogQxPdfMapper.Secretaria(nombre).Should().Be(esperado);

    [Theory]
    [InlineData(0.5, "menos de 1 h")]
    [InlineData(23.9, "23 h")]
    [InlineData(24.0, "1 d")]
    [InlineData(73.0, "3 d 1 h")]
    public void LogQx_Espera_ComoLaPantalla(double horas, string esperado) =>
        LogQxPdfMapper.Espera(horas).Should().Be(esperado);

    [Fact]
    public void LogQx_TodoElDocumento_SinPalabrasProhibidas()
    {
        var d = LogQxPdfMapper.Mapear(LogQx("rechazado", hitosExtra: 3, motivo: "Webhook del proveedor con JSON"));

        SinProhibidas(Textos(d));
    }

    [Fact]
    public void LogQx_NombreDeArchivo_ConRadicadoOSuId()
    {
        LogQxPdfMapper.NombreArchivo(Radicacion()).Should().Be("logqx-FT1-0000777");
        LogQxPdfMapper.NombreArchivo(Radicacion(referencia: " ")).Should().Be("logqx-bbbbbbbb-0000-0000-0000-000000000002");
    }

    // ── Confirmación RUNT ─────────────────────────────────────────────────

    [Theory]
    [InlineData("kyverum_runt")]
    [InlineData("verifik")]
    public void Runt_NoNombraAlProveedorEnNingunaParte(string proveedor)
    {
        var d = RuntConfirmationPdfMapper.Mapear(Runt(verdict: "unverifiable", provider: proveedor, razon: "La respuesta del proveedor no se pudo interpretar."));

        SinProhibidas(Textos(d));
        Linea(d).Tarjetas.Single().Titulo.Should().Be("No verificable");
        RuntConfirmationPdfMapper.Mapear(Runt(verdict: "error", provider: proveedor)).Secciones.OfType<SeccionLinea>().Single()
            .Tarjetas.Single().Titulo.Should().Be("Error de consulta");
        Campo(Linea(d).Tarjetas.Single(), "Motivo").Should().Be("La respuesta del servicio de consulta del RUNT no se pudo interpretar.");
    }

    [Fact]
    public void Runt_FichaYVeredicto_ComoLaPestanaVeredicto()
    {
        var d = RuntConfirmationPdfMapper.Mapear(Runt());

        d.Referencia.Should().Be("Trámite FT2-0000123 · Intento 2");
        d.Ficha.Select(c => (c.Etiqueta, c.Valor)).Should().Equal(
            ("Trámite", "FT2-0000123"), ("Placa", "XYZ987"), ("Estado del trámite", "Aprobado"), ("Tipo de trámite", "Traspaso"),
            ("VIN", "9BWZZZ377VT004251"), ("Empresa", "Empresa Uno S.A.S."), ("Confirmado en RUNT", "No"), ("Intentos con veredicto", "2"));
        var t = Linea(d).Tarjetas.Single();
        Linea(d).MarcarVigente.Should().BeFalse();
        t.Titulo.Should().Be("Discrepancia");
        t.Marca.Should().Be("Intento 2");
        t.MarcaDeAlerta.Should().BeTrue();
        t.Campos.Select(c => c.Etiqueta).Should().Equal("Motivo", "Siguiente", "Consultado", "Cómo", "Origen", "Marca dejada");
        Campo(t, "Motivo").Should().StartWith("El servicio de consulta del RUNT no encontró el vehículo");
        Campo(t, "Cómo").Should().Be("Por placa: vendedor y comprador");
        Campo(t, "Origen").Should().Be("Corrida programada");
        Campo(t, "Marca dejada").Should().Be("Discrepancia");
        Campo(t, "Consultado").Should().Be("02/11/2026 10:00");
    }

    [Fact]
    public void Runt_Motivo_SinLaMarcaTecnicaDeSolicitudes()
    {
        RuntConfirmationPdfMapper.Motivo("El RUNT no expone el historial de solicitudes de este vehículo (mostrarSolicitudes=NO). Sin historial.")
            .Should().Be("El RUNT no expone el historial de solicitudes de este vehículo. Sin historial.");
        RuntConfirmationPdfMapper.Motivo(null).Should().BeNull();
    }

    [Theory]
    [InlineData("confirmed", false, null, "Confirmado en el RUNT: sale de las corridas.")]
    [InlineData("pending", true, null, "Confirmado en el RUNT: sale de las corridas.")]
    [InlineData("error", false, null, "El error de la consulta no cuenta como intento; el trámite entra en la siguiente corrida.")]
    [InlineData("unverifiable", false, null, "No se reintenta automáticamente. Se puede lanzar «Consultar ahora».")]
    [InlineData("discrepancy", false, "tope", "Llegó al tope de intentos: ya no se consulta en las corridas; queda «Consultar ahora».")]
    [InlineData("discrepancy", false, null, "Marcado en discrepancia. Sigue consultándose en las corridas hasta el tope, por si el organismo lo radica de nuevo.")]
    [InlineData("pending", false, "tope", "Llegó al tope de intentos: ya no se consulta en las corridas; queda «Consultar ahora».")]
    [InlineData("pending", false, null, "Se reintenta en la siguiente corrida.")]
    public void Runt_Siguiente_ComoLaPantalla_SinNombrarAlProveedor(string veredicto, bool confirmado, string? marca, string esperado) =>
        RuntConfirmationPdfMapper.Siguiente(veredicto, confirmado ? T0 : null, marca).Should().Be(esperado);

    [Fact]
    public void Runt_Origen_ReevaluacionManualOProgramada()
    {
        RuntConfirmationPdfMapper.Origen(null, null).Should().Be("Re-evaluación");
        RuntConfirmationPdfMapper.Origen(Guid.NewGuid(), Guid.NewGuid()).Should().Be("Solicitado por un usuario (Consultar ahora)");
        RuntConfirmationPdfMapper.Origen(Guid.NewGuid(), null).Should().Be("Corrida programada");
        var d = RuntConfirmationPdfMapper.Mapear(Runt(queryKind: "reevaluation", verdict: "confirmed", flag: null, confirmado: T0.AddDays(1), estado: "subsanacion"));
        Campo(Linea(d).Tarjetas.Single(), "Cómo").Should().Be("Re-evaluación de la respuesta guardada");
        Linea(d).Tarjetas.Single().Campos.Should().NotContain(c => c.Etiqueta == "Marca dejada");
        d.Ficha.Single(c => c.Etiqueta == "Confirmado en RUNT").Valor.Should().Be("03/11/2026 10:00");
        d.Ficha.Single(c => c.Etiqueta == "Estado del trámite").Valor.Should().Be("En subsanación");
        SinProhibidas(Textos(d));
    }

    [Theory]
    [InlineData("El proveedor no respondió (Error de red: Connection refused (api.verifik.co:443)); se reintenta en la siguiente corrida.")]
    [InlineData("El proveedor no respondió (HTTP 502 — upstream_error: Bad gateway at https://api.verifik.co/v2/co/runt/vehiculo).")]
    [InlineData("Proveedor no soportado: verifik")]
    public void Runt_VeredictoError_MotivoFijo_SinElMensajeCrudoDelServicio(string razon)
    {
        var d = RuntConfirmationPdfMapper.Mapear(Runt(verdict: "error", razon: razon, provider: "verifik"));

        Campo(Linea(d).Tarjetas.Single(), "Motivo").Should().Be("La consulta al RUNT no respondió.");
        SinProhibidas(Textos(d));
        Textos(d).Should().NotContain(t => t.Contains("443") || t.Contains("api.") || t.Contains("Bad gateway"));
    }

    [Fact]
    public void Runt_Motivo_EnmascaraDocumentosYTelefonos()
    {
        RuntConfirmationPdfMapper.Motivo("Desempate por propiedad: el propietario CC 1023456789 (tel 3001234567) responde como dueño de la placa XYZ987.")
            .Should().Be("Desempate por propiedad: el propietario CC ****6789 (tel ****4567) responde como dueño de la placa XYZ987.");
    }

    [Fact]
    public void Runt_CodigosDesconocidos_NoSeImprimen_ElCodigoDelTipoSeCambiaPorSuNombre()
    {
        var d = RuntConfirmationPdfMapper.Mapear(Runt(verdict: "veredicto_nuevo", queryKind: "consulta_nueva", flag: "marca_nueva", estado: "estado_nuevo",
            razon: "El tipo de trámite TRASPASO no tiene trámite equivalente definido en el RUNT: sin equivalente definido."));

        var t = Linea(d).Tarjetas.Single();
        t.Titulo.Should().Be("Intento");
        t.Campos.Should().NotContain(c => c.Etiqueta == "Cómo" || c.Etiqueta == "Marca dejada");
        d.Ficha.Should().NotContain(c => c.Etiqueta == "Estado del trámite");
        Campo(t, "Motivo").Should().Be("El tipo de trámite «Traspaso» no tiene trámite equivalente definido en el RUNT: sin equivalente definido.");
        Textos(d).Should().NotContain(x => x.Contains('_'));

        RuntConfirmationPdfMapper.Motivo("El tipo de trámite DUPLICADO_TARJETA no tiene trámite equivalente.", "DUPLICADO_TARJETA", "Duplicado de tarjeta")
            .Should().Be("El tipo de trámite «Duplicado de tarjeta» no tiene trámite equivalente.");
        RuntConfirmationPdfMapper.Motivo("Falla en regla_interna_x al decidir.").Should()
            .Be("El motivo registrado no se puede mostrar en este documento.", "hay motivo, pero lleva un código que no está en lista blanca");
        RuntConfirmationPdfMapper.Motivo("  ").Should().BeNull("sin motivo no se pinta el dato");
        RuntConfirmationPdfMapper.Motivo("El tipo de trámite BLINDAJE no tiene equivalente; BLINDAJES no aplica.", "BLINDAJE", null)
            .Should().Be("El tipo de trámite no tiene equivalente; BLINDAJES no aplica.");
    }

    // Textos REALES de RuntConfirmationRules.Campo / Refuerzo (color, tipoCarroceria, tipoCombustible).
    [Theory]
    [InlineData("Solicitud 123 TRANSFORMACION AUTORIZADA el 05/11/2026 en STRIA MEDELLIN, pero tipoCarroceria sigue en SEDAN: la TRANSFORMACIÓN autorizada puede ser de otro tipo; se reintenta.",
        "Solicitud 123 TRANSFORMACION AUTORIZADA el 05/11/2026 en STRIA MEDELLIN, pero tipo de carrocería sigue en SEDAN: la TRANSFORMACIÓN autorizada puede ser de otro tipo; se reintenta.")]
    [InlineData("Solicitud 123 TRANSFORMACION AUTORIZADA el 05/11/2026 en STRIA MEDELLIN. Refuerzo: tipoCombustible cambió GASOLINA → GAS.",
        "Solicitud 123 TRANSFORMACION AUTORIZADA el 05/11/2026 en STRIA MEDELLIN. Refuerzo: tipo de combustible cambió GASOLINA → GAS.")]
    [InlineData("Solicitud 9 CAMBIO COLOR AUTORIZADA el 05/11/2026 en STRIA MEDELLIN. Refuerzo: color sigue en ROJO.",
        "Solicitud 9 CAMBIO COLOR AUTORIZADA el 05/11/2026 en STRIA MEDELLIN. Refuerzo: color sigue en ROJO.")]
    [InlineData("Solicitud 9 TRANSFORMACION AUTORIZADA el 05/11/2026. Refuerzo: sin contraste de campo (tipoCarroceria); no hay snapshot de radicación.",
        "Solicitud 9 TRANSFORMACION AUTORIZADA el 05/11/2026. Refuerzo: sin contraste de campo (tipo de carrocería); no hay registro de radicación.")]
    public void Runt_Motivo_NombresDeCampoDeLaReglaEnEspanol(string razon, string esperado)
    {
        var motivo = RuntConfirmationPdfMapper.Motivo(razon);

        motivo.Should().Be(esperado);
        motivo.Should().NotContainAny("tipoCarroceria", "tipoCombustible", "snapshot");
    }

    [Fact]
    public void Runt_NombreDeArchivo() =>
        RuntConfirmationPdfMapper.NombreArchivo(Runt()).Should().Be("confirmacion-runt-FT2-0000123-intento-2");

    // ── Historial por placa ───────────────────────────────────────────────

    [Fact]
    public void Placa_UsuarioDeCompania_TablaSinCompania_EnElOrdenRecibido_ConEtiquetasYFechasDeColombia()
    {
        var d = PlateHistoryPdfMapper.Mapear("ABC123", [Tramite(1), Tramite(2, estado: "subsanacion", tipo: null, modalidad: "matricula_inicial")], alcanceGlobal: false);

        d.Referencia.Should().Be("Placa ABC123");
        d.Ficha.Select(c => (c.Etiqueta, c.Valor)).Should().Equal(("Placa", "ABC123"), ("Trámites", "2"));
        var tabla = d.Secciones.OfType<SeccionTabla>().Single();
        tabla.Columnas.Select(c => c.Encabezado).Should().Equal("Radicado", "Tipo de trámite", "Estado", "Radicado el", "Última actualización", "Gestor");
        tabla.Filas[0].Should().Equal("FT1-0000001", "Traspaso", "Aprobado", "03/11/2026 10:00", "03/11/2026 13:00", "Ana Gestora");
        tabla.Filas[1].Should().Equal("FT1-0000002", "Matrícula inicial", "En subsanación", "04/11/2026 10:00", "04/11/2026 13:00", "Ana Gestora");
        Textos(d).Should().NotContain(t => t.Contains("Comprador Secreto") || t.Contains("1010101010"), "comprador y vendedor no van al PDF");
    }

    [Fact]
    public void Placa_SuperAdmin_AlcanceGlobal_ConCompaniaEnSegundaColumna()
    {
        var d = PlateHistoryPdfMapper.Mapear("ABC123", [Tramite(1, compania: "Empresa Dos")], alcanceGlobal: true);

        d.Ficha.Should().Contain(new CampoFicha("Alcance", "Todas las compañías"));
        var tabla = d.Secciones.OfType<SeccionTabla>().Single();
        tabla.Columnas[1].Encabezado.Should().Be("Compañía");
        tabla.Filas[0][1].Should().Be("Empresa Dos");
    }

    [Fact]
    public void Placa_SinTramites_DiceQueNoHay()
    {
        var d = PlateHistoryPdfMapper.Mapear("ABC123", [], alcanceGlobal: false);

        var tabla = d.Secciones.OfType<SeccionTabla>().Single();
        tabla.Filas.Should().BeEmpty();
        tabla.Vacio.Should().Be("No hay trámites registrados para la placa ABC123.");
        d.Ficha.Single(c => c.Etiqueta == "Trámites").Valor.Should().Be("0");
    }

    [Fact]
    public void Placa_EstadoOModalidadDesconocidos_NoSeImprimen()
    {
        var d = PlateHistoryPdfMapper.Mapear("ABC123", [Tramite(1, estado: "estado_nuevo", tipo: null, modalidad: "modalidad_nueva")], false);

        d.Secciones.OfType<SeccionTabla>().Single().Filas[0].Should().Equal("FT1-0000001", "—", "—", "03/11/2026 10:00", "03/11/2026 13:00", "Ana Gestora");
    }

    [Fact]
    public void Placa_NombreDeArchivo_SinLaPlaca_ConLaFechaDeColombia() =>
        // 03:30 UTC del 4/12 todavía es el 3/12 en Colombia.
        PlateHistoryPdfMapper.NombreArchivo(new DateTimeOffset(2026, 12, 4, 3, 30, 0, TimeSpan.Zero)).Should().Be("historial-placa-20261203");

    // ── Comunes ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("logqx-FT1-0000777", "logqx-FT1-0000777")]
    [InlineData("historial-placa-ABC 12/3ñ", "historial-placa-ABC-12-3")]
    [InlineData("../../etc/passwd", "etc-passwd")]
    [InlineData("ñññ", "tracking")]
    public void NombreDeArchivo_Seguro(string entrada, string esperado) =>
        TrackingDocumentoPdfEndpoints.NombreSeguro(entrada).Should().Be(esperado);

    [Theory]
    [InlineData("Proveedor caído", "servicio X", "Servicio X caído")]
    [InlineData("Falló. Proveedor caído", "servicio X", "Falló. Servicio X caído")]
    [InlineData("el proveedor respondió", "servicio X", "el servicio X respondió")]
    [InlineData("Proveedora S.A.S.", "servicio X", "Proveedora S.A.S.")]
    [InlineData("tel 3001234567 y CC 52.525.252", "servicio X", "tel ****4567 y CC ****5252")]
    [InlineData("   ", "servicio X", null)]
    [InlineData("Verifik respondió 404", "servicio X", "Servicio X respondió 404")]
    [InlineData("Falló https://api.x.co/v2/runt?placa=ABC123 al consultar", "servicio X", "Falló el servicio externo al consultar")]
    [InlineData("Sin conexión con api.verifik.co:443.", "servicio X", "Sin conexión con el servicio externo.")]
    public void TextoLibre_EnmascaraYSanea(string entrada, string servicio, string? esperado) =>
        TrackingDocumentoTexto.Libre(entrada, servicio).Should().Be(esperado);

    [Theory]
    [InlineData("Escriba a ana.maria_lopez@gmail.com para corregir", "Escriba a an***@gmail.com para corregir")]
    [InlineData("Ver https://quipux.gov.co/doc?id=AB_12&X-Amz-Signature=abc123 y corregir", "Ver el servicio externo y corregir")]
    [InlineData("Falta el archivo FORMULARIO_SOLICITUD.pdf del CC 1234567890", "Falta el archivo [dato interno] del CC ****7890")]
    public void TextoDeTercero_PrimeroEnmascaraYQuitaDirecciones_DespuesLosTokensInternos(string entrada, string esperado) =>
        TrackingDocumentoTexto.LibreDeTercero(entrada, "servicio X").Should().Be(esperado);

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1065, "1.065")]
    [InlineData(1234567, "1.234.567")]
    public void Miles_ConPunto(long n, string esperado) => TrackingDocumentoTexto.Miles(n).Should().Be(esperado);

    // ── PDF real ──────────────────────────────────────────────────────────

    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    private static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null;
        var dir = Directory.CreateTempSubdirectory("tracking-doc-pdf-").FullName;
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

    private static int Paginas(byte[] pdf)
    {
        using var ms = new MemoryStream(pdf);
        using var doc = PdfReader.Open(ms, PdfDocumentOpenMode.ReadOnly);
        return doc.PageCount;
    }

    private static byte[] Pdf(TrackingDocumento d) => new TrackingDocumentoPdfGenerator().Generate(d, T0);

    [Fact]
    public void PdfReal_LogQx_TraeFichaHitosEnOrdenYUnSoloVigente_SinProhibidas()
    {
        var texto = Pdftotext(Pdf(LogQxPdfMapper.Mapear(LogQx("rechazado", hitosExtra: 2, motivo: "Kyverum y webhook"))));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");

        texto.Should().Contain("Trazabilidad de la radicación").And.Contain("Radicado FT1-0000777").And.Contain("Generado: 02/11/2026 10:00");
        texto.Should().Contain("Empresa Uno S.A.S.").And.Contain("DOC-QX-0099");
        var i1 = texto!.IndexOf("Consolidado generado", StringComparison.Ordinal);
        var i2 = texto.IndexOf("Consultando estado del trámite", StringComparison.Ordinal);
        var i3 = texto.IndexOf("Rechazado por la secretaría", StringComparison.Ordinal);
        i1.Should().BeGreaterThan(0);
        i2.Should().BeGreaterThan(i1);
        i3.Should().BeGreaterThan(i2);
        System.Text.RegularExpressions.Regex.Count(texto, @"\bVigente\b").Should().Be(1);
        texto.Should().Contain("1.065 consultas · todas sin novedad");
        SinProhibidas([texto]);
    }

    [Fact]
    public void PdfReal_Runt_YPlaca_TraenSusDatos_SinProhibidas()
    {
        var runt = Pdftotext(Pdf(RuntConfirmationPdfMapper.Mapear(Runt())));
        Assert.SkipWhen(runt is null, "pdftotext no está instalado en esta máquina");
        runt.Should().Contain("Intento de confirmación RUNT").And.Contain("Discrepancia").And.Contain("Intento 2").And.Contain("FT2-0000123");
        runt.Should().NotContain("Vigente");
        SinProhibidas([runt!]);

        var placa = Pdftotext(Pdf(PlateHistoryPdfMapper.Mapear("ABC123", [Tramite(1), Tramite(2)], alcanceGlobal: true)))!;
        placa.Should().Contain("Historial por placa").And.Contain("Placa ABC123").And.Contain("FT1-0000001").And.Contain("Todas las compañías");
        placa.IndexOf("FT1-0000001", StringComparison.Ordinal).Should().BeLessThan(placa.IndexOf("FT1-0000002", StringComparison.Ordinal));
        SinProhibidas([placa]);
    }

    [Fact]
    public void PdfReal_Vacios_DicenQueNoHayRegistros()
    {
        var logqx = Pdftotext(Pdf(LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(Radicacion(), []))));
        Assert.SkipWhen(logqx is null, "pdftotext no está instalado en esta máquina");
        logqx.Should().Contain("Esta radicación todavía no tiene eventos registrados.");

        Pdftotext(Pdf(PlateHistoryPdfMapper.Mapear("ZZZ999", [], false))).Should().Contain("No hay trámites registrados para la placa ZZZ999.");
    }

    [Fact]
    public void PdfReal_TablaLarga_SeParteEnVariasPaginas_RepitiendoElEncabezado_YSinPerderFilas()
    {
        var tramites = Enumerable.Range(1, 600).Select(i => Tramite(i)).ToList();
        var pdf = Pdf(PlateHistoryPdfMapper.Mapear("ABC123", tramites, alcanceGlobal: true));

        var paginas = Paginas(pdf);
        paginas.Should().BeGreaterThan(5);
        var texto = Pdftotext(pdf);
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        System.Text.RegularExpressions.Regex.Count(texto!, "Compañía").Should().Be(paginas, "el encabezado de la tabla se repite en cada página");
        Enumerable.Range(1, 600).Should().OnlyContain(i => texto.Contains($"FT1-{i:0000000}"));
    }

    [Fact]
    public void PdfReal_LineaLarga_Y_TarjetaEnorme_NoFallan()
    {
        var largo = Pdf(LogQxPdfMapper.Mapear(LogQx(hitosExtra: 380)));
        Paginas(largo).Should().BeGreaterThan(10);

        var enorme = string.Join(" ", Enumerable.Repeat("La secretaría devolvió un mensaje muy largo sin cortes de línea", 400));
        var d = LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(Radicacion(), [Hito("rechazado", "ok", 0, mensaje: enorme), Hito("aprobado", "ok", 1)]));
        Paginas(Pdf(d)).Should().BeGreaterThan(1);
    }

    // Uso manual: TRACKING_DOC_PDF_OUT=/ruta/dir dotnet test --filter Muestra → deja los PDF REALES para revisarlos a ojo.
    [Fact]
    public void Muestra_EscribeLosPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("TRACKING_DOC_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con TRACKING_DOC_PDF_OUT");
        Directory.CreateDirectory(dir!);
        void Guardar(string nombre, TrackingDocumento d) => File.WriteAllBytes(Path.Combine(dir!, nombre), Pdf(d));

        Guardar("logqx-errores-reales.pdf", LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(
            Radicacion("fallido", motivo: "subida_s3_fallida") with { QxRegisterCode = null },
            [
                Hito("claimed", "ok", 0),
                Hito("consolidado_generado", "ok", 1),
                Hito("s3_subido", "error_transitorio", 2, mensaje: "subida_s3_fallida"),
                Hito("registro_error", "error_transitorio", 12, codigo: 72, ms: 30000, mensaje: "llamada_registro_fallida"),
                Hito("registro_enviado", "ok", 20, mensaje: "consulta_previa_a_reintento"),
                Hito("consulta_error", "error_transitorio", 21, mensaje: "consulta_previa_fallida"),
                Hito("consulta_error", "error_transitorio", 30, mensaje: "llamada_consulta_fallida"),
                Hito("registro_respuesta", "error_definitivo", 31, codigo: 76, mensaje: "Información no disponible (error interno del organismo de tránsito)"),
                Hito("consulta_error", "error_transitorio", 32, mensaje: "transicion_fallida"),
                Hito("registro_error", "error_definitivo", 33, mensaje: "motivo_que_nadie_conoce"),
                Hito("dead_letter", "error_definitivo", 40, mensaje: "tipo_sin_parametrizacion_quipux"),
            ])));
        Guardar("logqx-rechazado.pdf", LogQxPdfMapper.Mapear(LogQx("rechazado", hitosExtra: 2,
            motivo: "El proveedor reportó timeout; el propietario CC 1234567890 debe corregir el SOAT (juan.perez@correo.com).")));
        Guardar("logqx-rechazo-secretaria.pdf", LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(
            Radicacion("rechazado", motivo: "Falta el archivo FORMULARIO_SOLICITUD.pdf; el SOAT está ILEGIBLE."),
            [
                Hito("registro_respuesta", "ok", 0, codigo: 81, ms: 1250),
                Sondeo(10, 40),
                Hito("rechazado", "ok", 500, estado: 3, mensaje: "Falta el archivo FORMULARIO_SOLICITUD.pdf; el SOAT está ILEGIBLE."),
            ])));
        Guardar("logqx-registrado.pdf", LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(
            Radicacion("registrado", horas: 50, total: 2) with { RejectionReason = null },
            [Hito("consolidado_generado", "ok", 0), Hito("s3_subido", "ok", 1, ms: 850), Hito("registro_respuesta", "ok", 3, codigo: 81, ms: 1250), Sondeo(10, 1065)])));
        Guardar("logqx-vacio.pdf", LogQxPdfMapper.Mapear(new ConsultarHitosQuipuxResult(Radicacion("pendiente", horas: 5), [])));
        Guardar("logqx-largo-380.pdf", LogQxPdfMapper.Mapear(LogQx(hitosExtra: 380)));
        Guardar("runt-discrepancia.pdf", RuntConfirmationPdfMapper.Mapear(Runt()));
        Guardar("runt-transformacion.pdf", RuntConfirmationPdfMapper.Mapear(Runt(verdict: "pending", flag: null, queryKind: "plate",
            razon: "Solicitud 123 TRANSFORMACION AUTORIZADA el 05/11/2026 en STRIA MEDELLIN, pero tipoCarroceria sigue en SEDAN: la TRANSFORMACIÓN autorizada puede ser de otro tipo; se reintenta.")));
        Guardar("runt-confirmado.pdf", RuntConfirmationPdfMapper.Mapear(Runt(verdict: "confirmed", flag: null, confirmado: T0.AddDays(1), queryKind: "vin",
            razon: "Solicitud 123456 de traspaso posterior a la radicación (05/11/2026). El RUNT no expone el historial de solicitudes de este vehículo (mostrarSolicitudes=NO).")));
        Guardar("placa-compania.pdf", PlateHistoryPdfMapper.Mapear("ABC123", Enumerable.Range(1, 12).Select(i => Tramite(i, estado: i % 4 == 0 ? "rechazado" : "aprobado")).ToList(), false));
        Guardar("placa-superadmin.pdf", PlateHistoryPdfMapper.Mapear("ABC123",
            Enumerable.Range(1, 12).Select(i => Tramite(i, compania: i % 2 == 0 ? "Empresa Dos Transportes Ltda." : "Empresa Uno S.A.S.")).ToList(), true));
        Guardar("placa-vacia.pdf", PlateHistoryPdfMapper.Mapear("ZZZ999", [], false));
        Guardar("placa-larga-600.pdf", PlateHistoryPdfMapper.Mapear("ABC123", Enumerable.Range(1, 600).Select(i => Tramite(i)).ToList(), true));
    }
}
