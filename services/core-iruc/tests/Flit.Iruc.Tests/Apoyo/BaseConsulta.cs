using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>Proveedor simulado: responde lo que se le diga y recuerda de qué empresa y con qué dato lo llamaron.</summary>
public sealed class ProveedorFalso : IProveedorConsulta
{
    public RespuestaProveedor Respuesta { get; set; } = new(true, "{\"ok\":true}", 200);

    public Exception? Lanza { get; set; }

    public List<(Guid Tenant, string Dato)> Llamadas { get; } = [];

    /// <summary>Credenciales de prueba recibidas (proveedor aún sin guardar), con el proveedor usado.</summary>
    public List<(string? Credencial, Proveedor Proveedor)> Pruebas { get; } = [];

    public Task<RespuestaProveedor> ProbarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, string? credencialPrueba, CancellationToken ct)
    {
        Pruebas.Add((credencialPrueba, proveedor));
        return ConsultarAsync(proveedor, servicio, tenantId, usuario, dato, ct);
    }

    public Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, CancellationToken ct)
    {
        Llamadas.Add((tenantId, dato));
        return Lanza is not null ? Task.FromException<RespuestaProveedor>(Lanza) : Task.FromResult(Respuesta);
    }
}

/// <summary>Arma el escenario común de consultas, historial y reportes: servicio, habilitación y credencial por cliente.</summary>
public abstract class BaseConsulta : BaseEfimera
{
    protected static readonly CifradorCredenciales Cifrador = new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Iruc:Credenciales:Llaves:1"] = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 7)).ToArray()) })
        .Build());

    protected RelojDePrueba Reloj { get; } = new(Semilla.T0);

    protected ContadorEnMemoria Contador { get; } = new();

    protected ProveedorFalso Proveedor { get; } = new();

    protected Guid ProveedorId { get; private set; }

    protected Guid ServicioId { get; private set; }

    protected HabilitacionesHandler Habilitaciones(IrucDb db) =>
        new(new CatalogoRepositorio(db), new HabilitacionesRepositorio(db), new PreciosPactadosRepositorio(db), Contador, Semilla.AlmacenSinUso(), Reloj, Semilla.Log<HabilitacionesHandler>());

    protected ConsultaServicioHandler Consulta(IrucDb db, ILogger<ConsultaServicioHandler>? log = null) =>
        new(new CatalogoRepositorio(db), new PreciosRepositorio(db), new HabilitacionesRepositorio(db), new ConsumosRepositorio(db),
            Contador, Proveedor, Cifrador, Reloj, log ?? Semilla.Log<ConsultaServicioHandler>());

    protected static Alcance Cliente(Guid tenant, string usuario = "usuario-1") => new(false, tenant, usuario);

    protected static Alcance SuperAdmin(string usuario = "super-1") => new(true, null, usuario);

    /// <summary>Servicio (base 500) con el proveedor ApiKey; opcionalmente habilita a un cliente y le pone credencial.</summary>
    protected async Task SembrarServicioAsync()
    {
        await using var db = NuevoContexto();
        (ServicioId, ProveedorId) = await Semilla.ServicioAsync(db);
    }

    protected async Task<Guid> HabilitarAsync(Guid tenant, long cupo = 10, decimal precio = 900m, string nombre = "Cliente Uno SAS")
    {
        await using var db = NuevoContexto();
        var r = await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
        {
            TenantId = tenant, NombreCliente = nombre, Servicio = Semilla.Servicio, Precio = precio, Cupo = cupo,
            Inicio = new DateOnly(2026, 12, 1), CorreoAvisos = "contacto@cliente.test",
        }, "admin-1", CancellationToken.None);
        return r.Valor!.Id;
    }

    protected static string ClaveDe(Guid tenant) => $"clave-ficticia-{tenant:N}"[..28];

    protected async Task<RespuestaConsulta> ConsultarAsync(Guid tenant, string dato = "DATO-FICTICIO-001", string? origen = null, string usuario = "usuario-1")
    {
        await using var db = NuevoContexto();
        return await Consulta(db).EjecutarAsync(Cliente(tenant, usuario), Semilla.Servicio, new ConsultarSolicitud { Dato = dato, Origen = origen }, CancellationToken.None);
    }
}
