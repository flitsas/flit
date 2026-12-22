using System.Text.Json;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

public sealed record SolicitudGuardarConsulta
{
    public string? Nombre { get; init; }
    public FiltrosConsulta? Filtros { get; init; }
    public IReadOnlyList<string>? Campos { get; init; }
}

/// <summary>Una entrada de «Mis consultas». <c>Id</c> es un GUID en las propias y «sistema-…» en las del sistema.</summary>
public sealed record ConsultaDeLista(
    string Id, string Nombre, string Tipo, bool SoloLectura, FiltrosConsulta Filtros, IReadOnlyList<string> Campos,
    DateTimeOffset? Creada, DateTimeOffset? Actualizada);

public sealed record ListaDeConsultas(IReadOnlyList<ConsultaDeLista> Consultas);

/// <summary>Consultas predefinidas: viven en el código, son de solo lectura e iguales para todos.</summary>
public static class ConsultasDelSistema
{
    public const string Prefijo = "sistema-";
    public const string Tipo = "Sistema";

    /// <summary>A quién se le muestra y se le deja ejecutar cada consulta del sistema.</summary>
    private enum Nivel
    {
        Todos,
        AdminCompania,
        SuperAdmin,
    }

    private static readonly (Nivel Nivel, ConsultaDeLista Consulta)[] Definidas =
    [
        (Nivel.Todos, Crear("todas", "Todas las consultas", new FiltrosConsulta { Periodo = "todo" }, CamposConsulta.Todos)),
        (Nivel.Todos, Crear("fallidas", "Fallidas", new FiltrosConsulta { Periodo = "todo", Resultados = [nameof(ResultadoConsumo.Fallida)] }, CamposConsulta.Todos)),
        (Nivel.Todos, Crear("por-servicio", "Por servicio", new FiltrosConsulta { Periodo = "todo", Orden = "servicio" },
            [CamposConsulta.Fecha, CamposConsulta.Servicio, CamposConsulta.Resultado])),
        (Nivel.Todos, Crear("fallidas-por-motivo", "Fallidas por motivo",
            new FiltrosConsulta { Periodo = "todo", Resultados = [nameof(ResultadoConsumo.Fallida)], Orden = "motivo" },
            [CamposConsulta.Fecha, CamposConsulta.Servicio, CamposConsulta.Motivo, CamposConsulta.QuienConsulto, CamposConsulta.Placa])),
        (Nivel.AdminCompania, Crear("por-persona", "Por persona", new FiltrosConsulta { Periodo = "todo", Orden = "usuario" },
            [CamposConsulta.QuienConsulto, CamposConsulta.Fecha, CamposConsulta.Servicio, CamposConsulta.Resultado, CamposConsulta.Placa, CamposConsulta.ValorCobrado])),
        (Nivel.AdminCompania, Crear("consumo-por-ciclo", "Consumo por ciclo", new FiltrosConsulta { Periodo = "todo", Orden = "ciclo" },
            [CamposConsulta.Ciclo, CamposConsulta.Fecha, CamposConsulta.Servicio, CamposConsulta.Resultado, CamposConsulta.QuienConsulto, CamposConsulta.ValorCobrado])),
        (Nivel.SuperAdmin, Crear("rendimiento-proveedores", "Rendimiento de proveedores", new FiltrosConsulta { Periodo = "todo", Orden = "proveedor" },
            [CamposConsulta.Proveedor, CamposConsulta.Servicio, CamposConsulta.Resultado, CamposConsulta.Motivo, CamposConsulta.Duracion, CamposConsulta.Fecha])),
        (Nivel.SuperAdmin, Crear("costo-y-margen", "Costo y margen",
            new FiltrosConsulta { Periodo = "todo", Resultados = [nameof(ResultadoConsumo.Exitosa)], Orden = "servicio" },
            [CamposConsulta.Servicio, CamposConsulta.ValorCobrado, CamposConsulta.CostoProveedor, CamposConsulta.Margen, CamposConsulta.Compania, CamposConsulta.Fecha])),
    ];

    /// <summary>Todas las definidas, sin filtrar por rol. Para mostrar o ejecutar usa <see cref="Para"/>.</summary>
    public static IReadOnlyList<ConsultaDeLista> Todas { get; } = [.. Definidas.Select(d => d.Consulta)];

