using Flit.Analytics.Application.CompanyQueries;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Queries.Domain;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// Bug #15233 contra PostgreSQL real: la columna del organismo de un borrador sigue al field_value (con los
/// triggers que suben row_version) y la reparación de datos es acotada e idempotente. Datos sintéticos.
/// </summary>
public sealed class Bug15233OtColumnaPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid OtA = Guid.Parse("15233000-0000-0000-0000-00000000000a");
    private static readonly Guid OtB = Guid.Parse("15233000-0000-0000-0000-00000000000b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task CambiarElOrganismoVariasVecesEnElMismoContexto_LaColumnaYElReporteSiguenAlCampo()
    {
        var id = await CrearAsync(await TipoAsync());

        await using (var ctx = NewContext())
        {
            var handler = new PatchFieldValuesHandler(new ProcedureInstanceRepository(ctx));
            foreach (var (ot, vin) in new[] { (OtA, "9BWZZZTEST0015233"), (OtB, "9BWZZZTEST0015234") })
            {
                // El VIN va en el mismo patch: su trigger de denormalización sube row_version a la vez.
                var (_, error) = await handler.HandleAsync(id, HierarchyScenario.C1, new PatchFieldValuesRequest(
                [
                    new FieldValueInput(null, "transit_office_id", ot.ToString(), null),
                    new FieldValueInput(null, "vin", vin, null),
                ]), Ct);
                error.Should().BeNull();
            }
        }

        (await ColumnaAsync(id)).Should().Be(OtB);

        await using var lectura = NewContext();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var reporte = await new CompanyQueryRepository(lectura).ExecuteAsync(
            HierarchyScenario.C1,
            new QueryRequest(
                new QueryDefinition(
                    new QueryDateFilter(CompanyQueryDateField.Creacion, QueryRangePreset.Personalizado, hoy.AddDays(-2), hoy.AddDays(1)),
                    [],
                    [CompanyQueryFieldCatalog.Radicado]),
                Page: 1,
                PageSize: 50),
            Ct);
        var fila = reporte.Filas.Should().ContainSingle(f => f.ProcedureInstanceId == id).Subject;
        fila.TransitOfficeId.Should().Be(OtB);
        fila.TransitOfficeName.Should().Be("OT B 15233");
    }

    [PostgresFact]
    public async Task LaReparacionSoloTocaBorradoresYAnuladosConOrganismoDelCatalogo_YEsIdempotente()
    {
        var tipo = await TipoAsync();
        var borradorVacio = await ConCampoAsync(tipo, "borrador", columna: null, campo: OtB.ToString());
        var borradorDistinto = await ConCampoAsync(tipo, "borrador", columna: OtA, campo: OtB.ToString());
        var anulado = await ConCampoAsync(tipo, "anulado", columna: OtA, campo: OtB.ToString().ToUpperInvariant());
        var anuladoRadicado = await ConCampoAsync(tipo, "anulado", columna: OtA, campo: OtB.ToString());
        await using (var ctx = NewContext())
        {
            await ctx.Database.ExecuteSqlAsync($"""
                INSERT INTO tramites.procedure_instance_status_history (tenant_id, procedure_instance_id, from_status, to_status)
                VALUES ({HierarchyScenario.C1}, {anuladoRadicado}, 'preparado', 'preasignacion')
                """, Ct);
        }
        var entregado = await ConCampoAsync(tipo, "entregado", columna: null, campo: OtB.ToString());
        var rechazado = await ConCampoAsync(tipo, "rechazado", columna: OtA, campo: OtB.ToString());
        var fueraDeCatalogo = await ConCampoAsync(tipo, "borrador", columna: OtA, campo: Guid.NewGuid().ToString());
        var basura = await ConCampoAsync(tipo, "borrador", columna: OtA, campo: "no-es-uuid");
        var soloActual = await CrearAsync(tipo);
        await using (var ctx = NewContext())
        {
            await new PatchFieldValuesHandler(new ProcedureInstanceRepository(ctx)).HandleAsync(
                soloActual, HierarchyScenario.C1,
                new PatchFieldValuesRequest([new FieldValueInput(null, "transit_office_actual_id", OtB.ToString(), null)]), Ct);
        }

        var sql = EmbeddedDdl.LoadUp("225-Bug15233-ot-columna-borradores.sql");
        await EjecutarAsync(sql);
        var auditadas = await AuditoriaAsync(borradorDistinto);
        await EjecutarAsync(sql);

        (await ColumnaAsync(borradorVacio)).Should().Be(OtB);
        (await ColumnaAsync(borradorDistinto)).Should().Be(OtB);
        (await ColumnaAsync(anulado)).Should().Be(OtB);
        (await ColumnaAsync(anuladoRadicado)).Should().Be(OtA, "ya lo había recibido un organismo");
        (await ColumnaAsync(entregado)).Should().BeNull();
        (await ColumnaAsync(rechazado)).Should().Be(OtA);
        (await ColumnaAsync(fueraDeCatalogo)).Should().Be(OtA);
        (await ColumnaAsync(basura)).Should().Be(OtA);
        (await ColumnaAsync(soloActual)).Should().BeNull();
        auditadas.Should().BeGreaterThan(0, "audit.audit_logs guarda el organismo anterior");
        (await AuditoriaAsync(borradorDistinto)).Should().Be(auditadas, "la segunda pasada no escribe");
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var ctx = NewContext();
        await using var tx = await ctx.Database.BeginTransactionAsync(Ct);
        await ctx.Database.ExecuteSqlRawAsync(sql, Ct);
        await tx.CommitAsync(Ct);
    }

    private async Task<int> AuditoriaAsync(Guid id)
    {
        await using var ctx = NewContext();
        var anterior = OtA.ToString();
        return await ctx.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM audit.audit_logs
             WHERE record_id = {id} AND action = 'U' AND old_data->>'transit_office_id' = {anterior}
            """).SingleAsync(Ct);
    }

    private async Task<Guid?> ColumnaAsync(Guid id)
    {
        await using var ctx = NewContext();
        return await ctx.ProcedureInstances.AsNoTracking().Where(p => p.Id == id).Select(p => p.TransitOfficeId).SingleAsync(Ct);
    }

    /// <summary>Borrador con el field_value y la columna pedidos, llevado luego al estado indicado.</summary>
    private async Task<Guid> ConCampoAsync(Guid tipo, string estado, Guid? columna, string campo)
    {
        var id = await CrearAsync(tipo);
        await using var ctx = NewContext();
        await ctx.Database.ExecuteSqlAsync($"""
            INSERT INTO tramites.procedure_instance_field_values
                (id, tenant_id, procedure_instance_id, field_key, value_text, source, created_at)
            VALUES (uuidv7(), {HierarchyScenario.C1}, {id}, 'transit_office_id', {campo}, 'user', now())
            """, Ct);
        await ctx.ProcedureInstances.Where(p => p.Id == id).ExecuteUpdateAsync(
            s => s.SetProperty(p => p.TransitOfficeId, columna).SetProperty(p => p.Status, estado), Ct);
        return id;
    }

    private async Task<Guid> CrearAsync(Guid tipo)
    {
        await using var ctx = NewContext();
        var (resultado, error) = await new CreateProcedureInstanceHandler(new ProcedureInstanceRepository(ctx), new ProcedureTypeRepository(ctx))
            .HandleAsync(
                new CreateProcedureInstanceRequest(
                    HierarchyScenario.C1, tipo, HierarchyScenario.UserOf(HierarchyScenario.C1), TransitOfficeId: null),
                Ct);
        error.Should().BeNull();
        return resultado!.Id;
    }

    private async Task<Guid> TipoAsync()
    {
        var tipo = await HierarchyScenario.SeedAsync(Fixture);
        await using var ctx = NewContext();
        await ctx.Database.ExecuteSqlAsync($"""
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code)
            VALUES ({OtA}, '9915233', 'OT A 15233', '99', '99001'), ({OtB}, '9915234', 'OT B 15233', '99', '99001')
            ON CONFLICT (id) DO NOTHING
            """, Ct);
        var fila = await ctx.ProcedureTypes.SingleAsync(t => t.Id == tipo.Id, Ct);
        fila.PublicationStatus = PublicationStatus.Published;
        fila.WizardEnabled = true;
        await ctx.SaveChangesAsync(Ct);
        return fila.Id;
    }
}
