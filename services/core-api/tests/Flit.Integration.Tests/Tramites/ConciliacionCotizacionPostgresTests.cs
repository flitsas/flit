using System.Data.Common;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15312 — <c>/api/v1/tramites/instances/{id}/quote/reconciliations</c> por HTTP con base real. Uso de ejemplo:
/// <c>POST …/quote/reconciliations { "quoteId": "…", "currentReconciliationId": null, "invoiceAmountCop": 350000 }</c>.
/// </summary>
[Trait("Feature", "15287")]
public sealed class ConciliacionCotizacionPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string Tabla = "tramites.procedure_instance_quote_reconciliations";
    private const long Rubro = 300_000;

    // Consultas de los guardados que se detienen: la primera toma el trámite; la segunda choca con otra vigente sin confirmar.
    private const string EsperaTramite = "FOR NO KEY UPDATE";
    private const string EsperaVigente = $"INSERT INTO {Tabla}";

    private static readonly Guid Empresa = HierarchyScenario.X;
    private static readonly Guid Tramite = HierarchyScenario.DraftProcedureOf(Empresa);
    private static readonly Guid Uno = HierarchyScenario.UserOf(HierarchyScenario.S);
    private static readonly Guid Dos = HierarchyScenario.UserOf(HierarchyScenario.P);
    private static readonly string[] CamposDelItem =
        ["id", "quoteId", "invoiceAmountCop", "quotedOrganismAmountCop", "differenceCop", "isCurrent", "isComparable", "reconciledAt", "reconciledByName"];

    private readonly WebApplicationFactory<Program> _original = new();
    private WebApplicationFactory<Program>? _host;

    /// <summary>Se crea después de fijar la conexión. La cotización va apagada: conciliar no depende de ella (CG-1).</summary>
    private WebApplicationFactory<Program> Host =>
        _host ??= _original.WithWebHostBuilder(b => b.UseSetting("Cotizacion:Habilitada", "false"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public override async ValueTask DisposeAsync()
    {
        if (_host is not null)
            await _host.DisposeAsync();
        await _original.DisposeAsync();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    // ── AC1 ─────────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task HU15312_AC1_RegistraComparaYReemplaza_SinCambiarNadaMas()
    {
        var cotizacion = await PrepararAsync();
        using var uno = Cliente(Uno);
        using var dos = Cliente(Dos);
        await EjecutarAsync(
            $"""
            INSERT INTO tramites.procedure_instance_commercial (tenant_id, procedure_instance_id, valor_venta) VALUES ('{Empresa}', '{Tramite}', 40000000);
            UPDATE tramites.procedure_instances SET consolidado_wizard_vigente = true, consolidado_maestro_vigente = true WHERE id = '{Tramite}';
            """);
        var antes = await HuellaAsync();

        var vacio = await LeerAsync(uno);
        vacio.Estado.Should().Be(200, "respuesta: {0}", vacio.Cuerpo);
        vacio.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
        vacio.Cuerpo!.AsObject().Select(c => c.Key).Should().BeEquivalentTo("procedureInstanceId", "canReconcile", "blockedReason", "quote", "items");
        vacio.Cuerpo["procedureInstanceId"]!.GetValue<Guid>().Should().Be(Tramite);
        vacio.Cuerpo["canReconcile"]!.GetValue<bool>().Should().BeTrue();
        vacio.Cuerpo["blockedReason"].Should().BeNull();
        vacio.Cuerpo["quote"]!["id"]!.GetValue<Guid>().Should().Be(cotizacion);
        vacio.Cuerpo["quote"]!["organismAmountCop"]!.GetValue<long>().Should().Be(Rubro);
        vacio.Cuerpo["items"]!.AsArray().Should().BeEmpty();
        (await CotizacionAsync(uno))["reconciliation"].Should().BeNull("hasta conciliar, el total es una estimación");

        var primera = await ConciliarAsync(uno, new
        {
            quoteId = cotizacion,
            currentReconciliationId = (Guid?)null,
            invoiceAmountCop = 350_000,
            quotedOrganismAmountCop = 1,
            differenceCop = 1,
            reconciledAt = "2020-01-01T00:00:00Z",
            reconciledBy = Dos,
            tenantId = Dos,
            note = "x",
        });
        primera.Estado.Should().Be(201, "respuesta: {0}", primera.Cuerpo);
        primera.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
        var item = primera.Cuerpo!["items"]!.AsArray().Should().ContainSingle().Subject!;
        item.AsObject().Select(c => c.Key).Should().BeEquivalentTo(CamposDelItem);
        item["quotedOrganismAmountCop"]!.GetValue<long>().Should().Be(Rubro, "se compara con el rubro, no con el total");
        item["differenceCop"]!.GetValue<long>().Should().Be(50_000);
        item["isComparable"]!.GetValue<bool>().Should().BeTrue();
        item["reconciledAt"]!.GetValue<DateTimeOffset>().Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(2));
        item["reconciledByName"]!.GetValue<string>().Should().Be("Gestor S");
        var id = item["id"]!.GetValue<Guid>();

        var enCotizacion = (await CotizacionAsync(uno))["reconciliation"]!.AsObject();
        enCotizacion.Select(c => c.Key).Should().BeEquivalentTo(
            ["id", "invoiceAmountCop", "quotedOrganismAmountCop", "differenceCop", "reconciledAt", "isComparable"], "sin autor (SG-14)");
        enCotizacion["id"]!.GetValue<Guid>().Should().Be(id);
        using (var deLaEmpresa = Cliente(HierarchyScenario.UserOf(Empresa), "AdminCompany", token: Empresa))
            (await CotizacionAsync(deLaEmpresa))["reconciliation"]!["id"]!.GetValue<Guid>().Should().Be(id, "la ve quien ve el trámite");

        var segunda = await ConciliarAsync(dos, new { quoteId = cotizacion, currentReconciliationId = id, invoiceAmountCop = 250_000 });
        segunda.Estado.Should().Be(201);
        segunda.Cuerpo!["items"]!.AsArray().Select(i => (i!["differenceCop"]!.GetValue<long>(), i["isCurrent"]!.GetValue<bool>(), i["reconciledByName"]!.GetValue<string>()))
            .Should().Equal((-50_000, true, "Gestor P"), (50_000, false, "Gestor S"));
        JsonNode.DeepEquals((await LeerAsync(uno)).Cuerpo, segunda.Cuerpo).Should().BeTrue();

        (await EscalarAsync<bool>(
            $"""
            SELECT (SELECT reconciled_by = '{Uno}' AND created_by = '{Uno}' AND updated_by = '{Dos}' AND updated_at IS NOT NULL AND row_version = 1 FROM {Tabla} WHERE id = '{id}')
               AND (SELECT reconciled_by = '{Dos}' AND created_by = '{Dos}' AND updated_by IS NULL FROM {Tabla} WHERE is_current)
               AND NOT EXISTS (SELECT 1 FROM {Tabla} WHERE note IS NOT NULL)
            """)).Should().BeTrue("cada fila dice quién la creó y quién la reemplazó");
        (await HuellaAsync()).Should().Be(antes, "ni el trámite, ni la venta, ni la cotización, ni los documentos, ni el historial de estados cambian");
    }

    // ── AC2 ─────────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task HU15312_AC2_CadaMotivoTieneSuCodigo_EnElOrdenDelContrato_YNoGuardaNada()
    {
        var cotizacion = await PrepararAsync();
        using var cliente = Cliente(Uno);
        var valido = new { quoteId = cotizacion, invoiceAmountCop = 350_000 };

        foreach (var estado in new[] { "borrador", "anulado", "preparado", "preasignacion", "asignado", "entregado", "rechazado", "revocado" })
        {
            await CambiarEstadoAsync(estado);
            Rechazo(await ConciliarAsync(cliente, valido), 409, "conciliacion_solo_aprobado", estado);
            var leido = (await LeerAsync(cliente)).Cuerpo!;
            leido["canReconcile"]!.GetValue<bool>().Should().BeFalse(estado);
            leido["blockedReason"]!.GetValue<string>().Should().Be("conciliacion_solo_aprobado", estado);
        }

        Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 0 }), 422, "monto_invalido", "antes que el estado");
        await CambiarEstadoAsync("aprobado");
        foreach (var monto in new object?[] { 0, -1, 1.5, 1_000_000_000_000, "350000", null })
            Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = monto }), 422, "monto_invalido", $"{monto}");
        Rechazo(await ConciliarAsync(cliente, new { }), 422, "monto_invalido", "sin campos");

        await EjecutarAsync($"UPDATE tramites.procedure_instance_quotes SET organism_amount_cop = NULL WHERE id = '{cotizacion}'");
        Rechazo(await ConciliarAsync(cliente, valido), 422, "organismo_no_disponible", "sin rubro no hay con qué comparar");
        Rechazo(await ConciliarAsync(cliente, new { quoteId = Guid.NewGuid(), invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", "antes que el organismo");
        var sinRubro = (await LeerAsync(cliente)).Cuerpo!;
        sinRubro["blockedReason"]!.GetValue<string>().Should().Be("organismo_no_disponible");
        sinRubro["quote"]!["id"]!.GetValue<Guid>().Should().Be(cotizacion);
        sinRubro["quote"]!["organismAmountCop"].Should().BeNull();

        await EjecutarAsync($"DELETE FROM tramites.procedure_instance_quotes WHERE id = '{cotizacion}'");
        Rechazo(await ConciliarAsync(cliente, valido), 422, "cotizacion_ausente", "sin cotización");
        var sinCotizacion = (await LeerAsync(cliente)).Cuerpo!;
        sinCotizacion["blockedReason"]!.GetValue<string>().Should().Be("cotizacion_ausente");
        sinCotizacion["quote"].Should().BeNull();

        (await FilasAsync()).Should().Be(0);
    }

    [PostgresFact]
    public async Task HU15312_AC2_VuelveABorradorYRecotiza_ConservaElHistorial_YBorrarElTramiteLoBorraTodo()
    {
        var cotizacion = await PrepararAsync();
        using var cliente = Cliente(Uno);
        var vieja = Vigente((await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 350_000 })).Cuerpo);

        // La máquina de estados no lo permite hoy (Q-5): solo puede ocurrir por SQL.
        await CambiarEstadoAsync("borrador");
        var nueva = Cotizacion(total: 900_000, organismo: 400_000);
        await using (var ctx = NewRetryingContext())
        {
            (await new ProcedureInstanceQuoteRepository(ctx).SaveAsync(nueva, cotizacion, _ => true, Ct)).Should().Be(
                CotizacionGuardado.Guardada, "conciliar no impide recotizar");
        }

        (await CotizacionAsync(cliente))["reconciliation"]!["isComparable"]!.GetValue<bool>().Should().BeFalse();
        await CambiarEstadoAsync("aprobado");
        var leido = (await LeerAsync(cliente)).Cuerpo!;
        leido["canReconcile"]!.GetValue<bool>().Should().BeTrue();
        leido["quote"]!["organismAmountCop"]!.GetValue<long>().Should().Be(400_000);
        var conservada = leido["items"]!.AsArray().Should().ContainSingle().Subject!;
        (conservada["id"]!.GetValue<Guid>(), conservada["isCurrent"]!.GetValue<bool>(), conservada["isComparable"]!.GetValue<bool>(), conservada["quotedOrganismAmountCop"]!.GetValue<long>())
            .Should().Be((vieja, true, false, Rubro));

        Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, currentReconciliationId = vieja, invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", "esa cotización ya no es la vigente");
        var otra = await ConciliarAsync(cliente, new { quoteId = nueva.Id, currentReconciliationId = vieja, invoiceAmountCop = 380_000 });
        otra.Estado.Should().Be(201);
        otra.Cuerpo!["items"]!.AsArray().Select(i => (i!["isCurrent"]!.GetValue<bool>(), i["isComparable"]!.GetValue<bool>(), i["differenceCop"]!.GetValue<long>()))
            .Should().Equal((true, true, -20_000), (false, false, 50_000));
        (await CotizacionAsync(cliente))["reconciliation"]!["isComparable"]!.GetValue<bool>().Should().BeTrue();

        await EjecutarAsync($"DELETE FROM tramites.procedure_instances WHERE id = '{Tramite}'");
        (await FilasAsync()).Should().Be(0);
        (await EscalarAsync<long>($"SELECT count(*) FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = '{Tramite}'")).Should().Be(0);
    }

    // ── SG-10 y SG-11 ───────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task SG10_SoloElSuperAdmin_YElRechazoNoDiceSiElTramiteExiste()
    {
        var cotizacion = await PrepararAsync();
        var cuerpo = new { quoteId = cotizacion, invoiceAmountCop = 350_000 };
        using (var anonimo = Host.CreateClient())
        {
            anonimo.DefaultRequestHeaders.Add("X-Tenant-Id", Empresa.ToString());
            (await LeerAsync(anonimo)).Estado.Should().Be(401);
            (await ConciliarAsync(anonimo, cuerpo)).Estado.Should().Be(401);
        }

        foreach (var (rol, tenant) in new[]
                 {
                     ("Radicador", Empresa), ("AdminCompany", Empresa), ("AdminCompany", HierarchyScenario.P), ("admin_tramites", Empresa),
                     ("ot_admin", HierarchyScenario.O), ("ot_caja", HierarchyScenario.O),
                 })
        {
            using var cliente = Cliente(HierarchyScenario.UserOf(Empresa), rol, token: tenant);
            var existe = await LeerAsync(cliente);
            var noExiste = await LeerAsync(cliente, Guid.NewGuid());
            existe.Estado.Should().Be(403, rol);
            noExiste.Estado.Should().Be(403, rol);
            JsonNode.DeepEquals(existe.Cuerpo, noExiste.Cuerpo).Should().BeTrue(rol);
            (await ConciliarAsync(cliente, cuerpo)).Estado.Should().Be(403, rol);
            (await ConciliarAsync(cliente, cuerpo, Guid.NewGuid())).Estado.Should().Be(403, rol);
        }

        using (var sinEmpresa = Cliente(Uno, conCabecera: false))
        {
            Rechazo(await LeerAsync(sinEmpresa), 400, "tenant_requerido", "GET");
            Rechazo(await ConciliarAsync(sinEmpresa, cuerpo), 400, "tenant_requerido", "POST");
        }

        using (var sinActor = Cliente(null))
            Rechazo(await ConciliarAsync(sinActor, cuerpo), 401, "actor_requerido", "sin saber quién, no se guarda");

        using (var superAdmin = Cliente(Uno))
        {
            (await ConciliarAsync(superAdmin, new { quoteId = "no-es-uuid", invoiceAmountCop = 1 })).Estado.Should().Be(400);
            superAdmin.DefaultRequestHeaders.Remove("X-Tenant-Id");
            superAdmin.DefaultRequestHeaders.Add("X-Tenant-Id", "no-es-uuid");
            (await LeerAsync(superAdmin)).Estado.Should().Be(400);
        }

        (await FilasAsync()).Should().Be(0);
    }

    [PostgresFact]
    public async Task SG11_NadaDeOtraEmpresaNiDeOtroTramite()
    {
        var cotizacion = await PrepararAsync();
        var otroTramite = HierarchyScenario.DeliveredProcedureOf(Empresa);
        var deOtraEmpresa = HierarchyScenario.DraftProcedureOf(HierarchyScenario.S);
        var cotizacionOtroTramite = await CotizarAsync(Empresa, otroTramite);
        var cotizacionOtraEmpresa = await CotizarAsync(HierarchyScenario.S, deOtraEmpresa);
        using var cliente = Cliente(Uno);
        using var enS = Cliente(Uno, cabecera: HierarchyScenario.S);
        var ajena = Vigente((await ConciliarAsync(enS, new { quoteId = cotizacionOtraEmpresa, invoiceAmountCop = 7 }, deOtraEmpresa)).Cuerpo);

        Rechazo(await LeerAsync(enS), 404, "tramite_no_encontrado", "GET con la cabecera de otra empresa");
        Rechazo(await ConciliarAsync(enS, new { quoteId = cotizacion, invoiceAmountCop = 1 }), 404, "tramite_no_encontrado", "POST con la cabecera de otra empresa");
        Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 1 }, Guid.NewGuid()), 404, "tramite_no_encontrado", "no existe");
        foreach (var ajeno in new Guid?[] { cotizacionOtroTramite, cotizacionOtraEmpresa, null })
            Rechazo(await ConciliarAsync(cliente, new { quoteId = ajeno, invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", $"quoteId {ajeno}");
        Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, currentReconciliationId = ajena, invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", "conciliación ajena");

        (await FilasAsync()).Should().Be(0);
        (await EscalarAsync<long>($"SELECT count(*) FROM {Tabla}")).Should().Be(1);
        (await EscalarAsync<bool>($"SELECT is_current AND row_version = 0 FROM {Tabla} WHERE id = '{ajena}'")).Should().BeTrue();

        await EjecutarAsync($"UPDATE tramites.procedure_instances SET deleted_at = now() WHERE id = '{Tramite}'");
        Rechazo(await LeerAsync(cliente), 404, "tramite_no_encontrado", "borrado");
        Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 1 }), 404, "tramite_no_encontrado", "borrado");
    }

    // ── SG-12 ───────────────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task SG12_DosALaVez_UnaVigenteYUnConflicto()
    {
        var cotizacion = await PrepararAsync();
        using var uno = Cliente(Uno);
        using var dos = Cliente(Dos);
        await LeerAsync(uno);
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var tx = await BloquearTramiteAsync(conn);

        var primera = ConciliarAsync(uno, new { quoteId = cotizacion, invoiceAmountCop = 350_000 });
        var segunda = ConciliarAsync(dos, new { quoteId = cotizacion, invoiceAmountCop = 350_000 });
        await EsperarBloqueadasAsync(2, EsperaTramite);
        await tx.CommitAsync(Ct);

        var respuestas = new[] { await primera, await segunda };
        respuestas.Should().ContainSingle(r => r.Estado == 201);
        Rechazo(respuestas.Single(r => r.Estado != 201), 409, "conflicto_concurrencia", "la segunda");
        (await FilasAsync()).Should().Be(1);
        var vigente = Vigente((await LeerAsync(uno)).Cuerpo);
        Rechazo(await ConciliarAsync(uno, new { quoteId = cotizacion, invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", "no vio la vigente");
        Rechazo(await ConciliarAsync(uno, new { quoteId = cotizacion, currentReconciliationId = Guid.NewGuid(), invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", "vio otra");
        (await ConciliarAsync(uno, new { quoteId = cotizacion, currentReconciliationId = vigente, invoiceAmountCop = 1 })).Estado.Should().Be(201);
        (await EscalarAsync<long>($"SELECT count(*) FROM {Tabla} WHERE is_current")).Should().Be(1);
    }

    [PostgresFact]
    public async Task SG12_UnBloqueoQueNoCede_EsConflictoEnCincoSegundos()
    {
        var cotizacion = await PrepararAsync();
        using var cliente = Cliente(Uno);
        await LeerAsync(cliente);
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var tx = await BloquearTramiteAsync(conn);
        var reloj = Stopwatch.StartNew();

        Rechazo(await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 1 }), 409, "conflicto_concurrencia", "55P03");

        reloj.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(4)).And.BeLessThan(TimeSpan.FromSeconds(15), "no se reintenta");
        (await FilasAsync()).Should().Be(0);
    }

    [PostgresFact]
    public async Task SG12_ContraLaRevocatoria_EnLosDosOrdenes()
    {
        var cotizacion = await PrepararAsync();
        using var cliente = Cliente(Uno);
        await LeerAsync(cliente); // arranca el host antes de medir bloqueos

        // Primero la conciliación, detenida al insertar por otra fila vigente sin confirmar: la revocatoria espera.
        await using (var conn = await Fixture.OpenConnectionAsync())
        await using (var otra = await InsertarVigenteSinConfirmarAsync(conn, cotizacion))
        {
            var conciliar = ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 350_000 });
            await EsperarBloqueadasAsync(1, EsperaVigente);
            var revocar = CambiarEstadoAsync("revocado");
            await EsperarBloqueadasAsync(1, "UPDATE tramites.procedure_instances SET status");
            await otra.RollbackAsync(Ct);
            (await conciliar).Estado.Should().Be(201);
            await revocar;
        }

        (await FilasAsync()).Should().Be(1);
        var historial = (await LeerAsync(cliente)).Cuerpo!;
        historial["items"]!.AsArray().Should().ContainSingle("en revocado se ve el historial");
        historial["canReconcile"]!.GetValue<bool>().Should().BeFalse();

        // Primero la revocatoria: la conciliación espera y se rechaza.
        await CambiarEstadoAsync("aprobado");
        await using (var conn = await Fixture.OpenConnectionAsync())
        await using (var tx = await conn.BeginTransactionAsync(Ct))
        {
            await using (var cmd = new NpgsqlCommand($"UPDATE tramites.procedure_instances SET status = 'revocado' WHERE id = '{Tramite}'", conn, tx))
                await cmd.ExecuteNonQueryAsync(Ct);
            var conciliar = ConciliarAsync(cliente, new { quoteId = cotizacion, currentReconciliationId = Vigente(historial), invoiceAmountCop = 1 });
            await EsperarBloqueadasAsync(1, EsperaTramite);
            await tx.CommitAsync(Ct);
            Rechazo(await conciliar, 409, "conciliacion_solo_aprobado", "ya estaba revocado");
        }

        (await FilasAsync()).Should().Be(1);
    }

    [PostgresFact]
    public async Task SG12_SiLaBaseEncuentraOtraVigente_EsConflicto_NoUnError()
    {
        var cotizacion = await PrepararAsync();
        using var cliente = Cliente(Uno);
        await LeerAsync(cliente); // arranca el host antes de medir bloqueos
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var otra = await InsertarVigenteSinConfirmarAsync(conn, cotizacion);

        var conciliar = ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 350_000 });
        await EsperarBloqueadasAsync(1, EsperaVigente);
        await otra.CommitAsync(Ct);

        Rechazo(await conciliar, 409, "conflicto_concurrencia", "23505");
        (await FilasAsync()).Should().Be(1);
    }

    [PostgresFact]
    public async Task SG12_SiSePierdeLaRespuestaDelCommit_NoSeDuplica()
    {
        var cotizacion = await PrepararAsync();
        var corte = new CorteTrasConfirmar();
        var opciones = new DbContextOptionsBuilder<FlitDbContext>()
            .UseNpgsql(Fixture.ConnectionString, n => n.EnableRetryOnFailure())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(corte)
            .Options;
        await using var ctx = new FlitDbContext(opciones);
        var factura = new FacturaDelOrganismo(Guid.CreateVersion7(), Empresa, Tramite, cotizacion, null, 350_000, Uno, DateTimeOffset.UtcNow);

        (await GuardarAsync(ctx, factura)).Should().Be(ConciliacionGuardado.Guardada);

        corte.Confirmadas.Should().Be(2, "la transacción se repitió");
        (await FilasAsync()).Should().Be(1);
        (await EscalarAsync<bool>($"SELECT is_current AND row_version = 0 FROM {Tabla} WHERE id = '{factura.Id}'")).Should().BeTrue();
    }

    [PostgresFact]
    public async Task SG12_SiElCommitAnteriorTerminaMientrasElReintentoEspera_NoEsConflicto()
    {
        var cotizacion = await PrepararAsync();
        var factura = new FacturaDelOrganismo(Guid.CreateVersion7(), Empresa, Tramite, cotizacion, null, 350_000, Uno, DateTimeOffset.UtcNow);
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var anterior = await BloquearTramiteAsync(conn);
        await using (var cmd = new NpgsqlCommand(
            $"""
            INSERT INTO {Tabla} (id, tenant_id, procedure_instance_id, quote_id, invoice_amount_cop, quoted_organism_amount_cop, difference_cop, reconciled_by)
            VALUES ('{factura.Id}', '{Empresa}', '{Tramite}', '{cotizacion}', 350000, {Rubro}, 50000, '{Uno}');
            UPDATE tramites.procedure_instances SET status = 'revocado' WHERE id = '{Tramite}';
            """, conn, anterior))
            await cmd.ExecuteNonQueryAsync(Ct);

        await using var ctx = NewRetryingContext();
        var reintento = GuardarAsync(ctx, factura);
        await EsperarBloqueadasAsync(1, EsperaTramite);
        await anterior.CommitAsync(Ct);

        (await reintento).Should().Be(ConciliacionGuardado.Guardada, "es la misma factura, aunque el trámite ya cambió de estado");
        (await FilasAsync()).Should().Be(1);
    }

    [PostgresFact]
    public async Task CR2_SiNoSePuedeLeerElHistorial_NoQuedaGuardada()
    {
        var cotizacion = await PrepararAsync();
        var opciones = new DbContextOptionsBuilder<FlitDbContext>()
            .UseNpgsql(Fixture.ConnectionString, n => n.EnableRetryOnFailure())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new FallaAlLeerElAutor())
            .Options;
        await using var ctx = new FlitDbContext(opciones);
        var repositorio = new ProcedureInstanceQuoteReconciliationRepository(ctx);
        await using var servicios = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IProcedureInstanceQuoteReconciliationRepository>(repositorio)
            .BuildServiceProvider();
        var handler = ActivatorUtilities.CreateInstance<ConciliarCotizacionHandler>(servicios);

        var conciliar = () => handler.HandleAsync(
            Tramite, Empresa, Uno, new ConciliarCotizacionRequest(cotizacion, null, JsonSerializer.SerializeToElement(350_000)), Ct);

        (await conciliar.Should().ThrowAsync<InvalidOperationException>()).WithMessage("falla de prueba");
        (await FilasAsync()).Should().Be(0, "quien recibe el error puede volver a intentarlo");
    }

    // ── §4.1: historial ─────────────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task HU15312_ElHistorialTraeLasCienMasRecientes_YSinAutorConocidoElNombreEsNull()
    {
        var cotizacion = await PrepararAsync();
        await EjecutarAsync(
            $"""
            INSERT INTO {Tabla} (tenant_id, procedure_instance_id, quote_id, invoice_amount_cop, quoted_organism_amount_cop, difference_cop, is_current, reconciled_at, reconciled_by)
            SELECT '{Empresa}', '{Tramite}', '{cotizacion}', n, 0, n, n = 101, timestamptz '2026-01-01' + n * interval '1 minute', '{Guid.NewGuid()}' FROM generate_series(1, 101) n
            """);
        using var cliente = Cliente(Uno);

        var items = (await LeerAsync(cliente)).Cuerpo!["items"]!.AsArray();

        items.Select(i => i!["invoiceAmountCop"]!.GetValue<int>()).Should().Equal(Enumerable.Range(2, 100).Reverse());
        items[0]!["isCurrent"]!.GetValue<bool>().Should().BeTrue();
        items.Should().OnlyContain(i => i!["reconciledByName"] == null);
    }

    [PostgresFact]
    public async Task CR3_SiElNombreEsElCorreo_NoSeMuestra()
    {
        var cotizacion = await PrepararAsync();
        await EjecutarAsync($"UPDATE identity.users SET display_name = upper(email) WHERE id = '{Uno}'");
        using var cliente = Cliente(Uno);

        var guardada = await ConciliarAsync(cliente, new { quoteId = cotizacion, invoiceAmountCop = 350_000 });

        guardada.Estado.Should().Be(201);
        foreach (var historial in new[] { guardada.Cuerpo!, (await LeerAsync(cliente)).Cuerpo! })
            historial["items"]!.AsArray().Should().ContainSingle().Subject!["reconciledByName"].Should().BeNull();
    }

    // ── Apoyo ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Un trámite aprobado con cotización vigente.</summary>
    private async Task<Guid> PrepararAsync()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Core", Fixture.ConnectionString);
        Environment.SetEnvironmentVariable("Database__AutoMigrate", "false");
        Environment.SetEnvironmentVariable("Smtp__Host", string.Empty);
        Environment.SetEnvironmentVariable("FileManager__BaseUrl", "http://127.0.0.1:1/");
        Environment.SetEnvironmentVariable("Kyverum__BaseUrl", "http://127.0.0.1:1/");
        await HierarchyScenario.SeedAsync(Fixture);
        return await CotizarAsync(Empresa, Tramite);
    }

    private async Task<Guid> CotizarAsync(Guid empresa, Guid tramite)
    {
        var cotizacion = Cotizacion(500_000, Rubro, empresa, tramite);
        await EjecutarAsync($"UPDATE tramites.procedure_instances SET status = 'borrador' WHERE id = '{tramite}'");
        await using (var ctx = NewContext())
        {
            (await new ProcedureInstanceQuoteRepository(ctx).SaveAsync(cotizacion, null, _ => true, Ct)).Should().Be(CotizacionGuardado.Guardada);
        }

        await EjecutarAsync($"UPDATE tramites.procedure_instances SET status = 'aprobado' WHERE id = '{tramite}'");
        return cotizacion.Id;
    }

    private static ProcedureInstanceQuote Cotizacion(long total, long organismo, Guid? empresa = null, Guid? tramite = null)
    {
        var nueva = new ProcedureInstanceQuote
        {
            Id = Guid.CreateVersion7(),
            TenantId = empresa ?? Empresa,
            ProcedureInstanceId = tramite ?? Tramite,
            TariffYear = 2099,
            QuotedAt = DateTimeOffset.UtcNow,
            TotalCop = total,
            OrganismAmountCop = organismo,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        nueva.Lines.Add(new ProcedureInstanceQuoteLine
        {
            Id = Guid.CreateVersion7(),
            TenantId = nueva.TenantId,
            QuoteId = nueva.Id,
            Concept = "organism",
            Status = "calculated",
            AmountCop = organismo,
            Label = "Organismo de tránsito",
            SortOrder = 1,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        return nueva;
    }

    private static async Task<ConciliacionGuardado> GuardarAsync(FlitDbContext ctx, FacturaDelOrganismo factura) =>
        (await new ProcedureInstanceQuoteReconciliationRepository(ctx).SaveAsync(factura, Ct)).Resultado;

    private Task CambiarEstadoAsync(string estado) =>
        EjecutarAsync($"UPDATE tramites.procedure_instances SET status = '{estado}' WHERE id = '{Tramite}'");

    private static async Task<NpgsqlTransaction> BloquearTramiteAsync(NpgsqlConnection conn)
    {
        var tx = await conn.BeginTransactionAsync(Ct);
        await using var cmd = new NpgsqlCommand($"SELECT 1 FROM tramites.procedure_instances WHERE id = '{Tramite}' FOR UPDATE", conn, tx);
        await cmd.ExecuteNonQueryAsync(Ct);
        return tx;
    }

    private static async Task<NpgsqlTransaction> InsertarVigenteSinConfirmarAsync(NpgsqlConnection conn, Guid cotizacion)
    {
        var tx = await conn.BeginTransactionAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            $"""
            INSERT INTO {Tabla} (tenant_id, procedure_instance_id, quote_id, invoice_amount_cop, quoted_organism_amount_cop, difference_cop, reconciled_by)
            VALUES ('{Empresa}', '{Tramite}', '{cotizacion}', 5, 0, 5, '{Dos}')
            """, conn, tx);
        await cmd.ExecuteNonQueryAsync(Ct);
        return tx;
    }

    /// <summary>Sin pausas fijas: espera a ver en la base las sesiones detenidas por un bloqueo.</summary>
    private async Task EsperarBloqueadasAsync(int cuantas, string consulta)
    {
        for (var i = 0; i < 750; i++)
        {
            if (await EscalarAsync<long>(
                    $"""
                    SELECT count(*) FROM pg_stat_activity
                     WHERE datname = current_database() AND wait_event_type = 'Lock' AND position('{consulta}' IN query) > 0
                    """) >= cuantas)
                return;
            await Task.Delay(20, Ct);
        }

        Assert.Fail($"No se vieron {cuantas} sesiones detenidas en: {consulta}");
    }

    private HttpClient Cliente(Guid? usuario, string rol = "SuperAdmin", Guid? token = null, Guid? cabecera = null, bool conCabecera = true)
    {
        var cliente = Host.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", usuario?.ToString() ?? "no-es-uuid"), new Claim("role", rol),
                new Claim("tenant_id", (token ?? HierarchyScenario.S).ToString()),
            ]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        }));
        if (conCabecera)
            cliente.DefaultRequestHeaders.Add("X-Tenant-Id", (cabecera ?? Empresa).ToString());
        return cliente;
    }

    private static string Ruta(Guid? tramite) => $"/api/v1/tramites/instances/{tramite ?? Tramite}/quote/reconciliations";

    private static async Task<(int Estado, JsonNode? Cuerpo, HttpResponseMessage Respuesta)> PedirAsync(Task<HttpResponseMessage> peticion)
    {
        var respuesta = await peticion;
        var texto = await respuesta.Content.ReadAsStringAsync(Ct);
        return ((int)respuesta.StatusCode, texto.StartsWith('{') ? JsonNode.Parse(texto) : null, respuesta);
    }

    private static Task<(int Estado, JsonNode? Cuerpo, HttpResponseMessage Respuesta)> LeerAsync(HttpClient cliente, Guid? tramite = null) =>
        PedirAsync(cliente.GetAsync(Ruta(tramite), Ct));

    private static Task<(int Estado, JsonNode? Cuerpo, HttpResponseMessage Respuesta)> ConciliarAsync(HttpClient cliente, object cuerpo, Guid? tramite = null) =>
        PedirAsync(cliente.PostAsJsonAsync(Ruta(tramite), cuerpo, Ct));

    private static async Task<JsonNode> CotizacionAsync(HttpClient cliente) =>
        (await PedirAsync(cliente.GetAsync($"/api/v1/tramites/instances/{Tramite}/quote", Ct))).Cuerpo!;

    private static Guid Vigente(JsonNode? historial) =>
        historial!["items"]!.AsArray().Single(i => i!["isCurrent"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();

    private static void Rechazo((int Estado, JsonNode? Cuerpo, HttpResponseMessage Respuesta) r, int estado, string codigo, string caso)
    {
        r.Estado.Should().Be(estado, "{0}: {1}", caso, r.Cuerpo);
        r.Cuerpo!["error"]!.GetValue<string>().Should().Be(codigo, caso);
        r.Respuesta.Headers.CacheControl!.NoStore.Should().BeTrue(caso);
    }

    private Task<long> FilasAsync() => EscalarAsync<long>($"SELECT count(*) FROM {Tabla} WHERE procedure_instance_id = '{Tramite}'");

    private Task<string> HuellaAsync() => EscalarAsync<string>(
        $"""
        SELECT concat_ws('|',
            (SELECT to_jsonb(i) FROM tramites.procedure_instances i WHERE id = '{Tramite}'),
            (SELECT jsonb_agg(c ORDER BY c.id) FROM tramites.procedure_instance_commercial c WHERE procedure_instance_id = '{Tramite}'),
            (SELECT jsonb_agg(f ORDER BY f.id) FROM tramites.procedure_instance_field_values f WHERE procedure_instance_id = '{Tramite}'),
            (SELECT jsonb_agg(h ORDER BY h.id) FROM tramites.procedure_instance_status_history h WHERE procedure_instance_id = '{Tramite}'),
            (SELECT jsonb_agg(a ORDER BY a.id) FROM tramites.procedure_instance_attachments a WHERE procedure_instance_id = '{Tramite}'),
            (SELECT jsonb_agg(q ORDER BY q.id) FROM tramites.procedure_instance_quotes q WHERE procedure_instance_id = '{Tramite}'),
            (SELECT jsonb_agg(l ORDER BY l.id) FROM tramites.procedure_instance_quote_lines l JOIN tramites.procedure_instance_quotes q ON q.id = l.quote_id
              WHERE q.procedure_instance_id = '{Tramite}'))
        """);

    private async Task EjecutarAsync(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<T> EscalarAsync<T>(string sql)
    {
        await using var conn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Falla la consulta del historial: la única que lee el nombre del autor.</summary>
    private sealed class FallaAlLeerElAutor : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) =>
            command.CommandText.Contains("display_name", StringComparison.Ordinal)
                ? throw new InvalidOperationException("falla de prueba")
                : ValueTask.FromResult(result);
    }

    /// <summary>La base confirma, pero la primera respuesta se pierde como en un corte de red.</summary>
    private sealed class CorteTrasConfirmar : DbTransactionInterceptor
    {
        public int Confirmadas { get; private set; }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            ++Confirmadas == 1 ? throw new TimeoutException("corte de prueba") : Task.CompletedTask;
    }
}
