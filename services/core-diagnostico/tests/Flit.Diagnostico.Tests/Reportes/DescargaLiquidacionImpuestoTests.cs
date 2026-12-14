using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos.Consultas.Fuentes;
using Flit.Diagnostico.Api.Modulos.Reportes;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Reportes;

/// <summary>Descarga HTTP de liquidación: fileId del payload, 409 si no completa, mapeo gRPC.</summary>
public sealed class DescargaLiquidacionImpuestoTests
{
    private static readonly byte[] PdfMinimo = "%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n"u8.ToArray();

    private const string PayloadConLiquidacion =
        """{"monto_total":1000,"tiene_deuda":true,"vigencias":[{"anio":2025,"valor":1000,"pagada":false,"liquidacion_id":"file-2025"}],"liquidacion_consolidada_id":"file-cons","departamento_codigo":"05"}""";

    [Fact]
    public async Task Descarga_usa_fileId_del_payload_y_devuelve_pdf()
    {
        var ct = TestContext.Current.CancellationToken;
        var falsa = new ClienteConsultasFalsa(PdfMinimo);
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.RemoveAll<ClienteConsultas>();
            b.Services.AddSingleton<ClienteConsultas>(falsa);
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST900", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("TST900", Fuente.ImpuestoDepartamental), PayloadConLiquidacion, ct);

        var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, lote.Vehiculos.Single().Id, "2025"), ct);

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        (await resp.Content.ReadAsByteArrayAsync(ct)).Should().StartWith("%PDF-"u8.ToArray());
        falsa.UltimoArchivoId.Should().Be("file-2025");
    }

    [Fact]
    public async Task Paz_y_salvo_usa_el_id_del_payload_y_no_acepta_otro_archivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var falsa = new ClienteConsultasFalsa(PdfMinimo);
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.RemoveAll<ClienteConsultas>();
            b.Services.AddSingleton<ClienteConsultas>(falsa);
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST904", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        var vid = lote.Vehiculos.Single().Id;
        const string payload = """{"tiene_deuda":false,"vigencias":[],"paz_y_salvo_archivo_id":"archivo-paz-1","departamento_codigo":"76"}""";
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("TST904", Fuente.ImpuestoDepartamental), payload, ct);

        var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, vid, "paz-y-salvo"), ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentDisposition!.FileName.Should().Contain("paz-y-salvo");
        falsa.UltimoArchivoId.Should().Be("archivo-paz-1");

        var ajeno = await empresa.Cliente().GetAsync(Ruta(lote.Id, vid, "archivo-otro"), ct);
        ajeno.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ajeno.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("VIGENCIA_INVALIDA");
        falsa.UltimoArchivoId.Should().Be("archivo-paz-1");
    }

    [Fact]
    public async Task Paz_y_salvo_sin_archivo_en_el_payload_es_409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST905", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("TST905", Fuente.ImpuestoDepartamental),
            """{"tiene_deuda":false,"vigencias":[],"departamento_codigo":"68"}""", ct);

        var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, lote.Vehiculos.Single().Id, "paz-y-salvo"), ct);
        var cuerpo = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);

        resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        cuerpo.GetProperty("code").GetString().Should().Be(DescargaLiquidacionImpuesto.CodigoNoDisponible);
    }

    private const string PayloadConDocumentos =
        """{"tiene_deuda":true,"vigencias":[],"departamento_codigo":"13","constancia_consulta_archivo_id":"constancia-1","documentos_portal":[{"tipo":"HISTORIAL_PAGOS","descripcion":"Historial de pagos","archivo_id":"archivo-historial"},{"tipo":"ESTADO_CUENTA","descripcion":"Estado de cuenta"},{"tipo":"NOTIFICACION","anio":2026,"numero":"GOB-SINTETICO-1","fecha":"2026-01-26","archivo_id":"archivo-notif"}]}""";

    // HU #14959 (1.13.0) — documento-n descarga el n-ésimo de documentos_portal y constancia la constancia de consulta, con el id del
    // payload (el cliente no lo envía) y su nombre propio.
    [Fact]
    public async Task Documento_n_y_constancia_usan_el_id_del_payload_y_su_nombre()
    {
        var ct = TestContext.Current.CancellationToken;
        var falsa = new ClienteConsultasFalsa(PdfMinimo);
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.RemoveAll<ClienteConsultas>();
            b.Services.AddSingleton<ClienteConsultas>(falsa);
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST906", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        var vid = lote.Vehiculos.Single().Id;
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("TST906", Fuente.ImpuestoDepartamental), PayloadConDocumentos, ct);

        foreach (var (vigencia, archivo, nombre) in new[]
                 {
                     ("documento-1", "archivo-historial", "historial-pagos-TST906.pdf"),
                     ("documento-3", "archivo-notif", "notificacion-TST906-2026.pdf"),
                     ("constancia", "constancia-1", "constancia-TST906.pdf"),
                 })
        {
            var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, vid, vigencia), ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, vigencia);
            resp.Content.Headers.ContentDisposition!.FileName!.Trim('"').Should().Be(nombre);
            falsa.UltimoArchivoId.Should().Be(archivo, vigencia);
        }
    }

    // HU #14959 (1.13.0) — documento-n sin documento o sin archivo y constancia ausente son 409 LIQUIDACION_NO_DISPONIBLE, sin llamar a
    // la fuente; documento-0 y documento-21 no pasan el patrón (400 VIGENCIA_INVALIDA).
    [Fact]
    public async Task Documento_n_inexistente_o_sin_archivo_y_constancia_ausente_son_409_y_fuera_de_rango_400()
    {
        var ct = TestContext.Current.CancellationToken;
        var falsa = new ClienteConsultasFalsa(PdfMinimo);
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.RemoveAll<ClienteConsultas>();
            b.Services.AddSingleton<ClienteConsultas>(falsa);
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST907", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        var vid = lote.Vehiculos.Single().Id;
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("TST907", Fuente.ImpuestoDepartamental),
            PayloadConDocumentos.Replace("\"constancia_consulta_archivo_id\":\"constancia-1\",", "", StringComparison.Ordinal), ct);

        foreach (var vigencia in new[] { "documento-2", "documento-4", "documento-20", "constancia" })
        {
            var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, vid, vigencia), ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict, vigencia);
            (await resp.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be(DescargaLiquidacionImpuesto.CodigoNoDisponible);
        }

        foreach (var vigencia in new[] { "documento-0", "documento-21", "documento-archivo-historial", "constancia-consulta" })
        {
            var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, vid, vigencia), ct);
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, vigencia);
            (await resp.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("VIGENCIA_INVALIDA");
        }

        falsa.UltimoArchivoId.Should().BeNull("ningún id ajeno llega a la fuente");
    }

    [Fact]
    public async Task Celda_no_completada_es_409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST901", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);

        var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, lote.Vehiculos.Single().Id, "2025"), ct);
        var cuerpo = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);

        resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        cuerpo.GetProperty("code").GetString().Should().Be(DescargaLiquidacionImpuesto.CodigoNoDisponible);
    }

    [Fact]
    public async Task Otra_compania_es_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresas = DosEmpresas.En(api);
        var lote = await TableroAyudas.SembrarAsync(empresas.A, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST902", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        await TableroAyudas.PayloadAsync(empresas.A, lote.Celda("TST902", Fuente.ImpuestoDepartamental), PayloadConLiquidacion, ct);

        var resp = await empresas.B.Cliente().GetAsync(Ruta(lote.Id, lote.Vehiculos.Single().Id, "2025"), ct);

        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(StatusCode.NotFound, HttpStatusCode.NotFound, DescargaLiquidacionImpuesto.CodigoNoEncontrada)]
    [InlineData(StatusCode.FailedPrecondition, HttpStatusCode.Conflict, DescargaLiquidacionImpuesto.CodigoCredencialNoConfigurada)]
    [InlineData(StatusCode.PermissionDenied, HttpStatusCode.BadGateway, DescargaLiquidacionImpuesto.CodigoCredencialRechazada)]
    [InlineData(StatusCode.Unavailable, HttpStatusCode.ServiceUnavailable, DescargaLiquidacionImpuesto.CodigoFuenteNoDisponible)]
    public async Task Mapea_cada_codigo_grpc(StatusCode grpc, HttpStatusCode http, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.RemoveAll<ClienteConsultas>();
            b.Services.AddSingleton<ClienteConsultas>(new ClienteConsultasFalsa(null, grpc, code));
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental], vehiculos:
            [new("TST903", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("TST903", Fuente.ImpuestoDepartamental), PayloadConLiquidacion, ct);

        var resp = await empresa.Cliente().GetAsync(Ruta(lote.Id, lote.Vehiculos.Single().Id, "consolidada"), ct);
        var cuerpo = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);

        resp.StatusCode.Should().Be(http);
        cuerpo.GetProperty("code").GetString().Should().Be(code);
    }

    private static string Ruta(Guid id, Guid vid, string vigencia) =>
        Program.Prefijo + ReportesEndpoints.RutaLiquidacionImpuesto
            .Replace("{id:guid}", id.ToString(), StringComparison.Ordinal)
            .Replace("{vid:guid}", vid.ToString(), StringComparison.Ordinal)
            .Replace("{vigencia}", vigencia, StringComparison.Ordinal);

    private sealed class ClienteConsultasFalsa : ClienteConsultas
    {
        private readonly byte[]? _pdf;
        private readonly StatusCode? _error;
        private readonly string? _reason;

        public string? UltimoArchivoId { get; private set; }

        public ClienteConsultasFalsa(byte[]? pdf, StatusCode? error = null, string? reason = null)
            : base(null!, NullLogger<ClienteConsultas>.Instance)
        {
            _pdf = pdf;
            _error = error;
            _reason = reason;
        }

        public override async Task<RespuestaConsultas<T>> LlamarAsync<T>(
            Guid empresa, Func<ConsultasService.ConsultasServiceClient, CallOptions, AsyncUnaryCall<T>> llamada, CancellationToken ct)
            where T : class
        {
            if (_error is { } codigo)
            {
                return new RespuestaConsultas<T>(null, new ErrorConsulta("X", "x"))
                {
                    Codigo = codigo,
                    Reason = _reason,
                };
            }

            if (typeof(T) != typeof(DescargarLiquidacionImpuestoResponse))
                throw new InvalidOperationException("Solo descarga.");

            var eco = new Eco(_pdf!);
            using var call = llamada(eco, new CallOptions(cancellationToken: ct));
            var respuesta = await call.ResponseAsync.ConfigureAwait(false);
            UltimoArchivoId = eco.ArchivoId;
            return new RespuestaConsultas<T>(respuesta, null);
        }

        private sealed class Eco(byte[] pdf) : ConsultasService.ConsultasServiceClient
        {
            public string? ArchivoId { get; private set; }

            public override AsyncUnaryCall<DescargarLiquidacionImpuestoResponse> DescargarLiquidacionImpuestoAsync(
                DescargarLiquidacionImpuestoRequest request, CallOptions options)
            {
                ArchivoId = request.ArchivoId;
                var respuesta = new DescargarLiquidacionImpuestoResponse
                {
                    Contenido = ByteString.CopyFrom(pdf),
                    ContentType = "application/pdf",
                };
                return new AsyncUnaryCall<DescargarLiquidacionImpuestoResponse>(
                    Task.FromResult(respuesta), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
            }
        }
    }
}
