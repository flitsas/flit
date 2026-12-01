using Flit.Diagnostico.Api.Modulos.Preferencias;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Diagnostico.Api.Persistence.Configuraciones;

/// <summary>
/// <c>diagnostico.preferencias_usuario</c> (F#14804, HU #14812, ADR-0096): clase (a) de ADR-0072 que cumple (d) 1–8 sin excepción.
/// <c>xmin</c> como token de concurrencia, autoría en <c>actualizada_en</c> + <c>usuario_id</c>, sin <c>deleted_*</c>, sin triggers, sin
/// RLS y sin FK a identity. El CHECK de <c>valor</c> exige un objeto de hasta 8 KB y, para <c>EXCEL_COLUMNAS</c>, el arreglo
/// <c>excluidas</c>. Único <c>(tenant_id, usuario_id, clave)</c>: el usuario y la empresa salen del token, nunca del cuerpo.
/// </summary>
internal sealed class PreferenciaUsuarioConfig : IEntityTypeConfiguration<PreferenciaUsuario>
{
    public void Configure(EntityTypeBuilder<PreferenciaUsuario> builder)
    {
        var claves = string.Join(", ", PreferenciaUsuario.Claves.Select(c => $"'{c}'"));
        builder.ToTable("preferencias_usuario", t =>
        {
            t.HasComment("Preferencias de Diagnóstico por usuario y empresa (clase (a) de ADR-0072, F#14804): hoy solo EXCEL_COLUMNAS con las columnas excluidas del Excel del lote. Sin PII más allá del seudónimo.");
            t.HasCheckConstraint("ck_preferencias_usuario_clave", $"clave IN ({claves})");
            t.HasCheckConstraint(
                "ck_preferencias_usuario_valor",
                "jsonb_typeof(valor) = 'object' AND octet_length(valor::text) <= 8192 AND (clave <> 'EXCEL_COLUMNAS' OR jsonb_typeof(valor -> 'excluidas') = 'array')");
        });
        builder.HasKey(x => x.Id).HasName("pk_preferencias_usuario");
        builder.Property(x => x.Id).ValueGeneratedNever().HasComment("uuid v7 generado por la aplicación.");
        builder.Property(x => x.TenantId).HasComment("Empresa del token dueña de la preferencia (filtro global, ADR-0072).");
        builder.Property(x => x.UsuarioId).HasComment("@pii:low Dueño de la preferencia: seudónimo uuid (claim sub); sin FK (otra base).");
        builder.Property(x => x.Clave).HasMaxLength(40).HasComment("Qué preferencia es: EXCEL_COLUMNAS (columnas del Excel del lote).");
        builder.Property(x => x.Valor).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb")
            .HasComment("@pii:none Objeto según la clave; EXCEL_COLUMNAS: {\"version\":1,\"excluidas\":[códigos de columna]}.");
        builder.Property(x => x.ActualizadaEn).HasComment("Instante del último guardado; el autor es usuario_id.");
        builder.Property(x => x.Xmin).IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.UsuarioId, x.Clave }).IsUnique().HasDatabaseName("ux_preferencias_usuario");
    }
}
