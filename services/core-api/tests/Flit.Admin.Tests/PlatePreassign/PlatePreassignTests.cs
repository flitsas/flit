using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Admin.Domain.PlatePreassign;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.PlatePreassign;

/// <summary>
/// Inventario de preasignación de placa (HU #10650, Feature #10587): ciclo de vida de la placa
/// (máquina de estados), reglas del rango y repositorio (creación con explosión + listados).
/// </summary>
public sealed class PlatePreassignTests
{
    // ---------- Ciclo de vida de la placa ----------

    [Theory]
    [InlineData("disponible", "preasignada")]
    [InlineData("disponible", "bloqueada")]
    [InlineData("preasignada", "utilizada")]
    [InlineData("preasignada", "revocada")]
    [InlineData("bloqueada", "disponible")]
    [InlineData("revocada", "disponible")]
    public void PlateStateMachine_TransicionesValidas(string from, string to)
    {
        PlateStateMachine.IsValidTransition(from, to).Should().BeTrue();
    }

    [Theory]
    [InlineData("disponible", "utilizada")]
    [InlineData("utilizada", "disponible")]
    [InlineData("preasignada", "bloqueada")]
    [InlineData("bloqueada", "preasignada")]
    public void PlateStateMachine_TransicionesInvalidas(string from, string to)
    {
        PlateStateMachine.IsValidTransition(from, to).Should().BeFalse();
    }

    [Fact]
    public void PlateStateMachine_UtilizadaEsTerminal()
    {
        PlateStateMachine.TransitionsFrom(PlateState.Utilizada).Should().BeEmpty();
        PlateState.Todos.Should().HaveCount(5);
        PlateState.EsValido("disponible").Should().BeTrue();
        PlateState.EsValido("desconocido").Should().BeFalse();
    }

    // ---------- Reglas del rango ----------

    [Fact]
    public void PlateRangeRules_ValidaPrefijoYRango()
    {
        PlateRangeRules.Validate("ABC", 100, 200).Should().BeNull();
        PlateRangeRules.Validate("AB", 100, 200).Should().NotBeNull();       // prefijo corto
        PlateRangeRules.Validate("ABC", 200, 100).Should().NotBeNull();      // from > to
        PlateRangeRules.Validate("ABC", -1, 200).Should().NotBeNull();       // fuera de rango
        PlateRangeRules.Validate("ABC", 0, 999).Should().BeNull();           // límite exacto (1000)
        PlateRangeRules.Validate("abc", 100, 200).Should().NotBeNull();      // minúsculas
    }

    [Fact]
    public void PlateRangeRules_FormateaYExplota()
    {
        PlateRangeRules.Format("ABC", 7).Should().Be("ABC007");
        var plates = PlateRangeRules.Enumerate("ABC", 100, 102).ToList();
        plates.Should().Equal("ABC100", "ABC101", "ABC102");
    }

    [Theory]
    [InlineData("ABC123")]
    [InlineData("ABC12")]
    [InlineData("ABC12D")]
    [InlineData("R12345")]
    [InlineData("S123456")]
    [InlineData("MC029554")]
    [InlineData("123ABC")] // HU10 — motocarro
    public void PlateRangeRules_IsValidPlate_AceptaFormatosUnificados(string plate)
    {
        PlateRangeRules.IsValidPlate(plate).Should().BeTrue();
    }

    [Theory]
    [InlineData("AB12")]
    [InlineData("ABCD12")]
    [InlineData("12ABC")] // HU10 — 123ABC pasó a ser válido (motocarro)
    [InlineData("ABC1")]
    [InlineData("")]
    [InlineData(null)]
    public void PlateRangeRules_IsValidPlate_RechazaInvalidos(string? plate)
    {
        PlateRangeRules.IsValidPlate(plate).Should().BeFalse();
    }

    [Fact]
    public void PlateRangeRules_ParsePlate_CarroUsaPrefijoYNumero()
    {
        PlateRangeRules.ParsePlate("ABC123").Should().Be(("ABC", 123));
        PlateRangeRules.IsCarPlate("ABC123").Should().BeTrue();
    }

