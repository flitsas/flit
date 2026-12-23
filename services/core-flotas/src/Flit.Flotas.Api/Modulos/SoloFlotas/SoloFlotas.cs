using System.Globalization;
using Flit.Consultas.Grpc.V1;
using Flit.Flotas.Api.Modulos.Comun;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Modulos.Pilares;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Flit.Platform.Sdk.Grpc;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Modulos.SoloFlotas;

/// <summary>Una empresa que activó «Solo Flotas»: consultar sus comparendos por placa en la fuente externa (por core-consultas) aunque no tenga el producto Comparendos.</summary>
public sealed class SoloFlotasEmpresa : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public bool Habilitada { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

/// <summary>Último resultado externo de una placa. Se reutiliza mientras esté vigente: no se vuelve a la fuente.</summary>
public sealed class ConsultaExterna : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    public int Pendientes { get; set; }

    public decimal Valor { get; set; }

    public int Coactivo { get; set; }

    public DateTimeOffset ConsultadoEn { get; set; }
}

/// <summary>Cuántas consultas externas hizo una empresa en un día (Bogotá): el presupuesto diario.</summary>
public sealed class ConsumoExterno : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public DateOnly Dia { get; set; }

    public int Consultas { get; set; }
}

internal sealed class SoloFlotasConfiguracion : IEntityTypeConfiguration<SoloFlotasEmpresa>, IEntityTypeConfiguration<ConsultaExterna>, IEntityTypeConfiguration<ConsumoExterno>
{
    public void Configure(EntityTypeBuilder<SoloFlotasEmpresa> b)
    {
        b.ToTable("solo_flotas_empresa");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        b.Property(x => x.Habilitada).HasColumnName("habilitada");
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
    }

    public void Configure(EntityTypeBuilder<ConsultaExterna> b)
    {
        b.ToTable("consulta_externa");
        b.HasKey(x => new { x.TenantId, x.Placa });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(12);
        b.Property(x => x.Pendientes).HasColumnName("pendientes");
        b.Property(x => x.Valor).HasColumnName("valor").HasPrecision(18, 2);
        b.Property(x => x.Coactivo).HasColumnName("coactivo");
        b.Property(x => x.ConsultadoEn).HasColumnName("consultado_en");
    }

    public void Configure(EntityTypeBuilder<ConsumoExterno> b)
    {
        b.ToTable("consumo_externo");
        b.HasKey(x => new { x.TenantId, x.Dia });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Dia).HasColumnName("dia");
        b.Property(x => x.Consultas).HasColumnName("consultas");
    }
}

/// <summary>Resultado de preguntar por los comparendos de una placa a la fuente externa. <see cref="Error"/>: no se pudo saber (no es «cero»).</summary>
public sealed record MultasDePlaca(bool Error, int Pendientes = 0, decimal Valor = 0m, int Coactivo = 0);

public interface IFuenteMultas
{
    bool Disponible { get; }

    Task<MultasDePlaca> ConsultarAsync(string placa, CancellationToken ct);
}

internal sealed class SinMultas : IFuenteMultas
{
    public bool Disponible => false;

    public Task<MultasDePlaca> ConsultarAsync(string placa, CancellationToken ct) => Task.FromResult(new MultasDePlaca(true));
}

/// <summary>Adaptador gRPC de <c>ConsultasService.ConsultarMultas</c> por placa, con la caché de core-consultas (sin forzar actualización).</summary>
internal sealed partial class FuenteMultasConsultas(ConsultasService.ConsultasServiceClient cliente, ILogger<FuenteMultasConsultas> log) : IFuenteMultas
{
    public bool Disponible => true;

    public async Task<MultasDePlaca> ConsultarAsync(string placa, CancellationToken ct)
    {
        try
        {
            var r = await cliente.ConsultarMultasAsync(new ConsultarMultasRequest
            {
                Placa = new Flit.Platform.Grpc.V1.Placa { Valor = placa },
                Opciones = new OpcionesConsulta { ForzarActualizacion = false, Referencia = "flotas.solo-flotas" },
            }, cancellationToken: ct).ConfigureAwait(false);
            return Mapear(r.Resultado);
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            Fallo(log, ex.StatusCode);
            return new MultasDePlaca(true);
        }
    }

