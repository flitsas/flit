using System.Globalization;
using Flit.Iruc.Api.Catalogo;

namespace Flit.Iruc.Api.Habilitaciones;

/// <summary>
/// Filtros de la consulta personalizada (HU #15164), los mismos que se guardan en «Mis consultas» (HU #15165). Los campos se
/// combinan con Y; varios valores de un mismo campo, con O. <see cref="Periodo"/> es relativo (se resuelve al ejecutar, en hora
/// de Colombia); <see cref="Desde"/> y <see cref="Hasta"/> solo aplican cuando el periodo es «propio» o no se envía.
/// </summary>
public sealed record FiltrosConsulta
{
    /// <summary>Solo lo atiende el Super Admin; para cualquier otro usuario se ignora (ve su compañía).</summary>
    public Guid? TenantId { get; init; }
    public string? Periodo { get; init; }
    public DateOnly? Desde { get; init; }
    public DateOnly? Hasta { get; init; }
    public IReadOnlyList<string>? Servicios { get; init; }
    public IReadOnlyList<string>? Resultados { get; init; }

    /// <summary>Lista pegada tal cual: placas separadas por coma, punto y coma, espacio o salto de línea.</summary>
    public string? Placas { get; init; }

    /// <summary>«fecha» (por defecto, la más reciente primero), «servicio», «usuario», «motivo», «ciclo» o «proveedor» (este último solo Super Admin).</summary>
    public string? Orden { get; init; }

    /// <summary>Ids de quien consultó. Solo los usa el administrador de la compañía o el Super Admin; para otros se ignora.</summary>
    public IReadOnlyList<string>? Usuarios { get; init; }

    /// <summary>Códigos de origen: «web» o «api».</summary>
    public IReadOnlyList<string>? Origenes { get; init; }

    /// <summary>Códigos de motivo de fallo (catálogo de <see cref="MotivosFallo"/>, más «sin_motivo»).</summary>
    public IReadOnlyList<string>? Motivos { get; init; }

    /// <summary>Ids de proveedor (los de las opciones). Solo el Super Admin; para otros se ignora.</summary>
    public IReadOnlyList<string>? Proveedores { get; init; }
}

public sealed record SolicitudConsultaPersonalizada
{
    public FiltrosConsulta? Filtros { get; init; }
    public IReadOnlyList<string>? Campos { get; init; }
    public int? Pagina { get; init; }
    public int? Tamano { get; init; }
}

/// <summary>Lista cerrada de campos que puede llevar el resultado.</summary>
public static class CamposConsulta
{
    public const string Fecha = "fecha";
    public const string Servicio = "servicio";
    public const string Resultado = "resultado";
    public const string QuienConsulto = "quienConsulto";
    public const string Placa = "placa";
    public const string Compania = "compania";

    /// <summary>Lo cobrado por la consulta (cero si falló). Solo lo ve quien ve dinero.</summary>
    public const string ValorCobrado = "valorCobrado";

    /// <summary>De dónde se hizo la consulta: «Portal web» o «Integración (API)». Lo ven todos.</summary>
    public const string Desde = "desde";

    /// <summary>Por qué falló (texto en español); vacío si fue exitosa. Lo ven todos.</summary>
    public const string Motivo = "motivo";

    /// <summary>Ciclo de cupo de la consulta. Quien ve dinero.</summary>
    public const string Ciclo = "ciclo";

    /// <summary>Milisegundos que tardó el proveedor. Solo Super Admin.</summary>
    public const string Duracion = "duracion";

    /// <summary>Proveedor del servicio. Solo Super Admin.</summary>
    public const string Proveedor = "proveedor";

    /// <summary>Costo del proveedor por la consulta. Solo Super Admin.</summary>
    public const string CostoProveedor = "costoProveedor";

    /// <summary>Valor cobrado menos costo del proveedor. Solo Super Admin.</summary>
    public const string Margen = "margen";

    public static readonly IReadOnlyList<string> Todos =
        [Fecha, Servicio, Resultado, QuienConsulto, Placa, Compania, ValorCobrado, Desde, Motivo, Ciclo, Duracion, Proveedor, CostoProveedor, Margen];