    /// <summary>Las que ve <paramref name="quien"/>, con las columnas que su rol puede ver. Las exclusivas de otro rol no salen.</summary>
    public static IReadOnlyList<ConsultaDeLista> Para(Alcance quien)
    {
        ArgumentNullException.ThrowIfNull(quien);
        return [.. Definidas.Where(d => Permitida(d.Nivel, quien)).Select(d => d.Consulta with
        {
            Campos = CamposConsulta.Visibles(d.Consulta.Campos, quien.EsSuperAdmin, quien.VeDinero),
        })];
    }

    /// <summary>La del sistema con ese id si <paramref name="quien"/> puede verla y ejecutarla; si no, nulo.</summary>
    public static ConsultaDeLista? Buscar(Alcance quien, string id) => Para(quien).FirstOrDefault(c => c.Id == id);

    private static bool Permitida(Nivel nivel, Alcance quien) => nivel switch
    {
        Nivel.SuperAdmin => quien.EsSuperAdmin,
        Nivel.AdminCompania => quien.VeDinero,
        _ => true,
    };

    private static ConsultaDeLista Crear(string clave, string nombre, FiltrosConsulta filtros, IReadOnlyList<string> campos) =>
        new(Prefijo + clave, nombre, Tipo, true, filtros, campos, null, null);
}

public interface IConsultasGuardadasRepositorio
{
    Task<IReadOnlyList<ConsultaGuardada>> ListarAsync(Guid tenantId, string propietario, CancellationToken ct);

    /// <summary>Nulo si no existe o es de otro propietario o compañía.</summary>
    Task<ConsultaGuardada?> ObtenerAsync(Guid id, Guid tenantId, string propietario, CancellationToken ct);

    Task<bool> ExisteNombreAsync(Guid tenantId, string propietario, string nombre, Guid? excepto, CancellationToken ct);

    void Agregar(ConsultaGuardada consulta);

    void Quitar(ConsultaGuardada consulta);

    /// <returns>Falso si el nombre ya existía (otra petición ganó la carrera).</returns>
    Task<bool> GuardarAsync(CancellationToken ct);
}

/// <summary>
/// «Mis consultas» (HU #15165). Las propias son de (compañía del token, usuario): nadie ve ni toca las de otro, tampoco el Super
/// Admin. La compañía elegida por el Super Admin queda dentro de los filtros; la de un cliente nunca se guarda ni se atiende.
/// </summary>
public sealed class MisConsultasHandler(IConsultasGuardadasRepositorio repo, TimeProvider reloj)
{
    public const int NombreMaximo = 80;
    public const string TipoPropia = "Propia";
    public const string SinNombre = "Escribe un nombre.";
    public const string NombreRepetido = "Ya tienes una consulta con ese nombre.";
    public const string SistemaSoloLectura = "Las consultas del sistema son de solo lectura. Guárdala como propia.";

    /// <summary>Compañía de las consultas de un Super Admin cuyo token no trae compañía.</summary>
    public static readonly Guid CompaniaPlataforma = Guid.Parse("f1170000-0000-4000-8000-000000000001");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ResultadoOperacion<ListaDeConsultas>> ListarAsync(Alcance quien, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        if (Dueno(quien) is not { } dueno)
            return SinAcceso<ListaDeConsultas>();
        var propias = await repo.ListarAsync(dueno.Tenant, dueno.Propietario, ct).ConfigureAwait(false);
        return Ok(new ListaDeConsultas([.. ConsultasDelSistema.Para(quien), .. propias.Select(p => Vista(quien, p))]));
    }

    public async Task<ResultadoOperacion<ConsultaDeLista>> ObtenerAsync(Alcance quien, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        if (Dueno(quien) is not { } dueno)
            return SinAcceso<ConsultaDeLista>();
        if (ConsultasDelSistema.Buscar(quien, id) is { } sistema)
            return Ok(sistema);
        if (EsDelSistema(id))
            return NoExiste<ConsultaDeLista>();
        return await BuscarAsync(dueno, id, ct).ConfigureAwait(false) is { } propia ? Ok(Vista(quien, propia)) : NoExiste<ConsultaDeLista>();
    }

