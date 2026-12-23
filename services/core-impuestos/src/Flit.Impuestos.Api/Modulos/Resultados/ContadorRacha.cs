using Flit.Impuestos.Api.Modulos.Avisos;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Platform.Sdk.Messaging;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Resultados;

/// <summary>
/// Actualiza la racha del departamento en la misma transacción que aplica el resultado (épica 15107). Solo la llama
/// <see cref="AplicadorResultado"/> cuando el resultado se aplicó de verdad. Dos cierres del mismo departamento no mandan
/// dos correos: la fila queda bloqueada con <c>FOR UPDATE</c>.
/// </summary>
public static class ContadorRacha
{
    public static async Task AplicarAsync(
        ImpuestosDb db, IPlatformOutbox outbox, IConfiguration configuracion, LiquidacionItem item, string? status, DateTimeOffset ahora, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(item);
        var codigo = item.DepartamentoCodigo;
        if (string.IsNullOrWhiteSpace(codigo))
            return;
        var efecto = ReglaRacha.De(status, item.ErrorCodigo, item.ErrorHttpStatus);
        if (efecto == EfectoRacha.Nada)
            return;

        if (efecto == EfectoRacha.Sumar)
        {
            var sinPlacas = Array.Empty<string>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO impuestos.rachas_departamento
                    (id, tenant_id, departamento_codigo, departamento_nombre, conteo, avisada, placas, actualizado_en)
                VALUES ({Guid.CreateVersion7()}, {item.TenantId}, {codigo}, {item.DepartamentoNombre}, {0}, {false}, {sinPlacas}::text[], {ahora})
                ON CONFLICT (tenant_id, departamento_codigo) DO NOTHING
                """, ct).ConfigureAwait(false);
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM impuestos.rachas_departamento WHERE tenant_id = {item.TenantId} AND departamento_codigo = {codigo} FOR UPDATE", ct)
            .ConfigureAwait(false);
        var racha = await db.Set<RachaDepartamento>().SingleOrDefaultAsync(r => r.DepartamentoCodigo == codigo, ct).ConfigureAwait(false);
        if (racha is null)
            return;

        if (!string.IsNullOrWhiteSpace(item.DepartamentoNombre))
            racha.DepartamentoNombre = item.DepartamentoNombre;
        racha.ActualizadoEn = ahora;

        if (efecto == EfectoRacha.Reiniciar)
        {
            racha.Conteo = 0;
            racha.Avisada = false;
            racha.Placas = [];
            racha.Frase = null;
            return;
        }

        if (!racha.Avisada)
            racha.Placas = Agregar(racha.Placas, item.Placa);
        racha.Conteo++;
        if (racha.Conteo != 5 || racha.Avisada)
            return;

        var nombre = string.IsNullOrWhiteSpace(racha.DepartamentoNombre) ? racha.DepartamentoCodigo : racha.DepartamentoNombre;
        racha.Frase = FraseErrorPlaca.De(item.ErrorCodigo, item.ErrorHttpStatus, item.ErrorDetalle, item.ErrorMensaje, nombre);
        racha.Avisada = true;
        AvisoRachaFallas.Encolar(outbox, configuracion, item.TenantId, nombre, racha.Frase, racha.Placas);
    }

    private static string[] Agregar(string[] actuales, string placa)
    {
        if (actuales.Any(p => string.Equals(p, placa, StringComparison.OrdinalIgnoreCase)))
            return actuales;
        return [.. actuales, placa];
    }
}