    /// <summary>
    /// «Compañía», «Duración», «Proveedor» y «Costo del proveedor» son solo del Super Admin; «Valor cobrado» y «Ciclo», de quien ve
    /// dinero (Super Admin o administrador de la compañía); «Margen», del Super Admin que además ve dinero: a cualquier otro usuario
    /// se le quitan, también de lo guardado antes o del sistema. Si no le queda ningún campo, recibe todos los demás que sí puede ver.
    /// </summary>
    public static IReadOnlyList<string> Visibles(IReadOnlyList<string> campos, bool veCompania, bool veDinero)
    {
        ArgumentNullException.ThrowIfNull(campos);
        bool Permitido(string c) => c switch
        {
            Compania or Duracion or Proveedor or CostoProveedor => veCompania,
            ValorCobrado or Ciclo => veDinero,
            Margen => veCompania && veDinero,
            _ => true,
        };
        List<string> visibles = [.. campos.Where(Permitido)];
        return visibles.Count > 0 ? visibles : [.. Todos.Where(Permitido)];
    }
}

/// <summary>Filtros ya validados y normalizados, listos para la base de datos. <see cref="HastaExclusivo"/> no se incluye.</summary>
public sealed record CriterioConsulta(
    DateTimeOffset? Desde, DateTimeOffset? HastaExclusivo, IReadOnlyList<string> Servicios, IReadOnlyList<ResultadoConsumo> Resultados,
    IReadOnlyList<string> Placas, bool PorServicio, string Orden = "fecha", IReadOnlyList<string>? Usuarios = null,
    IReadOnlyList<string>? Origenes = null, IReadOnlyList<string>? Motivos = null, IReadOnlyList<Guid>? Proveedores = null);

/// <summary>Una fila de la base, sin el contenido cifrado.</summary>
public sealed record FilaConsultaPersonalizada(
    Guid Id, DateTimeOffset OcurridoEn, string ServicioNombre, ResultadoConsumo Resultado, string NombreUsuario, string? Placa, string Compania,
    decimal ValorCobrado = 0m, string Origen = "", string? MotivoFallo = null, int Ciclo = 0, int? DuracionMs = null, string Proveedor = "",
    decimal CostoProveedor = 0m)
{
    /// <summary>Texto en español del motivo (el mismo del historial); nulo si la consulta fue exitosa.</summary>
    public string? Motivo => Resultado == ResultadoConsumo.Fallida ? MotivosFallo.Texto(MotivoFallo) : null;

    public decimal Margen => ValorCobrado - CostoProveedor;

    public string Desde => OrigenConsumo.Legible(Origen);
}

/// <summary>
/// Cada fila trae «id» y solo los campos pedidos. <c>Desde</c> y <c>Hasta</c> son las fechas que se aplicaron (nulas = sin acotar).
/// <c>TotalCobrado</c> suma todas las filas del filtro (no solo la página) y es nulo para quien no ve dinero.
/// </summary>
public sealed record ResultadoConsultaPersonalizada(
    int Total, int Pagina, int Tamano, DateOnly? Desde, DateOnly? Hasta, IReadOnlyList<string> Campos,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Filas, decimal? TotalCobrado = null,
    decimal? TotalCosto = null, decimal? TotalMargen = null);

public sealed record OpcionUsuario(string Id, string Nombre);

public sealed record OpcionTexto(string Codigo, string Texto);

/// <summary>Opciones de los desplegables de filtro de la consulta personalizada.</summary>
public sealed record OpcionesConsulta(
    IReadOnlyList<OpcionUsuario> Usuarios, IReadOnlyList<OpcionTexto> Origenes, IReadOnlyList<OpcionTexto> Motivos, IReadOnlyList<OpcionTexto> Proveedores);

/// <summary>Validación y normalización de filtros y campos; la comparten la consulta y el guardado.</summary>
public static class ReglasConsulta
{
    public const int PlacasMaximas = 500;
    public const int LargoMaximoPlacas = 10_000;
    public const int ServiciosMaximos = 50;
    public const int UsuariosMaximos = 100;
    public const int ProveedoresMaximos = 50;
    public const int LargoMaximoUsuario = 200;
    public const string SinColumnas = "Deja al menos una columna.";

    /// <summary>Colombia no tiene horario de verano: UTC-5 fijo.</summary>
    public static readonly TimeSpan ZonaColombia = TimeSpan.FromHours(-5);

    private static readonly string[] Periodos = ["hoy", "7dias", "30dias", "todo", "propio"];
    private static readonly string[] Ordenes = ["fecha", "servicio", "usuario", "motivo", "ciclo", "proveedor"];
    private static readonly char[] Separadores = [' ', ',', ';', '\n', '\r', '\t'];

