using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Identity.Rounds;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.ReadModels;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>HU #11270 — listado agrupado por persona (CF-05).</summary>
public sealed class ListTenantBiometricPersonsHandlerTests
{
    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();
    private readonly IIdentityValidationOutboxRepository _outbox =
        Substitute.For<IIdentityValidationOutboxRepository>();

    private ListTenantBiometricPersonsHandler Handler() => new(_repo, _outbox);


    /// <summary>HU #12706 — alcance de UNA compañía, tal como lo arma el handler desde el Guid.</summary>
    private static TenantScope OnlyTenant(Guid tenant) =>
        Arg.Is<TenantScope>(s => !s.IsAll && s.ReadTenantIds.Count == 1 && s.ReadTenantIds.Contains(tenant));

    public ListTenantBiometricPersonsHandlerTests()
    {
        _outbox.ListStuckAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([]);
        // Los KPIs de esta grilla cuentan PERSONAS (una fila por documento), no validaciones: 7
        // validaciones de la misma persona son 1 persona aprobada.
        _repo.CountBiometricPersonsByEstadoAsync(
                Arg.Any<TenantScope>(), Arg.Any<BiometricPersonGroupFilter?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { [BiometricEstados.Aprobado] = 1 });
    }

    [Fact]
    public async Task Agrupa_SieteValidaciones_MismaPersona_UnaFilaConCount7()
    {
        var tenantId = Guid.NewGuid();
        var latestId = Guid.NewGuid();
        _repo.ListBiometricValidationsGroupedByPersonAsync(
                OnlyTenant(tenantId), 0, 20, Arg.Any<BiometricPersonGroupFilter?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((
                (IReadOnlyList<BiometricPersonGroupProjection>)
                [
                    new BiometricPersonGroupProjection
                    {
                        TenantId = tenantId,
                        LatestValidationId = latestId,
                        DocumentType = "CC",
                        DocumentNumber = "123",
                        DocumentTypeNorm = "CC",
                        DocumentNumberNorm = "123",
                        Name = "Ana",
                        Status = BiometricEstados.Aprobado,
                        CreatedAt = DateTimeOffset.UtcNow,
                        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                        Email = "a@b.co",
                        Provider = BiometricProviders.Mock,
                        ValidationCount = 7,
                    },
                ],
                1));

        _repo.ListBiometricValidationsForPersonAlertScanAsync(
                tenantId, Arg.Any<IReadOnlyCollection<(string, string)>>(), 30, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var (result, error) = await Handler().HandleAsync(tenantId, ct: TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result!.Persons.Should().HaveCount(1);
        result.Persons[0].ValidationCount.Should().Be(7);
        result.Persons[0].LatestValidationId.Should().Be(latestId);
        // 7 validaciones, 1 sola persona: el KPI cuadra con la única fila de la grilla.
        result.Stats.Total.Should().Be(1);
        result.Stats.Aprobadas.Should().Be(1);
        result.Total.Should().Be(1);
    }

    [Fact]
    public async Task PeorAlerta_PriorizaAtascadaSobreRechazada()
    {
        var tenantId = Guid.NewGuid();
        var stuckId = Guid.NewGuid();
        var rejectedId = Guid.NewGuid();

        _repo.ListBiometricValidationsGroupedByPersonAsync(
                OnlyTenant(tenantId), 0, 20, Arg.Any<BiometricPersonGroupFilter?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((
                (IReadOnlyList<BiometricPersonGroupProjection>)
                [
                    new BiometricPersonGroupProjection
                    {
                        TenantId = tenantId,
                        LatestValidationId = rejectedId,
                        DocumentType = "CC",
                        DocumentNumber = "999",
                        DocumentTypeNorm = "CC",
                        DocumentNumberNorm = "999",
                        Name = "Bob",
                        Status = BiometricEstados.Rechazado,
                        CreatedAt = DateTimeOffset.UtcNow,
                        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                        Email = "b@b.co",
                        Provider = BiometricProviders.Mock,
                        ValidationCount = 2,
                    },
                ],
                1));

        _repo.ListBiometricValidationsForPersonAlertScanAsync(
                tenantId, Arg.Any<IReadOnlyCollection<(string, string)>>(), 30, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new ProcedureInstanceBiometricValidation
                {
                    Id = stuckId,
                    TenantId = tenantId,
                    DocumentType = "CC",
                    DocumentNumber = "999",
                    Name = "Bob",
                    Email = "b@b.co",
                    Status = BiometricEstados.ErrorEnvio,
                    TokenHash = "h",
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                    CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
                },
                new ProcedureInstanceBiometricValidation
                {
                    Id = rejectedId,
                    TenantId = tenantId,
                    DocumentType = "CC",
                    DocumentNumber = "999",
                    Name = "Bob",
                    Email = "b@b.co",
                    Status = BiometricEstados.Rechazado,
                    TokenHash = "h2",
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                    CreatedAt = DateTimeOffset.UtcNow,
                },
            ]);

        _outbox.ListStuckAsync(tenantId, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new StuckIdentityValidationRow(
                    Guid.NewGuid(), stuckId, "identity.validation.send", 5,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "Bob", "CC", "999",
                    StuckIdentityValidationKinds.Envio),
            ]);

        var (result, error) = await Handler().HandleAsync(tenantId, ct: TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result!.Persons[0].WorstAlertKind.Should().Be(IdentityValidationAlertKinds.Atascada);
    }

    /// <summary>
    /// HU #11505 (AC3) — el DTO de cada fila del listado agrupado incluye Intentos/MaxIntentos, con los
    /// nombres exactos del contrato (para que la serialización camelCase produzca intentos/maxIntentos).
    /// </summary>
    [Fact]
    public async Task Fila_expone_Intentos_y_MaxIntentos_de_la_validacion_mas_reciente()
    {
        var tenantId = Guid.NewGuid();
        var latestId = Guid.NewGuid();
        _repo.ListBiometricValidationsGroupedByPersonAsync(
                OnlyTenant(tenantId), 0, 20, Arg.Any<BiometricPersonGroupFilter?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((
                (IReadOnlyList<BiometricPersonGroupProjection>)
                [
                    new BiometricPersonGroupProjection
                    {
                        TenantId = tenantId,
                        LatestValidationId = latestId,
                        DocumentType = "CC",
                        DocumentNumber = "444",
                        DocumentTypeNorm = "CC",
                        DocumentNumberNorm = "444",
                        Name = "Carla",
                        Status = BiometricEstados.EnProceso,
                        CreatedAt = DateTimeOffset.UtcNow,
                        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                        Email = "c@b.co",
                        Provider = BiometricProviders.Mock,
                        ValidationCount = 3,
                        // Rondas: 1 + reenvíos. El reenvío no reinicia la ronda.
                        ResendCount = 1,
                        Attempts = 2,
                        MaxAttempts = 5,
                    },
                ],
                1));

        _repo.ListBiometricValidationsForPersonAlertScanAsync(
                tenantId, Arg.Any<IReadOnlyCollection<(string, string)>>(), 30, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var (result, error) = await Handler().HandleAsync(tenantId, ct: TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result!.Persons[0].Intentos.Should().Be(2, "intentos del enlace, los mismos de la proyección");
        result.Persons[0].MaxIntentos.Should().Be(5);
        result.Persons[0].Rondas.Should().Be(2, "sin el almacén de rondas, 1 ronda inicial + 1 reenvío de esta fila");
        result.Persons[0].RondasMaximas.Should().Be(3, "tope de fábrica cuando la validación no trae otro");
    }

    [Fact]
    public async Task Rondas_son_el_cupo_de_la_persona_aunque_la_fila_lleve_menos_reenvios()
    {
        var tenantId = Guid.NewGuid();
        var store = Substitute.For<IIdentityRoundsStore>();
        store.GetConfigAsync(Arg.Any<CancellationToken>())
            .Returns(IdentityRoundsConfig.Default);
        store.CountRoundsForPersonAsync(tenantId, "CC", "444", Arg.Any<CancellationToken>())
            .Returns(4);

        _repo.ListBiometricValidationsGroupedByPersonAsync(
                OnlyTenant(tenantId), 0, 20, Arg.Any<BiometricPersonGroupFilter?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((
                (IReadOnlyList<BiometricPersonGroupProjection>)
                [
                    new BiometricPersonGroupProjection
                    {
                        TenantId = tenantId,
                        LatestValidationId = Guid.NewGuid(),
                        DocumentType = "CC",
                        DocumentNumber = "444",
                        DocumentTypeNorm = "CC",
                        DocumentNumberNorm = "444",
                        Name = "Carla",
                        Status = BiometricEstados.Rechazado,
                        CreatedAt = DateTimeOffset.UtcNow,
                        ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                        Email = "c@b.co",
                        Provider = BiometricProviders.Kyverum,
                        ValidationCount = 6,
                        ResendCount = 1,
                        Attempts = 3,
                        MaxAttempts = 3,
                        RondasMaximasAplicables = 5,
                    },
                ],
                1));
        _repo.ListBiometricValidationsForPersonAlertScanAsync(
                tenantId, Arg.Any<IReadOnlyCollection<(string, string)>>(), 30, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var (result, error) = await new ListTenantBiometricPersonsHandler(_repo, _outbox, store)
            .HandleAsync(tenantId, ct: TestContext.Current.CancellationToken);

        error.Should().BeNull();
        result!.Persons[0].Rondas.Should().Be(4, "el cupo junta las validaciones no aprobadas de la persona");
        result.Persons[0].RondasMaximas.Should().Be(5, "se muestra el tope congelado en la validación, no el configurador de hoy");
    }

    /// <summary>
    /// HU #11505 (AC1) — el valor del listado agrupado coincide con el que expone el endpoint de
    /// DETALLE para esa misma validación. El detalle (<c>BiometricaCommand.ToDto</c>) construye
    /// <c>BiometricValidationDto.Intentos/MaxIntentos</c> leyendo <c>v.Attempts</c>/<c>v.MaxAttempts</c>
    /// directamente de la entidad (ver BiometricaCommand.cs) — la misma fuente que esta proyección debe
    /// usar para que ambas vistas nunca diverjan.
    /// </summary>
    [Fact]
    public async Task Intentos_coincide_con_el_que_muestra_el_detalle_para_la_misma_validacion()
    {
        var tenantId = Guid.NewGuid();
        var validation = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            DocumentType = "CC",
            DocumentNumber = "555",
            Name = "Diego",
            Email = "d@b.co",
            Status = BiometricEstados.EnProceso,
            TokenHash = "h",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            CreatedAt = DateTimeOffset.UtcNow,
            Attempts = 3,
            MaxAttempts = 5,
        };

        // Equivalente a lo que expondría el detalle para esta misma validación (mismos campos de origen).
        var detalleIntentos = validation.Attempts;
        var detalleMaxIntentos = validation.MaxAttempts;

        _repo.ListBiometricValidationsGroupedByPersonAsync(
                OnlyTenant(tenantId), 0, 20, Arg.Any<BiometricPersonGroupFilter?>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns((
                (IReadOnlyList<BiometricPersonGroupProjection>)
                [
                    new BiometricPersonGroupProjection
                    {
                        TenantId = tenantId,
                        LatestValidationId = validation.Id,
                        DocumentType = validation.DocumentType,
                        DocumentNumber = validation.DocumentNumber,
                        DocumentTypeNorm = "CC",
                        DocumentNumberNorm = "555",
                        Name = validation.Name,
                        Status = validation.Status,
                        CreatedAt = validation.CreatedAt,
                        ExpiresAt = validation.ExpiresAt,
                        Email = validation.Email,
                        Provider = validation.Provider,
                        ValidationCount = 1,
                        ResendCount = validation.ResendCount,
                        Attempts = validation.Attempts,
                        MaxAttempts = validation.MaxAttempts,
                    },
                ],
                1));

        _repo.ListBiometricValidationsForPersonAlertScanAsync(
                tenantId, Arg.Any<IReadOnlyCollection<(string, string)>>(), 30, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var (result, error) = await Handler().HandleAsync(tenantId, ct: TestContext.Current.CancellationToken);

        error.Should().BeNull();
        // Bug #14720 — la lista y el detalle leen los mismos intentos del enlace. Las rondas van aparte.
        result!.Persons[0].Intentos.Should().Be(detalleIntentos);
        result.Persons[0].MaxIntentos.Should().Be(detalleMaxIntentos);
        result.Persons[0].Rondas.Should().Be(1 + validation.ResendCount);
        result.Persons[0].RondasMaximas.Should().Be(3);
    }
    /// <summary>
    /// Búsqueda por número de radicado en la grilla agrupada: el término llega al repositorio recortado y en
    /// mayúsculas (el radicado es FT[1-9]-dígitos) y, solo con él, el filtro cuenta como activo — así los KPIs y
    /// la página se calculan sobre el mismo subconjunto.
    /// </summary>
    [Fact]
    public async Task Radicado_llega_al_repositorio_recortado_en_mayusculas_y_activa_el_filtro()
    {
        var tenantId = Guid.NewGuid();
        _repo.ListBiometricValidationsGroupedByPersonAsync(
                Arg.Any<TenantScope>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<BiometricPersonGroupFilter?>(),
                Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(((IReadOnlyList<BiometricPersonGroupProjection>)[], 0));

        var (_, error) = await Handler().HandleAsync(
            tenantId,
            new TenantBiometricPersonListQuery(ReferenceNumber: "  ft1-0001234 "),
            TestContext.Current.CancellationToken);

        error.Should().BeNull();
        await _repo.Received(1).ListBiometricValidationsGroupedByPersonAsync(
            OnlyTenant(tenantId), 0, 20,
            Arg.Is<BiometricPersonGroupFilter?>(f => f != null && f.ReferenceNumber == "FT1-0001234"),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _repo.Received(1).CountBiometricPersonsByEstadoAsync(
            OnlyTenant(tenantId),
            Arg.Is<BiometricPersonGroupFilter?>(f => f != null && f.ReferenceNumber == "FT1-0001234"),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Radicado_en_blanco_no_activa_el_filtro()
    {
        var filter = new TenantBiometricPersonListQuery(ReferenceNumber: "   ").ToFilter();

        filter.ReferenceNumber.Should().BeNull();
        filter.HasActiveFilters.Should().BeFalse();
    }
}
