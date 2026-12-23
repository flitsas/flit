using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Queries.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>
/// Reportes 2.0 — Consultas personalizadas de Comparendos (CONTRATO §4), con el motor compartido de Trámites.
/// Todas las rutas aceptan <c>?empresa=</c> (SuperAdmin; sin ella ve todas las empresas).
/// </summary>
public static class ConsultasPersonalizadasEndpoints
{
    /// <summary>Cómo se nombra la pantalla en los errores de validación (también la usa el envío programado).</summary>
    internal const string Superficie = "las consultas de comparendos";

    /// <summary>Se registra con una línea en <c>Program.Build</c>; no pide servicios propios en DI.</summary>
    public static WebApplication MapConsultasPersonalizadas(this WebApplication app, string prefijo)
    {
        ArgumentNullException.ThrowIfNull(app);
        var g = app.MapGroup($"{prefijo}/reportes/consultas");
        g.MapGet("/fields", Campos).RequirePermiso(Permisos.ReportesConsultas);
        g.MapPost("/run", Ejecutar).RequirePermiso(Permisos.ReportesConsultas);
        g.MapGet("/saved", Listar).RequirePermiso(Permisos.ReportesConsultas);
        g.MapPost("/saved", Guardar).RequirePermiso(Permisos.ReportesConsultas);
        g.MapDelete("/saved/{id:guid}", Borrar).RequirePermiso(Permisos.ReportesConsultas);
        g.MapGet("/programaciones", ListarProgramaciones).RequirePermiso(Permisos.ReportesProgramar);
        g.MapPost("/programaciones", GuardarProgramacion).RequirePermiso(Permisos.ReportesProgramar);
        g.MapDelete("/programaciones/{id:guid}", BorrarProgramacion).RequirePermiso(Permisos.ReportesProgramar);
        // Frente 7: el reporte por correo editable. Mismo permiso que programar: nada nuevo.
        g.MapPost("/programaciones/{id:guid}/enviar-ahora", EnviarAhora).RequirePermiso(Permisos.ReportesProgramar);
        // Devuelven filas reales: además de programar, exigen poder consultar.
        g.MapPost("/programaciones/vista-previa", VistaPrevia).RequirePermiso(Permisos.ReportesProgramar).RequirePermiso(Permisos.ReportesConsultas);
        g.MapGet("/programaciones/texto-sugerido", TextoSugerido).RequirePermiso(Permisos.ReportesProgramar).RequirePermiso(Permisos.ReportesConsultas);
        return app;
    }

    /// <summary>El mismo alcance que Reportes (ReportesEndpoints.AlcanceAsync, R2): la empresa del usuario o la que elige el SuperAdmin.</summary>
    internal static async Task<AlcanceConsulta> AlcanceAsync(UsuarioActual usuario, Capacidades capacidades, Guid? empresa, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa, obligatoria: false);
        if (tenant is { } t && !usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(t, Capacidad.Reportes, ct).ConfigureAwait(false);
        return new AlcanceConsulta(tenant);
    }

    private static void Validar(AlcanceConsulta alcance, QueryDefinition? definicion)
    {
        if (QueryConditionValidator.Validate(alcance.Catalogo, definicion?.Condiciones, Superficie) is { } error)
            throw new ReglaException("CONSULTA_INVALIDA", error);
    }