    /// <summary>Campos pedidos en el orden de <see cref="CamposConsulta.Todos"/> y sin repetidos.</summary>
    public static (IReadOnlyList<string> Campos, string? Error) Campos(IReadOnlyList<string>? pedidos)
    {
        if (pedidos is null || pedidos.Count == 0)
            return ([], SinColumnas);
        if (pedidos.Any(p => !CamposConsulta.Todos.Contains(p, StringComparer.Ordinal)))
            return ([], $"Campo no permitido. Los campos son: {string.Join(", ", CamposConsulta.Todos)}.");
        return ([.. CamposConsulta.Todos.Where(c => pedidos.Contains(c, StringComparer.Ordinal))], null);
    }

    /// <summary>Placas normalizadas y sin repetidos. Una entrada que no sea placa es un error: ignorarla ampliaría el resultado.</summary>
    public static (IReadOnlyList<string> Placas, string? Error) Placas(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return ([], null);
        if (texto.Length > LargoMaximoPlacas)
            return ([], $"Escribe máximo {PlacasMaximas} placas.");
        var placas = new HashSet<string>(StringComparer.Ordinal);
        var malas = new List<string>();
        foreach (var parte in texto.Split(Separadores, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (PlacaConsulta.Normalizar(parte) is { } placa)
                placas.Add(placa);
            else
                malas.Add(parte.Length > PlacaConsulta.LongitudMaxima ? parte[..PlacaConsulta.LongitudMaxima] : parte);
        }

        if (malas.Count > 0)
            return ([], $"Estas placas no son válidas: {string.Join(", ", malas.Take(5))}.");
        return placas.Count > PlacasMaximas ? ([], $"Escribe máximo {PlacasMaximas} placas.") : ([.. placas], null);
    }

    /// <summary>
    /// <paramref name="veUsuarios"/> (administrador de la compañía o Super Admin) y <paramref name="veProveedores"/> (Super Admin): sin
    /// ese permiso el filtro se ignora, no se valida. Por defecto no hay permiso.
    /// </summary>
    public static (CriterioConsulta? Criterio, DateOnly? Desde, DateOnly? Hasta, string Campo, string? Error) Criterio(
        FiltrosConsulta f, DateTimeOffset ahora, bool veUsuarios = false, bool veProveedores = false)
    {
        ArgumentNullException.ThrowIfNull(f);
        (CriterioConsulta?, DateOnly?, DateOnly?, string, string?) Mal(string campo, string error) => (null, null, null, campo, error);

        var periodo = string.IsNullOrWhiteSpace(f.Periodo) ? "propio" : f.Periodo.Trim().ToLowerInvariant();
        if (!Periodos.Contains(periodo))
            return Mal("periodo", $"El periodo debe ser: {string.Join(", ", Periodos)}.");
        var hoy = DateOnly.FromDateTime(ahora.ToOffset(ZonaColombia).DateTime);
        var (desde, hasta) = periodo switch
        {
            "hoy" => ((DateOnly?)hoy, (DateOnly?)hoy),
            "7dias" => (hoy.AddDays(-6), hoy),
            "30dias" => (hoy.AddDays(-29), hoy),
            "todo" => (null, null),
            _ => (f.Desde, f.Hasta),
        };
        if (desde is { } d && hasta is { } h && d > h)
            return Mal("desde", "La fecha inicial no puede ser posterior a la final.");
        if (hasta == DateOnly.MaxValue)
            return Mal("hasta", "La fecha final no es válida.");

        var servicios = (f.Servicios ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(ServicioCatalogo.NormalizarCodigo).Distinct().ToList();
        if (servicios.Count > ServiciosMaximos)
            return Mal("servicios", $"Elige máximo {ServiciosMaximos} servicios.");

        var resultados = new List<ResultadoConsumo>();
        foreach (var texto in f.Resultados ?? [])
        {
            var valido = Enum.GetValues<ResultadoConsumo>().Where(v => string.Equals(v.ToString(), texto, StringComparison.OrdinalIgnoreCase)).ToList();
            if (valido.Count != 1)
                return Mal("resultados", "El resultado debe ser Exitosa o Fallida.");
            resultados.Add(valido[0]);
        }

        var (placas, errorPlacas) = Placas(f.Placas);
        if (errorPlacas is not null)
            return Mal("placas", errorPlacas);

        var orden = string.IsNullOrWhiteSpace(f.Orden) ? "fecha" : f.Orden.Trim().ToLowerInvariant();
        // «proveedor» es del Super Admin y «ciclo» de quien ve dinero (en todos los llamadores veUsuarios == VeDinero); para otro, el
        // orden pedido no aplica y se queda la fecha.
        if ((orden == "proveedor" && !veProveedores) || (orden == "ciclo" && !veUsuarios))
            orden = "fecha";
        if (!Ordenes.Contains(orden))
        {
            var validos = new List<string> { "fecha", "servicio", "usuario", "motivo" };
            if (veUsuarios)
                validos.Add("ciclo");
            if (veProveedores)
                validos.Add("proveedor");
            return Mal("orden", $"El orden debe ser {string.Join(", ", validos.Take(validos.Count - 1))} o {validos[^1]}.");
        }

        List<string> usuarios = [];
        if (veUsuarios)
        {
            usuarios = [.. (f.Usuarios ?? []).Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Distinct(StringComparer.Ordinal)];
            if (usuarios.Count > UsuariosMaximos)
                return Mal("usuarios", $"Elige máximo {UsuariosMaximos} usuarios.");
            if (usuarios.Any(u => u.Length > LargoMaximoUsuario))
                return Mal("usuarios", "Uno de los usuarios no es válido.");
        }

        var origenes = new List<string>();
        foreach (var o in (f.Origenes ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.Trim().ToLowerInvariant()).Distinct())
        {
            if (!Consumo.Origenes.Contains(o))
                return Mal("origenes", "El origen debe ser web o api.");
            origenes.Add(o);
        }

        var motivos = new List<string>();
        foreach (var m in (f.Motivos ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim().ToLowerInvariant()).Distinct())
        {
            if (m != MotivosFallo.SinMotivo && !MotivosFallo.Codigos.Contains(m))
                return Mal("motivos", "Uno de los motivos no es válido.");
            motivos.Add(m);
        }

        List<Guid> proveedores = [];
        if (veProveedores)
        {
            foreach (var p in (f.Proveedores ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Guid.TryParse(p, out var id) || id == Guid.Empty)
                    return Mal("proveedores", "Uno de los proveedores no es válido.");
                proveedores.Add(id);
            }

            if (proveedores.Count > ProveedoresMaximos)
                return Mal("proveedores", $"Elige máximo {ProveedoresMaximos} proveedores.");
        }

        var criterio = new CriterioConsulta(
            Instante(desde), Instante(hasta?.AddDays(1)), servicios, [.. resultados.Distinct()], placas, orden == "servicio", orden,
            usuarios, origenes, motivos, proveedores);
        return (criterio, desde, hasta, string.Empty, null);
    }

    // Npgsql solo compara instantes en UTC: la medianoche de Colombia se convierte antes de consultar.
    private static DateTimeOffset? Instante(DateOnly? dia) =>
        dia is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), ZonaColombia).ToUniversalTime() : null;
}

