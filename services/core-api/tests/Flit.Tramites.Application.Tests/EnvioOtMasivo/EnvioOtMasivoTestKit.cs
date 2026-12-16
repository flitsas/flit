using Flit.Tramites.Application.EnvioOtMasivo;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.EnvioOtMasivo;

/// <summary>Dobles y fábricas compartidos por las pruebas de HU #14910.</summary>
internal static class EnvioOtMasivoTestKit
{
    public static readonly Guid TenantA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid TenantB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static ProcedureInstance Tramite(Guid tenant, string radicado = "TRM-1", string status = TramiteEstado.Asignado) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenant,
        ReferenceNumber = radicado,
        Status = status,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    /// <summary>Repo de trámites que sirve cada trámite SOLO con su tenant (como el real: otro tenant ⇒ null).</summary>
    public static IProcedureInstanceRepository Repo(params ProcedureInstance[] tramites)
    {
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
            tramites.FirstOrDefault(t => t.Id == call.ArgAt<Guid>(0) && t.TenantId == call.ArgAt<Guid>(1)));
        repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(call =>
            (IReadOnlyDictionary<Guid, string>)new Dictionary<Guid, string> { [TenantA] = "Compañía A", [TenantB] = "Compañía B" });
        return repo;
    }

    public static IProcedureInstanceOwnerLookup Owners(params ProcedureInstance[] tramites)
    {
        var owners = Substitute.For<IProcedureInstanceOwnerLookup>();
        owners.GetOwnerTenantIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var ids = call.Arg<IReadOnlyCollection<Guid>>();
            return (IReadOnlyDictionary<Guid, Guid>)tramites.Where(t => ids.Contains(t.Id)).ToDictionary(t => t.Id, t => t.TenantId);
        });
        return owners;
    }

    public static ITramiteFirmaGate FirmaGate(params (Guid Id, string[] Partes)[] sinFirma)
    {
        var gate = Substitute.For<ITramiteFirmaGate>();
        gate.PartesSinFirmaAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
            (IReadOnlyList<string>)(sinFirma.FirstOrDefault(s => s.Id == call.ArgAt<Guid>(0)).Partes ?? []));
        return gate;
    }

    public static EnvioOtMasivoLoteParseado Lote(string clave, params ProcedureInstance[] tramites) =>
        new(clave, "entregado", tramites.Length,
            tramites.Select((t, i) => new EnvioOtMasivoLinea(i + 2, t.Id, t.ReferenceNumber)).ToList());

    public static EnvioOtMasivoAlcance Compania(Guid tenant) => new(false, tenant);
    public static EnvioOtMasivoAlcance SuperAdmin(Guid? acotado = null) => new(true, acotado);
}
