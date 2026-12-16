using System.Text.RegularExpressions;
using Flit.Consultas.Api.Impuesto;
using Flit.Consultas.Api.Simulacion;
using FluentAssertions;
using Xunit;

namespace Flit.Consultas.Tests.Impuesto;

/// <summary>
/// Diseño §2.5 y D6 — intérprete del cuerpo del <c>GET /consultas/{id}</c> en estado terminal. Un caso por fixture sintético
/// (<c>Simulacion/Fixtures/impuesto-v2</c>). Nada sin confirmar sale como paz y salvo, <c>error</c>/<c>failed</c> nunca es «sin
/// deuda», y ni <c>sent</c>, ni <c>portal</c>, ni <c>message</c> viajan en el veredicto.
/// <para>Uso de ejemplo: <c>InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-con-deuda.json"))</c>.</para>
/// </summary>
public sealed class InterpreteImpuestoTests
{
    public static TheoryData<string, bool, string, bool, long, bool, int> Casos => new()
    {
        // archivo, confirmado, código, deuda, monto (-1 = sin monto), dato parcial, vigencias
        { "resultado-con-deuda.json", true, "", true, 615_000, false, 2 },
        { "resultado-con-deuda-sin-total.json", true, "", true, -1, false, 1 },
        { "resultado-paz-y-salvo.json", true, "", false, -1, false, 0 },
        { "resultado-parcial-con-deuda.json", true, "", true, 219_501, true, 1 },
        { "resultado-parcial-sin-deuda.json", true, "", false, -1, true, 0 },
        { "resultado-mismatch-ownername.json", true, "", false, -1, false, 0 },
        { "resultado-mismatch-vehiclemodel.json", true, "", true, 100_000, false, 1 },
        { "resultado-fallido.json", false, "NO_CONFIRMADO", false, -1, false, 0 },
        { "resultado-error.json", false, "NO_CONFIRMADO", false, -1, false, 0 },
        { "resultado-mismatch-servicio-con-avisos.json", true, "", true, 155_000, false, 1 },
        { "resultado-fuente-inactiva.json", false, "FUENTE_INACTIVA", false, -1, false, 0 },
    };

    [Theory]
    [InlineData("source_inactive", "FUENTE_INACTIVA")]
    [InlineData("SOURCE_INACTIVE", "FUENTE_INACTIVA")]
    [InlineData("department_unsupported", "DEPARTAMENTO_NO_SOPORTADO")]
    [InlineData("portal_unavailable", "NO_CONFIRMADO")]
    [InlineData("owner_validation_failed", "PROPIETARIO_NO_COINCIDE")]
    [InlineData("portal_rejected", "PORTAL_RECHAZO")]
    [InlineData("captcha_blocked", "CAPTCHA_BLOQUEADO")]
    [InlineData("invalid_params", "SOLICITUD_INVALIDA")]
    public void Un_failed_asincrono_traduce_su_error_code(string codigo, string esperado)
    {
        var v = InterpreteImpuesto.Interpretar("{\"status\":\"failed\",\"error_code\":\"" + codigo + "\",\"result\":null}");
        v.Confirmado.Should().BeFalse();
        v.Codigo.Should().Be(esperado);
        v.TieneDeuda.Should().BeFalse();
    }

