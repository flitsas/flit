using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Iruc.Api.Persistence;

internal sealed class HabilitacionConfiguration : IEntityTypeConfiguration<Habilitacion>
{
    public void Configure(EntityTypeBuilder<Habilitacion> b)
    {
        b.ToTable("enablements", IrucDb.Schema, t =>
        {
            t.HasCheckConstraint("ck_enablements_quota", "quota_total > 0");
            t.HasCheckConstraint("ck_enablements_price", "unit_price > 0");
            t.HasCheckConstraint("ck_enablements_balance", "balance >= 0");
            t.HasCheckConstraint("ck_enablements_period", "period_end IS NULL OR period_end >= period_start");
            t.HasCheckConstraint("ck_enablements_econtrato_complete",
                "(econtrato_clave IS NULL AND econtrato_nombre IS NULL AND econtrato_tamano IS NULL AND econtrato_cargado_en IS NULL) " +
                "OR (econtrato_clave IS NOT NULL AND econtrato_nombre IS NOT NULL AND econtrato_tamano IS NOT NULL AND econtrato_cargado_en IS NOT NULL)");
            t.HasCheckConstraint("ck_enablements_econtrato_tamano", "econtrato_tamano IS NULL OR econtrato_tamano > 0");
            t.HasCheckConstraint("ck_enablements_econtrato_nombre", "econtrato_nombre IS NULL OR econtrato_nombre !~ '[/\\\\]'");
        });
        b.HasKey(x => x.Id).HasName("pk_enablements");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.NombreCliente).HasColumnName("customer_name").HasMaxLength(200).IsRequired();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.PrecioUnitario).HasColumnName("unit_price").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.CupoTotal).HasColumnName("quota_total").IsRequired();
        b.Property(x => x.SaldoAFavor).HasColumnName("balance").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.Ciclo).HasColumnName("cycle").IsRequired();
        b.Property(x => x.PeriodoInicio).HasColumnName("period_start").IsRequired();
        b.Property(x => x.PeriodoFin).HasColumnName("period_end");
        b.Property(x => x.Estado).HasColumnName("status").HasConversion<int>().IsRequired();
        b.Property(x => x.CorreoAvisos).HasColumnName("alert_email").HasMaxLength(320);
        b.Property(x => x.EcontratoClave).HasColumnName("econtrato_clave").HasMaxLength(300);
        b.Property(x => x.EcontratoNombre).HasColumnName("econtrato_nombre").HasMaxLength(255);
        b.Property(x => x.EcontratoTamano).HasColumnName("econtrato_tamano");
        b.Property(x => x.EcontratoCargadoEn).HasColumnName("econtrato_cargado_en");
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.CreadoPor).HasColumnName("created_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at");
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200);
        b.Property<uint>("row_version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        b.HasIndex(x => new { x.TenantId, x.ServicioId }).IsUnique().HasDatabaseName("uq_enablements_tenant_id_service_id");
        b.HasIndex(x => x.ServicioId).HasDatabaseName("ix_enablements_service_id");
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_enablements_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RecargaConfiguration : IEntityTypeConfiguration<Recarga>
{
    public void Configure(EntityTypeBuilder<Recarga> b)
    {
        b.ToTable("recharges", IrucDb.Schema, t =>
        {
            t.HasCheckConstraint("ck_recharges_amount", "paid_amount > 0");
            t.HasCheckConstraint("ck_recharges_quota", "quota >= 0");
        });
        b.HasKey(x => x.Id).HasName("pk_recharges");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.HabilitacionId).HasColumnName("enablement_id").IsRequired();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.ValorPagado).HasColumnName("paid_amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.PrecioUnitario).HasColumnName("unit_price").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.Cupos).HasColumnName("quota").IsRequired();
        b.Property(x => x.SaldoAnterior).HasColumnName("previous_balance").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.SaldoNuevo).HasColumnName("new_balance").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.RecargadoPor).HasColumnName("recharged_by").HasMaxLength(200).IsRequired();
        b.Property(x => x.RecargadoEn).HasColumnName("recharged_at").IsRequired();
        b.HasIndex(x => new { x.HabilitacionId, x.RecargadoEn }).HasDatabaseName("ix_recharges_enablement_id_recharged_at");
        b.HasOne<Habilitacion>().WithMany()
            .HasForeignKey(x => x.HabilitacionId)
            .HasConstraintName("fk_recharges_enablements")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AvisoRecargaConfiguration : IEntityTypeConfiguration<AvisoRecarga>
{
    public void Configure(EntityTypeBuilder<AvisoRecarga> b)
    {
        b.ToTable("avisos_recarga", IrucDb.Schema, t =>
        {
            t.HasComment("Aviso de recarga por destinatario (cola de la outbox). El correo solo se usa para este aviso; nunca en logs.");
            t.HasCheckConstraint("ck_avisos_recarga_estado", "estado IN (1, 2)");
            t.HasCheckConstraint("ck_avisos_recarga_intentos", "intentos >= 0");
        });
        b.HasKey(x => x.Id).HasName("pk_avisos_recarga");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.RecargaId).HasColumnName("recarga_id").IsRequired();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Destinatario).HasColumnName("destinatario").HasMaxLength(320).IsRequired();
        b.Property(x => x.Estado).HasColumnName("estado").HasConversion<int>().IsRequired();
        b.Property(x => x.Intentos).HasColumnName("intentos").IsRequired();
        b.Property(x => x.ProximoIntento).HasColumnName("proximo_intento_en").IsRequired();
        b.Property(x => x.UltimoError).HasColumnName("ultimo_error").HasMaxLength(200);
        b.Property(x => x.CreadoEn).HasColumnName("creado_en").IsRequired();
        b.Property(x => x.EnviadoEn).HasColumnName("enviado_en");
        // Un correo por recarga: el índice único también cubre la FK (recarga_id va primero).
        b.HasIndex(x => new { x.RecargaId, x.Destinatario }).IsUnique().HasDatabaseName("uq_avisos_recarga_recarga_id_destinatario");
        b.HasIndex(x => x.TenantId).HasDatabaseName("ix_avisos_recarga_tenant_id");
        b.HasIndex(x => new { x.Estado, x.ProximoIntento }).HasDatabaseName("ix_avisos_recarga_estado_proximo_intento_en");
        b.HasOne<Recarga>().WithMany()
            .HasForeignKey(x => x.RecargaId)
            .HasConstraintName("fk_avisos_recarga_recharges")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CredencialClienteConfiguration : IEntityTypeConfiguration<CredencialCliente>
{
    public void Configure(EntityTypeBuilder<CredencialCliente> b)
    {
        b.ToTable("customer_credentials", IrucDb.Schema, t => t.HasComment("Credencial cifrada (AES-GCM) de un cliente ante un proveedor. Nunca en texto claro."));
        b.HasKey(x => x.Id).HasName("pk_customer_credentials");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.ProveedorId).HasColumnName("provider_id").IsRequired();
        b.Property(x => x.Cifrada).HasColumnName("encrypted_credential").IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at").IsRequired();
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.ProveedorId }).IsUnique().HasDatabaseName("uq_customer_credentials_tenant_id_provider_id");
        b.HasIndex(x => x.ProveedorId).HasDatabaseName("ix_customer_credentials_provider_id");
        b.HasOne<Proveedor>().WithMany()
            .HasForeignKey(x => x.ProveedorId)
            .HasConstraintName("fk_customer_credentials_providers")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PlantillaAvisoConfiguration : IEntityTypeConfiguration<PlantillaAviso>
{
    public void Configure(EntityTypeBuilder<PlantillaAviso> b)
    {
        b.ToTable("alert_templates", IrucDb.Schema, t => t.HasCheckConstraint("ck_alert_templates_threshold", "threshold IN (80, 100)"));
        b.HasKey(x => x.Id).HasName("pk_alert_templates");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Umbral).HasColumnName("threshold").IsRequired();
        b.Property(x => x.Asunto).HasColumnName("subject").HasMaxLength(200).IsRequired();
        b.Property(x => x.Cuerpo).HasColumnName("body").HasMaxLength(5000).IsRequired();
        b.Property(x => x.Destinatarios).HasColumnName("recipients").HasMaxLength(4000).IsRequired();
        b.Property(x => x.ActualizadoEn).HasColumnName("updated_at").IsRequired();
        b.Property(x => x.ActualizadoPor).HasColumnName("updated_by").HasMaxLength(200).IsRequired();
        b.Ignore(x => x.ListaDestinatarios);
        b.HasIndex(x => x.Umbral).IsUnique().HasDatabaseName("uq_alert_templates_threshold");
    }
}

