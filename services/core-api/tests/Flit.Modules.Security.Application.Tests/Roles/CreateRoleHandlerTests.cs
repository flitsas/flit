using Flit.Modules.Security.Application.Roles;
using Flit.Modules.Security.Domain.Roles;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Modules.Security.Application.Tests.Roles;

public sealed class CreateRoleHandlerTests
{
    private readonly IRoleRepository _repo = Substitute.For<IRoleRepository>();
    private readonly CreateRoleHandler _handler;

    private const string TargetEntityType = "COMPANY";
    private static readonly Guid RoleId = Guid.NewGuid();

    private const string Code = "ADMIN";
    private const string Name = "Administrador";

    public CreateRoleHandlerTests()
    {
        _handler = new CreateRoleHandler(_repo);
        _repo.CreateAsync(Arg.Any<CreateRoleData>(), Arg.Any<CancellationToken>())
            .Returns(RoleId);
    }

    // AC1 — datos válidos, code único en el targetEntityType → crea rol y retorna Guid
    [Fact]
    public async Task HandleAsync_ValidData_CreatesRole()
    {
        _repo.CodeExistsAsync(TargetEntityType, Code, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _handler.HandleAsync(
            new CreateRoleCommand(TargetEntityType, Code, Name, null),
            CancellationToken.None);

        result.Should().Be(RoleId);
        await _repo.Received(1).CreateAsync(
            Arg.Is<CreateRoleData>(d =>
                d.TargetEntityType == TargetEntityType &&
                d.Code == Code &&
                d.Name == Name &&
                d.Description == null),
            Arg.Any<CancellationToken>());
    }

    // AC6 — code duplicado en el mismo targetEntityType → RoleCodeDuplicateException, sin llamar a CreateAsync
    [Fact]
    public async Task HandleAsync_DuplicateCode_ThrowsRoleCodeDuplicate()
    {
        _repo.CodeExistsAsync(TargetEntityType, Code, Arg.Any<CancellationToken>()).Returns(true);

        await _handler
            .Invoking(h => h.HandleAsync(
                new CreateRoleCommand(TargetEntityType, Code, Name, null),
                CancellationToken.None))
            .Should().ThrowAsync<RoleCodeDuplicateException>();

        await _repo.DidNotReceiveWithAnyArgs().CreateAsync(
            Arg.Any<CreateRoleData>(),
            Arg.Any<CancellationToken>());
    }

    // HU #10505 — mismo code en un targetEntityType distinto → no es duplicado, crea el rol
    [Fact]
    public async Task HandleAsync_SameCode_DifferentTargetEntityType_CreatesRole()
    {
        const string otherTargetEntityType = "TRANSIT_OFFICE";
        _repo.CodeExistsAsync(TargetEntityType, Code, Arg.Any<CancellationToken>()).Returns(true);
        _repo.CodeExistsAsync(otherTargetEntityType, Code, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _handler.HandleAsync(
            new CreateRoleCommand(otherTargetEntityType, Code, Name, null),
            CancellationToken.None);

        result.Should().Be(RoleId);
        await _repo.Received(1).CreateAsync(
            Arg.Is<CreateRoleData>(d => d.TargetEntityType == otherTargetEntityType && d.Code == Code),
            Arg.Any<CancellationToken>());
    }

    // Fix post-review #10504 — TargetEntityType fuera de {COMPANY, TRANSIT_OFFICE} debe rechazarse
    // con una excepción de dominio (400 limpio en el endpoint) en vez de dejar que el CHECK
    // constraint de Postgres burbujee como 500. No debe ni siquiera consultar CodeExistsAsync.
    [Theory]
    [InlineData("INVALID")]
    [InlineData("company")]
    [InlineData("")]
    public async Task HandleAsync_InvalidTargetEntityType_ThrowsInvalidTargetEntityType(string invalidTargetEntityType)
    {
        await _handler
            .Invoking(h => h.HandleAsync(
                new CreateRoleCommand(invalidTargetEntityType, Code, Name, null),
                CancellationToken.None))
            .Should().ThrowAsync<InvalidTargetEntityTypeException>();

        await _repo.DidNotReceiveWithAnyArgs().CodeExistsAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().CreateAsync(
            Arg.Any<CreateRoleData>(), Arg.Any<CancellationToken>());
    }

    // HU #12964 — el producto del rol tiene que existir en el contrato v1 §1
    [Fact]
    public async Task HandleAsync_UnknownProduct_ThrowsInvalidRoleProduct()
    {
        await _handler
            .Invoking(h => h.HandleAsync(new CreateRoleCommand(TargetEntityType, Code, Name, null, "resoluciones"), CancellationToken.None))
            .Should().ThrowAsync<InvalidRoleProductException>();

        await _repo.DidNotReceiveWithAnyArgs().CreateAsync(Arg.Any<CreateRoleData>(), Arg.Any<CancellationToken>());
    }

    // HU #13653 — sin code, se genera a partir del nombre en el ámbito global del tipo de entidad
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task HandleAsync_SinCodigo_GeneraElCodigoDesdeElNombre(string? code)
    {
        _repo.FindTakenCodesAsync(null, TargetEntityType, "auditor_de_tramites", Arg.Any<CancellationToken>()).Returns([]);

        var result = await _handler.HandleAsync(
            new CreateRoleCommand(TargetEntityType, code, "Auditor de Trámites", null), CancellationToken.None);

        result.Should().Be(RoleId);
        await _repo.Received(1).CreateAsync(
            Arg.Is<CreateRoleData>(d => d.Code == "auditor_de_tramites" && d.TenantId == null && d.Name == "Auditor de Trámites"),
            Arg.Any<CancellationToken>());
        await _repo.DidNotReceiveWithAnyArgs().CodeExistsAsync(default!, default!, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_SinCodigo_ConCodigoTomado_AgregaSufijo()
    {
        _repo.FindTakenCodesAsync(null, TargetEntityType, "administrador", Arg.Any<CancellationToken>())
            .Returns(["administrador"]);

        await _handler.HandleAsync(new CreateRoleCommand(TargetEntityType, null, Name, null), CancellationToken.None);

        await _repo.Received(1).CreateAsync(Arg.Is<CreateRoleData>(d => d.Code == "administrador_2"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_SinCodigo_SiLaCarreraPersiste_SeRindeConDuplicado()
    {
        _repo.FindTakenCodesAsync(null, TargetEntityType, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);
        _repo.CreateAsync(Arg.Any<CreateRoleData>(), Arg.Any<CancellationToken>())
            .Returns<Guid>(_ => throw new RoleCodeDuplicateException());

        var act = () => _handler.HandleAsync(new CreateRoleCommand(TargetEntityType, null, Name, null), CancellationToken.None);

        await act.Should().ThrowAsync<RoleCodeDuplicateException>();
        await _repo.ReceivedWithAnyArgs(5).CreateAsync(default!, Arg.Any<CancellationToken>());
    }

    // HU #12964 — sin producto, el rol nuevo es de Trámites
    [Fact]
    public async Task HandleAsync_WithoutProduct_CreatesTramitesRole()
    {
        _repo.CodeExistsAsync(TargetEntityType, Code, Arg.Any<CancellationToken>()).Returns(false);

        await _handler.HandleAsync(new CreateRoleCommand(TargetEntityType, Code, Name, null), CancellationToken.None);

        await _repo.Received(1).CreateAsync(Arg.Is<CreateRoleData>(d => d.ProductCode == "tramites"), Arg.Any<CancellationToken>());
    }
}