    // Épica 15107: el mismo contrato que Impuestos. httpStatus y el detalle eligen el código; message y el texto del portal no viajan.
    [Theory]
    [InlineData("http_status", 500, "PORTAL_FALLO")]
    [InlineData("http_status", 400, "PORTAL_CAMBIO")]
    [InlineData("http_status", null, "PORTAL_FALLO")]
    [InlineData("parse_error", null, "PORTAL_CAMBIO")]
    [InlineData("timeout", null, "PORTAL_TIEMPO")]
    [InlineData("auth_failed", 401, "PORTAL_ACCESO")]
    [InlineData("auth_failed", 403, "PORTAL_ACCESO")]
    [InlineData("portal_rejected", 400, "PORTAL_CAMBIO")]
    [InlineData("portal_rejected", 500, "PORTAL_FALLO")]
    [InlineData("rate_limited", 429, "PORTAL_ACCESO")]
    [InlineData("source_inactive", 409, "FUENTE_INACTIVA")]
    [InlineData("department_unsupported", 422, "DEPARTAMENTO_NO_SOPORTADO")]
    public void El_status_del_contrato_distingue_la_falla_del_portal(string codigo, int? http, string esperado)
    {
        var status = http is null ? "null" : http.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var json = "{\"status\":\"failed\",\"error_code\":\"" + codigo + "\",\"error_message\":\"status " + (http ?? 0)
            + " en https://portal.example/secreto\",\"result\":{\"status\":\"error\",\"error\":{\"code\":\"" + codigo
            + "\",\"message\":\"frase de catalogo\",\"detail\":\"status " + (http ?? 0)
            + " en https://portal.example/secreto\",\"httpStatus\":" + status + "}}}";
        var v = InterpreteImpuesto.Interpretar(json);
        v.Codigo.Should().Be(esperado);
        v.ToString().Should().NotContain("portal.example").And.NotContain("frase de catalogo").And.NotContain("secreto");
    }

