using System.Net;
using System.Text.Json;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// HU #14959, B9 (plan de corrección de flota 2c, D10.1) — «Verificar pago» del impuesto a pedido y la lista de consultas de impuesto
/// del vehículo: <c>POST /diagnosticos/{id}/vehiculos/{vid}/impuesto/verificar-pago</c> publica una consulta nueva de la celda de
/// impuesto sin la regla del mismo día (202 con el id de la consulta nueva) y <c>GET …/impuesto/consultas</c> devuelve cada consulta
/// (cada intento de la celda y la que está en vuelo) de la más reciente a la más antigua, con su estado, <c>tiene_deuda</c> y
/// <c>monto_total</c>. Sin <c>diagnostico.consultas.reprocesar</c>: 403; lote de otra compañía: 404. PostgreSQL real; placa ficticia
/// TST901.
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter FullyQualifiedName~VerificarPagoTests
/// </code>
/// </example>
public sealed class VerificarPagoTests
{
    // Escenario técnico «verificación manual que ignora la regla»: la de hoy quedó en paz y salvo (en esta celda y en otro lote) y
    // aun así sale una consulta nueva, que es la primera de la lista en curso.
    [Fact]
    public async Task Verificar_pago_publica_una_consulta_nueva_aunque_hoy_quedo_en_paz_y_salvo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var s = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await ReglaMismoDiaDiagnosticoTests.PreviaAsync(s.Empresa, EstadoCelda.Completado, ReglaMismoDiaDiagnosticoTests.PazYSalvo, DateTimeOffset.UtcNow.AddMinutes(-5), ct);
        await CerrarAsync(api, s.Empresa, s.ImpuestoId, ReglaMismoDiaDiagnosticoTests.PazYSalvo, ct);
        var token = Admin(api, s.Empresa);

        var respuesta = await api.Cliente(token).PostAsync(RutaVerificar(s.LoteId, s.VehiculoId), null, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.Accepted, await respuesta.Content.ReadAsStringAsync(ct));
        var cuerpo = await TableroAyudas.JsonAsync(respuesta, ct);
        var id = cuerpo.GetProperty("id").GetGuid();
        cuerpo.GetProperty("estado").GetString().Should().Be("EN_CURSO");
        var celda = await LeerAsync(s.Empresa, s.ImpuestoId, ct);
        (celda.Estado, celda.TrabajoId, celda.ReprocesoUsuarioId).Should().Be((EstadoCelda.EnCurso, (Guid?)id, (Guid?)TableroAyudas.Usuario(token)));
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Where(t => t.ConsultaId == s.ImpuestoId).Should().ContainSingle();

