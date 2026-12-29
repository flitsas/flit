using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Consultas.Fuentes;
using Flit.Diagnostico.Api.Modulos.Consultas.Mapeos;
using Flit.Diagnostico.Domain.Consultas;
using FluentAssertions;
using Xunit;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// C3-7 — cada clave de chequeo del impuesto es su <c>tipo_error</c>; la deuda sin monto no se guarda como cero;
/// el dato parcial no arma resultado y la respuesta OK del bus se conserva cifrada.
/// </summary>
public sealed class MapeoImpuestoTests
{
    [Theory]
    [InlineData("impuesto_no_confirmado", "NO_CONFIRMADO", ClaseError.Definitivo)]
    [InlineData("impuesto_timeout", "TIMEOUT", ClaseError.Transitorio)]
    [InlineData("impuesto_http_5xx", "HTTP_5XX", ClaseError.Transitorio)]
    [InlineData("impuesto_modelo_no_aceptado", "MODELO_NO_ACEPTADO", ClaseError.Definitivo)]
    [InlineData("impuesto_documento_no_coincide", "DOCUMENTO_NO_COINCIDE", ClaseError.Definitivo)]
    [InlineData("impuesto_vehiculo_no_encontrado", "VEHICULO_NO_ENCONTRADO", ClaseError.Definitivo)]
    [InlineData("impuesto_vehiculo_no_consultable", "VEHICULO_NO_CONSULTABLE", ClaseError.Definitivo)]
    [InlineData("impuesto_requiere_actualizacion", "REQUIERE_ACTUALIZACION", ClaseError.Definitivo)]
    [InlineData("impuesto_autenticacion", "AUTENTICACION", ClaseError.Definitivo)]
    [InlineData("impuesto_respuesta_invalida", "RESPUESTA_INVALIDA", ClaseError.Definitivo)]
    [InlineData("impuesto_documento_no_homologado", "DOCUMENTO_NO_HOMOLOGADO", ClaseError.Definitivo)]
    [InlineData("impuesto_red", "RED", ClaseError.Transitorio)]
    [InlineData("impuesto_limite", "LIMITE_PROVEEDOR", ClaseError.Transitorio)]
    [InlineData("impuesto_rechazo", "ESTADO_NO_OK", ClaseError.Definitivo)]
    [InlineData("impuesto_caida", "HTTP_5XX", ClaseError.Transitorio)]
    [InlineData("impuesto_estado_no_ok", "ESTADO_NO_OK", ClaseError.Definitivo)]
    [InlineData("impuesto_credencial_no_configurada", "CREDENCIAL_NO_CONFIGURADA", ClaseError.Definitivo)]
    [InlineData("impuesto_no_confirmado_tiempo", "NO_CONFIRMADO_TIEMPO", ClaseError.Transitorio)]
    [InlineData("impuesto_solicitud_invalida", "SOLICITUD_INVALIDA", ClaseError.Definitivo)]
    [InlineData("impuesto_fuente_inactiva", "FUENTE_INACTIVA", ClaseError.Transitorio)]
    [InlineData("impuesto_captcha_bloqueado", "CAPTCHA_BLOQUEADO", ClaseError.Transitorio)]
    [InlineData("impuesto_propietario_no_coincide", "PROPIETARIO_NO_COINCIDE", ClaseError.Definitivo)]
    [InlineData("impuesto_portal_rechazo", "PORTAL_RECHAZO", ClaseError.Definitivo)]
    [InlineData("impuesto_portal_fallo", "PORTAL_FALLO", ClaseError.Definitivo)]
    [InlineData("impuesto_portal_cambio", "PORTAL_CAMBIO", ClaseError.Definitivo)]
    [InlineData("impuesto_portal_tiempo", "PORTAL_TIEMPO", ClaseError.Definitivo)]
    [InlineData("impuesto_portal_acceso", "PORTAL_ACCESO", ClaseError.Definitivo)]
    [InlineData("impuesto_placa_no_inscrita", "PLACA_NO_INSCRITA", ClaseError.Definitivo)]
    public void Cada_clave_de_chequeo_produce_su_tipo_error_y_su_clase(string clave, string tipo, ClaseError clase)
    {
        var respuesta = ConChequeo(clave);
        respuesta.DatoParcial = false;
        respuesta.MontoInformado = true;
        respuesta.MontoTotal = 99_000;
        respuesta.TieneDeuda = true;

        var mapeada = MapeoImpuesto.Mapear(respuesta, "05");

        mapeada.Resultado.Should().BeNull();
        mapeada.Error!.TipoError.Should().Be(tipo);
        mapeada.Error.Clase.Should().Be(clase);
        mapeada.Error.Mensaje.Should().Be("El impuesto no quedó confirmado.");
    }

