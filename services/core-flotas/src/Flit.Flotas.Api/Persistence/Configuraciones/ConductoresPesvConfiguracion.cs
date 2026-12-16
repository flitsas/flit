using Flit.Flotas.Api.Modulos.Conductores;
using Flit.Flotas.Api.Modulos.Pesv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Persistence.Configuraciones;

internal sealed class ConductorConfiguracion : IEntityTypeConfiguration<Conductor>
{
    public void Configure(EntityTypeBuilder<Conductor> b)
    {
        b.ToTable("conductores", t =>
        {
            t.HasCheckConstraint("ck_conductores_codigo", "codigo ~ '^[A-Z0-9][A-Z0-9._-]{0,19}$' AND codigo ~ '[0-9]' AND regexp_replace(codigo, '[._-]', '', 'g') !~ '[0-9]{5,}'");
            t.HasCheckConstraint("ck_conductores_categoria", "categoria IS NULL OR categoria IN ('A1','A2','B1','B2','B3','C1','C2','C3')");
        });
        b.HasKey(x => new { x.TenantId, x.Codigo });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(20);
        b.Property(x => x.Categoria).HasColumnName("categoria").HasMaxLength(2);
        b.Property(x => x.LicenciaVence).HasColumnName("licencia_vence");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
    }
}

internal sealed class AsignacionConfiguracion : IEntityTypeConfiguration<Asignacion>
{
    public void Configure(EntityTypeBuilder<Asignacion> b)
    {
        b.ToTable("asignaciones", t => t.HasCheckConstraint("ck_asignaciones_fechas", "hasta IS NULL OR hasta >= desde"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(8).IsRequired();
        b.Property(x => x.Conductor).HasColumnName("conductor").HasMaxLength(20).IsRequired();
        b.Property(x => x.Desde).HasColumnName("desde");
        b.Property(x => x.Hasta).HasColumnName("hasta");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.HasOne<Conductor>().WithMany().HasForeignKey(x => new { x.TenantId, x.Conductor }).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Conductor, x.Desde }).IsUnique().HasDatabaseName("ux_asignaciones_fila");
        b.HasIndex(x => new { x.TenantId, x.Placa, x.Desde }).HasDatabaseName("ix_asignaciones_empresa_placa");
    }
}

internal sealed class PesvConfigConfiguracion : IEntityTypeConfiguration<PesvConfig>
{
    public void Configure(EntityTypeBuilder<PesvConfig> b)
    {
        b.ToTable("pesv_config", t => t.HasCheckConstraint("ck_pesv_config", "misionalidad IN (1,2) AND conductores BETWEEN 0 AND 1000000 AND colaboradores BETWEEN 0 AND 1000000 AND contratistas BETWEEN 0 AND 1000000 AND (vehiculos IS NULL OR vehiculos BETWEEN 0 AND 1000000)"));
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Misionalidad).HasColumnName("misionalidad");
        b.Property(x => x.Conductores).HasColumnName("conductores");
        b.Property(x => x.Colaboradores).HasColumnName("colaboradores");
        b.Property(x => x.Contratistas).HasColumnName("contratistas");
        b.Property(x => x.Vehiculos).HasColumnName("vehiculos");
        b.Property(x => x.CargoLider).HasColumnName("cargo_lider").HasMaxLength(120);
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
        b.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
    }
}

internal sealed class PesvPasoConfiguracion : IEntityTypeConfiguration<PesvPaso>
{
    public void Configure(EntityTypeBuilder<PesvPaso> b)
    {
        b.ToTable("pesv_pasos", t =>
        {
            t.HasCheckConstraint("ck_pesv_pasos_rango", "anio BETWEEN 2022 AND 2100 AND paso BETWEEN 1 AND 24");
            t.HasCheckConstraint("ck_pesv_pasos_estado", "estado IN ('pendiente','en_curso','cumplido','no_aplica')");
        });
        b.HasKey(x => new { x.TenantId, x.Anio, x.Paso });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Anio).HasColumnName("anio");
        b.Property(x => x.Paso).HasColumnName("paso");
        b.Property(x => x.Estado).HasColumnName("estado").HasMaxLength(10).IsRequired();
        b.Property(x => x.Evidencia).HasColumnName("evidencia").HasMaxLength(600);
        b.Property(x => x.Responsable).HasColumnName("responsable").HasMaxLength(120);
        b.Property(x => x.Revisado).HasColumnName("revisado");
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
        b.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
    }
}

