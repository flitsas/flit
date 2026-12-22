using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Fuentes;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Personas;
using Flit.Diagnostico.Domain.Saneamiento;
using Flit.Diagnostico.Domain.Vehiculos;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Consultas;
using Flit.Diagnostico.Tests.Tablero;
using Flit.Platform.Sdk.Messaging;
using FluentAssertions;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using DatosReconsulta = Flit.Diagnostico.Api.Modulos.Saneamiento.DatosReconsulta;
using LanzadorReconsulta = Flit.Diagnostico.Api.Modulos.Saneamiento.LanzadorReconsulta;
using OpcionesReconsulta = Flit.Diagnostico.Api.Modulos.Saneamiento.OpcionesReconsulta;
using SaneamientoEntidad = Flit.Diagnostico.Api.Modulos.Saneamiento.Saneamiento;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Saneamiento;

/// <summary>
/// HU #14810 (Feature #14803, ADR-0095) — al marcar «Sanear», Diagnóstico reconsulta las fuentes aplicables del vehículo (la RUNT cubre
/// SOAT y RTM; las celdas NA no salen) y deja Saneado / No saneado / No se pudo confirmar en <c>saneamientos.reconsulta</c>, sin tocar la celda, el semáforo, el dictamen ni el
/// estado del lote (decisión PO 3). PostgreSQL real (5433), bus de prueba (<see cref="BusDePrueba"/>) con el consumidor real y reloj
/// manual. Placas ficticias REC###; documentos del rango 99999###.
/// <list type="bullet">
/// <item>AC1: la fuente ya no reporta la novedad → SANEADO al terminar. AC2: la sigue reportando → NO_SANEADO. AC3: transitorio agotado
/// (3 reintentos, <c>PoliticaReintentos</c>) o definitivo → NO_CONFIRMADO, nunca SANEADO.</item>
/// <item>SP-1: las personas ya respondidas salen de <c>payload_parcial</c>, nunca de <c>celdas.payload</c>. SP-2: dos personas de la
/// misma consulta que responden a la vez no se pisan. SP-5: un sobre de otra empresa no escribe. SP-9: la celda no cambia.</item>
/// <item>Seg D1: cada llamada se registra como consumo con disparador SANEAMIENTO; no cuenta en el estimado del lote, en la
/// numeración de intentos de la celda, en las estadísticas ni en el reporte de consultas; sí en el reporte de consumo.</item>
/// <item>D-10 (reutilización del mismo día) no se aplica; PUT idempotente; masivo; DELETE con la reconsulta en curso la deja
/// CANCELADA sin 409 falso; vencida al leer.</item>
/// </list>
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter "FullyQualifiedName~Hu14810"
/// </code>
/// </example>
public sealed class Hu14810ReconsultaTests
{
    private const string PayloadConDeuda =
        """{"semaforo":"ROJO","cantidad_comparendos":1,"comparendos":[{"numero":"REC-C-1","fecha":"2026-09-30","valor":"468500.50","estado":"PENDIENTE"}]}""";

    private static DisparadorIntento Saneamiento => Enum.Parse<DisparadorIntento>("Saneamiento");