    /// <summary>Del chequeo «multas» a las cifras que usa Flotas; sin ese chequeo o con el proveedor caído, es un error (no un cero).</summary>
    internal static MultasDePlaca Mapear(ResultadoConsulta? resultado)
    {
        var chequeo = resultado?.Chequeos.FirstOrDefault(c => string.Equals(c.Clave, "multas", StringComparison.OrdinalIgnoreCase));
        if (chequeo is null || chequeo.Estado is EstadoChequeo.Error or EstadoChequeo.Unspecified)
            return new MultasDePlaca(true);
        var valor = chequeo.Comparendos.Sum(c => decimal.TryParse(c.Valor, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m);
        var coactivo = chequeo.Comparendos.Count(c => (c.Estado ?? string.Empty).Contains("coactivo", StringComparison.OrdinalIgnoreCase));
        return new MultasDePlaca(false, chequeo.Comparendos.Count, valor, coactivo);
    }

    [LoggerMessage(EventId = 138030, Level = LogLevel.Warning, Message = "core-consultas respondió {Codigo} a la consulta de multas de Solo Flotas")]
    private static partial void Fallo(ILogger logger, StatusCode codigo);
}

/// <summary>
/// «Solo Flotas» (Fase 5): para una empresa sin el producto Comparendos, consulta los comparendos de sus placas por core-consultas (la única salida externa)
/// con límites propios: interruptor global y por empresa (apagados por defecto), presupuesto diario por empresa, vigencia del resultado y pocas consultas
/// a la vez. Solo comparendos: el impuesto vehicular necesita el departamento y el documento del propietario, que Flotas no tiene.
/// </summary>
public sealed class ServicioSoloFlotas(FlotasDb db, IFuenteMultas fuente, IFuenteDatosRunt runt, IFuenteImpuestoExterno impuesto, IConfiguration configuracion, TimeProvider reloj)
{
    public const string ClaveHabilitado = "Flotas:SoloFlotas:Habilitado";
    public const string ClaveTopeDiario = "Flotas:SoloFlotas:TopeDiario";
    public const string ClaveVigenciaHoras = "Flotas:SoloFlotas:VigenciaHoras";
    public const string ClaveConcurrencia = "Flotas:SoloFlotas:Concurrencia";
    public const int TopeDiarioPorDefecto = 1000;
    public const int VigenciaHorasPorDefecto = 6;
    public const int ConcurrenciaPorDefecto = 2;
    public const int PlacasPorSolicitud = 50;
    public const int PlacasImpuestoPorSolicitud = 20;

    public bool Habilitado => configuracion.GetValue(ClaveHabilitado, false) && fuente.Disponible;

    /// <summary>El impuesto necesita además leer el RUNT y la fuente de impuesto de core-consultas.</summary>
    public bool ImpuestoDisponible => Habilitado && runt.Disponible && impuesto.Disponible;

    public int TopeDiario => Math.Max(configuracion.GetValue(ClaveTopeDiario, TopeDiarioPorDefecto), 0);

    public TimeSpan Vigencia => TimeSpan.FromHours(Math.Max(configuracion.GetValue(ClaveVigenciaHoras, VigenciaHorasPorDefecto), 1));

    public async Task<bool> EmpresaActivaAsync(Guid empresa, CancellationToken ct) =>
        Habilitado && await db.SoloFlotasEmpresas.IgnoreQueryFilters().AnyAsync(x => x.TenantId == empresa && x.Habilitada, ct).ConfigureAwait(false);

    /// <summary>Lo ya consultado de esas placas (vigente o no: se muestra con su fecha).</summary>
    public async Task<Dictionary<string, ConsultaExterna>> LeerAsync(Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct) =>
        await db.ConsultasExternas.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == empresa && placas.Contains(x.Placa)).ToDictionaryAsync(x => x.Placa, StringComparer.Ordinal, ct).ConfigureAwait(false);

    public sealed record Resultado(int Consultadas, int Vigentes, int SinPresupuesto, int Errores, int Restantes);

