using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Contratos;
using Flit.Flotas.Api.Plataforma;
using Grpc.Core;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Flotas.Api.Modulos.Pilares;

/// <summary>Estado de lo que Flotas sabe de un pilar de una placa. Un texto estable: lo muestra el frontend tal cual.</summary>
public static class EstadoPilar
{
    /// <summary>La fuente respondió: las cifras valen (cero incluido).</summary>
    public const string Ok = "ok";

    /// <summary>La compañía no tiene ese producto activo: Flotas no puede saber, no es «cero».</summary>
    public const string SinProducto = "sin_producto";

    /// <summary>La compañía tiene el producto pero la placa no está en él (solo Impuestos).</summary>
    public const string SinDato = "sin_dato";

    /// <summary>La fuente no respondió a tiempo o falló; se reintenta en la próxima carga.</summary>
    public const string NoDisponible = "no_disponible";
}

/// <summary>Comparendos de una placa según Comparendos: cuántos siguen por pagar, su valor y cuántos están en cobro coactivo.</summary>
/// <summary><see cref="ConsultadoEn"/> solo viene cuando el dato es de una consulta externa de «Solo Flotas» (no del producto Comparendos).</summary>
public sealed record PilarComparendos(
    string Estado,
    int Pendientes = 0,
    decimal Valor = 0m,
    int Coactivo = 0,
    DateTimeOffset? ConsultadoEn = null,
    string? ModalidadCobro = null,
    string? OrganismoTransito = null);

/// <summary>Impuesto vehicular de una placa según Impuestos (CON_DEUDA, COACTIVO, AL_DIA, SIN_COBERTURA…).</summary>
public sealed record PilarImpuesto(
    string Estado,
    string? Situacion = null,
    bool ConDeuda = false,
    decimal? Total = null,
    DateTimeOffset? ConsultadoEn = null,
    string? DepartamentoCodigo = null,
    string? DepartamentoNombre = null);

/// <summary>Los pilares de una placa que Flotas no mide por sí misma.</summary>
public sealed record PilaresDePlaca(PilarComparendos Comparendos, PilarImpuesto Impuesto);

/// <summary>Cifras de toda la flota para las tarjetas de exposición. <see cref="Truncada"/>: la flota superó el tope y solo se evaluó una parte.</summary>
public sealed record ExposicionFlota(
    string EstadoComparendos, string EstadoImpuesto, int Evaluadas, bool Truncada,
    int PlacasConComparendos, int ComparendosPendientes, decimal ValorComparendos, int ComparendosCoactivo,
    int PlacasConDeudaImpuesto, int PlacasImpuestoCoactivo, decimal TotalImpuesto);

/// <summary>Interruptor de circuito mínimo por fuente: tras <see cref="Fallos"/> fallos seguidos no vuelve a preguntar durante <see cref="Pausa"/>.</summary>
public sealed class CortacircuitosPilares(TimeProvider reloj)
{
    public const int Fallos = 3;
    public static readonly TimeSpan Pausa = TimeSpan.FromSeconds(30);

    private readonly object _candado = new();
    private readonly Dictionary<string, (int Seguidos, DateTimeOffset? AbiertoHasta)> _fuentes = [];

    public bool Permite(string fuente)
    {
        lock (_candado)
            return !_fuentes.TryGetValue(fuente, out var e) || e.AbiertoHasta is not { } hasta || reloj.GetUtcNow() >= hasta;
    }

    public void Exito(string fuente)
    {
        lock (_candado)
            _fuentes.Remove(fuente);
    }

    public void Fallo(string fuente)
    {
        lock (_candado)
        {
            var seguidos = (_fuentes.TryGetValue(fuente, out var e) ? e.Seguidos : 0) + 1;
            _fuentes[fuente] = (seguidos, seguidos >= Fallos ? reloj.GetUtcNow() + Pausa : null);
        }
    }
}