    // AC1 — la fuente ya no reporta la novedad: al terminar, SANEADO; la celda, el estado del saneamiento y el semáforo no cambian;
    // la fila vuelve en la grilla incremental con la reconsulta; la llamada queda como consumo SANEAMIENTO.
    [Fact]
    public async Task AC1_fuente_sin_novedad_deja_SANEADO_sin_tocar_la_celda()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, celda) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC101", ct);
        var antes = await ReconsultaDePrueba.CeldaAsync(empresa, celda.Id, ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));

        var marca = await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);

        marca.StatusCode.Should().Be(HttpStatusCode.Created, await marca.Content.ReadAsStringAsync(ct));
        var creada = (await SaneamientoDePrueba.JsonAsync(marca, ct)).GetProperty("reconsulta");
        creada.GetProperty("estado").GetString().Should().Be("EN_CURSO");
        creada.GetProperty("terminada_en").ValueKind.Should().Be(JsonValueKind.Null);
        ReconsultaDePrueba.Fuentes(creada).Should().Equal(FuentesRuntYSimit("EN_CURSO"));
        var trabajos = await ReconsultaDePrueba.TrabajosAsync(api, ct);
        trabajos.Select(t => t.ConsultaId).Should().BeEquivalentTo(
            [celda.Id, lote.Celda("REC101", Fuente.Runt).Id], "se reconsultan SIMIT y la RUNT, que cubre SOAT y RTM");
        trabajos.Single(t => t.ConsultaId == celda.Id).TrabajoId.Should().NotBe(antes.TrabajoId ?? Guid.Empty, "trabajo_id propio, distinto del de la celda");
        var version = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(TableroAyudas.RutaGrilla(lote.Id), ct), ct)).GetProperty("version").GetInt64();

        var bus = Motor.Bus(api);
        bus.Responder = t => RespuestaDe(t, "REC101", ReconsultaDePrueba.SinDeuda());
        await bus.ProcesarTodoAsync(ct);

        var detalle = await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct);
        detalle.GetProperty("estado").GetString().Should().Be("SOLICITADO", "la reconsulta no cambia la máquina de estados (PO 2)");
        var reconsulta = detalle.GetProperty("reconsulta");
        reconsulta.GetProperty("estado").GetString().Should().Be("SANEADO");
        reconsulta.GetProperty("terminada_en").ValueKind.Should().Be(JsonValueKind.String);
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal(FuentesRuntYSimit("SANEADO"));
        var despues = await ReconsultaDePrueba.CeldaAsync(empresa, celda.Id, ct);
        despues.Payload.Should().Be(antes.Payload, "SP-9: la celda no cambia");
        despues.Estado.Should().Be(antes.Estado);
        despues.VersionTablero.Should().Be(antes.VersionTablero);
        despues.Version.Should().Be(antes.Version, "el xmin de la celda no cambia");
        despues.RespuestaFuenteCifrada.Should().BeNull("la respuesta cruda no se guarda");
        var incremental = await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(TableroAyudas.RutaGrilla(lote.Id, desde: version), ct), ct);
        var fila = incremental.GetProperty("vehiculos").EnumerateArray().Should().ContainSingle().Subject;
        fila.GetProperty("saneamiento").GetProperty("reconsulta").GetProperty("estado").GetString().Should().Be("SANEADO",
            "el cierre sube la versión de la fila y viaja en el sondeo (PO P3)");
        fila.GetProperty("celdas").GetArrayLength().Should().Be(0, "ninguna celda cambió");
        var intentos = await ReconsultaDePrueba.IntentosAsync(empresa, celda.Id, ct);
        intentos.Should().ContainSingle("una llamada = un consumo");
        intentos[0].Disparador.Should().Be(Saneamiento);
        intentos[0].UsuarioId.Should().BeNull();
        intentos[0].DesdeCache.Should().BeFalse();
        intentos[0].Estado.Should().Be(ResultadoIntento.Success);
        var guardada = await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct);
        var nodo = guardada.GetProperty("consultas").GetProperty("SIMIT_VEHICULO");
        nodo.GetProperty("payload_parcial").ValueKind.Should().Be(JsonValueKind.Null);
        nodo.GetProperty("disponible_desde").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // AC2 — la fuente sigue reportando la novedad: NO_SANEADO.
    [Fact]
    public async Task AC2_fuente_que_sigue_reportando_deja_NO_SANEADO()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC102", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        var bus = Motor.Bus(api);
        bus.Responder = t => RespuestaDe(t, "REC102", ReconsultaDePrueba.ConDeuda());
        await bus.ProcesarTodoAsync(ct);

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        reconsulta.GetProperty("estado").GetString().Should().Be("NO_SANEADO");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal([
            ("SIMIT_VEHICULO", "SIMIT_VEHICULO", "NO_SANEADO", (string?)null),
            ("SOAT", "RUNT", "SANEADO", (string?)null),
            ("RTM", "RUNT", "SANEADO", (string?)null),
        ]);
    }

    // AC3 — un transitorio que agota los 3 reintentos (backoff 1/2/4 min) termina NO_CONFIRMADO / REINTENTOS_AGOTADOS; mientras
    // reintenta sigue EN_CURSO, cada llamada es un consumo y nunca se fuerza SANEADO.
    [Fact]
    public async Task AC3_transitorio_agotado_queda_NO_CONFIRMADO_y_no_fuerza_SANEADO()
    {
        var (api, reloj) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, celda) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC103", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api, maxReintentos: 3);
        bus.Responder = _ => RespuestaSimulada.Fallo(StatusCode.Unavailable);

        foreach (var espera in new[] { 1, 2, 4 })
        {
            await bus.ProcesarTodoAsync(ct);
            var enCurso = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
            enCurso.GetProperty("estado").GetString().Should().Be("EN_CURSO", "mientras quedan reintentos sigue en curso");
            reloj.Avanzar(TimeSpan.FromMinutes(espera) + TimeSpan.FromSeconds(16));
        }

        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            reloj.Avanzar(TimeSpan.FromSeconds(16));
            await bus.ProcesarTodoAsync(ct);
        }

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        reconsulta.GetProperty("estado").GetString().Should().Be("NO_CONFIRMADO");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal(FuentesRuntYSimit("NO_CONFIRMADO", "REINTENTOS_AGOTADOS"));
        bus.Atendidos.Should().HaveCount(8, "cada celda aplicable: la llamada inicial y 3 reintentos");
        bus.Atendidos.Select(t => t.TrabajoId).Distinct().Should().HaveCount(8, "cada reintento publica con trabajo_id nuevo");
        bus.Muertos.Should().BeEmpty();
        var intentos = await ReconsultaDePrueba.IntentosAsync(empresa, celda.Id, ct);
        intentos.Should().HaveCount(4).And.OnlyContain(i => i.Disparador == Saneamiento && i.Estado == ResultadoIntento.Error);
        var nodo = (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_VEHICULO");
        nodo.GetProperty("intentos_auto").GetInt32().Should().Be(3);
    }

    // AC3 — un error definitivo (InvalidArgument → ESTADO_NO_OK) no se reintenta: NO_CONFIRMADO / ERROR_DEFINITIVO.
    [Fact]
    public async Task AC3_error_definitivo_queda_NO_CONFIRMADO_sin_reintento()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC104", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        var bus = Motor.Bus(api);
        bus.Responder = _ => RespuestaSimulada.Fallo(StatusCode.InvalidArgument);
        await bus.ProcesarTodoAsync(ct);

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal(FuentesRuntYSimit("NO_CONFIRMADO", "ERROR_DEFINITIVO"));
        bus.Atendidos.Should().HaveCount(2, "un definitivo no se reintenta; se consultan RUNT y SIMIT");
    }

    // Vencimiento — EN_CURSO con vence_en en el pasado se entrega NO_CONFIRMADO / VENCIDA sin escribir; un resultado que llega
    // después del plazo cierra la consulta como VENCIDA.
    [Fact]
    public async Task Vencida_se_lee_NO_CONFIRMADO_y_un_resultado_tardio_la_cierra_VENCIDA()
    {
        var (api, reloj) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC105", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        reloj.Avanzar(TimeSpan.FromMinutes(16));

        var leida = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");

        ReconsultaDePrueba.Fuentes(leida).Should().Equal(FuentesRuntYSimit("NO_CONFIRMADO", "VENCIDA"));
        leida.GetProperty("estado").GetString().Should().Be("NO_CONFIRMADO");
        (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_VEHICULO")
            .GetProperty("fuentes").GetProperty("SIMIT_VEHICULO").GetString().Should().Be("EN_CURSO", "la lectura de una vencida no escribe");

        var bus = Motor.Bus(api);
        bus.Responder = t => RespuestaDe(t, "REC105", ReconsultaDePrueba.SinDeuda());
        await bus.ProcesarTodoAsync(ct);

        var nodo = (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_VEHICULO");
        nodo.GetProperty("fuentes").GetProperty("SIMIT_VEHICULO").GetString().Should().Be("NO_CONFIRMADO", "un resultado fuera de plazo no confirma");
        nodo.GetProperty("motivo").GetString().Should().Be("VENCIDA");
    }

    // SP-1 — las previas de la reconsulta salen de payload_parcial: con la celda COMPLETADA con dos personas OK (con deuda), tras la
    // primera respuesta la consulta sigue EN_CURSO con una sola persona en el parcial; tras la segunda, el veredicto usa solo los
    // datos nuevos (SANEADO) y la celda no cambia.
    [Fact]
    public async Task SP1_las_personas_previas_salen_del_parcial_y_no_de_la_celda()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, celda, personas) = await ReconsultaDePrueba.ConDeudaSimitPropietariosAsync(api, empresa, "REC111", 2, ct);
        var antes = await ReconsultaDePrueba.CeldaAsync(empresa, celda.Id, ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api);
        var todos = await bus.DescartarTrabajosAsync(ct);
        var trabajos = todos.Where(t => t.Fuente == "simit_propietario").ToList();
        var runt = todos.Single(t => t.Fuente == "runt");
        trabajos.Select(t => t.PersonaId).Should().BeEquivalentTo(personas.Select(p => (Guid?)p), "se consulta a todas las personas del rol");

        (await bus.EntregarAsync(bus.Resultado(trabajos[0], ReconsultaDePrueba.SinDeuda()), ct)).Should().BeTrue();

        var nodo = (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_PROPIETARIO");
        nodo.GetProperty("fuentes").GetProperty("SIMIT_PROPIETARIO").GetString().Should().Be("EN_CURSO", "falta la segunda persona");
        nodo.GetProperty("payload_parcial").GetProperty("personas").GetArrayLength().Should().Be(1);

        (await bus.EntregarAsync(bus.Resultado(trabajos[1], ReconsultaDePrueba.SinDeuda()), ct)).Should().BeTrue();
        (await bus.EntregarAsync(bus.Resultado(runt, RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat("REC111", "VIGENTE"))), ct)).Should().BeTrue();

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal([
            ("SIMIT_PROPIETARIO", "SIMIT_PROPIETARIO", "SANEADO", (string?)null),
            ("SOAT", "RUNT", "SANEADO", (string?)null),
            ("RTM", "RUNT", "SANEADO", (string?)null),
        ], "el veredicto usa solo los datos nuevos, no los de la celda (que tienen deuda)");
        var despues = await ReconsultaDePrueba.CeldaAsync(empresa, celda.Id, ct);
        despues.Payload.Should().Be(antes.Payload);
        despues.Version.Should().Be(antes.Version);
        (await ReconsultaDePrueba.IntentosAsync(empresa, celda.Id, ct)).Should().HaveCount(2)
            .And.OnlyContain(i => i.Disparador == Saneamiento && i.PersonaId != null, "un consumo por persona");
        var cerrado = (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_PROPIETARIO");
        cerrado.GetProperty("payload_parcial").ValueKind.Should().Be(JsonValueKind.Null, "el parcial se borra al terminar (D3)");
    }

    // SP-2 — dos personas de la misma consulta que responden a la vez (dos contextos reales) no se pisan: el parcial tiene a las dos.
    [Fact]
    public async Task SP2_dos_personas_que_responden_a_la_vez_no_se_pisan()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _, _) = await ReconsultaDePrueba.ConDeudaSimitPropietariosAsync(api, empresa, "REC112", 3, ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api);
        var todos = await bus.DescartarTrabajosAsync(ct);
        var trabajos = todos.Where(t => t.Fuente == "simit_propietario").ToList();
        var runt = todos.Single(t => t.Fuente == "runt");
        trabajos.Should().HaveCount(3);

        var entregas = await Task.WhenAll(
            bus.EntregarAsync(bus.Resultado(trabajos[0], ReconsultaDePrueba.SinDeuda()), ct),
            bus.EntregarAsync(bus.Resultado(trabajos[1], ReconsultaDePrueba.SinDeuda()), ct));

        entregas.Should().OnlyContain(e => e, "ninguna entrega choca ni va a la cola de reintentos");
        var nodo = (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_PROPIETARIO");
        nodo.GetProperty("payload_parcial").GetProperty("personas").EnumerateArray().Select(p => p.GetProperty("persona_id").GetGuid())
            .Should().BeEquivalentTo([trabajos[0].PersonaId!.Value, trabajos[1].PersonaId!.Value], "ninguna borra a la otra");

        (await bus.EntregarAsync(bus.Resultado(trabajos[2], ReconsultaDePrueba.SinDeuda()), ct)).Should().BeTrue();
        (await bus.EntregarAsync(bus.Resultado(runt, RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat("REC112", "VIGENTE"))), ct)).Should().BeTrue();
        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        reconsulta.GetProperty("estado").GetString().Should().Be("SANEADO");
    }

    // D-10 — con el dato de hoy de la misma compañía y placa (reutilizable), la reconsulta igual encola el trabajo.
    [Fact]
    public async Task D10_la_reutilizacion_del_mismo_dia_no_se_aplica()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var otro = await SaneamientoDePrueba.LoteAsync(empresa, ["REC121"], ct);
        await TableroAyudas.PayloadAsync(empresa, otro.Celda("REC121", Fuente.SimitVehiculo),
            """{"semaforo":"VERDE","cantidad_comparendos":0,"comparendos":[]}""", ct);
        var (lote, vehiculo, celda) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC121", ct);

        var marca = await api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id)).PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);

        marca.StatusCode.Should().Be(HttpStatusCode.Created);
        var trabajos = await ReconsultaDePrueba.TrabajosAsync(api, ct);
        trabajos.Select(t => t.ConsultaId).Should().BeEquivalentTo([celda.Id, lote.Celda("REC121", Fuente.Runt).Id],
            "la reconsulta no reutiliza el dato del mismo día y vuelve a consultar las fuentes aplicables");
        trabajos.Should().Contain(t => t.ConsultaId == celda.Id && t.RoutingKey == "consultas.diagnostico.simit_vehiculo");
    }

    // PUT idempotente — el segundo PUT con el saneamiento SOLICITADO responde 200 y no lanza otra reconsulta.
    [Fact]
    public async Task PUT_repetido_responde_200_y_no_lanza_otra_reconsulta()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC131", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));

        var primera = await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);
        var segunda = await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);

        primera.StatusCode.Should().Be(HttpStatusCode.Created);
        segunda.StatusCode.Should().Be(HttpStatusCode.OK);
        var (r1, r2) = ((await SaneamientoDePrueba.JsonAsync(primera, ct)).GetProperty("reconsulta"), (await SaneamientoDePrueba.JsonAsync(segunda, ct)).GetProperty("reconsulta"));
        r2.GetProperty("iniciada_en").GetString().Should().Be(r1.GetProperty("iniciada_en").GetString(), "es la misma reconsulta");
        (await ReconsultaDePrueba.TrabajosAsync(api, ct)).Should().HaveCount(2, "el 200 no encola otra reconsulta; quedan RUNT y SIMIT");
    }

    // Masivo — cada saneamiento creado lanza su reconsulta en el mismo INSERT, también el que no tenía novedad: se vuelven a
    // consultar las celdas aplicables (RUNT y SIMIT).
    [Fact]
    public async Task Masivo_lanza_una_reconsulta_por_vehiculo_con_novedad()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await SaneamientoDePrueba.LoteAsync(empresa, ["REC141", "REC142", "REC143"], ct);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("REC141", Fuente.SimitVehiculo), PayloadConDeuda, ct);
        await TableroAyudas.PayloadAsync(empresa, lote.Celda("REC142", Fuente.SimitVehiculo), PayloadConDeuda, ct);
        var ids = lote.Vehiculos.Select(v => v.Id).ToArray();

        var respuesta = await api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id))
            .PostAsJsonAsync(SaneamientoDePrueba.RutaMasivo, new { vehiculo_ids = ids }, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        var json = await SaneamientoDePrueba.JsonAsync(respuesta, ct);
        json.GetProperty("solicitados").GetInt32().Should().Be(3);
        json.GetProperty("reconsultas_lanzadas").GetInt32().Should().Be(3);
        (await ReconsultaDePrueba.TrabajosAsync(api, ct)).Select(t => t.ConsultaId).Should().BeEquivalentTo([
            lote.Celda("REC141", Fuente.Runt).Id, lote.Celda("REC141", Fuente.SimitVehiculo).Id,
            lote.Celda("REC142", Fuente.Runt).Id, lote.Celda("REC142", Fuente.SimitVehiculo).Id,
            lote.Celda("REC143", Fuente.Runt).Id, lote.Celda("REC143", Fuente.SimitVehiculo).Id,
        ]);
        await using var db = empresa.Db();
        var sinNovedad = await db.Set<SaneamientoEntidad>().AsNoTracking().SingleAsync(s => s.VehiculoId == ids[2], ct);
        sinNovedad.Reconsulta.Should().NotBeNull("sin novedad previa también se vuelven a consultar las fuentes aplicables");
    }

    // DELETE con la reconsulta en curso — 204, la consulta queda NO_CONFIRMADO / CANCELADA sin parcial y un resultado tardío se
    // descarta sin cambiar nada (su llamada sí queda como consumo).
    [Fact]
    public async Task DELETE_con_reconsulta_en_curso_la_cancela_y_descarta_el_resultado_tardio()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, celda) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC151", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);

        var desmarca = await cliente.DeleteAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct);

        desmarca.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var cancelada = await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct, anulado: true);
        var nodo = cancelada.GetProperty("consultas").GetProperty("SIMIT_VEHICULO");
        nodo.GetProperty("fuentes").GetProperty("SIMIT_VEHICULO").GetString().Should().Be("NO_CONFIRMADO");
        nodo.GetProperty("motivo").GetString().Should().Be("CANCELADA");
        nodo.GetProperty("terminada_en").ValueKind.Should().Be(JsonValueKind.String);

        var bus = Motor.Bus(api);
        bus.Responder = t => RespuestaDe(t, "REC151", ReconsultaDePrueba.SinDeuda());
        await bus.ProcesarTodoAsync(ct);

        bus.Muertos.Should().BeEmpty();
        (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct, anulado: true)).GetRawText().Should().Be(cancelada.GetRawText(), "el resultado tardío se descarta");
        (await ReconsultaDePrueba.IntentosAsync(empresa, celda.Id, ct)).Should().ContainSingle(i => i.Disparador == Saneamiento,
            "la llamada al proveedor ocurrió: cuenta como consumo");
    }

    // DELETE concurrente con la escritura de un resultado de la reconsulta — nunca un 409 SANEAMIENTO_EN_GESTION falso.
    [Fact]
    public async Task DELETE_concurrente_con_un_resultado_no_da_409_falso()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC152", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api);
        var trabajo = (await bus.DescartarTrabajosAsync(ct)).Single(t => t.Fuente == "simit_vehiculo");

        var resultado = bus.EntregarAsync(bus.Resultado(trabajo, ReconsultaDePrueba.SinDeuda()), ct);
        var desmarca = cliente.DeleteAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct);
        await Task.WhenAll(resultado, desmarca);

        (await desmarca).StatusCode.Should().Be(HttpStatusCode.NoContent, await (await desmarca).Content.ReadAsStringAsync(ct));
        (await resultado).Should().BeTrue("el resultado se aplica o se descarta, sin chocar");
    }

    // SP-5 — un sobre de la empresa B con el consultaId y el trabajoId de una reconsulta de A no escribe nada en ninguna de las dos.
    [Fact]
    public async Task SP5_un_resultado_con_la_empresa_de_otro_no_escribe()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresas = DosEmpresas.En(api);
        var (a, b) = (empresas.A, empresas.B);
        var (lote, vehiculo, celda) = await ReconsultaDePrueba.ConDeudaSimitAsync(a, "REC161", ct);
        (await api.Cliente(SaneamientoDePrueba.Token(api, a.Id)).PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api);
        var trabajo = (await bus.DescartarTrabajosAsync(ct)).Single(t => t.Fuente == "simit_vehiculo");
        var antes = await ReconsultaDePrueba.JsonbAsync(a, vehiculo, ct);
        var ajeno = bus.Resultado(trabajo with { Sobre = trabajo.Sobre with { TenantId = b.Id } }, ReconsultaDePrueba.SinDeuda());

        (await bus.EntregarAsync(ajeno, ct)).Should().BeTrue();

        (await ReconsultaDePrueba.JsonbAsync(a, vehiculo, ct)).GetRawText().Should().Be(antes.GetRawText());
        (await ReconsultaDePrueba.IntentosAsync(a, celda.Id, ct)).Should().BeEmpty();
        await using var dbB = b.Db();
        (await dbB.Set<IntentoConsulta>().CountAsync(ct)).Should().Be(0);
    }

    // Seg D1 — la reconsulta no cuenta en la numeración de intentos de la celda (#14808 AC3).
    [Fact]
    public void Consumo_SANEAMIENTO_no_cuenta_en_la_auditoria_de_la_celda()
    {
        var t0 = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
        IntentoConsulta Intento(int minuto, DisparadorIntento disparador) => new()
        {
            Fuente = Fuente.SimitVehiculo,
            Disparador = disparador,
            Inicio = t0.AddMinutes(minuto),
            Fin = t0.AddMinutes(minuto).AddSeconds(2),
            Estado = ResultadoIntento.Success,
        };

        var auditoria = AuditoriaConsultaCliente.Desde([Intento(0, DisparadorIntento.Auto), Intento(1, Saneamiento), Intento(2, DisparadorIntento.Reproceso)])!;

        auditoria.Intentos.Should().Be(2);
        auditoria.IntentosDetalle.Select(i => (i.N, i.Disparador)).Should().Equal((1, "AUTOMATICO"), (2, "REPROCESO"));
        AuditoriaConsultaCliente.Desde([Intento(1, Saneamiento)]).Should().BeNull("solo intentos de la reconsulta: la celda no tiene auditoría propia");
    }

    // Seg D1 — el estimado frente a consumido del lote no cuenta la reconsulta.
    [Fact]
    public async Task Consumo_SANEAMIENTO_no_cuenta_en_el_estimado_del_lote()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, estado: Domain.Diagnosticos.EstadoDiagnostico.Completado, estimado: "AL_FINALIZAR",
            alcance: [Fuente.Runt], vehiculos: [new("REC171", [new(Fuente.Runt, EstadoCelda.Completado, 2)])]);
        var celda = lote.Celda("REC171", Fuente.Runt);
        await TableroAyudas.IntentoAsync(empresa, celda, false, ct);
        await TableroAyudas.IntentoAsync(empresa, celda, false, ct, Saneamiento);

        var grilla = await TableroAyudas.JsonAsync(await empresa.Cliente().GetAsync(TableroAyudas.RutaGrilla(lote.Id), ct), ct);

        var runt = grilla.GetProperty("estimado_consultas").EnumerateArray().Single(e => e.GetProperty("fuente").GetString() == "RUNT");
        runt.GetProperty("consumidas").GetInt32().Should().Be(1, "la reconsulta del saneamiento no es consumo del lote");
    }

    // Seg D1 — ni las estadísticas (tiempos por fuente) ni el reporte de consultas (intentos y duración) cuentan la reconsulta.
    [Fact]
    public async Task Consumo_SANEAMIENTO_no_cuenta_en_estadisticas_ni_en_el_reporte_de_consultas()
    {
        await using var api = await Reportes.Catalogo.ReportesDePrueba.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Reportes.Catalogo.ReportesDePrueba.LoteAsync(empresa, [new("REC181")], ct);
        var celda = lote.Celdas.Single();
        await Reportes.Catalogo.ReportesDePrueba.IntentoAsync(empresa, celda, DisparadorIntento.Auto, 1200, ct);
        await Reportes.Catalogo.ReportesDePrueba.IntentoAsync(empresa, celda, Saneamiento, 50_000, ct);
        var hoy = Reportes.Catalogo.ReportesDePrueba.Hoy;

        var consultas = await api.Cliente(Reportes.Catalogo.ReportesDePrueba.Token(api, empresa.Id)).GetAsync(Reportes.Catalogo.ReportesDePrueba.Ruta("consultas"), ct);
        var estadisticas = await empresa.Cliente().GetAsync(Estadisticas.EstadisticasDePrueba.Ruta(hoy, hoy), ct);

        consultas.StatusCode.Should().Be(HttpStatusCode.OK, await consultas.Content.ReadAsStringAsync(ct));
        var fila = Reportes.Catalogo.ReportesDePrueba.Filas(await Reportes.Catalogo.ReportesDePrueba.JsonAsync(consultas, ct)).Should().ContainSingle().Subject;
        fila.GetProperty("intentos").GetInt32().Should().Be(2, "la reconsulta cuenta como consumo SANEAMIENTO");
        fila.GetProperty("duracion_ms").GetInt32().Should().Be(51200);
        fila.GetProperty("origen").GetString().Should().Be("SANEAMIENTO");
        estadisticas.StatusCode.Should().Be(HttpStatusCode.OK, await estadisticas.Content.ReadAsStringAsync(ct));
        var runt = (await Reportes.Catalogo.ReportesDePrueba.JsonAsync(estadisticas, ct)).GetProperty("fuentes").EnumerateArray()
            .Single(f => f.GetProperty("fuente").GetString() == "RUNT");
        runt.GetProperty("tiempo_promedio_ms").GetInt64().Should().Be(1200, "el tiempo de la reconsulta no entra al promedio de la fuente");
    }

    // Seg D1 — el reporte de consumo del backoffice desglosa la reconsulta en consultas_saneamiento (intentos SANEAMIENTO con inicio
    // en el rango y desde_cache=false, por empresa, sin la cohorte de lotes); las consultas_* siguen contando celdas.
    [Fact]
    public async Task Consumo_SANEAMIENTO_sale_desglosado_en_el_reporte_de_consumo()
    {
        var a = Guid.NewGuid();
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: Backoffice.ReportesBackofficeTests.ConIdentidad(
            new Backoffice.EmpresasDePrueba([new(a, "Alfa Renting S.A.S.", "900000001")])));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var ea = new EmpresaDePrueba(api, a);
        var lote = await SaneamientoDePrueba.LoteAsync(ea, ["REC191"], ct);
        var simit = lote.Celda("REC191", Fuente.SimitVehiculo);
        await TableroAyudas.IntentoAsync(ea, simit, false, ct, Saneamiento);
        await TableroAyudas.IntentoAsync(ea, simit, false, ct, Saneamiento);
        await TableroAyudas.IntentoAsync(ea, simit, true, ct, Saneamiento);
        await using (var db = ea.Db())
            await db.Set<CabeceraDiagnostico>().Where(c => c.Id == lote.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.CreadoEn, DateTimeOffset.UtcNow.AddYears(-2)), ct);

        var respuesta = await api.Cliente(Backoffice.ReportesBackofficeTests.TokenFlit(api, Guid.NewGuid())).GetAsync(Backoffice.ReportesBackofficeTests.Global("consumo"), ct);

        var texto = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        var pagina = JsonElement.Parse(texto);
        var claves = Reportes.Catalogo.ReportesDePrueba.Claves(pagina);
        claves.IndexOf("consultas_saneamiento").Should().Be(claves.IndexOf("saneamientos") + 1, "justo después de saneamientos");
        pagina.GetProperty("columnas").EnumerateArray().Single(c => c.GetProperty("clave").GetString() == "consultas_saneamiento")
            .GetProperty("titulo").GetString().Should().Be("Consultas por saneamiento");
        var fila = Reportes.Catalogo.ReportesDePrueba.Filas(pagina).Should().ContainSingle().Subject;
        fila.GetProperty("consultas_saneamiento").GetInt32().Should().Be(2, "sin el desde_cache y sin depender de la cohorte del lote");
        fila.GetProperty("consultas_simit").GetInt32().Should().Be(0, "las consultas_* cuentan celdas de la cohorte");
    }

    // SP-4 — ningún cuerpo (grilla, GET/PUT del saneamiento, backoffice) trae los campos internos del jsonb.
    [Fact]
    public async Task SP4_ninguna_respuesta_expone_parcial_trabajo_ni_intentos_auto()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _, _) = await ReconsultaDePrueba.ConDeudaSimitPropietariosAsync(api, empresa, "REC201", 2, ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        var marca = await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);
        var bus = Motor.Bus(api);
        var trabajos = await bus.DescartarTrabajosAsync(ct);
        var persona = trabajos.First(t => t.Fuente == "simit_propietario");
        (await bus.EntregarAsync(bus.Resultado(persona, ReconsultaDePrueba.SinDeuda()), ct)).Should().BeTrue();
        var sid = (await SaneamientoDePrueba.JsonAsync(marca, ct)).GetProperty("id").GetGuid();

        var cuerpos = new[]
        {
            await marca.Content.ReadAsStringAsync(ct),
            await (await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct)).Content.ReadAsStringAsync(ct),
            await (await cliente.GetAsync(TableroAyudas.RutaGrilla(lote.Id), ct)).Content.ReadAsStringAsync(ct),
            await (await api.Cliente(GestionDePrueba.TokenFlit(api)).GetAsync(GestionDePrueba.Ruta(sid, empresa.Id), ct)).Content.ReadAsStringAsync(ct),
        };

        cuerpos.Should().OnlyContain(c => c.Contains("\"reconsulta\"", StringComparison.Ordinal), "las cuatro lecturas traen el bloque");
        cuerpos.Should().OnlyContain(c => !c.Contains("payload_parcial", StringComparison.Ordinal) && !c.Contains("trabajo_id", StringComparison.Ordinal)
            && !c.Contains("intentos_auto", StringComparison.Ordinal) && !c.Contains("\"personas\"", StringComparison.Ordinal));
    }

    // SP-5 (complementaria, escrita tras el código) — el escritor de la reconsulta con el contexto de la empresa B sobre el saneamiento
    // de A no bloquea ni escribe nada: el filtro global y el tenant_id explícito dejan 0 filas.
    [Fact]
    public async Task SP5_el_escritor_con_la_empresa_de_otro_no_escribe()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresas = DosEmpresas.En(api);
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresas.A, "REC211", ct);
        (await api.Cliente(SaneamientoDePrueba.Token(api, empresas.A.Id)).PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await using var dbA = empresas.A.Db();
        var saneamiento = await dbA.Set<SaneamientoEntidad>().AsNoTracking().SingleAsync(s => s.VehiculoId == vehiculo, ct);

        await using var dbB = empresas.B.Db();
        var bloqueo = () => global::Flit.Diagnostico.Api.Modulos.Saneamiento.EscritorReconsulta.BloquearAsync(dbB, empresas.A.Id, lote.Id, vehiculo, ct);
        var escritas = await global::Flit.Diagnostico.Api.Modulos.Saneamiento.EscritorReconsulta.EscribirAsync(
            dbB, empresas.A.Id, saneamiento.Id, lote.Id, vehiculo, saneamiento.Reconsulta!, """{"v":1}""", ct);

        await bloqueo.Should().ThrowAsync<InvalidOperationException>("la cabecera de A no existe para el contexto de B");
        escritas.Should().Be(0);
        (await ReconsultaDePrueba.JsonbAsync(empresas.A, vehiculo, ct)).GetRawText().Should().Be(JsonElement.Parse(saneamiento.Reconsulta!).GetRawText());
    }

    // SP-6 (complementaria, escrita tras el código) — la clave del nodo sale de un mapa cerrado: una celda fuera de él lanza antes de
    // escribir; cada fuente de saneamiento con celda cae en su celda (SOAT y RTM en la RUNT).
    [Fact]
    public void SP6_la_clave_de_la_celda_sale_de_un_mapa_cerrado()
    {
        var clave = () => global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.Clave(Fuente.Avaluo);

        clave.Should().Throw<ArgumentOutOfRangeException>();
        global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.Clave(global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.CeldaDe(FuenteSaneamiento.Soat)).Should().Be("RUNT");
        global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.Clave(global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.CeldaDe(FuenteSaneamiento.Rtm)).Should().Be("RUNT");
        global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.Clave(global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.CeldaDe(FuenteSaneamiento.Impuesto)).Should().Be("IMPUESTO_DEPARTAMENTAL");
        global::Flit.Diagnostico.Api.Modulos.Saneamiento.MapaReconsulta.FuentesDe(Fuente.Runt).Should().Equal(FuenteSaneamiento.Soat, FuenteSaneamiento.Rtm);
    }
    // Masivo (tanda de correcciones, n.º 2) — con dos lotes y varios vehículos, la precarga por lote deja a cada saneamiento
    // su reconsulta y sus trabajos sobre SUS celdas aplicables, también al que no tenía novedad.
    [Fact]
    public async Task Masivo_de_dos_lotes_con_varios_vehiculos_lanza_cada_reconsulta_sobre_su_celda()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var uno = await SaneamientoDePrueba.LoteAsync(empresa, ["REC311", "REC312", "REC313"], ct);
        var dos = await SaneamientoDePrueba.LoteAsync(empresa, ["REC314", "REC315"], ct);
        var conNovedad = new[]
        {
            uno.Celda("REC311", Fuente.SimitVehiculo), uno.Celda("REC312", Fuente.SimitVehiculo),
            dos.Celda("REC314", Fuente.SimitVehiculo), dos.Celda("REC315", Fuente.SimitVehiculo),
        };
        foreach (var celda in conNovedad)
            await TableroAyudas.PayloadAsync(empresa, celda, PayloadConDeuda, ct);
        var ids = uno.Vehiculos.Concat(dos.Vehiculos).Select(v => v.Id).ToArray();

        var respuesta = await api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id))
            .PostAsJsonAsync(SaneamientoDePrueba.RutaMasivo, new { vehiculo_ids = ids }, ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        var json = await SaneamientoDePrueba.JsonAsync(respuesta, ct);
        json.GetProperty("solicitados").GetInt32().Should().Be(5);
        json.GetProperty("reconsultas_lanzadas").GetInt32().Should().Be(5);
        var trabajos = await ReconsultaDePrueba.TrabajosAsync(api, ct);
        trabajos.Select(t => t.ConsultaId).Should().BeEquivalentTo([
            uno.Celda("REC311", Fuente.Runt).Id, uno.Celda("REC311", Fuente.SimitVehiculo).Id,
            uno.Celda("REC312", Fuente.Runt).Id, uno.Celda("REC312", Fuente.SimitVehiculo).Id,
            uno.Celda("REC313", Fuente.Runt).Id, uno.Celda("REC313", Fuente.SimitVehiculo).Id,
            dos.Celda("REC314", Fuente.Runt).Id, dos.Celda("REC314", Fuente.SimitVehiculo).Id,
            dos.Celda("REC315", Fuente.Runt).Id, dos.Celda("REC315", Fuente.SimitVehiculo).Id,
        ]);
        foreach (var celda in conNovedad)
        {
            var nodo = (await ReconsultaDePrueba.JsonbAsync(empresa, celda.VehiculoId, ct)).GetProperty("consultas").GetProperty("SIMIT_VEHICULO");
            nodo.GetProperty("trabajo_id").GetGuid().Should().Be(trabajos.Single(t => t.ConsultaId == celda.Id).TrabajoId, "cada vehículo con su trabajo");
        }

        await using var db = empresa.Db();
        (await db.Set<SaneamientoEntidad>().AsNoTracking().SingleAsync(s => s.VehiculoId == uno.Vehiculos[2].Id, ct)).Reconsulta.Should().NotBeNull(
            "el vehículo sin novedad previa también vuelve a consultar sus fuentes aplicables");
    }

    // n.º 3 — una excepción al lanzar la reconsulta (aquí, al leer la configuración del plazo) no revierte el PUT: 201, reconsulta null
    // y ningún trabajo huérfano en la outbox.
    [Fact]
    public async Task Fallo_al_lanzar_la_reconsulta_no_revierte_el_PUT()
    {
        var reloj = new RelojManual();
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
        {
            b.Services.AddSingleton<TimeProvider>(reloj);
            b.Services.AddSingleton<IOptions<OpcionesReconsulta>>(new OpcionesQueFallan());
        });
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC321", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));

        var marca = await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);

        marca.StatusCode.Should().Be(HttpStatusCode.Created, await marca.Content.ReadAsStringAsync(ct));
        var cuerpo = await SaneamientoDePrueba.JsonAsync(marca, ct);
        (!cuerpo.TryGetProperty("reconsulta", out var bloque) || bloque.ValueKind == JsonValueKind.Null).Should().BeTrue("sin reconsulta");
        await using var db = empresa.Db();
        (await db.Set<SaneamientoEntidad>().AsNoTracking().SingleAsync(s => s.VehiculoId == vehiculo, ct)).Reconsulta.Should().BeNull();
        (await ReconsultaDePrueba.TrabajosAsync(api, ct)).Should().BeEmpty("sin reconsulta guardada no queda trabajo huérfano");
    }

    // n.º 4 — sin celdas aplicables la reconsulta queda null, aunque el hallazgo sea OTRO.
    [Fact]
    public async Task Solo_hallazgos_OTRO_dejan_la_reconsulta_null()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        using var scope = api.App.Services.CreateScope();
        var lanzador = scope.ServiceProvider.GetRequiredService<LanzadorReconsulta>();
        var saneamiento = new SaneamientoEntidad { TenantId = Guid.NewGuid(), DiagnosticoId = Guid.NewGuid(), VehiculoId = Guid.NewGuid(), Reconsulta = """{"v":1}""" };

        var lanzada = await lanzador.LanzarCeldasAsync(saneamiento, new DatosReconsulta(null, false, []), DateTimeOffset.UtcNow, ct);

        lanzada.Should().BeFalse();
        saneamiento.Reconsulta.Should().BeNull("sin consultas no hay reconsulta que mostrar");
    }

    // n.º 7 — con dos propietarios, la bandera «sin paz y salvo» que solo trae la respuesta cruda del PRIMERO (sin comparendos en el
    // payload normalizado) cuenta en el veredicto aunque la última persona responda limpia: NO_SANEADO, no un SANEADO falso.
    [Fact]
    public async Task Dos_propietarios_la_respuesta_cruda_del_primero_cuenta_en_el_veredicto()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, _, _) = await ReconsultaDePrueba.ConDeudaSimitPropietariosAsync(api, empresa, "REC331", 2, ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api);
        var todos = await bus.DescartarTrabajosAsync(ct);
        var trabajos = todos.Where(t => t.Fuente == "simit_propietario").ToList();
        var runt = todos.Single(t => t.Fuente == "runt");
        trabajos.Should().HaveCount(2);
        var sinPazYSalvo = ConsultasSimuladas.ConCrudo(ReconsultaDePrueba.SinDeuda(), "verifik_simit", "person", """{"data":{"multas":[],"pazSalvo":false}}""");

        (await bus.EntregarAsync(bus.Resultado(trabajos[0], sinPazYSalvo), ct)).Should().BeTrue();
        (await bus.EntregarAsync(bus.Resultado(trabajos[1], ReconsultaDePrueba.SinDeuda()), ct)).Should().BeTrue();
        (await bus.EntregarAsync(bus.Resultado(runt, RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat("REC331", "VIGENTE"))), ct)).Should().BeTrue();

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal([
            ("SIMIT_PROPIETARIO", "SIMIT_PROPIETARIO", "NO_SANEADO", (string?)null),
            ("SOAT", "RUNT", "SANEADO", (string?)null),
            ("RTM", "RUNT", "SANEADO", (string?)null),
        ], "la primera persona sigue sin paz y salvo");
        (await ReconsultaDePrueba.JsonbAsync(empresa, vehiculo, ct)).GetProperty("consultas").GetProperty("SIMIT_PROPIETARIO")
            .GetProperty("payload_parcial").ValueKind.Should().Be(JsonValueKind.Null, "el parcial se borra al cerrar");
    }

    // n.º 6 (complementaria, escrita tras el código) — AC1 con SOAT: la RUNT dice SOAT NO VIGENTE; la reconsulta de la celda RUNT
    // responde VIGENTE (renovado) y la fuente SOAT termina SANEADO.
    [Fact]
    public async Task AC1_SOAT_vencido_y_luego_renovado_termina_SANEADO()
    {
        var (api, _) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await SaneamientoDePrueba.LoteAsync(empresa, ["REC341"], ct);
        var runt = lote.Celda("REC341", Fuente.Runt);
        await RespuestaFuenteTests.GuardarCifradaAsync(api, runt.Id,
            RespuestaFuenteTests.Cifrar(api, BusDePrueba.FormatoConsultas.Format(ReconsultaDePrueba.RuntConSoat("REC341", "NO VIGENTE"))), ct);
        var vehiculo = lote.Vehiculos.Single().Id;
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));

        var marca = await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct);

        marca.StatusCode.Should().Be(HttpStatusCode.Created, await marca.Content.ReadAsStringAsync(ct));
        ReconsultaDePrueba.Fuentes((await SaneamientoDePrueba.JsonAsync(marca, ct)).GetProperty("reconsulta"))
            .Should().Equal(FuentesRuntYSimit("EN_CURSO"));
        var bus = Motor.Bus(api);
        bus.Responder = t => t.Fuente == "simit_vehiculo"
            ? ReconsultaDePrueba.SinDeuda()
            : RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat("REC341", "VIGENTE"));
        await bus.ProcesarTodoAsync(ct);

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        reconsulta.GetProperty("estado").GetString().Should().Be("SANEADO");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal(FuentesRuntYSimit("SANEADO"));
    }

    // n.º 6 (complementaria, escrita tras el código) — AC2 con el impuesto departamental: la deuda sigue en la reconsulta → NO_SANEADO.
    [Fact]
    public async Task AC2_deuda_de_impuesto_que_sigue_termina_NO_SANEADO()
    {
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var empresa = sembrado.Empresa;
        CeldaConsulta impuesto;
        await using (var db = empresa.Db())
            impuesto = await db.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
        await TableroAyudas.PayloadAsync(empresa, impuesto, """{"monto_total":250000,"tiene_deuda":true,"vigencias":[{"anio":2026,"valor":250000,"pagada":false}]}""", ct);
        var bus = Motor.Bus(api);
        await bus.DescartarTrabajosAsync(ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));

        var marca = await cliente.PutAsync(SaneamientoDePrueba.Ruta(sembrado.LoteId, sembrado.VehiculoId), null, ct);

        marca.StatusCode.Should().Be(HttpStatusCode.Created, await marca.Content.ReadAsStringAsync(ct));
        ReconsultaDePrueba.Fuentes((await SaneamientoDePrueba.JsonAsync(marca, ct)).GetProperty("reconsulta"))
            .Should().Equal([
                ("IMPUESTO", "IMPUESTO_DEPARTAMENTAL", "EN_CURSO", (string?)null),
                ("SOAT", "RUNT", "EN_CURSO", (string?)null),
                ("RTM", "RUNT", "EN_CURSO", (string?)null),
            ]);
        bus.Responder = t => t.Fuente == "runt"
            ? RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat("TST901", "VIGENTE"))
            : RespuestaSimulada.Ok(ConsultasSimuladas.Impuesto(
                new ResultadoImpuesto(250000, [new(2026, 250000, false)], "05", TieneDeuda: true), "otro"));
        await bus.ProcesarTodoAsync(ct);

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(sembrado.LoteId, sembrado.VehiculoId), ct), ct))
            .GetProperty("reconsulta");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal([
            ("IMPUESTO", "IMPUESTO_DEPARTAMENTAL", "NO_SANEADO", (string?)null),
            ("SOAT", "RUNT", "SANEADO", (string?)null),
            ("RTM", "RUNT", "SANEADO", (string?)null),
        ]);
    }

    // n.º 6 (complementaria, escrita tras el código) — AC1 tras un transitorio: el primer intento falla (Unavailable), el reintento
    // responde sin deuda y la fuente termina SANEADO; dos consumos SANEAMIENTO (error y éxito).
    [Fact]
    public async Task AC1_transitorio_y_luego_OK_en_el_reintento_termina_SANEADO()
    {
        var (api, reloj) = await ReconsultaDePrueba.ArrancarAsync();
        await using var _api = api;
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var (lote, vehiculo, celda) = await ReconsultaDePrueba.ConDeudaSimitAsync(empresa, "REC351", ct);
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, empresa.Id));
        (await cliente.PutAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), null, ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bus = Motor.Bus(api, maxReintentos: 3);
        var llamadas = 0;
        bus.Responder = t => t.Fuente == "runt"
            ? RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat("REC351", "VIGENTE"))
            : Interlocked.Increment(ref llamadas) == 1 ? RespuestaSimulada.Fallo(StatusCode.Unavailable) : ReconsultaDePrueba.SinDeuda();

        await bus.ProcesarTodoAsync(ct);
        (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct))
            .GetProperty("reconsulta").GetProperty("estado").GetString().Should().Be("EN_CURSO");
        reloj.Avanzar(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(16));
        for (var vuelta = 0; vuelta < 3; vuelta++)
        {
            await bus.ProcesarTodoAsync(ct);
            reloj.Avanzar(TimeSpan.FromSeconds(16));
        }

        var reconsulta = (await SaneamientoDePrueba.JsonAsync(await cliente.GetAsync(SaneamientoDePrueba.Ruta(lote.Id, vehiculo), ct), ct)).GetProperty("reconsulta");
        ReconsultaDePrueba.Fuentes(reconsulta).Should().Equal(FuentesRuntYSimit("SANEADO"));
        (await ReconsultaDePrueba.IntentosAsync(empresa, celda.Id, ct)).Select(i => (i.Disparador, i.Estado))
            .Should().Equal((Saneamiento, ResultadoIntento.Error), (Saneamiento, ResultadoIntento.Success));
    }

    /// <summary>RUNT vigente (SOAT y RTM) y la respuesta de la otra celda, según la fuente del trabajo.</summary>
    private static RespuestaSimulada RespuestaDe(TrabajoAtendido trabajo, string placa, RespuestaSimulada distintaDeRunt) =>
        trabajo.Fuente == "runt" ? RespuestaSimulada.Ok(ReconsultaDePrueba.RuntConSoat(placa, "VIGENTE")) : distintaDeRunt;

    /// <summary>Fuentes de un vehículo con RUNT y SIMIT del vehículo, en el orden del enum.</summary>
    private static (string?, string?, string?, string?)[] FuentesRuntYSimit(string estado, string? motivo = null) =>
    [
        ("SIMIT_VEHICULO", "SIMIT_VEHICULO", estado, motivo),
        ("SOAT", "RUNT", estado, motivo),
        ("RTM", "RUNT", estado, motivo),
    ];

    /// <summary>Opciones de la reconsulta que lanzan al leerse: fuerzan una excepción dentro del lanzador.</summary>
    private sealed class OpcionesQueFallan : IOptions<OpcionesReconsulta>
    {
        public OpcionesReconsulta Value => throw new InvalidOperationException("Opciones de prueba que fallan a propósito.");
    }
}

