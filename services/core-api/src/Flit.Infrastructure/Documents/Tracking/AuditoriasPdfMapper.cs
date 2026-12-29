
using System.Text.Json;
using Flit.Admin.Application.Auditing.GetAdminAuditLog;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Admin.Application.Companies.TransitOffices.GetTenantAuditLog;
using Flit.Modules.Security.Domain.PermissionOverrides;

namespace Flit.Infrastructure.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 2) — PDF del historial de auditoría de un usuario (<c>UserAuditHistoryDrawer.tsx</c>): la MISMA lectura que
/// <c>GET /api/v1/superadmin/audit</c> (<see cref="GetAdminAuditLogHandler"/>), todos los eventos, del más antiguo al más reciente.
/// <para>
/// Diferencias con la pantalla por la regla de datos personales y tecnología (JULES): la IP va enmascarada («190.24.***.***»);
/// los correos siempre enmascarados; del antes/después solo se imprimen las claves de la lista blanca (nombre, correo enmascarado,
/// roles, rol asignado) y el resto se resume como «Otros datos actualizados»; el código de error no se imprime. Con resultado
/// fallido el título nombra la operación sin afirmar que se hizo.
/// </para>
/// </summary>
internal static class AuditoriaUsuarioPdfMapper
{
    public const string Modulo = "Seguridad";
    public const string Titulo = "Historial de auditoría del usuario";
    public const string SinEventos = "No hay eventos de auditoría registrados para este usuario.";

