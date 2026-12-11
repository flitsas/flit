using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Recibos;
using Flit.Impuestos.Api.Modulos.Resultados;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Flota;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Recibos;

/// <summary>
/// HU #14959 (contrato del webhook §4.1, §4.4, §4.6 y §10) — <c>result.documents[]</c> (historial de pagos, estado de cuenta y
/// notificaciones del portal; hoy Bolívar) y <c>result.consultationRecordFileId</c> (constancia de consulta de FLIT; hoy Antioquia
/// al día) se guardan como recibos con su tipo: <c>HISTORIAL_PAGOS</c>, <c>ESTADO_CUENTA</c>, <c>NOTIFICACION</c> (con su
/// <c>period</c> como vigencia) y <c>CONSTANCIA_CONSULTA</c>. Un aviso sin esos campos declara exactamente los recibos de antes; un
/// tipo desconocido se ignora; un <c>fileId</c> null no crea recibo; si dos entradas comparten <c>fileId</c>, manda la primera.
/// Ningún documento nuevo es paz y salvo ni cambia la clasificación del resultado. El detalle del ítem, el detalle de la placa y la
/// descarga los muestran con su tipo.
/// </summary>
/// <example>
/// <code>
/// var declarados = DescargaRecibos.Declarados(ConsultaBolivar());
/// declarados.Select(d => CodigosDeEnum.Codigo(d.Tipo)); // VIGENCIA, HISTORIAL_PAGOS, ESTADO_CUENTA, NOTIFICACION
/// </code>
/// </example>
public sealed class DocumentosDelPortalTests
{
    private const string DocumentosBolivar = """
        [{"type":"payment_history","period":null,"number":null,"date":null,"description":"Historial de pagos","fileId":"dh"},
         {"type":"account_statement","period":null,"number":null,"date":null,"description":"Estado de cuenta","fileId":"de"},
         {"type":"notification","period":2026,"number":"GOB20260046233","date":"2026-01-26","description":"NOTIFICACION FACTURA 2026","fileId":"dn"}]
        """;

    // ── Declarados (aviso → recibos) ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Aviso_de_Bolivar_con_tres_documentos_declara_tres_recibos_con_su_tipo_y_la_notificacion_con_su_vigencia()
    {
        var declarados = Codigos(DescargaRecibos.Declarados(Consulta([("2025", "f1")], documentos: DocumentosBolivar)));

        declarados.Should().Equal(
            ("f1", "VIGENCIA", "2025"),
            ("dh", "HISTORIAL_PAGOS", ""),
            ("de", "ESTADO_CUENTA", ""),
            ("dn", "NOTIFICACION", "2026"));
    }

    [Fact]
    public void Aviso_de_Antioquia_al_dia_con_constancia_declara_CONSTANCIA_CONSULTA_y_ningun_paz_y_salvo()
    {
        var consulta = Consulta([], pazYSalvo: null, clearanceSinArchivo: true, constancia: "fk");

        var declarados = Codigos(DescargaRecibos.Declarados(consulta));

        declarados.Should().Equal(("fk", "CONSTANCIA_CONSULTA", ""));
    }

    [Fact]
    public void Aviso_anterior_sin_documents_ni_constancia_declara_exactamente_los_recibos_de_antes()
    {
        var viejo = Consulta([("2024", "f1"), ("2025", "f2")], consolidado: "fc", pazYSalvo: "fp", sinCamposNuevos: true);
        var vacio = Consulta([("2024", "f1"), ("2025", "f2")], consolidado: "fc", pazYSalvo: "fp", documentos: "[]");

        Codigos(DescargaRecibos.Declarados(viejo)).Should().Equal(
            ("f1", "VIGENCIA", "2024"), ("f2", "VIGENCIA", "2025"), ("fc", "CONSOLIDADO", ""), ("fp", "PAZ_Y_SALVO", ""));
        Codigos(DescargaRecibos.Declarados(vacio)).Should().Equal(Codigos(DescargaRecibos.Declarados(viejo)));
    }

