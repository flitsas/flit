using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Tramites.Application.Identity.Events;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>HU #15263 — al cambiar el mandatario de una compañía solo se actualizan los trámites sin entregar.</summary>
public sealed class FlitMandatoRefreshTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ProcedureInstance Tramite(Guid company, string status, bool conMandato = true, bool migrado = false)
    {
        var id = Guid.NewGuid();
        return new ProcedureInstance
        {
            Id = id,
            TenantId = company,
            Status = status,
            IsMigrated = migrado,
            ReferenceNumber = id.ToString("N")[..12],
            Attachments = conMandato
                ? [new ProcedureInstanceAttachment
                {
                    Id = Guid.NewGuid(), TenantId = company, ProcedureInstanceId = id, Tipo = "mandato",
                    Filename = "mandato.pdf", Mimetype = "application/pdf", Sha256 = "x", StoragePath = "x",
                    Source = "system",
                }]
                : [],
        };
    }

    [Fact]
    public async Task Solo_regenera_los_que_tienen_mandato_y_no_se_han_entregado()
    {
        var company = Guid.NewGuid();
        var sinEntregar = new[]
        {
            Tramite(company, TramiteEstado.Borrador), Tramite(company, TramiteEstado.Preparado),
            Tramite(company, TramiteEstado.Preasignacion), Tramite(company, TramiteEstado.Asignado),
        };
        ProcedureInstance[] intactos =
        [
            Tramite(company, TramiteEstado.Entregado), Tramite(company, TramiteEstado.Aprobado),
            Tramite(company, TramiteEstado.Rechazado), Tramite(company, TramiteEstado.Anulado),
            Tramite(company, TramiteEstado.Borrador, conMandato: false),
            Tramite(company, TramiteEstado.Borrador, migrado: true),
            Tramite(Guid.NewGuid(), TramiteEstado.Borrador),
        ];
        var regenerador = Substitute.For<IMandatoRegenerador>();
        regenerador.RegenerarMandatoAsync(Arg.Any<Guid>(), company, Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(((MandatoRegenerado?)null, (string?)null));
        var database = $"flit-mandato-refresh-{Guid.NewGuid()}";
        await using var provider = new ServiceCollection()
            .AddDbContext<FlitDbContext>(o => o.UseInMemoryDatabase(database))
            .AddSingleton(regenerador)
            .BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
            db.ProcedureInstances.AddRange([.. sinEntregar, .. intactos]);
            await db.SaveChangesAsync(Ct);
        }

        var processor = new FlitMandatoRefreshProcessor(
            new FlitMandatoRefreshQueue(), provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<FlitMandatoRefreshProcessor>.Instance);
        await processor.ProcessAsync(new(company, null), Ct);

        regenerador.ReceivedCalls().Select(c => (Guid)c.GetArguments()[0]!)
            .Should().BeEquivalentTo(sinEntregar.Select(p => p.Id));
    }

    [Theory]
    [InlineData("aprobado", "mandatario", true)]
    [InlineData("rechazado", "mandatario", false)]
    [InlineData("aprobado", "comprador", false)]
    public async Task Al_aprobarse_la_identidad_del_mandatario_de_FLIT_pide_actualizar_sus_companias(
        string estado, string parte, bool actualiza)
    {
        var company = Guid.NewGuid();
        var signer = Guid.NewGuid();
        var validation = Guid.NewGuid();
        await using var db = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"flit-mandato-aprobado-{Guid.NewGuid()}").Options);
        db.ProcedureInstanceBiometricValidations.Add(new ProcedureInstanceBiometricValidation
        {
            Id = validation, TenantId = Guid.NewGuid(), MandateSignerId = signer, PartyRole = "mandatario",
            Name = "Ana", DocumentType = "CC", DocumentNumber = "1", Email = "a@b.test",
            RegisteredEmail = "a@b.test", Status = estado, TokenHash = "x",
        });
        db.FlitMandataryAssignments.Add(new FlitMandataryAssignment
        {
            Id = Guid.NewGuid(), MandateSignerId = signer, CompanyTenantId = company, IsActive = true,
            AssignedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
        var refresh = Substitute.For<IFlitMandatoRefresh>();

        await IdentityValidationOutboxProcessor.RefreshFlitMandatesAsync(
            db,
            refresh,
            new IdentityValidationCompleted
            {
                TenantId = Guid.NewGuid(), ValidationId = validation, Provider = "kyverum", Parte = parte,
                Estado = estado,
            },
            Ct);

        refresh.Received(actualiza ? 1 : 0).Request(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == company), null);
    }
}
