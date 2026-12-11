using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Configuracion;
using Flit.Impuestos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// HU #14959 (D5, D7=b) — al armar la consulta de impuesto, Diagnóstico pide a core-impuestos el contacto de liquidación de la
/// compañía para el departamento del vehículo (<c>ResolverContactoLiquidacion</c>, plazo 2 s, compañía de la celda en la metadata) y
/// completa SOLO los campos de contacto que el RUNT no trae. Si el rpc falla o no hay contacto, sigue con lo del RUNT. El detalle
/// de la celda de impuesto dice de dónde salió cada campo (<c>contacto_impuesto</c>: estado APLICADO, SIN_CONFIGURACION o
/// NO_DISPONIBLE; por campo RUNT, CONFIGURACION o NINGUNO; y el nombre del contacto si se aplicó).
/// </summary>
/// <example>
/// <code>
/// dotnet test services/core-diagnostico/tests/Flit.Diagnostico.Tests --no-build --filter FullyQualifiedName~ContactoImpuestoDiagnosticoTests
/// </code>
/// </example>
public sealed class ContactoImpuestoDiagnosticoTests
{
    private const string RuntSinCorreo = """
        {"vehiculo":{"propietarios_actuales":[
          {"id_tipo_documento":"C","no_documento":"9999900001","nombre_completo":"PRIMERO DE PRUEBA",
           "direcciones":[{"direccion":"CL 10 20 30","telefono":"3001234567"}]}]}}
        """;

    private const string RuntConCorreo = """
        {"vehiculo":{"propietarios_actuales":[
          {"id_tipo_documento":"C","no_documento":"9999900001","nombre_completo":"PRIMERO DE PRUEBA",
           "direcciones":[{"direccion":"CL 10 20 30","telefono":"3001234567","email":"runt@propietario.test"}]}]}}
        """;

    private static ContactoLiquidacion General() => new()
    {
        Encontrado = true,
        ContactoId = Guid.NewGuid().ToString(),
        Nombre = "General",
        Direccion = "CR 9 8 7",
        Correo = "general@empresa.test",
        Telefono = "6010000000",
    };

    // D5 «Diagnóstico completa lo que el RUNT no trae»: el correo sale de la configuración «General»; dirección y teléfono, del RUNT.
    [Fact]
    public async Task D5_completa_con_la_configuracion_solo_lo_que_el_runt_no_trae()
    {
        var falso = new ImpuestosContactosFalso { Resolucion = General() };
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(falso.Registrar);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct, json: RuntSinCorreo);
        var antes = DateTime.UtcNow;

        var solicitud = await ConstruirYGuardarAsync(api, sembrado, ct);