    [Fact]
    public void Tipo_desconocido_fileId_null_y_entradas_mal_formadas_se_ignoran()
    {
        const string documentos = """
            [{"type":"tax_certificate","fileId":"dx"},
             {"type":"payment_history","fileId":null},
             {"type":"notification","period":2025},
             {"type":null,"fileId":"dy"},
             "account_statement",
             {"type":"account_statement","fileId":"de"}]
            """;

        Codigos(DescargaRecibos.Declarados(Consulta([], documentos: documentos))).Should().Equal(("de", "ESTADO_CUENTA", ""));
        Codigos(DescargaRecibos.Declarados(Consulta([], documentos: "\"no es arreglo\"", constancia: null))).Should().BeEmpty();
    }

    [Fact]
    public void Si_dos_entradas_comparten_fileId_manda_la_primera()
    {
        const string documentos = """
            [{"type":"account_statement","fileId":"f1"},
             {"type":"payment_history","fileId":"dh"},
             {"type":"notification","period":2026,"fileId":"dh"}]
            """;

        var declarados = Codigos(DescargaRecibos.Declarados(Consulta([("2025", "f1")], documentos: documentos, constancia: "f1")));

        declarados.Should().Equal(("f1", "VIGENCIA", "2025"), ("dh", "HISTORIAL_PAGOS", "2026"));
    }

    [Fact]
    public void El_estado_de_cuenta_no_hace_paz_y_salvo_ni_cambia_la_lectura_del_resultado()
    {
        var con = LectorResultado.DesdeConsulta(Consulta([("2025", "f1")], documentos: DocumentosBolivar))!;
        var sin = LectorResultado.DesdeConsulta(Consulta([("2025", "f1")], sinCamposNuevos: true))!;

        con.PazYSalvoArchivoId.Should().BeNull("el estado de cuenta no es paz y salvo (§4.6)");
        con.ResultadoStatus.Should().Be("con_deuda");
        DescargaRecibos.Declarados(Consulta([("2025", "f1")], documentos: DocumentosBolivar))
            .Should().NotContain(d => d.Tipo == TipoRecibo.PazYSalvo).And.ContainSingle(d => d.Tipo == TipoRecibo.Vigencia);
        Clasificacion(con).Should().Be(Clasificacion(sin));
    }

    // ── LectorResultado ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Aviso_con_solo_documentos_o_constancia_pide_la_descarga_sin_cambiar_la_clasificacion()
    {
        var soloDocumentos = LectorResultado.DesdeConsulta(Consulta([], clearanceSinArchivo: true, documentos: DocumentosBolivar))!;
        var soloConstancia = LectorResultado.DesdeConsulta(Consulta([], clearanceSinArchivo: true, constancia: "fk"))!;
        var sinNada = LectorResultado.DesdeConsulta(Consulta([], clearanceSinArchivo: true, sinCamposNuevos: true))!;

        soloDocumentos.TieneArchivos.Should().BeTrue("sin la descarga los documentos nunca quedan como recibo");
        soloConstancia.TieneArchivos.Should().BeTrue();
        sinNada.TieneArchivos.Should().BeFalse("un aviso viejo sin archivos sigue sin pedir descarga");
        soloConstancia.PazYSalvoArchivoId.Should().BeNull("la constancia de consulta no acredita la obligación (§4.4)");
        Clasificacion(soloDocumentos).Should().Be(Clasificacion(sinNada));
        Clasificacion(soloConstancia).Should().Be(Clasificacion(sinNada));
    }