    /// <summary>Como en pantalla (<c>OPERATION_LABEL</c>): lo que se hizo, en pasado.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Operacion = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["create"] = "Creó el registro",
        ["update"] = "Actualizó los datos",
        ["delete"] = "Eliminó el registro",
        ["assign_role"] = "Asignó un rol",
        ["revoke_role"] = "Revocó un rol",
        ["suspend"] = "Suspendió la cuenta",
        ["unsuspend"] = "Reactivó la cuenta",
        ["invite"] = "Envió una invitación",
        ["resend_invite"] = "Reenvió la invitación",
        ["delete_user"] = "Eliminó el usuario",
        ["login"] = "Inició sesión",
        ["login_failed"] = "Intento de inicio de sesión fallido",
        ["logout"] = "Cerró sesión",
        ["forgot_password"] = "Solicitó recuperar la contraseña",
        ["reset_password"] = "Restableció la contraseña",
        ["change_password"] = "Cambió la contraseña",
        ["admin_reset_password"] = "Restableció la contraseña de otro usuario",
        ["activate_account"] = "Activó la cuenta",
        ["accept_terms"] = "Aceptó los Términos y Condiciones para crear un trámite",
        ["deactivate"] = "Dio de baja el registro",
        ["reactivate"] = "Reactivó el mandatario",
        ["remove_default"] = "Retiró el mandatario por defecto",
        ["reassign_procedure"] = "Reasignó un trámite a otro mandatario",
    };

    /// <summary>La misma operación nombrada SIN afirmar que se hizo, para los eventos que no se completaron.</summary>
    internal static readonly IReadOnlyDictionary<string, string> OperacionIntentada = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["create"] = "Creación del registro",
        ["update"] = "Actualización de datos",
        ["delete"] = "Eliminación del registro",
        ["assign_role"] = "Asignación de un rol",
        ["revoke_role"] = "Revocación de un rol",
        ["suspend"] = "Suspensión de la cuenta",
        ["unsuspend"] = "Reactivación de la cuenta",
        ["invite"] = "Envío de una invitación",
        ["resend_invite"] = "Reenvío de la invitación",
        ["delete_user"] = "Eliminación del usuario",
        ["login"] = "Inicio de sesión",
        ["login_failed"] = "Intento de inicio de sesión fallido",
        ["logout"] = "Cierre de sesión",
        ["forgot_password"] = "Solicitud para recuperar la contraseña",
        ["reset_password"] = "Restablecimiento de la contraseña",
        ["change_password"] = "Cambio de contraseña",
        ["admin_reset_password"] = "Restablecimiento de la contraseña de otro usuario",
        ["activate_account"] = "Activación de la cuenta",
        ["accept_terms"] = "Aceptación de los Términos y Condiciones",
        ["deactivate"] = "Baja del registro",
        ["reactivate"] = "Reactivación del mandatario",
        ["remove_default"] = "Retiro del mandatario por defecto",
        ["reassign_procedure"] = "Reasignación de un trámite",
    };

    private static readonly Dictionary<string, string> ModuloEtiqueta = new(StringComparer.Ordinal)
    {
        ["users"] = "Usuarios",
        ["roles"] = "Roles",
        ["permissions"] = "Permisos",
        ["authentication"] = "Autenticación",
        ["security"] = "Seguridad",
        ["config"] = "Configuración",
        ["tramites"] = "Trámites",
        ["mandatarios"] = "Mandatarios",
    };

    /// <summary>Claves del antes/después que SÍ se imprimen (<c>FIELD_LABEL</c> de la pantalla). El correo, enmascarado.</summary>
    private static readonly Dictionary<string, string> CampoEtiqueta = new(StringComparer.Ordinal)
    {
        ["nombre"] = "Nombre",
        ["correo"] = "Correo",
        ["roles"] = "Roles",
        ["rolAsignado"] = "Rol asignado",
    };

    private static readonly Dictionary<string, string> CampoEtiquetaDocumento = new(StringComparer.Ordinal)
    {
        ["tramite"] = "Trámite",
        ["documento"] = "Documento",
        ["archivo"] = "Archivo",
        ["motivo"] = "Motivo",
    };

    public static string NombreArchivo(Guid userId) => $"auditoria-usuario-{userId}";

    /// <summary>Filtros activos de la consulta, en la ficha (con su etiqueta; un valor sin etiqueta conocida no se imprime).</summary>
    /// <summary>Tipo de la compañía filtrada (<c>tenantType</c>); uno fuera de la lista no se imprime (MENOR 8h).</summary>
    internal static readonly IReadOnlyDictionary<string, string> TipoCompania = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["FLIT"] = "FLIT",
        ["RENTING"] = "Renting",
        ["MARCA_BLANCA"] = "Marca blanca",
        ["CONCESION"] = "Concesión",
    };

    public static List<CampoFicha> Filtros(
        string? modulo, string? operacion, string? resultado, DateTimeOffset? desde, DateTimeOffset? hasta,
        string? compania = null, string? tipoCompania = null)
    {
        var f = new List<CampoFicha>();
        TrackingDocumentoTexto.Campo(f, "Compañía u organismo", TrackingDocumentoTexto.Presente(compania));
        TrackingDocumentoTexto.Campo(f, "Tipo de compañía", TrackingDocumentoTexto.DeListaBlanca(TipoCompania, tipoCompania));
        TrackingDocumentoTexto.Campo(f, "Módulo", TrackingDocumentoTexto.DeListaBlanca(ModuloEtiqueta, modulo));
        TrackingDocumentoTexto.Campo(f, "Operación", TrackingDocumentoTexto.DeListaBlanca(Operacion, operacion));
        TrackingDocumentoTexto.Campo(f, "Resultado", resultado switch { "success" => "Completado", "failure" => "No se completó", _ => null });
        if (desde is { } d)
            f.Add(new CampoFicha("Desde", FlitDocumentDate.Format(d)));
        if (hasta is { } h)
            f.Add(new CampoFicha("Hasta", FlitDocumentDate.Format(h)));
        return f;
    }

    /// <summary>El nombre del usuario consultado, tomado de los propios eventos (actor o afectado); sin nombre, «Usuario».</summary>
    internal static string NombreDelUsuario(Guid userId, IReadOnlyList<AdminAuditLogEntryResponse> eventos) =>
        eventos.Where(e => e.TargetEntityId == userId).Select(e => TrackingDocumentoTexto.Presente(e.TargetName)).FirstOrDefault(n => n is not null)
        ?? eventos.Where(e => e.ChangedBy == userId).Select(e => TrackingDocumentoTexto.Presente(e.ChangedByName)).FirstOrDefault(n => n is not null)
        ?? "Usuario";

    /// <param name="eventos">Del más antiguo al más reciente.</param>
    /// <param name="filtros">Filtros activos de la pantalla, ya en texto (etiqueta, valor).</param>
    public static TrackingDocumento Mapear(Guid? userId, IReadOnlyList<AdminAuditLogEntryResponse> eventos, IReadOnlyList<CampoFicha> filtros)
    {
        ArgumentNullException.ThrowIfNull(eventos);
        ArgumentNullException.ThrowIfNull(filtros);
        var nombre = userId is { } id ? NombreDelUsuario(id, eventos) : "Todos los usuarios";
        var ficha = new List<CampoFicha> { new("Usuario", nombre, 2), new("Eventos", TrackingDocumentoTexto.Miles(eventos.Count)) };
        ficha.AddRange(filtros);
        return new TrackingDocumento(Modulo, Titulo, nombre, ficha,
            [new SeccionLinea("Eventos", eventos.Select(Tarjeta).ToList(), SinEventos, MarcarVigente: false)]);
    }

    internal static TarjetaDocumento Tarjeta(AdminAuditLogEntryResponse e)
    {
        var fallo = string.Equals(e.Result, "failure", StringComparison.Ordinal);
        var titulo = e.Operation is { } op && (fallo ? OperacionIntentada : Operacion).TryGetValue(op, out var t) ? t : "Cambio registrado";
        var campos = new List<CampoTarjeta>();
        TrackingDocumentoTexto.Campo(campos, "Fecha y hora", FlitDocumentDate.Format(e.ChangedAt));
        TrackingDocumentoTexto.Campo(campos, "Por", Actor(e.ChangedByName, e.ChangedByEmail, e.ChangedBy));
        // En un inicio o cierre de sesión el actor ES el afectado (CredentialVerifier): «Sobre» repetiría el mismo nombre.
        if (e.TargetEntityId is null || e.TargetEntityId != e.ChangedBy)
            TrackingDocumentoTexto.Campo(campos, "Sobre", e.TargetName);
        // HU #15253 — las claves del cambio de documento solo se imprimen en sus propias líneas.
        var etiquetas = e.EntityName == CambioDocumentoAuditado.EntityName ? CampoEtiquetaDocumento : CampoEtiqueta;
        foreach (var (etiqueta, cambio) in Cambios(e.OldValue, e.NewValue, etiquetas))
            TrackingDocumentoTexto.Campo(campos, etiqueta, cambio);
        TrackingDocumentoTexto.Campo(campos, "Módulo", TrackingDocumentoTexto.DeListaBlanca(ModuloEtiqueta, e.Module));
        TrackingDocumentoTexto.Campo(campos, "IP", TrackingPdfPrivacidad.Ip(e.ClientIp));
        return new TarjetaDocumento(titulo, campos, fallo ? "No se completó" : null, fallo);
    }

    /// <summary>Como <c>actorLabel</c>: nombre, si no el correo (enmascarado), «Usuario no disponible» o «Sistema».</summary>
    internal static string Actor(string? nombre, string? correo, Guid? id) =>
        TrackingDocumentoTexto.Presente(nombre)
        ?? (TrackingDocumentoTexto.Presente(correo) is { } c ? TrackingPdfPrivacidad.Correo(c) : id is not null ? "Usuario no disponible" : "Sistema");

    /// <summary>
    /// «Campo: antes → después» solo con las claves de la lista blanca; los campos iguales no se muestran (como en pantalla). Si
    /// cambió alguna clave fuera de la lista, una sola línea «Otros datos actualizados», sin valores.
    /// </summary>
    internal static IReadOnlyList<(string Etiqueta, string Cambio)> Cambios(
        string? antes, string? despues, IReadOnlyDictionary<string, string>? etiquetas = null)
    {
        etiquetas ??= CampoEtiqueta;
        var a = Objeto(antes);
        var d = Objeto(despues);
        if (a is null && d is null)
            return [];
        var claves = (a?.Keys ?? Enumerable.Empty<string>()).Union(d?.Keys ?? Enumerable.Empty<string>(), StringComparer.Ordinal).ToList();
        var lista = new List<(string, string)>();
        var otros = false;
        foreach (var clave in claves)
        {
            JsonElement? xa = a is not null && a.TryGetValue(clave, out var x) ? x : null;
            JsonElement? xd = d is not null && d.TryGetValue(clave, out var y) ? y : null;
            // Se compara lo CRUDO: dos correos distintos pueden enmascararse igual («ca***@x.com») y el cambio no debe perderse.
            if ((xa?.GetRawText() ?? "null") == (xd?.GetRawText() ?? "null"))
                continue;
            var va = Valor(clave, xa);
            var vd = Valor(clave, xd);
            if (etiquetas.TryGetValue(clave, out var etiqueta))
                // Dos correos distintos con el mismo prefijo se enmascaran igual («ca***@x.com → ca***@x.com»): parecería que no
                // cambió nada, así que se dice en palabras sin revelar el correo (GIA).
                lista.Add((etiqueta, va == vd ? $"{etiqueta} actualizado" : $"{va} → {vd}"));
            else
                otros = true;
        }

        if (otros)
            lista.Add(("Cambios", "Otros datos actualizados"));
        return lista;
    }

    private static Dictionary<string, JsonElement>? Objeto(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Valor(string clave, JsonElement? v)
    {
        if (v is not { } e || e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return TrackingDocumentoTexto.Vacio;
        string texto = e.ValueKind switch
        {
            JsonValueKind.Array => string.Join(", ", e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText())),
            JsonValueKind.String => e.GetString() ?? "",
            JsonValueKind.Object => "Varios datos",
            _ => e.GetRawText(),
        };
        if (string.IsNullOrWhiteSpace(texto))
            return TrackingDocumentoTexto.Vacio;
        if (clave == "correo")
            return TrackingPdfPrivacidad.Correo(texto);
        // El rol se guarda por nombre, pero SecurityEndpoints cae al id del rol si no lo encuentra: un id nunca se imprime (REX).
        if (clave is "rolAsignado" or "roles")
            return string.Join(", ", texto.Split(", ").Select(r => Guid.TryParse(r.Trim(), out _) ? "Rol sin nombre" : r));
        return texto;
    }
}