/// <summary>
/// Pilares de comparendos e impuesto de las placas de la flota (Fase 1 de los monitores). Solo LEE lo que Comparendos e Impuestos ya exponen a
/// Flotas por gRPC (ADR-0064) y solo pregunta por los productos que la compañía tiene activos (los reporta Identidad). Cuida a esos productos:
/// plazo corto, caché por empresa y placa, cortacircuitos por fuente y un interruptor global (<see cref="ClaveHabilitado"/>, apagado por defecto).
/// Si una fuente falla, ese pilar queda «no disponible» y la flota sigue mostrando SOAT y revisión.
/// </summary>
public sealed partial class ServicioPilares(
    IFuenteDeComparendos comparendos, IFuenteDeImpuestos impuestos, IProductosHabilitados productos, IMemoryCache cache,
    CortacircuitosPilares cortacircuitos, IConfiguration configuracion, ILogger<ServicioPilares> log, Flit.Flotas.Api.Modulos.SoloFlotas.ServicioSoloFlotas? soloFlotas = null)
{
    public const string ClaveHabilitado = "Flotas:Pilares:Habilitado";
    public const string ClavePlazo = "Flotas:Pilares:PlazoSegundos";
    public const string ClavePlazoExposicion = "Flotas:Pilares:PlazoExposicionSegundos";
    public const string ClaveCache = "Flotas:Pilares:CacheSegundos";
    public const string ClaveTopeExposicion = "Flotas:Pilares:TopeExposicion";
    public const int PlazoPorDefecto = 3;
    public const int PlazoExposicionPorDefecto = 20;
    public const int CachePorDefecto = 60;
    public const int TopeExposicionPorDefecto = 5000;
    private const string Comparendos = "comparendos";
    private const string Impuestos = "impuestos";

    public bool Habilitado => configuracion.GetValue(ClaveHabilitado, false);

    public int TopeExposicion => Math.Max(configuracion.GetValue(ClaveTopeExposicion, TopeExposicionPorDefecto), 1);

    private TimeSpan Vigencia => TimeSpan.FromSeconds(Math.Max(configuracion.GetValue(ClaveCache, CachePorDefecto), 1));

    /// <summary>Los pilares de las placas pedidas (una página de la flota), con el plazo corto de una pantalla interactiva.</summary>
    public Task<IReadOnlyDictionary<string, PilaresDePlaca>> ParaPlacasAsync(Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct) =>
        ParaPlacasAsync(empresa, placas, TimeSpan.FromSeconds(Math.Max(configuracion.GetValue(ClavePlazo, PlazoPorDefecto), 1)), ct);

    private async Task<IReadOnlyDictionary<string, PilaresDePlaca>> ParaPlacasAsync(Guid empresa, IReadOnlyCollection<string> placas, TimeSpan plazo, CancellationToken ct)
    {
        var activos = await productos.ProductosActivosAsync(empresa, ct).ConfigureAwait(false);
        var deComparendos = await LeerComparendosAsync(empresa, placas, activos, plazo, ct).ConfigureAwait(false);
        var deImpuestos = await LeerImpuestosAsync(empresa, placas, activos, plazo, ct).ConfigureAwait(false);
        return placas.Distinct(StringComparer.Ordinal).ToDictionary(p => p, p => new PilaresDePlaca(deComparendos[p], deImpuestos[p]), StringComparer.Ordinal);
    }

    /// <summary>Los pilares de una lista grande de placas (monitores, exportes y constancias), con el plazo largo.</summary>
    public Task<IReadOnlyDictionary<string, PilaresDePlaca>> ParaFlotaAsync(Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct) =>
        ParaPlacasAsync(empresa, placas, TimeSpan.FromSeconds(Math.Max(configuracion.GetValue(ClavePlazoExposicion, PlazoExposicionPorDefecto), 1)), ct);

    /// <summary>Cifras de toda la flota (hasta el tope), con un plazo mayor porque no bloquea la tabla.</summary>
    public async Task<ExposicionFlota> ExposicionAsync(Guid empresa, IReadOnlyCollection<string> placas, bool truncada, CancellationToken ct)
    {
        var plazo = TimeSpan.FromSeconds(Math.Max(configuracion.GetValue(ClavePlazoExposicion, PlazoExposicionPorDefecto), 1));
        var pilares = await ParaPlacasAsync(empresa, placas, plazo, ct).ConfigureAwait(false);
        var c = pilares.Values.Select(v => v.Comparendos).ToList();
        var i = pilares.Values.Select(v => v.Impuesto).ToList();
        return new ExposicionFlota(
            Resumir(c.Select(x => x.Estado)), Resumir(i.Select(x => x.Estado)), placas.Count, truncada,
            c.Count(x => x.Estado == EstadoPilar.Ok && x.Pendientes > 0), c.Sum(x => x.Pendientes), c.Sum(x => x.Valor), c.Sum(x => x.Coactivo),
            i.Count(x => x.ConDeuda || x.Situacion == "COACTIVO"), i.Count(x => x.Situacion == "COACTIVO"), i.Sum(x => x.Total ?? 0m));
    }

    /// <summary>Un estado para toda la flota: «ok» si algo respondió, y si no, el motivo común.</summary>
    private static string Resumir(IEnumerable<string> estados)
    {
        var lista = estados.Distinct(StringComparer.Ordinal).ToList();
        if (lista.Contains(EstadoPilar.Ok, StringComparer.Ordinal) || lista.Contains(EstadoPilar.SinDato, StringComparer.Ordinal))
            return EstadoPilar.Ok;
        return lista.Count == 1 ? lista[0] : lista.Contains(EstadoPilar.NoDisponible, StringComparer.Ordinal) ? EstadoPilar.NoDisponible : EstadoPilar.SinProducto;
    }

    private async Task<Dictionary<string, PilarComparendos>> LeerComparendosAsync(
        Guid empresa, IReadOnlyCollection<string> placas, IReadOnlySet<string>? activos, TimeSpan plazo, CancellationToken ct)
    {
        var resultado = new Dictionary<string, PilarComparendos>(StringComparer.Ordinal);
        if (activos is null || !activos.Contains(Comparendos))
        {
            // Identidad no respondió o la compañía no tiene Comparendos: no se le pregunta nada a Comparendos.
            var estado = activos is null ? EstadoPilar.NoDisponible : EstadoPilar.SinProducto;
            // «Solo Flotas»: lo ya consultado en la fuente externa, nunca una consulta nueva desde aquí.
            var externas = activos is not null && soloFlotas is not null && await soloFlotas.EmpresaActivaAsync(empresa, ct).ConfigureAwait(false)
                ? await soloFlotas.LeerAsync(empresa, placas, ct).ConfigureAwait(false)
                : null;
            foreach (var p in placas)
                resultado[p] = externas is not null
                    ? externas.TryGetValue(p, out var e) ? new PilarComparendos(EstadoPilar.Ok, e.Pendientes, e.Valor, e.Coactivo, e.ConsultadoEn) : new PilarComparendos(EstadoPilar.SinDato)
                    : new PilarComparendos(estado);
            return resultado;
        }

        var faltan = new List<string>();
        foreach (var p in placas.Distinct(StringComparer.Ordinal))
        {
            if (cache.TryGetValue((Comparendos, empresa, p), out PilarComparendos? guardado) && guardado is not null)
                resultado[p] = guardado;
            else
                faltan.Add(p);
        }

        if (faltan.Count == 0)
            return resultado;
        var lectura = await PreguntarAsync(Comparendos, plazo, c => comparendos.LeerAsync(faltan, c), ct).ConfigureAwait(false);
        if (lectura is null)
        {
            foreach (var p in faltan)
                resultado[p] = new PilarComparendos(EstadoPilar.NoDisponible);
            return resultado;
        }

        var porPlaca = lectura.Filas.Where(k => k.EsPendiente).GroupBy(k => k.Placa, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var p in faltan)
        {
            var pilar = porPlaca.TryGetValue(p, out var filas)
                ? new PilarComparendos(
                    EstadoPilar.Ok,
                    filas.Count,
                    filas.Sum(k => k.Valor),
                    filas.Count(k => k.EnCobroCoactivo),
                    filas.Max(k => k.ConsultadoEn),
                    filas.Any(k => k.EnCobroCoactivo) ? "COACTIVO" : filas.Select(k => k.ModalidadCobro).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m) && m != "ORDINARIO") ?? "ORDINARIO",
                    filas.Select(k => k.OrganismoTransito).FirstOrDefault(o => !string.IsNullOrWhiteSpace(o)))
                : new PilarComparendos(EstadoPilar.Ok);
            cache.Set((Comparendos, empresa, p), pilar, Vigencia);
            resultado[p] = pilar;
        }

        return resultado;
    }

    private async Task<Dictionary<string, PilarImpuesto>> LeerImpuestosAsync(
        Guid empresa, IReadOnlyCollection<string> placas, IReadOnlySet<string>? activos, TimeSpan plazo, CancellationToken ct)
    {
        var resultado = new Dictionary<string, PilarImpuesto>(StringComparer.Ordinal);
        if (activos is null || !activos.Contains(Impuestos))
        {
            var estado = activos is null ? EstadoPilar.NoDisponible : EstadoPilar.SinProducto;
            // «Solo Flotas»: lo ya consultado de impuesto, nunca una consulta nueva desde aquí.
            var externas = activos is not null && soloFlotas is { ImpuestoDisponible: true } && await soloFlotas.EmpresaActivaAsync(empresa, ct).ConfigureAwait(false)
                ? await soloFlotas.LeerImpuestoAsync(empresa, placas, ct).ConfigureAwait(false)
                : null;
            foreach (var p in placas)
                resultado[p] = externas is not null
                    ? externas.TryGetValue(p, out var e) ? new PilarImpuesto(EstadoPilar.Ok, e.Situacion, e.ConDeuda, e.Total, e.ConsultadoEn) : new PilarImpuesto(EstadoPilar.SinDato)
                    : new PilarImpuesto(estado);
            return resultado;
        }

        var faltan = new List<string>();
        foreach (var p in placas.Distinct(StringComparer.Ordinal))
        {
            if (cache.TryGetValue((Impuestos, empresa, p), out PilarImpuesto? guardado) && guardado is not null)
                resultado[p] = guardado;
            else
                faltan.Add(p);
        }

        if (faltan.Count == 0)
            return resultado;
        var lectura = await PreguntarAsync(Impuestos, plazo, c => impuestos.LeerAsync(faltan, c), ct).ConfigureAwait(false);
        if (lectura is null)
        {
            foreach (var p in faltan)
                resultado[p] = new PilarImpuesto(EstadoPilar.NoDisponible);
            return resultado;
        }

        var porPlaca = lectura.Filas.GroupBy(i => i.Placa, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var p in faltan)
        {
            var pilar = porPlaca.TryGetValue(p, out var i)
                ? new PilarImpuesto(EstadoPilar.Ok, i.Situacion, i.ConDeuda, i.TotalAPagar, i.ConsultadoEn, i.DepartamentoCodigo, i.DepartamentoNombre)
                : new PilarImpuesto(EstadoPilar.SinDato);
            cache.Set((Impuestos, empresa, p), pilar, Vigencia);
            resultado[p] = pilar;
        }

        return resultado;
    }

    /// <summary>Pregunta a una fuente con plazo y cortacircuitos; null si no respondió (cerrada, vencida o con error).</summary>
    private async Task<LecturaDeFuente<T>?> PreguntarAsync<T>(string fuente, TimeSpan plazo, Func<CancellationToken, Task<LecturaDeFuente<T>>> leer, CancellationToken ct)
    {
        if (!cortacircuitos.Permite(fuente))
            return null;
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(plazo);
        try
        {
            var lectura = await leer(limite.Token).ConfigureAwait(false);
            if (lectura.Fallo)
            {
                cortacircuitos.Fallo(fuente);
                return null;
            }

            cortacircuitos.Exito(fuente);
            return lectura;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && (ex is OperationCanceledException or RpcException))
        {
            cortacircuitos.Fallo(fuente);
            NoRespondio(log, fuente);
            return null;
        }
    }

    [LoggerMessage(EventId = 138010, Level = LogLevel.Warning, Message = "La fuente {Fuente} no respondió a tiempo para los pilares de la flota; el pilar queda no disponible")]
    private static partial void NoRespondio(ILogger logger, string fuente);
}

internal static class RegistroPilares
{
    public static IServiceCollection AddPilares(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.TryAddSingleton<CortacircuitosPilares>();
        services.TryAddScoped<ServicioPilares>();
        return services;
    }
}
