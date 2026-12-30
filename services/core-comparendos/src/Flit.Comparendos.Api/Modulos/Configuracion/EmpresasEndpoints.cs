using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Catalogos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Configuracion;

/// <summary>
/// Parametrizador por empresa (HU #13473; ADO #12977, §7.10-7.11). El SuperAdmin activa las capacidades contratadas, la
/// integración del contraventor, el conjunto de plantillas y si se exige representante legal (RN-006). El administrador
/// de la gestora edita solo su correo: canal, remitente, correo de respuesta, CC/BCC por tipo, destinatarios de reportes
/// y correos de alerta operativa. Todo queda auditado (RN-010).
/// </summary>
public static partial class EmpresasEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record CopiaDto(string Correo, IReadOnlyList<string> Tipos);

    public sealed record ConfiguracionDto(
        Guid EmpresaId,
        string? EmpresaNombre,
        bool HasRightPetitionModule,
        bool AllowsContravenerConsultation,
        bool AllowsContravenerChange,
        bool HasOcrAccess,
        bool HasReportesModule,
        string NotificationChannel,
        string CanalCorreo,
        string? RemitenteNombre,
        string? CorreoRespuesta,
        IReadOnlyList<CopiaDto> Cc,
        IReadOnlyList<CopiaDto> Bcc,
        string TipoIntegracionConductor,
        string ConjuntoPlantillas,
        bool RequiereRepresentanteLegal,
        IReadOnlyList<string> DestinatariosReportes,
        IReadOnlyList<string> CorreosAlertaOperativa,
        string? EmpresaNit,
        bool DpAutomaticoActivo,
        int DpAutomaticoTopeDiario,
        bool DpInsistenciaAutomaticaActiva,
        bool ConsultarResoluciones);

    /// <summary>HU #14614: enciende el envío automático de derechos de petición y fija cuántos se envían por día.</summary>
    /// <remarks>Lo que no llega no se toca: quien solo cambia el tope no vuelve a encender lo que otra persona apagó.</remarks>
    /// <param name="InsistenciaActiva">DP 2.0: insistir solo cuando el organismo deja vencer el plazo. No depende de <paramref name="Activo"/>.</param>
    public sealed record CambioEnvioAutomaticoDp(bool? Activo, int? TopeDiario, bool? InsistenciaActiva = null);

    public const int TopeDiarioMaximo = 500;

    /// <summary>La empresa elegida de la lista de la plataforma (<c>GET /admin/empresas/plataforma</c>).</summary>
    public sealed record NuevaEmpresa(Guid Id);

    public sealed record CambioCapacidades(
        bool HasRightPetitionModule,
        bool AllowsContravenerConsultation,
        bool AllowsContravenerChange,
        bool HasOcrAccess,
        bool HasReportesModule,
        string TipoIntegracionConductor,
        bool RequiereRepresentanteLegal,
        // HU #13882: el juego de plantillas sigue al canal de Trámites; se acepta y se ignora (pantallas viejas).
        string? ConjuntoPlantillas = null,
        // Frente 7: consultar también las resoluciones SIMIT en el ciclo del NIT. Ausente = no cambia (pantallas que no lo envían).
        bool? ConsultarResoluciones = null);

    /// <summary>El canal de correo ya no se elige aquí (HU #13882): sale del «Enrutamiento de notificaciones» de Trámites.</summary>
    public sealed record CambioCorreo(
        string? CanalCorreo,
        string? RemitenteNombre,
        string? CorreoRespuesta,
        IReadOnlyList<CopiaDto>? Cc,
        IReadOnlyList<CopiaDto>? Bcc,
        IReadOnlyList<string>? DestinatariosReportes,
        IReadOnlyList<string>? CorreosAlertaOperativa);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/configuracion", Propia).RequirePermiso(Permisos.ConfiguracionVer);
        api.MapPut("/configuracion/correo", GuardarCorreoPropio).RequirePermiso(Permisos.ConfiguracionEditar);

        var admin = api.MapGroup("/admin/empresas").RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
        admin.MapGet("", Listar);
        admin.MapGet("/plataforma", DePlataforma);
        admin.MapPost("", Registrar);
        admin.MapGet("/{id:guid}/configuracion", DeEmpresa);
        admin.MapPut("/{id:guid}/capacidades", GuardarCapacidades);
        // HU #14614: enviar documentos legales sin que nadie los dispare es del SuperAdmin, igual que las capacidades.
        admin.MapPut("/{id:guid}/envio-automatico-dp", GuardarEnvioAutomaticoDp);
        admin.MapPut("/{id:guid}/correo", GuardarCorreoDeEmpresa);
        admin.MapGet("/{id:guid}/auditoria", Historial);
        admin.MapPut("/{id:guid}/nits/{nitId:guid}/consulta-contrato", GuardarConsultaContratoNit);
        // HU #13843: la conexión con la API de contratos es del ambiente, no de una empresa.
        api.MapPost("/admin/contratos/probar", ProbarContratos).RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
    }

    private static async Task<IResult> ProbarContratos(Contraventor.IApiContratos contratos, CancellationToken ct) =>
        Results.Ok(await contratos.ProbarAsync(ct).ConfigureAwait(false));

    public static ConfiguracionDto Dto(ConfiguracionEmpresa c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(c.TenantId, c.EmpresaNombre, c.HasRightPetitionModule, c.AllowsContravenerConsultation, c.AllowsContravenerChange, c.HasOcrAccess,
            c.HasReportesModule, c.NotificationChannel.ToString(), c.CanalCorreo.ToString(), c.RemitenteNombre, c.CorreoRespuesta, Copias(c.Cc), Copias(c.Bcc),
            c.TipoIntegracionConductor.ToString(), c.ConjuntoPlantillas.ToString(), c.RequiereRepresentanteLegal, c.DestinatariosReportes, c.CorreosAlertaOperativa,
            ConDv(c.EmpresaNit), c.DpAutomaticoActivo, c.DpAutomaticoTopeDiario, c.DpInsistenciaAutomaticaActiva, c.ConsultarResoluciones);
    }

    public static IReadOnlyList<CopiaDto> Copias(string json) =>
        JsonSerializer.Deserialize<List<CopiaDto>>(string.IsNullOrWhiteSpace(json) ? "[]" : json, Json) ?? [];

    /// <summary>Correos de copia que aplican a un tipo de comunicación (lista de tipos vacía = todos).</summary>
    public static IReadOnlyList<string> CopiasPara(string json, TipoComunicacion tipo) =>
        Copias(json).Where(c => c.Tipos.Count == 0 || c.Tipos.Contains(tipo.ToString())).Select(c => c.Correo).ToList();

    private static async Task<IResult> Propia(UsuarioActual usuario, Capacidades capacidades, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(null, obligatoria: false) ?? throw new ReglaException("EMPRESA_REQUERIDA", "Elige una empresa.", StatusCodes.Status400BadRequest);
        return Results.Ok(Dto(await capacidades.DeAsync(tenant, ct, usuario.EmpresaNombre).ConfigureAwait(false)));
    }

    private static async Task<IResult> GuardarCorreoPropio(CambioCorreo pedido, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Auditoria auditoria, Reloj reloj, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        var config = await capacidades.DeAsync(tenant, ct, usuario.EmpresaNombre).ConfigureAwait(false);
        AplicarCorreo(config, pedido, auditoria, usuario, reloj);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(Dto(config));
    }

    private static async Task<IResult> Listar(string? buscar, ComparendosDb db, CancellationToken ct)
    {
        var q = db.ConfiguracionesEmpresa.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(buscar))
            q = q.Where(c => c.EmpresaNombre != null && EF.Functions.ILike(c.EmpresaNombre, $"%{buscar.Trim()}%"));
        var filas = await q.OrderBy(c => c.EmpresaNombre).Select(c => new
        {
            id = c.TenantId,
            nombre = c.EmpresaNombre ?? c.TenantId.ToString(),
            c.HasRightPetitionModule,
            c.HasOcrAccess,
            c.HasReportesModule,
            c.AllowsContravenerChange,
            c.AllowsContravenerConsultation,
            comparendosActivos = db.Comparendos.Count(x => x.TenantId == c.TenantId && x.Activo),
            monitoreo = db.IdentificacionesMonitoreadas.Any(i => i.TenantId == c.TenantId && i.Activo) || db.PlacasMonitoreadas.Any(p => p.TenantId == c.TenantId && p.Activo),
            consultas = db.ConfiguracionesConsultas.Where(k => k.TenantId == c.TenantId).Select(k => (EstadoConfiguracionConsultas?)k.Estado).FirstOrDefault(),
            representante = db.RepresentantesLegales.Any(r => r.TenantId == c.TenantId && r.Activo),
            c.CorreoRespuesta,
        }).ToListAsync(ct).ConfigureAwait(false);
        var textos = await TextosAprobados.LeerAsync(db, ct).ConfigureAwait(false);
        // Estado de configuración (Epic GDC-3): azul activa, gris inactiva (consultas pausadas), naranja pendiente de
        // configuración, con lo que le falta para operar. La regla vive en FaltantesEmpresa (también la usa /admin/resumen).
        return Results.Ok(filas.Select(f =>
        {
            var faltantes = FaltantesEmpresa.Calcular(f.monitoreo, f.consultas, f.HasRightPetitionModule, f.AllowsContravenerChange, f.representante, textos.Tiene(f.id));
            return new
            {
                f.id, f.nombre, f.HasRightPetitionModule, f.HasOcrAccess, f.HasReportesModule, f.AllowsContravenerChange, f.AllowsContravenerConsultation,
                f.comparendosActivos, estadoConfiguracion = FaltantesEmpresa.Estado(f.consultas, faltantes), faltantes,
                // Rediseño R2: si tiene el correo para respuestas (sin él se bloquean el DP y el cambio de contraventor).
                correoRespuesta = !string.IsNullOrWhiteSpace(f.CorreoRespuesta),
            };
        }));
    }

    /// <summary>
    /// Empresas de la plataforma con Comparendos encendido, para elegir al registrar (hallazgos B2-1 y B2-4). Trae el nombre
    /// y el NIT de la plataforma, con el dígito de verificación calculado, y si ya está registrada aquí.
    /// </summary>
    private static async Task<IResult> DePlataforma(IEmpresasPlataforma plataforma, ComparendosDb db, CancellationToken ct)
    {
        var empresas = await ListaPlataformaAsync(plataforma, ct).ConfigureAwait(false);
        var registradas = (await db.ConfiguracionesEmpresa.AsNoTracking().Select(c => c.TenantId).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        return Results.Ok(empresas.Select(e => new { e.Id, e.Nombre, nit = ConDv(e.NitBase), registrada = registradas.Contains(e.Id) }));
    }

    /// <summary>
    /// Alta de una empresa en Comparendos antes de que alguno de sus usuarios entre. Se elige de la lista de la plataforma:
    /// solo una empresa con el producto encendido, y su nombre y NIT salen de allá, no se escriben.
    /// </summary>
    private static async Task<IResult> Registrar(NuevaEmpresa pedido, IEmpresasPlataforma plataforma, Capacidades capacidades, Auditoria auditoria, ComparendosDb db, CancellationToken ct)
    {
        var empresa = (await ListaPlataformaAsync(plataforma, ct).ConfigureAwait(false)).FirstOrDefault(e => e.Id == pedido.Id)
            ?? throw new ReglaException("EMPRESA_SIN_PRODUCTO", "Esa empresa no tiene Comparendos encendido en la plataforma. Enciéndelo en Administración de compañías → Productos.");
        var existe = await db.ConfiguracionesEmpresa.AnyAsync(c => c.TenantId == empresa.Id, ct).ConfigureAwait(false);
        var config = await capacidades.DeAsync(empresa.Id, ct, empresa.Nombre).ConfigureAwait(false);
        if (!existe)
        {
            config.EmpresaNit = empresa.NitBase;
            auditoria.Registrar(empresa.Id, "configuracion_empresa", empresa.Id, "CREAR",
                new CambioCampo("empresa_nombre", null, empresa.Nombre), new CambioCampo("empresa_nit", null, empresa.NitBase));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return Results.Ok(Dto(config));
    }

    /// <summary>
    /// Al abrir una empresa, su nombre y su NIT se ponen al día con la plataforma (la dueña de esos datos). Si la
    /// plataforma no responde, se muestra lo último guardado.
    /// </summary>
    private static async Task<IResult> DeEmpresa(Guid id, IEmpresasPlataforma plataforma, Capacidades capacidades, Auditoria auditoria, ComparendosDb db, ILoggerFactory logs,
        CancellationToken ct)
    {
        if (!await db.ConfiguracionesEmpresa.AnyAsync(c => c.TenantId == id, ct).ConfigureAwait(false))
            throw ReglaException.NoEncontrado("La empresa");
        // Por Capacidades, para que el canal de correo ya venga actualizado desde Trámites (HU #13882).
        var config = await capacidades.DeAsync(id, ct).ConfigureAwait(false);
        IReadOnlyList<EmpresaPlataforma>? empresas = null;
        try
        {
            empresas = await plataforma.ListarAsync(ct).ConfigureAwait(false);
        }
        catch (global::Grpc.Core.RpcException ex)
        {
            LogPlataformaNoResponde(logs.CreateLogger(typeof(EmpresasEndpoints)), id, ex.StatusCode);
        }

        if (empresas?.FirstOrDefault(e => e.Id == id) is { } empresa)
        {
            var cambios = Auditoria.Diferencias(("empresa_nombre", config.EmpresaNombre, empresa.Nombre), ("empresa_nit", config.EmpresaNit, empresa.NitBase));
            if (cambios.Length > 0)
            {
                (config.EmpresaNombre, config.EmpresaNit) = (empresa.Nombre, empresa.NitBase);
                auditoria.Registrar(id, "configuracion_empresa", id, "SINCRONIZAR", cambios);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }

        return Results.Ok(Dto(config));
    }

    private static async Task<IReadOnlyList<EmpresaPlataforma>> ListaPlataformaAsync(IEmpresasPlataforma plataforma, CancellationToken ct)
    {
        const string NoDisponible = "No se pudo leer la lista de empresas de la plataforma. Intenta de nuevo en unos minutos.";
        try
        {
            return await plataforma.ListarAsync(ct).ConfigureAwait(false)
                ?? throw new ReglaException("PLATAFORMA_NO_DISPONIBLE", NoDisponible, StatusCodes.Status503ServiceUnavailable);
        }
        catch (global::Grpc.Core.RpcException)
        {
            throw new ReglaException("PLATAFORMA_NO_DISPONIBLE", NoDisponible, StatusCodes.Status503ServiceUnavailable);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer la empresa {Empresa} en la plataforma ({Codigo}); se muestra lo último guardado.")]
    private static partial void LogPlataformaNoResponde(ILogger logger, Guid empresa, global::Grpc.Core.StatusCode codigo);

    private static string? ConDv(string? nitBase) => nitBase is { } nit ? $"{nit}-{Nit.DigitoVerificacion(nit)}" : null;

    /// <summary>
    /// HU #14614: enciende o apaga el envío automático y fija el tope diario. Exige el módulo de derechos de petición. Encender no
    /// envía nada por sí solo: además hace falta un texto de la carta aprobado.
    /// </summary>
    private static async Task<IResult> GuardarEnvioAutomaticoDp(Guid id, CambioEnvioAutomaticoDp pedido, ComparendosDb db, IConfiguration configuration, Auditoria auditoria, UsuarioActual usuario, Reloj reloj, CancellationToken ct)
    {
        var c = await db.ConfiguracionesEmpresa.FirstOrDefaultAsync(x => x.TenantId == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La empresa");
        if (pedido is { Activo: null, TopeDiario: null, InsistenciaActiva: null })
            throw new ReglaException("SIN_CAMBIOS", "Indica si el envío automático queda encendido o cuál es el tope diario.");
        var (activo, tope, insistencia) = (pedido.Activo ?? c.DpAutomaticoActivo, pedido.TopeDiario ?? c.DpAutomaticoTopeDiario, pedido.InsistenciaActiva ?? c.DpInsistenciaAutomaticaActiva);
        if (tope is < 1 or > TopeDiarioMaximo)
            throw new ReglaException("TOPE_INVALIDO", $"El tope diario va de 1 a {TopeDiarioMaximo} cartas e insistencias.");
        if ((pedido.Activo is true || pedido.InsistenciaActiva is true) && !c.HasRightPetitionModule)
            throw ReglaException.Conflicto("CAPACIDAD_DP_INACTIVA", "La empresa no tiene habilitados los derechos de petición: habilítalos antes de encender el envío automático.");
        // Con sus respuestas en un correo que FLIT no lee, ninguna insistencia saldría: se dice aquí y no todos los días en el resumen.
        if (pedido.InsistenciaActiva is true && !Correo.RemitenteDp.ContestaAFlit(Correo.RemitenteDp.CorreoDeRespuesta(c.CorreoRespuesta, configuration), c.CanalCorreo, configuration))
            throw ReglaException.Conflicto("RESPUESTAS_FUERA_DE_FLIT", c.CanalCorreo == CanalCorreo.FlitSmtp
                ? "Los organismos le contestan a esta empresa en un correo que FLIT no lee: no sabríamos si ya respondieron antes de insistir. Quita el correo de respuesta propio de la empresa para encenderla."
                : "Esta empresa envía desde su propio correo y ahí le contestan los organismos: FLIT no lo lee y no sabría si ya respondieron antes de insistir.");

        var cambios = Auditoria.Diferencias(
            ("dp_automatico_activo", c.DpAutomaticoActivo, activo),
            ("dp_automatico_tope_diario", (int)c.DpAutomaticoTopeDiario, tope),
            ("dp_insistencia_automatica_activa", c.DpInsistenciaAutomaticaActiva, insistencia));
        if (cambios.Length == 0)
            return Results.Ok(Dto(c));

        var (enciende, apaga) = ((!c.DpAutomaticoActivo && activo) || (!c.DpInsistenciaAutomaticaActiva && insistencia), (c.DpAutomaticoActivo && !activo) || (c.DpInsistenciaAutomaticaActiva && !insistencia));
        var accion = enciende == apaga ? "ACTUALIZAR" : enciende ? "ACTIVAR" : "DESACTIVAR";
        (c.DpAutomaticoActivo, c.DpAutomaticoTopeDiario, c.DpInsistenciaAutomaticaActiva) = (activo, (short)tope, insistencia);
        (c.ActualizadoEn, c.ActualizadoPor) = (reloj.Ahora, usuario.Id);
        auditoria.Registrar(id, "configuracion_empresa", id, accion, cambios);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(Dto(c));
    }

    private static async Task<IResult> GuardarCapacidades(Guid id, CambioCapacidades pedido, ComparendosDb db, Auditoria auditoria, UsuarioActual usuario, Reloj reloj, CancellationToken ct)
    {
        var c = await db.ConfiguracionesEmpresa.FirstOrDefaultAsync(x => x.TenantId == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La empresa");
        if (!Enum.TryParse<TipoIntegracionConductor>(pedido.TipoIntegracionConductor, true, out var integracion))
            throw new ReglaException("INTEGRACION_INVALIDA", "La integración del contraventor debe ser Manual o ApiRenting.");

        var consultarResoluciones = pedido.ConsultarResoluciones ?? c.ConsultarResoluciones;
        var cambios = Auditoria.Diferencias(
            ("has_right_petition_module", c.HasRightPetitionModule, pedido.HasRightPetitionModule),
            ("allows_contravener_consultation", c.AllowsContravenerConsultation, pedido.AllowsContravenerConsultation),
            ("allows_contravener_change", c.AllowsContravenerChange, pedido.AllowsContravenerChange),
            ("has_ocr_access", c.HasOcrAccess, pedido.HasOcrAccess),
            ("has_reportes_module", c.HasReportesModule, pedido.HasReportesModule),
            ("tipo_integracion_conductor", c.TipoIntegracionConductor, integracion),
            ("requiere_representante_legal", c.RequiereRepresentanteLegal, pedido.RequiereRepresentanteLegal),
            ("consultar_resoluciones", c.ConsultarResoluciones, consultarResoluciones));
        if (cambios.Length == 0)
            return Results.Ok(Dto(c));

        var activaCambio = !c.AllowsContravenerChange && pedido.AllowsContravenerChange;
        var cambiaConsulta = c.AllowsContravenerConsultation != pedido.AllowsContravenerConsultation || c.TipoIntegracionConductor != integracion;
        (c.HasRightPetitionModule, c.AllowsContravenerConsultation, c.AllowsContravenerChange, c.HasOcrAccess, c.HasReportesModule) =
            (pedido.HasRightPetitionModule, pedido.AllowsContravenerConsultation, pedido.AllowsContravenerChange, pedido.HasOcrAccess, pedido.HasReportesModule);
        (c.TipoIntegracionConductor, c.RequiereRepresentanteLegal, c.ConsultarResoluciones) = (integracion, pedido.RequiereRepresentanteLegal, consultarResoluciones);
        // HU #14614: sin el módulo de derechos de petición no puede haber envío automático.
        var (apagaAutomatico, apagaInsistencia) = (!c.HasRightPetitionModule && c.DpAutomaticoActivo, !c.HasRightPetitionModule && c.DpInsistenciaAutomaticaActiva);
        if (apagaAutomatico)
            c.DpAutomaticoActivo = false;
        if (apagaInsistencia)
            c.DpInsistenciaAutomaticaActiva = false;
        (c.ActualizadoEn, c.ActualizadoPor) = (reloj.Ahora, usuario.Id);
        auditoria.Registrar(id, "configuracion_empresa", id, "ACTUALIZAR", cambios);
        if (apagaAutomatico)
            auditoria.Registrar(id, "configuracion_empresa", id, "ACTUALIZAR", new CambioCampo("dp_automatico_activo", true, false));
        if (apagaInsistencia)
            auditoria.Registrar(id, "configuracion_empresa", id, "ACTUALIZAR", new CambioCampo("dp_insistencia_automatica_activa", true, false));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        // Al activar el cambio de contraventor, los comparendos activos sin solicitud pasan a «sin solicitar» (S-34);
        // al encender o apagar la consulta por API, los que no tienen conductor se recalculan con las casillas de cada NIT
        // (HU #13712): pendientes de consulta si su NIT la usa, asignación manual si no.
        if (activaCambio)
        {
            await db.Comparendos.Where(x => x.TenantId == id && x.Activo && x.EstadoCambioContraventor == EstadoCambioContraventor.NoAplica)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.EstadoCambioContraventor, EstadoCambioContraventor.SinSolicitar), ct).ConfigureAwait(false);
        }

        if (cambiaConsulta)
            await Contraventor.ConsultaPorApi.RecalcularAsync(db, id, ct).ConfigureAwait(false);

        return Results.Ok(Dto(c));
    }

    /// <summary>Casilla de un NIT para consultar el conductor en la API de contratos (HU #13712). Solo el SuperAdmin.</summary>
    public sealed record CambioConsultaContrato(bool Activo);

    private static async Task<IResult> GuardarConsultaContratoNit(Guid id, Guid nitId, CambioConsultaContrato pedido, ComparendosDb db, Auditoria auditoria, UsuarioActual usuario,
        Reloj reloj, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var nit = await db.IdentificacionesMonitoreadas.FirstOrDefaultAsync(n => n.Id == nitId && n.TenantId == id && n.EliminadoEn == null, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El NIT");
        if (nit.ConsultaContratoApi != pedido.Activo)
        {
            auditoria.Registrar(id, "identificacion_monitoreada", nit.Id, "ACTUALIZAR", new CambioCampo("consulta_contrato_api", nit.ConsultaContratoApi, pedido.Activo));
            (nit.ConsultaContratoApi, nit.ActualizadoEn, nit.ActualizadoPor) = (pedido.Activo, reloj.Ahora, usuario.Id);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await Contraventor.ConsultaPorApi.RecalcularAsync(db, id, ct).ConfigureAwait(false);
        }

        return Results.Ok(Monitoreo.MonitoreoEndpoints.ANit(nit));
    }

    private static async Task<IResult> GuardarCorreoDeEmpresa(Guid id, CambioCorreo pedido, ComparendosDb db, Auditoria auditoria, UsuarioActual usuario, Reloj reloj, CancellationToken ct)
    {
        var c = await db.ConfiguracionesEmpresa.FirstOrDefaultAsync(x => x.TenantId == id, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La empresa");
        AplicarCorreo(c, pedido, auditoria, usuario, reloj);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(Dto(c));
    }

    private static void AplicarCorreo(ConfiguracionEmpresa c, CambioCorreo pedido, Auditoria auditoria, UsuarioActual usuario, Reloj reloj)
    {
        var respuesta = string.IsNullOrWhiteSpace(pedido.CorreoRespuesta) ? null : CatalogosEndpoints.NormalizarCorreos([pedido.CorreoRespuesta]).Single();
        var cc = JsonSerializer.Serialize(NormalizarCopias(pedido.Cc), Json);
        var bcc = JsonSerializer.Serialize(NormalizarCopias(pedido.Bcc), Json);
        var reportes = CatalogosEndpoints.NormalizarCorreos(pedido.DestinatariosReportes ?? []);
        var alertas = CatalogosEndpoints.NormalizarCorreos(pedido.CorreosAlertaOperativa ?? []);
        var remitente = string.IsNullOrWhiteSpace(pedido.RemitenteNombre) ? null : pedido.RemitenteNombre.Trim();
        if (remitente is { Length: > 120 })
            throw new ReglaException("REMITENTE_INVALIDO", "El nombre del remitente admite hasta 120 caracteres.");

        var cambios = Auditoria.Diferencias(
            ("remitente_nombre", c.RemitenteNombre, remitente), ("correo_respuesta", c.CorreoRespuesta, respuesta),
            ("cc", c.Cc, cc), ("bcc", c.Bcc, bcc), ("destinatarios_reportes", string.Join(", ", c.DestinatariosReportes), string.Join(", ", reportes)),
            ("correos_alerta_operativa", string.Join(", ", c.CorreosAlertaOperativa), string.Join(", ", alertas)));
        if (cambios.Length == 0)
            return;

        (c.RemitenteNombre, c.CorreoRespuesta, c.Cc, c.Bcc) = (remitente, respuesta, cc, bcc);
        (c.DestinatariosReportes, c.CorreosAlertaOperativa, c.ActualizadoEn, c.ActualizadoPor) = (reportes, alertas, reloj.Ahora, usuario.Id);
        auditoria.Registrar(c.TenantId, "configuracion_empresa", c.TenantId, "ACTUALIZAR", cambios);
    }

    private static List<CopiaDto> NormalizarCopias(IReadOnlyList<CopiaDto>? copias)
    {
        var lista = new List<CopiaDto>();
        foreach (var copia in copias ?? [])
        {
            var correo = CatalogosEndpoints.NormalizarCorreos([copia.Correo]).SingleOrDefault();
            if (correo is null)
                continue;
            var tipos = (copia.Tipos ?? []).Select(t => Enum.TryParse<TipoComunicacion>(t, true, out var e) ? e.ToString() : throw new ReglaException("TIPO_INVALIDO", $"Tipo de comunicación desconocido: {t}.")).Distinct().ToList();
            if (lista.All(x => x.Correo != correo))
                lista.Add(new CopiaDto(correo, tipos));
        }

        return lista;
    }

    private static async Task<IResult> Historial(Guid id, ComparendosDb db, CancellationToken ct) =>
        Results.Ok(await db.AuditoriasConfiguracion.AsNoTracking().Where(a => a.TenantId == id).OrderByDescending(a => a.RegistradoEn).Take(200)
            .Select(a => new { a.Id, a.Entidad, a.EntidadId, a.Accion, a.Cambios, a.UsuarioNombre, a.RegistradoEn }).ToListAsync(ct).ConfigureAwait(false));
}