/// <summary>
/// Feature B (Oleada 2) — PDF del historial de configuración de una compañía (<c>AuditLogPanel.tsx</c>): la MISMA lectura que
/// <c>GET /admin/companies/{id}/audit-log</c> (<see cref="GetTenantAuditLogHandler"/>) con los MISMOS filtros de servidor, todos
/// los cambios, del más antiguo al más reciente.
/// <para>
/// LISTA BLANCA (JULES): la etiqueta del campo y de la entidad sale de <c>auditLogLabels.ts</c>; el VALOR solo se imprime en los
/// campos de esa lista y con su formato (booleanos, minutos, palabras conocidas). Cualquier otro campo dice «Valor actualizado»
/// (la tabla también guarda texto libre de terceros, URLs y códigos). Campos protegidos (configuración de proveedores, llaves,
/// secretos, credenciales) dicen «Valor protegido», nunca el valor, ni enmascarado. Los correos se enmascaran y los destinatarios
/// se cuentan. El operador se imprime por su nombre (o «Usuario»), nunca su identificador.
/// </para>
/// </summary>
internal static class AuditoriaCompaniaPdfMapper
{
    public const string Modulo = "Compañías";
    public const string Titulo = "Historial de cambios de la compañía";
    public const string SinCambios = "Aún no hay cambios registrados para esta compañía.";
    public const string ValorActualizado = "Valor actualizado";
    public const string ValorProtegido = "Valor protegido";

