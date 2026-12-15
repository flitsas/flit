using Flit.Impuestos.Api.Modulos.Comun;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// Contacto de liquidación de la compañía (HU #14959 D1, M5): dirección, correo, teléfono y celular cifrados (<c>@pii:high</c>) que solo
/// completan lo que el RUNT no trae (D7=b). <see cref="AplicaTodos"/> = contacto general de los departamentos sin contacto propio
/// (uno por compañía, <c>ux_contacto_todos</c>). También lo usan las compañías que solo tienen Diagnóstico (D8=a).
/// </summary>
public sealed class ContactoLiquidacion : IEntidadDeEmpresa
{
    public const int LargoNombre = 80;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    /// <summary>Etiqueta visible («Sede Bogotá»).</summary>
    public string Nombre { get; set; } = string.Empty;

    public bool AplicaTodos { get; set; }

    public byte[]? DireccionCifrada { get; set; }

    /// <summary>Código DANE del municipio de la dirección.</summary>
    public string? MunicipioCodigo { get; set; }

    /// <summary>Departamento de la dirección (código DANE de 2 dígitos): el elegido o, con municipio, sus dos primeros dígitos.</summary>
    public string? DepartamentoDireccion { get; set; }

    public byte[]? CorreoCifrado { get; set; }

    public byte[]? TelefonoCifrado { get; set; }

    /// <summary>Celular (solo dígitos, hasta 10), cifrado como el teléfono.</summary>
    public byte[]? CelularCifrado { get; set; }

    public DateTimeOffset CreadoEn { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }

    /// <summary>Nombre de quien guardó, tal como venía en su token.</summary>
    public string? ActualizadoPor { get; set; }
}

/// <summary>Departamento al que aplica un contacto; un departamento solo en un contacto por compañía (<c>ux_contacto_departamento</c>).</summary>
public sealed class ContactoLiquidacionDepartamento : IEntidadDeEmpresa
{
    public Guid ContactoId { get; set; }

    public Guid TenantId { get; set; }

    public string DepartamentoCodigo { get; set; } = string.Empty;
}

internal sealed class ContactoLiquidacionConfig : IEntityTypeConfiguration<ContactoLiquidacion>
{
    public void Configure(EntityTypeBuilder<ContactoLiquidacion> builder)
    {
        builder.ToTable("contactos_liquidacion", t =>
        {
            t.HasComment("Contactos de liquidación por compañía y departamento (D1). Solo completan lo que el RUNT no trae. PII cifrada.");
            t.HasCheckConstraint("ck_contacto_algo", "direccion_cifrada IS NOT NULL OR correo_cifrado IS NOT NULL OR telefono_cifrado IS NOT NULL OR celular_cifrado IS NOT NULL");
        });
        builder.HasKey(x => x.Id).HasName("pk_contactos_liquidacion");
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Nombre).HasMaxLength(ContactoLiquidacion.LargoNombre);
        builder.Property(x => x.AplicaTodos).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(x => x.DireccionCifrada).HasComment("@pii:high Dirección de liquidación cifrada (impuestos.pii.v1).");
        builder.Property(x => x.CorreoCifrado).HasComment("@pii:high Correo de liquidación cifrado (impuestos.pii.v1).");
        builder.Property(x => x.TelefonoCifrado).HasComment("@pii:high Teléfono de liquidación cifrado (impuestos.pii.v1).");
        builder.Property(x => x.CelularCifrado).HasComment("@pii:high Celular de liquidación cifrado (impuestos.pii.v1).");
        builder.Property(x => x.MunicipioCodigo).HasMaxLength(5);
        builder.Property(x => x.DepartamentoDireccion).HasMaxLength(2);
        builder.Property(x => x.ActualizadoPor).HasMaxLength(200).HasComment(ComentariosPii.NombreUsuarioInterno);
        builder.HasIndex(x => x.TenantId).IsUnique().HasFilter("aplica_todos").HasDatabaseName("ux_contacto_todos");
        builder.HasIndex(x => x.TenantId, "ix_contactos_liquidacion_tenant").HasDatabaseName("ix_contactos_liquidacion_tenant");
        // Destino de la FK compuesta de los departamentos: un departamento solo apunta a un contacto de su misma compañía.
        builder.HasAlternateKey(x => new { x.Id, x.TenantId }).HasName("uq_contactos_liquidacion_id_tenant");
    }
}

internal sealed class ContactoLiquidacionDepartamentoConfig : IEntityTypeConfiguration<ContactoLiquidacionDepartamento>
{
    public void Configure(EntityTypeBuilder<ContactoLiquidacionDepartamento> builder)
    {
        builder.ToTable("contactos_liquidacion_departamentos", t => t.HasComment("Departamentos de cada contacto de liquidación (D1)."));
        builder.HasKey(x => new { x.ContactoId, x.DepartamentoCodigo }).HasName("pk_contactos_liquidacion_departamentos");
        builder.Property(x => x.DepartamentoCodigo).HasMaxLength(2);
        builder.HasOne<ContactoLiquidacion>().WithMany().HasForeignKey(x => new { x.ContactoId, x.TenantId })
            .HasPrincipalKey(c => new { c.Id, c.TenantId })
            .HasConstraintName("fk_contactos_liquidacion_departamentos_contacto").OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.ContactoId, x.TenantId }).HasDatabaseName("ix_contactos_liquidacion_departamentos_contacto_tenant");
        builder.HasIndex(x => new { x.TenantId, x.DepartamentoCodigo }).IsUnique().HasDatabaseName("ux_contacto_departamento");
    }
}