    [Theory]
    [InlineData("ABC12")]
    [InlineData("ABC12D")]
    [InlineData("R12345")]
    [InlineData("S123456")]
    [InlineData("MC029554")]
    public void PlateRangeRules_ParsePlate_NoCarroUsaContenedorNsf(string plate)
    {
        PlateRangeRules.IsCarPlate(plate).Should().BeFalse();
        PlateRangeRules.ParsePlate(plate).Should().Be(
            (PlateRangeRules.NonStandardFormatPrefix, PlateRangeRules.NonStandardFormatNumber));
    }

    // ---------- Repositorio ----------

    [Fact]
    public async Task CreateRange_ExplotaEnPlacasDisponibles()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();

        await using (var act = NewContext(db))
        {
            var repo = new PlateRangeRepository(act);
            var result = await repo.CreateRangeAsync(company, office, "ABC", 100, 109, null, TestContext.Current.CancellationToken);
            result.Success.Should().BeTrue();
            result.PlatesCreated.Should().Be(10);
        }

        await using var verify = NewContext(db);
        var repo2 = new PlateRangeRepository(verify);
        var details = await repo2.ListDetailsAsync(company, office, null, TestContext.Current.CancellationToken);
        details.Should().HaveCount(10);
        details.Should().OnlyContain(d => d.State == PlateState.Disponible);

