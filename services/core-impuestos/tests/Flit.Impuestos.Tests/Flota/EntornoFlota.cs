using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using Flit.Impuestos.Tests.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (S3) — arnés de pruebas de flota sobre la BD de pruebas (5433): una compañía propia (tenant nuevo) con su
/// configuración, un lote MASIVA, sus placas de la flota, un ítem por placa y un intento cerrado por ítem. Cada entorno usa un
/// tenant distinto, así que dos entornos en la misma base no se ven entre sí.
/// </summary>
/// <example>
/// <code>
/// await using var api = await ApiDePrueba.ConBaseAsync();
/// Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
/// var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123", "XYZ987");
/// await using var db = flota.Contexto();
/// </code>
/// </example>
internal sealed class EntornoFlota
{
    private static readonly SemaphoreSlim Siembra = new(1, 1);

    private EntornoFlota(ApiDePrueba api, Guid empresa, Guid lote, IReadOnlyList<LiquidacionItem> items, IReadOnlyList<LiquidacionItemIntento> intentos)
    {
        Api = api;
        Empresa = empresa;
        LoteId = lote;
        Items = items;
        Intentos = intentos;
    }

    public ApiDePrueba Api { get; }

    public Guid Empresa { get; }

    public Guid LoteId { get; }

    public IReadOnlyList<LiquidacionItem> Items { get; }

    public IReadOnlyList<LiquidacionItemIntento> Intentos { get; }

    /// <summary>Siembra la compañía con un lote MASIVA y un ítem EXITOSO (intento 2) con su intento 1 cerrado por placa.</summary>
    public static async Task<EntornoFlota> CrearAsync(ApiDePrueba api, CancellationToken ct, params string[] placas)
    {
        ArgumentNullException.ThrowIfNull(api);
        var empresa = Guid.NewGuid();
        var ahora = DateTimeOffset.UtcNow;
        await Siembra.WaitAsync(ct);
        try
        {
            // Aprovisionamiento listo, credenciales y catálogos (una vez por base): la siembra de catálogos no admite carreras.
            await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        }
        finally
        {
            Siembra.Release();
        }

        await EntornoMasiva.SembrarConfiguracionAsync(api, empresa, ct, contractual: 5000);
        await using var db = api.Contexto(empresa);
        var lote = NuevoLote(empresa, TipoLiquidacion.Masiva, ahora);
        db.Add(lote);
        var items = new List<LiquidacionItem>();
        var intentos = new List<LiquidacionItemIntento>();
        var fila = 1;
        foreach (var placa in placas.Length == 0 ? ["ABC123"] : placas)
        {
            var flota = new PlacaCompania { TenantId = empresa, Placa = placa, CreadaEn = ahora };
            db.Add(flota);
            var item = new LiquidacionItem
            {
                TenantId = empresa,
                LiquidacionId = lote.Id,
                Fila = fila++,
                Placa = placa,
                PlacaCompaniaId = flota.Id,
                Estado = EstadoItem.Exitoso,
                ResultadoStatus = "con_deuda",
                TotalAPagar = 884_000m,
                NumeroIntento = 2,
                ActualizadoEn = ahora,
            };
            items.Add(item);
            intentos.Add(new LiquidacionItemIntento
            {
                ItemId = item.Id,
                TenantId = empresa,
                Numero = 1,
                Estado = EstadoItem.Error,
                ErrorCodigo = "timeout",
                ErrorClase = ClaseError.Reintentable,
                RegistradoEn = ahora.AddMinutes(-10),
            });
        }

        db.AddRange(items);
        await db.SaveChangesAsync(ct);
        db.AddRange(intentos);
        await db.SaveChangesAsync(ct);
        return new EntornoFlota(api, empresa, lote.Id, items, intentos);
    }

    /// <summary>Un lote vacío nuevo de la misma compañía.</summary>
    public async Task<Guid> LoteAsync(TipoLiquidacion tipo, CancellationToken ct)
    {
        await using var db = Contexto();
        var lote = NuevoLote(Empresa, tipo, DateTimeOffset.UtcNow);
        db.Add(lote);
        await db.SaveChangesAsync(ct);
        return lote.Id;
    }

    /// <summary>Contexto con la compañía del entorno fijada (filtro de tenant activo).</summary>
    public ImpuestosDb Contexto() => Api.Contexto(Empresa);

    public async Task<List<LiquidacionItem>> ItemsDeLoteAsync(Guid lote, CancellationToken ct)
    {
        await using var db = Contexto();
        return await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.LiquidacionId == lote).ToListAsync(ct);
    }

    private static Liquidacion NuevoLote(Guid empresa, TipoLiquidacion tipo, DateTimeOffset ahora) => new()
    {
        TenantId = empresa,
        Tipo = tipo,
        Estado = EstadoLote.EnProceso,
        NombreArchivo = tipo == TipoLiquidacion.Masiva ? "flota.xlsx" : null,
        CreadaPor = Guid.NewGuid(),
        CreadaPorNombre = "Operador Prueba",
        CreadaEn = ahora,
    };
}
