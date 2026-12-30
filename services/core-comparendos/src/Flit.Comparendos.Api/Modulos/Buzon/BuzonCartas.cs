using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Buzon;

/// <summary>
/// DP 2.0 (S3.6): los correos del organismo de una carta. Lo que contestó de cada comparendo lo confirma una persona y lo registra
/// <see cref="IRespuestasCarta"/>; aquí solo se comprueba que el correo y su PDF sean de esa carta y de esa empresa.
/// </summary>
internal sealed class BuzonCartas(ComparendosDb db, IBuzonCorreo buzon, EstadosCarta cartas, IRespuestasCarta respuestas, AsociadorRespuesta asociador, Auditoria auditoria)
{
    private IQueryable<CorreoEntrante> De(Guid tenantId, Guid cartaId) =>
        db.CorreosEntrantes.Where(x => x.CartaId == cartaId && x.TenantId == tenantId && x.Estado == EstadoCorreoEntrante.Asociado);

    public Task<CorreosOrganismoDto> ListarAsync(Guid tenantId, Guid cartaId, CancellationToken ct) => BuzonEndpoints.ListaAsync(De(tenantId, cartaId), db, buzon, ct);

    public Task ResponderAsync(Guid tenantId, Guid cartaId, PedidoRespuestaCartaDesdeCorreo pedido, Actor actor, CancellationToken ct) => ConLaCartaAsync(tenantId, cartaId, async () =>
    {
        await BuzonEndpoints.ExigirPdfAsync(De(tenantId, cartaId), tenantId, pedido.CorreoId, pedido.ArchivoId, db, ct).ConfigureAwait(false);
        await respuestas.RegistrarAsync(tenantId, cartaId, new RespuestaCarta(pedido.Fecha, pedido.RadicadoOt ?? string.Empty, pedido.ArchivoId, pedido.Renglones ?? []), actor, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }, ct);

    public Task DesasociarAsync(Guid tenantId, Guid cartaId, Guid correoId, CancellationToken ct) => ConLaCartaAsync(tenantId, cartaId, async () =>
    {
        var correo = await De(tenantId, cartaId).FirstOrDefaultAsync(x => x.Id == correoId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El correo");
        await BuzonEndpoints.DesasociarAsync(correo, db, asociador, auditoria, ct).ConfigureAwait(false);
    }, ct);

    /// <summary>Con la carta y sus comparendos bloqueados: nadie quita el correo mientras otro registra la respuesta con su PDF.</summary>
    private Task ConLaCartaAsync(Guid tenantId, Guid cartaId, Func<Task> cambio, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            _ = await cartas.AbrirAsync(tenantId, cartaId, ct, conSusFilas: true).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
            await cambio().ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        });
}
