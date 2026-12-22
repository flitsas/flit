using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15196 — contrato teórico del servicio, derivado de su mapeo.</summary>
public sealed class ContratoTeoricoTests : BaseConsulta
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly ParametroServicio Cedula = new("cedula", ParametroServicio.OrigenUsuario, "Cédula", string.Empty, ParametroServicio.UbicacionCuerpo);
    private static readonly ParametroServicio Fijo = new("tipo", ParametroServicio.OrigenFijo, string.Empty, "CC-SECRETO-INTERNO", ParametroServicio.UbicacionCuerpo);

    private static JsonNode Generar(IReadOnlyList<ParametroServicio>? p = null, IReadOnlyList<CampoMapeo>? m = null) =>
        JsonNode.Parse(GeneradorContrato.Teorico("serv-1", p ?? [Cedula, Fijo], m ?? [new("vehiculo.placa", "Placa"), new("estado", "Estado")]))!;

    [Fact]
    public void ServicioNuevo_TraeSolicitudRespuestaCorrectaYCincoErrores_ConOrigenTeorico()
    {
        var servicio = ServicioCatalogo.Crear("NUEVO-1", "Nuevo", "Cat", Guid.NewGuid(), "admin", Ahora, [Cedula], "https://a.test/v1", "POST",
            [new CampoMapeo("vehiculo.placa", "Placa")]);

        servicio.ContratoOrigen.Should().Be(OrigenContrato.Teorico);
        servicio.ContratoProbadoEn.Should().BeNull();
        var c = JsonNode.Parse(servicio.Contrato!)!;
        c["solicitud"]!["metodo"]!.GetValue<string>().Should().Be("POST");
        c["solicitud"]!["ruta"]!.GetValue<string>().Should().Be("/api/v1/external/iruc/consultas/NUEVO-1");
        c["solicitud"]!["cabeceras"]!["Authorization"]!.GetValue<string>().Should().Be("Bearer <accessToken>");
        c["solicitud"]!["cuerpo"]!.AsObject().Select(k => k.Key).Should().Equal("cedula");
        c["respuestaCorrecta"]!["estado"]!.GetValue<int>().Should().Be(200);
        c["respuestaCorrecta"]!["cuerpo"]!["datos"]!["Placa"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        c["respuestaCorrecta"]!["cuerpo"]!["mensaje"].Should().NotBeNull();
        c["respuestaCorrecta"]!["cuerpo"]!["cupoRestante"].Should().NotBeNull();
    }

    [Fact]
    public void ErroresFijos_SonLosCinco_Y_ElCuerpoNoRevelaParametrosFijosNiProveedor()
    {
        var c = Generar();
        var errores = c["errores"]!.AsArray();

        errores.Select(e => (e!["estado"]!.GetValue<int>(), e["codigo"]!.GetValue<string>())).Should().Equal(
            (400, "dato_requerido"), (401, "pase_vencido"), (404, "no_habilitado"), (409, "cupo_agotado"), (502, "proveedor_no_responde"));
        c.ToJsonString().Should().NotContain("CC-SECRETO-INTERNO").And.NotContain("tipo");
    }

    [Fact]
    public void Error502_DiceQueNoDescuentaCupo()
    {
        var e502 = Generar()["errores"]!.AsArray().Single(e => e!["estado"]!.GetValue<int>() == 502)!;
        e502["nota"]!.GetValue<string>().Should().Contain("No descuenta cupo");
    }

    [Fact]
    public void Generador_EsPuro_MismaEntradaMismaSalida_YSinParametroDeUsuarioUsaDato()
    {
        Generar().ToJsonString().Should().Be(Generar().ToJsonString());
        var c = JsonNode.Parse(GeneradorContrato.Teorico("X-1", [], []))!;
        c["solicitud"]!["cuerpo"]!.AsObject().Select(k => k.Key).Should().Equal("dato");
        c["respuestaCorrecta"]!["cuerpo"]!["datos"]!.AsObject().Should().BeEmpty();
    }

    [Fact]
    public void Edicion_RegeneraElContrato_YVuelveAOrigenTeorico()
    {
        var servicio = ServicioCatalogo.Crear("EDIT-9", "E", "Cat", Guid.NewGuid(), "admin", Ahora, [Cedula], "https://a.test/v1", "POST", [new CampoMapeo("a", "Uno")]);
        servicio.RegistrarContrato("""{"x":1}""", OrigenContrato.Probado, Ahora);
        var proveedor = Flit.Iruc.Api.Catalogo.Proveedor.Crear("Prov", "https://p.test", TipoAutenticacion.Ninguna, null, "admin", Ahora);

        servicio.Editar("E", "Cat", EstadoServicio.Activo, proveedor, "https://a.test/v1", "POST", [Cedula], [new CampoMapeo("b", "Dos")], "admin", Ahora.AddHours(1));

        servicio.ContratoOrigen.Should().Be(OrigenContrato.Teorico);
        servicio.ContratoProbadoEn.Should().BeNull();
        JsonNode.Parse(servicio.Contrato!)!["respuestaCorrecta"]!["cuerpo"]!["datos"]!.AsObject().Select(k => k.Key).Should().Equal("Dos");
    }

    [Fact]
    public void ServicioAnteriorSinContrato_SeArmaComoTeoricoAlLeer()
    {
        var servicio = ServicioCatalogo.Crear("VIEJO-1", "V", "Cat", Guid.NewGuid(), "admin", Ahora, [Cedula], null, null, [new CampoMapeo("a", "Uno")]);
        typeof(ServicioCatalogo).GetProperty(nameof(ServicioCatalogo.Contrato))!.SetValue(servicio, null);
        typeof(ServicioCatalogo).GetProperty(nameof(ServicioCatalogo.ContratoOrigen))!.SetValue(servicio, null);

        var vista = ContratoVista.De(servicio);

        vista.Origen.Should().Be("teorico");
        vista.ProbadoEn.Should().BeNull();
        vista.Contenido!["solicitud"].Should().NotBeNull();
    }

    [Fact]
    public async Task Cliente_VeElContratoEnSuServicio_SinProveedorNiCredenciales()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);

        await using var db = NuevoContexto();
        var vistos = await Habilitaciones(db).ListarAsync(Semilla.ClienteA, soloConsultables: true, 1, 50, ct);

        var v = vistos.Single();
        v.Contrato.Origen.Should().Be("teorico");
        var json = JsonSerializer.Serialize(v.Contrato);
        json.Should().Contain("dato_requerido").And.NotContain("api.proveedor.test").And.NotContain("ApiKey").And.NotContain("credencial");
    }

    [Fact]
    public async Task Detalle_DelCatalogo_ExponeElContrato_YSePersiste()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAsync();

        await using var db = NuevoContexto();
        var servicio = await new CatalogoRepositorio(db).ObtenerServicioPorCodigoAsync(Semilla.Servicio, ct);
        var respuesta = CatalogoEndpoints.Respuesta(servicio!, servicio!.Proveedor!);

        respuesta.Contrato.Origen.Should().Be("teorico");
        (await db.Servicios.AsNoTracking().SingleAsync(s => s.Codigo == Semilla.Servicio, ct)).ContratoOrigen.Should().Be(OrigenContrato.Teorico);
    }
}