    internal static readonly IReadOnlyDictionary<string, string> CampoEtiqueta = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["allow_initial_registration"] = "Matrícula inicial",
        ["allow_misc_new_vehicles"] = "Vehículos nuevos varios",
        ["only_own_vehicles"] = "Solo vehículos propios",
        ["only_own_vehicles_matriculas"] = "Solo vehículos propios (matrículas)",
        ["only_own_vehicles_otros"] = "Solo vehículos propios (otros trámites)",
        ["block_procedure_family_traspaso"] = "Bloqueo de traspasos",
        ["block_procedure_family_otros"] = "Bloqueo de otros trámites",
        ["signature_vault_enabled"] = "Bóveda de firmas",
        ["validate_soat_with_runt"] = "Validar SOAT con RUNT",
        ["personalized_documents_enabled"] = "Documentos personalizados",
        ["tramite_approved_emails_enabled"] = "Correos de trámite aprobado",
        ["tramite_rejected_emails_enabled"] = "Correos de trámite rechazado",
        ["tramite_state_email_recipients"] = "Destinatarios de correos de estado",
        ["tramites_module_enabled"] = "Módulo de trámites",
        ["comparendos_module_enabled"] = "Módulo de comparendos",
        ["resoluciones_module_enabled"] = "Módulo de resoluciones",
        ["generate_improntas"] = "Generación de improntas",
        ["fines_query_source"] = "Fuente de consulta de comparendos",
        ["notification_channel"] = "Canal de notificación",
        ["notification_target"] = "Destino de notificación",
        ["payment_methods"] = "Medios de pago",
        ["runt_failover_timeout_ms"] = "Tiempo de espera de respaldo RUNT",
        ["consultation_provider_config"] = "Servicios de consulta", // pantalla: «Proveedores…»; el PDF no nombra al proveedor
        ["avaluo_provider_config"] = "Servicios de avalúo",
        ["transit_office_id"] = "Organismo de tránsito",
        ["transit_office_ids"] = "Organismos de tránsito",
        ["document_optional"] = "Documento opcional",
        ["is_active"] = "Estado de la compañía",
        ["accept_terms"] = "Aceptación de términos y condiciones",
        ["login"] = "Inicio de sesión",
        ["email"] = "Correo electrónico",
        ["created"] = "Creación",
        ["updated"] = "Actualización",
    };

    internal static readonly IReadOnlyDictionary<string, string> EntidadEtiqueta = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tenant_operational_policies"] = "Políticas operativas",
        ["tenant_settings"] = "Configuración",
        ["tenant_transit_office_grants"] = "Concesión de organismos",
        ["tenant_transit_office_blocks"] = "Bloqueo de organismos",
        ["tenant_transit_office_blocking_policies"] = "Política de bloqueo",
        ["tenant_transit_office_consultation_restrictions"] = "Restricción de consultas",
        ["tenant_transit_office_prenda_document_policies"] = "Documentos de prenda",
        ["tenant_whitelist_users"] = "Lista blanca de usuarios",
        ["tenant_module_grants"] = "Módulos habilitados",
        ["procedure_terms_acceptance"] = "Términos y condiciones",
        ["runt_confirmation_settings"] = "Confirmación RUNT",
        ["session"] = "Sesión",
        ["mandate_signer"] = "Mandatario",
        ["mandate_format"] = "Formato de mandato",
        ["personalized_document"] = "Documento personalizado",
        ["company_ot_mandate_rule"] = "Regla de mandato por organismo",
        ["hierarchy_switch"] = "Cambio de jerarquía",
        ["TenantDomain"] = "Dominio",
        ["TenantProduct"] = "Producto",
        ["tenant"] = "Compañía",
    };

    /// <summary>Campos que la pantalla presenta como «Entidad: campo» porque solos no dicen nada.</summary>
    private static readonly HashSet<string> CamposGenericos = new(StringComparer.Ordinal)
    {
        "transit_office_id", "transit_office_ids", "email", "is_active", "created", "updated", "document_optional",
    };

    private static readonly Dictionary<string, string> PalabraValor = new(StringComparer.OrdinalIgnoreCase)
    {
        ["internal"] = "Interna",
        ["external"] = "Externa",
        ["email"] = "Correo",
        ["sms"] = "SMS",
        ["whatsapp"] = "WhatsApp",
    };

    /// <summary>Campos cuyo valor NUNCA se imprime (configuración de proveedores, con llaves o URLs de servicios).</summary>
    private static readonly HashSet<string> CamposProtegidos = new(StringComparer.Ordinal)
    {
        "consultation_provider_config", "avaluo_provider_config",
    };

    /// <summary>Palabras (completas, por «_», «.» o cambio de mayúscula) que marcan un campo o una entidad como protegidos.</summary>
    private static readonly HashSet<string> PalabrasProtegidas = new(StringComparer.OrdinalIgnoreCase)
    {
        "secret", "secrets", "token", "tokens", "key", "keys", "apikey", "password", "passwords", "credential", "credentials",
        "api", "clave", "claves", "contrasena", "contraseña", "pin", "certificate", "cert", "private",
    };

    /// <summary>Campos booleanos que se leen «Habilitada/Deshabilitada».</summary>
    private static readonly HashSet<string> BooleanosHabilitada = new(StringComparer.Ordinal)
    {
        "generate_improntas", "validate_soat_with_runt", "allow_initial_registration", "allow_misc_new_vehicles",
    };

    public static string NombreArchivo(Guid tenantId) => $"auditoria-compania-{tenantId}";

    /// <param name="cambios">Del más antiguo al más reciente.</param>
    /// <param name="nombres">Nombres de los operadores (ids ya filtrados por el alcance de la consulta).</param>
    public static TrackingDocumento Mapear(
        string? compania, IReadOnlyList<AuditLogEntryResponse> cambios, IReadOnlyDictionary<Guid, string> nombres, IReadOnlyList<CampoFicha> filtros)
    {
        ArgumentNullException.ThrowIfNull(cambios);
        ArgumentNullException.ThrowIfNull(nombres);
        ArgumentNullException.ThrowIfNull(filtros);
        var nombre = TrackingDocumentoTexto.Presente(compania) ?? "Compañía";
        var ficha = new List<CampoFicha> { new("Compañía", nombre, 2), new("Cambios", TrackingDocumentoTexto.Miles(cambios.Count)) };
        ficha.AddRange(filtros);
        return new TrackingDocumento(Modulo, Titulo, nombre, ficha,
            [new SeccionLinea("Cambios", cambios.Select(c => Tarjeta(c, nombres)).ToList(), SinCambios, MarcarVigente: false)]);
    }

    internal static TarjetaDocumento Tarjeta(AuditLogEntryResponse c, IReadOnlyDictionary<Guid, string> nombres)
    {
        var campos = new List<CampoTarjeta>();
        TrackingDocumentoTexto.Campo(campos, "Fecha y hora", FlitDocumentDate.Format(c.ChangedAt));
        TrackingDocumentoTexto.Campo(campos, "Antes", Valor(c.EntityName, c.FieldName, c.OldValue));
        TrackingDocumentoTexto.Campo(campos, "Después", Valor(c.EntityName, c.FieldName, c.NewValue));
        TrackingDocumentoTexto.Campo(campos, "Por", c.ChangedBy is { } id ? (nombres.TryGetValue(id, out var n) ? TrackingDocumentoTexto.Presente(n) ?? "Usuario" : "Usuario") : "Sistema");
        return new TarjetaDocumento(Etiqueta(c.EntityName, c.FieldName), campos);
    }

    /// <summary>Como <c>eventLabel</c>: el campo con su etiqueta; un campo genérico lleva la entidad delante; sin etiqueta, la entidad.</summary>
    internal static string Etiqueta(string entidad, string campo)
    {
        var ent = TrackingDocumentoTexto.DeListaBlanca(EntidadEtiqueta, entidad);
        if (CampoEtiqueta.TryGetValue(campo, out var etiqueta))
            return CamposGenericos.Contains(campo) && ent is not null ? $"{ent}: {etiqueta.ToLowerInvariant()}" : etiqueta;
        return ent is null ? "Cambio de configuración" : $"{ent}: cambio";
    }

    /// <summary>Un tiempo en milisegundos como lo lee una persona (MENOR 8l), con el formato de LOG QX: «850 ms», «1,50 s».</summary>
    internal static string Duracion(long ms) => LogQxPdfMapper.Duracion(ms)!;

    internal static bool EsProtegido(string entidad, string campo) =>
        CamposProtegidos.Contains(campo)
        || Palabras(campo).Concat(Palabras(entidad)).Any(PalabrasProtegidas.Contains);

    private static IEnumerable<string> Palabras(string? s)
    {
        if (string.IsNullOrEmpty(s))
            yield break;
        var actual = new System.Text.StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            var corte = ch is '_' or '.' or '-' or ' ' || (char.IsUpper(ch) && i > 0 && char.IsLower(s[i - 1]));
            if (corte && actual.Length > 0)
            {
                yield return actual.ToString();
                actual.Clear();
            }

            if (char.IsLetterOrDigit(ch))
                actual.Append(ch);
        }

        if (actual.Length > 0)
            yield return actual.ToString();
    }

    /// <summary>
    /// Valor imprimible (<c>parseAuditValue</c> de la pantalla, en lista blanca): vacío → «—»; campo protegido → «Valor protegido»;
    /// campo fuera de la lista → «Valor actualizado»; booleano con su etiqueta; minutos/ms; palabra conocida; correo enmascarado;
    /// destinatarios contados; listas y objetos resumidos. NUNCA el JSON ni un texto libre o un identificador.
    /// </summary>
    internal static string Valor(string entidad, string campo, string? crudo)
    {
        if (string.IsNullOrWhiteSpace(crudo))
            return TrackingDocumentoTexto.Vacio;
        if (EsProtegido(entidad, campo))
            return ValorProtegido;
        if (!CampoEtiqueta.ContainsKey(campo))
            return ValorActualizado;

        JsonElement e;
        try
        {
            using var doc = JsonDocument.Parse(crudo);
            e = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            e = JsonSerializer.SerializeToElement(crudo);
        }

        return e.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => TrackingDocumentoTexto.Vacio,
            JsonValueKind.True or JsonValueKind.False => Booleano(campo, e.GetBoolean()),
            JsonValueKind.Number => campo.EndsWith("_ms", StringComparison.Ordinal)
                ? Duracion(e.TryGetInt64(out var ms) ? ms : 0)
                : e.TryGetInt64(out var n) ? TrackingDocumentoTexto.Miles(n) : ValorActualizado,
            JsonValueKind.String => Texto(campo, e.GetString()),
            JsonValueKind.Array => Lista(campo, e),
            JsonValueKind.Object => e.EnumerateObject().Any() ? "Varios datos" : "Sin configuración",
            _ => ValorActualizado,
        };
    }

    private static string Booleano(string campo, bool v)
    {
        if (campo.EndsWith("_enabled", StringComparison.Ordinal) || BooleanosHabilitada.Contains(campo))
            return v ? "Habilitada" : "Deshabilitada";
        if (campo == "is_active")
            return v ? "Activa" : "Inactiva";
        return v ? "Sí" : "No";
    }

    private static string Texto(string campo, string? s)
    {
        if (TrackingDocumentoTexto.Presente(s) is not { } t)
            return TrackingDocumentoTexto.Vacio;
        if (campo == "email")
            return TrackingPdfPrivacidad.Correo(t);
        if (string.Equals(t, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "false", StringComparison.OrdinalIgnoreCase))
            return Booleano(campo, string.Equals(t, "true", StringComparison.OrdinalIgnoreCase));
        return PalabraValor.TryGetValue(t, out var palabra) ? palabra : ValorActualizado;
    }

    private static string Lista(string campo, JsonElement arreglo)
    {
        var n = arreglo.GetArrayLength();
        if (n == 0)
            return "Ninguno";
        if (campo == "tramite_state_email_recipients")
            return n == 1 ? "1 destinatario" : $"{TrackingDocumentoTexto.Miles(n)} destinatarios";
        var palabras = arreglo.EnumerateArray()
            .Select(x => x.ValueKind == JsonValueKind.String && x.GetString() is { } s && PalabraValor.TryGetValue(s, out var p) ? p : null)
            .ToList();
        return palabras.All(p => p is not null) ? string.Join(", ", palabras) : n == 1 ? "1 elemento" : $"{TrackingDocumentoTexto.Miles(n)} elementos";
    }
}