    [Fact]
    public void La_placa_no_inscrita_se_lee_del_detalle_y_no_del_texto_crudo()
    {
        const string json = """
            {"status":"failed","error_code":"portal_rejected","result":{"status":"error","error":{
              "code":"portal_rejected","message":"El portal rechazó la consulta.",
              "detail":"La placa ingresada no se encuentra inscrita en nuestra base de datos.","httpStatus":400}}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        v.Codigo.Should().Be("PLACA_NO_INSCRITA");
        v.ToString().Should().NotContain("ingresada").And.NotContain("base de datos");
    }

    [Fact]
    public void Un_portal_rejected_legado_sin_detalle_detecta_la_placa_en_el_mensaje()
    {
        const string json = """
            {"status":"failed","error_code":"portal_rejected","result":{"status":"error","error":{
              "code":"portal_rejected","message":"La placa no se encuentra inscrita.","httpStatus":null}}}
            """;
        InterpreteImpuesto.Interpretar(json).Codigo.Should().Be("PLACA_NO_INSCRITA");
    }

    [Theory]
    [MemberData(nameof(Casos))]
    public void Cada_fixture_tiene_su_veredicto(string archivo, bool confirmado, string codigo, bool deuda, long monto, bool parcial, int vigencias)
    {
        var veredicto = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto(archivo));
        veredicto.Confirmado.Should().Be(confirmado, archivo);
        (veredicto.Codigo ?? "").Should().Be(codigo, archivo);
        veredicto.TieneDeuda.Should().Be(deuda, archivo);
        veredicto.MontoTotal.Should().Be(monto < 0 ? null : monto, archivo);
        veredicto.MontoInformado.Should().Be(confirmado && monto >= 0, archivo);
        veredicto.DatoParcial.Should().Be(parcial, archivo);
        veredicto.Vigencias.Should().HaveCount(vigencias, archivo);
    }

    [Fact]
    public void Con_deuda_lee_vigencias_totales_ultimo_pago_y_la_consolidada()
    {
        var v = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-con-deuda.json"));
        v.Vigencias.Select(x => (x.Anio, x.Valor, x.Pagada, x.LiquidacionId, x.Avaluo, x.ReferenciaPago, x.FechaVencimiento)).Should().Equal(
            (2025, 375_000L, false, "archivo-sintetico-2025", (long?)30_000_000, "REF-SINTETICA-2025", "2025-07-31"),
            (2026, 240_000L, false, "archivo-sintetico-2026", (long?)28_000_000, "REF-SINTETICA-2026", "2026-07-31"));
        (v.InteresesMora, v.Sanciones, v.AvaluoComercial).Should().Be((55_000L, 60_000L, 28_000_000L));
        (v.UltimoPagoAnio, v.UltimoPagoValor, v.UltimoPagoFecha).Should().Be((2024, 280_000L, "2024-06-30"));
        v.LiquidacionConsolidadaId.Should().Be("archivo-sintetico-consolidado");
        v.PazYSalvoArchivoId.Should().BeNull();
        (v.PeriodoCertificacion, v.FechaConsulta).Should().Be((null, null));
        v.Advertencias.Should().BeEmpty("match y not_available se ignoran");
    }

    [Fact]
    public void Payload_mismatch_repite_la_validacion_y_no_se_duplica_el_campo()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},"pendingPeriods":[],
             "validations":[{"field":"OwnerName","sent":"A","portal":"B","result":"mismatch"}],
             "warnings":[{"code":"payload_mismatch","field":"OwnerName","message":"El dato OwnerName enviado no coincide con el del portal."}]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        v.Advertencias.Should().Equal(new AdvertenciaLeida(TipoAdvertenciaLeida.Validacion, "OwnerName", "", null));
        v.ToString().Should().NotContain("OwnerName enviado");
    }

    [Fact]
    public void Payload_mismatch_sin_validacion_conserva_el_campo_y_descarta_el_mensaje()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},"pendingPeriods":[],
             "validations":[],
             "warnings":[{"code":"payload_mismatch","field":"DocumentNumber","message":"documento 123"}]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        v.Advertencias.Should().Equal(new AdvertenciaLeida(TipoAdvertenciaLeida.Aviso, "DocumentNumber", "payload_mismatch", null));
        v.ToString().Should().NotContain("123");
    }

    [Fact]
    public void Un_mismatch_de_otro_campo_y_los_avisos_son_advertencias_sin_el_texto_del_proveedor()
    {
        var v = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-mismatch-servicio-con-avisos.json"));
        v.Advertencias.Should().Equal(
            new AdvertenciaLeida(TipoAdvertenciaLeida.Validacion, "vehicleServiceType", "", null),
            new AdvertenciaLeida(TipoAdvertenciaLeida.Validacion, "otro", "", null),
            new AdvertenciaLeida(TipoAdvertenciaLeida.Aviso, "", "periodo_en_cobro_coactivo", 2026),
            new AdvertenciaLeida(TipoAdvertenciaLeida.Aviso, "", "otro", null));
        v.ToString().Should().NotContain("PUBLICO").And.NotContain("PARTICULAR").And.NotContain("texto sintetico");
    }

    [Fact]
    public void El_mismatch_de_ownername_no_bloquea_y_queda_como_advertencia()
    {
        var v = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-mismatch-ownername.json"));
        v.Confirmado.Should().BeTrue();
        v.Advertencias.Should().ContainSingle().Which.Should().Be(new AdvertenciaLeida(TipoAdvertenciaLeida.Validacion, "OwnerName", "", null));
        v.ToString().Should().NotContain("PERSONA PRUEBA");
    }

    [Fact]
    public void Paz_y_salvo_con_mismatch_de_ownername_confirma_sin_deuda_y_conserva_la_advertencia()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},"pendingPeriods":[],
             "validations":[{"field":"OwnerName","sent":"PERSONA PRUEBA UNO","portal":"PERSONA PRUEBA DOS","result":"mismatch"}],
             "warnings":[]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        (v.Confirmado, v.Codigo, v.TieneDeuda, v.MontoTotal, v.MontoInformado).Should().Be((true, (string?)null, false, (long?)null, false));
        v.Vigencias.Should().BeEmpty();
        v.Advertencias.Should().Equal(new AdvertenciaLeida(TipoAdvertenciaLeida.Validacion, "OwnerName", "", null));
        v.ToString().Should().NotContain("PERSONA PRUEBA");
    }

    [Fact]
    public void Con_deuda_con_mismatch_de_vehiclemodel_confirma_la_deuda_y_conserva_la_advertencia()
    {
        var v = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-mismatch-vehiclemodel.json"));
        (v.Confirmado, v.TieneDeuda, v.MontoTotal).Should().Be((true, true, (long?)100_000));
        v.Advertencias.Should().Equal(new AdvertenciaLeida(TipoAdvertenciaLeida.Validacion, "vehicleModel", "", null));
    }

    [Fact]
    public void Un_error_de_la_fuente_conserva_sus_avisos()
    {
        var v = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-error.json"));
        v.Advertencias.Should().ContainSingle().Which.Codigo.Should().Be("vehiculo_no_encontrado");
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("[]")]
    [InlineData("\"texto\"")]
    public void Un_cuerpo_ilegible_es_respuesta_invalida(string cuerpo) =>
        InterpreteImpuesto.Interpretar(cuerpo).Codigo.Should().Be("RESPUESTA_INVALIDA");

    [Fact]
    public void Paz_y_salvo_con_fileId_lo_propaga_y_sin_fileId_confirma_sin_deuda()
    {
        const string conArchivo = """
            {"status":"succeeded","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},"pendingPeriods":[],
             "clearance":{"number":null,"fileId":"archivo-paz-1"}}}
            """;
        var con = InterpreteImpuesto.Interpretar(conArchivo);
        (con.Confirmado, con.TieneDeuda, con.DatoParcial, con.PazYSalvoArchivoId).Should().Be((true, false, false, "archivo-paz-1"));

        var sin = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-paz-y-salvo.json"));
        (sin.Confirmado, sin.TieneDeuda, sin.PazYSalvoArchivoId).Should().Be((true, false, null));

        const string conDeuda = """
            {"status":"succeeded","result":{"status":"con_deuda","totals":{"totalToPay":1000},
             "pendingPeriods":[{"period":2026,"totalToPay":1000}],"clearance":{"fileId":"archivo-paz-1"}}}
            """;
        InterpreteImpuesto.Interpretar(conDeuda).PazYSalvoArchivoId.Should().BeNull();
    }

    [Fact]
    public void Partial_paz_y_salvo_confirma_sin_deuda_como_dato_parcial_y_descarta_un_fileId_invalido()
    {
        const string json = """
            {"status":"partial","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},"pendingPeriods":[],
             "clearance":{"fileId":"../otro"},"warnings":[{"code":"pdf_download_failed"}]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        (v.Confirmado, v.Codigo, v.TieneDeuda, v.DatoParcial, v.PazYSalvoArchivoId).Should().Be((true, (string?)null, false, true, null));
        v.Advertencias.Should().ContainSingle().Which.Codigo.Should().Be("pdf_download_failed");
    }

