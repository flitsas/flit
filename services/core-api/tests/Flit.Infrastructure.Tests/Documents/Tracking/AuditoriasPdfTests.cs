using System.Text.RegularExpressions;
using Flit.Admin.Application.Auditing.GetAdminAuditLog;
using Flit.Admin.Application.Companies.TransitOffices.GetTenantAuditLog;
using Flit.Admin.Application.Plataforma.Mandatos;
using Flit.Admin.Domain.Plataforma.PersonaNatural;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Security.Domain.PermissionOverrides;
using FluentAssertions;
using Xunit;

namespace Flit.Infrastructure.Tests.Documents.Tracking;

/// <summary>
/// Feature B (Oleada 2) — texto de los PDF de auditorías de admin (usuario, compañía, permisos) y de historiales de versiones
/// (tarifas, contenido PN, formato de mandato, caja): listas blancas, enmascarado de IP y correos, campos protegidos, orden
/// ascendente, títulos que no afirman lo que no se completó; y el PDF real con pdftotext.
/// </summary>
public sealed partial class AuditoriasPdfTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 15, 0, 0, TimeSpan.Zero); // 10:00 en Colombia
    private static readonly Guid Usuario = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid Operador = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private static readonly string[] Prohibidas =
    [
        .. Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking.TrackingPdfSaneo.PalabrasProhibidas,
        "sk-", "apikey", "token", "sha256", "password", "kyverum", "verifik",
    ];

    private static string Todo(TrackingDocumento d) =>
        string.Join("\n", new[] { d.Modulo, d.Titulo, d.Referencia }
            .Concat(d.Ficha.SelectMany(c => new[] { c.Etiqueta, c.Valor }))
            .Concat(d.Secciones.SelectMany(s => new[] { s.Titulo, s.Vacio, s.Nota ?? "" }.Concat(s switch
            {
                SeccionLinea l => l.Tarjetas.SelectMany(t => new[] { t.Titulo, t.Marca ?? "" }.Concat(t.Campos.SelectMany(c => new[] { c.Etiqueta, c.Valor }))),
                SeccionTabla t => t.Columnas.Select(c => c.Encabezado).Concat(t.Filas.SelectMany(f => f)),
                _ => [],
            }))));

    /// <summary>Ni identificadores (uuid), ni correos completos, ni IP completas, ni códigos con «_», ni tecnología.</summary>
    private static void Limpio(string texto)
    {
        UuidRegex().IsMatch(texto).Should().BeFalse("un identificador interno no se imprime");
        CorreoCompletoRegex().IsMatch(texto).Should().BeFalse("los correos van enmascarados");
        IpCompletaRegex().IsMatch(texto).Should().BeFalse("la IP va enmascarada");
        texto.Should().NotContain("_");
        foreach (var p in Prohibidas)
            texto.ToLowerInvariant().Should().NotContain(p.ToLowerInvariant(), $"«{p}» no debe salir en el PDF");
    }

    [GeneratedRegex(@"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex UuidRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]{3,}@[A-Za-z0-9\-]+\.")]
    private static partial Regex CorreoCompletoRegex();

    [GeneratedRegex(@"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b")]
    private static partial Regex IpCompletaRegex();

    // ── IP ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("190.24.10.20", "190.24.***.***")]
    [InlineData("::ffff:190.24.10.20", "190.24.***.***")]
    [InlineData("2800:e2:1a00:5a::7", "2800:e2::****")]
    [InlineData("no-es-una-ip", "No se muestra")]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void Ip_Enmascarada(string? ip, string? esperado) => TrackingPdfPrivacidad.Ip(ip).Should().Be(esperado);

    // ── Auditoría de usuario ──────────────────────────────────────────────

    private static AdminAuditLogEntryResponse Evento(
        string? operacion = "update", string? resultado = "success", string? antes = null, string? despues = null, string? ip = "190.24.10.20",
        string? actor = "Ana Admin", string? correoActor = "ana.admin@empresa.com", Guid? actorId = null, string? modulo = "users", int minuto = 0) =>
        new(Guid.NewGuid(), null, "COMPANY", modulo, "users", operacion, resultado, "AUTH_LOCKED_OUT", actorId ?? Operador, "user", Usuario, ip,
            T0.AddMinutes(minuto), actor, correoActor, "Carlos Usuario", null, antes, despues);

    // HU #15253 — la línea del cambio de documento imprime trámite, documento y motivo; los ids no salen.
    [Fact]
    public void CambioDeDocumento_ImprimeTramiteDocumentoYMotivo_SinIdentificadores()
    {
        var linea = Evento(
            modulo: "tramites",
            antes: """{"archivo":"soat_previo.pdf","attachmentIds":["11111111-1111-1111-1111-111111111111"]}""",
            despues: """{"tramite":"FT3-0000001","documento":"soat","archivo":"soat.pdf","motivo":"Era de otro vehículo"}""")
            with { EntityName = "tramite_documento" };

        var t = AuditoriaUsuarioPdfMapper.Tarjeta(linea);

        // La tarjeta imprime «antes → después»; trámite, documento y motivo solo tienen «después».
        t.Campos.Single(c => c.Etiqueta == "Motivo").Valor.Should().EndWith("Era de otro vehículo");
        t.Campos.Select(c => c.Etiqueta).Should().Contain("Trámite").And.Contain("Documento").And.Contain("Archivo");
        t.Campos.Should().NotContain(c => c.Valor.Contains("11111111-1111"));
        AuditoriaUsuarioPdfMapper.Tarjeta(linea with { EntityName = "users" })
            .Campos.Should().NotContain(c => c.Etiqueta == "Motivo");
    }

    [Fact]
    public void Usuario_Exito_TituloEnPasado_ConPorSobreModuloEIpEnmascarada()
    {
        var t = AuditoriaUsuarioPdfMapper.Tarjeta(Evento());

        t.Titulo.Should().Be("Actualizó los datos");
        t.Marca.Should().BeNull();
        t.Campos.Select(c => (c.Etiqueta, c.Valor)).Should().Equal(
            ("Fecha y hora", "02/11/2026 10:00"), ("Por", "Ana Admin"), ("Sobre", "Carlos Usuario"), ("Módulo", "Usuarios"), ("IP", "190.24.***.***"));
    }

    [Fact]
    public void Usuario_InicioDeSesion_ElActorEsElPropioUsuario_SinSobreRepetido()
    {
        // Así lo escribe CredentialVerifier: actor = afectado = el usuario que inicia sesión.
        var login = Evento("login", actor: "Carlos Usuario", correoActor: "carlos@empresa.com", actorId: Usuario);

        var t = AuditoriaUsuarioPdfMapper.Tarjeta(login);

        t.Campos.Single(c => c.Etiqueta == "Por").Valor.Should().Be("Carlos Usuario");
        t.Campos.Should().NotContain(c => c.Etiqueta == "Sobre");
        AuditoriaUsuarioPdfMapper.Tarjeta(Evento("suspend")).Campos.Single(c => c.Etiqueta == "Sobre").Valor.Should().Be("Carlos Usuario");
    }

    [Fact]
    public void Usuario_Fallido_ElTituloNoAfirmaQueSeHizo_NiImprimeElCodigoDeError()
    {
        var t = AuditoriaUsuarioPdfMapper.Tarjeta(Evento("suspend", "failure"));

        t.Titulo.Should().Be("Suspensión de la cuenta");
        t.Marca.Should().Be("No se completó");
        t.MarcaDeAlerta.Should().BeTrue();
        Todo(new TrackingDocumento("m", "t", "r", [], [new SeccionLinea("s", [t], "v", false)])).Should().NotContain("AUTH");
        AuditoriaUsuarioPdfMapper.OperacionIntentada.Keys.Should().BeEquivalentTo(AuditoriaUsuarioPdfMapper.Operacion.Keys);
        AuditoriaUsuarioPdfMapper.Tarjeta(Evento("operacion_nueva")).Titulo.Should().Be("Cambio registrado");
    }

    [Theory]
    [InlineData("Ana Admin", "ana@x.com", true, "Ana Admin")]
    [InlineData(null, "ana.admin@empresa.com", true, "an***@empresa.com")]
    [InlineData(null, null, true, "Usuario no disponible")]
    [InlineData(null, null, false, "Sistema")]
    public void Usuario_Actor_NombreOCorreoEnmascarado(string? nombre, string? correo, bool conId, string esperado) =>
        AuditoriaUsuarioPdfMapper.Actor(nombre, correo, conId ? Operador : null).Should().Be(esperado);

    [Fact]
    public void Usuario_AntesYDespues_SoloListaBlanca_CorreoEnmascarado_ElRestoResumido()
    {
        var cambios = AuditoriaUsuarioPdfMapper.Cambios(
            """{"nombre":"Carlos","correo":"carlos@empresa.com","roles":["Gestor"],"passwordHash":"abc","rolAsignado":"Gestor"}""",
            """{"nombre":"Carlos P.","correo":"carlos.nuevo@empresa.com","roles":["Gestor","Admin"],"passwordHash":"xyz","rolAsignado":"Gestor"}""");

        cambios.Should().Equal(
            ("Nombre", "Carlos → Carlos P."),
            ("Correo", "Correo actualizado"),
            ("Roles", "Gestor → Gestor, Admin"),
            ("Cambios", "Otros datos actualizados"));
        AuditoriaUsuarioPdfMapper.Cambios("no es json", null).Should().BeEmpty();
        AuditoriaUsuarioPdfMapper.Cambios("""{"correo":"ana@empresa.com"}""", """{"correo":"bruno@otra.com"}""")
            .Should().Equal([("Correo", "an***@empresa.com → br***@otra.com")], "si se distinguen enmascarados, se muestran");
        AuditoriaUsuarioPdfMapper.Cambios("""{"rolAsignado":"Gestor"}""", """{"rolAsignado":"8a1f0000-0000-4000-8000-000000000001"}""")
            .Should().Equal(("Rol asignado", "Gestor → Rol sin nombre"));
        AuditoriaUsuarioPdfMapper.Cambios("""{"roles":["Gestor"]}""", """{"roles":["Gestor","8a1f0000-0000-4000-8000-000000000001"]}""")
            .Should().Equal(("Roles", "Gestor → Gestor, Rol sin nombre"));
    }

    [Fact]
    public void Usuario_Documento_Ascendente_FichaConElNombre_SinDatosSensibles()
    {
        var d = AuditoriaUsuarioPdfMapper.Mapear(Usuario,
            [Evento("login", minuto: 1), Evento("update", antes: """{"correo":"a@b.co"}""", despues: """{"correo":"c@b.co"}""", minuto: 2), Evento("login_failed", "failure", minuto: 3)],
            AuditoriaUsuarioPdfMapper.Filtros("users", null, "failure", T0, null));

        d.Ficha.Select(c => (c.Etiqueta, c.Valor)).Should().Equal(
            ("Usuario", "Carlos Usuario"), ("Eventos", "3"), ("Módulo", "Usuarios"), ("Resultado", "No se completó"), ("Desde", "02/11/2026 10:00"));
        ((SeccionLinea)d.Secciones.Single()).Tarjetas.Select(t => t.Titulo).Should().Equal("Inició sesión", "Actualizó los datos", "Intento de inicio de sesión fallido");
        Limpio(Todo(d));
    }

    // ── Historial de la compañía ──────────────────────────────────────────

    [Theory]
    [InlineData("tenant_settings", "consultation_provider_config", """{"url":"https://api.x.co","apiKey":"sk-1"}""", "Valor protegido")]
    [InlineData("tenant_settings", "avaluo_provider_config", "{}", "Valor protegido")]
    [InlineData("tenant_settings", "provider_api_key", "\"sk-1\"", "Valor protegido")]
    [InlineData("tenant_product_credentials", "VERIFIK_TOKEN", "\"configurada\"", "Valor protegido")]
    [InlineData("TenantProductCredential", "codigo", "\"x\"", "Valor protegido")]
    [InlineData("tenant_settings", "capital_social", "\"1000\"", "Valor actualizado")]
    [InlineData("tenant_settings", "terms_url", "\"https://x.co/t\"", "Valor actualizado")]
    [InlineData("tenant_settings", "signature_vault_enabled", "true", "Habilitada")]
    [InlineData("tenant_settings", "generate_improntas", "false", "Deshabilitada")]
    [InlineData("tenant", "is_active", "false", "Inactiva")]
    [InlineData("tenant_settings", "block_procedure_family_traspaso", "true", "Sí")]
    [InlineData("tenant_settings", "runt_failover_timeout_ms", "1500", "1,50 s")]
    [InlineData("tenant_settings", "runt_failover_timeout_ms", "850", "850 ms")]
    [InlineData("tenant_settings", "notification_channel", "\"whatsapp\"", "WhatsApp")]
    [InlineData("tenant_settings", "notification_target", "\"texto libre del motivo\"", "Valor actualizado")]
    [InlineData("tenant_settings", "payment_methods", "[\"email\",\"sms\"]", "Correo, SMS")]
    [InlineData("tenant_whitelist_users", "email", "\"vieja.cuenta@empresa.com\"", "vi***@empresa.com")]
    [InlineData("tenant_settings", "tramite_state_email_recipients", "[\"a@x.co\",\"b@x.co\",\"c@x.co\"]", "3 destinatarios")]
    [InlineData("tenant_transit_office_grants", "transit_office_ids", "[\"8a1f0000-0000-4000-8000-000000000001\"]", "1 elemento")]
    [InlineData("tenant_transit_office_grants", "transit_office_id", "\"8a1f0000-0000-4000-8000-000000000001\"", "Valor actualizado")]
    [InlineData("tenant_settings", "tramite_state_email_recipients", "[]", "Ninguno")]
    [InlineData("tenant_settings", "fines_query_source", "{\"a\":1}", "Varios datos")]
    [InlineData("tenant_settings", "fines_query_source", "{}", "Sin configuración")]
    [InlineData("tenant_settings", "signature_vault_enabled", null, "—")]
    public void Compania_Valor_PorListaBlanca_NuncaSecretosNiTextoLibre(string entidad, string campo, string? crudo, string esperado) =>
        AuditoriaCompaniaPdfMapper.Valor(entidad, campo, crudo).Should().Be(esperado);

    [Theory]
    [InlineData("tenant_settings", "signature_vault_enabled", "Bóveda de firmas")]
    [InlineData("tenant_whitelist_users", "email", "Lista blanca de usuarios: correo electrónico")]
    [InlineData("tenant_settings", "campo_nuevo", "Configuración: cambio")]
    [InlineData("entidad_nueva", "campo_nuevo", "Cambio de configuración")]
    public void Compania_Etiqueta_PorListaBlanca(string entidad, string campo, string esperado) =>
        AuditoriaCompaniaPdfMapper.Etiqueta(entidad, campo).Should().Be(esperado);

    [Fact]
    public void Compania_Documento_OperadorPorNombre_SinNombreUsuario_SinOperadorSistema()
    {
        var otro = Guid.NewGuid();
        var d = AuditoriaCompaniaPdfMapper.Mapear("Empresa A S.A.S.",
        [
            new AuditLogEntryResponse("tenant_settings", "signature_vault_enabled", "false", "true", Operador, T0),
            new AuditLogEntryResponse("tenant_settings", "consultation_provider_config", "{\"apiKey\":\"sk-1\"}", "{\"apiKey\":\"sk-2\"}", otro, T0.AddMinutes(1)),
            new AuditLogEntryResponse("tenant", "is_active", "true", "false", null, T0.AddMinutes(2)),
        ], new Dictionary<Guid, string> { [Operador] = "Olga Operadora" }, []);

        var t = ((SeccionLinea)d.Secciones.Single()).Tarjetas;
        t.Select(x => x.Campos.Single(c => c.Etiqueta == "Por").Valor).Should().Equal("Olga Operadora", "Usuario", "Sistema");
        t[0].Campos.Select(c => (c.Etiqueta, c.Valor)).Should().Contain([("Antes", "Deshabilitada"), ("Después", "Habilitada")]);
        Limpio(Todo(d));
    }

    // ── Auditoría de permisos ─────────────────────────────────────────────

    private static PermissionAuditRecord Registro(string accion, string resultado, string? motivo = null, string? antes = null, string? despues = "allow",
        string? actor = "Olga Operadora", string? permiso = "Ver trámites", string? modulo = "Trámites") =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Empresa A S.A.S.", Operador, actor, "olga.op@empresa.com", Usuario, null, "carlos.usuario@empresa.com",
            "tramites", "tramites", "tramites.read", accion, resultado, motivo, antes, despues, Guid.NewGuid(), T0, permiso, modulo);

    [Theory]
    [InlineData("GRANT", "OK", null, "Otorgó · Aplicado")]
    [InlineData("CLIENT_SCOPE_CHANGED", "OK", "TODOS>ESPECIFICOS:3", "Cambió los clientes visibles · Aplicado")]
    [InlineData("GRANT", "REJECTED", "SELF", "Intento de otorgar · Rechazado: No puedes modificar tus propios permisos.")]
    [InlineData("GRANT", "REJECTED", "CODIGO_NUEVO", "Intento de otorgar · Rechazado")]
    [InlineData("REVOKE", "REJECTED", "OUT_OF_CAP", "Intento de volver al rol · Rechazado: Ese permiso queda fuera de lo que puedes otorgar.")]
    [InlineData("ACCION_NUEVA", "REJECTED", null, "Intento de cambiar un permiso · Rechazado")]
    [InlineData("ACCION_NUEVA", "OK", null, "Cambió un permiso · Aplicado")]
    public void Permisos_AccionYResultado_DesdeOutcome_SinCodigos(string accion, string resultado, string? motivo, string esperado) =>
        AuditoriaPermisosPdfMapper.AccionYResultado(Registro(accion, resultado, motivo)).Should().Be(esperado);

    [Fact]
    public void Permisos_PermisoCambioYPersona()
    {
        AuditoriaPermisosPdfMapper.Permiso(Registro("GRANT", "OK")).Should().Be("Ver trámites (Trámites)");
        AuditoriaPermisosPdfMapper.Permiso(Registro("READ", "OK")).Should().Be("Todos los permisos del usuario");
        AuditoriaPermisosPdfMapper.Permiso(Registro("MODULE_SNAPSHOT", "OK", permiso: null)).Should().Be("Módulo completo: Trámites");
        AuditoriaPermisosPdfMapper.Permiso(Registro("GRANT", "OK", permiso: null, modulo: null)).Should().Be("Permiso", "nunca el slug");
        AuditoriaPermisosPdfMapper.Cambio(Registro("GRANT", "OK", antes: null, despues: "deny")).Should().Be("Lo que dicta el rol → Denegado");
        AuditoriaPermisosPdfMapper.Cambio(Registro("READ", "OK")).Should().Be("Sin cambios");
        AuditoriaPermisosPdfMapper.Cambio(Registro("REVOKE", "REJECTED", "OUT_OF_CAP", antes: "deny", despues: null))
            .Should().Be("Se intentó: Denegado → Lo que dicta el rol (no se aplicó)");
        AuditoriaPermisosPdfMapper.ValorPermiso("raro").Should().Be("Valor actualizado");
        AuditoriaPermisosPdfMapper.Persona(null, "carlos.usuario@empresa.com").Should().Be("ca***@empresa.com");
    }

    [Fact]
    public void Permisos_Documento_ConYSinCompania_Limpio()
    {
        var registros = new[] { Registro("GRANT", "OK"), Registro("REVOKE", "REJECTED", "OUT_OF_CAP", "deny", null, actor: null) };

        var sin = AuditoriaPermisosPdfMapper.Mapear(registros, conCompania: false, []);
        var con = AuditoriaPermisosPdfMapper.Mapear(registros, conCompania: true, []);

        ((SeccionTabla)sin.Secciones.Single()).Columnas.Select(c => c.Encabezado).Should().Equal("Fecha", "Administrador", "Usuario", "Permiso", "Acción", "Cambio");
        ((SeccionTabla)con.Secciones.Single()).Columnas[3].Encabezado.Should().Be("Compañía");
        Limpio(Todo(sin));
        Limpio(Todo(con));
    }

    // ── Historiales ───────────────────────────────────────────────────────

    private static TarifaPnView Tarifa(int dias, string estado, long valor, string? autor = "Ana Admin") => new(
        Guid.NewGuid(), "DERECHOS_TRANSITO", Guid.NewGuid(), "TRASPASO", "Traspaso", Guid.NewGuid(), "05001", "Medellín", valor,
        new DateOnly(2026, 11, 2).AddDays(dias), dias < 30 ? new DateOnly(2026, 11, 2).AddDays(29) : null, estado, T0.AddDays(dias), Guid.NewGuid(), null, null, autor);

    [Fact]
    public void Tarifa_Ascendente_ConCargoTramiteYOrganismo_PesosYEstado()
    {
        var d = HistorialesPdfMapper.Tarifa([Tarifa(30, "vigente", 1250000), Tarifa(0, "cerrada", 980000, autor: null)], "Plataforma");

        d.Ficha.Select(c => (c.Etiqueta, c.Valor)).Should().Equal(
            ("Cargo", "Derechos de tránsito"), ("Trámite", "Traspaso"), ("Organismo de tránsito", "Medellín"), ("Versiones", "2"));
        ((SeccionTabla)d.Secciones.Single()).Filas.Select(f => string.Join("|", f)).Should().Equal(
            "02/11/2026|01/12/2026|$ 980.000|Anterior|02/11/2026 10:00|—",
            "02/12/2026|Sin fecha de cierre|$ 1.250.000|Vigente|02/12/2026 10:00|Ana Admin");
        Limpio(Todo(d));
    }

    [Fact]
    public void ContenidoYFormatoYCaja_Ascendentes_SinIdsNiHuellas()
    {
        var contenido = HistorialesPdfMapper.ContenidoPn([new ResumenVersionContenidoPn(2, T0.AddDays(1), Operador, 7, 1), new ResumenVersionContenidoPn(1, T0, null, 5, 2)]);
        ((SeccionTabla)contenido.Secciones.Single()).Filas.Select(f => f[0]).Should().Equal("1", "2");

        var formato = HistorialesPdfMapper.FormatoMandato(
            new MandateFormatDetailView(new MandateFormatView("MANDATO_X", "Mandato X", "fixed", null, true, 2, 1, T0), "CUERPO",
                [new MandateFormatVersionInfo(2, "sha-2", T0.AddDays(1), Operador), new MandateFormatVersionInfo(1, "sha-1", T0, null)]),
            new Dictionary<Guid, string>());
        ((SeccionTabla)formato.Secciones.Single()).Filas.Select(f => string.Join("|", f)).Should().Equal("v1|Sistema|02/11/2026 10:00", "v2|Usuario|03/11/2026 10:00");
        formato.Ficha.Should().Contain(new CampoFicha("Versión vigente", "v2"));

        var pocos = HistorialesPdfMapper.CajaAnulacion([new CambioVentanaAnulacionView(10, 20, "Ana Caja", T0)], 50);
        ((SeccionTabla)pocos.Secciones.Single()).Nota.Should().BeNull("con menos de 50 cambios están todos");

        foreach (var d in new[] { contenido, formato, pocos })
            Limpio(Todo(d));
    }

    [Fact]
    public void Usuario_Filtros_CompaniaPorNombreYTipoPorListaBlanca_NuncaElId()
    {
        var f = AuditoriaUsuarioPdfMapper.Filtros(null, null, null, null, null, "Renting Andino S.A.S.", "RENTING");
        f.Should().Contain(new CampoFicha("Compañía u organismo", "Renting Andino S.A.S.")).And.Contain(new CampoFicha("Tipo de compañía", "Renting"));
        AuditoriaUsuarioPdfMapper.Filtros(null, null, null, null, null, null, "TIPO_RARO").Should().BeEmpty("un tipo fuera de la lista no se imprime");
    }

    [Fact]
    public void Caja_MismoInstante_OrdenEstableYRepetible()
    {
        var a = new CambioVentanaAnulacionView(10, 20, "Ana", T0);
        var b = new CambioVentanaAnulacionView(5, 15, "Beto", T0);
        var uno = (SeccionTabla)HistorialesPdfMapper.CajaAnulacion([a, b], 50).Secciones.Single();
        var otro = (SeccionTabla)HistorialesPdfMapper.CajaAnulacion([b, a], 50).Secciones.Single();
        otro.Filas.Select(f => string.Join("|", f)).Should().Equal(uno.Filas.Select(f => string.Join("|", f)), "el orden no depende del orden de llegada");
    }

    // ── PDF real ──────────────────────────────────────────────────────────

    private static readonly string[] PdftotextRutas = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    private static string? Pdftotext(byte[] pdf)
    {
        var exe = PdftotextRutas.FirstOrDefault(File.Exists);
        if (exe is null)
            return null;
        var dir = Directory.CreateTempSubdirectory("auditoria-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, [archivo, "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static byte[] Pdf(TrackingDocumento d) => new TrackingDocumentoPdfGenerator().Generate(d, T0);

    private static IReadOnlyList<TrackingDocumento> Muestras()
    {
        var eventos = Enumerable.Range(0, 14).Select(i => i switch
        {
            0 => Evento("create", minuto: i, antes: null, despues: """{"nombre":"Carlos Usuario","correo":"carlos@empresa.com","roles":["Gestor"]}"""),
            3 => Evento("login_failed", "failure", minuto: i, ip: "::ffff:181.50.7.9", actor: "Carlos Usuario", correoActor: "carlos@empresa.com", actorId: Usuario),
            5 => Evento("assign_role", minuto: i, antes: """{"rolAsignado":"Gestor"}""", despues: """{"rolAsignado":"Administrador"}"""),
            7 => Evento("suspend", "failure", minuto: i, actor: null),
            9 => Evento("update", minuto: i, antes: """{"correo":"carlos@empresa.com","telefono":"3001234567"}""", despues: """{"correo":"carlos.p@empresa.com","telefono":"3009999999"}"""),
            _ => Evento(i % 2 == 0 ? "login" : "logout", minuto: i, ip: i % 4 == 0 ? "2800:e2:1a00:5a::7" : "190.24.10.20",
                actor: "Carlos Usuario", correoActor: "carlos@empresa.com", actorId: Usuario),
        }).ToList();
        var usuario = AuditoriaUsuarioPdfMapper.Mapear(Usuario, eventos, AuditoriaUsuarioPdfMapper.Filtros("users", null, null, T0, null));

        var compania = AuditoriaCompaniaPdfMapper.Mapear("Empresa Demo FLIT S.A.S.",
        [
            new AuditLogEntryResponse("tenant_settings", "signature_vault_enabled", "false", "true", Operador, T0),
            new AuditLogEntryResponse("tenant_settings", "consultation_provider_config", "{\"provider\":\"x\",\"apiKey\":\"sk-1\"}", "{\"provider\":\"y\",\"apiKey\":\"sk-2\"}", Operador, T0.AddMinutes(5)),
            new AuditLogEntryResponse("tenant_settings", "tramite_state_email_recipients", "[\"a@x.co\"]", "[\"a@x.co\",\"b@x.co\"]", Operador, T0.AddMinutes(9)),
            new AuditLogEntryResponse("tenant_whitelist_users", "email", null, "\"nueva.persona@empresa.com\"", null, T0.AddMinutes(12)),
            new AuditLogEntryResponse("tenant_settings", "runt_failover_timeout_ms", "1500", "3000", Operador, T0.AddMinutes(20)),
            new AuditLogEntryResponse("tenant_product_credentials", "VERIFIK_TOKEN", null, "\"configurada\"", Operador, T0.AddMinutes(25)),
            new AuditLogEntryResponse("TenantDomain", "reason", null, "\"Motivo libre con datos\"", Operador, T0.AddMinutes(30)),
            new AuditLogEntryResponse("tenant", "is_active", "true", "false", Operador, T0.AddMinutes(40)),
        ], new Dictionary<Guid, string> { [Operador] = "Olga Operadora" }, [new CampoFicha("Desde", "01/11/2026")]);

        var permisos = AuditoriaPermisosPdfMapper.Mapear(
        [
            Registro("GRANT", "OK"), Registro("DENY", "OK", antes: "allow", despues: "deny"), Registro("REVOKE", "REJECTED", "OUT_OF_CAP", "deny", null),
            Registro("CLIENT_SCOPE_CHANGED", "OK", "TODOS>ESPECIFICOS:3", null, null), Registro("READ", "OK", actor: null),
        ], conCompania: true, [new CampoFicha("Usuario", "Carlos Usuario")]);

        var tarifa = HistorialesPdfMapper.Tarifa([Tarifa(-60, "cerrada", 980000), Tarifa(-30, "cerrada", 1100000, null), Tarifa(0, "vigente", 1250000), Tarifa(30, "futura", 1300000)], "Plataforma");
        var contenido = HistorialesPdfMapper.ContenidoPn(Enumerable.Range(1, 6).Select(v => new ResumenVersionContenidoPn(v, T0.AddDays(v * 7), Operador, 5 + v, v % 3)).ToList());
        var formato = HistorialesPdfMapper.FormatoMandato(
            new MandateFormatDetailView(new MandateFormatView("MANDATO_GENERAL", "Mandato general", "fixed", null, true, 3, 1, T0), "CUERPO",
                [new MandateFormatVersionInfo(1, "a", T0, null), new MandateFormatVersionInfo(2, "b", T0.AddDays(3), Operador), new MandateFormatVersionInfo(3, "c", T0.AddDays(9), Operador)]),
            new Dictionary<Guid, string> { [Operador] = "Olga Operadora" });
        var caja = HistorialesPdfMapper.CajaAnulacion(Enumerable.Range(0, 50).Select(i => new CambioVentanaAnulacionView(i, i + 5, i % 2 == 0 ? "Ana Caja" : null, T0.AddMinutes(-i * 30))).ToList(), 50);
        return [usuario, compania, permisos, tarifa, contenido, formato, caja];
    }

    [Fact]
    public void PdfReal_LosSiete_TraenSuTitulo_YNadaSensible()
    {
        var textos = Muestras().Select(d => (d.Titulo, Texto: Pdftotext(Pdf(d)))).ToList();
        Assert.SkipWhen(textos.Any(t => t.Texto is null), "pdftotext no está instalado en esta máquina");

        foreach (var (titulo, texto) in textos)
        {
            texto.Should().Contain(titulo);
            Limpio(texto!);
            texto.Should().NotContain("3001234567").And.NotContain("3009999999");
        }

        textos[0].Texto.Should().Contain("190.24.***.***").And.Contain("Suspensión de la cuenta").And.Contain("Otros datos actualizados");
        textos[1].Texto.Should().Contain("Valor protegido").And.Contain("2 destinatarios").And.NotContain("Motivo libre");
    }

    [Fact]
    public void PdfReal_UnaTablaLarga_RepiteElEncabezado()
    {
        var registros = Enumerable.Range(0, 400).Select(i => Registro(i % 2 == 0 ? "GRANT" : "DENY", "OK")).ToList();
        var texto = Pdftotext(Pdf(AuditoriaPermisosPdfMapper.Mapear(registros, conCompania: true, [])));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");

        Regex.Count(texto!, "Administrador").Should().BeGreaterThan(5, "el encabezado se repite en cada página");
    }

    // Uso manual: TRACKING_DOC_PDF_OUT=/ruta/dir dotnet test --filter AuditoriasPdfTests.Muestra
    [Fact]
    public void Muestra_EscribeLosPdfDeEjemplo_SiSePide()
    {
        var dir = Environment.GetEnvironmentVariable("TRACKING_DOC_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con TRACKING_DOC_PDF_OUT");
        Directory.CreateDirectory(dir!);
        string[] nombres = ["auditoria-usuario", "auditoria-compania", "auditoria-permisos", "historial-tarifa", "versiones-contenido-pn", "versiones-formato-mandato", "historial-anulacion-caja"];
        foreach (var (d, n) in Muestras().Zip(nombres))
            File.WriteAllBytes(Path.Combine(dir!, n + ".pdf"), Pdf(d));
        File.WriteAllBytes(Path.Combine(dir!, "auditoria-usuario-vacia.pdf"), Pdf(AuditoriaUsuarioPdfMapper.Mapear(Usuario, [], [])));
    }
}
