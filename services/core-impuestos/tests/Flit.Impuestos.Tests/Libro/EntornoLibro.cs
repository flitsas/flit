using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Tests.Flota;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Tests.Libro;

/// <summary>
/// HU #14959 — siembra de obligaciones del libro mayor sobre un <see cref="EntornoFlota"/> (BD 5433) para las pruebas de pagos,
/// reportes de flota y vistas gerenciales.
/// </summary>
/// <example>
/// <code>
/// var o = await EntornoLibro.ObligacionAsync(flota, 0, 2026, ct, x => x.TotalUltimo = 900_000m);
/// </code>
/// </example>
internal static class EntornoLibro
{
    public static async Task<ObligacionFiscal> ObligacionAsync(
        EntornoFlota flota, int placa, int vigencia, CancellationToken ct, Action<ObligacionFiscal>? ajustar = null)
    {
        ArgumentNullException.ThrowIfNull(flota);
        var ahora = DateTimeOffset.UtcNow;
        var o = new ObligacionFiscal
        {
            TenantId = flota.Empresa,
            PlacaCompaniaId = flota.Items[placa].PlacaCompaniaId!.Value,
            Vigencia = vigencia,
            DepartamentoCodigo = "05",
            Estado = EstadosObligacion.Abierta,
            PrimerIntentoId = flota.Intentos[placa].Id,
            PrimeraObservacion = ahora.AddDays(-60),
            TotalInicial = 884_000m,
            ImpuestoInicial = 800_000m,
            ImpuestoPleno = 800_000m,
            DescuentoInicial = 10_000m,
            UltimoIntentoDeudaId = flota.Intentos[placa].Id,
            UltimaObservacionDeuda = ahora.AddDays(-30),
            TotalUltimo = 884_000m,
            DescuentoUltimo = 10_000m,
            SancionUltima = 0m,
            InteresesUltimos = 0m,
            ActualizadoEn = ahora,
        };
        ajustar?.Invoke(o);
        await using var db = flota.Contexto();
        db.Add(o);
        await db.SaveChangesAsync(ct);
        return o;
    }

    public static async Task<ObligacionFiscal> LeerAsync(EntornoFlota flota, Guid id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(flota);
        await using var db = flota.Contexto();
        return await db.Set<ObligacionFiscal>().AsNoTracking().SingleAsync(o => o.Id == id, ct);
    }
}