    [Fact]
    public void Partial_sin_paz_y_salvo_y_sin_deuda_sigue_sin_confirmar()
    {
        const string json = """
            {"status":"partial","result":{"status":"desconocido","pendingPeriods":[],"clearance":{"fileId":"archivo-paz-1"}}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        (v.Confirmado, v.Codigo, v.PazYSalvoArchivoId).Should().Be((false, "NO_CONFIRMADO", null));
    }

    [Fact]
    public void Paz_y_salvo_con_una_vigencia_pendiente_es_contradiccion_y_no_confirma()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},
             "pendingPeriods":[{"period":2025,"totalToPay":1000}]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        (v.Confirmado, v.Codigo).Should().Be((false, "NO_CONFIRMADO"));
    }

    [Fact]
    public void Un_periodo_ilegible_con_deuda_se_omite_y_marca_dato_parcial()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"con_deuda","totals":{"totalToPay":3000},
             "pendingPeriods":[{"period":"vigencia rara","totalToPay":1000},{"period":2026,"totalToPay":2000}]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        v.Confirmado.Should().BeTrue();
        v.DatoParcial.Should().BeTrue();
        v.Vigencias.Select(x => x.Anio).Should().Equal(2026);
    }

    [Fact]
    public void Una_referencia_o_un_archivo_con_caracteres_raros_no_se_copia()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"con_deuda","totals":{"totalToPay":1000},
             "pendingPeriods":[{"period":2026,"totalToPay":1000,"paymentReference":"REF <script>","fileId":"../otro"}]}}
            """;
        var vigencia = InterpreteImpuesto.Interpretar(json).Vigencias.Single();
        (vigencia.ReferenciaPago, vigencia.LiquidacionId).Should().Be((null, null));
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("desconocido")]
    public void Un_estado_que_no_es_terminal_no_confirma(string estado) =>
        InterpreteImpuesto.Interpretar("{\"status\":\"" + estado + "\",\"result\":{\"status\":\"paz_y_salvo\"}}").Codigo.Should().Be("NO_CONFIRMADO");

