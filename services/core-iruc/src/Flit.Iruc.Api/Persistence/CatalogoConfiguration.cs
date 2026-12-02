using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Iruc.Api.Persistence;

internal sealed class ProveedorConfiguration : IEntityTypeConfiguration<Proveedor>
{
    public void Configure(EntityTypeBuilder<Proveedor> b)
    {
        b.ToTable("providers", IrucDb.Schema);
        b.HasKey(x => x.Id).HasName("pk_providers");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Nombre).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.UrlBase).HasColumnName("base_url").HasMaxLength(500).IsRequired();
        b.Property(x => x.TipoAutenticacion).HasColumnName("auth_type").HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.ReferenciaSecreto).HasColumnName("secret_ref").HasMaxLength(200);
        b.Property(x => x.CredencialCifrada).HasColumnName("credential_enc").HasColumnType("bytea");
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at");
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200);
        b.Property<uint>("row_version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        b.HasIndex(x => x.Nombre).IsUnique().HasDatabaseName("uq_providers_name");
    }
}

internal sealed class ServicioCatalogoConfiguration : IEntityTypeConfiguration<ServicioCatalogo>
{
    public void Configure(EntityTypeBuilder<ServicioCatalogo> b)
    {
        b.ToTable("catalog_services", IrucDb.Schema, t =>
            t.HasCheckConstraint("ck_catalog_services_status", "status IN ('Activo','Inactivo')"));
        b.HasKey(x => x.Id).HasName("pk_catalog_services");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Codigo).HasColumnName("code").HasMaxLength(50).IsRequired();
        b.Property(x => x.Nombre).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.Categoria).HasColumnName("category").HasMaxLength(100).IsRequired();
        b.Property(x => x.Estado).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.ProveedorId).HasColumnName("provider_id").IsRequired();
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at");
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200);
        b.Property<uint>("row_version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

        b.HasIndex(x => x.Codigo).IsUnique().HasDatabaseName("uq_catalog_services_code");
        b.HasIndex(x => x.ProveedorId).HasDatabaseName("ix_catalog_services_provider_id");
        b.HasOne(x => x.Proveedor).WithMany()
            .HasForeignKey(x => x.ProveedorId)
            .HasConstraintName("fk_catalog_services_providers")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
