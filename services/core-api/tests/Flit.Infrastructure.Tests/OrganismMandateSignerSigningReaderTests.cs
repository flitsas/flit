using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.OtRules;
using Flit.Infrastructure.Persistence;
using Flit.Tramites.Domain.Integration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Flit.Infrastructure.Tests;

/// <summary>
/// HU #15270 — por qué firma otro en vez del mandatario del organismo.
/// Uso de ejemplo: <c>await reader.ReadAsync(companyId, [organismSigner])</c>.
/// </summary>
public sealed class OrganismMandateSignerSigningReaderTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Office = Guid.NewGuid();

    private readonly IMandateSignerDirectory _directory = Substitute.For<IMandateSignerDirectory>();
    private readonly IMandateRequirementPolicy _policy = Substitute.For<IMandateRequirementPolicy>();
    private readonly ISignatureVaultPolicy _vault = Substitute.For<ISignatureVaultPolicy>();

    private readonly MandateSignerCandidate _organism = Signer("Olga Organismo") with { DelOrganismo = true };
    private readonly MandateSignerCandidate _default = Signer("Dario Default");

    private static MandateSignerCandidate Signer(string nombre) =>
        new(Guid.NewGuid(), nombre, "123", null, true, Origen: MandateSignerOrigins.Organismo,
            SignerModel: MandateSignerOrigins.ModeloNatural, SignatureMethod: MandateSignerOrigins.FormaBiometria);

    private async Task<IReadOnlyDictionary<(Guid SignerId, Guid TransitOfficeId), OrganismSigningNotice>> Read(
        MandateSignerCandidate organism, MandateSignerCandidate? flit = null, string mode = "signer")
    {
        _policy.ResolveByOfficeIdAsync(Office, Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new MandateOtConfig(Office, "generico", false, null, null,
                OtDefaultMandateSignerId: _default.Id, AssignmentMode: mode));
        _directory.GetCandidatesAsync(Office, Company, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([organism]);
        _directory.GetByIdAsync(_default.Id, Arg.Any<CancellationToken>()).Returns(_default);
        _directory.GetFlitAssignedAsync(Company, Arg.Any<CancellationToken>()).Returns(flit);

        await using var db = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"flit-organism-signing-{Guid.NewGuid()}")
            .Options);
        var reader = new OrganismMandateSignerSigningReader(db, _policy, _directory, _vault);
        return await reader.ReadAsync(Company, [new(organism.Id, Office, "Sabaneta", organism.Nombre)]);
    }

    [Fact]
    public async Task No_avisa_cuando_firma_el_del_organismo()
    {
        (await Read(_organism)).Should().BeEmpty();
    }

    [Fact]
    public async Task Informa_el_motivo_y_quien_firma_cuando_no_puede_firmar()
    {
        var sinFirma = _organism with
        {
            FirmaValida = false,
            MotivoSinFirma = MandateSignerDiscardReasons.SinValidacionAprobada,
        };

        var notice = (await Read(sinFirma))[(sinFirma.Id, Office)];

        notice.Reason.Should().Be(MandateSignerDiscardReasons.SinValidacionAprobada);
        notice.SignerName.Should().Be("Dario Default");
        notice.IsFlit.Should().BeFalse();
    }

    [Fact]
    public async Task Indica_que_firma_el_Mandatario_de_FLIT()
    {
        var flit = Signer("Ana FLIT") with { EsFlit = true };

        var notice = (await Read(_organism, flit))[(_organism.Id, Office)];

        notice.IsFlit.Should().BeTrue();
        notice.SignerName.Should().Be("Ana FLIT");
        notice.Reason.Should().BeNull();
    }
}