    [Fact]
    public void Una_solicitud_rechazada_conserva_el_error_code_y_los_estados_de_la_fuente()
    {
        const string json = """
            {"id":"ext-1","status":"failed","error_code":"invalid_params","result":{"status":"error"}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        (v.Confirmado, v.Codigo).Should().Be((false, "SOLICITUD_INVALIDA"));
        (v.EstadoFuente, v.EstadoResultadoFuente, v.CodigoErrorFuente).Should().Be(("failed", "error", "invalid_params"));
    }

    [Theory]
    [InlineData("parametros con espacios")]
    [InlineData("persona@example.invalid")]
    [InlineData("INVALID_PARAMS")]
    public void Un_error_code_con_forma_invalida_queda_no_reconocido_en_el_veredicto(string codigo)
    {
        var v = InterpreteImpuesto.Interpretar("{\"status\":\"failed\",\"error_code\":\"" + codigo + "\"}");
        v.CodigoErrorFuente.Should().Be("no_reconocido");
        v.ToString().Should().NotContain(codigo);
    }

    [Fact]
    public void Los_fixtures_v2_son_sinteticos()
    {
        FixturesImpuesto.Nombres().Should().HaveCount(19);
        foreach (var nombre in FixturesImpuesto.Nombres().Where(n => n.EndsWith(".json", StringComparison.Ordinal)))
        {
            var json = FixturesImpuesto.Texto(nombre);
            foreach (var placa in Regex.Matches(json, "[A-Z]{3}[0-9]{3}").Select(m => m.Value))
                placa.Should().StartWith("TST", $"{nombre}: placa sintética");
            foreach (var valor in Regex.Matches(json, "\"(?:sent|portal)\"\\s*:\\s*\"([^\"]+)\"").Select(m => m.Groups[1].Value)
                .Where(v => v.Contains(' ', StringComparison.Ordinal)))
                valor.Should().Contain("PRUEBA", $"{nombre}: sent/portal sintético");
            foreach (var dominio in Regex.Matches(json, "@[a-z0-9.-]+").Select(m => m.Value))
                dominio.Should().Be("@example.invalid", nombre);
            Regex.Matches(json, "\\b3\\d{9}\\b").Should().BeEmpty($"{nombre} no trae celulares");
        }

        FixturesImpuesto.Bytes("liquidacion-sintetica.pdf").AsSpan(0, 5).ToArray().Should().Equal("%PDF-"u8.ToArray());
    }
    // HU #14959 (contrato del webhook §4.2.1) — fiscalProcesses por vigencia: se copian saneados (sin caracteres de control,
    // espacios colapsados, descripción ≤ 300 y lo demás ≤ 64, vacío = null), un proceso todo-null se descarta y una vigencia sin
    // totalToPay (null o ausente) queda «por confirmar» con valor 0. La ausencia del arreglo (avisos viejos) es [].
    [Fact]
    public void FiscalProcesses_se_leen_saneados_y_sin_totalToPay_la_vigencia_queda_por_confirmar()
    {
        var largo = new string('D', 400);
        var json = """
            {"status":"succeeded","result":{"status":"con_deuda","totals":{"totalToPay":884000},"pendingPeriods":[
              {"period":2024,"totalToPay":null,"fiscalProcesses":[
                {"code":13,"description":"  Ejecutoria\u0007 de la\n  Liquidación   de Aforo ","status":null,"resolutionNumber":null},
                {"code":null,"description":null,"status":null,"resolutionNumber":null},
                {"code":"   ","description":"","status":"EN PROCESO","resolutionNumber":"RES-2024-001"},
                "no es un objeto"]},
              {"period":2025,"fiscalProcesses":[{"code":"CODIGO","description":"LARGO","status":"ESTADO","resolutionNumber":"RESOLUCION"}]},
              {"period":2026,"totalToPay":884000,"fiscalProcesses":[]},
              {"period":2027,"totalToPay":100,"fiscalProcesses":null}]}}
            """
            .Replace("\"LARGO\"", "\"" + largo + "\"", StringComparison.Ordinal)
            .Replace("\"CODIGO\"", "\"" + new string('C', 70) + "\"", StringComparison.Ordinal)
            .Replace("\"ESTADO\"", "\"" + new string('E', 70) + "\"", StringComparison.Ordinal)
            .Replace("\"RESOLUCION\"", "\"" + new string('R', 70) + "\"", StringComparison.Ordinal);

        var v = InterpreteImpuesto.Interpretar(json);

        v.Vigencias.Select(x => (x.Anio, x.Valor, x.ValorPorConfirmar)).Should().Equal(
            (2024, 0L, true), (2025, 0L, true), (2026, 884_000L, false), (2027, 100L, false));
        v.Vigencias[0].ProcesosFiscales.Should().Equal(
            new ProcesoFiscalLeido("13", "Ejecutoria de la Liquidación de Aforo", null, null),
            new ProcesoFiscalLeido(null, null, "EN PROCESO", "RES-2024-001"));
        var recortado = v.Vigencias[1].ProcesosFiscales.Should().ContainSingle().Subject;
        (recortado.Codigo, recortado.Descripcion, recortado.Estado, recortado.Resolucion).Should().Be(
            (new string('C', 64), new string('D', 300), new string('E', 64), new string('R', 64)));
        v.Vigencias[2].ProcesosFiscales.Should().BeEmpty();
        v.Vigencias[3].ProcesosFiscales.Should().BeEmpty("fiscalProcesses null se trata como []");
    }

    // HU #14959 — tope de 20 procesos por vigencia (los primeros, en el orden del portal); los avisos viejos sin el campo dan [].
    [Fact]
    public void FiscalProcesses_se_cortan_en_20_y_su_ausencia_es_lista_vacia()
    {
        var procesos = string.Join(",", Enumerable.Range(1, 25).Select(i => $$$"""{"code":"{{{i}}}","description":"Oficio {{{i}}}"}"""));
        var v = InterpreteImpuesto.Interpretar(
            $$$"""{"status":"succeeded","result":{"status":"con_deuda","pendingPeriods":[{"period":2025,"totalToPay":5000,"fiscalProcesses":[{{{procesos}}}]}]}}""");

        v.Vigencias.Should().ContainSingle().Which.ProcesosFiscales.Select(p => p.Codigo).Should().Equal(Enumerable.Range(1, 20).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var viejo = InterpreteImpuesto.Interpretar(FixturesImpuesto.Texto("resultado-con-deuda.json"));
        viejo.Vigencias.Should().AllSatisfy(x =>
        {
            x.ProcesosFiscales.Should().BeEmpty();
            x.ValorPorConfirmar.Should().BeFalse("el fixture trae totalToPay");
        });
    }

    // HU #14959 (contrato del webhook §4.6) — documents[] de Bolívar: se copian saneados (descripción ≤ 300, número ≤ 64, sin
    // caracteres de control), un tipo desconocido no viaja, un fileId null o con forma insegura viaja sin archivo y una fecha
    // ilegible queda null. Disponible con o sin deuda.
    [Fact]
    public void Documents_de_bolivar_se_leen_saneados_descartan_el_tipo_raro_y_sin_fileId_viajan_sin_archivo()
    {
        var json = """
            {"status":"succeeded","result":{"status":"con_deuda","totals":{"totalToPay":1000},
             "pendingPeriods":[{"period":2026,"totalToPay":1000}],
             "documents":[
               {"type":"payment_history","period":null,"number":null,"date":null,"description":"Historial de pagos","fileId":"archivo-historial-1"},
               {"type":"receipt_other","period":2026,"number":"X","date":"2026-01-01","description":"Otro","fileId":"archivo-raro"},
               {"type":"account_statement","period":null,"number":null,"date":"no es fecha","description":" Estado\u0007 de   cuenta ","fileId":null},
               "no es un objeto",
               {"type":"notification","period":2026,"number":"GOB-SINTETICO-1","date":"2026-01-26","description":"NOTIFICACION FACTURA 2026","fileId":"../otro"}]}}
            """;

        var v = InterpreteImpuesto.Interpretar(json);

        (v.Confirmado, v.TieneDeuda).Should().Be((true, true));
        v.Documentos.Should().Equal(
            new DocumentoPortalLeido(TipoDocumentoPortalLeido.HistorialPagos, null, null, null, "Historial de pagos", "archivo-historial-1"),
            new DocumentoPortalLeido(TipoDocumentoPortalLeido.EstadoCuenta, null, null, null, "Estado de cuenta", null),
            new DocumentoPortalLeido(TipoDocumentoPortalLeido.Notificacion, 2026, "GOB-SINTETICO-1", "2026-01-26", "NOTIFICACION FACTURA 2026", null));
        v.ConstanciaConsultaArchivoId.Should().BeNull();

        var largo = InterpreteImpuesto.Interpretar(
            """{"status":"succeeded","result":{"status":"paz_y_salvo","pendingPeriods":[],"documents":[{"type":"payment_history","number":"NUMERO","description":"LARGO","fileId":"a"}]}}"""
                .Replace("LARGO", new string('D', 400), StringComparison.Ordinal)
                .Replace("NUMERO", new string('N', 70), StringComparison.Ordinal));
        var doc = largo.Documentos.Should().ContainSingle("al día también viaja el historial").Subject;
        (doc.Descripcion, doc.Numero).Should().Be((new string('D', 300), new string('N', 64)));
    }

    // HU #14959 (§4.4) — consultationRecordFileId de Antioquia al día: se copia como constancia, no como paz y salvo; un id con forma
    // insegura no se copia.
    [Fact]
    public void ConsultationRecordFileId_de_antioquia_es_constancia_y_no_paz_y_salvo()
    {
        const string json = """
            {"status":"succeeded","result":{"status":"paz_y_salvo","totals":{"totalToPay":0},"pendingPeriods":[],
             "clearance":{"number":null,"fileId":null},"consultationRecordFileId":"constancia-sintetica-1","documents":[],
             "warnings":[{"code":"clearance_unavailable"}]}}
            """;
        var v = InterpreteImpuesto.Interpretar(json);
        (v.Confirmado, v.TieneDeuda, v.PazYSalvoArchivoId, v.ConstanciaConsultaArchivoId).Should().Be((true, false, (string?)null, "constancia-sintetica-1"));
        v.Documentos.Should().BeEmpty();

        InterpreteImpuesto.Interpretar(json.Replace("constancia-sintetica-1", "../x", StringComparison.Ordinal))
            .ConstanciaConsultaArchivoId.Should().BeNull();
    }

    // HU #14959 — tope de 20 documentos; un aviso viejo (sin documents ni consultationRecordFileId) da [] y null con el resto idéntico;
    // un error no los trae.
    [Fact]
    public void Documents_se_cortan_en_20_y_un_aviso_viejo_da_vacio_con_lo_demas_identico()
    {
        var docs = string.Join(",", Enumerable.Range(1, 25).Select(i => $$$"""{"type":"notification","period":2026,"number":"N{{{i}}}","fileId":"f{{{i}}}"}"""));
        var v = InterpreteImpuesto.Interpretar(
            $$$"""{"status":"succeeded","result":{"status":"paz_y_salvo","pendingPeriods":[],"documents":[{{{docs}}}]}}""");
        v.Documentos.Select(d => d.Numero).Should().Equal(Enumerable.Range(1, 20).Select(i => "N" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var texto = FixturesImpuesto.Texto("resultado-con-deuda.json");
        var viejo = InterpreteImpuesto.Interpretar(texto);
        viejo.Documentos.Should().BeEmpty();
        viejo.ConstanciaConsultaArchivoId.Should().BeNull();

        InterpreteImpuesto.Interpretar("{\"status\":\"failed\",\"error_code\":\"portal_rejected\",\"result\":{\"status\":\"error\",\"documents\":[{\"type\":\"payment_history\",\"fileId\":\"a\"}]}}")
            .Documentos.Should().BeEmpty("solo el veredicto confirmado los trae");
    }
}
