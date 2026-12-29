using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.InformesProgramados;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>Pestaña «Seguimiento diario» de Reportes (épica #15278). Solo SuperAdmin y siempre de una empresa.</summary>
public static class SeguimientoEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/admin/reportes/seguimiento").RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
        g.MapGet("", Seguimiento);
        g.MapGet("/envios", Envios);
        g.MapPost("/envios", GuardarEnvio);
        g.MapDelete("/envios/{id:guid}", BorrarEnvio);
        g.MapPost("/envios/{id:guid}/enviar-ahora", EnviarAhora);
    }

    /// <param name="desde">«aaaa-MM-ddTHH:mm» en hora de Colombia. Vacío: las 8:00 a. m. del día hábil anterior.</param>
    /// <param name="hasta">Vacío: hasta ahora.</param>
    private static async Task<IResult> Seguimiento(Guid? empresa, string? desde, DateOnly? hasta, UsuarioActual usuario, ServicioSeguimiento seguimiento, Reloj reloj, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa)!.Value;
        var periodo = await seguimiento.PeriodoAsync(desde, hasta, ct).ConfigureAwait(false);
        var d = await seguimiento.CalcularAsync(tenant, periodo, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            d.Empresa,
            periodo = new { periodo.Desde, periodo.Hasta, periodo.HastaAhora, periodo.DesdeElCorte },
            mensaje = MensajeSeguimiento.Armar(d, reloj.Ahora),
            d.Consultas,
            d.Rondas,
            d.ActivosAlInicio,
            d.Activos,
            d.Entraron,
            d.Salieron,
            d.Descuentos,
            d.EnRevision,
        });
    }

    private static async Task<IResult> Envios(Guid? empresa, UsuarioActual usuario, ComparendosDb db, Reloj reloj, CancellationToken ct) =>
        Results.Ok(await Repositorio(db, reloj).ListarAsync(usuario.EmpresaLectura(empresa)!.Value, usuario.Id, esSuperAdmin: true, ct).ConfigureAwait(false));

    private static async Task<IResult> GuardarEnvio(Guid? empresa, [FromBody] GuardarInformeProgramadoRequest? body, UsuarioActual usuario, ComparendosDb db, Reloj reloj, Auditoria auditoria, CancellationToken ct) =>
        Results.Ok(await Repositorio(db, reloj).GuardarAsync(usuario.EmpresaLectura(empresa)!.Value, usuario.Id, body, esSuperAdmin: true, auditoria, ct).ConfigureAwait(false));

    private static async Task<IResult> BorrarEnvio(Guid id, Guid? empresa, UsuarioActual usuario, ComparendosDb db, Reloj reloj, Auditoria auditoria, CancellationToken ct)
    {
        await Repositorio(db, reloj).BorrarAsync(usuario.EmpresaLectura(empresa)!.Value, usuario.Id, id, esSuperAdmin: true, auditoria, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static Task<IResult> EnviarAhora(Guid id, Guid? empresa, UsuarioActual usuario, ComparendosDb db, Reloj reloj, ConsultaBandeja bandeja, ServicioCorreo correo, IProductosHabilitados productos,
        IUsuariosEmpresa usuarios, IMarcaEmpresa marca, ILoggerFactory logs, Auditoria auditoria, CancellationToken ct) =>
        InformesProgramadosEndpoints.EnviarAhoraAsync(usuario.EmpresaLectura(empresa)!.Value, id, InformeProgramado.Seguimiento, usuario,
            new EnvioInformesProgramados(db, bandeja, correo, reloj, productos, usuarios, marca, logs.CreateLogger<EnvioInformesProgramados>()), db, reloj, auditoria, ct);

    private static RepositorioInformesProgramados Repositorio(ComparendosDb db, Reloj reloj) => new(db, reloj, InformeProgramado.Seguimiento);
}