    private static async Task<IResult> Campos(Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, ConsultaBandeja bandeja, CancellationToken ct)
    {
        var alcance = await AlcanceAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        return Results.Ok(await new ServicioConsultasPersonalizadas(db, bandeja).CamposAsync(alcance, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Ejecutar(Guid? empresa, int? page, int? pageSize, [FromBody] QueryDefinition? definition, UsuarioActual usuario,
        Capacidades capacidades, ComparendosDb db, ConsultaBandeja bandeja, CancellationToken ct)
    {
        var alcance = await AlcanceAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        Validar(alcance, definition);
        var request = QueryNormalizer.BuildRequest(alcance.Catalogo, definition, page, pageSize);
        ComparendoQueryResult resultado;
        try
        {
            resultado = await new ServicioConsultasPersonalizadas(db, bandeja).EjecutarAsync(alcance, request, ct).ConfigureAwait(false);
        }
        catch (SuperAdminQueryTooBroadException ex)
        {
            throw new ReglaException("CONSULTA_DEMASIADO_AMPLIA", ex.Message);
        }

        // §2.4: el SuperAdmin con «todas» deja anotadas las empresas cuyos comparendos vio.
        foreach (var leida in ServicioConsultasPersonalizadas.EmpresasDe(resultado))
            usuario.AnotarLectura(leida);
        return Results.Ok(resultado);
    }

    private static async Task<IResult> Listar(Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, CancellationToken ct)
    {
        var alcance = await AlcanceAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        return Results.Ok(await new RepositorioConsultasGuardadas(db, reloj).ListarAsync(alcance, usuario.Id, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Guardar(Guid? empresa, [FromBody] GuardarConsultaRequest? body, UsuarioActual usuario, Capacidades capacidades,
        ComparendosDb db, Reloj reloj, CancellationToken ct)
    {
        var alcance = await AlcanceAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        Validar(alcance, body?.Definition);
        var input = SavedQuery.BuildInput(alcance.Catalogo, body?.Nombre, body?.Descripcion, body?.Definition);
        return Results.Ok(await new RepositorioConsultasGuardadas(db, reloj).GuardarAsync(alcance, usuario.Id, body?.Id, input, ct).ConfigureAwait(false));
    }

    // ── Programaciones ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// La empresa de un envío. El SuperAdmin de FLIT programa POR una empresa, y solo la de <c>?empresa=</c> (sin ella, 400): esta
    /// regla vale únicamente para el envío programado de consultas; el resto de la operación sigue siendo de cada empresa. Un
    /// usuario solo opera la suya (con <c>?empresa=</c> de otra, 403) y necesita el módulo de Reportes. Nada más elige la empresa:
    /// ni el cuerpo del pedido ni otro parámetro.
    /// </summary>
    private static async Task<Guid> EmpresaProgramacionAsync(UsuarioActual usuario, Capacidades capacidades, Guid? empresa, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa, obligatoria: true)!.Value;
        if (!usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(tenant, Capacidad.Reportes, ct).ConfigureAwait(false);
        return tenant;
    }

    private static async Task<IResult> ListarProgramaciones(Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, CancellationToken ct)
    {
        var tenant = await EmpresaProgramacionAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        return Results.Ok(await new RepositorioProgramaciones(db, reloj).ListarAsync(tenant, usuario.Id, usuario.EsSuperAdmin, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> GuardarProgramacion(Guid? empresa, [FromBody] GuardarProgramacionRequest? body, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db,
        Reloj reloj, Auditoria auditoria, CancellationToken ct)
    {
        var tenant = await EmpresaProgramacionAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        if (body is null)
            throw new ReglaException("PROGRAMACION_INVALIDA", "Falta la programación.");
        // Quién la creó o la editó (y si fue el SuperAdmin) queda en la auditoría en el MISMO guardado que la programación.
        return Results.Ok(await new RepositorioProgramaciones(db, reloj).GuardarAsync(tenant, usuario.Id, body, ct, usuario.EsSuperAdmin, auditoria).ConfigureAwait(false));
    }

    private static async Task<IResult> BorrarProgramacion(Guid id, Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, Auditoria auditoria, CancellationToken ct)
    {
        var tenant = await EmpresaProgramacionAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        await new RepositorioProgramaciones(db, reloj).BorrarAsync(tenant, usuario.Id, id, ct, usuario.EsSuperAdmin).ConfigureAwait(false);
        auditoria.Registrar(tenant, ProgramacionesDeFlit.Entidad, id, ProgramacionesDeFlit.Borrar, ProgramacionesDeFlit.Cambios(usuario.EsSuperAdmin, "programacion", null));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    // ── Reporte por correo (Frente 7) ─────────────────────────────────────────────────────────

    /// <summary>Respuesta de <c>POST /programaciones/{id}/enviar-ahora</c>: el resultado en términos de negocio.</summary>
    public sealed record EnvioAhoraDto(string Resultado);

    /// <summary>Respuesta de <c>POST /programaciones/vista-previa</c>: el correo tal como saldría, con las filas reales de este instante.</summary>
    public sealed record VistaPreviaDto(string Asunto, string Html, int Filas);

    /// <summary>Respuesta de <c>GET /programaciones/texto-sugerido</c>.</summary>
    public sealed record TextoSugeridoDto(string Asunto, string Cuerpo);

    private static async Task<IResult> EnviarAhora(Guid id, Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, ConsultaBandeja bandeja,
        ServicioCorreo correo, IProductosHabilitados productos, IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILoggerFactory logs, Auditoria auditoria, CancellationToken ct)
    {
        var tenant = await EmpresaProgramacionAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        // La programación es de la empresa de la petición (la del usuario, o la de ?empresa= del SuperAdmin) o responde como si no
        // existiera. La manda su dueño o el SuperAdmin (los envíos que armó FLIT los gestiona solo FLIT). El correo sale con el
        // TenantId de la programación, nunca con un dato del pedido.
        var p = await RepositorioProgramaciones.ParaUsarAsync(db, tenant, id, usuario.Id, usuario.EsSuperAdmin, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La programación");
        // Tope por EMPRESA: sin él, crear envíos, mandarlos y borrarlos de nuevo saca correo masivo evadiendo el límite por programación.
        // Cuenta los «enviar ahora» de la última hora en la auditoría; los envíos programados no cuentan y siguen saliendo.
        var haceUnaHora = reloj.Ahora - EnvioConsultasProgramadas.VentanaEnviosInmediatos;
        var enviadosEstaHora = await db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == p.TenantId && a.Entidad == ProgramacionesDeFlit.Entidad
            && a.Accion == ProgramacionesDeFlit.EnviarAhora && a.RegistradoEn >= haceUnaHora, ct).ConfigureAwait(false);
        if (enviadosEstaHora >= EnvioConsultasProgramadas.MaxEnviosInmediatosPorHora)
            throw new ReglaException("LIMITE_ENVIOS_INMEDIATOS", "Llegaste al límite de envíos inmediatos por hora; los programados siguen saliendo.", StatusCodes.Status429TooManyRequests);
        // Un envío cada 2 minutos por programación. Se reserva con un UPDATE condicional: dos clics a la vez no pasan los dos.
        var ahora = reloj.Ahora;
        var limite = ahora - EnvioConsultasProgramadas.EsperaEnviarAhora;
        var reservada = await db.ConsultasProgramadas.Where(x => x.Id == p.Id && (x.UltimaEjecucion == null || x.UltimaEjecucion <= limite))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UltimaEjecucion, ahora), ct).ConfigureAwait(false);
        if (reservada == 0)
            throw new ReglaException("ENVIO_RECIENTE", "Espera 2 minutos entre envíos de este reporte.", StatusCodes.Status429TooManyRequests);
        var envio = new EnvioConsultasProgramadas(db, bandeja, correo, reloj, productos, usuarios, marca, logs.CreateLogger<EnvioConsultasProgramadas>());
        var resultado = await envio.EnviarAhoraAsync(p, ct).ConfigureAwait(false);
        auditoria.Registrar(p.TenantId, ProgramacionesDeFlit.Entidad, p.Id, ProgramacionesDeFlit.EnviarAhora, ProgramacionesDeFlit.Cambios(usuario.EsSuperAdmin, "resultado", resultado));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new EnvioAhoraDto(resultado));
    }

    /// <summary>La consulta del reporte: una de fábrica, o una propia (el SuperAdmin ve las de la empresa que mira). Si no, igual que si no existiera.</summary>
    private static async Task<ConsultaGuardada> ConsultaDelReporteAsync(Guid consultaId, Guid tenant, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var consulta = await db.ConsultasGuardadas.AsNoTracking().FirstOrDefaultAsync(q => q.Id == consultaId, ct).ConfigureAwait(false);
        if (consulta is null || (!consulta.DeFabrica && (consulta.TenantId != tenant || (!usuario.EsSuperAdmin && consulta.UsuarioId != usuario.Id))))
            throw ReglaException.NoEncontrado("La consulta");
        return consulta;
    }

    private static ReglaException SinArmar(string motivo) =>
        new("PROGRAMACION_INVALIDA", motivo.StartsWith("No se envió: ", StringComparison.Ordinal) ? motivo["No se envió: ".Length..] : motivo);

    private static async Task<IResult> VistaPrevia(Guid? empresa, [FromBody] GuardarProgramacionRequest? body, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db,
        Reloj reloj, ConsultaBandeja bandeja, ServicioCorreo correo, IProductosHabilitados productos, IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILoggerFactory logs, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa, obligatoria: true)!.Value;
        if (!usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(tenant, Capacidad.Reportes, ct).ConfigureAwait(false);
        if (body is null)
            throw new ReglaException("PROGRAMACION_INVALIDA", "Falta la programación.");
        // Cada vista previa corre la consulta completa: un tope sencillo por usuario (en memoria de esta réplica).
        if (!LimiteVistaPrevia.Permitir(usuario.Id, reloj.Ahora))
            throw new ReglaException("DEMASIADAS_VISTAS_PREVIAS", "Vas muy rápido: espera un momento antes de actualizar la vista previa.", StatusCodes.Status429TooManyRequests);
        await ConsultaDelReporteAsync(body.ConsultaId, tenant, usuario, db, ct).ConfigureAwait(false);
        if (body.Cuerpo is { Length: > CuerpoCorreo.MaxCuerpo })
            throw new ReglaException("PROGRAMACION_INVALIDA", $"El cuerpo admite hasta {CuerpoCorreo.MaxCuerpo} caracteres.");

        // Si es una programación ya guardada, el corte es el suyo: se ve lo que saldría en el próximo envío. Un usuario ve el
        // de las suyas; el SuperAdmin (con ?empresa=) el de cualquiera de esa empresa.
        DateTimeOffset? corte = null;
        if (body.Id is { } id)
            corte = (await RepositorioProgramaciones.ParaUsarAsync(db, tenant, id, usuario.Id, usuario.EsSuperAdmin, ct).ConfigureAwait(false)
                ?? throw ReglaException.NoEncontrado("La programación")).UltimoCorte;

        var envio = new EnvioConsultasProgramadas(db, bandeja, correo, reloj, productos, usuarios, marca, logs.CreateLogger<EnvioConsultasProgramadas>());
        var a = await envio.ArmarAsync(new EnvioConsultasProgramadas.ParametrosEnvio(tenant, body.ConsultaId, true, [], body.Asunto, body.Cuerpo, corte, SoloVista: true), ct)
            .ConfigureAwait(false);
        if (a.Error is not null)
            throw SinArmar(a.Error);
        return Results.Ok(new VistaPreviaDto(a.Asunto, a.Html, a.Resultado!.Total));
    }

    private static async Task<IResult> TextoSugerido(Guid consultaId, Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa, obligatoria: true)!.Value;
        if (!usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(tenant, Capacidad.Reportes, ct).ConfigureAwait(false);
        await ConsultaDelReporteAsync(consultaId, tenant, usuario, db, ct).ConfigureAwait(false);
        // El análisis no se escribe aquí: va como {{analisis}} y se arma en cada envío con las filas de ese momento.
        var (asunto, cuerpo) = ReporteCorreo.TextoSugerido();
        return Results.Ok(new TextoSugeridoDto(asunto, cuerpo));
    }

    private static async Task<IResult> Borrar(Guid id, Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, CancellationToken ct)
    {
        var alcance = await AlcanceAsync(usuario, capacidades, empresa, ct).ConfigureAwait(false);
        await new RepositorioConsultasGuardadas(db, reloj).BorrarAsync(alcance, usuario.Id, id, ct).ConfigureAwait(false);
        return Results.NoContent();
    }
}
