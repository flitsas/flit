using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>HU #15264 (ADR-0106) — nivel 0: el Mandatario de FLIT asignado a la compañía.</summary>
public sealed class MandatarioFlitPrelacionTests
{
    private static readonly Guid Office = Guid.NewGuid();

    private readonly IMandateSignerDirectory _directory = Substitute.For<IMandateSignerDirectory>();
    private readonly IMandateRequirementPolicy _policy = Substitute.For<IMandateRequirementPolicy>();
    private readonly IPersonalizedDocumentResolver _personalized = Substitute.For<IPersonalizedDocumentResolver>();

    private readonly MandateSignerCandidate _propio = Signer("Pedro Propio", MandateSignerOrigins.Compania);
    private readonly MandateSignerCandidate _flit =
        Signer("Ana Alba", MandateSignerOrigins.Organismo) with { EsFlit = true };

    public MandatarioFlitPrelacionTests()
    {
        _personalized.ResolveAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(PersonalizedDocumentResolution.Empty);
        Mode("signer");
        _directory.GetCandidatesAsync(Office, Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([_propio]);
        _directory.GetByIdAsync(_flit.Id, Arg.Any<CancellationToken>()).Returns(_flit);
        Assigned(_flit);
    }

    private static MandateSignerCandidate Signer(string nombre, string origen) =>
        new(Guid.NewGuid(), nombre, "123", null, true, Origen: origen,
            SignerModel: MandateSignerOrigins.ModeloNatural, SignatureMethod: MandateSignerOrigins.FormaBiometria);

    private void Mode(string mode) =>
        _policy.ResolveByOfficeIdAsync(Office, Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new MandateOtConfig(Office, "generico", false, null, null, AssignmentMode: mode));

    private void Assigned(MandateSignerCandidate? flit) =>
        _directory.GetFlitAssignedAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(flit);

    private Task<MandateSignerEvaluacion> Evaluate(
        string status, Guid? saved, bool subsanacion = false, Guid? eleccion = null)
    {
        var instance = new ProcedureInstance
        {
            ProcedureType = ProcedureTypeFixture.Matricula,
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Status = status,
            SubsanacionActiva = subsanacion,
            MandateSignerId = saved,
        };
        instance.FieldValues.Add(new ProcedureInstanceFieldValue
        {
            FieldKey = "transit_office_id",
            ValueText = Office.ToString(),
        });
        return new MandateSignerEvaluator(_directory, _policy, null, _personalized)
            .EvaluateAsync(instance, eleccion, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(TramiteEstado.Borrador, false)]
    [InlineData(TramiteEstado.Rechazado, true)]
    public async Task BorradorYSubsanacion_FirmaFlit_AunqueHayaOtroGuardado(string status, bool subsanacion)
    {
        var r = await Evaluate(status, _propio.Id, subsanacion);

        r.Signer!.Id.Should().Be(_flit.Id);
        r.Nivel.Should().Be(MandateSignerLevel.MandatarioFlit);
        r.Candidatos.Should().ContainSingle();
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Aprobado)]
    public async Task RadicadosYFinales_ConservanSuFirmante_DeAntesDeAsignar(string status)
    {
        (await Evaluate(status, _propio.Id)).Signer!.Id.Should().Be(_propio.Id);
    }

    [Theory]
    [InlineData(TramiteEstado.Entregado)]
    [InlineData(TramiteEstado.Aprobado)]
    public async Task RadicadosYFinales_FirmadosPorFlit_LoConservanAlQuitarLaAsignacion(string status)
    {
        Assigned(null);

        var r = await Evaluate(status, _flit.Id);

        r.Signer!.Id.Should().Be(_flit.Id);
        r.Nivel.Should().Be(MandateSignerLevel.MandatarioFlit);
    }

    [Fact]
    public async Task SinValidacionVigente_SigueElAnterior_SinContarComoDescarte()
    {
        Assigned(_flit with { IdentityVigente = false, FirmaValida = false });

        var r = await Evaluate(TramiteEstado.Borrador, null);

        r.Signer!.Id.Should().Be(_propio.Id);
        r.Nivel.Should().Be(MandateSignerLevel.PropioDeCompania);
        r.Descartados.Should().BeEmpty();
    }

    [Theory]
    [InlineData("institutional")]
    [InlineData("open")]
    public async Task MandatoSinFirmantePersona_NoSeReemplaza(string mode)
    {
        Mode(mode);

        (await Evaluate(TramiteEstado.Borrador, null)).Estado.Should().Be(MandateSignerEstado.NoAplica);
    }

    [Fact]
    public async Task AlAprobar_ElegirAOtro_ExigeVolverAElegirAFlit()
    {
        var r = await Evaluate(TramiteEstado.Entregado, _flit.Id, eleccion: _propio.Id);

        r.Estado.Should().Be(MandateSignerEstado.PendienteEleccionOt);
        r.Candidatos.Should().ContainSingle().Which.Id.Should().Be(_flit.Id);
    }
}
