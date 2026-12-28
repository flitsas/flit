namespace Flit.Admin.Domain.Companies.MandateSigners;

/// <summary>
/// Read model de un mandatario (firmante de mandato) y sus compañías asignadas dentro de un
/// organismo de tránsito (ADR-0023). El <c>DocumentNumber</c> es PII (Ley 1581): se entrega
/// solo en respuestas autenticadas de gestión y nunca debe registrarse en logs ni aparecer
/// en mensajes de error.
/// </summary>
public sealed class MandateSignerItem
{
    public Guid Id { get; init; }
    /// <summary><see cref="Guid.Empty"/> en el Mandatario de FLIT (sin organismo).</summary>
    public Guid TransitOfficeId { get; init; }

    /// <summary>HU #15258 — Mandatario de FLIT (ficha de la plataforma, sin organismo).</summary>
    public bool IsFlit { get; init; }

    public string FullName { get; init; } = string.Empty;

    /// <summary>Tipo de documento (ADR-0036). Insumo del descriptor de validación de identidad.</summary>
    public string DocumentType { get; init; } = "CC";

    /// <summary>Nulo solo para el Formato en blanco (HU #13129).</summary>
    public string? DocumentNumber { get; init; } = string.Empty;
    public string IntegrityHash { get; init; } = string.Empty;

    /// <summary>Correo del mandatario para la validación de identidad (ADR-0036, HU #10911). PII.</summary>
    public string? Email { get; init; }

    /// <summary>Firma del baúl vinculada (ADR-0025), si está resuelta.</summary>
    public Guid? SignatureVaultId { get; init; }

    /// <summary>
    /// Estado de la validación de identidad del mandatario (HU #10994) para la UI de gestión:
    /// <c>"valid"</c> (aprobada y vigente), <c>"expired"</c> (aprobada pero vencida / rechazada / expirada
    /// ⇒ se puede RENOVAR), <c>"identity_expired"</c> (HU #14788: aprobada, pero el rango de vigencia del mandatario ya terminó;
    /// no se renueva, vuelve a contar al ampliar el rango), <c>"pending"</c> (enviada o en proceso) o <c>"none"</c> (nunca se envió).
    /// </summary>
    public string IdentityStatus { get; init; } = "none";

    /// <summary>
    /// HU #11060 — hasta cuándo es válida la identidad. Solo se informa cuando
    /// <see cref="IdentityStatus"/> es <c>"valid"</c> o <c>"identity_expired"</c> (HU #14788: el fin del rango del mandatario a las
    /// 23:59:59 hora de Colombia); <c>null</c> en el resto de estados y también en
    /// una aprobada con vigencia fija (sin fin). La consola lo usa para informar la vigencia en curso en
    /// vez de ofrecer una renovación que el backend rechazaría (reutiliza la vigente).
    /// </summary>
    public DateTimeOffset? IdentityValidUntil { get; init; }

    /// <summary>Cuenta de usuario de OT del mandatario (ADR-0036 §D9): cotejo del firmante al aprobar.</summary>
    public Guid? UserId { get; init; }

    public DateTimeOffset RegisteredAt { get; init; }
    public bool IsActive { get; init; }

    /// <summary>
    /// HU #13134 — origen de la configuración: <c>organismo</c> (organismo de tránsito o Super Admin) o
    /// <c>compania</c>. En el listado del organismo se calcula con sus vínculos en ese organismo; en el de la
    /// compañía, con sus vínculos con ella.
    /// </summary>
    public string Origin { get; init; } = MandateSignerOriginRules.Organismo;

    /// <summary>HU #13129 (ADR-0061) — modelo: natural, juridica o formato_blanco.</summary>
    public string SignerModel { get; init; } = MandateSignerModels.Natural;

    /// <summary>Forma de firma (baul o biometria); nula en juridica, formato_blanco y legados sin migrar.</summary>
    public string? SignatureMethod { get; init; }

    /// <summary>Vigencia propia: fixed o range.</summary>
    public string ValidityKind { get; init; } = MandateValidityKinds.Fixed;

    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidTo { get; init; }

