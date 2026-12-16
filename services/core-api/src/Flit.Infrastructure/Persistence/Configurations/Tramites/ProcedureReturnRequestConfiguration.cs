using Flit.Tramites.Domain.ReturnRequests;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

/// <summary>
/// HU #15120 — mapeo EF de <c>tramites.procedure_return_requests</c>. DDL gestionado por migración
/// SQL cruda (<c>189-HU15120-procedure-return-requests.sql</c>): CHECKs, índice único global,
/// RLS y triggers los fija ese script, no EF (mismo patrón que
/// <c>ProcedureRevocationRequestConfiguration</c>). La tabla se excluye de las migraciones EF
/// (<c>ExcludeFromMigrations</c>) pero el modelo la conoce para las consultas LINQ.
/// </summary>
internal sealed class ProcedureReturnRequestConfiguration : IEntityTypeConfiguration<ProcedureReturnRequest>
{
    public void Configure(EntityTypeBuilder<ProcedureReturnRequest> builder)
    {
        builder.ToTable("procedure_return_requests", SchemaNames.Tramites, t =>
        {
            t.ExcludeFromMigrations();
            t.HasTrigger("tr_procedure_return_requests_row_version");
            t.HasTrigger("tr_procedure_return_requests_audit");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(x => x.OriginState).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired()
            .HasDefaultValue(ProcedureReturnRequestStatus.Pendiente);
        builder.Property(x => x.RequesterObservations).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.RequestedByName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.RequestedAt).IsRequired();
        builder.Property(x => x.DecisionObservations).HasMaxLength(1000);
        builder.Property(x => x.DecidedByName).HasMaxLength(150);
        builder.Property(x => x.RowVersion).HasDefaultValue(0L).IsConcurrencyToken();

        // Consumo principal: buscar la solicitud por tenant + trámite (gate + decisión).
        builder.HasIndex(x => new { x.TenantId, x.ProcedureInstanceId })
            .HasDatabaseName("ix_procedure_return_requests_tenant_instance");

        // AC1/AC2/AC3: unicidad global — una sola fila por procedure_instance_id, para siempre.
        // El índice REAL vive en el DDL crudo; aquí solo se documenta la intención en el modelo EF
        // (ExcludeFromMigrations impide que EF emita DDL para esta tabla).
        builder.HasIndex(x => x.ProcedureInstanceId)
            .IsUnique()
            .HasDatabaseName("uq_procedure_return_requests_per_instance");
    }
}
