using System.Reflection;
using System.Text.Json;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.Signatures;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// Bug #15224 — evento de identidad contra PostgreSQL real (base efímera): K-01/A-01/D-01 con el outbox writer real y el índice
/// único real; A-03/D-03/F-03 con el <c>IdentityValidationOutboxProcessor</c> real (consumidores con repositorios simulados).
/// </summary>
[Trait("Bug", "15224")]
public sealed class Bug15224EventoIdentidadTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Company = new("b2000000-0000-7000-8000-000000015224");
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IProcedureInstanceRepository _consumerRepo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IDeferredSignatureMarkRepository _marks = Substitute.For<IDeferredSignatureMarkRepository>();
    private readonly IIdentitySignatureCapture _capture = Substitute.For<IIdentitySignatureCapture>();

    private async Task<Guid> SeedValidacionAsync(string status, int attempts = 0)
    {
        await using (var ctx = NewContext())
        {
            if (!await ctx.Tenants.AnyAsync(t => t.Id == Company, Ct))
            {
                ctx.Tenants.Add(TenantSeed.New(Company, "IT-15224", false, null));
                await ctx.SaveChangesAsync(Ct);
            }
        }

        var id = Guid.NewGuid();
        var person = Guid.NewGuid();
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO tramites.persons (id, tenant_id, document_type, document_number, full_name, email, created_at)
            VALUES (@p, @t, 'CC', @d, 'Persona de prueba', 'p@flit.test', now());
            INSERT INTO tramites.procedure_instance_biometric_validations
              (id, tenant_id, person_id, name, document_type, document_number, email, status, provider, kyverum_verification_id,
               attempts, max_attempts, token_hash, expires_at, created_at, validated_at, valid_until)
            VALUES (@v, @t, @p, 'Persona', 'CC', @d, 'p@flit.test', @s, 'kyverum', @k, @a, 3, @h, now() + interval '1 day', now(),
                    CASE WHEN @s = 'aprobado' THEN now() END, CASE WHEN @s = 'aprobado' THEN now() + interval '30 days' END);
            """, cn);
        cmd.Parameters.AddWithValue("p", person);
        cmd.Parameters.AddWithValue("t", Company);
        cmd.Parameters.AddWithValue("v", id);
        cmd.Parameters.AddWithValue("d", "15224" + Random.Shared.Next(10000, 99999));
        cmd.Parameters.AddWithValue("s", status);
        cmd.Parameters.AddWithValue("k", "kyv_" + id.ToString("N"));
        cmd.Parameters.AddWithValue("a", attempts);
        cmd.Parameters.AddWithValue("h", Guid.NewGuid().ToString("N"));
        await cmd.ExecuteNonQueryAsync(Ct);
        return id;
    }

    /// <summary>Aplica un resultado con el applier y el publisher/outbox writer REALES, en su propia unidad de trabajo.</summary>
    private async Task AplicarAsync(Guid id, bool aprobado, bool revisionManual = false, Action<ProcedureInstanceBiometricValidation>? antes = null)
    {
        await using var ctx = NewContext();
        var v = await ctx.ProcedureInstanceBiometricValidations.IgnoreQueryFilters().SingleAsync(x => x.Id == id, Ct);
        antes?.Invoke(v);
        var publisher = new InProcessIdentityValidationEventDispatcher(ctx, NullLogger<InProcessIdentityValidationEventDispatcher>.Instance);
        (await new IdentityValidationResultApplier(publisher).ApplyAsync(
                v, new IdentityValidationTerminalResult(aprobado, "validation.completed", "{}", aprobado ? 91 : 10),
                DateTimeOffset.UtcNow, revisionManual, Ct))
            .Should().BeTrue("precondición: el resultado se aplica");
        await ctx.SaveChangesAsync(Ct);
    }

    /// <summary>El procesador ya consumió y selló el evento del rechazo.</summary>
    private async Task SellarAsync(Guid validationId)
    {
        await using var ctx = NewContext();
        var filas = await ctx.IdentityValidationOutbox.Where(o => o.ValidationId == validationId).ToListAsync(Ct);
        filas.Should().ContainSingle("precondición: el rechazo dejó su evento completed");
        filas[0].PublishedAt = DateTimeOffset.UtcNow;
        await ctx.SaveChangesAsync(Ct);
    }

    private async Task DebeHaberUnEventoAprobadoPendienteAsync(Guid validationId)
    {
        await using var ctx = NewContext();
        (await ctx.ProcedureInstanceBiometricValidations.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == validationId, Ct))
            .Status.Should().Be(BiometricEstados.Aprobado, "precondición: la fila quedó aprobada");
        var filas = await ctx.IdentityValidationOutbox.AsNoTracking().Where(o => o.ValidationId == validationId).ToListAsync(Ct);
        filas.Should().Contain(
            o => o.PublishedAt == null && JsonDocument.Parse(o.Payload, default).RootElement.GetProperty("estado").GetString() == "aprobado",
            "la aprobación debe encolar su evento para firma/FUR; hay: "
            + string.Join(" | ", filas.Select(f => $"published={f.PublishedAt is not null} {f.Payload}")));
    }

    [PostgresFact]
    public async Task Bug15224_K01_RechazadoYLuegoAprobadoPorRevisionManual_EncolaElEventoAprobado()
    {
        var id = await SeedValidacionAsync(BiometricEstados.EnProceso, attempts: 3);
        await AplicarAsync(id, aprobado: false);
        await SellarAsync(id);

        await AplicarAsync(id, aprobado: true, revisionManual: true, antes: v =>
        {
            v.ActivarFlujoManual(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));
            v.Status = BiometricEstados.PendienteRevisionManual;
            v.ApprovalOrigin = BiometricApprovalOrigins.Manual;
        });

        await DebeHaberUnEventoAprobadoPendienteAsync(id);
    }

    [PostgresFact]
    public async Task Bug15224_K01_RechazadoReabiertoYAprobadoPorKyverum_EncolaElEventoAprobado()
    {
        var id = await SeedValidacionAsync(BiometricEstados.EnProceso, attempts: 3);
        await AplicarAsync(id, aprobado: false);
        await SellarAsync(id);

        await AplicarAsync(id, aprobado: true, antes: v =>
        {
            v.Status = BiometricEstados.EnProceso; // reapertura / reenvío sobre la misma fila
            v.Attempts = 0;
        });

        await DebeHaberUnEventoAprobadoPendienteAsync(id);
    }

    [PostgresFact]
    public async Task Bug15224_A03_SiElTramiteNoSePudoFirmar_ElEventoNoSeSella()
    {
        var validationId = await SeedValidacionAsync(BiometricEstados.Aprobado);
        var outboxId = await EncolarAprobadoAsync(validationId);
        var tramite = new ProcedureInstance
        {
            Id = Guid.NewGuid(), TenantId = Company, ReferenceNumber = "TRM-15224", Status = TramiteEstado.Borrador,
            DraftFinalizedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow,
            Actors = { new ProcedureInstanceActor { ActorType = "comprador", DocumentType = "CC", DocumentNumber = "15224" } },
        };
        Dobles([tramite]);
        _capture.EnsureForValidationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(IdentitySignatureCaptureOutcome.Skipped);
        // La generación del FUR falla (p. ej. storage o base): el consumidor lo anota como omitido y no relanza.
        _consumerRepo.GetByIdWithFurGraphAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<ProcedureInstance?>>(_ => throw new IOException("fallo transitorio"));

        await UnCicloAsync();

        await _consumerRepo.Received().GetByIdWithFurGraphAsync(tramite.Id, Company, Arg.Any<CancellationToken>());
        (await PublishedAtAsync(outboxId)).Should().BeNull("con un trámite sin firmar, el evento no puede darse por procesado");
    }

    [PostgresFact]
    public async Task Bug15224_F03_SiElCertificadoQuedaReintentable_ElEventoNoSeSella()
    {
        var validationId = await SeedValidacionAsync(BiometricEstados.Aprobado);
        var outboxId = await EncolarAprobadoAsync(validationId);
        Dobles([]);
        _capture.EnsureForValidationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(IdentitySignatureCaptureOutcome.Retryable);

        await UnCicloAsync();

        await _capture.Received().EnsureForValidationAsync(validationId, Arg.Any<CancellationToken>());
        (await PublishedAtAsync(outboxId)).Should().BeNull("«Retryable» promete un reintento que solo existe si el evento sigue pendiente");
    }

    private async Task<Guid> EncolarAprobadoAsync(Guid validationId)
    {
        await using var ctx = NewContext();
        var publisher = new InProcessIdentityValidationEventDispatcher(ctx, NullLogger<InProcessIdentityValidationEventDispatcher>.Instance);
        await publisher.PublishAsync(
            new IdentityValidationCompleted
            {
                TenantId = Company, ValidationId = validationId, Provider = BiometricProviders.Kyverum, Estado = BiometricEstados.Aprobado,
            }, Ct);
        await ctx.SaveChangesAsync(Ct);
        return (await ctx.IdentityValidationOutbox.AsNoTracking().SingleAsync(o => o.ValidationId == validationId, Ct)).Id;
    }

    private void Dobles(IReadOnlyList<ProcedureInstance> pendientes)
    {
        _consumerRepo.GetBiometricByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ci =>
            new ProcedureInstanceBiometricValidation
            {
                Id = ci.Arg<Guid>(), TenantId = Company, DocumentType = "CC", DocumentNumber = "15224",
            });
        _consumerRepo.ListPendientesDeFirmaPorSujetoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(pendientes));
        _consumerRepo.ListInstanceIdsConEventoDeValidacionAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>()));
        _marks.ListPendientesByRepresentativeAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DeferredSignatureMark>>([]));
    }

    private async Task UnCicloAsync()
    {
        var storage = Substitute.For<IAttachmentStorage>();
        var services = new ServiceCollection();
        services.AddScoped(_ => Fixture.CreateDbContext());
        services.AddScoped(_ => _capture);
        services.AddScoped(_ => Substitute.For<IIdentityLetterService>());
        services.AddScoped(_ => new IdentityValidationCompletedConsumer(
            _consumerRepo,
            new SolicitarFirmaHandler(_consumerRepo, Substitute.For<ISignatureProvider>()),
            new GenerarFurHandler(
                _consumerRepo, Substitute.For<IFurDocumentGenerator>(), Substitute.For<IKyverumCertificateClient>(),
                Substitute.For<IRuesCertificateGenerator>(), Substitute.For<IRnmcCertificateGenerator>(),
                Substitute.For<IProcedureInstancePrendaRepository>(), storage, NullLogger<GenerarFurHandler>.Instance)));
        services.AddScoped(_ => new DeferredSignatureBatchConsumer(_consumerRepo, _marks, Substitute.For<ITramiteFirmaAplicador>()));
        var processor = new IdentityValidationOutboxProcessor(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<IdentityValidationOutboxProcessor>.Instance);
        var m = typeof(IdentityValidationOutboxProcessor).GetMethod("ProcessNextClaimedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        (await (Task<bool>)m.Invoke(processor, [Ct])!).Should().BeTrue("precondición: se reclamó el evento");
    }

    private async Task<DateTimeOffset?> PublishedAtAsync(Guid outboxId)
    {
        await using var ctx = NewContext();
        return (await ctx.IdentityValidationOutbox.AsNoTracking().SingleAsync(o => o.Id == outboxId, Ct)).PublishedAt;
    }
}