    public async Task<ResultadoOperacion<ConsultaDeLista>> CrearAsync(Alcance quien, SolicitudGuardarConsulta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(solicitud);
        if (Dueno(quien) is not { } dueno)
            return SinAcceso<ConsultaDeLista>();
        var (datos, falla) = Validar(quien, solicitud);
        if (datos is null)
            return falla!;
        if (await repo.ExisteNombreAsync(dueno.Tenant, dueno.Propietario, datos.Nombre, null, ct).ConfigureAwait(false))
            return Repetido();

        var consulta = ConsultaGuardada.Crear(dueno.Tenant, dueno.Propietario, datos.Nombre, datos.Filtros, datos.Campos, reloj.GetUtcNow());
        repo.Agregar(consulta);
        return await repo.GuardarAsync(ct).ConfigureAwait(false) ? Ok(Vista(quien, consulta)) : Repetido();
    }

    public async Task<ResultadoOperacion<ConsultaDeLista>> ActualizarAsync(Alcance quien, string id, SolicitudGuardarConsulta solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(solicitud);
        if (Dueno(quien) is not { } dueno)
            return SinAcceso<ConsultaDeLista>();
        if (EsDelSistema(id))
            return SoloLectura<ConsultaDeLista>();
        if (await BuscarAsync(dueno, id, ct).ConfigureAwait(false) is not { } consulta)
            return NoExiste<ConsultaDeLista>();
        var (datos, falla) = Validar(quien, solicitud);
        if (datos is null)
            return falla!;
        if (await repo.ExisteNombreAsync(dueno.Tenant, dueno.Propietario, datos.Nombre, consulta.Id, ct).ConfigureAwait(false))
            return Repetido();

        consulta.Actualizar(datos.Nombre, datos.Filtros, datos.Campos, reloj.GetUtcNow());
        return await repo.GuardarAsync(ct).ConfigureAwait(false) ? Ok(Vista(quien, consulta)) : Repetido();
    }

    public async Task<ResultadoOperacion<bool>> BorrarAsync(Alcance quien, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        if (Dueno(quien) is not { } dueno)
            return SinAcceso<bool>();
        if (EsDelSistema(id))
            return SoloLectura<bool>();
        if (await BuscarAsync(dueno, id, ct).ConfigureAwait(false) is not { } consulta)
            return NoExiste<bool>();
        repo.Quitar(consulta);
        await repo.GuardarAsync(ct).ConfigureAwait(false);
        return Ok(true);
    }

    private static ResultadoOperacion<T> Ok<T>(T valor) => ResultadoOperacion<T>.Ok(valor);

    private static ResultadoOperacion<T> SinAcceso<T>() =>
        ResultadoOperacion<T>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");

    private static ResultadoOperacion<T> NoExiste<T>() =>
        ResultadoOperacion<T>.Falla(EstadoOperacion.NoEncontrado, "id", "La consulta no existe.");

    private static ResultadoOperacion<T> SoloLectura<T>() => ResultadoOperacion<T>.Falla(EstadoOperacion.Conflicto, "id", SistemaSoloLectura);

    private static ResultadoOperacion<ConsultaDeLista> Repetido() =>
        ResultadoOperacion<ConsultaDeLista>.Falla(EstadoOperacion.Conflicto, "nombre", NombreRepetido);

    internal sealed record Duena(Guid Tenant, string Propietario);

    private sealed record DatosValidos(string Nombre, string Filtros, string Campos);

    internal static Duena? Dueno(Alcance quien)
    {
        if (!quien.Valido)
            return null;
        return new Duena(quien.TenantId ?? CompaniaPlataforma, quien.Usuario.Trim());
    }

    internal static bool EsDelSistema(string id) => id.StartsWith(ConsultasDelSistema.Prefijo, StringComparison.OrdinalIgnoreCase);

    private async Task<ConsultaGuardada?> BuscarAsync(Duena dueno, string id, CancellationToken ct) =>
        Guid.TryParse(id, out var guid) ? await repo.ObtenerAsync(guid, dueno.Tenant, dueno.Propietario, ct).ConfigureAwait(false) : null;