/// <summary>
/// Consulta personalizada (HU #15164). El cliente solo ve su compañía aunque pida otra; el Super Admin, la que elija o todas.
/// Nunca toca el contenido cifrado.
/// </summary>
public sealed class ConsultaPersonalizadaHandler(IConsumosRepositorio consumos, TimeProvider reloj)
{
    public const int TamanoPorDefecto = 20;
    private static readonly int[] Tamanos = [10, 20, 30, 50];

    public async Task<ResultadoOperacion<ResultadoConsultaPersonalizada>> EjecutarAsync(
        Alcance quien, SolicitudConsultaPersonalizada solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        ArgumentNullException.ThrowIfNull(solicitud);
        static ResultadoOperacion<ResultadoConsultaPersonalizada> Mal(string campo, string error) =>
            ResultadoOperacion<ResultadoConsultaPersonalizada>.Falla(EstadoOperacion.Invalido, campo, error);

        if (!quien.EsSuperAdmin && quien.TenantId is null)
            return ResultadoOperacion<ResultadoConsultaPersonalizada>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");

        var (campos, errorCampos) = ReglasConsulta.Campos(solicitud.Campos);
        if (errorCampos is not null)
            return Mal("campos", errorCampos);

        campos = CamposConsulta.Visibles(campos, quien.EsSuperAdmin, quien.VeDinero);

        var pagina = solicitud.Pagina ?? 1;
        var tamano = solicitud.Tamano ?? TamanoPorDefecto;
        if (!Tamanos.Contains(tamano))
            return Mal("tamano", "El tamaño de página debe ser 10, 20, 30 o 50.");
        if (pagina < 1 || pagina > int.MaxValue / tamano)
            return Mal("pagina", "La página no es válida.");

        var filtros = solicitud.Filtros ?? new FiltrosConsulta();
        var (criterio, desde, hasta, campo, error) = ReglasConsulta.Criterio(filtros, reloj.GetUtcNow(), quien.VeDinero, quien.EsSuperAdmin);
        if (criterio is null)
            return Mal(campo, error!);

        var tenant = quien.EsSuperAdmin ? (filtros.TenantId == Guid.Empty ? null : filtros.TenantId) : quien.TenantId;
        var (total, filas) = await consumos.BuscarAsync(tenant, criterio, (pagina - 1) * tamano, tamano, ct).ConfigureAwait(false);
        decimal? totalCobrado = quien.VeDinero ? await consumos.TotalCobradoAsync(tenant, criterio, ct).ConfigureAwait(false) : null;
        decimal? totalCosto = quien.EsSuperAdmin ? await consumos.TotalCostoAsync(tenant, criterio, ct).ConfigureAwait(false) : null;
        decimal? totalMargen = totalCosto is { } costo ? (totalCobrado ?? 0m) - costo : null;
        return ResultadoOperacion<ResultadoConsultaPersonalizada>.Ok(new ResultadoConsultaPersonalizada(
            total, pagina, tamano, desde, hasta, campos, [.. filas.Select(f => Proyectar(f, campos))], totalCobrado, totalCosto, totalMargen));
    }