        (solicitud.PropietarioCorreo, solicitud.PropietarioTelefono, solicitud.PropietarioDireccion)
            .Should().Be(("general@empresa.test", "3001234567", "CL 10 20 30"));
        var llamada = falso.Llamadas.Should().ContainSingle().Subject;
        llamada.Metodo.Should().Be("ResolverContactoLiquidacion");
        ((ResolverContactoLiquidacionRequest)llamada.Pedido).DepartamentoCodigo.Should().Be("05");
        llamada.Empresa.Should().Be(sembrado.Empresa.Id.ToString(), "la compañía de la celda");
        llamada.Plazo.Should().NotBeNull().And.BeOnOrBefore(antes.AddSeconds(3), "plazo de 2 s");
        var contacto = await ContactoDelDetalleAsync(sembrado, ct);
        contacto.Should().Be("""{"estado":"APLICADO","contacto":"General","direccion":"RUNT","correo":"CONFIGURACION","telefono":"RUNT"}""");
    }

    // D5 «el RUNT trae el dato»: el correo del RUNT gana sobre el de la configuración.
    [Fact]
    public async Task D5_el_dato_del_runt_gana_sobre_la_configuracion()
    {
        var falso = new ImpuestosContactosFalso { Resolucion = General() };
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(falso.Registrar);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct, json: RuntConCorreo);

        var solicitud = await ConstruirYGuardarAsync(api, sembrado, ct);

        solicitud.PropietarioCorreo.Should().Be("runt@propietario.test");
        (await ContactoDelDetalleAsync(sembrado, ct))
            .Should().Be("""{"estado":"APLICADO","contacto":"General","direccion":"RUNT","correo":"RUNT","telefono":"RUNT"}""");
    }

    // D5 «Impuestos no responde»: el rpc vence el plazo; la consulta sigue con el RUNT y el detalle dice NO_DISPONIBLE.
    [Fact]
    public async Task D5_si_core_impuestos_no_responde_sigue_con_el_runt()
    {
        var falso = new ImpuestosContactosFalso { Falla = new RpcException(new Status(StatusCode.DeadlineExceeded, "plazo vencido")) };
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(falso.Registrar);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct, json: RuntSinCorreo);

        var solicitud = await ConstruirYGuardarAsync(api, sembrado, ct);

        solicitud.HasPropietarioCorreo.Should().BeFalse("sin configuración disponible no se inventa el correo");
        (solicitud.PropietarioTelefono, solicitud.PropietarioDireccion).Should().Be(("3001234567", "CL 10 20 30"));
        (await ContactoDelDetalleAsync(sembrado, ct))
            .Should().Be("""{"estado":"NO_DISPONIBLE","contacto":null,"direccion":"RUNT","correo":"NINGUNO","telefono":"RUNT"}""");
    }

    // D5 — la compañía no tiene contacto (encontrado=false): sigue con el RUNT y el detalle dice SIN_CONFIGURACION.
    [Fact]
    public async Task D5_sin_contacto_configurado_sigue_con_el_runt()
    {
        var falso = new ImpuestosContactosFalso();
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(falso.Registrar);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct, json: RuntSinCorreo);

        var solicitud = await ConstruirYGuardarAsync(api, sembrado, ct);

        solicitud.HasPropietarioCorreo.Should().BeFalse();
        (await ContactoDelDetalleAsync(sembrado, ct))
            .Should().Be("""{"estado":"SIN_CONFIGURACION","contacto":null,"direccion":"RUNT","correo":"NINGUNO","telefono":"RUNT"}""");
    }

    private static async Task<ConsultarImpuestoVehicularRequest> ConstruirYGuardarAsync(ApiDePrueba api, SolicitudImpuestoTests.Sembrado sembrado, CancellationToken ct)
    {
        await using var db = sembrado.Empresa.Db();
        var celda = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
        await using var scope = api.App.Services.CreateAsyncScope();
        var constructor = scope.ServiceProvider.GetServices<IConstructorSolicitud>().Single(c => c.Fuente == Fuente.ImpuestoDepartamental);
        var solicitud = (ConsultarImpuestoVehicularRequest)(await constructor.ConstruirAsync(db, celda, ct)).Should().ContainSingle().Subject.Solicitud;
        await db.SaveChangesAsync(ct);
        return solicitud;
    }

    /// <summary><c>contacto_impuesto</c> del detalle de la celda de impuesto, en JSON compacto (o «ausente»).</summary>
    private static async Task<string> ContactoDelDetalleAsync(SolicitudImpuestoTests.Sembrado sembrado, CancellationToken ct)
    {
        var respuesta = await sembrado.Empresa.Cliente().GetAsync(Tablero.Tablero.RutaDetalle(sembrado.LoteId, sembrado.VehiculoId, "IMPUESTO_DEPARTAMENTAL"), ct);
        var texto = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.IsSuccessStatusCode.Should().BeTrue(texto);
        using var json = JsonDocument.Parse(texto);
        return json.RootElement.TryGetProperty("contacto_impuesto", out var contacto) ? contacto.GetRawText() : "ausente";
    }
}