        var items = await ConsultasAsync(api, token, s.LoteId, s.VehiculoId, ct);
        items.Should().HaveCount(2, "la consulta en paz y salvo de antes y la nueva");
        (items[0].GetProperty("id").GetGuid(), items[0].GetProperty("estado").GetString()).Should().Be((id, "EN_CURSO"));
        items[0].GetProperty("tiene_deuda").ValueKind.Should().Be(JsonValueKind.Null);
        (items[1].GetProperty("estado").GetString(), items[1].GetProperty("tiene_deuda").GetBoolean()).Should().Be(("COMPLETADO", false));
    }

    // D10/D10.1 — cada consulta queda en la lista con su resultado: primero con deuda, «Verificar pago» y luego en paz y salvo.
    [Fact]
    public async Task Cada_consulta_queda_en_la_lista_con_su_deuda_y_su_total()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var s = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await CerrarAsync(api, s.Empresa, s.ImpuestoId, ReglaMismoDiaDiagnosticoTests.ConDeuda, ct);
        var token = Admin(api, s.Empresa);

        var verificar = await api.Cliente(token).PostAsync(RutaVerificar(s.LoteId, s.VehiculoId), null, ct);
        verificar.StatusCode.Should().Be(HttpStatusCode.Accepted, await verificar.Content.ReadAsStringAsync(ct));
        await CerrarAsync(api, s.Empresa, s.ImpuestoId, ReglaMismoDiaDiagnosticoTests.PazYSalvo, ct);

        var items = await ConsultasAsync(api, token, s.LoteId, s.VehiculoId, ct);
        items.Select(i => (i.GetProperty("estado").GetString(), i.GetProperty("tiene_deuda").GetBoolean(), i.GetProperty("monto_total").GetInt64()))
            .Should().Equal(("COMPLETADO", false, 0L), ("COMPLETADO", true, 250000L));
        items.Select(i => i.GetProperty("fecha").GetDateTimeOffset()).Should().BeInDescendingOrder();
        var celda = await LeerAsync(s.Empresa, s.ImpuestoId, ct);
        celda.Estado.Should().Be(EstadoCelda.Completado);
        ReglaMismoDiaImpuesto.TieneDeuda(celda.Payload).Should().BeFalse("la celda muestra la última consulta: paz y salvo");
    }

    // Escenario técnico «sin permiso»: sin diagnostico.consultas.reprocesar recibe 403 y la celda no cambia.
    [Fact]
    public async Task Sin_permiso_de_consultar_recibe_403()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var s = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await CerrarAsync(api, s.Empresa, s.ImpuestoId, ReglaMismoDiaDiagnosticoTests.ConDeuda, ct);
        var usuario = api.Token(empresa: s.Empresa.Id, permisos: [Permisos.DiagnosticosVer, Permisos.DiagnosticosCrear, Permisos.ConfiguracionVer], roles: ["usuario_diagnostico"]);

        var respuesta = await api.Cliente(usuario).PostAsync(RutaVerificar(s.LoteId, s.VehiculoId), null, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await LeerAsync(s.Empresa, s.ImpuestoId, ct)).Estado.Should().Be(EstadoCelda.Completado);
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().NotContain(t => t.ConsultaId == s.ImpuestoId);
        (await api.Cliente(usuario).GetAsync(RutaConsultas(s.LoteId, s.VehiculoId), ct)).StatusCode.Should().Be(HttpStatusCode.OK, "ver la lista solo pide diagnosticos.ver");
    }

    // Escenario técnico «celda de otra compañía»: el admin de B recibe 404 al verificar y al listar el vehículo de A.
    [Fact]
    public async Task Sobre_el_vehiculo_de_otra_compania_responde_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var s = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await CerrarAsync(api, s.Empresa, s.ImpuestoId, ReglaMismoDiaDiagnosticoTests.ConDeuda, ct);
        var deB = api.Cliente(Admin(api, DosEmpresas.En(api).B));

        (await deB.PostAsync(RutaVerificar(s.LoteId, s.VehiculoId), null, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await deB.GetAsync(RutaConsultas(s.LoteId, s.VehiculoId), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await LeerAsync(s.Empresa, s.ImpuestoId, ct)).Estado.Should().Be(EstadoCelda.Completado);
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().NotContain(t => t.ConsultaId == s.ImpuestoId);
    }

    // Doble pulsación: con la consulta nueva todavía en vuelo, la segunda responde 409 CONSULTA_EN_CURSO y no publica otra.
    [Fact]
    public async Task Con_la_consulta_en_vuelo_responde_409_y_no_publica_otra()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var s = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await CerrarAsync(api, s.Empresa, s.ImpuestoId, ReglaMismoDiaDiagnosticoTests.ConDeuda, ct);
        var cliente = api.Cliente(Admin(api, s.Empresa));

        (await cliente.PostAsync(RutaVerificar(s.LoteId, s.VehiculoId), null, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var segunda = await cliente.PostAsync(RutaVerificar(s.LoteId, s.VehiculoId), null, ct);

        segunda.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await TableroAyudas.JsonAsync(segunda, ct)).GetProperty("code").GetString().Should().Be("CONSULTA_EN_CURSO");
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Where(t => t.ConsultaId == s.ImpuestoId).Should().ContainSingle();
    }

    internal static string RutaVerificar(Guid lote, Guid vehiculo) =>
        $"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote}/vehiculos/{vehiculo}/impuesto/verificar-pago";

    internal static string RutaConsultas(Guid lote, Guid vehiculo) =>
        $"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote}/vehiculos/{vehiculo}/impuesto/consultas";

    private static string Admin(ApiDePrueba api, EmpresaDePrueba empresa) => api.Token(
        empresa: empresa.Id, roles: ["admin_diagnostico"],
        permisos: [Permisos.DiagnosticosVer, Permisos.DiagnosticosCrear, Permisos.ConfiguracionVer, Permisos.ConfiguracionEditar, Permisos.ConsultasReprocesar]);

    private static async Task<List<JsonElement>> ConsultasAsync(ApiDePrueba api, string token, Guid lote, Guid vehiculo, CancellationToken ct)
    {
        var respuesta = await api.Cliente(token).GetAsync(RutaConsultas(lote, vehiculo), ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        return [.. (await TableroAyudas.JsonAsync(respuesta, ct)).GetProperty("items").EnumerateArray()];
    }

    private static async Task<CeldaConsulta> LeerAsync(EmpresaDePrueba empresa, Guid celda, CancellationToken ct)
    {
        await using var db = empresa.Db();
        return await db.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.Id == celda, ct);
    }

    /// <summary>Cierra la celda de impuesto con el payload dado, como el consumidor de resultados: con su intento y en su transacción.</summary>
    private static async Task CerrarAsync(ApiDePrueba api, EmpresaDePrueba empresa, Guid celdaId, string payload, CancellationToken ct)
    {
        await using var scope = OutboxDePrueba.Scope(api, empresa.Id);
        var db = scope.ServiceProvider.GetRequiredService<DiagnosticoDb>();
        var publicador = scope.ServiceProvider.GetRequiredService<PublicadorCeldas>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var celda = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == celdaId, ct);
            var ahora = DateTimeOffset.UtcNow;
            var resultado = ResultadoCelda.Completado(payload, ahora);
            await publicador.CerrarAsync(celda, resultado, RegistroIntentos.CrearTodos(CeldaEnCurso.De(celda), ahora.AddSeconds(-1), ahora, resultado), null, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
    }
}
