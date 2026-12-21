using Flit.Iruc.Api.Catalogo;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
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
    private static readonly System.Text.Json.JsonSerializerOptions JsonParametros = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>Filas anteriores a la columna no tienen una lista JSON: se leen como «sin parámetros», no como error.</summary>
    private static List<CampoMapeo> LeerMapeo(string texto) =>
        texto.TrimStart().StartsWith('[')
            ? System.Text.Json.JsonSerializer.Deserialize<List<CampoMapeo>>(texto, JsonParametros) ?? new List<CampoMapeo>()
            : new List<CampoMapeo>();

    private static List<ParametroServicio> LeerParametros(string texto) =>
        texto.TrimStart().StartsWith('[')
            ? System.Text.Json.JsonSerializer.Deserialize<List<ParametroServicio>>(texto, JsonParametros) ?? new List<ParametroServicio>()
            : new List<ParametroServicio>();

    public void Configure(EntityTypeBuilder<ServicioCatalogo> b)
    {
        b.ToTable("catalog_services", IrucDb.Schema, t =>
        {
            t.HasCheckConstraint("ck_catalog_services_status", "status IN ('Activo','Inactivo')");
            t.HasCheckConstraint("ck_catalog_services_contrato_origen", "contrato_origen IS NULL OR contrato_origen IN ('teorico','probado')");
        });
        b.HasKey(x => x.Id).HasName("pk_catalog_services");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Codigo).HasColumnName("code").HasMaxLength(50).IsRequired();
        b.Property(x => x.Nombre).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.Categoria).HasColumnName("category").HasMaxLength(100).IsRequired();
        b.Property(x => x.Estado).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(x => x.ProveedorId).HasColumnName("provider_id").IsRequired();
        b.Property(x => x.Parametros).HasColumnName("parameters").HasColumnType("jsonb").IsRequired()
            .HasConversion(
                v => System.Text.Json.JsonSerializer.Serialize(v, JsonParametros),
                s => LeerParametros(s),
                new ValueComparer<IReadOnlyList<ParametroServicio>>(
                    (x, y) => System.Text.Json.JsonSerializer.Serialize(x, JsonParametros) == System.Text.Json.JsonSerializer.Serialize(y, JsonParametros),
                    v => System.Text.Json.JsonSerializer.Serialize(v, JsonParametros).GetHashCode(),
                    v => v.ToList()));
        b.Property(x => x.Url).HasColumnName("url").HasMaxLength(500);
        b.Property(x => x.Metodo).HasColumnName("method").HasMaxLength(10);
        b.Property(x => x.Mapeo).HasColumnName("response_map").HasColumnType("jsonb").IsRequired()
            .HasConversion(
                v => System.Text.Json.JsonSerializer.Serialize(v, JsonParametros),
                s => LeerMapeo(s),
                new ValueComparer<IReadOnlyList<CampoMapeo>>(
                    (x, y) => System.Text.Json.JsonSerializer.Serialize(x, JsonParametros) == System.Text.Json.JsonSerializer.Serialize(y, JsonParametros),
                    v => System.Text.Json.JsonSerializer.Serialize(v, JsonParametros).GetHashCode(),
                    v => v.ToList()));
        b.Property(x => x.Contrato).HasColumnName("contrato").HasColumnType("jsonb");
        b.Property(x => x.ContratoOrigen).HasColumnName("contrato_origen").HasMaxLength(20)
            .HasConversion(v => v == null ? null : v.Value.ToString().ToLowerInvariant(),
                s => s == null ? null : Enum.Parse<OrigenContrato>(s, true));
        b.Property(x => x.ContratoProbadoEn).HasColumnName("contrato_probado_en");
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
