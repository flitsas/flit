using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>El derecho de petición de un comparendo: qué escritos admite y qué contestó el organismo (HU #13488, #13490; §7.3). Se envía con una carta.</summary>
public static class DpEndpoints
{
    /// <summary>Frente 2: confirmación manual de un «favorable por confirmar»; el motivo queda en el detalle.</summary>
    public sealed record PedidoConfirmacionDp(string? Motivo);

    /// <summary>HU #15207: anular la respuesta del OT o la confirmación del favorable; el motivo queda en la auditoría y el evento.</summary>
    public sealed record PedidoAnulacionDp(string? Motivo);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/comparendos/{id:guid}/dp").RequireCapacidad(Capacidad.DerechosPeticion);
        g.MapGet("/tipologias", Tipologias).RequirePermiso(Permisos.DpGenerar);
        g.MapPost("/reintentar", Reintentar).RequirePermiso(Permisos.DpEnviar);
        g.MapPost("/respuesta", Responder).RequirePermiso(Permisos.DpResponder).DisableAntiforgery();
        g.MapPost("/confirmar", Confirmar).RequirePermiso(Permisos.DpResponder);
        g.MapPost("/anular-respuesta", AnularRespuesta).RequirePermiso(Permisos.DpAnular);
        g.MapPost("/anular-confirmacion", AnularConfirmacion).RequirePermiso(Permisos.DpAnular);
    }

    private static async Task<IResult> Tipologias(Guid id, AccesoComparendo acceso, ServicioDp servicio, CancellationToken ct)
    {
        var c = await acceso.ParaLeerAsync(id, ct).ConfigureAwait(false);
        var lista = await servicio.TipologiasAsync(c, ct).ConfigureAwait(false);
        return Results.Ok(lista.Select(x => new
        {
            x.Tipologia.Id, x.Tipologia.Codigo, x.Tipologia.Nombre, x.Tipologia.DescripcionJuridica, x.Tipologia.EstadosLegalesPermitidos, x.Tipologia.PermiteMasivo, procede = x.Procede,
        }));
    }

    private static async Task<IResult> Reintentar(Guid id, AccesoComparendo acceso, ServicioDp servicio, EnvioCartas envio, UsuarioActual usuario, ComparendosDb db, DespachadorCorreos despachador, CancellationToken ct)
    {
        var tenant = (await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false)).TenantId;
        var suyo = db.DerechosPeticion.AsNoTracking().Where(d => d.ComparendoId == id && d.TenantId == tenant);
        var antes = await suyo.FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El derecho de petición");
        // La carta con argumentos se reintenta entera, desde su ficha: puede llevar otros comparendos.
        if (antes.TipologiaId is null)
            throw ReglaException.Conflicto("DP_NO_REINTENTABLE", "Este derecho de petición va en una carta: reinténtalo desde la carta.");
        if (antes.CartaId is { } carta)
            await envio.ReintentarAsync(tenant, carta, Actor.De(usuario), ct).ConfigureAwait(false);
        else
            await ConCandadoAsync(id, acceso, db, (c, dp) => servicio.ReintentarAsync(c, dp, Actor.De(usuario), ct), ct).ConfigureAwait(false);

        foreach (var correo in await suyo.Select(d => d.ComunicacionIds).FirstAsync(ct).ConfigureAwait(false))
            await despachador.DespacharAsync(correo, ct).ConfigureAwait(false);
        return Results.Ok(new { antes.Radicado, estado = (await suyo.Select(d => d.Estado).FirstAsync(ct).ConfigureAwait(false)).ToString() });
    }

    /// <summary>Formulario: <c>radicadoOt</c>, <c>fecha</c>, <c>sentido</c> (Favorable, Desfavorable o SinFondo) y <c>archivo</c> (PDF).</summary>
    private static async Task<IResult> Responder(Guid id, HttpRequest request, AccesoComparendo acceso, ServicioDp servicio, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
        if (!Enum.TryParse<SentidoRespuestaOt>(form["sentido"].ToString(), true, out var sentido))
            throw ServicioDp.SentidoInvalido();
        if (!DateOnly.TryParse(form["fecha"].ToString(), System.Globalization.CultureInfo.InvariantCulture, out var fecha))
            throw new ReglaException("FECHA_INVALIDA", "Escribe la fecha de la respuesta.");
        var radicado = form["radicadoOt"].ToString();
        var tenant = (await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false)).TenantId;
        var archivo = await servicio.SubirRespuestaAsync(tenant, id, radicado, fecha, sentido, form.Files.GetFile("archivo"), Actor.De(usuario), ct).ConfigureAwait(false);
        await ConCandadoAsync(id, acceso, db, (c, dp) => servicio.RegistrarRespuestaAsync(c, dp, radicado, fecha, sentido, archivo, Actor.De(usuario), ct), ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// Frente 2 (HU #15030): la gestora confirma a mano un «favorable por confirmar» (por ejemplo, tras verificar con el
    /// organismo). Queda <c>ConfirmadaPor</c> = ella y su motivo. Solo aplica a la respuesta automática por confirmar.
    /// </summary>
    private static async Task<IResult> Confirmar(Guid id, PedidoConfirmacionDp pedido, AccesoComparendo acceso, UsuarioActual usuario, ComparendosDb db, Timeline timeline, Reloj reloj, CancellationToken ct)
    {
        var motivo = pedido.Motivo?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > 200)
            throw new ReglaException("MOTIVO_REQUERIDO", "Escribe por qué se confirma (hasta 200 caracteres).");
        await ConCandadoAsync(id, acceso, db, (c, dp) =>
        {
            if (!RespuestaAutomaticaDp.EsAutomatica(dp) || dp.RespuestaSentido != SentidoRespuestaOt.FavorablePorConfirmar)
                throw ReglaException.Conflicto("DP_NO_POR_CONFIRMAR", "El derecho de petición no está favorable por confirmar.");
            RespuestaAutomaticaDp.Confirmar(c, dp, motivo, Actor.De(usuario), reloj.Ahora, timeline);
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>HU #15207: el administrador anula una respuesta del organismo mal registrada (vuelve a Enviado o a por confirmar).</summary>
    private static Task<IResult> AnularRespuesta(Guid id, PedidoAnulacionDp pedido, AccesoComparendo acceso, UsuarioActual usuario, ComparendosDb db, ServicioDp servicio, CancellationToken ct) =>
        AnularAsync(id, pedido, acceso, db, (c, dp, motivo) => servicio.AnularRespuestaAsync(c, dp, motivo, Actor.De(usuario), ct), ct);

    /// <summary>HU #15207: el administrador anula la confirmación del favorable automático (vuelve a por confirmar, contador en 0).</summary>
    private static Task<IResult> AnularConfirmacion(Guid id, PedidoAnulacionDp pedido, AccesoComparendo acceso, UsuarioActual usuario, ComparendosDb db, ServicioDp servicio, CancellationToken ct) =>
        AnularAsync(id, pedido, acceso, db, (c, dp, motivo) =>
        {
            servicio.AnularConfirmacion(c, dp, motivo, Actor.De(usuario));
            return Task.CompletedTask;
        }, ct);

    private static async Task<IResult> AnularAsync(Guid id, PedidoAnulacionDp pedido, AccesoComparendo acceso, ComparendosDb db, Func<Comparendo, DerechoPeticion, string, Task> anular, CancellationToken ct)
    {
        var motivo = pedido.Motivo?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > 200)
            throw new ReglaException("MOTIVO_REQUERIDO", "Escribe el motivo (hasta 200 caracteres).");
        await ConCandadoAsync(id, acceso, db, (c, dp) => anular(c, dp, motivo), ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// Cambia un derecho de petición con candado sobre él y su comparendo: compiten quien responde (de a uno o por la carta), quien
    /// confirma o anula, el confirmador, la reconciliación y quien reintenta uno que se quedó sin carta. Gana el primero y el siguiente ve lo que quedó.
    /// </summary>
    internal static async Task ConCandadoAsync(Guid id, AccesoComparendo acceso, ComparendosDb db, Func<Comparendo, DerechoPeticion, Task> cambio, CancellationToken ct)
    {
        await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await db.Database.SqlQuery<Guid>($"""
                SELECT c.id AS "Value" FROM comparendos.comparendo c
                JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id
                WHERE c.id = {id} FOR UPDATE OF c, d
                """).ToListAsync(ct).ConfigureAwait(false);
            var c = await acceso.ParaOperarAsync(id, ct).ConfigureAwait(false);
            var dp = await db.DerechosPeticion.FirstOrDefaultAsync(d => d.ComparendoId == id && d.TenantId == c.TenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El derecho de petición");
            await cambio(c, dp).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }
}
