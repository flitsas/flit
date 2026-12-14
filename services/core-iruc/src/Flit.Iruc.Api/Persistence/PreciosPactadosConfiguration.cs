using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Iruc.Api.Persistence;

internal sealed class PrecioPactadoConfiguration : IEntityTypeConfiguration<PrecioPactado>
{
    public void Configure(EntityTypeBuilder<PrecioPactado> b)
    {
        b.ToTable("customer_prices", IrucDb.Schema, t => t.HasCheckConstraint("ck_customer_prices_amount", "amount >= 0"));
        b.HasKey(x => x.Id).HasName("pk_customer_prices");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.PlanId).HasColumnName("plan_id");
        b.Property(x => x.Valor).HasColumnName("amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.Moneda).HasColumnName("currency").HasMaxLength(3).IsFixedLength().IsRequired();
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at");
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200);
        b.Property<uint>("row_version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

        // Un pactado por (cliente, servicio, plan); plan_id nulo no cuenta como distinto en un índice normal, por eso dos filtrados.
        b.HasIndex(x => new { x.TenantId, x.ServicioId }).IsUnique().HasFilter("plan_id IS NULL").HasDatabaseName("uq_customer_prices_tenant_id_service_id");
        b.HasIndex(x => new { x.TenantId, x.ServicioId, x.PlanId }).IsUnique().HasFilter("plan_id IS NOT NULL").HasDatabaseName("uq_customer_prices_tenant_id_service_id_plan_id");
        b.HasIndex(x => x.ServicioId).HasDatabaseName("ix_customer_prices_service_id");
        b.HasIndex(x => x.PlanId).HasDatabaseName("ix_customer_prices_plan_id");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_customer_prices_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PlanServicio>().WithMany()
            .HasForeignKey(x => x.PlanId)
            .HasConstraintName("fk_customer_prices_service_plans")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HistorialPrecioPactadoConfiguration : IEntityTypeConfiguration<HistorialPrecioPactado>
{
    public void Configure(EntityTypeBuilder<HistorialPrecioPactado> b)
    {
        b.ToTable("customer_price_history", IrucDb.Schema);
        b.HasKey(x => x.Id).HasName("pk_customer_price_history");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.PlanId).HasColumnName("plan_id");
        b.Property(x => x.ValorAnterior).HasColumnName("previous_amount").HasColumnType("numeric(15,2)");
        b.Property(x => x.ValorNuevo).HasColumnName("new_amount").HasColumnType("numeric(15,2)");
        b.Property(x => x.CambiadoPor).HasColumnName("changed_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.CambiadoEn).HasColumnName("changed_at").IsRequired();
        b.HasIndex(x => new { x.TenantId, x.ServicioId, x.CambiadoEn }).HasDatabaseName("ix_customer_price_history_tenant_id_service_id_changed_at");
        b.HasIndex(x => x.ServicioId).HasDatabaseName("ix_customer_price_history_service_id");
        b.HasIndex(x => x.PlanId).HasDatabaseName("ix_customer_price_history_plan_id");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_customer_price_history_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PlanServicio>().WithMany()
            .HasForeignKey(x => x.PlanId)
            .HasConstraintName("fk_customer_price_history_service_plans")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
