using Flit.Infrastructure.Messaging;
using Flit.Infrastructure.Persistence;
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
}
