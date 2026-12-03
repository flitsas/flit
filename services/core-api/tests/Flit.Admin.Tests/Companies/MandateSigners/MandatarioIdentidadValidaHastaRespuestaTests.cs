using Flit.Admin.Application.Companies.MandateSigners.ListCompanyMandateSigners;
using Flit.Admin.Application.Companies.MandateSigners.ListMandateSigners;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Admin.Domain.Companies.TransitOffices;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Companies.MandateSigners;

/// <summary>
/// HU #14788/#14789 — las listas de Mandatarios (organismo y compañía) entregan <c>identityValidUntil</c>: sin él la
/// pantalla no puede mostrar «Válida hasta» ni «Venció el». Defecto hallado al validar en el navegador: el lector lo
/// calculaba, pero la respuesta no lo exponía.
/// Uso de ejemplo: new ListMandateSignersHandler(reader).HandleAsync(query) → respuesta con IdentityValidUntil.
/// </summary>
public sealed class MandatarioIdentidadValidaHastaRespuestaTests
{
    private static readonly Guid Office = Guid.NewGuid();
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly DateTimeOffset FinDelRango = new(2026, 12, 15, 23, 59, 59, TimeSpan.FromHours(-5));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MandateSignerItem Item(string status, DateTimeOffset? hasta) => new()
    {
        Id = Guid.NewGuid(),
        TransitOfficeId = Office,
        FullName = "Ana Restrepo",
        DocumentNumber = "1020304050",
        IntegrityHash = new string('a', 64),
        IsActive = true,
        SignerModel = MandateSignerModels.Natural,
        SignatureMethod = MandateSignatureMethods.Biometria,
        ValidityKind = MandateValidityKinds.Range,
        ValidFrom = new DateOnly(2026, 1, 1),
        ValidTo = new DateOnly(2026, 12, 15),
        IdentityStatus = status,
        IdentityValidUntil = hasta,
        TransitOfficeIds = [Office],
    };

    [Theory]
    [InlineData("valid")]
    [InlineData("identity_expired")]
    public async Task AC1_AC3_LaListaDelOrganismo_EntregaIdentityValidUntil(string status)
    {
        var reader = Substitute.For<IMandateSignerReader>();
        reader.ListByOtAsync(Office, Arg.Any<OtCompanyVisibility>(), Arg.Any<CancellationToken>())
            .Returns([Item(status, FinDelRango)]);

        var respuesta = await new ListMandateSignersHandler(reader).HandleAsync(
            new ListMandateSignersQuery { TransitOfficeId = Office, Visibility = OtCompanyVisibility.DirectOrWithReceivedProcedures }, Ct);

        respuesta.Single().IdentityStatus.Should().Be(status);
        respuesta.Single().IdentityValidUntil.Should().Be(FinDelRango);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("identity_expired")]
    public async Task AC1_AC3_LaListaDeLaCompania_EntregaIdentityValidUntil(string status)
    {
        var reader = Substitute.For<IMandateSignerReader>();
        reader.ListByCompanyAsync(Company, Arg.Any<CancellationToken>()).Returns([Item(status, FinDelRango)]);

        var respuesta = await new ListCompanyMandateSignersHandler(reader).HandleAsync(Company, Ct);

        respuesta.Single().IdentityValidUntil.Should().Be(FinDelRango);
    }

    [Fact]
    public async Task AC2_ConVigenciaFija_IdentityValidUntilVaNulo()
    {
        var reader = Substitute.For<IMandateSignerReader>();
        reader.ListByOtAsync(Office, Arg.Any<OtCompanyVisibility>(), Arg.Any<CancellationToken>())
            .Returns([Item("valid", null)]);

        var respuesta = await new ListMandateSignersHandler(reader).HandleAsync(
            new ListMandateSignersQuery { TransitOfficeId = Office, Visibility = OtCompanyVisibility.DirectOrWithReceivedProcedures }, Ct);

        respuesta.Single().IdentityValidUntil.Should().BeNull();
    }
}
