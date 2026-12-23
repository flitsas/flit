using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Reportes;

/// <summary>Un comparendo de una placa para Flotas. <see cref="Pendiente"/>: sigue por pagar según la regla de deuda de Comparendos.</summary>
public sealed record FilaComparendoPlaca(
    string Numero,
    string Placa,
    DateOnly? FechaImposicion,
    string? CodigoInfraccion,
    string? DescripcionInfraccion,
    string? EstadoFuente,
    decimal Valor,
    bool Pendiente,
    string? OrganismoTransito = null,
    string ModalidadCobro = "ORDINARIO",
    bool SaldoCero = false,
    DateTimeOffset? ConsultadoEn = null,
    bool Fotodeteccion = false,
    DateOnly? FechaNotificacion = null,
    string? DireccionInfraccion = null);

/// <summary>Detalle en vivo de un comparendo (sin persistir en Flotas, Ley 1581).</summary>
public sealed record DetalleComparendoEnVivo(
    FilaComparendoPlaca Comparendo,
    string? TipoDocumentoInfractor,
    string? NumeroDocumentoInfractor,
    string? NombreInfractor,
    string? DireccionInfraccion);

/// <summary>
/// Comparendos de una lista de placas de una empresa (ADR-0102, F5): lo que Flotas pide por gRPC en vez de leer estas tablas (ADR-0064). Siempre
/// filtra por la empresa: una placa con comparendos de otra empresa no devuelve nada. Mismo criterio que las tarjetas por NIT: todos salvo los
/// desaparecidos de la fuente y los resueltos a favor por derecho de petición. «Pendiente» es la deuda de Comparendos: sin pagar y activo.
/// </summary>
public sealed class ServicioComparendosPorPlacas(ComparendosDb db)
{
    public const int MaximoPlacas = 500;

    private static string Modalidad(bool enCoactivo, EstadoCambioContraventor cambio, string? estadoFuente)
    {
        if (enCoactivo) return "COACTIVO";
        if (cambio != EstadoCambioContraventor.NoAplica && cambio != EstadoCambioContraventor.SinSolicitar) return "REASIGNACION";
        if (!string.IsNullOrWhiteSpace(estadoFuente) && estadoFuente.Contains("acuerdo", StringComparison.OrdinalIgnoreCase)) return "ACUERDO_PAGO";
        if (!string.IsNullOrWhiteSpace(estadoFuente) && estadoFuente.Contains("facil", StringComparison.OrdinalIgnoreCase)) return "COBRO_FACIL";
        return "ORDINARIO";
    }

    public async Task<List<FilaComparendoPlaca>> ListarAsync(Guid tenantId, IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var crudos = await db.Comparendos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Placa != null && placas.Contains(c.Placa)
                && !(!c.Activo && c.MotivoInactivacion == MotivoInactivacion.DesaparecidoFuente)
                && !db.DerechosPeticion.Any(d => d.ComparendoId == c.Id && d.Estado == EstadoDp.Respondido && d.RespuestaSentido == SentidoRespuestaOt.Favorable))
            .OrderBy(c => c.Placa).ThenBy(c => c.FechaImposicion == null).ThenByDescending(c => c.FechaImposicion).ThenBy(c => c.Numero)
            .Select(c => new
            {
                c.Numero, Placa = c.Placa!, c.FechaImposicion, c.CodigoInfraccion, c.DescripcionInfraccion, c.EstadoFuente,
                Valor = c.ValorTotal ?? 0m, Pendiente = !c.Pagado && c.Activo, c.SecretariaTexto, c.EnCobroCoactivo,
                c.EstadoCambioContraventor, c.UltimoEventoEn, Fotodeteccion = c.EsFotomulta ?? false,
                c.FechaNotificacion, c.DireccionInfraccion,
            })
            .ToListAsync(ct).ConfigureAwait(false);
        return crudos.Select(c => new FilaComparendoPlaca(
            c.Numero, c.Placa, c.FechaImposicion, c.CodigoInfraccion, c.DescripcionInfraccion, c.EstadoFuente,
            c.Valor, c.Pendiente, c.SecretariaTexto, Modalidad(c.EnCobroCoactivo, c.EstadoCambioContraventor, c.EstadoFuente),
            c.Valor == 0m, c.UltimoEventoEn, c.Fotodeteccion, c.FechaNotificacion, c.DireccionInfraccion)).ToList();
    }

    public async Task<DetalleComparendoEnVivo?> ObtenerDetalleEnVivoAsync(Guid tenantId, string numero, string placa, CancellationToken ct)
    {
        var c = await db.Comparendos.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Numero == numero && x.Placa == placa)
            .Select(x => new
            {
                x.Numero, Placa = x.Placa!, x.FechaImposicion, x.CodigoInfraccion, x.DescripcionInfraccion, x.EstadoFuente,
                Valor = x.ValorTotal ?? 0m, Pendiente = !x.Pagado && x.Activo, x.SecretariaTexto, x.EnCobroCoactivo,
                x.EstadoCambioContraventor, x.UltimoEventoEn, Fotodeteccion = x.EsFotomulta ?? false,
                x.FechaNotificacion, x.TipoDocumentoInfractor, x.NumeroDocumentoInfractor, x.NombreInfractor, x.DireccionInfraccion,
            })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (c is null) return null;
        var fila = new FilaComparendoPlaca(
            c.Numero, c.Placa, c.FechaImposicion, c.CodigoInfraccion, c.DescripcionInfraccion, c.EstadoFuente,
            c.Valor, c.Pendiente, c.SecretariaTexto, Modalidad(c.EnCobroCoactivo, c.EstadoCambioContraventor, c.EstadoFuente),
            c.Valor == 0m, c.UltimoEventoEn, c.Fotodeteccion, c.FechaNotificacion, c.DireccionInfraccion);
        return new DetalleComparendoEnVivo(fila, c.TipoDocumentoInfractor?.ToString(), c.NumeroDocumentoInfractor, c.NombreInfractor, c.DireccionInfraccion);
    }
}
