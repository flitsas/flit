using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>Reloj que se mueve a mano.</summary>
public sealed class RelojDePrueba(DateTimeOffset inicio) : TimeProvider
{
    private DateTimeOffset _ahora = inicio;

    public void Avanzar(TimeSpan t) => _ahora += t;

    public override DateTimeOffset GetUtcNow() => _ahora;
}

/// <summary>Datos ficticios comunes de las pruebas de habilitaciones, consultas, avisos y reportes.</summary>
public static class Semilla
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    public static readonly Guid ClienteA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    public static readonly Guid ClienteB = Guid.Parse("22222222-2222-4222-8222-222222222222");
    public const string Servicio = "IRUC-CONSULTA";

    /// <summary>Un servicio activo con su proveedor (autenticación ApiKey) y precio base.</summary>
    public static async Task<(Guid ServicioId, Guid ProveedorId)> ServicioAsync(IrucDb db, string codigo = Servicio, decimal? precioBase = 500m, TipoAutenticacion tipo = TipoAutenticacion.ApiKey)
    {
        var repo = new CatalogoRepositorio(db);
        var proveedor = Proveedor.Crear($"Proveedor {codigo}", "https://api.proveedor.test/consulta", tipo, null, "sistema", T0);
        await repo.AgregarProveedorAsync(proveedor, CancellationToken.None);
        var servicio = ServicioCatalogo.Crear(codigo, $"Consulta {codigo}", "Consultas", proveedor.Id, "sistema", T0);
        await repo.AgregarServicioAsync(servicio, CancellationToken.None);
        if (precioBase is { } v)
            await new PreciosHandler(repo, new PreciosRepositorio(db), new RelojDePrueba(T0))
                .FijarPrecioBaseAsync(codigo, new FijarPrecioSolicitud { Valor = v }, "sistema", CancellationToken.None);
        return (servicio.Id, proveedor.Id);
    }

    public static ILogger<T> Log<T>() => NullLogger<T>.Instance;
}