internal sealed class AvisoCupoConfiguration : IEntityTypeConfiguration<AvisoCupo>
{
    public void Configure(EntityTypeBuilder<AvisoCupo> b)
    {
        b.ToTable("quota_alerts", IrucDb.Schema, t => t.HasCheckConstraint("ck_quota_alerts_threshold", "threshold IN (80, 100)"));
        b.HasKey(x => x.Id).HasName("pk_quota_alerts");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.HabilitacionId).HasColumnName("enablement_id").IsRequired();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Ciclo).HasColumnName("cycle").IsRequired();
        b.Property(x => x.Umbral).HasColumnName("threshold").IsRequired();
        b.Property(x => x.Consumido).HasColumnName("consumed").IsRequired();
        b.Property(x => x.Estado).HasColumnName("status").HasConversion<int>().IsRequired();
        b.Property(x => x.Intentos).HasColumnName("attempts").IsRequired();
        b.Property(x => x.ProximoIntento).HasColumnName("next_attempt_at").IsRequired();
        b.Property(x => x.UltimoError).HasColumnName("last_error").HasMaxLength(200);
        b.Property(x => x.CreadoEn).HasColumnName("created_at").IsRequired();
        b.Property(x => x.EnviadoEn).HasColumnName("sent_at");
        // Una sola vez por ciclo y umbral: una consulta más con el consumo igual de alto no genera otro aviso.
        b.HasIndex(x => new { x.HabilitacionId, x.Ciclo, x.Umbral }).IsUnique().HasDatabaseName("uq_quota_alerts_enablement_id_cycle_threshold");
        b.HasIndex(x => new { x.Estado, x.ProximoIntento }).HasDatabaseName("ix_quota_alerts_status_next_attempt_at");
        b.HasOne<Habilitacion>().WithMany()
            .HasForeignKey(x => x.HabilitacionId)
            .HasConstraintName("fk_quota_alerts_enablements")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ConsumoConfiguration : IEntityTypeConfiguration<Consumo>
{
    public void Configure(EntityTypeBuilder<Consumo> b)
    {
        // El dato y la respuesta del proveedor viajan juntos, cifrados, en content_encrypted.
        b.ToTable("usage_records", IrucDb.Schema, t =>
        {
            t.HasComment("Consultas ejecutadas: quién, desde dónde, resultado, cobro y el contenido cifrado de la consulta.");
            t.HasCheckConstraint("ck_usage_records_status", "status IN (1, 2)");
            t.HasCheckConstraint("ck_usage_records_charged", "charged_amount >= 0 AND unit_cost >= 0");
        });
        b.HasKey(x => x.Id).HasName("pk_usage_records");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.ServicioId).HasColumnName("service_id").IsRequired();
        b.Property(x => x.HabilitacionId).HasColumnName("enablement_id").IsRequired();
        b.Property(x => x.Ciclo).HasColumnName("cycle").IsRequired();
        b.Property(x => x.Usuario).HasColumnName("user_id").HasMaxLength(200).IsRequired();
        b.Property(x => x.NombreUsuario).HasColumnName("user_name").HasMaxLength(200).IsRequired().HasDefaultValue(string.Empty);
        b.Property(x => x.Origen).HasColumnName("origin").HasMaxLength(20).IsRequired();
        b.Property(x => x.Resultado).HasColumnName("status").HasConversion<int>().IsRequired();
        b.Property(x => x.PrecioCobrado).HasColumnName("charged_amount").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.CostoUnitario).HasColumnName("unit_cost").HasColumnType("numeric(15,2)").IsRequired();
        b.Property(x => x.OcurridoEn).HasColumnName("occurred_at").IsRequired();
        b.Property(x => x.ContenidoCifrado).HasColumnName("content_encrypted");
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(PlacaConsulta.LongitudMaxima);
        // Filtro por placa dentro de la compañía; parcial: la mayoría de servicios no consultan placas.
        b.HasIndex(x => new { x.TenantId, x.Placa }).HasDatabaseName("ix_usage_records_tenant_id_placa").HasFilter("placa IS NOT NULL");
        b.HasIndex(x => new { x.TenantId, x.OcurridoEn }).HasDatabaseName("ix_usage_records_tenant_id_occurred_at");
        b.HasIndex(x => new { x.ServicioId, x.OcurridoEn }).HasDatabaseName("ix_usage_records_service_id_occurred_at");
        b.HasIndex(x => x.HabilitacionId).HasDatabaseName("ix_usage_records_enablement_id");
        b.HasOne<Habilitacion>().WithMany()
            .HasForeignKey(x => x.HabilitacionId)
            .HasConstraintName("fk_usage_records_enablements")
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ServicioCatalogo>().WithMany()
            .HasForeignKey(x => x.ServicioId)
            .HasConstraintName("fk_usage_records_catalog_services")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ConsultaGuardadaConfiguration : IEntityTypeConfiguration<ConsultaGuardada>
{
    public void Configure(EntityTypeBuilder<ConsultaGuardada> b)
    {
        b.ToTable("consultas_guardadas", IrucDb.Schema, t =>
            t.HasComment("Consultas personalizadas guardadas por usuario: solo filtros y columnas, sin datos de consultas."));
        b.HasKey(x => x.Id).HasName("pk_consultas_guardadas");
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Propietario).HasColumnName("propietario").HasMaxLength(200).IsRequired();
        b.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(100).IsRequired();
        b.Property(x => x.Filtros).HasColumnName("filtros").HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Columnas).HasColumnName("columnas").HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Creada).HasColumnName("creada").IsRequired();
        b.Property(x => x.Actualizada).HasColumnName("actualizada");
        // El índice único empieza por tenant_id: cubre también el filtro por compañía.
        b.HasIndex(x => new { x.TenantId, x.Propietario, x.Nombre }).IsUnique().HasDatabaseName("uq_consultas_guardadas_tenant_id_propietario_nombre");
    }
}