    /// <summary>Actualiza hasta <see cref="PlacasPorSolicitud"/> placas con resultado vencido o ausente, sin pasar del presupuesto del día.</summary>
    public async Task<Resultado> ActualizarAsync(Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var dia = DateOnly.FromDateTime(ZonaBogota.Local(ahora));
        var previas = await LeerAsync(empresa, placas, ct).ConfigureAwait(false);
        var vencidas = placas.Distinct(StringComparer.Ordinal).Where(p => !previas.TryGetValue(p, out var c) || ahora - c.ConsultadoEn >= Vigencia).ToList();
        var vigentes = placas.Distinct(StringComparer.Ordinal).Count() - vencidas.Count;
        var lote = vencidas.Take(PlacasPorSolicitud).ToList();
        var consultadas = 0;
        var errores = 0;

        // El presupuesto se toma en orden y con el contexto de datos (que no admite uso en paralelo); a la fuente se va después, de a pocas.
        var autorizadas = new List<string>();
        foreach (var placa in lote)
        {
            if (await ReservarAsync(empresa, dia, ct).ConfigureAwait(false))
                autorizadas.Add(placa);
        }

        var sinPresupuesto = lote.Count - autorizadas.Count;
        using var paralelo = new SemaphoreSlim(Math.Clamp(configuracion.GetValue(ClaveConcurrencia, ConcurrenciaPorDefecto), 1, 8));
        var tareas = autorizadas.Select(async placa =>
        {
            await paralelo.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var m = await fuente.ConsultarAsync(placa, ct).ConfigureAwait(false);
                if (m.Error)
                    Interlocked.Increment(ref errores);
                else
                    Interlocked.Increment(ref consultadas);
                return (placa, m);
            }
            finally
            {
                paralelo.Release();
            }
        }).ToList();
        var respuestas = await Task.WhenAll(tareas).ConfigureAwait(false);
        foreach (var (placa, m) in respuestas.Where(r => !r.m.Error))
        {
            var fila = await db.ConsultasExternas.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.TenantId == empresa && x.Placa == placa, ct).ConfigureAwait(false);
            if (fila is null)
                db.ConsultasExternas.Add(fila = new ConsultaExterna { TenantId = empresa, Placa = placa });
            fila.Pendientes = m.Pendientes;
            fila.Valor = m.Valor;
            fila.Coactivo = m.Coactivo;
            fila.ConsultadoEn = ahora;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new Resultado(consultadas, vigentes, sinPresupuesto, errores, Math.Max(vencidas.Count - lote.Count, 0));
    }

    /// <summary>Toma una consulta del presupuesto del día de forma atómica; false si ya se gastó todo.</summary>
    private async Task<bool> ReservarAsync(Guid empresa, DateOnly dia, CancellationToken ct, int unidades = 1)
    {
        var tope = TopeDiario;
        if (unidades > tope)
            return false;
        var tomadas = await db.Database.ExecuteSqlAsync(
            $"INSERT INTO flotas.consumo_externo (tenant_id, dia, consultas) VALUES ({empresa}, {dia}, {unidades}) ON CONFLICT (tenant_id, dia) DO UPDATE SET consultas = flotas.consumo_externo.consultas + {unidades} WHERE flotas.consumo_externo.consultas + {unidades} <= {tope}", ct).ConfigureAwait(false);
        return tomadas > 0 && tope > 0;
    }

    public async Task<Dictionary<string, ConsultaImpuestoExterna>> LeerImpuestoAsync(Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct) =>
        await db.ConsultasImpuestoExternas.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == empresa && placas.Contains(x.Placa)).ToDictionaryAsync(x => x.Placa, StringComparer.Ordinal, ct).ConfigureAwait(false);

    public sealed record ResultadoImpuesto(int Consultadas, int Vigentes, int SinCobertura, int NoAplica, int SinDatos, int SinPresupuesto, int Errores, int Restantes);

    /// <summary>
    /// Impuesto de hasta <see cref="PlacasImpuestoPorSolicitud"/> placas: lee el RUNT (propietario, organismo, modelo), deriva el departamento del organismo,
    /// y pregunta el impuesto a core-consultas. Cada placa toma 2 consultas del presupuesto del día (RUNT e impuesto). El documento y el nombre del
    /// propietario solo viven en memoria; se guarda únicamente la situación y el total.
    /// </summary>
    public async Task<ResultadoImpuesto> ActualizarImpuestoAsync(Guid empresa, IReadOnlyCollection<string> placas, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var dia = DateOnly.FromDateTime(ZonaBogota.Local(ahora));
        var previas = await LeerImpuestoAsync(empresa, placas, ct).ConfigureAwait(false);
        var distintas = placas.Distinct(StringComparer.Ordinal).ToList();
        var vencidas = distintas.Where(p =>
        {
            if (!previas.TryGetValue(p, out var c))
                return true;
            var anioPagado = c.Situacion is "AL_DIA" or "NO_APLICA" ? c.ConsultadoEn.Year : (int?)null;
            if (!Verificacion.PoliticaFrecuenciaConsultas.DebeConsultarImpuesto(anioPagado, dia))
                return false;
            return ahora - c.ConsultadoEn >= Vigencia;
        }).ToList();
        var lote = vencidas.Take(PlacasImpuestoPorSolicitud).ToList();
        var catalogo = (await db.Organismos.AsNoTracking().ToListAsync(ct).ConfigureAwait(false)).ToLookup(o => o.NombreNorm, StringComparer.Ordinal);
        var soportados = lote.Count > 0 ? await impuesto.DepartamentosSoportadosAsync(ct).ConfigureAwait(false) : null;

        var autorizadas = new List<string>();
        foreach (var placa in lote)
        {
            if (await ReservarAsync(empresa, dia, ct, 2).ConfigureAwait(false))
                autorizadas.Add(placa);
        }

        int errores = 0, sinCobertura = 0, noAplica = 0, sinDatos = 0, consultadas = 0;
        using var paralelo = new SemaphoreSlim(Math.Clamp(configuracion.GetValue(ClaveConcurrencia, ConcurrenciaPorDefecto), 1, 8));
        var tareas = autorizadas.Select(async placa =>
        {
            await paralelo.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var d = await runt.ConsultarAsync(placa, ct).ConfigureAwait(false);
                if (d is null)
                {
                    Interlocked.Increment(ref errores);
                    return (placa, (ImpuestoExterno?)null);
                }

                if (NombreOrganismo.EsServicioPublico(d.Servicio))
                {
                    Interlocked.Increment(ref noAplica);
                    return (placa, new ImpuestoExterno(false, "NO_APLICA"));
                }

                var organismo = NombreOrganismo.Derivar(catalogo, d.OrganismoNombre);
                if (soportados is null)
                {
                    Interlocked.Increment(ref errores);
                    return (placa, (ImpuestoExterno?)null);
                }

                if (organismo is null || !soportados.Contains(organismo.DepartamentoCodigo))
                {
                    Interlocked.Increment(ref sinCobertura);
                    return (placa, new ImpuestoExterno(false, "SIN_COBERTURA"));
                }

                if (d.DocumentoNumero is null || d.DocumentoTipo is null || d.PropietarioNombre is null || d.Modelo is not { } modelo || string.IsNullOrWhiteSpace(organismo.Municipio))
                {
                    Interlocked.Increment(ref sinDatos);
                    return (placa, new ImpuestoExterno(false, "SIN_INFORMACION"));
                }

                var r = await impuesto.ConsultarAsync(new SolicitudImpuesto(placa, organismo.DepartamentoCodigo, organismo.DepartamentoNombre, organismo.Municipio!, d.OrganismoNombre ?? string.Empty, modelo, d), ct).ConfigureAwait(false);
                Interlocked.Increment(ref r.Error ? ref errores : ref consultadas);
                return (placa, r);
            }
            finally
            {
                paralelo.Release();
            }
        }).ToList();
        var respuestas = await Task.WhenAll(tareas).ConfigureAwait(false);
        foreach (var (placa, r) in respuestas.Where(x => x.Item2 is { Error: false }))
        {
            var fila = await db.ConsultasImpuestoExternas.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.TenantId == empresa && x.Placa == placa, ct).ConfigureAwait(false);
            if (fila is null)
                db.ConsultasImpuestoExternas.Add(fila = new ConsultaImpuestoExterna { TenantId = empresa, Placa = placa });
            fila.Situacion = r!.Situacion;
            fila.ConDeuda = r.ConDeuda;
            fila.Total = r.Total;
            fila.ConsultadoEn = ahora;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new ResultadoImpuesto(consultadas, distintas.Count - vencidas.Count, sinCobertura, noAplica, sinDatos, lote.Count - autorizadas.Count, errores, Math.Max(vencidas.Count - lote.Count, 0));
    }

    public async Task<int> ConsumoDeHoyAsync(Guid empresa, CancellationToken ct)
    {
        var dia = DateOnly.FromDateTime(ZonaBogota.Local(reloj.GetUtcNow()));
        return await db.ConsumosExternos.IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == empresa && x.Dia == dia).Select(x => x.Consultas).SingleOrDefaultAsync(ct).ConfigureAwait(false);
    }
}