    // ── Flujo completo: aplicar, descargar y mostrar ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task El_aviso_de_Bolivar_guarda_los_documentos_con_su_tipo_y_el_detalle_del_item_y_la_descarga_los_muestran()
    {
        var ct = TestContext.Current.CancellationToken;
        var archivos = new ArchivosDelProveedor();
        await using var api = await M.ConApiAsync(archivos.Proveedor());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await DescargaRecibosTests.ItemConResultadoAsync(
            api, Consulta([("2025", "f1")], documentos: DocumentosBolivar, constancia: "fk"), ct);

        var r = await DescargaRecibosTests.DescargarAsync(api, empresa, item, ct);

        r.Guardados.Should().Be(5);
        archivos.Pedidos.Should().BeEquivalentTo(["f1", "dh", "de", "dn", "fk"]);
        var recibos = await DescargaRecibosTests.RecibosAsync(api, empresa, item, ct);
        recibos.Select(x => (x.FileIdApi, CodigosDeEnum.Codigo(x.Tipo), string.Join(',', x.Periodos))).Should().BeEquivalentTo([
            ("f1", "VIGENCIA", "2025"), ("dh", "HISTORIAL_PAGOS", ""), ("de", "ESTADO_CUENTA", ""), ("dn", "NOTIFICACION", "2026"),
            ("fk", "CONSTANCIA_CONSULTA", "")]);
        recibos.Should().OnlyContain(x => x.Estado == EstadoRecibo.Guardado);

        Guid lote;
        await using (var db = api.Contexto(empresa))
        {
            lote = await db.Set<LiquidacionItem>().Where(i => i.Id == item).Select(i => i.LiquidacionId).SingleAsync(ct);
            (await db.Set<LiquidacionItemIntento>().Where(i => i.ItemId == item).Select(i => i.PazYSalvoArchivoId).SingleAsync(ct))
                .Should().BeNull("ningún documento del portal ni la constancia es paz y salvo");
        }

        var cliente = api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.LiquidacionesVer, Permisos.RecibosDescargar]));
        using var detalle = JsonDocument.Parse(await cliente.GetStringAsync($"/api/v1/impuestos/liquidaciones/{lote}/items/{item}", ct));
        detalle.RootElement.GetProperty("recibos").EnumerateArray().Select(x => x.GetProperty("tipo").GetString())
            .Should().BeEquivalentTo(["VIGENCIA", "HISTORIAL_PAGOS", "ESTADO_CUENTA", "NOTIFICACION", "CONSTANCIA_CONSULTA"]);

        var nombres = new List<string?>();
        foreach (var recibo in recibos.Where(x => x.FileIdApi != "f1").OrderBy(x => x.FileIdApi))
        {
            using var pdf = await cliente.GetAsync($"/api/v1/impuestos/liquidaciones/{lote}/items/{item}/recibos/{recibo.Id}", ct);
            pdf.StatusCode.Should().Be(HttpStatusCode.OK);
            nombres.Add(pdf.Content.Headers.ContentDisposition!.FileNameStar);
        }

        nombres.Should().Equal(
            "recibo-LHQ479-estado-de-cuenta.pdf",
            "recibo-LHQ479-historial-de-pagos.pdf",
            "recibo-LHQ479-notificacion-2026.pdf",
            "recibo-LHQ479-constancia-de-consulta.pdf");
    }

    [Fact]
    public async Task El_detalle_de_la_placa_lista_los_documentos_con_su_tipo_y_los_recibos_de_siempre_igual()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EjecucionesPlacaTests.SembrarAsync(api, empresa, "GNO638", ct,
            new EjecucionesPlacaTests.Ejecucion(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero)));
        await using (var db = api.Contexto(empresa))
        {
            var item = await db.Set<LiquidacionItem>().Where(i => i.Placa == "GNO638").Select(i => i.Id).SingleAsync(ct);
            foreach (var (fileId, tipo, periodos) in new (string FileId, string Tipo, string[] Periodos)[]
            {
                ("f1", "VIGENCIA", ["2025"]), ("fc", "CONSOLIDADO", []), ("fp", "PAZ_Y_SALVO", []),
                ("dh", "HISTORIAL_PAGOS", []), ("de", "ESTADO_CUENTA", []), ("dn", "NOTIFICACION", ["2026"]), ("fk", "CONSTANCIA_CONSULTA", []),
            })
            {
                await db.Database.ExecuteSqlAsync(
                    $"INSERT INTO impuestos.recibos (id, item_id, tenant_id, file_id_api, tipo, periodos, estado) VALUES ({Guid.CreateVersion7()}, {item}, {empresa}, {fileId}, {tipo}, {periodos}, 'PENDIENTE')",
                    ct);
            }
        }

        using var json = await EjecucionesPlacaTests.EjecucionesAsync(api, empresa, "GNO638", ct);

        var recibos = json.RootElement.GetProperty("items")[0].GetProperty("recibos").EnumerateArray()
            .Select(x => (x.GetProperty("tipo").GetString(), string.Join(',', x.GetProperty("periodos").EnumerateArray().Select(p => p.GetInt32()))))
            .ToList();
        recibos.Should().BeEquivalentTo([
            ("RECIBO", "2025"), ("RECIBO", ""), ("PAZ_Y_SALVO", ""),
            ("HISTORIAL_PAGOS", ""), ("ESTADO_CUENTA", ""), ("NOTIFICACION", "2026"), ("CONSTANCIA_CONSULTA", "")]);
    }

    // ── apoyo ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static List<(string FileId, string Tipo, string Periodos)> Codigos(IEnumerable<DescargaRecibos.ArchivoDeclarado> declarados) =>
        [.. declarados.Select(d => (d.FileId, CodigosDeEnum.Codigo(d.Tipo), string.Join(',', d.Periodos)))];

    /// <summary>Lo que clasifica el resultado (sin <see cref="ResultadoLeido.TieneArchivos"/>, que solo pide la descarga).</summary>
    private static string Clasificacion(ResultadoLeido r) =>
        string.Join('|', r.Status, r.ResultadoStatus, r.ErrorCodigo, r.TotalAPagar, r.PazYSalvoArchivoId, r.StatusMotivo,
            string.Join(',', r.Periodos.Select(p => $"{p.Periodo}:{p.TotalAPagar}:{p.FileId}")), string.Join(',', r.Warnings), r.WarningsJson);

    /// <summary>
    /// Una consulta <c>succeeded</c> con las vigencias dadas, los archivos del lote, <c>documents</c> (JSON crudo) y
    /// <c>consultationRecordFileId</c>. <paramref name="sinCamposNuevos"/> arma el aviso anterior al cambio (sin los dos campos).
    /// </summary>
    private static string Consulta(
        IReadOnlyList<(string Periodo, string? FileId)> periodos, string? consolidado = null, string? pazYSalvo = null, string documentos = "[]",
        string? constancia = null, bool clearanceSinArchivo = false, bool sinCamposNuevos = false)
    {
        var lista = string.Join(",", periodos.Select(p =>
            $$$"""{"period":{{{p.Periodo}}},"tax":100,"totalToPay":100,"otherCharges":[],"dueDate":"2026-11-30","paymentReference":null,"fileId":{{{Texto(p.FileId)}}}}"""));
        var estado = periodos.Count == 0 ? "paz_y_salvo" : "con_deuda";
        var paz = pazYSalvo is not null ? $$$"""{"number":null,"fileId":"{{{pazYSalvo}}}"}""" : clearanceSinArchivo ? """{"number":null,"fileId":null}""" : "null";
        var nuevos = sinCamposNuevos ? string.Empty : $$$""","consultationRecordFileId":{{{Texto(constancia)}}},"documents":{{{documentos}}}""";
        var warnings = clearanceSinArchivo ? """[{"code":"clearance_unavailable","message":"x"}]""" : "[]";
        return $$$"""{"id":"c-1","status":"succeeded","attempt":1,"error_code":null,"error_message":null,"file_errors":[],"callback_url":null,"result":{"status":"{{{estado}}}","plateNumber":"LHQ479","department":{"code":"13","name":"BOLIVAR"},"pendingPeriods":[{{{lista}}}],"totals":{"totalToPay":100},"lastPayment":null,"clearance":{{{paz}}},"consolidatedFileId":{{{Texto(consolidado)}}}{{{nuevos}}},"validations":[],"warnings":{{{warnings}}},"error":null}}""";
    }

    private static string Texto(string? valor) => valor is null ? "null" : $"\"{valor}\"";
}