/// <summary>
/// Feature B (Oleada 2) — PDF de la auditoría de permisos individuales (<c>PermissionAuditView.tsx</c>): la MISMA lectura que
/// <c>GET /api/v1/security/permission-audit</c> (<c>QueryPermissionAuditHandler</c>, mismo alcance por compañía) con los MISMOS
/// filtros, todos los registros, del más antiguo al más reciente, en tabla compacta.
/// <para>
/// LISTA BLANCA: acción, valor y motivo de rechazo por diccionario. El resultado sale de <c>Outcome</c> («Aplicado»/«Rechazado»),
/// nunca del código de motivo (JULES: hay cambios aceptados que guardan un código, p. ej. el alcance de clientes). El código de
/// motivo, los slugs y los identificadores no se imprimen. Correos enmascarados; el nombre de la persona, tal cual.
/// </para>
/// </summary>
internal static class AuditoriaPermisosPdfMapper
{
    public const string Modulo = "Seguridad";
    public const string Titulo = "Auditoría de permisos";
    public const string SinRegistros = "No hay registros de auditoría que coincidan con los filtros.";

    internal static readonly IReadOnlyDictionary<string, string> Accion = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["READ"] = "Consultó los permisos",
        ["GRANT"] = "Otorgó",
        ["DENY"] = "Denegó",
        ["REVOKE"] = "Volvió al rol",
        ["MODULE_SNAPSHOT"] = "Cambió el módulo completo",
        ["ROLE_CHANGE_PURGE"] = "Limpieza por cambio de rol",
        ["PII_REVEAL_CONFIRMED"] = "Confirmó ver datos personales",
        ["CLIENT_SCOPE_CHANGED"] = "Cambió los clientes visibles",
    };

    /// <summary>La misma acción como intento, para los registros rechazados (no afirma lo que no pasó).</summary>
    internal static readonly IReadOnlyDictionary<string, string> AccionIntentada = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["READ"] = "Intento de consultar los permisos",
        ["GRANT"] = "Intento de otorgar",
        ["DENY"] = "Intento de denegar",
        ["REVOKE"] = "Intento de volver al rol",
        ["MODULE_SNAPSHOT"] = "Intento de cambiar el módulo completo",
        ["ROLE_CHANGE_PURGE"] = "Intento de limpieza por cambio de rol",
        ["PII_REVEAL_CONFIRMED"] = "Intento de confirmar ver datos personales",
        ["CLIENT_SCOPE_CHANGED"] = "Intento de cambiar los clientes visibles",
    };

    internal static readonly IReadOnlyDictionary<string, string> MotivoRechazo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["OUT_OF_CAP"] = "Ese permiso queda fuera de lo que puedes otorgar.",
        ["OT_NOT_APPLICABLE"] = "Los permisos del organismo de tránsito no aplican a usuarios de una compañía.",
        ["NOT_ENFORCED"] = "Ese permiso aún no se controla por usuario, por eso no se puede otorgar.",
        ["EXCLUDED"] = "Ese permiso no se configura individualmente.",
        ["SELF"] = "No puedes modificar tus propios permisos.",
        ["TARGET_IS_ADMIN"] = "Solo el Super Admin modifica los permisos de otro administrador.",
        ["TARGET_SUPERADMIN"] = "Los Super Admin no tienen permisos individuales.",
        ["OUT_OF_SCOPE"] = "El usuario no pertenece a la compañía sobre la que operas.",
        ["USER_NOT_FOUND"] = "El usuario ya no existe.",
        ["OVERRIDE_NOT_FOUND"] = "Ese permiso ya estaba como lo dicta el rol.",
        ["PERMISSION_NOT_FOUND"] = "Ese permiso ya no existe en el catálogo.",
        ["MODULE_NOT_FOUND"] = "Ese módulo ya no existe en el catálogo.",
        ["INVITATION_PENDING"] = "Los permisos individuales se podrán configurar cuando el usuario acepte la invitación.",
        ["INVALID_EFFECT"] = "La acción solicitada no es válida.",
        ["FAMILY_CREATE_REQUIRES_READ"] = "Para habilitar «Crear» primero debe estar habilitado «Ver» en ese tipo de servicio.",
        ["PII_CONFIRMATION_REQUIRED"] = "Para otorgar este permiso debes confirmar el acceso a datos personales.",
        ["OVERRIDE_CONFLICT"] = "Otra persona modificó este permiso al mismo tiempo.",
    };

    public static string NombreArchivo(Guid? userId) => userId is { } id ? $"auditoria-permisos-{id}" : "auditoria-permisos";

    /// <param name="registros">Del más antiguo al más reciente.</param>
    /// <param name="conCompania">Columna «Compañía» (la pantalla la muestra en modo Super Admin).</param>
    public static TrackingDocumento Mapear(IReadOnlyList<PermissionAuditRecord> registros, bool conCompania, IReadOnlyList<CampoFicha> filtros)
    {
        ArgumentNullException.ThrowIfNull(registros);
        ArgumentNullException.ThrowIfNull(filtros);
        var ficha = new List<CampoFicha> { new("Registros", TrackingDocumentoTexto.Miles(registros.Count)) };
        ficha.AddRange(filtros);

        var columnas = new List<ColumnaTabla> { new("Fecha", 1.05f), new("Administrador", 1.4f), new("Usuario", 1.4f) };
        if (conCompania)
            columnas.Add(new ColumnaTabla("Compañía", 1.3f));
        columnas.AddRange([new ColumnaTabla("Permiso", 1.5f), new ColumnaTabla("Acción", 1.5f), new ColumnaTabla("Cambio", 1.3f)]);

        var filas = registros.Select(r =>
        {
            var fila = new List<string> { FlitDocumentDate.Format(r.CreatedAt), Persona(r.ActorName, r.ActorEmail), Persona(r.TargetName, r.TargetEmail) };
            if (conCompania)
                fila.Add(r.TenantName ?? "");
            fila.AddRange([Permiso(r), AccionYResultado(r), Cambio(r)]);
            return (IReadOnlyList<string>)fila;
        }).ToList();

        return new TrackingDocumento(Modulo, Titulo, "Permisos individuales", ficha,
            [new SeccionTabla("Registros", columnas, filas, SinRegistros)]);
    }

    internal static string Persona(string? nombre, string? correo) =>
        TrackingDocumentoTexto.Presente(nombre) ?? (TrackingDocumentoTexto.Presente(correo) is { } c ? TrackingPdfPrivacidad.Correo(c) : TrackingDocumentoTexto.Vacio);

    internal static string Permiso(PermissionAuditRecord r)
    {
        if (r.Action == "READ")
            return "Todos los permisos del usuario";
        if (TrackingDocumentoTexto.Presente(r.PermissionName) is { } permiso)
            return TrackingDocumentoTexto.Presente(r.ModuleName) is { } m ? $"{permiso} ({m})" : permiso;
        if (TrackingDocumentoTexto.Presente(r.ModuleName) is { } modulo)
            return $"Módulo completo: {modulo}";
        return r.PermissionSlug is null && r.ModuleCode is null ? TrackingDocumentoTexto.Vacio : "Permiso";
    }

    internal static string AccionYResultado(PermissionAuditRecord r)
    {
        if (string.Equals(r.Outcome, "OK", StringComparison.Ordinal))
            return $"{TrackingDocumentoTexto.DeListaBlanca(Accion, r.Action) ?? "Cambió un permiso"} · Aplicado";
        // Rechazado: la acción se nombra como INTENTO; «Otorgó · Rechazado» afirmaría algo que no pasó (REX).
        var intento = TrackingDocumentoTexto.DeListaBlanca(AccionIntentada, r.Action) ?? "Intento de cambiar un permiso";
        var motivo = r.ReasonCode is { } c && MotivoRechazo.TryGetValue(c, out var m) ? $": {m}" : "";
        return $"{intento} · Rechazado{motivo}";
    }

    internal static string Cambio(PermissionAuditRecord r)
    {
        if (r.Action == "READ")
            return "Sin cambios";
        if (r.ValueBefore is null && r.ValueAfter is null)
            return TrackingDocumentoTexto.Vacio;
        var cambio = $"{ValorPermiso(r.ValueBefore)} → {ValorPermiso(r.ValueAfter)}";
        // Rechazado: no se aplicó; se dice lo que se INTENTÓ (REX/GIA), no un resultado.
        return string.Equals(r.Outcome, "OK", StringComparison.Ordinal) ? cambio : $"Se intentó: {cambio} (no se aplicó)";
    }

    internal static string ValorPermiso(string? v) => TrackingDocumentoTexto.Presente(v) switch
    {
        null => "Lo que dicta el rol",
        "allow" => "Habilitado",
        "deny" => "Denegado",
        _ => "Valor actualizado",
    };
}
