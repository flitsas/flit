using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Contactos;

/// <summary>
/// Paso de datos de M5 (HU #14959 D1) que la migración no puede hacer en SQL porque el cifrado es de la aplicación: cada fila de
/// <c>impuestos.contactos_respaldo_pendientes</c> (el respaldo viejo de <c>configuracion_empresa</c>, copiado por M5 antes de
/// borrar sus columnas) pasa a un contacto «General» con «Todos los departamentos» y sus datos cifrados, y se borra. Idempotente:
/// si la compañía ya tiene un contacto general, solo se borra la fila pendiente. Corre una vez al arrancar (<see cref="ArranqueMigradorContactos"/>).
/// </summary>
/// <example>
/// <code>
/// await scope.ServiceProvider.GetRequiredService&lt;MigradorContactosRespaldo&gt;().MigrarAsync(ct);
/// </code>
/// </example>
public sealed partial class MigradorContactosRespaldo(
    ImpuestosDb global, AlmacenCredenciales almacen, IProteccionImpuestos proteccion, TimeProvider reloj,
    ILogger<MigradorContactosRespaldo> log)
{
    public const string NombreGeneral = "General";

    private sealed record Pendiente(Guid TenantId, string? Direccion, string? Correo, string? Telefono);

    public async Task<int> MigrarAsync(CancellationToken ct)
    {
        var pendientes = new List<Pendiente>();
        await global.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await using var cmd = global.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "SELECT tenant_id, direccion, correo, telefono FROM impuestos.contactos_respaldo_pendientes";
            await using var lector = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await lector.ReadAsync(ct).ConfigureAwait(false))
            {
                pendientes.Add(new Pendiente(
                    lector.GetGuid(0), lector.IsDBNull(1) ? null : lector.GetString(1), lector.IsDBNull(2) ? null : lector.GetString(2),
                    lector.IsDBNull(3) ? null : lector.GetString(3)));
            }
        }
        finally
        {
            await global.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        var migradas = 0;
        foreach (var p in pendientes)
        {
            await using var db = almacen.ContextoDe(p.TenantId);
            var creado = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                var crear = (p.Direccion is not null || p.Correo is not null || p.Telefono is not null)
                    && !await db.Set<ContactoLiquidacion>().AnyAsync(c => c.AplicaTodos, ct).ConfigureAwait(false);
                if (crear)
                {
                    var ahora = reloj.GetUtcNow();
                    db.Add(new ContactoLiquidacion
                    {
                        TenantId = p.TenantId,
                        Nombre = NombreGeneral,
                        AplicaTodos = true,
                        DireccionCifrada = p.Direccion is null ? null : proteccion.ProtegerPii(p.Direccion),
                        CorreoCifrado = p.Correo is null ? null : proteccion.ProtegerPii(p.Correo),
                        TelefonoCifrado = p.Telefono is null ? null : proteccion.ProtegerPii(p.Telefono),
                        CreadoEn = ahora,
                        ActualizadoEn = ahora,
                    });
                    await db.SaveChangesAsync(ct).ConfigureAwait(false);
                }

                await db.Database.ExecuteSqlAsync($"DELETE FROM impuestos.contactos_respaldo_pendientes WHERE tenant_id = {p.TenantId}", ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return crear;
            }).ConfigureAwait(false);
            if (creado)
                migradas++;
        }

        if (pendientes.Count > 0)
            Migrados(log, pendientes.Count, migradas);
        return migradas;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "M5: {Pendientes} respaldos de contacto procesados; {Migrados} pasaron a un contacto General.")]
    private static partial void Migrados(ILogger logger, int pendientes, int migrados);
}

/// <summary>Corre <see cref="MigradorContactosRespaldo"/> una vez al arrancar; un fallo se registra y no tumba el servicio.</summary>
internal sealed partial class ArranqueMigradorContactos(IServiceScopeFactory scopes, ILogger<ArranqueMigradorContactos> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<MigradorContactosRespaldo>().MigrarAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fallo(log, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "M5: no se pudo migrar el respaldo de contactos ({Tipo}); se reintenta en el próximo arranque.")]
    private static partial void Fallo(ILogger logger, string tipo);
}
