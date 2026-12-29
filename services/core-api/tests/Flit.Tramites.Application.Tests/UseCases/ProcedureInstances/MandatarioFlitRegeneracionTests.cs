using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #15264 — regenerar el mandato de un trámite ya radicado sin entregar toma el Mandatario de FLIT asignado HOY,
/// y deja de tomarlo cuando la compañía se quita.
/// </summary>
public sealed class MandatarioFlitRegeneracionTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Office = Guid.NewGuid();

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IMandateSignerDirectory _directory = Substitute.For<IMandateSignerDirectory>();
    private readonly MandateSignerCandidate _propio = Signer("Pedro Propio", MandateSignerOrigins.Compania);
    private readonly MandateSignerCandidate _flit =
        Signer("Ana Alba", MandateSignerOrigins.Organismo) with { EsFlit = true };

    private static MandateSignerCandidate Signer(string nombre, string origen) =>
        new(Guid.NewGuid(), nombre, "123", null, true, Origen: origen,
            SignerModel: MandateSignerOrigins.ModeloNatural, SignatureMethod: MandateSignerOrigins.FormaBiometria);

    private async Task<Guid?> Regenerar(Guid guardado, MandateSignerCandidate? asignadoHoy)
    {
        var ct = TestContext.Current.CancellationToken;
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.For(TramiteTipologiaCatalog.CodigoMatriculaInicial),
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            ProcedureTypeId = Guid.NewGuid(),
            ReferenceNumber = "TRM-1",
            Status = TramiteEstado.Preasignacion,
            TransitOfficeId = Office,
            MandateSignerId = guardado,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        instance.FieldValues.Add(new ProcedureInstanceFieldValue
        {
            FieldKey = "transit_office_code", ValueText = "11001000", Source = "user",
        });
        _repo.GetByIdWithFurGraphAsync(instance.Id, Tenant, Arg.Any<CancellationToken>()).Returns(instance);
        _directory.GetCandidatesAsync(Office, Tenant, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([_propio]);
        _directory.GetByIdAsync(_flit.Id, Arg.Any<CancellationToken>()).Returns(_flit);
        _directory.GetByIdAsync(_propio.Id, Arg.Any<CancellationToken>()).Returns(_propio);
        _directory.GetFlitAssignedAsync(Tenant, Arg.Any<CancellationToken>()).Returns(asignadoHoy);
        var policy = Substitute.For<IMandateRequirementPolicy>();
        policy.ResolveAsync("11001000", Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new MandateOtConfig(Office, "generico", false, null, null, AssignmentMode: "signer"));
        var generator = Substitute.For<IMandatoGenerator>();
        generator.GenerateMandato(Arg.Any<MandatoData>())
            .Returns(new GeneratedDocument("mandato", "mandato.pdf", "application/pdf", [1]));
        var storage = Substitute.For<IAttachmentStorage>();
        storage.SaveAsync(default, default!, default!, default!, default)
            .ReturnsForAnyArgs(new StoredFile("p", "sha", 1));
        var handler = new GenerarFurHandler(
            _repo,
            new MockFurDocumentGenerator(),
            Substitute.For<IKyverumCertificateClient>(),
            Substitute.For<IRuesCertificateGenerator>(),
            Substitute.For<IRnmcCertificateGenerator>(),
            Substitute.For<IProcedureInstancePrendaRepository>(),
            storage,
            NullLogger<GenerarFurHandler>.Instance,
            mandatoGenerator: generator,
            mandatePolicy: policy,
            mandateDirectory: _directory);

        var (result, error) = await handler.RegenerarMandatoAsync(instance.Id, Tenant, null, ct);

        error.Should().BeNull();
        return result!.FirmanteNuevoId;
    }

    [Fact]
    public async Task EnPreasignacion_AlAsociar_QuedaElDeFlit()
    {
        (await Regenerar(guardado: _propio.Id, asignadoHoy: _flit)).Should().Be(_flit.Id);
    }

    [Fact]
    public async Task EnPreasignacion_AlQuitarLaCompania_VuelveElDeLaCompania()
    {
        (await Regenerar(guardado: _flit.Id, asignadoHoy: null)).Should().Be(_propio.Id);
    }
}