    /// <summary>
    /// Opciones de los desplegables de filtro. Usuarios solo para quien ve dinero y proveedores solo para el Super Admin; los demás
    /// reciben listas vacías. La compañía sale del token (el Super Admin puede elegir una; sin elegir, todas).
    /// </summary>
    public async Task<ResultadoOperacion<OpcionesConsulta>> OpcionesAsync(Alcance quien, Guid? tenantId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quien);
        if (!quien.EsSuperAdmin && quien.TenantId is null)
            return ResultadoOperacion<OpcionesConsulta>.Falla(EstadoOperacion.Prohibido, "tenantId", "No tienes acceso a esa compañía.");
        var tenant = quien.EsSuperAdmin ? (tenantId == Guid.Empty ? null : tenantId) : quien.TenantId;
        var (usuarios, proveedores) = await consumos.OpcionesAsync(tenant, quien.VeDinero, quien.EsSuperAdmin, ct).ConfigureAwait(false);
        IReadOnlyList<OpcionTexto> origenes = [.. Consumo.Origenes.Select(o => new OpcionTexto(o, OrigenConsumo.Legible(o)))];
        IReadOnlyList<OpcionTexto> motivos =
            [.. MotivosFallo.Codigos.Append(MotivosFallo.SinMotivo).Select(m => new OpcionTexto(m, MotivosFallo.Texto(m)))];
        return ResultadoOperacion<OpcionesConsulta>.Ok(new OpcionesConsulta(usuarios, origenes, motivos, proveedores));
    }

    private static Dictionary<string, object?> Proyectar(FilaConsultaPersonalizada f, IReadOnlyList<string> campos)
    {
        var fila = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = f.Id.ToString("D", CultureInfo.InvariantCulture) };
        foreach (var campo in campos)
        {
            fila[campo] = campo switch
            {
                CamposConsulta.Fecha => f.OcurridoEn,
                CamposConsulta.Servicio => f.ServicioNombre,
                CamposConsulta.Resultado => f.Resultado.ToString(),
                // Sin nombre en el token, igual que el historial: se muestra la compañía.
                CamposConsulta.QuienConsulto => f.NombreUsuario.Length > 0 ? f.NombreUsuario : f.Compania,
                CamposConsulta.Placa => f.Placa,
                CamposConsulta.ValorCobrado => f.ValorCobrado,
                CamposConsulta.Desde => f.Desde,
                CamposConsulta.Motivo => f.Motivo,
                CamposConsulta.Ciclo => f.Ciclo,
                CamposConsulta.Duracion => f.DuracionMs,
                CamposConsulta.Proveedor => f.Proveedor,
                CamposConsulta.CostoProveedor => f.CostoProveedor,
                CamposConsulta.Margen => f.Margen,
                _ => f.Compania,
            };
        }

        return fila;
    }
}
