using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>HU #15269 (ADR-0080) — el organismo crea su mandatario: qué trámites recalculan el firmante.</summary>
public sealed class MandatarioDelOrganismoPrevalecePantallaTests
{
    private static readonly Guid Office = Guid.NewGuid();

    private readonly IMandateSignerDirectory _directory = Substitute.For<IMandateSignerDirectory>();
    private readonly IMandateRequirementPolicy _policy = Substitute.For<IMandateRequirementPolicy>();
    private readonly IPersonalizedDocumentResolver _personalized = Substitute.For<IPersonalizedDocumentResolver>();

    private readonly MandateSignerCandidate _propio = Signer("Pedro Propio", MandateSignerOrigins.Compania);
    private readonly MandateSignerCandidate _delOrganismo =
        Signer("Ana Alba", MandateSignerOrigins.Organismo) with { DelOrganismo = true };

    public MandatarioDelOrganismoPrevalecePantallaTests()
    {
        _personalized.ResolveAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(PersonalizedDocumentResolution.Empty);
        _policy.ResolveByOfficeIdAsync(Office, Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new MandateOtConfig(Office, "generico", false, null, null, AssignmentMode: "signer"));
        _directory.GetCandidatesAsync(Office, Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([_propio, _delOrganismo]);
    }

    private static MandateSignerCandidate Signer(string nombre, string origen) =>
        new(Guid.NewGuid(), nombre, "123", null, true, Origen: origen,
            SignerModel: MandateSignerOrigins.ModeloNatural, SignatureMethod: MandateSignerOrigins.FormaBiometria);

    private Task<MandateSignerEvaluacion> Evaluate(string status, bool subsanacion)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.Matricula,
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Status = status,
            SubsanacionActiva = subsanacion,
            MandateSignerId = _propio.Id,
        };
        instance.FieldValues.Add(new ProcedureInstanceFieldValue
        {
            FieldKey = "transit_office_id",
            ValueText = Office.ToString(),
        });
        return new MandateSignerEvaluator(_directory, _policy, null, _personalized)
            .EvaluateAsync(instance, null, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(TramiteEstado.Borrador, false)]
    [InlineData(TramiteEstado.Rechazado, true)]
    public async Task AC3_BorradorYSubsanacion_RecalculanAlDelOrganismo(string status, bool subsanacion)
    {
        var r = await Evaluate(status, subsanacion);

        r.Signer!.Id.Should().Be(_delOrganismo.Id);
        r.Nivel.Should().Be(MandateSignerLevel.OtParaCompania);
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Aprobado)]
    [InlineData(TramiteEstado.Revocado)]
    public async Task AC3_RadicadosYFinales_ConservanSuFirmante(string status)
    {
        (await Evaluate(status, subsanacion: false)).Signer!.Id.Should().Be(_propio.Id);
    }
}