    [Fact]
    public void Una_solicitud_invalida_tiene_tipo_propio_definitivo_y_no_ESTADO_NO_OK_ni_HTTP_5XX()
    {
        var mapeada = MapeoImpuesto.Mapear(ConChequeo("impuesto_solicitud_invalida"), "05");

        mapeada.Resultado.Should().BeNull();
        mapeada.Error!.TipoError.Should().Be("SOLICITUD_INVALIDA").And.NotBe("ESTADO_NO_OK").And.NotBe("HTTP_5XX");
        ClasificadorErrores.Clasificar(mapeada.Error.TipoError).Should().Be(ClaseError.Definitivo, "no se reintenta solo");
        mapeada.Error.Mensaje.Should().NotContain("El proveedor no respondió");
    }

    [Fact]
    public void Deuda_sin_monto_informado_deja_monto_total_null()
    {
        var respuesta = Confirmada(tieneDeuda: true, montoInformado: false);
        respuesta.MontoTotal = 0;

        var json = JsonSerializer.Serialize(MapeoImpuesto.Mapear(respuesta, "50").Resultado, EjecutorPorPersonas.Json);

        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("tiene_deuda").GetBoolean().Should().BeTrue();
        doc.RootElement.TryGetProperty("monto_total", out _).Should().BeFalse();
        json.Should().NotContain("\"monto_total\":0");
    }

    [Fact]
    public void Resultado_conserva_el_vacio_como_null()
    {
        var respuesta = Confirmada(tieneDeuda: false, montoInformado: false);
        respuesta.PeriodoCertificacion = "  ";
        respuesta.FechaConsultaProveedor = "";
        respuesta.LiquidacionConsolidadaId = " ";
        respuesta.InteresesMora = -1;
        respuesta.UltimoPago = new UltimoPagoImpuesto { Fecha = "  " };

        var resultado = MapeoImpuesto.Mapear(respuesta, "52").Resultado!;

        resultado.TieneDeuda.Should().BeFalse();
        resultado.MontoTotal.Should().BeNull();
        resultado.InteresesMora.Should().BeNull();
        resultado.Sanciones.Should().BeNull();
        resultado.AvaluoComercial.Should().BeNull();
        resultado.UltimoPago.Should().BeNull();
        resultado.LiquidacionConsolidadaId.Should().BeNull();
        resultado.PazYSalvoArchivoId.Should().BeNull();
        resultado.PeriodoCertificacion.Should().BeNull();
        resultado.FechaConsultaProveedor.Should().BeNull();
    }

    [Fact]
    public void Paz_y_salvo_guarda_el_archivo_en_el_payload_y_un_id_en_blanco_queda_fuera()
    {
        var conArchivo = Confirmada(tieneDeuda: false, montoInformado: false);
        conArchivo.PazYSalvoArchivoId = "archivo-paz-1";
        var json = JsonSerializer.Serialize(MapeoImpuesto.Mapear(conArchivo, "76").Resultado, EjecutorPorPersonas.Json);
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetProperty("paz_y_salvo_archivo_id").GetString().Should().Be("archivo-paz-1");
        doc.RootElement.GetProperty("tiene_deuda").GetBoolean().Should().BeFalse();

        var vacio = Confirmada(tieneDeuda: false, montoInformado: false);
        vacio.PazYSalvoArchivoId = " ";
        var sin = MapeoImpuesto.Mapear(vacio, "76").Resultado!;
        sin.PazYSalvoArchivoId.Should().BeNull();
        JsonSerializer.Serialize(sin, EjecutorPorPersonas.Json).Should().NotContain("paz_y_salvo_archivo_id");
    }

