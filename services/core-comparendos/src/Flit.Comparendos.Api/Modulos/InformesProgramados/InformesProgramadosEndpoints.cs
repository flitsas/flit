using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.InformesProgramados;

/// <summary>
/// Frente 6 — <c>/reportes/informes-programados</c>. Todas exigen programar Y ver reportes (lo que sale es el informe gerencial), con
/// el mismo alcance que <c>informe-gerencial.pdf</c>. La escritura del SuperAdmin es la misma excepción acotada de los envíos del
/// Frente 7: solo sobre la empresa de <c>?empresa=</c> y con la marca <c>por_superadmin</c> en la auditoría.
/// </summary>
public static class InformesProgramadosEndpoints
{
    public static WebApplication MapInformesProgramados(this WebApplication app, string prefijo)
    {
        ArgumentNullException.ThrowIfNull(app);
        var g = app.MapGroup($"{prefijo}/reportes/informes-programados").RequirePermiso(Permisos.ReportesProgramar).RequirePermiso(Permisos.ReportesVer);
        g.MapGet("", Listar);
        g.MapPost("", Guardar);
        g.MapDelete("/{id:guid}", Borrar);
        g.MapPost("/{id:guid}/enviar-ahora", EnviarAhora);
        return app;
    }

    /// <summary>La empresa de la petición: la del usuario (con módulo de Reportes) o la que eligió el SuperAdmin. Nada más la elige.</summary>
    private static async Task<Guid> EmpresaAsync(UsuarioActual usuario, Capacidades capacidades, Guid? empresa, Reloj reloj, CancellationToken ct)
    {
        if (usuario.EsSuperAdmin && empresa is null)
            throw new ReglaException("EMPRESA_REQUERIDA", "Elige una empresa para programar el informe gerencial.", StatusCodes.Status400BadRequest);
        var a = await ReportesEndpoints.AlcanceAsync(usuario, capacidades, empresa, null, null, null, reloj, ct).ConfigureAwait(false);
        return a.Tenant!.Value;
    }

    private static async Task<IResult> Listar(Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, CancellationToken ct)
    {
        var tenant = await EmpresaAsync(usuario, capacidades, empresa, reloj, ct).ConfigureAwait(false);
        return Results.Ok(await new RepositorioInformesProgramados(db, reloj).ListarAsync(tenant, usuario.Id, usuario.EsSuperAdmin, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Guardar(Guid? empresa, [FromBody] GuardarInformeProgramadoRequest? body, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db,
        Reloj reloj, Auditoria auditoria, CancellationToken ct)
    {
        var tenant = await EmpresaAsync(usuario, capacidades, empresa, reloj, ct).ConfigureAwait(false);
        return Results.Ok(await new RepositorioInformesProgramados(db, reloj).GuardarAsync(tenant, usuario.Id, body, usuario.EsSuperAdmin, auditoria, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Borrar(Guid id, Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, Auditoria auditoria, CancellationToken ct)
    {
        var tenant = await EmpresaAsync(usuario, capacidades, empresa, reloj, ct).ConfigureAwait(false);
        await new RepositorioInformesProgramados(db, reloj).BorrarAsync(tenant, usuario.Id, id, usuario.EsSuperAdmin, auditoria, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> EnviarAhora(Guid id, Guid? empresa, UsuarioActual usuario, Capacidades capacidades, ComparendosDb db, Reloj reloj, ConsultaBandeja bandeja,
        ServicioCorreo correo, IProductosHabilitados productos, IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILoggerFactory logs, Auditoria auditoria, CancellationToken ct)
    {
        var tenant = await EmpresaAsync(usuario, capacidades, empresa, reloj, ct).ConfigureAwait(false);
        var envio = new EnvioInformesProgramados(db, bandeja, correo, reloj, productos, usuarios, marca, logs.CreateLogger<EnvioInformesProgramados>());
        return await EnviarAhoraAsync(tenant, id, InformeProgramado.Gerencial, usuario, envio, db, reloj, auditoria, ct).ConfigureAwait(false);
    }

    /// <summary>«Enviar ahora» de un informe o de un seguimiento, con los mismos topes. Quien llama ya resolvió la empresa y el permiso.</summary>
    internal static async Task<IResult> EnviarAhoraAsync(Guid tenant, Guid id, string tipo, UsuarioActual usuario, EnvioInformesProgramados envio, ComparendosDb db, Reloj reloj, Auditoria auditoria, CancellationToken ct)
    {
        var (entidad, empresaAuditoria) = (RepositorioInformesProgramados.EntidadDe(tipo), RepositorioInformesProgramados.EmpresaDeAuditoria(tipo, tenant));
        var p = await new RepositorioInformesProgramados(db, reloj, tipo).ParaUsarAsync(tenant, id, usuario.Id, usuario.EsSuperAdmin, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La programación");
        // Los dos topes del Frente 7, con sus mismas constantes. El de la hora es por empresa y cuenta solo los informes; el de los
        // seguimientos es uno para todos, porque los envía FLIT y su auditoría no lleva empresa. El cupo se
        // toma ANTES de enviar y en turno: el conteo, la reserva de los 2 minutos y la fila que consume el cupo van juntos.
        await RepositorioInformesProgramados.EnTurnoAsync(db, tenant, async () =>
        {
            var haceUnaHora = reloj.Ahora - EnvioConsultasProgramadas.VentanaEnviosInmediatos;
            var enviadosEstaHora = await db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == empresaAuditoria && a.Entidad == entidad
                && a.Accion == ProgramacionesDeFlit.EnviarAhora && a.RegistradoEn >= haceUnaHora, ct).ConfigureAwait(false);
            if (enviadosEstaHora >= EnvioConsultasProgramadas.MaxEnviosInmediatosPorHora)
                throw new ReglaException("LIMITE_ENVIOS_INMEDIATOS", "Llegaste al límite de envíos inmediatos por hora; los programados siguen saliendo.", StatusCodes.Status429TooManyRequests);
            var ahora = reloj.Ahora;
            var limite = ahora - EnvioConsultasProgramadas.EsperaEnviarAhora;
            var reservada = await db.InformesProgramados.Where(x => x.Id == p.Id && x.TenantId == tenant && (x.UltimaEjecucion == null || x.UltimaEjecucion <= limite))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UltimaEjecucion, ahora), ct).ConfigureAwait(false);
            if (reservada == 0)
                throw new ReglaException("ENVIO_RECIENTE", tipo == InformeProgramado.Seguimiento ? "Espera 2 minutos entre envíos de este seguimiento." : "Espera 2 minutos entre envíos de este informe.", StatusCodes.Status429TooManyRequests);
            auditoria.Registrar(empresaAuditoria, entidad, p.Id, ProgramacionesDeFlit.EnviarAhora, ProgramacionesDeFlit.Cambios(usuario.EsSuperAdmin, "programacion", null));
            return await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }, ct, tipo).ConfigureAwait(false);
        var resultado = await envio.EnviarAhoraAsync(p, ct).ConfigureAwait(false);
        auditoria.Registrar(empresaAuditoria, entidad, p.Id, RepositorioInformesProgramados.ResultadoEnvioAhora, ProgramacionesDeFlit.Cambios(usuario.EsSuperAdmin, "resultado", resultado));
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        return Results.Ok(new ConsultasPersonalizadasEndpoints.EnvioAhoraDto(resultado));
    }
}