    /// <summary>Estado de vigencia calculado para <paramref name="today"/> (día calendario de Colombia).</summary>
    public string ValidityStatusOn(DateOnly today) =>
        MandateValidityStatus.Compute(IsActive, ValidityKind, ValidFrom, ValidTo, today);

    /// <summary>
    /// HU #13130 — firma válida para <paramref name="today"/>: vigencia propia activa Y (con biometría)
    /// validación biométrica vigente. <c>null</c> si el modelo no es Persona natural.
    /// </summary>
    public MandateSignerFirmaValidez.Resultado? FirmaValidezOn(DateOnly today) =>
        MandateSignerFirmaValidez.Evaluar(
            SignerModel, SignatureMethod, ValidityStatusOn(today), IdentityStatus, SignatureVaultId is not null);

    /// <summary>Compañías (tenants gestores) actualmente asignadas al mandatario.</summary>
    public IReadOnlyList<Guid> CompanyTenantIds { get; init; } = [];

    /// <summary>
    /// HU #11201 — organismos donde aplica el mandatario. <see cref="TransitOfficeId"/> es solo el
    /// primario (deprecado): esta lista es la que dice dónde puede firmar.
    /// </summary>
    public IReadOnlyList<Guid> TransitOfficeIds { get; init; } = [];

    /// <summary>
    /// Subconjunto de <see cref="TransitOfficeIds"/> donde el mandatario firma A MANO: el contrato deja
    /// la línea de guiones bajos y no estampa firma del baúl ni sello de identidad.
    /// </summary>
    public IReadOnlyList<Guid> PhysicalSignatureOfficeIds { get; init; } = [];

    /// <summary>
    /// HU #13179 — compañías asociadas (por tenant) POR ORGANISMO. Lista vacía ⇒ solo su propia compañía.
    /// Lo necesita el formulario para precargar la selección al editar.
    /// </summary>
    public IReadOnlyList<MandateSignerOfficeCompanies> OfficeCompanies { get; init; } = [];
}

/// <summary>
/// Compañía gestora con grant en el organismo de tránsito (candidata a mandatario). Insumo
/// del multiselect del formulario (RF25 UI) y de la regla de uso RF33.
/// </summary>
public sealed class OtCompanyOption
{
    public Guid CompanyTenantId { get; init; }
    public string LegalName { get; init; } = string.Empty;

    /// <summary>
    /// NIT de la compañía. Sin él, dos empresas homónimas eran indistinguibles en pantalla: se veían
    /// dos filas con el mismo nombre y nada que permitiera elegir la correcta.
    /// </summary>
    public string? TaxId { get; init; }

    /// <summary>La compañía (tenant) está activa — <c>identity.tenants.is_active</c>.</summary>
    public bool IsActive { get; init; }

    /// <summary>El grant compañía↔OT está habilitado — <c>admin.tenant_transit_office_grants.is_enabled</c>.</summary>
    public bool IsEnabled { get; init; }
}

/// <summary>
/// HU #11202 — organismo de tránsito asignado a una compañía gestora, para elegir dónde aplica un
/// mandatario. Solo se ofrecen los que la compañía tiene habilitados: registrar un mandatario en un
/// organismo donde no puede radicar no serviría de nada.
/// </summary>
public sealed class CompanyTransitOfficeOption
{
    public Guid TransitOfficeId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Nombre vigente del formato de contrato de ese organismo (HU #13174). Vacío si no se pudo resolver.
    /// </summary>
    public string FormatName { get; init; } = string.Empty;
}

/// <summary>
/// Resolución del mandatario activo configurado para una compañía dentro del OT (RF34). Se
/// consume en la vista consolidada de compañías por OT.
/// </summary>
public sealed class MandateSignerCompanyResolution
{
    public Guid CompanyTenantId { get; init; }
    public Guid MandateSignerId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string IntegrityHash { get; init; } = string.Empty;

    /// <summary>
    /// HU #13195 — grupo de origen del vínculo: <c>organismo</c> (incluye super_admin) o <c>compania</c>.
    /// </summary>
    public string OriginGroup { get; init; } = "organismo";
}