    // HU #14959 (§4.4 y §4.6) — el payload de la celda guarda documentos_portal {tipo, anio, numero, fecha, descripcion, archivo_id}
    // en el orden de la fuente (un tipo sin especificar no se guarda) y constancia_consulta_archivo_id. Una respuesta sin ellos
    // (aviso viejo) serializa exactamente igual que antes: sin las dos claves.
    [Fact]
    public void Documentos_del_portal_y_constancia_se_guardan_en_el_payload_y_sin_ellos_el_payload_no_cambia()
    {
        var con = Confirmada(tieneDeuda: true, montoInformado: false);
        con.Documentos.Add(new DocumentoPortalImpuesto { Tipo = TipoDocumentoPortalImpuesto.HistorialPagos, Descripcion = "Historial de pagos", ArchivoId = "archivo-historial" });
        con.Documentos.Add(new DocumentoPortalImpuesto { Tipo = TipoDocumentoPortalImpuesto.Unspecified, Descripcion = "raro", ArchivoId = "archivo-raro" });
        con.Documentos.Add(new DocumentoPortalImpuesto { Tipo = TipoDocumentoPortalImpuesto.EstadoCuenta, Descripcion = " Estado de cuenta " });
        con.Documentos.Add(new DocumentoPortalImpuesto
        {
            Tipo = TipoDocumentoPortalImpuesto.Notificacion, Anio = 2026, Numero = "GOB-SINTETICO-1", Fecha = "2026-01-26",
            Descripcion = "NOTIFICACION FACTURA 2026", ArchivoId = "archivo-notif",
        });
        con.ConstanciaConsultaArchivoId = "constancia-1";

        var json = JsonSerializer.Serialize(MapeoImpuesto.Mapear(con, "13").Resultado, EjecutorPorPersonas.Json);
        using var doc = JsonDocument.Parse(json);
        var docs = doc.RootElement.GetProperty("documentos_portal").EnumerateArray().ToList();
        docs.Select(d => d.GetProperty("tipo").GetString()).Should().Equal("HISTORIAL_PAGOS", "ESTADO_CUENTA", "NOTIFICACION");
        docs[0].GetProperty("archivo_id").GetString().Should().Be("archivo-historial");
        docs[1].GetProperty("descripcion").GetString().Should().Be("Estado de cuenta");
        docs[1].TryGetProperty("archivo_id", out _).Should().BeFalse("sin archivo no se guarda el id");
        (docs[2].GetProperty("anio").GetInt32(), docs[2].GetProperty("numero").GetString(), docs[2].GetProperty("fecha").GetString(), docs[2].GetProperty("archivo_id").GetString())
            .Should().Be((2026, "GOB-SINTETICO-1", "2026-01-26", "archivo-notif"));
        doc.RootElement.GetProperty("constancia_consulta_archivo_id").GetString().Should().Be("constancia-1");

        var viejo = JsonSerializer.Serialize(MapeoImpuesto.Mapear(Confirmada(tieneDeuda: true, montoInformado: false), "13").Resultado, EjecutorPorPersonas.Json);
        viejo.Should().NotContain("documentos_portal").And.NotContain("constancia_consulta_archivo_id");
    }

    [Fact]
    public void Error_con_dato_parcial_no_arma_monto_y_la_respuesta_ok_se_puede_cifrar()
    {
        var respuesta = ConChequeo("impuesto_no_confirmado");
        respuesta.DatoParcial = true;
        respuesta.TieneDeuda = true;
        respuesta.MontoInformado = true;
        respuesta.MontoTotal = 120_000;

        var mapeada = MapeoImpuesto.Mapear(respuesta, "05");
        mapeada.Resultado.Should().BeNull();
        mapeada.Error!.TipoError.Should().Be("NO_CONFIRMADO");

        var cruda = Google.Protobuf.JsonFormatter.Default.Format(respuesta);
        using var documento = JsonDocument.Parse(cruda);
        var data = new ResultadoConsultaDiagnostico(
            Guid.NewGuid(), Guid.NewGuid(), null, "impuesto", ResultadoConsultaDiagnostico.EstadoOk, null,
            documento.RootElement.Clone(), 10, false);
        var protector = new ProtectorDePrueba();
        var cifrada = RespuestaFuenteCelda.AlAplicar(protector, Fuente.ImpuestoDepartamental, null, null, RespuestaFuenteCelda.Cruda(data), payloadResultado: null);

        cifrada.Should().NotBeNull();
        RespuestaFuenteCelda.TryLeerVehiculo(protector, cifrada, out var leida).Should().BeTrue();
        leida!.Value.GetProperty("datoParcial").GetBoolean().Should().BeTrue();
        leida.Value.GetProperty("montoTotal").GetString().Should().NotBeNull();
    }

    private static ConsultarImpuestoVehicularResponse Confirmada(bool tieneDeuda, bool montoInformado) => new()
    {
        Resultado = new ResultadoConsulta
        {
            Proveedor = "impuesto_simulado",
            Chequeos = { new Chequeo { Clave = "impuesto", Estado = tieneDeuda ? EstadoChequeo.Fail : EstadoChequeo.Ok } },
        },
        TieneDeuda = tieneDeuda,
        MontoInformado = montoInformado,
    };

    private static ConsultarImpuestoVehicularResponse ConChequeo(string clave) => new()
    {
        Resultado = new ResultadoConsulta
        {
            Proveedor = "impuesto_simulado",
            Chequeos = { new Chequeo { Clave = clave, Estado = EstadoChequeo.Error, Etiqueta = "texto del proveedor que no se copia" } },
        },
    };

    private sealed class ProtectorDePrueba : IProtectorRespuestaFuente
    {
        public byte[] Proteger(string texto) => System.Text.Encoding.UTF8.GetBytes(texto);

        public string Desproteger(byte[] cifrado) => System.Text.Encoding.UTF8.GetString(cifrado);
    }
}