/// <summary>Ayudas de la reconsulta del saneamiento (HU #14810): arranque con reloj manual, siembra con novedad y lecturas directas.</summary>
internal static class ReconsultaDePrueba
{
    private const string PayloadConDeuda =
        """{"semaforo":"ROJO","cantidad_comparendos":1,"comparendos":[{"numero":"REC-C-1","fecha":"2026-09-30","valor":"468500.50","estado":"PENDIENTE"}]}""";

    public static async Task<(ApiDePrueba Api, RelojManual Reloj)> ArrancarAsync()
    {
        var reloj = new RelojManual();
        var api = await ApiDePrueba.ConBaseAsync(configurar: b => b.Services.AddSingleton<TimeProvider>(reloj));
        return (api, reloj);
    }

    /// <summary>SIMIT del vehículo sin comparendos (la novedad desapareció).</summary>
    public static RespuestaSimulada SinDeuda() =>
        RespuestaSimulada.Ok(ConsultasSimuladas.Multas(new ResultadoSimit("VERDE", 0, []), "SIMIT"));

    /// <summary>SIMIT con un comparendo (la novedad sigue).</summary>
    public static RespuestaSimulada ConDeuda() =>
        RespuestaSimulada.Ok(ConsultasSimuladas.Multas(new ResultadoSimit("ROJO", 1, [new ComparendoSimit("REC-C-2", "2026-10-01", "100000", "PENDIENTE", null)]), "SIMIT"));