internal sealed class PesvMetaConfiguracion : IEntityTypeConfiguration<PesvMeta>
{
    public void Configure(EntityTypeBuilder<PesvMeta> b)
    {
        b.ToTable("pesv_metas", t =>
        {
            t.HasCheckConstraint("ck_pesv_metas_anio", "anio BETWEEN 2022 AND 2100");
            t.HasCheckConstraint("ck_pesv_metas_descripcion", "length(descripcion) BETWEEN 3 AND 300");
            t.HasCheckConstraint("ck_pesv_metas_indicador", "indicador IS NULL OR indicador BETWEEN 1 AND 13");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Anio).HasColumnName("anio");
        b.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(300).IsRequired();
        b.Property(x => x.Indicador).HasColumnName("indicador");
        b.Property(x => x.Alcanzada).HasColumnName("alcanzada");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.HasIndex(x => new { x.TenantId, x.Anio }).HasDatabaseName("ix_pesv_metas_empresa_anio");
    }
}

internal sealed class PesvActividadConfiguracion : IEntityTypeConfiguration<PesvActividad>
{
    public void Configure(EntityTypeBuilder<PesvActividad> b)
    {
        b.ToTable("pesv_actividades", t =>
        {
            t.HasCheckConstraint("ck_pesv_actividades_anio", "anio BETWEEN 2022 AND 2100 AND (paso IS NULL OR paso BETWEEN 1 AND 24)");
            t.HasCheckConstraint("ck_pesv_actividades_tipo", "tipo IN ('general','formacion','mantenimiento','inspeccion','comunicacion','simulacro','auditoria')");
            t.HasCheckConstraint("ck_pesv_actividades_descripcion", "length(descripcion) BETWEEN 3 AND 300");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Anio).HasColumnName("anio");
        b.Property(x => x.Paso).HasColumnName("paso");
        b.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(14).IsRequired();
        b.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(300).IsRequired();
        b.Property(x => x.Responsable).HasColumnName("responsable").HasMaxLength(120);
        b.Property(x => x.Programada).HasColumnName("programada");
        b.Property(x => x.Ejecutada).HasColumnName("ejecutada");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.HasIndex(x => new { x.TenantId, x.Anio, x.Programada }).HasDatabaseName("ix_pesv_actividades_empresa_anio");
    }
}

internal sealed class PesvMedicionConfiguracion : IEntityTypeConfiguration<PesvMedicion>
{
    public void Configure(EntityTypeBuilder<PesvMedicion> b)
    {
        b.ToTable("pesv_mediciones", t =>
        {
            t.HasCheckConstraint("ck_pesv_mediciones_rango", "anio BETWEEN 2022 AND 2100 AND indicador BETWEEN 1 AND 13");
            t.HasCheckConstraint("ck_pesv_mediciones_periodo", "periodo ~ '^(A|T[1-4]|M(0[1-9]|1[0-2]))$'");
            t.HasCheckConstraint("ck_pesv_mediciones_valores", "numerador >= 0 AND (denominador IS NULL OR denominador >= 0)");
        });
        b.HasKey(x => new { x.TenantId, x.Anio, x.Indicador, x.Periodo });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Anio).HasColumnName("anio");
        b.Property(x => x.Indicador).HasColumnName("indicador");
        b.Property(x => x.Periodo).HasColumnName("periodo").HasMaxLength(3);
        b.Property(x => x.Numerador).HasColumnName("numerador").HasPrecision(16, 2);
        b.Property(x => x.Denominador).HasColumnName("denominador").HasPrecision(16, 2);
        b.Property(x => x.Nota).HasColumnName("nota").HasMaxLength(300);
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
        b.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
    }
}

internal sealed class PesvHallazgoConfiguracion : IEntityTypeConfiguration<PesvHallazgo>
{
    public void Configure(EntityTypeBuilder<PesvHallazgo> b)
    {
        b.ToTable("pesv_hallazgos", t =>
        {
            t.HasCheckConstraint("ck_pesv_hallazgos_anio", "anio BETWEEN 2022 AND 2100");
            t.HasCheckConstraint("ck_pesv_hallazgos_origen", "origen IN ('auditoria','inspeccion','siniestro','otro')");
            t.HasCheckConstraint("ck_pesv_hallazgos_descripcion", "length(descripcion) BETWEEN 3 AND 400");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        b.Property(x => x.Anio).HasColumnName("anio");
        b.Property(x => x.Origen).HasColumnName("origen").HasMaxLength(10).IsRequired();
        b.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(400).IsRequired();
        b.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(400);
        b.Property(x => x.Responsable).HasColumnName("responsable").HasMaxLength(120);
        b.Property(x => x.Vence).HasColumnName("vence");
        b.Property(x => x.Cerrado).HasColumnName("cerrado");
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.HasIndex(x => new { x.TenantId, x.Anio }).HasDatabaseName("ix_pesv_hallazgos_empresa_anio");
    }
}
