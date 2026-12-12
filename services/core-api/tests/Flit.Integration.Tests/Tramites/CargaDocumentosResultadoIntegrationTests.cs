using System.Text.Json;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Platform.Sdk.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Resultado;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #15006 (Feature #15000, épica #14676) — resultado del lote contra PostgreSQL real con TODAS las migraciones: lee lo que el
/// worker dejó en <c>confirm_status</c> / <c>confirm_reason_code</c> sin descifrar nada, es del dueño, se puede consultar de nuevo y
/// responde <c>lote_expirado</c> tras la purga. La foto de faltantes y la visibilidad son dobles (tienen sus propias suites).
/// </summary>
public sealed class CargaDocumentosResultadoIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Compania = new("b2010000-0000-7000-8000-000000015006");
    private static readonly Guid Dueno = new("0199c200-0000-7000-8000-000000015006");
    private static readonly Guid Otro = new("0199c200-0000-7000-8000-000000025006");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Foto(CargaDocumentosContextoLote contexto) : ICargaDocumentosContextoProveedor
    {
        public Task<CargaDocumentosContextoLote> CargarAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) => Task.FromResult(contexto);
    }

    private sealed class Visibilidad(params Guid[] visibles) : ICargaDocumentosVisibilidad
    {
        public Task<IReadOnlyList<ProcedureInstanceRef>> ResolverVisiblesAsync(
            CargaDocumentosPrincipal principal, IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProcedureInstanceRef>>(ids.Where(visibles.Contains).Select(i => new ProcedureInstanceRef(i, Compania, "X", null)).ToList());
    }

    private sealed record Mundo(ProcedureInstance T1, ProcedureInstance T2);

    private async Task<Mundo> SembrarAsync()
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(Compania, "IT-CIA-15006", false, null));
        await ctx.SaveChangesAsync(Ct);
        ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
        {
            Id = Dueno, Email = "res@it.test", DisplayName = "res", Status = "active", HomeTenantId = Compania, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        ProcedureInstance Nuevo(string placa) => new()
        {
            Id = Guid.NewGuid(), TenantId = Compania, ProcedureTypeId = tipo.Id, CreatedByUserId = Dueno, CreatedAt = DateTimeOffset.UtcNow,
            Plate = placa, Status = "borrador",
        };
        var (t1, t2) = (Nuevo("RRR111"), Nuevo("RRR222"));
        ctx.ProcedureInstances.AddRange(t1, t2);
        await ctx.SaveChangesAsync(Ct);
        return new Mundo(t1, t2);
    }

    private static NuevoArchivoLote Archivo(string nombre, Guid destino) =>
        new(Guid.CreateVersion7(), destino, nombre, null, "application/pdf", 10, new string('a', 64), "tmp/" + Guid.NewGuid().ToString("N"));

    /// <summary>Lote terminado: soat adjuntado, rtm desmarcado, tarjeta con fallo de almacenamiento y un archivo sin trámite.</summary>
    private async Task<(Guid Id, NuevoArchivoLote Soat, NuevoArchivoLote Rtm, NuevoArchivoLote Tarjeta)> LoteTerminadoAsync(Mundo m)
    {
        var id = Guid.CreateVersion7();
        var (soat, rtm, tarjeta) = (Archivo("soat.pdf", m.T1.Id), Archivo("rtm.pdf", m.T1.Id), Archivo("tarjeta.pdf", m.T2.Id));
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(
                new NuevoLoteCarga(id, Compania, Dueno, "Gestor", "tramites", "usuario", Dueno, "manual", null, null, "zip", true, [1, 2, 3],
                    new[] { m.T1, m.T2 }.Select(t => new NuevoTramiteLote(t.Id, t.ReferenceNumber, t.Plate, "traspaso", t.Vin, null)).ToList(), DateTimeOffset.UtcNow), Ct);
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).AgregarArchivosAsync(
                id, Compania, Dueno, [soat, rtm, tarjeta], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct);
        await using (var ctx = NewContext())
        {
            var ahora = DateTimeOffset.UtcNow;
            async Task Cerrar(NuevoArchivoLote a, string tipo, string estado, string? motivo, Guid? adjunto) =>
                await ctx.CargaDocumentosFiles.Where(f => f.Id == a.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(f => f.AnalysisStatus, "analizado").SetProperty(f => f.ProposedDocTipo, tipo)
                    .SetProperty(f => f.ConfirmStatus, estado).SetProperty(f => f.ConfirmReasonCode, motivo), Ct);
            await Cerrar(soat, "soat", "adjuntado", null, null);
            await Cerrar(rtm, "rtm", "omitido", CargaDocumentosMotivos.DesmarcadoPorUsuario, null);
            await Cerrar(tarjeta, "tarjeta_propiedad", "fallido", CargaDocumentosMotivos.ErrorAlmacenamiento, null);
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.Status, "completado_parcial").SetProperty(b => b.ConfirmedAt, ahora.AddMinutes(-2))
                .SetProperty(b => b.FinishedAt, ahora.AddMinutes(-1)).SetProperty(b => b.ExpiresAt, ahora.AddHours(24))
                .SetProperty(b => b.ConfirmedCount, 1), Ct);
        }

        return (id, soat, rtm, tarjeta);
    }

    private ConsultarResultadoLoteCargaDocumentosHandler Handler(Guid loteId, Mundo m, params Guid[] visibles)
    {
        var faltantes = new[] { new FaltanteDocumentalDto("rtm", "RTM", true, FaltanteOrigen.Checklist, true, null, "rtm.pdf", true) };
        var foto = new CargaDocumentosContextoLote(loteId, new Dictionary<Guid, TramiteContextoLote>
        {
            [m.T1.Id] = new(new ProcedureInstanceRef(m.T1.Id, Compania, m.T1.ReferenceNumber, m.T1.Plate), true, faltantes, [], 0),
            [m.T2.Id] = new(new ProcedureInstanceRef(m.T2.Id, Compania, m.T2.ReferenceNumber, m.T2.Plate), true, [], [], 0),
        });
        var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        return new ConsultarResultadoLoteCargaDocumentosHandler(
            repo, repo, new Foto(foto), new Visibilidad(visibles.Length == 0 ? [m.T1.Id, m.T2.Id] : visibles));
    }

    private static CargaDocumentosPrincipal Principal(Guid? usuario = null) =>
        CargaDocumentosPrincipal.DeUsuario(usuario ?? Dueno, CargaDocumentosPerfil.Gestor, Compania);

    [PostgresFact]
    public async Task El_resultado_lee_lo_que_dejo_la_confirmacion_y_se_puede_consultar_de_nuevo()
    {
        var m = await SembrarAsync();
        var (id, _, _, _) = await LoteTerminadoAsync(m);

        var r = await Handler(id, m).HandleAsync(Principal(), id, Ct);
        var again = await Handler(id, m).HandleAsync(Principal(), id, Ct);

        r.Ok.Should().BeTrue(r.Error?.Codigo);
        var v = r.Valor!;
        v.Resumen.Should().Be(new ResumenResultadoLoteDto(1, 2, 0, 2, 1, 1));
        v.PorArchivo.Single(a => a.Nombre == "rtm.pdf").MotivoCodigo.Should().Be("desmarcado_por_usuario");
        v.PorArchivo.Single(a => a.Nombre == "tarjeta.pdf").MotivoCodigo.Should().Be("error_almacenamiento");
        v.PorTramite.Single(t => t.InstanceId == m.T1.Id).Faltantes.Should().ContainSingle().Which.DocTipo.Should().Be("rtm");
        v.PorTramite.Single(t => t.InstanceId == m.T2.Id).SituacionTexto.Should().Be("Completo");
        again.Valor!.PorArchivo.Select(a => a.ArchivoId).Should().Equal(v.PorArchivo.Select(a => a.ArchivoId));
    }

    [PostgresFact]
    public async Task Un_lote_de_otra_persona_responde_no_encontrado_y_uno_sin_terminar_no_disponible()
    {
        var m = await SembrarAsync();
        var (id, _, _, _) = await LoteTerminadoAsync(m);

        (await Handler(id, m).HandleAsync(Principal(Otro), id, Ct)).Error!.Codigo.Should().Be("lote_no_encontrado");

        await using (var ctx = NewContext())
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "confirmando"), Ct);
        (await Handler(id, m).HandleAsync(Principal(), id, Ct)).Error!.Codigo.Should().Be("resultado_no_disponible");
    }

    [PostgresFact]
    public async Task Un_tramite_que_el_dueno_ya_no_ve_no_aparece()
    {
        var m = await SembrarAsync();
        var (id, _, _, _) = await LoteTerminadoAsync(m);

        var v = (await Handler(id, m, m.T1.Id).HandleAsync(Principal(), id, Ct)).Valor!;

        v.PorTramite.Select(t => t.InstanceId).Should().Equal(m.T1.Id);
        v.PorArchivo.Select(a => a.Nombre).Should().BeEquivalentTo("soat.pdf", "rtm.pdf");
    }

    [PostgresFact]
    public async Task Tras_la_purga_responde_lote_expirado_sin_servir_nada()
    {
        var m = await SembrarAsync();
        var (id, _, _, _) = await LoteTerminadoAsync(m);
        await using (var ctx = NewContext())
            await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).PurgarAsync(id, Compania, new PoliticaPurgaCarga(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(-1)), Ct))
                .Purgado.Should().BeTrue();

        var r = await Handler(id, m).HandleAsync(Principal(), id, Ct);

        r.Error!.Codigo.Should().Be("lote_expirado");
        r.Valor.Should().BeNull();
    }

    private ServiceProvider ConBus()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => NewContext());
        services.AddTramitesBus(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Tramites:Bus:Habilitado"] = "true",
            ["Platform:Messaging:Producer"] = "tramites",
            ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:5672/",
        }).Build(), "inprocess");
        return services.BuildServiceProvider();
    }

    private async Task PonerConfirmandoAsync(Guid id)
    {
        await using var ctx = NewContext();
        await ctx.CargaDocumentosBatches.Where(b => b.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(b => b.Status, "confirmando").SetProperty(b => b.FinishedAt, (DateTimeOffset?)null)
            .SetProperty(b => b.ExpiresAt, (DateTimeOffset?)null).SetProperty(b => b.ResultNotifiedAt, (DateTimeOffset?)null), Ct);
    }

    [PostgresFact]
    public async Task Al_cerrar_el_lote_emite_UN_evento_lote_terminado_en_la_misma_transaccion_y_marca_result_notified_at()
    {
        var m = await SembrarAsync();
        var (id, _, _, _) = await LoteTerminadoAsync(m);
        await PonerConfirmandoAsync(id);
        await using var provider = ConBus();

        for (var vez = 0; vez < 2; vez++)
        {
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
            var repo = new CargaDocumentosLoteRepository(db, null, scope.ServiceProvider.GetRequiredService<IPlatformOutbox>());
            var cerrados = await repo.CerrarLotesConfirmadosAsync(10, 24, DateTimeOffset.UtcNow, Ct);
            cerrados.Count.Should().Be(vez == 0 ? 1 : 0, "un cierre repetido no vuelve a tocar el lote");
        }

        await using var ctx = NewContext();
        var mensajes = await ctx.Set<OutboxMessage>().AsNoTracking().ToListAsync(Ct);
        mensajes.Should().ContainSingle("un solo evento aunque el cierre se repita");
        mensajes[0].RoutingKey.Should().Be("tramites.carga_documentos.lote_terminado");
        var sobre = EventEnvelope.FromJson(System.Text.Encoding.UTF8.GetBytes(mensajes[0].Payload));
        sobre.TenantId.Should().Be(Compania);
        sobre.Data.GetProperty("loteId").GetGuid().Should().Be(id);
        sobre.Data.GetProperty("principalKey").GetGuid().Should().Be(Dueno);
        sobre.Data.GetProperty("estado").GetString().Should().Be("completado_parcial");
        sobre.Data.GetProperty("adjuntados").GetInt32().Should().Be(1);
        sobre.Data.GetProperty("noCargados").GetInt32().Should().Be(2);
        mensajes[0].Payload.Should().NotContain("soat.pdf").And.NotContain("RRR111");
        var lote = await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct);
        lote.Status.Should().Be("completado_parcial");
        lote.ResultNotifiedAt.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task Sin_bus_el_cierre_no_emite_nada_y_deja_result_notified_at_vacio()
    {
        var m = await SembrarAsync();
        var (id, _, _, _) = await LoteTerminadoAsync(m);
        await PonerConfirmandoAsync(id);

        await using (var db = NewContext())
            (await new CargaDocumentosLoteRepository(db).CerrarLotesConfirmadosAsync(10, 24, DateTimeOffset.UtcNow, Ct)).Should().HaveCount(1);

        await using var ctx = NewContext();
        (await ctx.Set<OutboxMessage>().CountAsync(Ct)).Should().Be(0);
        (await ctx.CargaDocumentosBatches.AsNoTracking().SingleAsync(b => b.Id == id, Ct)).ResultNotifiedAt.Should().BeNull();
    }
}