    /// <summary>La RUNT de Intempo con un SOAT en <paramref name="soat"/> y la RTM vigente (placa ficticia, sin personas).</summary>
    public static ConsultarVehiculoIntempoResponse RuntConSoat(string placa, string soat)
    {
        var vehiculo = new VehiculoIntempo
        {
            Plate = placa,
            InformacionGeneral = new InformacionGeneralIntempo
            {
                NoPlaca = placa, TipoServicio = "PARTICULAR", Clasificacion = "AUTOMOVIL", ClaseVehiculo = "AUTOMOVIL", FechaMatricula = "15/03/2015",
                EstadoDelVehiculo = "ACTIVO", Prendas = "NO", TieneGravamenes = "NO", OrganismoTransito = "STRIA PRUEBA",
            },
        };
        vehiculo.Soat.Add(new SoatIntempo { Estado = soat, NoPoliza = "SOAT-0001", FechaVencimiento = "31/05/2027", EntidadExpideSoat = "ASEGURADORA FICTICIA" });
        vehiculo.TecnoMecanica.Add(new TecnoMecanicaIntempo { Vigente = "SI", NroCertificado = "RTM-0001", FechaVigente = "10/01/2027", CdaExpide = "CDA FICTICIO" });
        return new ConsultarVehiculoIntempoResponse { Proveedor = "intempo", Resultado = ResultadoRuntIntempo.Encontrado, Vehiculo = vehiculo };
    }

