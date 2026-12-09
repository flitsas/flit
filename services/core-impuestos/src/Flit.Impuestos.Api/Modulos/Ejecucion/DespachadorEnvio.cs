using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Impuestos.Api.Modulos.Ejecucion;

/// <summary>Ítem listo para el POST: ya tiene departamento y espera un hueco en el scraper.</summary>
internal sealed record CandidatoEnvio(Guid Id, Guid TenantId, string Departamento);

/// <summary>
/// Elige hasta <see cref="OpcionesEjecucion.CupoEnvio"/> placas <c>PENDIENTE</c> que ya conocen su departamento, como máximo
/// <see cref="OpcionesEjecucion.TopePara"/> por departamento contando las que el scraper todavía no cerró
/// (<c>ENVIANDO</c>, <c>ENVIADO</c>, <c>INCIERTO</c>). Cada una vuelve a <c>CONSULTANDO_RUNT</c> y deja
/// <see cref="LiquidacionSolicitada"/> en la outbox de su compañía. El candado es otro que el del crédito.
/// </summary>
public sealed partial class DespachadorEnvio(
    IServiceScopeFactory scopes, IOptions<OpcionesEjecucion> opciones, TimeProvider reloj, ILogger<DespachadorEnvio> log)
{
    private static readonly string[] EnScraper =
    [
        CodigosDeEnum.Codigo(EstadoItem.Enviando),
        CodigosDeEnum.Codigo(EstadoItem.Enviado),
        CodigosDeEnum.Codigo(EstadoItem.Incierto),
    ];

    /// <summary>Estados que ocupan el cupo del departamento en el scraper.</summary>
    public static IReadOnlyList<EstadoItem> OcupanScraper { get; } = [EstadoItem.Enviando, EstadoItem.Enviado, EstadoItem.Incierto];

    /// <summary>Candado del cupo por departamento, hasta el fin de la transacción en curso.</summary>
    public static Task<int> TomarCandadoAsync(DbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("El candado del cupo por departamento va en una transacción (se suelta con ella).");
        return db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('impuestos:cupo-departamento', 0))", ct);
    }

    /// <summary>Pone en vuelo las placas que caben. Cada compañía va en su transacción.</summary>
    public async Task<int> LlenarAsync(CancellationToken ct)
    {
        List<CandidatoEnvio> candidatos;
        Dictionary<string, int> enVuelo;
        await using (var lectura = scopes.CreateAsyncScope())
        {
            var db = lectura.ServiceProvider.GetRequiredService<ImpuestosDb>();
            enVuelo = await EnVueloAsync(db, ct).ConfigureAwait(false);
            candidatos = await CandidatosAsync(db, ct).ConfigureAwait(false);
        }

        var o = opciones.Value;
        var elegidos = SeleccionCupoDepartamento.Elegir(candidatos, c => c.Departamento, enVuelo, Math.Max(1, o.CupoEnvio), o.TopePara);
        var enviados = 0;
        foreach (var elegido in elegidos)
            enviados += await SoltarAsync(elegido, ct).ConfigureAwait(false);
        if (enviados > 0)
            Enviados(log, enviados);
        return enviados;
    }

    private async Task<int> SoltarAsync(CandidatoEnvio elegido, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Plataforma.EmpresaDelTrabajo>().Fijar(elegido.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<ImpuestosDb>();
        var outbox = scope.ServiceProvider.GetRequiredService<IPlatformOutbox>();
        var o = opciones.Value;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await TomarCandadoAsync(db, ct).ConfigureAwait(false);
            var item = await db.Set<LiquidacionItem>().SingleOrDefaultAsync(i => i.Id == elegido.Id, ct).ConfigureAwait(false);
            if (item is null || item.Estado != EstadoItem.Pendiente || string.IsNullOrWhiteSpace(item.DepartamentoCodigo))
                return 0;

            var enVuelo = await EnVueloAsync(db, ct).ConfigureAwait(false);
            var cabe = SeleccionCupoDepartamento.Elegir([elegido], c => c.Departamento, enVuelo, Math.Max(1, o.CupoEnvio), o.TopePara);
            if (cabe.Count == 0)
                return 0;

            item.Estado = EstadoItem.ConsultandoRunt;
            item.ProximoIntentoEn = null;
            item.ActualizadoEn = reloj.GetUtcNow();
            outbox.Enqueue(LiquidacionSolicitada.Tipo, LiquidacionSolicitada.Version, elegido.TenantId,
                new LiquidacionSolicitada(item.LiquidacionId, item.Id));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return 1;
        }).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, int>> EnVueloAsync(ImpuestosDb db, CancellationToken ct)
    {
        var filas = await db.Database.SqlQuery<CuentaDepartamento>($"""
            SELECT departamento_codigo AS departamento, count(*)::int AS cantidad
            FROM impuestos.liquidacion_items
            WHERE estado = ANY({EnScraper})
              AND departamento_codigo IS NOT NULL
              AND btrim(departamento_codigo) <> ''
            GROUP BY departamento_codigo
            """).ToListAsync(ct).ConfigureAwait(false);
        return filas.ToDictionary(f => f.Departamento, f => f.Cantidad, StringComparer.Ordinal);
    }

    private async Task<List<CandidatoEnvio>> CandidatosAsync(ImpuestosDb db, CancellationToken ct)
    {
        var o = opciones.Value;
        var general = SeleccionCupoDepartamento.Tope(string.Empty, o.MaxPorDepartamento, null, o.CupoEnvio);
        var topes = o.TopesJson();
        var pendiente = CodigosDeEnum.Codigo(EstadoItem.Pendiente);
        var filas = await db.Database.SqlQuery<FilaCandidata>($"""
            SELECT id, tenant_id, departamento_codigo AS departamento
            FROM (
                SELECT id, tenant_id, departamento_codigo, actualizado_en,
                       row_number() OVER (PARTITION BY departamento_codigo ORDER BY actualizado_en, id) AS n
                FROM impuestos.liquidacion_items
                WHERE estado = {pendiente}
                  AND departamento_codigo IS NOT NULL
                  AND btrim(departamento_codigo) <> ''
            ) t
            WHERE n <= COALESCE(({topes}::jsonb ->> departamento_codigo)::int, {general})
            ORDER BY actualizado_en, id
            """).ToListAsync(ct).ConfigureAwait(false);
        return filas.Select(f => new CandidatoEnvio(f.Id, f.TenantId, f.Departamento)).ToList();
    }

    private sealed record CuentaDepartamento(string Departamento, int Cantidad);

    private sealed record FilaCandidata(Guid Id, Guid TenantId, string Departamento);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cupo de impuesto: {Enviados} placas pasaron a consultarse porque su departamento tenía hueco.")]
    private static partial void Enviados(ILogger logger, int enviados);
}
