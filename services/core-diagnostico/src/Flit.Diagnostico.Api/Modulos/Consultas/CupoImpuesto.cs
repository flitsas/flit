using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>Cupo del impuesto en lote: cuántas placas pueden ir juntas y cuántas de un mismo departamento.</summary>
internal sealed class OpcionesCupoImpuesto
{
    public const string Seccion = "Diagnostico:Consultas:CupoImpuesto";

    /// <summary>Placas de impuesto de lote en el scraper a la vez.</summary>
    public int Cupo { get; set; } = SeleccionCupoDepartamento.CupoPorDefecto;

    /// <summary>Placas de un mismo departamento en el scraper a la vez.</summary>
    public int MaxPorDepartamento { get; set; } = SeleccionCupoDepartamento.MaximoPorDepartamentoPorDefecto;
}

/// <summary>Una celda de impuesto de lote que espera turno, la más antigua de su departamento.</summary>
internal sealed record CandidataCupoImpuesto(Guid Id, Guid TenantId, string Departamento);

/// <summary>
/// Cupo del impuesto de lote hacia el scraper (no el Express). Una celda en vuelo es <c>EN_CURSO</c> con trabajo publicado.
/// El candado es de transacción: dos réplicas no admiten la misma ráfaga. El broker solo recibe las admitidas, así la marca
/// de agua FIFO del reconciliador sigue valiendo para lo que de verdad está en la cola.
/// </summary>
internal sealed partial class CupoImpuesto(
    DiagnosticoDb db, IOptions<OpcionesCupoImpuesto> opciones, IServiceScopeFactory scopes, TimeProvider reloj, ILogger<CupoImpuesto> log)
{
    private static readonly string Impuesto = CodigosDeEnum.Codigo(Fuente.ImpuestoDepartamental);
    private static readonly string EnCurso = CodigosDeEnum.Codigo(EstadoCelda.EnCurso);
    private static readonly string Pendiente = CodigosDeEnum.Codigo(EstadoCelda.Pendiente);

    /// <summary>Verdadero si <paramref name="departamento"/> todavía cabe en el cupo. Exige la transacción de quien publica.</summary>
    public async Task<bool> CabeAsync(string? departamento, Guid exceptoCelda, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(departamento))
            return true;
        if (db.Database.CurrentTransaction is not null)
            await TomarCandadoAsync(db, ct).ConfigureAwait(false);
        var (delDepto, total) = await ContarAsync(db, departamento, exceptoCelda, ct).ConfigureAwait(false);
        var tope = Tope();
        return delDepto < tope.MaxPorDepartamento && total < tope.Cupo;
    }

    /// <summary>
    /// Publica, en la transacción y la empresa ya fijadas, las celdas de esta compañía que caben. Quien llama guarda.
    /// </summary>
    public async Task<int> AdmitirEnEmpresaAsync(PublicadorCeldas publicador, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(publicador);
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Admitir el cupo del impuesto va en la transacción de quien cierra la celda.");
        if (db.EmpresaActual is not { } empresa)
            return 0;

        await TomarCandadoAsync(db, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var enVuelo = await EnVueloAsync(db, ct).ConfigureAwait(false);
        var candidatas = await CandidatasAsync(db, empresa, reloj.GetUtcNow(), ct).ConfigureAwait(false);
        return await PublicarElegidasAsync(publicador, Elegir(candidatas, enVuelo), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Rellena el cupo entre todas las compañías. Cada celda va en su empresa y su transacción. Lo usa el reconciliador
    /// cuando el cierre que liberó el hueco ya está confirmado.
    /// </summary>
    public async Task<int> AdmitirPendientesAsync(CancellationToken ct)
    {
        List<CandidataCupoImpuesto> candidatas;
        Dictionary<string, int> enVuelo;
        await using (var lectura = scopes.CreateAsyncScope())
        {
            var consulta = lectura.ServiceProvider.GetRequiredService<DiagnosticoDb>();
            enVuelo = await EnVueloAsync(consulta, ct).ConfigureAwait(false);
            candidatas = await CandidatasAsync(consulta, empresa: null, reloj.GetUtcNow(), ct).ConfigureAwait(false);
        }

        var elegidas = Elegir(candidatas, enVuelo);
        var admitidas = 0;
        foreach (var elegida in elegidas)
            admitidas += await AdmitirUnaAsync(elegida, ct).ConfigureAwait(false);
        if (admitidas > 0)
            Admitidas(log, admitidas);
        return admitidas;
    }

    private (int Cupo, int MaxPorDepartamento) Tope()
    {
        var o = opciones.Value;
        return (Math.Max(1, o.Cupo), Math.Max(1, o.MaxPorDepartamento));
    }

    private IReadOnlyList<CandidataCupoImpuesto> Elegir(IReadOnlyList<CandidataCupoImpuesto> candidatas, IReadOnlyDictionary<string, int> enVuelo)
    {
        var tope = Tope();
        return SeleccionCupoDepartamento.Elegir(candidatas, c => c.Departamento, enVuelo, tope.Cupo, tope.MaxPorDepartamento);
    }

    private async Task<int> PublicarElegidasAsync(PublicadorCeldas publicador, IReadOnlyList<CandidataCupoImpuesto> elegidas, CancellationToken ct)
    {
        var admitidas = 0;
        foreach (var elegida in elegidas)
        {
            var celda = await db.Set<CeldaConsulta>().SingleOrDefaultAsync(
                c => c.Id == elegida.Id && c.Estado == EstadoCelda.Pendiente && c.TrabajoId == null, ct).ConfigureAwait(false);
            if (celda is null)
                continue;
            if (await publicador.PublicarAsync(celda, ct).ConfigureAwait(false) > 0)
                admitidas++;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return admitidas;
    }

    private async Task<int> AdmitirUnaAsync(CandidataCupoImpuesto elegida, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<EmpresaDelTrabajo>().Fijar(elegida.TenantId);
        var propia = scope.ServiceProvider.GetRequiredService<DiagnosticoDb>();
        var publicador = scope.ServiceProvider.GetRequiredService<PublicadorCeldas>();
        return await propia.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            propia.ChangeTracker.Clear();
            await using var tx = await propia.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var celda = await propia.Set<CeldaConsulta>().SingleOrDefaultAsync(
                c => c.Id == elegida.Id && c.Estado == EstadoCelda.Pendiente && c.TrabajoId == null, ct).ConfigureAwait(false);
            if (celda is null)
                return 0;
            var publicadas = await publicador.PublicarAsync(celda, ct).ConfigureAwait(false);
            await propia.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return publicadas > 0 ? 1 : 0;
        }).ConfigureAwait(false);
    }

    private static Task<int> TomarCandadoAsync(DiagnosticoDb db, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("El candado del cupo de impuesto va en una transacción (se suelta con ella).");
        return db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('diagnostico:cupo-impuesto', 0))", ct);
    }

    private static async Task<(int DelDepartamento, int Total)> ContarAsync(DiagnosticoDb db, string departamento, Guid exceptoCelda, CancellationToken ct)
    {
        var fila = await db.Database.SqlQuery<Conteo>($"""
            SELECT
                count(*) FILTER (WHERE v.departamento_codigo = {departamento} AND c.id <> {exceptoCelda})::int AS del_departamento,
                count(*)::int AS total
            FROM diagnostico.consultas c
            JOIN diagnostico.diagnosticos d ON d.tenant_id = c.tenant_id AND d.id = c.diagnostico_id
            JOIN diagnostico.vehiculos v ON v.tenant_id = c.tenant_id AND v.id = c.vehiculo_id
            WHERE c.fuente = {Impuesto}
              AND c.estado = {EnCurso}
              AND c.trabajo_id IS NOT NULL
              AND d.es_express = false
            """).SingleAsync(ct).ConfigureAwait(false);
        return (fila.DelDepartamento, fila.Total);
    }

    private static async Task<Dictionary<string, int>> EnVueloAsync(DiagnosticoDb db, CancellationToken ct)
    {
        var filas = await db.Database.SqlQuery<CuentaDepartamento>($"""
            SELECT v.departamento_codigo AS departamento, count(*)::int AS cantidad
            FROM diagnostico.consultas c
            JOIN diagnostico.diagnosticos d ON d.tenant_id = c.tenant_id AND d.id = c.diagnostico_id
            JOIN diagnostico.vehiculos v ON v.tenant_id = c.tenant_id AND v.id = c.vehiculo_id
            WHERE c.fuente = {Impuesto}
              AND c.estado = {EnCurso}
              AND c.trabajo_id IS NOT NULL
              AND d.es_express = false
              AND v.departamento_codigo IS NOT NULL
              AND btrim(v.departamento_codigo) <> ''
            GROUP BY v.departamento_codigo
            """).ToListAsync(ct).ConfigureAwait(false);
        return filas.ToDictionary(f => f.Departamento, f => f.Cantidad, StringComparer.Ordinal);
    }

    private async Task<List<CandidataCupoImpuesto>> CandidatasAsync(DiagnosticoDb consulta, Guid? empresa, DateTimeOffset ahora, CancellationToken ct)
    {
        var tope = Tope();
        var filtrarEmpresa = empresa is not null;
        var tenant = empresa ?? Guid.Empty;
        var filas = await consulta.Database.SqlQuery<FilaCandidata>($"""
            SELECT id, tenant_id, departamento, disponible_desde
            FROM (
                SELECT c.id, c.tenant_id, v.departamento_codigo AS departamento, c.disponible_desde,
                       row_number() OVER (PARTITION BY v.departamento_codigo ORDER BY c.disponible_desde, c.id) AS n
                FROM diagnostico.consultas c
                JOIN diagnostico.diagnosticos d ON d.tenant_id = c.tenant_id AND d.id = c.diagnostico_id
                JOIN diagnostico.vehiculos v ON v.tenant_id = c.tenant_id AND v.id = c.vehiculo_id
                WHERE c.fuente = {Impuesto}
                  AND c.estado = {Pendiente}
                  AND c.trabajo_id IS NULL
                  AND c.disponible_desde <= {ahora}
                  AND d.es_express = false
                  AND v.departamento_codigo IS NOT NULL
                  AND btrim(v.departamento_codigo) <> ''
                  AND ({filtrarEmpresa} = false OR c.tenant_id = {tenant})
            ) t
            WHERE n <= {tope.MaxPorDepartamento}
            ORDER BY disponible_desde, id
            """).ToListAsync(ct).ConfigureAwait(false);
        return filas.Select(f => new CandidataCupoImpuesto(f.Id, f.TenantId, f.Departamento)).ToList();
    }

    private sealed record Conteo(int DelDepartamento, int Total);

    private sealed record CuentaDepartamento(string Departamento, int Cantidad);

    private sealed record FilaCandidata(Guid Id, Guid TenantId, string Departamento, DateTimeOffset DisponibleDesde);

    [LoggerMessage(EventId = 137288, Level = LogLevel.Information, Message = "Cupo de impuesto: se admitieron {Admitidas} placas que esperaban departamento libre")]
    private static partial void Admitidas(ILogger logger, int admitidas);
}