    /// <summary>Lote con un vehículo terminado cuya celda SIMIT del vehículo tiene comparendos (novedad).</summary>
    public static async Task<(LoteSembrado Lote, Guid Vehiculo, CeldaConsulta Celda)> ConDeudaSimitAsync(EmpresaDePrueba empresa, string placa, CancellationToken ct)
    {
        var lote = await SaneamientoDePrueba.LoteAsync(empresa, [placa], ct);
        var celda = await TableroAyudas.PayloadAsync(empresa, lote.Celda(placa, Fuente.SimitVehiculo), PayloadConDeuda, ct);
        return (lote, lote.Vehiculos.Single().Id, celda);
    }

    /// <summary>
    /// Lote con un vehículo terminado con RUNT y SIMIT_PROPIETARIO COMPLETADOS: <paramref name="propietarios"/> personas con documento
    /// cifrado y todas OK con deuda en el payload de la celda.
    /// </summary>
    public static async Task<(LoteSembrado Lote, Guid Vehiculo, CeldaConsulta Celda, List<Guid> Personas)> ConDeudaSimitPropietariosAsync(
        ApiDePrueba api, EmpresaDePrueba empresa, string placa, int propietarios, CancellationToken ct)
    {
        var protector = api.App.Services.GetRequiredService<IProtectorDocumentoPersona>();
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, version: 5, vehiculos:
            [new(placa, [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitPropietario, EstadoCelda.Completado, 2)])]);
        var vehiculo = lote.Vehiculos.Single().Id;
        var personas = Enumerable.Range(1, propietarios).Select(orden => new PersonaVehiculo
        {
            VehiculoId = vehiculo,
            Rol = RolPersona.Propietario,
            Orden = orden,
            DocTipo = "CC",
            DocCifrado = protector.Proteger($"99999{orden:000}"),
            Origen = OrigenDocumento.Proveedor,
            CreadoEn = DateTimeOffset.UtcNow,
        }).ToList();
        await using (var db = empresa.Db())
        {
            db.AddRange(personas);
            await db.SaveChangesAsync(ct);
        }

        var payload = JsonSerializer.Serialize(new
        {
            personas = personas.Select(p => new
            {
                persona_id = p.Id,
                orden = p.Orden,
                consulta = "SIMIT",
                estado = "OK",
                resultado = JsonElement.Parse(PayloadConDeuda),
                consultado_en = DateTimeOffset.UtcNow.AddMinutes(-5),
            }),
        });
        var celda = await TableroAyudas.PayloadAsync(empresa, lote.Celda(placa, Fuente.SimitPropietario), payload, ct);
        return (lote, vehiculo, celda, [.. personas.Select(p => p.Id)]);
    }

    public static async Task<CeldaConsulta> CeldaAsync(EmpresaDePrueba empresa, Guid celda, CancellationToken ct)
    {
        await using var db = empresa.Db();
        return await db.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.Id == celda, ct);
    }

    public static async Task<List<IntentoConsulta>> IntentosAsync(EmpresaDePrueba empresa, Guid celda, CancellationToken ct)
    {
        await using var db = empresa.Db();
        return await db.Set<IntentoConsulta>().AsNoTracking().Where(i => i.ConsultaId == celda).OrderBy(i => i.Inicio).ThenBy(i => i.Id).ToListAsync(ct);
    }

    /// <summary>El jsonb <c>reconsulta</c> del saneamiento del vehículo (el vigente, o el anulado si <paramref name="anulado"/>).</summary>
    public static async Task<JsonElement> JsonbAsync(EmpresaDePrueba empresa, Guid vehiculo, CancellationToken ct, bool anulado = false)
    {
        await using var db = empresa.Db();
        var texto = await db.Set<SaneamientoEntidad>().AsNoTracking()
            .Where(s => s.VehiculoId == vehiculo && (anulado ? s.Estado == EstadoSaneamiento.Anulado : s.Estado != EstadoSaneamiento.Anulado))
            .Select(s => s.Reconsulta).SingleAsync(ct);
        texto.Should().NotBeNull("el saneamiento lanzó una reconsulta");
        return JsonElement.Parse(texto!);
    }

    /// <summary>Los trabajos de consulta que hay en la outbox hacia <c>flit.consultas</c> (sin marcarlos).</summary>
    public static async Task<List<TrabajoAtendido>> TrabajosAsync(ApiDePrueba api, CancellationToken ct)
    {
        await using var db = DosEmpresas.Contexto(api.BaseDeDatos, null);
        var filas = await db.Set<OutboxMessage>().AsNoTracking().Where(m => m.Exchange == "flit.consultas").OrderBy(m => m.OccurredAt).ToListAsync(ct);
        return [.. filas.Select(f => new TrabajoAtendido(f.Id, f.RoutingKey, EventEnvelope.FromJson(Encoding.UTF8.GetBytes(f.Payload))))];
    }

    /// <summary>Las fuentes del bloque <c>reconsulta</c>: (fuente, celda, estado, motivo).</summary>
    public static List<(string?, string?, string?, string?)> Fuentes(JsonElement reconsulta) =>
        [.. reconsulta.GetProperty("fuentes").EnumerateArray().Select(f => (
            f.GetProperty("fuente").GetString(), f.GetProperty("celda").GetString(), f.GetProperty("estado").GetString(),
            f.GetProperty("motivo").ValueKind == JsonValueKind.Null ? null : f.GetProperty("motivo").GetString()))];
}
