using Flit.Admin.Application.Auditing;
using Flit.Admin.Application.Plataforma.DrFlit;
using Flit.Infrastructure.DrFlit;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Integration.Tests.DrFlit;

/// <summary>
/// HU #14771 — <c>admin.dr_flit_settings</c> contra PostgreSQL real. El <c>row_version</c> lo incrementa el
/// trigger de la BD, no EF: el servicio debe devolver la versión nueva (si no, el siguiente PUT del panel
/// reenvía la vieja y recibe un 409 falso).
/// </summary>
public sealed class DrFlitPlatformSettingsAdminServiceTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Actor = Guid.Parse("14771000-0000-4000-8000-0000000000b1");

    private DrFlitPlatformSettingsAdminService Servicio() =>
        new(NewContext(), Substitute.For<IAdminAuditWriter>(), Substitute.For<IAuditContextAccessor>());

    [PostgresFact]
    public async Task Update_DevuelveLaVersionNuevaDelTrigger()
    {
        var ct = TestContext.Current.CancellationToken;
        var inicial = await Servicio().GetAsync(ct);

        var (status, view) = await Servicio().UpdateAsync(
            new UpdateDrFlitPlatformSettingsRequest(true, inicial.RowVersion), Actor, ct);

        status.Should().Be(DrFlitPlatformSettingsWriteStatus.Ok);
        view!.UiEnabled.Should().BeTrue();
        view.RowVersion.Should().BeGreaterThan(inicial.RowVersion, "la vista no puede quedarse con la versión anterior");
        (await Servicio().GetAsync(ct)).RowVersion.Should().Be(view.RowVersion);
    }

    [PostgresFact]
    public async Task Update_DosCambiosSeguidosConLaVersionDevuelta_NoDan409()
    {
        var ct = TestContext.Current.CancellationToken;
        var inicial = await Servicio().GetAsync(ct);

        var (s1, v1) = await Servicio().UpdateAsync(
            new UpdateDrFlitPlatformSettingsRequest(true, inicial.RowVersion), Actor, ct);
        var (s2, v2) = await Servicio().UpdateAsync(
            new UpdateDrFlitPlatformSettingsRequest(false, v1!.RowVersion), Actor, ct);

        s1.Should().Be(DrFlitPlatformSettingsWriteStatus.Ok);
        s2.Should().Be(DrFlitPlatformSettingsWriteStatus.Ok);
        v2!.UiEnabled.Should().BeFalse();
    }

    [PostgresFact]
    public async Task Update_ConVersionVieja_409()
    {
        var ct = TestContext.Current.CancellationToken;
        var inicial = await Servicio().GetAsync(ct);
        await Servicio().UpdateAsync(new UpdateDrFlitPlatformSettingsRequest(true, inicial.RowVersion), Actor, ct);

        var (status, _) = await Servicio().UpdateAsync(
            new UpdateDrFlitPlatformSettingsRequest(false, inicial.RowVersion), Actor, ct);

        status.Should().Be(DrFlitPlatformSettingsWriteStatus.Conflict);
    }
}
