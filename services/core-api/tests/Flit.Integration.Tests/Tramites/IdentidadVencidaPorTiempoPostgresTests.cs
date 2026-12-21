using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// Identidad vencida por tiempo: las consultas del repositorio se traducen y filtran igual en PostgreSQL real que en la
/// regla de dominio (salida de borrador dentro de la vigencia, documento del actor).
/// </summary>
/// <remarks>Datos ficticios (documento 9000000xxx).</remarks>
public sealed class IdentidadVencidaPorTiempoPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid Company = new("b2000000-0000-7000-8000-0000000000f7");
    private static readonly Guid Person = new("0199c200-0000-7000-8000-0000000000f7");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task LasConsultasDeVencidasPorTiempoFiltranPorDocumentoYSalida()
    {
        await using (var ctx = NewContext())
        {
            ctx.Tenants.Add(TenantSeed.New(Company, "IT-CIA-F7", false, null));
            await ctx.SaveChangesAsync(Ct);
        }

        await using (var cn = await Fixture.OpenConnectionAsync())
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO tramites.persons (id, tenant_id, document_type, document_number, full_name, email, created_at)
                VALUES (@p, @t, 'CC', '9000000917', 'Persona de prueba', 'p@flit.test', now());
                INSERT INTO tramites.procedure_instance_biometric_validations
                  (id, tenant_id, person_id, name, document_type, document_number, email, status, provider, approval_origin,
                   token_hash, expires_at, created_at, validated_at, valid_until)
                VALUES (@v, @t, @p, 'Persona', 'CC', '9000000917', 'p@flit.test', 'aprobado', 'kyverum', 'automatica',
                        @h, now() - interval '59 days', now() - interval '61 days', now() - interval '60 days',
                        now() - interval '30 days');
                """,
                cn);
            cmd.Parameters.AddWithValue("p", Person);
            cmd.Parameters.AddWithValue("t", Company);
            cmd.Parameters.AddWithValue("v", Guid.NewGuid());
            cmd.Parameters.AddWithValue("h", Guid.NewGuid().ToString("N"));
            await cmd.ExecuteNonQueryAsync(Ct);
        }

        var now = DateTimeOffset.UtcNow;
        await using var read = NewContext();
        var repo = new ProcedureInstanceRepository(read);

        var keys = await repo.ListVencidasPorTiempoKeysAsync([Company], ["9000000917"], now, Ct);
        keys.Should().ContainKey(BiometricRules.IdentidadKey(Company, "CC", "9000000917"));
        keys.Values.Single().Should().ContainSingle(i => i.PorTiempo);
        (await repo.ListVencidasPorTiempoKeysAsync([Company], ["9000000000"], now, Ct)).Should().BeEmpty();

        (await repo.FindProtegidaPorVencimientoManualAsync(Company, "CC", "9000000917", now, now.AddDays(-50), Ct))
            .Should().NotBeNull();
        (await repo.FindProtegidaPorVencimientoManualAsync(Company, "CC", "9000000917", now, now.AddDays(-10), Ct))
            .Should().BeNull();
        (await repo.FindProtegidaPorVencimientoManualAsync(Company, "CC", "9000000917", now, null, Ct))
            .Should().BeNull();

        (await repo.FindFirmaDeAprobadoAsync(Company, "CC", "9000000917", now, now.AddDays(-70), now.AddDays(-45), Ct))
            .Should().NotBeNull();
        (await repo.FindFirmaDeAprobadoAsync(Company, "CC", "9000000917", now, now.AddDays(-70), now.AddDays(-65), Ct))
            .Should().BeNull();
        (await repo.GetAprobacionAtAsync(Guid.NewGuid(), Company, Ct)).Should().BeNull();
        (await repo.ListAprobacionesAsync([Company], [Guid.NewGuid()], Ct)).Should().BeEmpty();
    }
}