        var ranges = await repo2.ListRangesAsync(company, null, TestContext.Current.CancellationToken);
        ranges.Should().ContainSingle();
        ranges[0].TotalPlates.Should().Be(10);
        ranges[0].AvailablePlates.Should().Be(10);
    }

    [Fact]
    public async Task CreateRange_RechazaRangoInvalido()
    {
        await using var ctx = NewContext(NewDbName());
        var repo = new PlateRangeRepository(ctx);
        var result = await repo.CreateRangeAsync(Guid.NewGuid(), Guid.NewGuid(), "AB", 100, 200, null, TestContext.Current.CancellationToken);
        result.Success.Should().BeFalse();
        result.Error.Should().NotBeNull();
        result.PlatesCreated.Should().Be(0);
    }

    [Fact]
    public async Task CreateRange_RechazaSolapamientoEnElMismoOT()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();

        await using (var a = NewContext(db))
        {
            var repo = new PlateRangeRepository(a);
            (await repo.CreateRangeAsync(company, office, "ABC", 100, 110, null, TestContext.Current.CancellationToken)).Success.Should().BeTrue();
        }

        await using var b = NewContext(db);
        var repo2 = new PlateRangeRepository(b);
        // Se solapa en ABC105–ABC110 para el mismo OT.
        var overlap = await repo2.CreateRangeAsync(company, office, "ABC", 105, 115, null, TestContext.Current.CancellationToken);
        overlap.Success.Should().BeFalse();
    }

    [Fact]
    public async Task ListDetails_FiltraPorEstado()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();

        await using (var a = NewContext(db))
        {
            var repo = new PlateRangeRepository(a);
            await repo.CreateRangeAsync(company, office, "XYZ", 500, 502, null, TestContext.Current.CancellationToken);
        }

        await using var b = NewContext(db);
        var repo2 = new PlateRangeRepository(b);
        var disponibles = await repo2.ListDetailsAsync(company, office, PlateState.Disponible, TestContext.Current.CancellationToken);
        disponibles.Should().HaveCount(3);
        var utilizadas = await repo2.ListDetailsAsync(company, office, PlateState.Utilizada, TestContext.Current.CancellationToken);
        utilizadas.Should().BeEmpty();
    }

    // ---------- Consola OT (HU #10651): edición 60 min, estado, autorización ----------

    [Fact]
    public async Task EditRange_ReExplotaDentroDeLaVentana()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        Guid rangeId;

        await using (var a = NewContext(db))
        {
            var repo = new PlateRangeRepository(a);
            var r = await repo.CreateRangeAsync(company, office, "ABC", 100, 102, null, TestContext.Current.CancellationToken);
            rangeId = r.RangeId!.Value;
        }

        await using (var b = NewContext(db))
        {
            var repo = new PlateRangeRepository(b);
            var edit = await repo.EditRangeAsync(rangeId, "ABC", 200, 204, null, TestContext.Current.CancellationToken);
            edit.Success.Should().BeTrue();
            edit.PlatesCreated.Should().Be(5);
        }

        await using var verify = NewContext(db);
        var repo2 = new PlateRangeRepository(verify);
        var details = await repo2.ListDetailsAsync(company, office, null, TestContext.Current.CancellationToken);
        details.Should().HaveCount(5);
        details.Select(d => d.Plate).Should().Contain("ABC200").And.NotContain("ABC100");
    }

    [Fact]
    public async Task EditRange_FallaFueraDeLaVentana()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        Guid rangeId;

        await using (var a = NewContext(db))
        {
            var repo = new PlateRangeRepository(a);
            rangeId = (await repo.CreateRangeAsync(company, office, "ABC", 100, 102, null, TestContext.Current.CancellationToken)).RangeId!.Value;
        }

        await using (var expire = NewContext(db))
        {
            var range = await expire.PlateRanges.SingleAsync(r => r.Id == rangeId, TestContext.Current.CancellationToken);
            range.EditableUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
            await expire.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var b = NewContext(db);
        var repo2 = new PlateRangeRepository(b);
        var edit = await repo2.EditRangeAsync(rangeId, "ABC", 200, 204, null, TestContext.Current.CancellationToken);
        edit.Success.Should().BeFalse();
        edit.Error.Should().Contain("60 min");
    }

    [Fact]
    public async Task EditRange_FallaSiHayPlacaEnUso()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        Guid rangeId;

        await using (var a = NewContext(db))
        {
            var repo = new PlateRangeRepository(a);
            rangeId = (await repo.CreateRangeAsync(company, office, "ABC", 100, 102, null, TestContext.Current.CancellationToken)).RangeId!.Value;
        }

        await using (var use = NewContext(db))
        {
            var plate = await use.PlateRangeDetails.FirstAsync(d => d.PlateRangeId == rangeId, TestContext.Current.CancellationToken);
            plate.State = PlateState.Preasignada;
            await use.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var b = NewContext(db);
        var repo2 = new PlateRangeRepository(b);
        var edit = await repo2.EditRangeAsync(rangeId, "ABC", 200, 204, null, TestContext.Current.CancellationToken);
        edit.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SetPlateState_BloquearDesbloquearYRechazarInvalida()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        Guid plateId;

        await using (var a = NewContext(db))
        {
            var repo = new PlateRangeRepository(a);
            await repo.CreateRangeAsync(company, office, "ABC", 100, 100, null, TestContext.Current.CancellationToken);
        }

        await using (var pick = NewContext(db))
        {
            plateId = (await pick.PlateRangeDetails.FirstAsync(TestContext.Current.CancellationToken)).Id;
        }

        await using var b = NewContext(db);
        var repo2 = new PlateRangeRepository(b);
        (await repo2.SetPlateStateAsync(plateId, PlateState.Bloqueada, TestContext.Current.CancellationToken)).Success.Should().BeTrue();
        (await repo2.SetPlateStateAsync(plateId, PlateState.Disponible, TestContext.Current.CancellationToken)).Success.Should().BeTrue();
        // disponible → utilizada no es válida.
        (await repo2.SetPlateStateAsync(plateId, PlateState.Utilizada, TestContext.Current.CancellationToken)).Success.Should().BeFalse();
    }

    // HU12853_AC3 (Feature #12846, Épica #12751) — IsAssignmentAllowedAsync se retiró de la interfaz
    // (se quedó sin llamador al apagarse /plate-preassign/status): se prueba el equivalente que
    // sobrevive, EvaluateAssignmentEligibilityAsync == Allowed, sin cambiar el AND de tres flags que
    // valida (flag de compañía + grant vigente + allow_plate_preassign del OT). El histórico
    // persistido (columnas plate_preassign_enabled / allow_plate_preassign) no se toca por esta HU.
    [Fact]
    public async Task HU12853_AC3_EvaluateAssignmentEligibility_ExigeFlagGrantYAllow()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        var otTenant = Guid.NewGuid();

        await using (var seed = NewContext(db))
        {
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy
            {
                Id = Guid.NewGuid(), TenantId = company, PlatePreassignEnabled = true, CreatedAt = DateTimeOffset.UtcNow,
            });
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = company, TransitOfficeId = office, IsEnabled = true, CreatedAt = DateTimeOffset.UtcNow,
            });
            seed.OtRequirements.Add(new OtRequirementsEntity
            {
                Id = Guid.NewGuid(), TenantId = otTenant, TransitOfficeId = office, AllowPlatePreassign = true, CreatedAt = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        (await repo.EvaluateAssignmentEligibilityAsync(company, office, TestContext.Current.CancellationToken))
            .Should().Be(PlateAssignmentEligibility.Allowed);
        // Sin flag de otra compañía → CompanyDisabled (ruta estándar, no Allowed).
        (await repo.EvaluateAssignmentEligibilityAsync(Guid.NewGuid(), office, TestContext.Current.CancellationToken))
            .Should().Be(PlateAssignmentEligibility.CompanyDisabled);
    }

    // ---------- HU #10797: selector de compañías elegibles ----------

    [Fact] // Solo compañías con preasignación activa + grant vigente con el OT; devuelve el nombre.
    public async Task ListEligibleCompanies_FiltraPorPreasignacionYGrant()
    {
        var db = NewDbName();
        var office = Guid.NewGuid();
        var otTenant = Guid.NewGuid();
        var elegible = Guid.NewGuid();
        var sinFlag = Guid.NewGuid();
        var sinGrant = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(db))
        {
            seed.OtRequirements.Add(new OtRequirementsEntity
            {
                Id = Guid.NewGuid(), TenantId = otTenant, TransitOfficeId = office, AllowPlatePreassign = true, CreatedAt = now,
            });
            // Elegible: flag activo + grant vigente.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = elegible, PlatePreassignEnabled = true, CreatedAt = now });
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant { Id = Guid.NewGuid(), TenantId = elegible, TransitOfficeId = office, IsEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = elegible, LegalName = "Flota Andina S.A.S.", Code = "FA", TaxId = "900000001-1", TenantType = "company", CreatedAt = now });
            // Sin flag: grant pero preasignación desactivada → excluida.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = sinFlag, PlatePreassignEnabled = false, CreatedAt = now });
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant { Id = Guid.NewGuid(), TenantId = sinFlag, TransitOfficeId = office, IsEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = sinFlag, LegalName = "Sin Flag S.A.", Code = "SF", TaxId = "2", TenantType = "company", CreatedAt = now });
            // Sin grant: flag activo pero sin grant con este OT → excluida.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = sinGrant, PlatePreassignEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = sinGrant, LegalName = "Sin Grant S.A.", Code = "SG", TaxId = "3", TenantType = "company", CreatedAt = now });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        var companies = await repo.ListEligibleCompaniesAsync(office, TestContext.Current.CancellationToken);

        companies.Should().ContainSingle();
        companies[0].TenantId.Should().Be(elegible);
        companies[0].Name.Should().Be("Flota Andina S.A.S.");
    }

    [Fact] // OT sin allow_plate_preassign → ninguna compañía elegible.
    public async Task ListEligibleCompanies_OtSinAllow_Vacio()
    {
        var db = NewDbName();
        var office = Guid.NewGuid();
        var company = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(db))
        {
            seed.OtRequirements.Add(new OtRequirementsEntity { Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), TransitOfficeId = office, AllowPlatePreassign = false, CreatedAt = now });
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = company, PlatePreassignEnabled = true, CreatedAt = now });
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant { Id = Guid.NewGuid(), TenantId = company, TransitOfficeId = office, IsEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = company, LegalName = "X S.A.", Code = "X", TaxId = "1", TenantType = "company", CreatedAt = now });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        (await repo.ListEligibleCompaniesAsync(office, TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    // ---------- HU #10800: asignación de placa fuera de rango (rango ad-hoc) ----------

    [Fact] // AC2 — placa fuera de rango: crea un rango ad-hoc de 1 placa y la reserva al trámite.
    public async Task ReserveOutOfRange_CreaRangoAdHocYReserva()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        var instance = Guid.NewGuid();

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        var r = await repo.ReserveOutOfRangePlateAsync(company, office, "ABC123", instance, TestContext.Current.CancellationToken);
        r.Success.Should().BeTrue();

        await using var verify = NewContext(db);
        var detail = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", TestContext.Current.CancellationToken);
        detail.State.Should().Be(PlateState.Preasignada);
        detail.ProcedureInstanceId.Should().Be(instance);
        // Registrada en el inventario como un rango de 1 placa (ABC, 123, 123).
        var range = await verify.PlateRanges.SingleAsync(x => x.Id == detail.PlateRangeId, TestContext.Current.CancellationToken);
        range.Prefix.Should().Be("ABC");
        range.RangeFrom.Should().Be(123);
        range.RangeTo.Should().Be(123);
    }

    [Theory] // AC6 — formato de placa inválido → falla.
    [InlineData("AB12")]
    [InlineData("ABCD12")]
    [InlineData("12ABC")] // HU10 — 123ABC pasó a ser válido (motocarro)
    [InlineData("ABC1")]
    public async Task ReserveOutOfRange_FormatoInvalido_Falla(string plate)
    {
        await using var ctx = NewContext(NewDbName());
        var repo = new PlateRangeRepository(ctx);
        var r = await repo.ReserveOutOfRangePlateAsync(Guid.NewGuid(), Guid.NewGuid(), plate, Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.Success.Should().BeFalse();
        r.Error.Should().Be(PlateRangeRules.InvalidPlateFormatMessage);
    }

    [Theory]
    [InlineData("ABC12D")]
    [InlineData("R12345")]
    [InlineData("MC029554")]
    public async Task ReserveOutOfRange_FormatosAmpliados_CreaContenedorNsfYReserva(string plate)
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        var instance = Guid.NewGuid();

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        var r = await repo.ReserveOutOfRangePlateAsync(company, office, plate, instance, TestContext.Current.CancellationToken);
        r.Success.Should().BeTrue();

        await using var verify = NewContext(db);
        var detail = await verify.PlateRangeDetails.SingleAsync(d => d.Plate == plate, TestContext.Current.CancellationToken);
        detail.State.Should().Be(PlateState.Preasignada);
        detail.ProcedureInstanceId.Should().Be(instance);
        var range = await verify.PlateRanges.SingleAsync(x => x.Id == detail.PlateRangeId, TestContext.Current.CancellationToken);
        range.Prefix.Should().Be(PlateRangeRules.NonStandardFormatPrefix);
        range.RangeFrom.Should().Be(PlateRangeRules.NonStandardFormatNumber);
        range.RangeTo.Should().Be(PlateRangeRules.NonStandardFormatNumber);
    }

    [Fact]
    public async Task ReserveOutOfRange_VariasNoCarro_ReusanMismoContenedorNsf()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        (await repo.ReserveOutOfRangePlateAsync(company, office, "ABC12D", Guid.NewGuid(), TestContext.Current.CancellationToken))
            .Success.Should().BeTrue();
        (await repo.ReserveOutOfRangePlateAsync(company, office, "R12345", Guid.NewGuid(), TestContext.Current.CancellationToken))
            .Success.Should().BeTrue();

        await using var verify = NewContext(db);
        var ranges = await verify.PlateRanges
            .Where(r => r.TransitOfficeId == office && r.Prefix == PlateRangeRules.NonStandardFormatPrefix)
            .ToListAsync(TestContext.Current.CancellationToken);
        ranges.Should().ContainSingle();
        (await verify.PlateRangeDetails.CountAsync(d => d.TransitOfficeId == office, TestContext.Current.CancellationToken))
            .Should().Be(2);
    }

    [Fact] // AC3 — la placa ya está registrada (no disponible) → falla con mensaje legible.
    public async Task ReserveOutOfRange_Duplicada_Falla()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();

        await using (var a = NewContext(db))
        {
            await new PlateRangeRepository(a).CreateRangeAsync(company, office, "ABC", 123, 123, null, TestContext.Current.CancellationToken);
        }
        await using (var use = NewContext(db))
        {
            var d = await use.PlateRangeDetails.FirstAsync(x => x.Plate == "ABC123", TestContext.Current.CancellationToken);
            d.State = PlateState.Utilizada;
            await use.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        var r = await repo.ReserveOutOfRangePlateAsync(company, office, "ABC123", Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.Success.Should().BeFalse();
        r.Error.Should().Contain("ya está registrada");
    }

    [Fact] // La placa ya está registrada por OTRA compañía del mismo OT → falla con motivo, no revienta
           // contra uq_plate_range_details_office_plate (que es por OT, sin tenant).
    public async Task ReserveOutOfRange_RegistradaPorOtraCompania_Falla()
    {
        var db = NewDbName();
        var otraCompania = Guid.NewGuid();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();

        await using (var a = NewContext(db))
        {
            await new PlateRangeRepository(a).ReserveOutOfRangePlateAsync(
                otraCompania, office, "QXU030", Guid.NewGuid(), TestContext.Current.CancellationToken);
            // Bug #14795: una fila atada a un trámite inexistente ya es recuperable; para ejercitar el
            // rechazo se bloquea la placa (nunca se reasigna).
            var row = await a.PlateRangeDetails.SingleAsync(d => d.Plate == "QXU030", TestContext.Current.CancellationToken);
            row.State = PlateState.Bloqueada;
            await a.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        var r = await repo.ReserveOutOfRangePlateAsync(company, office, "QXU030", Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.Success.Should().BeFalse();
        r.Error.Should().Contain("ya está asignada");

        await using var verify = NewContext(db);
        (await verify.PlateRangeDetails.CountAsync(d => d.Plate == "QXU030", TestContext.Current.CancellationToken))
            .Should().Be(1);
    }

    [Fact] // Si la placa ya existe DISPONIBLE (fuera o dentro de rango), la reserva (no duplica).
    public async Task ReserveOutOfRange_ExistenteDisponible_Reserva()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        var instance = Guid.NewGuid();

        await using (var a = NewContext(db))
        {
            await new PlateRangeRepository(a).CreateRangeAsync(company, office, "ABC", 123, 123, null, TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var repo = new PlateRangeRepository(ctx);
        var r = await repo.ReserveOutOfRangePlateAsync(company, office, "ABC123", instance, TestContext.Current.CancellationToken);
        r.Success.Should().BeTrue();

        var detail = await ctx.PlateRangeDetails.SingleAsync(d => d.Plate == "ABC123", TestContext.Current.CancellationToken);
        detail.State.Should().Be(PlateState.Preasignada);
        detail.ProcedureInstanceId.Should().Be(instance);
    }

    // ---------- Reserva de placa (Flujo A) ----------

    [Fact]
    public async Task TryReservePlate_ReservaDisponibleYEsIdempotente()
    {
        var db = NewDbName();
        var company = Guid.NewGuid();
        var office = Guid.NewGuid();
        var instance = Guid.NewGuid();

        await using (var a = NewContext(db))
        {
            await new PlateRangeRepository(a).CreateRangeAsync(company, office, "ABC", 100, 102, null, TestContext.Current.CancellationToken);
        }

        await using var b = NewContext(db);
        var repo = new PlateRangeRepository(b);
        (await repo.TryReservePlateAsync(company, office, "ABC100", instance, TestContext.Current.CancellationToken)).Should().BeTrue();
        // Idempotente: misma placa, mismo trámite.
        (await repo.TryReservePlateAsync(company, office, "ABC100", instance, TestContext.Current.CancellationToken)).Should().BeTrue();
        // Tomada por otro trámite → false.
        (await repo.TryReservePlateAsync(company, office, "ABC100", Guid.NewGuid(), TestContext.Current.CancellationToken)).Should().BeFalse();
        // Placa inexistente → false.
        (await repo.TryReservePlateAsync(company, office, "ZZZ999", instance, TestContext.Current.CancellationToken)).Should().BeFalse();

        var detail = await b.PlateRangeDetails.FirstAsync(d => d.Plate == "ABC100", TestContext.Current.CancellationToken);
        detail.State.Should().Be(PlateState.Preasignada);
        detail.ProcedureInstanceId.Should().Be(instance);
    }

    // ---------- Bug local 2026-09-16: hijas de Concesión/Marca Blanca sin grant propio ----------

    [Fact] // Hija con flag propio, SIN grant propio; cabeza tiene grant; OT permite → Allowed.
    public async Task EvaluateEligibility_HijaSinGrantPropio_ConOtEfectivoDeLaCabeza_Allowed()
    {
        var db = NewDbName();
        var head = Guid.NewGuid();
        var hija = Guid.NewGuid();
        var office = Guid.NewGuid();
        var otTenant = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(db))
        {
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy
            {
                Id = Guid.NewGuid(), TenantId = hija, PlatePreassignEnabled = true, CreatedAt = now,
            });
            // La hija NUNCA tiene grant propio (TransitGrantMutationGuard) — solo la cabeza.
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = head, TransitOfficeId = office, IsEnabled = true, CreatedAt = now,
            });
            seed.OtRequirements.Add(new OtRequirementsEntity
            {
                Id = Guid.NewGuid(), TenantId = otTenant, TransitOfficeId = office, AllowPlatePreassign = true, CreatedAt = now,
            });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var resolver = new StubEffectiveOffices(new Dictionary<Guid, IReadOnlyList<Guid>>
        {
            [hija] = [office], // el OT efectivo de la hija = grants de la cabeza (jerarquía)
        });
        var repo = new PlateRangeRepository(ctx, resolver);

        var result = await repo.EvaluateAssignmentEligibilityAsync(hija, office, TestContext.Current.CancellationToken);
        result.Should().Be(PlateAssignmentEligibility.Allowed);
    }

    [Fact] // Misma hija, pero SIN flag propio (no se hereda de la cabeza) → CompanyDisabled.
    public async Task EvaluateEligibility_HijaSinFlagPropio_CompanyDisabled()
    {
        var db = NewDbName();
        var head = Guid.NewGuid();
        var hija = Guid.NewGuid();
        var office = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(db))
        {
            // La cabeza SÍ tiene flag + grant, pero la hija no hereda el flag.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy
            {
                Id = Guid.NewGuid(), TenantId = head, PlatePreassignEnabled = true, CreatedAt = now,
            });
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant
            {
                Id = Guid.NewGuid(), TenantId = head, TransitOfficeId = office, IsEnabled = true, CreatedAt = now,
            });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var resolver = new StubEffectiveOffices(new Dictionary<Guid, IReadOnlyList<Guid>>
        {
            [hija] = [office],
        });
        var repo = new PlateRangeRepository(ctx, resolver);

        var result = await repo.EvaluateAssignmentEligibilityAsync(hija, office, TestContext.Current.CancellationToken);
        result.Should().Be(PlateAssignmentEligibility.CompanyDisabled);
    }

    [Fact] // Regresión: tenant SIN padre, sin grant propio → Misconfigured (el resolver no inventa un grant).
    public async Task EvaluateEligibility_TenantSinPadreSinGrant_Misconfigured_Regresion()
    {
        var db = NewDbName();
        var tenant = Guid.NewGuid();
        var office = Guid.NewGuid();
        var otTenant = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(db))
        {
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy
            {
                Id = Guid.NewGuid(), TenantId = tenant, PlatePreassignEnabled = true, CreatedAt = now,
            });
            seed.OtRequirements.Add(new OtRequirementsEntity
            {
                Id = Guid.NewGuid(), TenantId = otTenant, TransitOfficeId = office, AllowPlatePreassign = true, CreatedAt = now,
            });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        // Resolver presente pero SIN entrada para este tenant → lista efectiva vacía (mismo criterio
        // que el resolver real para un tenant sin padre y sin grants propios).
        var resolver = new StubEffectiveOffices(new Dictionary<Guid, IReadOnlyList<Guid>>());
        var repo = new PlateRangeRepository(ctx, resolver);

        var result = await repo.EvaluateAssignmentEligibilityAsync(tenant, office, TestContext.Current.CancellationToken);
        result.Should().Be(PlateAssignmentEligibility.Misconfigured);
    }

    [Fact] // ListEligibleCompaniesAsync incluye cabeza (grant directo) e hija (OT efectivo por jerarquía);
           // excluye una hija SIN flag y una hija de OTRA red cuyo OT efectivo no incluye este office.
    public async Task ListEligibleCompanies_IncluyeCabezaEHija_ExcluyeSinFlagYOtraRed()
    {
        var db = NewDbName();
        var office = Guid.NewGuid();
        var otTenant = Guid.NewGuid();
        var head = Guid.NewGuid();
        var hija = Guid.NewGuid();
        var hijaSinFlag = Guid.NewGuid();
        var hijaOtraRed = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using (var seed = NewContext(db))
        {
            seed.OtRequirements.Add(new OtRequirementsEntity
            {
                Id = Guid.NewGuid(), TenantId = otTenant, TransitOfficeId = office, AllowPlatePreassign = true, CreatedAt = now,
            });

            // Cabeza: grant directo + flag propio → elegible por el criterio ya existente.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = head, PlatePreassignEnabled = true, CreatedAt = now });
            seed.TenantTransitOfficeGrants.Add(new TenantTransitOfficeGrant { Id = Guid.NewGuid(), TenantId = head, TransitOfficeId = office, IsEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = head, LegalName = "Concesión Cabeza S.A.S.", Code = "CAB", TaxId = "900000010-1", TenantType = "CONCESION", IsGroupParent = true, CreatedAt = now });

            // Hija: flag propio, SIN grant, pero el OT efectivo (stub) contiene `office`.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = hija, PlatePreassignEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = hija, LegalName = "Hija Elegible S.A.S.", Code = "HIJ", TaxId = "900000011-1", TenantType = "CONCESIONARIO", ParentTenantId = head, CreatedAt = now });

            // Hija sin flag: no debe entrar aunque tenga padre (el filtro de policy la corta antes del join).
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = hijaSinFlag, PlatePreassignEnabled = false, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = hijaSinFlag, LegalName = "Hija Sin Flag S.A.S.", Code = "HSF", TaxId = "900000012-1", TenantType = "CONCESIONARIO", ParentTenantId = head, CreatedAt = now });

            // Hija de otra red: flag propio, sin grant, pero su OT efectivo (stub) NO incluye `office`.
            seed.TenantOperationalPolicies.Add(new TenantOperationalPolicy { Id = Guid.NewGuid(), TenantId = hijaOtraRed, PlatePreassignEnabled = true, CreatedAt = now });
            seed.Tenants.Add(new Tenant { Id = hijaOtraRed, LegalName = "Hija Otra Red S.A.S.", Code = "HOR", TaxId = "900000013-1", TenantType = "CONCESIONARIO", ParentTenantId = head, CreatedAt = now });

            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var ctx = NewContext(db);
        var resolver = new StubEffectiveOffices(new Dictionary<Guid, IReadOnlyList<Guid>>
        {
            [hija] = [office],
            [hijaOtraRed] = [Guid.NewGuid()], // otro OT, no este
        });
        var repo = new PlateRangeRepository(ctx, resolver);

        var companies = await repo.ListEligibleCompaniesAsync(office, TestContext.Current.CancellationToken);

        companies.Select(c => c.TenantId).Should().BeEquivalentTo([head, hija]);
        companies.Select(c => c.TenantId).Should().NotContain(hijaSinFlag);
        companies.Select(c => c.TenantId).Should().NotContain(hijaOtraRed);
    }

    // ---------- Helpers ----------

    private static string NewDbName() => $"flit-plate-{Guid.NewGuid()}";

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options);

    private sealed class StubEffectiveOffices(IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> map)
        : IEffectiveTransitOfficeListResolver
    {
        public Task<IReadOnlyList<Guid>> ListEffectiveOfficeIdsAsync(
            Guid tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(map.TryGetValue(tenantId, out var ids) ? ids : (IReadOnlyList<Guid>)Array.Empty<Guid>());

        public Task<IReadOnlyList<Guid>> ListEffectiveTenantIdsForOfficeAsync(
            Guid transitOfficeId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>(
                [.. map.Where(kv => kv.Value.Contains(transitOfficeId)).Select(kv => kv.Key)]);
    }

    // HU10 — 123ABC (motocarro) es válido pero NO enumerable: va al contenedor NSF, como moto o remolque.
    [Fact]
    public void HU10_ParsePlate_MotocarroVaAlContenedorNoEnumerable() =>
        PlateRangeRules.ParsePlate("123ABC").Should().Be((PlateRangeRules.NonStandardFormatPrefix, PlateRangeRules.NonStandardFormatNumber));
}