    private (DatosValidos? Datos, ResultadoOperacion<ConsultaDeLista>? Falla) Validar(Alcance quien, SolicitudGuardarConsulta s)
    {
        static (DatosValidos?, ResultadoOperacion<ConsultaDeLista>?) Mal(string campo, string error) =>
            (null, ResultadoOperacion<ConsultaDeLista>.Falla(EstadoOperacion.Invalido, campo, error));

        var nombre = s.Nombre?.Trim() ?? string.Empty;
        if (nombre.Length == 0)
            return Mal("nombre", SinNombre);
        if (nombre.Length > NombreMaximo)
            return Mal("nombre", $"El nombre admite máximo {NombreMaximo} caracteres.");
        var (campos, errorCampos) = ReglasConsulta.Campos(s.Campos);
        if (errorCampos is not null)
            return Mal("campos", errorCampos);

        // Lo que el rol no ve no se guarda: el envío programado se apoya en las columnas guardadas. «Valor cobrado» y «Ciclo» son de
        // quien ve dinero; «Duración», «Proveedor», «Costo del proveedor» y «Margen», del Super Admin.
        static bool SoloDinero(string c) => c is CamposConsulta.ValorCobrado or CamposConsulta.Ciclo or CamposConsulta.Margen;
        static bool SoloSuper(string c) => c is CamposConsulta.Duracion or CamposConsulta.Proveedor or CamposConsulta.CostoProveedor or CamposConsulta.Margen;
        if (!quien.VeDinero || !quien.EsSuperAdmin)
        {
            campos = [.. campos.Where(c => (quien.VeDinero || !SoloDinero(c)) && (quien.EsSuperAdmin || !SoloSuper(c)))];
            if (campos.Count == 0)
                return Mal("campos", ReglasConsulta.SinColumnas);
        }

        var filtros = s.Filtros ?? new FiltrosConsulta();
        var (criterio, _, _, campo, error) = ReglasConsulta.Criterio(filtros, reloj.GetUtcNow(), quien.VeDinero, quien.EsSuperAdmin);
        if (criterio is null)
            return Mal(campo, error!);

        // Se guarda ya normalizado: códigos de servicio y placas como quedarán al consultar, sin fechas que el periodo ignore.
        var periodoPropio = string.IsNullOrWhiteSpace(filtros.Periodo) || string.Equals(filtros.Periodo.Trim(), "propio", StringComparison.OrdinalIgnoreCase);
        var guardados = new FiltrosConsulta
        {
            TenantId = quien.EsSuperAdmin && filtros.TenantId != Guid.Empty ? filtros.TenantId : null,
            Periodo = string.IsNullOrWhiteSpace(filtros.Periodo) ? null : filtros.Periodo.Trim().ToLowerInvariant(),
            Desde = periodoPropio ? filtros.Desde : null,
            Hasta = periodoPropio ? filtros.Hasta : null,
            Servicios = criterio.Servicios.Count > 0 ? criterio.Servicios : null,
            Resultados = criterio.Resultados.Count > 0 ? [.. criterio.Resultados.Select(r => r.ToString())] : null,
            Placas = criterio.Placas.Count > 0 ? string.Join(' ', criterio.Placas) : null,
            Orden = criterio.Orden != "fecha" ? criterio.Orden : null,
            Usuarios = criterio.Usuarios is { Count: > 0 } u ? u : null,
            Origenes = criterio.Origenes is { Count: > 0 } o ? o : null,
            Motivos = criterio.Motivos is { Count: > 0 } m ? m : null,
            Proveedores = criterio.Proveedores is { Count: > 0 } p ? [.. p.Select(x => x.ToString("D"))] : null,
        };
        return (new DatosValidos(nombre, JsonSerializer.Serialize(guardados, Json), JsonSerializer.Serialize(campos, Json)), null);
    }

    // Las columnas guardadas se pasan por el rol de quien pide ahora (pudo cambiar o ser de otro rol): no se nombra lo que no puede ejecutar.
    private static ConsultaDeLista Vista(Alcance quien, ConsultaGuardada c) => new(
        c.Id.ToString("D"), c.Nombre, TipoPropia, false, JsonSerializer.Deserialize<FiltrosConsulta>(c.Filtros, Json) ?? new FiltrosConsulta(),
        CamposConsulta.Visibles(JsonSerializer.Deserialize<List<string>>(c.Columnas, Json) ?? [], quien.EsSuperAdmin, quien.VeDinero),
        c.Creada, c.Actualizada);
}
