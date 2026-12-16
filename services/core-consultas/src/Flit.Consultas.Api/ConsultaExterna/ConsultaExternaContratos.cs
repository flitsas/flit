using Flit.Consultas.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Consultas.Api.ConsultaExterna;

/// <summary>Acceso a las credenciales por empresa y a la medición de consultas externas.</summary>
public interface IConsultaExternaRepositorio
{
    Task<byte[]?> ObtenerCredencialAsync(Guid tenantId, Guid proveedorId, CancellationToken ct);

    /// <summary>Inserta o reemplaza la credencial de (empresa, proveedor).</summary>
    Task GuardarCredencialAsync(Guid tenantId, Guid proveedorId, byte[] cifrada, string usuario, DateTimeOffset ahora, CancellationToken ct);

    Task RegistrarConsumoAsync(ConsumoConsulta consumo, CancellationToken ct);
}

/// <summary>Resultado del envío HTTP al proveedor. El cuerpo es el de la respuesta tal como llegó.</summary>
public sealed record RespuestaEnvioExterno(bool Exitosa, int? EstadoHttp, string Cuerpo);

/// <summary>Envía la petición al proveedor. En pruebas se reemplaza por un cliente simulado.</summary>
public interface IEnvioProveedorExterno
{
    Task<RespuestaEnvioExterno> EnviarAsync(HttpRequestMessage peticion, CancellationToken ct);
}

public sealed class ConsultaExternaRepositorio(ConsultasDb db) : IConsultaExternaRepositorio
{
    public async Task<byte[]?> ObtenerCredencialAsync(Guid tenantId, Guid proveedorId, CancellationToken ct)
    {
        var cifrada = await db.CredencialesExternas.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ProveedorId == proveedorId)
            .Select(c => c.CredencialCifrada)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        return cifrada is { Length: > 0 } ? cifrada : null;
    }

    public async Task GuardarCredencialAsync(Guid tenantId, Guid proveedorId, byte[] cifrada, string usuario, DateTimeOffset ahora, CancellationToken ct)
    {
        var existente = await db.CredencialesExternas
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.ProveedorId == proveedorId, ct)
            .ConfigureAwait(false);
        if (existente is null)
        {
            db.CredencialesExternas.Add(new CredencialProveedorExterna
            {
                TenantId = tenantId, ProveedorId = proveedorId, CredencialCifrada = cifrada,
                CreadoEn = ahora, CreadoPor = usuario, ActualizadoEn = ahora,
            });
        }
        else
        {
            existente.CredencialCifrada = cifrada;
            existente.ActualizadoEn = ahora;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task RegistrarConsumoAsync(ConsumoConsulta consumo, CancellationToken ct)
    {
        db.Consumos.Add(consumo);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>Bandera de la consulta externa: encendida por defecto. Con <c>false</c> el servicio no registra ni expone el contrato.</summary>
public static class ConsultaExternaFlags
{
    public const string ClaveHabilitado = "Consultas:ConsultaExterna:Habilitado";
}
