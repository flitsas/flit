using Flit.Flotas.Api.Modulos.Contratos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Persistence.Configuraciones;

internal sealed class ContratoConfiguracion : IEntityTypeConfiguration<Contrato>
{
    public void Configure(EntityTypeBuilder<Contrato> b)
    {
        b.ToTable("contratos", t =>
        {
            t.HasCheckConstraint("ck_contratos_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
            t.HasCheckConstraint("ck_contratos_referencia", "length(referencia) BETWEEN 1 AND 40");
            t.HasCheckConstraint("ck_contratos_fechas", "hasta IS NULL OR hasta >= desde");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(8).IsRequired();
        b.Property(x => x.Referencia).HasColumnName("referencia").HasMaxLength(40).IsRequired();
        b.Property(x => x.Desde).HasColumnName("desde");
        b.Property(x => x.Hasta).HasColumnName("hasta");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Referencia }).IsUnique().HasDatabaseName("ux_contratos_empresa_placa_referencia");
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Desde }).HasDatabaseName("ix_contratos_empresa_placa");
    }
}

internal sealed class RecobroConfiguracion : IEntityTypeConfiguration<Recobro>
{
    public void Configure(EntityTypeBuilder<Recobro> b)
    {
        b.ToTable("recobros", t =>
        {
            t.HasCheckConstraint("ck_recobros_estado", "estado IN ('cobrado','recuperado','no_aplica')");
            t.HasCheckConstraint("ck_recobros_nota", "nota IS NULL OR length(nota) <= 300");
        });
        b.HasKey(x => new { x.TenantId, x.Numero });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Numero).HasColumnName("numero").HasMaxLength(40);
        b.Property(x => x.Estado).HasColumnName("estado").HasMaxLength(12).IsRequired();
        b.Property(x => x.Nota).HasColumnName("nota").HasMaxLength(300);
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
        b.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
    }
}
