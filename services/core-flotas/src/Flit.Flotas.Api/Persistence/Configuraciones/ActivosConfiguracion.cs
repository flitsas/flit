using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Flota;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Persistence.Configuraciones;

internal sealed class SiniestroConfiguracion : IEntityTypeConfiguration<Siniestro>
{
    public void Configure(EntityTypeBuilder<Siniestro> b)
    {
        b.ToTable("siniestros", t =>
        {
            t.HasCheckConstraint("ck_siniestros_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
            t.HasCheckConstraint("ck_siniestros_tipo", "tipo IN ('solo_danos','heridos_leves','heridos_graves','fatalidad','hurto','otro')");
            t.HasCheckConstraint("ck_siniestros_heridos", "heridos BETWEEN 0 AND 500 AND fallecidos BETWEEN 0 AND 500");
            t.HasCheckConstraint("ck_siniestros_reclamo", "reclamo IN ('sin_reclamo','en_tramite','pagado','negado')");
            t.HasCheckConstraint("ck_siniestros_origen", "origen IN ('locatario','aseguradora','empresa')");
            t.HasCheckConstraint("ck_siniestros_valores", "costo_directo >= 0 AND costo_indirecto >= 0 AND indemnizado >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(8).IsRequired();
        b.Property(x => x.Ocurrido).HasColumnName("ocurrido");
        b.Property(x => x.Municipio).HasColumnName("municipio").HasMaxLength(80);
        b.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(20).IsRequired();
        b.Property(x => x.Heridos).HasColumnName("heridos");
        b.Property(x => x.Fallecidos).HasColumnName("fallecidos");
        b.Property(x => x.Laboral).HasColumnName("laboral");
        b.Property(x => x.Conductor).HasColumnName("conductor").HasMaxLength(20);
        b.Property(x => x.CostoDirecto).HasColumnName("costo_directo").HasPrecision(14, 2);
        b.Property(x => x.CostoIndirecto).HasColumnName("costo_indirecto").HasPrecision(14, 2);
        b.Property(x => x.Indemnizado).HasColumnName("indemnizado").HasPrecision(14, 2);
        b.Property(x => x.Reclamo).HasColumnName("reclamo").HasMaxLength(12).IsRequired();
        b.Property(x => x.Origen).HasColumnName("origen").HasMaxLength(12).IsRequired();
        b.Property(x => x.Nota).HasColumnName("nota").HasMaxLength(300);
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.Property(x => x.CreadoPor).HasColumnName("creado_por");
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Ocurrido }).HasDatabaseName("ix_siniestros_empresa_placa");
    }
}

internal sealed class MantenimientoConfiguracion : IEntityTypeConfiguration<Mantenimiento>
{
    public void Configure(EntityTypeBuilder<Mantenimiento> b)
    {
        b.ToTable("mantenimientos", t =>
        {
            t.HasCheckConstraint("ck_mantenimientos_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
            t.HasCheckConstraint("ck_mantenimientos_tipo", "tipo IN ('preventivo','correctivo')");
            t.HasCheckConstraint("ck_mantenimientos_km", "kilometraje IS NULL OR kilometraje BETWEEN 0 AND 5000000");
            t.HasCheckConstraint("ck_mantenimientos_origen", "origen IN ('empresa','archivo','api')");
            t.HasCheckConstraint("ck_mantenimientos_costo", "costo IS NULL OR costo >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(8).IsRequired();
        b.Property(x => x.Fecha).HasColumnName("fecha");
        b.Property(x => x.Kilometraje).HasColumnName("kilometraje");
        b.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(12).IsRequired();
        b.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(300).IsRequired();
        b.Property(x => x.Taller).HasColumnName("taller").HasMaxLength(80);
        b.Property(x => x.Costo).HasColumnName("costo").HasPrecision(14, 2);
        b.Property(x => x.Origen).HasColumnName("origen").HasMaxLength(10).IsRequired();
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.Property(x => x.CreadoPor).HasColumnName("creado_por");
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Fecha }).HasDatabaseName("ix_mantenimientos_empresa_placa");
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Fecha, x.Tipo, x.Descripcion }).IsUnique().HasDatabaseName("ux_mantenimientos_fila");
    }
}

internal sealed class LecturaOdometroConfiguracion : IEntityTypeConfiguration<LecturaOdometro>
{
    public void Configure(EntityTypeBuilder<LecturaOdometro> b)
    {
        b.ToTable("lecturas_odometro", t =>
        {
            t.HasCheckConstraint("ck_lecturas_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
            t.HasCheckConstraint("ck_lecturas_km", "kilometraje BETWEEN 0 AND 5000000");
            t.HasCheckConstraint("ck_lecturas_origen", "origen IN ('empresa','archivo','mantenimiento','api')");
        });
        b.HasKey(x => new { x.TenantId, x.Placa, x.Leido });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(8);
        b.Property(x => x.Leido).HasColumnName("leido");
        b.Property(x => x.Kilometraje).HasColumnName("kilometraje");
        b.Property(x => x.Origen).HasColumnName("origen").HasMaxLength(14).IsRequired();
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
    }
}
