using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HUs #14856 (consulta: solo habilitados, fallo sin descuento), #14857 (registro con usuario y origen, sin el dato), #14865
/// (credencial propia del cliente) y #14853 (avisos al 80 y 100 % una sola vez por ciclo), contra Postgres real.
/// </summary>
public sealed class ConsultaServicioTests : BaseConsulta
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsultaExitosa_DescuentaUnCupo_RegistraUsuarioYOrigen_YDevuelveLosDatos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);

        var r = await ConsultarAsync(Semilla.ClienteA, origen: "api", usuario: "usuario-7");

        r.Resultado.Should().Be(ResultadoConsulta.Exitosa);
        r.Datos.Should().Be("{\"ok\":true}");
        r.CupoRestante.Should().Be(9);
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Consumido.Should().Be(1);
        await using var db = NuevoContexto();
        var c = await db.Consumos.SingleAsync(Ct);
        c.Usuario.Should().Be("usuario-7");
        c.Origen.Should().Be("api");
        c.Resultado.Should().Be(ResultadoConsumo.Exitosa);
        c.TenantId.Should().Be(Semilla.ClienteA);
        c.PrecioCobrado.Should().Be(900m);
        c.CostoUnitario.Should().Be(500m);
    }

    [Fact]
    public async Task ConsultaExitosa_GuardaElContenidoCifrado_YElDetalleLoDevuelve_SoloALaCompania()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);

        await ConsultarAsync(Semilla.ClienteA, dato: "DATO-SECRETO-42", usuario: "usuario-9");

        await using var db = NuevoContexto();
        var c = await db.Consumos.SingleAsync(Ct);
        c.ContenidoCifrado.Should().NotBeNull();
        System.Text.Encoding.UTF8.GetString(c.ContenidoCifrado!).Should().NotContain("DATO-SECRETO-42");

        var historial = new HistorialHandler(new ConsumosRepositorio(db), Cifrador);
        var detalle = await historial.DetalleAsync(Cliente(Semilla.ClienteA, "usuario-9"), c.Id, Ct);
        detalle.Estado.Should().Be(EstadoOperacion.Ok);
        detalle.Valor!.Contenido!.Dato.Should().Be("DATO-SECRETO-42");
        detalle.Valor.Contenido.Datos.Should().Be("{\"ok\":true}");

        var otra = await historial.DetalleAsync(Cliente(Semilla.ClienteB, "usuario-x"), c.Id, Ct);
        otra.Estado.Should().Be(EstadoOperacion.Prohibido);
    }

    [Fact]
    public async Task ConsultaConPlaca_GuardaLaPlacaNormalizada_YConOtroDato_LaDejaNula()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);

        await ConsultarAsync(Semilla.ClienteA, dato: " abc-123 ", usuario: "usuario-1");
        await ConsultarAsync(Semilla.ClienteA, dato: "DATO-SECRETO-42", usuario: "usuario-1");

        await using var db = NuevoContexto();
        var placas = await db.Consumos.OrderBy(c => c.OcurridoEn).Select(c => c.Placa).ToListAsync(Ct);
        placas.Should().BeEquivalentTo(new string?[] { "ABC123", null });
    }

    [Fact]
    public async Task SuperAdminEnModoPrueba_UsaElProveedor_SinCupoSinCobroNiHistorial()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();

        await using var db = NuevoContexto();
        var r = await Consulta(db).EjecutarAsync(new Alcance(true, Semilla.ClienteA, "admin-1"), Semilla.Servicio, new ConsultarSolicitud { Dato = "DATO-PRUEBA" }, CancellationToken.None);

        r.Resultado.Should().Be(ResultadoConsulta.Exitosa);
        r.CupoRestante.Should().BeNull();
        Proveedor.Llamadas.Should().ContainSingle(l => l.Tenant == Semilla.ClienteA);
        Contador.Reservas.Should().Be(0);
        (await db.Consumos.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task FalloDelProveedor_ElCupoReservadoSeDevuelve_YNoSeCobra()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);
        Proveedor.Respuesta = new RespuestaProveedor(false, null, 503);

        var r = await ConsultarAsync(Semilla.ClienteA);

        r.Resultado.Should().Be(ResultadoConsulta.ProveedorFallo);
        r.CupoRestante.Should().Be(10);
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Consumido.Should().Be(0);
        Contador.Reservas.Should().Be(1);
        Contador.Devoluciones.Should().Be(1);
        await using var db = NuevoContexto();
        var c = await db.Consumos.SingleAsync(Ct);
        c.Resultado.Should().Be(ResultadoConsumo.Fallida);
        c.PrecioCobrado.Should().Be(0m);
        (await db.AvisosCupo.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task ElProveedorLanzaUnaExcepcion_SeTrataComoFallo_YElLogNoTraeElDatoNiLaCredencial()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);
        var dato = "DATO-PERSONAL-FICTICIO-987";
        var registro = new RegistroCapturado();
        Proveedor.Lanza = new HttpRequestException($"fallo conectando con dato {dato} y clave {ClaveDe(Semilla.ClienteA)}");

        await using var db = NuevoContexto();
        var r = await Consulta(db, Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<ConsultaServicioHandler>(registro.ComoFabrica()))
            .EjecutarAsync(Cliente(Semilla.ClienteA), Semilla.Servicio, new ConsultarSolicitud { Dato = dato }, Ct);

        r.Resultado.Should().Be(ResultadoConsulta.ProveedorFallo);
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Consumido.Should().Be(0);
        registro.Todo.Should().NotBeEmpty().And.NotContain(dato);
    }

    [Fact]
    public async Task ServicioPausado_NoSeConsulta_YElProveedorNoSeLlama()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        var id = await HabilitarAsync(Semilla.ClienteA);
        await using (var db = NuevoContexto())
            await Habilitaciones(db).CambiarEstadoAsync(id, new CambiarEstadoSolicitud { Estado = "Pausada" }, "admin-1", Ct);

        var r = await ConsultarAsync(Semilla.ClienteA);

        r.Resultado.Should().Be(ResultadoConsulta.ServicioNoDisponible);
        Proveedor.Llamadas.Should().BeEmpty();
        Contador.Reservas.Should().Be(0);
    }

    [Fact]
    public async Task ClienteSinHabilitacion_NoPuedeConsultar_AunqueOtroLaTenga()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);

        var r = await ConsultarAsync(Semilla.ClienteB);

        r.Resultado.Should().Be(ResultadoConsulta.ServicioNoDisponible);
        Proveedor.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task CadaConsultaSaleConLaEmpresaQueLaHace_YSoloConSuDato()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);
        await HabilitarAsync(Semilla.ClienteB, nombre: "Cliente Dos SAS");

        await ConsultarAsync(Semilla.ClienteA, "DATO-A");
        await ConsultarAsync(Semilla.ClienteB, "DATO-B");

        Proveedor.Llamadas.Should().Equal(
            (Semilla.ClienteA, "DATO-A"),
            (Semilla.ClienteB, "DATO-B"));
    }

    [Fact]
    public async Task CupoAgotado_LaReservaFalla_NoSeLlamaAlProveedor_YNoDescuenta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 1);
        (await ConsultarAsync(Semilla.ClienteA)).Resultado.Should().Be(ResultadoConsulta.Exitosa);
        Proveedor.Llamadas.Clear();

        var r = await ConsultarAsync(Semilla.ClienteA);

        r.Resultado.Should().Be(ResultadoConsulta.CupoAgotado);
        Proveedor.Llamadas.Should().BeEmpty();
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Consumido.Should().Be(1);
    }

    [Fact]
    public async Task ContadorCaido_NoSeReservaNada_YLaConsultaNoSale()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);
        Contador.Caido = true;

        var r = await ConsultarAsync(Semilla.ClienteA);

        r.Resultado.Should().Be(ResultadoConsulta.ContadorNoDisponible);
        Proveedor.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task ContadorDesactualizadoPorUnaRecargaSinSincronizar_SeRepara_YLaConsultaPasa()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        Contador.Caido = true; // la habilitación se guarda pero el contador no se entera
        await HabilitarAsync(Semilla.ClienteA, cupo: 5);
        Contador.Caido = false;
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Existe.Should().BeFalse();

        var r = await ConsultarAsync(Semilla.ClienteA);

        r.Resultado.Should().Be(ResultadoConsulta.Exitosa);
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Should().Be(new CupoContador(true, 5, 1));
    }

    [Fact]
    public async Task DatoOOrigenInvalido_SeRechaza_SinTocarNada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);

        (await ConsultarAsync(Semilla.ClienteA, dato: "  ")).Resultado.Should().Be(ResultadoConsulta.Invalida);
        (await ConsultarAsync(Semilla.ClienteA, dato: new string('9', 101))).Resultado.Should().Be(ResultadoConsulta.Invalida);
        (await ConsultarAsync(Semilla.ClienteA, origen: "telefono")).Resultado.Should().Be(ResultadoConsulta.Invalida);

        Proveedor.Llamadas.Should().BeEmpty();
        Contador.Reservas.Should().Be(0);
    }

    [Fact]
    public async Task CancelacionDuranteLaConsulta_DevuelveElCupoReservado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        Proveedor.Lanza = new OperationCanceledException(cts.Token);

        await using var db = NuevoContexto();
        var act = () => Consulta(db).EjecutarAsync(Cliente(Semilla.ClienteA), Semilla.Servicio, new ConsultarSolicitud { Dato = "X-1" }, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        (await Contador.ObtenerAsync(Semilla.ClienteA, Semilla.Servicio, Ct)).Consumido.Should().Be(0);
    }

    [Fact]
    public async Task ElDatoConsultadoSoloSeGuardaCifrado_NingunaTablaLoTieneEnClaro()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 3);
        const string dato = "DATO-PERSONAL-FICTICIO-424242";
        Proveedor.Respuesta = new RespuestaProveedor(true, $"{{\"nombre\":\"{dato}-RESPUESTA\"}}", 200);
        (await ConsultarAsync(Semilla.ClienteA, dato)).Resultado.Should().Be(ResultadoConsulta.Exitosa);

        await using var conexion = new NpgsqlConnection(ConexionBase);
        await conexion.OpenAsync(Ct);
        var columnas = new List<string>();
        await using (var q = new NpgsqlCommand("SELECT column_name FROM information_schema.columns WHERE table_schema = 'iruc' AND table_name = 'usage_records' ORDER BY ordinal_position", conexion))
        await using (var rd = await q.ExecuteReaderAsync(Ct))
            while (await rd.ReadAsync(Ct))
                columnas.Add(rd.GetString(0));
        columnas.Should().BeEquivalentTo(["id", "tenant_id", "service_id", "enablement_id", "cycle", "user_id", "user_name", "origin", "status", "charged_amount", "unit_cost", "occurred_at", "content_encrypted", "placa", "failure_reason", "duration_ms"]); // failure_reason y duration_ms (HU #15134): código cerrado del motivo (nunca el cuerpo del proveedor) y milisegundos de la llamada; placa (HU #15163): solo si el dato es una placa, normalizada y nunca en logs; content_encrypted: dato y respuesta cifrados; user_name: nombre de quien consulta, nunca el dato consultado.

        var tablas = new List<string>();
        await using (var q = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = 'iruc' AND table_type = 'BASE TABLE'", conexion))
        await using (var rd = await q.ExecuteReaderAsync(Ct))
            while (await rd.ReadAsync(Ct))
                tablas.Add(rd.GetString(0));
        foreach (var tabla in tablas)
        {
            await using var q = new NpgsqlCommand($"SELECT COALESCE(string_agg(t::text, ' '), '') FROM iruc.\"{tabla}\" t", conexion);
            ((string)(await q.ExecuteScalarAsync(Ct))!).Should().NotContain("424242", $"la tabla {tabla} no puede guardar el dato consultado en claro");
        }
    }

    [Fact]
    public async Task AlLlegarAl80_SeCreaUnAviso_YOtraConsultaEnElMismoCicloNoCreaOtro()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);
        for (var i = 0; i < 7; i++)
            await ConsultarAsync(Semilla.ClienteA);
        await using (var db = NuevoContexto())
            (await db.AvisosCupo.CountAsync(Ct)).Should().Be(0, "al 70 % todavía no hay aviso");

        await ConsultarAsync(Semilla.ClienteA); // 8 de 10 = 80 %
        await ConsultarAsync(Semilla.ClienteA); // 9 de 10 = 90 %, mismo ciclo

        await using var lectura = NuevoContexto();
        var avisos = await lectura.AvisosCupo.ToListAsync(Ct);
        avisos.Should().ContainSingle().Which.Should().Match<AvisoCupo>(a => a.Umbral == 80 && a.Estado == EstadoAviso.Pendiente && a.Consumido == 8 && a.TenantId == Semilla.ClienteA);
    }

    [Fact]
    public async Task AlAgotarse_SeCreaElAvisoDel100_UnaSolaVez()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 10);
        for (var i = 0; i < 10; i++)
            await ConsultarAsync(Semilla.ClienteA);
        await ConsultarAsync(Semilla.ClienteA); // agotado: no consume ni avisa

        await using var lectura = NuevoContexto();
        (await lectura.AvisosCupo.OrderBy(a => a.Umbral).Select(a => a.Umbral).ToListAsync(Ct)).Should().Equal(80, 100);
    }

    [Fact]
    public async Task ConUnSoloCupo_SoloSeAvisaElDel100()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 1);
        await ConsultarAsync(Semilla.ClienteA);

        await using var lectura = NuevoContexto();
        (await lectura.AvisosCupo.Select(a => a.Umbral).ToListAsync(Ct)).Should().Equal(100);
    }

    [Fact]
    public async Task TrasUnaRecarga_ElCicloEsNuevo_YElAvisoPuedeVolverASalir()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        var id = await HabilitarAsync(Semilla.ClienteA, cupo: 5, precio: 900m);
        for (var i = 0; i < 4; i++)
            await ConsultarAsync(Semilla.ClienteA); // 4 de 5 = 80 %
        await using (var db = NuevoContexto())
            await Habilitaciones(db).RecargarAsync(id, new RecargarSolicitud { Valor = 900m, Destinatarios = ["contacto@cliente.test"] }, "admin-1", Ct); // 6 cupos, ciclo 2

        await ConsultarAsync(Semilla.ClienteA); // 5 de 6 = 83 %

        await using var lectura = NuevoContexto();
        (await lectura.AvisosCupo.OrderBy(a => a.Ciclo).Select(a => new { a.Ciclo, a.Umbral }).ToListAsync(Ct))
            .Should().Equal([new { Ciclo = 1, Umbral = 80 }, new { Ciclo = 2, Umbral = 80 }]);
    }
}
