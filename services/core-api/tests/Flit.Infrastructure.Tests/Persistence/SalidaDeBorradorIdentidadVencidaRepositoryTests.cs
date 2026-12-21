using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Infrastructure.Tests.Persistence;

/// <summary>
/// HU #13824 (regresión FT9-0000001) — consultas del repositorio que sostienen la regla «una identidad vencida a mano solo
/// vale para el trámite que salió de borrador antes del vencimiento»: salida de borrador (una por trámite y en lote), y las
/// identidades protegidas con su vencimiento manual más reciente por llave (basta que CUALQUIERA cumpla).
/// </summary>
/// <remarks>
/// Uso de ejemplo: <c>await new ProcedureInstanceRepository(ctx).GetSalidaDeBorradorAtAsync(id, tenant, ct)</c> ⇒ el
/// <c>changed_at</c> de la primera fila con <c>from_status = 'borrador'</c>, o <c>null</c> si no hay (legado).
/// </remarks>
public sealed class SalidaDeBorradorIdentidadVencidaRepositoryTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FlitDbContext NewContext(string dbName) =>
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase(dbName).Options);

    private static ProcedureInstance Tramite(string estado = TramiteEstado.Preasignacion, Guid? tenant = null) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenant ?? Tenant, ProcedureTypeId = Guid.NewGuid(),
        ReferenceNumber = $"FT1-{Guid.NewGuid():N}"[..14], Status = estado, CreatedAt = Now.AddDays(-30),
    };

    private static ProcedureInstanceStatusHistory Historial(ProcedureInstance t, string? from, string to, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), TenantId = t.TenantId, ProcedureInstanceId = t.Id, FromStatus = from, ToStatus = to, ChangedAt = at,
    };

    private static ProcedureInstanceBiometricValidation Vencida(DateTimeOffset vencidaA, string numero = "9000000915")
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(), TenantId = Tenant, ProcedureInstanceId = null, PartyRole = null,
            Status = BiometricEstados.Aprobado, Provider = BiometricProviders.Kyverum, DocumentType = "CC", DocumentNumber = numero,
            TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = Now.AddDays(-20), CreatedAt = Now.AddDays(-40),
            ValidatedAt = Now.AddDays(-29), ValidUntil = Now.AddDays(1),
        };
        v.VencerManualmente(vencidaA);
        return v;
    }

    private static async Task<string> SembrarAsync(
        IEnumerable<ProcedureInstance> tramites,
        IEnumerable<ProcedureInstanceStatusHistory> historial,
        IEnumerable<ProcedureInstanceBiometricValidation>? validaciones = null)
    {
        var db = $"flit-13824-salida-{Guid.NewGuid()}";
        await using var seed = NewContext(db);
        seed.Set<ProcedureInstance>().AddRange(tramites);
        seed.Set<ProcedureInstanceStatusHistory>().AddRange(historial);
        if (validaciones is not null)
            seed.Set<ProcedureInstanceBiometricValidation>().AddRange(validaciones);
        await seed.SaveChangesAsync(Ct);
        return db;
    }

    [Fact]
    public async Task GetSalidaDeBorradorAtAsync_DevuelveLaPrimeraSalida_YNullSinHistorial()
    {
        var conSalida = Tramite();
        var sinHistorial = Tramite();
        var salida = Now.AddHours(-3);
        var db = await SembrarAsync(
            [conSalida, sinHistorial],
            [
                Historial(conSalida, null, TramiteEstado.Borrador, Now.AddHours(-4)),
                Historial(conSalida, TramiteEstado.Borrador, TramiteEstado.Preparado, salida),
                Historial(conSalida, TramiteEstado.Preparado, TramiteEstado.Preasignacion, Now.AddHours(-2)),
            ]);

        await using var ctx = NewContext(db);
        var repo = new ProcedureInstanceRepository(ctx);

        (await repo.GetSalidaDeBorradorAtAsync(conSalida.Id, Tenant, Ct)).Should().Be(salida);
        (await repo.GetSalidaDeBorradorAtAsync(sinHistorial.Id, Tenant, Ct)).Should().BeNull();
        (await repo.GetSalidaDeBorradorAtAsync(conSalida.Id, Guid.NewGuid(), Ct)).Should().BeNull("otro tenant no ve el historial");
    }

    [Fact]
    public async Task ListSalidasDeBorradorAsync_ResuelveVariosTramitesEnLote_SinLosQueNoSalieron()
    {
        var a = Tramite();
        var b = Tramite();
        var sinSalida = Tramite(TramiteEstado.Borrador);
        var db = await SembrarAsync(
            [a, b, sinSalida],
            [
                Historial(a, TramiteEstado.Borrador, TramiteEstado.Preparado, Now.AddDays(-2)),
                Historial(b, TramiteEstado.Borrador, TramiteEstado.Preparado, Now.AddDays(-1)),
                Historial(b, TramiteEstado.Borrador, TramiteEstado.Preparado, Now.AddHours(-1)), // defensa: gana la primera
                Historial(sinSalida, null, TramiteEstado.Borrador, Now.AddDays(-3)),
            ]);

        await using var ctx = NewContext(db);
        var salidas = await new ProcedureInstanceRepository(ctx)
            .ListSalidasDeBorradorAsync([Tenant], [a.Id, b.Id, sinSalida.Id], Ct);

        salidas.Should().HaveCount(2);
        salidas[a.Id].Should().Be(Now.AddDays(-2));
        salidas[b.Id].Should().Be(Now.AddDays(-1));
        (await new ProcedureInstanceRepository(ctx).ListSalidasDeBorradorAsync([Tenant], [], Ct)).Should().BeEmpty();
        (await new ProcedureInstanceRepository(ctx).ListSalidasDeBorradorAsync([Guid.NewGuid()], [a.Id, b.Id], Ct))
            .Should().BeEmpty("otro tenant no ve las salidas");
    }

    [Fact]
    public async Task ListProtegidasPorVencimientoManualKeysAsync_DaTodasLasIdentidadesVencidasPorLlave()
    {
        var antigua = Vencida(Now.AddDays(-20));
        var reciente = Vencida(Now.AddDays(-5));
        var otraPersona = Vencida(Now.AddDays(-9), numero: "9000000999");
        var db = await SembrarAsync([], [], [antigua, reciente, otraPersona]);

        await using var ctx = NewContext(db);
        var protegidas = await new ProcedureInstanceRepository(ctx)
            .ListProtegidasPorVencimientoManualKeysAsync([Tenant], Now, Ct);

        protegidas.Should().HaveCount(2);
        protegidas[BiometricRules.IdentidadKey(Tenant, "CC", "9000000915")].Should().BeEquivalentTo(
        [
            new IdentidadVencidaManual(antigua.ValidatedAt, antigua.ExpiredManuallyAt!.Value),
            new IdentidadVencidaManual(reciente.ValidatedAt, reciente.ExpiredManuallyAt!.Value),
        ]);
        protegidas[BiometricRules.IdentidadKey(Tenant, "CC", "9000000999")].Should().BeEquivalentTo(
            [new IdentidadVencidaManual(otraPersona.ValidatedAt, otraPersona.ExpiredManuallyAt!.Value)]);
    }

    private static ProcedureInstanceBiometricValidation VencidaPorTiempo(
        string numero = "9000000916", string provider = BiometricProviders.Kyverum, bool sinValidUntil = false) => new()
    {
        Id = Guid.NewGuid(), TenantId = Tenant, ProcedureInstanceId = null, PartyRole = null,
        Status = BiometricEstados.Aprobado, Provider = provider, DocumentType = "CC", DocumentNumber = numero,
        TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = Now.AddDays(-59), CreatedAt = Now.AddDays(-61),
        ValidatedAt = Now.AddDays(-60), ValidUntil = sinValidUntil ? null : Now.AddDays(-30),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindProtegida_VencidaPorTiempo_ExigeSalidaConLaIdentidadVigente(bool sinValidUntil)
    {
        var db = await SembrarAsync([], [], [VencidaPorTiempo(sinValidUntil: sinValidUntil)]);
        await using var ctx = NewContext(db);
        var repo = new ProcedureInstanceRepository(ctx);
        Task<ProcedureInstanceBiometricValidation?> Buscar(DateTimeOffset? salida) =>
            repo.FindProtegidaPorVencimientoManualAsync(Tenant, "CC", "9000000916", Now, salida, Ct);

        (await Buscar(Now.AddDays(-50))).Should().NotBeNull("salió con la identidad vigente");
        (await Buscar(Now.AddDays(-10))).Should().BeNull("salió con la identidad ya vencida");
        (await Buscar(Now.AddDays(-70))).Should().BeNull("salió antes de aprobarse");
        (await Buscar(null)).Should().BeNull("sin historial el vencimiento por tiempo no protege");
    }

    [Fact]
    public async Task FindProtegida_VencidaPorTiempo_NoReferenciaIdentidadMigradaDeV1()
    {
        var db = await SembrarAsync([], [], [VencidaPorTiempo(provider: BiometricProviders.MigracionV1)]);
        await using var ctx = NewContext(db);

        (await new ProcedureInstanceRepository(ctx)
                .FindProtegidaPorVencimientoManualAsync(Tenant, "CC", "9000000916", Now, Now.AddDays(-50), Ct))
            .Should().BeNull();
    }

    [Fact]
    public async Task Aprobacion_EsLaPrimeraEntradaAAprobado_UnaYEnLote()
    {
        var aprobado = Tramite(TramiteEstado.Aprobado);
        var enCurso = Tramite();
        var fecha = Now.AddDays(-4);
        var db = await SembrarAsync(
            [aprobado, enCurso],
            [
                Historial(aprobado, TramiteEstado.Entregado, TramiteEstado.Aprobado, fecha),
                Historial(aprobado, TramiteEstado.Aprobado, TramiteEstado.Aprobado, Now.AddDays(-1)),
                Historial(enCurso, TramiteEstado.Borrador, TramiteEstado.Preparado, Now.AddDays(-2)),
            ]);
        await using var ctx = NewContext(db);
        var repo = new ProcedureInstanceRepository(ctx);

        (await repo.GetAprobacionAtAsync(aprobado.Id, Tenant, Ct)).Should().Be(fecha);
        (await repo.GetAprobacionAtAsync(enCurso.Id, Tenant, Ct)).Should().BeNull();
        (await repo.ListAprobacionesAsync([Tenant], [aprobado.Id, enCurso.Id], Ct))
            .Should().ContainSingle().Which.Value.Should().Be(fecha);
    }

    [Fact]
    public async Task FindFirmaDeAprobadoAsync_ExigeValidadaAntesDeAprobarYVigenteEnCurso()
    {
        var db = await SembrarAsync([], [], [VencidaPorTiempo()]); // validada hace 60 días, venció hace 30
        await using var ctx = NewContext(db);
        var repo = new ProcedureInstanceRepository(ctx);
        Task<ProcedureInstanceBiometricValidation?> Buscar(int salio, int aprobado) =>
            repo.FindFirmaDeAprobadoAsync(
                Tenant, "CC", "9000000916", Now, Now.AddDays(-salio), Now.AddDays(-aprobado), Ct);

        (await Buscar(70, 45)).Should().NotBeNull("se validó después de salir y antes de aprobar");
        (await Buscar(70, 5)).Should().NotBeNull("venció antes de que el OT aprobara");
        (await Buscar(70, 65)).Should().BeNull("se validó después de aprobar");
        (await Buscar(20, 5)).Should().BeNull("ya estaba vencida cuando salió de borrador");
    }

    [Fact]
    public async Task ListVencidasPorTiempoKeysAsync_SoloLasVencidasDeLosDocumentosPedidos()
    {
        var pedida = VencidaPorTiempo();
        var otra = VencidaPorTiempo(numero: "9000000999");
        var vigente = VencidaPorTiempo();
        vigente.ValidatedAt = Now.AddDays(-1);
        vigente.ValidUntil = Now.AddDays(29);
        var manual = Vencida(Now.AddDays(-5), numero: "9000000916");
        var db = await SembrarAsync([], [], [pedida, otra, vigente, manual]);
        await using var ctx = NewContext(db);
        var repo = new ProcedureInstanceRepository(ctx);

        var keys = await repo.ListVencidasPorTiempoKeysAsync([Tenant], [" 9000000916 "], Now, Ct);

        keys.Should().ContainSingle("la vencida a mano con fin previo futuro la da la otra consulta");
        keys[BiometricRules.IdentidadKey(Tenant, "CC", "9000000916")].Should().BeEquivalentTo(
            [new IdentidadVencidaManual(pedida.ValidatedAt, pedida.ValidUntil!.Value, PorTiempo: true)]);
        (await repo.ListVencidasPorTiempoKeysAsync([Tenant], [], Now, Ct)).Should().BeEmpty();
        (await repo.ListVencidasPorTiempoKeysAsync([Guid.NewGuid()], ["9000000916"], Now, Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task FindProtegidaPorVencimientoManualAsync_ExigeQueElTramiteHayaSalidoAntesDelVencimiento()
    {
        var vencida = Vencida(Now.AddDays(-10));
        var db = await SembrarAsync([], [], [vencida]);

        await using var ctx = NewContext(db);
        var repo = new ProcedureInstanceRepository(ctx);

        (await repo.FindProtegidaPorVencimientoManualAsync(Tenant, "CC", "9000000915", Now, Now.AddDays(-15), Ct))
            .Should().NotBeNull("salió 15 días atrás, antes del vencimiento de hace 10");
        (await repo.FindProtegidaPorVencimientoManualAsync(Tenant, "CC", "9000000915", Now, Now.AddDays(-2), Ct))
            .Should().BeNull("salió después del vencimiento: nunca tuvo esa firma");
        (await repo.FindProtegidaPorVencimientoManualAsync(Tenant, "CC", "9000000915", Now, Now.AddDays(-35), Ct))
            .Should().BeNull("salió ANTES de que se aprobara la identidad: nunca salió con esa firma");
        (await repo.FindProtegidaPorVencimientoManualAsync(Tenant, "CC", "9000000915", Now, null, Ct))
            .Should().NotBeNull("sin historial (legado) conserva el comportamiento previo");
    }
}
