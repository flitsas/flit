using Flit.Flotas.Api.Modulos.Flota;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Persistence.Configuraciones;

internal sealed class VehiculoConfiguracion : IEntityTypeConfiguration<Vehiculo>
{
    public void Configure(EntityTypeBuilder<Vehiculo> b)
    {
        b.ToTable("vehiculos", t =>
        {
            t.HasCheckConstraint("ck_vehiculos_origen", "origen IN ('manual','nit')");
            t.HasCheckConstraint("ck_vehiculos_documentos_origen", "documentos_origen IS NULL OR documentos_origen IN ('empresa','plataforma')");
            t.HasCheckConstraint("ck_vehiculos_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
            t.HasCheckConstraint("ck_vehiculos_documentos_resultado", "documentos_resultado IS NULL OR documentos_resultado IN ('ok','otro_propietario','sin_datos')");
            t.HasCheckConstraint("ck_vehiculos_vin", "vin IS NULL OR vin ~ '^[A-HJ-NPR-Z0-9]{17}$'");
            t.HasCheckConstraint("ck_vehiculos_estado_activo", "estado_activo IN ('activo','por_aclarar','vendido','traspasado','baja')");
            t.HasCheckConstraint("ck_vehiculos_valor_activo", "valor_activo IS NULL OR valor_activo >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(8).IsRequired();
        b.Property(x => x.Origen).HasColumnName("origen").HasMaxLength(10).IsRequired();
        b.Property(x => x.SoatVence).HasColumnName("soat_vence");
        b.Property(x => x.RtmVence).HasColumnName("rtm_vence");
        b.Property(x => x.DocumentosAt).HasColumnName("documentos_at");
        b.Property(x => x.DocumentosOrigen).HasColumnName("documentos_origen").HasMaxLength(12);
        b.Property(x => x.DocumentosResultado).HasColumnName("documentos_resultado").HasMaxLength(16);
        b.Property(x => x.Marca).HasColumnName("marca").HasMaxLength(40);
        b.Property(x => x.Linea).HasColumnName("linea").HasMaxLength(60);
        b.Property(x => x.Vin).HasColumnName("vin").HasMaxLength(17);
        b.Property(x => x.Entregado).HasColumnName("entregado");
        b.Property(x => x.ValorActivo).HasColumnName("valor_activo").HasPrecision(14, 2);
        b.Property(x => x.EstadoActivo).HasColumnName("estado_activo").HasMaxLength(12).IsRequired().HasDefaultValue("activo");
        b.Property(x => x.EstadoNota).HasColumnName("estado_nota").HasMaxLength(300);
        b.Property(x => x.EstadoDesde).HasColumnName("estado_desde");
        b.Property(x => x.EstadoAt).HasColumnName("estado_at");
        b.Property(x => x.EstadoPor).HasColumnName("estado_por");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("creado_por").IsRequired();
        b.HasIndex(x => new { x.TenantId, x.EstadoActivo }).HasDatabaseName("ix_vehiculos_empresa_estado");
        b.HasIndex(x => new { x.TenantId, x.Placa }).IsUnique().HasDatabaseName("ux_vehiculos_empresa_placa");
        b.HasIndex(x => new { x.TenantId, x.SoatVence }).HasDatabaseName("ix_vehiculos_empresa_soat");
        b.HasIndex(x => new { x.TenantId, x.RtmVence }).HasDatabaseName("ix_vehiculos_empresa_rtm");
    }
}

internal sealed class AuditoriaFlotaConfiguracion : IEntityTypeConfiguration<AuditoriaFlota>
{
    public void Configure(EntityTypeBuilder<AuditoriaFlota> b)
    {
        b.ToTable("auditoria");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.UsuarioId).HasColumnName("usuario_id").IsRequired();
        b.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(60).IsRequired();
        b.Property(x => x.Detalle).HasColumnName("detalle").HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Fecha).HasColumnName("fecha").IsRequired();
        b.HasIndex(x => new { x.TenantId, x.Fecha }).HasDatabaseName("ix_auditoria_empresa_fecha");
    }
}
