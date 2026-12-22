using System.Security.Cryptography;
using System.Text.Json;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Rellena <c>usage_records.placa</c> en consumos anteriores a la columna (HU #15163): descifra el contenido de cada consumo sin
/// placa y, si el dato consultado es una placa, la guarda normalizada. Idempotente: solo toca filas con la placa vacía, así una
/// segunda corrida no cambia nada. Reversible: <see cref="RevertirAsync"/> deja la columna vacía sin tocar el resto del consumo.
/// La placa es dato personal: este proceso nunca la escribe en logs.
/// </summary>
public sealed class BackfillPlacas(IrucDb db, ICifradorCredenciales cifrador)
{
    public const int TamanoLote = 200;

    /// <summary>Filas a las que se les llenó la placa (las que no tienen dato de placa o no se pueden abrir no cuentan).</summary>
    public async Task<int> EjecutarAsync(CancellationToken ct)
    {
        var llenadas = 0;
        var ultimo = Guid.Empty;
        while (true)
        {
            var lote = await db.Consumos
                .Where(c => c.Placa == null && c.ContenidoCifrado != null && c.Id > ultimo)
                .OrderBy(c => c.Id)
                .Take(TamanoLote)
                .ToListAsync(ct).ConfigureAwait(false);
            if (lote.Count == 0)
                break;
            ultimo = lote[^1].Id;
            foreach (var consumo in lote)
            {
                var placa = LeerPlaca(consumo);
                if (placa is null)
                    continue;
                db.Entry(consumo).Property(c => c.Placa).CurrentValue = placa;
                llenadas++;
            }
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();
        }
        return llenadas;
    }

    /// <summary>Deja <c>placa</c> en nulo en todos los consumos. Devuelve cuántas filas cambió.</summary>
    public Task<int> RevertirAsync(CancellationToken ct) =>
        db.Consumos.Where(c => c.Placa != null).ExecuteUpdateAsync(s => s.SetProperty(c => c.Placa, (string?)null), ct);

    private string? LeerPlaca(Consumo consumo)
    {
        try
        {
            var contenido = JsonSerializer.Deserialize<ContenidoConsulta>(cifrador.Descifrar(consumo.ContenidoCifrado!, $"consumo:{consumo.Id:D}"));
            return PlacaConsulta.Normalizar(contenido?.Dato);
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Corre el backfill de placas una vez al arrancar cuando <c>Iruc:Backfill:Placas</c> es <c>true</c> (apagado por defecto).
/// Un fallo se registra sin datos y no tumba el servicio.
/// </summary>
internal sealed partial class BackfillPlacasServicio(IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<BackfillPlacasServicio> logger) : BackgroundService
{
    public const string Clave = "Iruc:Backfill:Placas";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuracion.GetValue<bool>(Clave))
            return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var llenadas = await scope.ServiceProvider.GetRequiredService<BackfillPlacas>().EjecutarAsync(stoppingToken).ConfigureAwait(false);
            LogTerminado(logger, llenadas);
        }
#pragma warning disable CA1031 // El backfill es opcional: un fallo no debe tumbar el servicio.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogFallo(logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 7301, Level = LogLevel.Information, Message = "Backfill de placas terminado: {Llenadas} consumos actualizados.")]
    private static partial void LogTerminado(ILogger logger, int llenadas);

    [LoggerMessage(EventId = 7302, Level = LogLevel.Error, Message = "Backfill de placas falló ({Tipo}). Se puede volver a correr: es idempotente.")]
    private static partial void LogFallo(ILogger logger, string tipo);
}
