using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Iruc.Api.Persistence;

internal sealed class PrecioBaseConfiguration : IEntityTypeConfiguration<PrecioBase>
{
    public void Configure(EntityTypeBuilder<PrecioBase> b)
    {
        b.ToTable("base_prices", IrucDb.Schema, t => t.HasCheckConstraint("ck_base_prices_amount", "amount >= 0"));
        b.HasKey(x => x.Id).HasName("pk_base_prices");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.Valor).HasColumnName("amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.Moneda).HasColumnName("currency").HasMaxLength(3).IsFixedLength().IsRequired();
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at");
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200);
        b.Property<uint>("row_version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        b.HasIndex(x => x.ServicioId).IsUnique().HasDatabaseName("uq_base_prices_service_id");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_base_prices_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PlanServicioConfiguration : IEntityTypeConfiguration<PlanServicio>
{
    public void Configure(EntityTypeBuilder<PlanServicio> b)
    {
        b.ToTable("service_plans", IrucDb.Schema, t =>
        {
            t.HasCheckConstraint("ck_service_plans_amount", "amount >= 0");
            t.HasCheckConstraint("ck_service_plans_quota", "quota > 0");
            t.HasCheckConstraint("ck_service_plans_status", "status IN ('Activo','Inactivo')");
        });
        b.HasKey(x => x.Id).HasName("pk_service_plans");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.Codigo).HasColumnName("code").HasMaxLength(30).IsRequired();
        b.Property(x => x.Nombre).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.Cupos).HasColumnName("quota").IsRequired();
        b.Property(x => x.Precio).HasColumnName("amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.Moneda).HasColumnName("currency").HasMaxLength(3).IsFixedLength().IsRequired();
        b.Property(x => x.Estado).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at");
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200);
        b.Property<uint>("row_version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        b.HasIndex(x => new { x.ServicioId, x.Codigo }).IsUnique().HasDatabaseName("uq_service_plans_service_id_code");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_service_plans_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HistorialPrecioConfiguration : IEntityTypeConfiguration<HistorialPrecio>
{
    public void Configure(EntityTypeBuilder<HistorialPrecio> b)
    {
        b.ToTable("price_history", IrucDb.Schema);
        b.HasKey(x => x.Id).HasName("pk_price_history");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.PlanId).HasColumnName("plan_id");
        b.Property(x => x.ValorAnterior).HasColumnName("previous_amount").HasColumnType("numeric(15,2)");
        b.Property(x => x.ValorNuevo).HasColumnName("new_amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.CambiadoPor).HasColumnName("changed_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.CambiadoEn).HasColumnName("changed_at").IsRequired();
        b.HasIndex(x => new { x.ServicioId, x.CambiadoEn }).HasDatabaseName("ix_price_history_service_id_changed_at");
        b.HasIndex(x => x.PlanId).HasDatabaseName("ix_price_history_plan_id");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_price_history_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PlanServicio>().WithMany()
            .HasForeignKey(x => x.PlanId)
            .HasConstraintName("fk_price_history_service_plans")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CompraCuposConfiguration : IEntityTypeConfiguration<CompraCupos>
{
    public void Configure(EntityTypeBuilder<CompraCupos> b)
    {
        b.ToTable("quota_purchases", IrucDb.Schema, t =>
        {
            t.HasCheckConstraint("ck_quota_purchases_amount", "paid_amount >= 0");
            t.HasCheckConstraint("ck_quota_purchases_quota", "quota > 0");
        });
        b.HasKey(x => x.Id).HasName("pk_quota_purchases");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.PlanId).HasColumnName("plan_id").IsRequired();
        b.Property(x => x.Cupos).HasColumnName("quota").IsRequired();
        b.Property(x => x.PrecioPagado).HasColumnName("paid_amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.Moneda).HasColumnName("currency").HasMaxLength(3).IsFixedLength().IsRequired();
        b.Property(x => x.CompradoEn).HasColumnName("purchased_at").IsRequired();
        b.Property(x => x.CompradoPor).HasColumnName("purchased_by").HasMaxLength(200).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.ServicioId }).HasDatabaseName("ix_quota_purchases_tenant_id_service_id");
        b.HasIndex(x => x.ServicioId).HasDatabaseName("ix_quota_purchases_service_id");
        b.HasIndex(x => x.PlanId).HasDatabaseName("ix_quota_purchases_plan_id");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_quota_purchases_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PlanServicio>().WithMany()
            .HasForeignKey(x => x.PlanId)
            .HasConstraintName("fk_quota_purchases_service_plans")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
