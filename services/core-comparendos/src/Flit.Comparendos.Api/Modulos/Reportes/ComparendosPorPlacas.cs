using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>Un comparendo de una placa para Flotas. <see cref="Pendiente"/>: sigue por pagar según la regla de deuda de Comparendos.</summary>
public sealed record FilaComparendoPlaca(string Numero, string Placa, DateOnly? FechaImposicion, string? CodigoInfraccion, string? DescripcionInfraccion, string? EstadoFuente, decimal Valor, bool Pendiente);

/// <summary>
/// Comparendos de una lista de placas de una empresa (ADR-0102, F5): lo que Flotas pide por gRPC en vez de leer estas tablas (ADR-0064). Siempre
/// filtra por la empresa: una placa con comparendos de otra empresa no devuelve nada. Mismo criterio que las tarjetas por NIT: todos salvo los
/// desaparecidos de la fuente y los resueltos a favor por derecho de petición. «Pendiente» es la deuda de Comparendos: sin pagar y activo.
/// </summary>
public sealed class ServicioComparendosPorPlacas(ComparendosDb db)
{
    public const int MaximoPlacas = 500;

    public async Task<List<FilaComparendoPlaca>> ListarAsync(Guid tenantId, IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var filas = await db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Placa != null && placas.Contains(c.Placa)
                && !(!c.Activo && c.MotivoInactivacion == MotivoInactivacion.DesaparecidoFuente)
                && !db.DerechosPeticion.Any(d => d.ComparendoId == c.Id && d.Estado == EstadoDp.Respondido && d.RespuestaSentido == SentidoRespuestaOt.Favorable))
            .OrderBy(c => c.Placa).ThenBy(c => c.FechaImposicion == null).ThenByDescending(c => c.FechaImposicion).ThenBy(c => c.Numero)
            .Select(c => new FilaComparendoPlaca(c.Numero, c.Placa!, c.FechaImposicion, c.CodigoInfraccion, c.DescripcionInfraccion, c.EstadoFuente, c.ValorTotal ?? 0m, !c.Pagado && c.Activo))
            .ToListAsync(ct).ConfigureAwait(false);
        return filas;
    }
}