internal static class SoloFlotasEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/solo-flotas", LeerAsync).RequirePermiso(Permisos.FlotaVer).WithName("LeerSoloFlotas");
        api.MapPut("/solo-flotas", GuardarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("GuardarSoloFlotas");
        api.MapPost("/flota/consultar-impuesto-externo", ActualizarImpuestoAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("ConsultarImpuestoExternoSoloFlotas");
        api.MapPost("/flota/consultar-externas", ActualizarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("ConsultarExternasSoloFlotas");
    }

    public sealed record GuardarRequest(bool? Habilitada);

    private static async Task<IResult> LeerAsync(ServicioSoloFlotas servicio, FlotasDb db, UsuarioActual usuario, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var fila = await db.SoloFlotasEmpresas.AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            disponible = servicio.Habilitado,
            habilitada = fila?.Habilitada ?? false,
            impuestoDisponible = servicio.ImpuestoDisponible,
            topeDiario = servicio.TopeDiario,
            consumoHoy = await servicio.ConsumoDeHoyAsync(empresa, ct).ConfigureAwait(false),
            vigenciaHoras = (int)servicio.Vigencia.TotalHours,
        });
    }

    private static async Task<IResult> GuardarAsync(GuardarRequest? cuerpo, ServicioSoloFlotas servicio, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var habilitada = cuerpo?.Habilitada ?? false;
        if (habilitada && !servicio.Habilitado)
            throw new ReglaException("NO_DISPONIBLE", "Solo Flotas no está disponible en este ambiente.");
        var ahora = reloj.GetUtcNow();
        var fila = await db.SoloFlotasEmpresas.SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (fila is null)
            db.SoloFlotasEmpresas.Add(fila = new SoloFlotasEmpresa { TenantId = empresa });
        fila.Habilitada = habilitada;
        fila.ActualizadoEn = ahora;
        Auditoria.Registrar(db, empresa, usuario.UsuarioPropio(), "solo_flotas.guardado", new { habilitada }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { habilitada });
    }

    private static async Task<IResult> ActualizarImpuestoAsync(ServicioSoloFlotas servicio, FlotasDb db, UsuarioActual usuario, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        if (!await servicio.EmpresaActivaAsync(empresa, ct).ConfigureAwait(false) || !servicio.ImpuestoDisponible)
            throw new ReglaException("NO_DISPONIBLE", "La consulta de impuesto de Solo Flotas no está activa para tu compañía.");
        var placas = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa).Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(await servicio.ActualizarImpuestoAsync(empresa, placas, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> ActualizarAsync(ServicioSoloFlotas servicio, FlotasDb db, UsuarioActual usuario, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        if (!await servicio.EmpresaActivaAsync(empresa, ct).ConfigureAwait(false))
            throw new ReglaException("NO_DISPONIBLE", "Solo Flotas no está activo para tu compañía.");
        var placas = await db.Vehiculos.AsNoTracking().OrderBy(v => v.Placa).Select(v => v.Placa).ToListAsync(ct).ConfigureAwait(false);
        var r = await servicio.ActualizarAsync(empresa, placas, ct).ConfigureAwait(false);
        return Results.Ok(r);
    }
}

internal static class RegistroSoloFlotas
{
    public static IServiceCollection AddSoloFlotas(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var direccion = configuration[FuenteRuntIntempoClave.Direccion]?.Trim();
        if (!string.IsNullOrEmpty(direccion) && Uri.TryCreate(direccion, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            services.AddFlitGrpcClient<ConsultasService.ConsultasServiceClient>(configuration, uri, "platform.consultas", o => o.Deadline = TimeSpan.FromSeconds(60));
            services.AddFlitGrpcClient<ConsultasAdminService.ConsultasAdminServiceClient>(configuration, uri, "platform.consultas.admin", o => o.Deadline = TimeSpan.FromSeconds(10));
            services.TryAddScoped<IFuenteMultas, FuenteMultasConsultas>();
            services.TryAddScoped<IFuenteDatosRunt, FuenteDatosRuntIntempo>();
            services.TryAddScoped<IFuenteImpuestoExterno, FuenteImpuestoConsultas>();
        }
        else
        {
            services.TryAddSingleton<IFuenteMultas, SinMultas>();
            services.TryAddSingleton<IFuenteDatosRunt, SinDatosRunt>();
            services.TryAddSingleton<IFuenteImpuestoExterno, SinImpuestoExterno>();
        }

        services.AddMemoryCache();
        services.AddScoped<ServicioSoloFlotas>();
        return services;
    }
}

internal static class FuenteRuntIntempoClave
{
    public const string Direccion = "Flotas:Consultas:Address";
}
