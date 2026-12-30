using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <param name="Empresa">Vacío solo para el SuperAdmin: todas.</param>
/// <param name="Buscar">Radicado de la carta, número de comparendo o placa.</param>
/// <param name="Vencidas">Pasó el plazo y queda al menos un comparendo sin respuesta de fondo.</param>
/// <param name="PorConfirmar">Llegó un correo del organismo con una respuesta sin registrar, o que FLIT no reconoció y falta leer.</param>
public sealed record FiltrosCartas(Guid? Empresa, string? Buscar, IReadOnlyList<string>? Estado, Guid? Organismo, string? Propietario, DateOnly? Desde, DateOnly? Hasta, bool? Vencidas, bool? PorConfirmar = null);

/// <summary>DP 2.0: la lista de cartas, su ficha y las cuentas de Inicio. Solo lee.</summary>
public sealed class LecturaCartas(ComparendosDb db, CanalesDp canales, ITextosDp textos, AnulacionRadicacion anulacion, Reloj reloj)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Cuenta(Guid CartaId, int Total, int Respondidos, int Favorables, int Desfavorables, int SinFondo, int SinValor);

    public async Task<Pagina<CartaFilaDto>> ListarAsync(FiltrosCartas f, int? pagina, int? tamano, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        var (p, t) = Paginacion.Normalizar(pagina, tamano);
        var q = Filtrar(f);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var cartas = await q.OrderByDescending(c => c.CreadoEn).ThenByDescending(c => c.Id).Skip((p - 1) * t).Take(t).ToListAsync(ct).ConfigureAwait(false);
        return new Pagina<CartaFilaDto>(await FilasAsync(cartas, ct).ConfigureAwait(false), total, p, t);
    }

    public async Task<ResumenCartasDto> ResumenAsync(Guid? tenant, CancellationToken ct)
    {
        var q = db.CartasDp.AsNoTracking().Where(c => tenant == null || c.TenantId == tenant);
        var porEstado = await q.GroupBy(c => c.Estado).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct).ConfigureAwait(false);
        var vencidas = await Vencidas(q).CountAsync(ct).ConfigureAwait(false);
        var porInsistir = await PorInsistir(q).CountAsync(ct).ConfigureAwait(false);
        var porRevisar = await PorRevisar(q).CountAsync(ct).ConfigureAwait(false);
        return new ResumenCartasDto(
            porEstado.GetValueOrDefault(EstadoCartaDp.PorRadicar), porEstado.GetValueOrDefault(EstadoCartaDp.EnvioFallido), vencidas, porInsistir,
            porEstado.GetValueOrDefault(EstadoCartaDp.EnPreparacion) + porEstado.GetValueOrDefault(EstadoCartaDp.Enviando), porRevisar);
    }

    public async Task<CartaDetalleDto> DetalleAsync(CartaDp carta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(carta);
        var fila = (await FilasAsync([carta], ct).ConfigureAwait(false))[0];
        var renglones = await (from d in db.DerechosPeticion.AsNoTracking()
                               join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                               where d.TenantId == carta.TenantId && d.CartaId == carta.Id
                               orderby d.Orden
                               select new { D = d, C = c }).ToListAsync(ct).ConfigureAwait(false);
        var insistencias = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.TenantId == carta.TenantId && i.CartaId == carta.Id).OrderBy(i => i.Numero).ToListAsync(ct).ConfigureAwait(false);
        var idsInsistencias = insistencias.Select(i => i.Id).ToList();
        var items = await (from i in db.CartaDpInsistenciaItems.AsNoTracking()
                           join d in db.DerechosPeticion.AsNoTracking() on i.DerechoPeticionId equals d.Id
                           where idsInsistencias.Contains(i.InsistenciaId)
                           select new { i.InsistenciaId, d.ComparendoId, d.Orden }).ToListAsync(ct).ConfigureAwait(false);
        var correos = await db.Comunicaciones.AsNoTracking().Where(m => m.TenantId == carta.TenantId && (m.CartaId == carta.Id || (m.CartaInsistenciaId != null && idsInsistencias.Contains(m.CartaInsistenciaId.Value))))
            .OrderBy(m => m.CreadoEn).ToListAsync(ct).ConfigureAwait(false);
        var representante = carta.RepresentanteLegalId is { } rl
            ? await db.RepresentantesLegales.AsNoTracking().Where(r => r.Id == rl && r.TenantId == carta.TenantId).Select(r => r.Nombres).FirstOrDefaultAsync(ct).ConfigureAwait(false) : null;
        var texto = carta.TextoVersionId is { } tv
            ? await db.TextosDpVersion.AsNoTracking().Where(v => v.Id == tv && (v.TenantId == null || v.TenantId == carta.TenantId)).Select(v => new { v.TenantId, v.NumeroVersion, v.Contenido }).FirstOrDefaultAsync(ct).ConfigureAwait(false) : null;
        var letras = renglones.SelectMany(x => x.D.Argumentos).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var tipologia = carta.TipologiaId is { } tid ? await db.Tipologias.AsNoTracking().Where(x => x.Id == tid).Select(x => x.Nombre).FirstOrDefaultAsync(ct).ConfigureAwait(false) : null;
        var canal = (await canales.DeAsync([carta.OrganismoTransitoId], ct).ConfigureAwait(false)).GetValueOrDefault(carta.OrganismoTransitoId);
        // Solo se puede anular la última radicación: lo que vino después se apoya en ella. Se pregunta una vez, no por cada insistencia.
        var ultima = insistencias.LastOrDefault(i => i.Estado != EstadoCartaDp.Descartada);
        IReadOnlyList<DerechoPeticion> De(CartaDpInsistencia i) => [.. renglones.Where(x => items.Exists(y => y.InsistenciaId == i.Id && y.ComparendoId == x.D.ComparendoId)).Select(x => x.D)];
        var impide = ultima is null ? await anulacion.ImpedimentoAsync(carta, [.. renglones.Select(x => x.D)], ct).ConfigureAwait(false)
            : await anulacion.ImpedimentoAsync(ultima, De(ultima), ct).ConfigureAwait(false);
        var anulable = impide is null;
        // Solo una puede estar por radicar.
        var porRadicar = insistencias.Find(i => i.Estado == EstadoCartaDp.PorRadicar);
        var cierta = porRadicar is null
            || EstadosInsistencia.SigueCierta(porRadicar, De(porRadicar), await EstadosInsistencia.EnEstudioAsync(db, carta.TenantId, carta.Id, De(porRadicar), ct).ConfigureAwait(false));
        // Con el envío fallido también hay una sola. Reintentarla no sirve si ya no queda por quién insistir.
        var fallida = insistencias.Find(EstadosCarta.ReintentoPuedeServir);
        var reintentable = fallida is not null && (await (from i in db.CartaDpInsistenciaItems.AsNoTracking()
                                                          join d in db.DerechosPeticion.AsNoTracking() on i.DerechoPeticionId equals d.Id
                                                          join c in db.Comparendos.AsNoTracking() on d.ComparendoId equals c.Id
                                                          where i.InsistenciaId == fallida.Id && d.TenantId == carta.TenantId
                                                          select new { d, c, i }).ToListAsync(ct).ConfigureAwait(false)).Exists(r => new RenglonInsistencia(r.d, r.c, r.i, carta.FechaRadicacion).Va);
        return new CartaDetalleDto(
            fila, canal?.EnlacePortal, canal?.Instrucciones, carta.CorreosDestino, carta.CorreosCopia, representante,
            texto is null ? null : $"{(texto.TenantId is null ? "FLIT" : "Propia")} · versión {texto.NumeroVersion}", tipologia, carta.RadicadoOrganismo, carta.DocumentoArchivoId, carta.SoporteRadicacionArchivoId,
            carta.MotivoFallo, EstadosCarta.Reintentable(carta), ultima is null && anulable,
            await ArgumentosAsync(carta.TenantId, letras, texto?.Contenido, ct).ConfigureAwait(false),
            JsonSerializer.Deserialize<List<AnexoDto>>(carta.Anexos, Json) ?? [],
            [.. renglones.Select(x => Renglon(x.D, x.C, carta))],
            [.. insistencias.Select(i => new InsistenciaDto(
                i.Id, i.Numero, i.Radicado, i.Canal.ToString(), i.Estado.ToString(), i.Total, i.CreadoEn, i.FechaRadicacion, i.FechaLimiteRespuestaOt, i.RadicadoOrganismo, i.DocumentoArchivoId,
                i.SoporteRadicacionArchivoId, i.MotivoFallo, i == fallida && reintentable,
                i == ultima && anulable, i != porRadicar || cierta, i.EnvioAutomatico,
                [.. items.Where(x => x.InsistenciaId == i.Id).OrderBy(x => x.Orden).Select(x => x.ComparendoId)]))],
            [.. correos.Select(m => new CorreoEnviadoDto(m.Id, m.Asunto, ServicioCorreo.Para(m.Destinatarios), m.Estado.ToString(), m.EnviadoEn, m.MotivoFallo))]);
    }

    internal static RenglonCartaDto Renglon(DerechoPeticion d, Comparendo c, CartaDp carta) => new(
        d.Id, d.ComparendoId, d.Orden, c.Numero, c.Placa, c.FechaImposicion, c.CodigoInfraccion, d.ValorAlRadicar, d.Argumentos, d.Estado.ToString(), d.RespuestaSentido?.ToString(),
        d.RespuestaFecha, d.RespuestaRadicadoOt, d.RespuestaArchivoId, RespuestaAutomaticaDp.EsAutomatica(d), EsperaRespuesta(d) ? SinPlazo(c, carta.FechaRadicacion)?.ToString() : null);

    /// <summary>De qué carta es el derecho de petición de un comparendo. Vacío = nació sin carta.</summary>
    public async Task<CartaDelComparendoDto?> DelComparendoAsync(DerechoPeticion dp, Comparendo c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dp);
        ArgumentNullException.ThrowIfNull(c);
        if (dp.CartaId is not { } id || await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(k => k.Id == id && k.TenantId == dp.TenantId, ct).ConfigureAwait(false) is not { } carta)
            return null;
        var contenido = carta.TextoVersionId is { } tv && dp.Argumentos.Count > 0
            ? await db.TextosDpVersion.AsNoTracking().Where(v => v.Id == tv && (v.TenantId == null || v.TenantId == dp.TenantId)).Select(v => v.Contenido).FirstOrDefaultAsync(ct).ConfigureAwait(false) : null;
        var insistencias = await db.CartaDpInsistencias.AsNoTracking()
            .CountAsync(i => i.CartaId == id && i.TenantId == dp.TenantId && i.Estado != EstadoCartaDp.Descartada && db.CartaDpInsistenciaItems.Any(x => x.InsistenciaId == i.Id && x.DerechoPeticionId == dp.Id), ct).ConfigureAwait(false);
        return new CartaDelComparendoDto(
            carta.Id, carta.Estado.ToString(), carta.Canal.ToString(), carta.Total, EstadosCarta.Reintentable(carta), EsperaRespuesta(dp) && SinPlazo(c, carta.FechaRadicacion) is null ? dp.FechaLimiteRespuestaOt : null,
            await ArgumentosAsync(dp.TenantId, [.. dp.Argumentos.Order(StringComparer.Ordinal)], contenido, ct).ConfigureAwait(false), insistencias);
    }

    /// <param name="contenido">El del texto con que salió la carta. Vacío mientras se arma: saldrá con el vigente.</param>
    private async Task<IReadOnlyList<ArgumentoUsadoDto>> ArgumentosAsync(Guid tenant, List<string> letras, string? contenido, CancellationToken ct)
    {
        if (letras.Count == 0)
            return [];
        var texto = contenido is not null ? ContenidoTextoJson.Leer(contenido) : (await textos.VigenteAsync(tenant, ct).ConfigureAwait(false))?.Contenido;
        return [.. letras.Select(l => new ArgumentoUsadoDto(l, texto?.Argumentos.FirstOrDefault(a => a.Letra.ToString() == l)?.Corto ?? l))];
    }

    /// <summary>La misma regla de <see cref="Pendientes"/>, para uno ya leído.</summary>
    internal static bool EsperaRespuesta(DerechoPeticion d) => d.Estado == EstadoDp.Enviado && d.RespuestaSentido is (null or SentidoRespuestaOt.SinFondo);

    /// <summary>Espera respuesta de fondo: enviado y sin sentido, o contestado sin resolver (<see cref="SentidoRespuestaOt.SinFondo"/>).</summary>
    private IQueryable<DerechoPeticion> Pendientes() =>
        db.DerechosPeticion.Where(d => d.Estado == EstadoDp.Enviado && (d.RespuestaSentido == null || d.RespuestaSentido == SentidoRespuestaOt.SinFondo));

    /// <summary>
    /// Por qué no hay plazo que vigilar ni se insiste por él, aunque el organismo no haya contestado. Vacío = sí hay. Es la regla de la ficha,
    /// la lista de cartas, la bandeja, el reporte y la insistencia; su respuesta siempre se puede registrar. Si el que dejó de aparecer vuelve,
    /// deja de ser cierto.
    /// </summary>
    /// <param name="recibida">La fecha de la carta, no la del comparendo: esa la mueve una insistencia.</param>
    internal static MotivoSinPlazo? SinPlazo(Comparendo c, DateOnly? recibida) => c switch
    {
        { Pagado: true } => MotivoSinPlazo.Pagado,
        { Activo: false, MotivoInactivacion: MotivoInactivacion.InactivadoOperador } => MotivoSinPlazo.Inactivado,
        { Activo: false, MotivoInactivacion: MotivoInactivacion.DesaparecidoFuente, InactivadoEn: { } salio } when ColombiaTime.DayOf(salio) < recibida => MotivoSinPlazo.DejoDeAparecer,
        _ => null,
    };

    /// <summary>
    /// Los que tienen un plazo que vigilar: esperan respuesta y no hay motivo para dejarlos (la misma regla de <see cref="SinPlazo"/>).
    /// </summary>
    internal static IQueryable<DerechoPeticion> ConPlazo(ComparendosDb db) =>
        from d in db.DerechosPeticion
        join c in db.Comparendos on d.ComparendoId equals c.Id
        join k in db.CartasDp on d.CartaId equals k.Id into suya
        from k in suya.DefaultIfEmpty()
        where d.Estado == EstadoDp.Enviado && (d.RespuestaSentido == null || d.RespuestaSentido == SentidoRespuestaOt.SinFondo) && !c.Pagado
            && (c.Activo || (c.MotivoInactivacion != MotivoInactivacion.InactivadoOperador
                && (c.MotivoInactivacion != MotivoInactivacion.DesaparecidoFuente || c.InactivadoEn == null || k.FechaRadicacion == null
                    || DateOnly.FromDateTime(c.InactivadoEn.Value.UtcDateTime.AddHours(-5)) >= k.FechaRadicacion)))
        select d;

    private IQueryable<CartaDp> Vencidas(IQueryable<CartaDp> q)
    {
        var hoy = reloj.Hoy;
        // El plazo se mira en cada comparendo: una insistencia lo mueve solo a los que incluyó.
        var conPlazo = ConPlazo(db);
        return q.Where(c => c.Estado == EstadoCartaDp.Enviada && conPlazo.Any(d => d.TenantId == c.TenantId && d.CartaId == c.Id && d.FechaLimiteRespuestaOt < hoy));
    }

    /// <summary>
    /// Vencida y sin otra insistencia en camino. Una respuesta sin fondo no adelanta la insistencia: el escrito afirma que el término
    /// ya venció, así que se espera al vencimiento.
    /// </summary>
    private IQueryable<CartaDp> PorInsistir(IQueryable<CartaDp> q) =>
        Vencidas(q).Where(c => !db.CartaDpInsistencias.Any(i => i.CartaId == c.Id && i.Estado != EstadoCartaDp.Enviada && i.Estado != EstadoCartaDp.Descartada));

    /// <summary>
    /// El buzón le asoció una respuesta que nadie ha registrado (<see cref="SiguientePasoServicio.SinRegistrar"/>), para un comparendo que
    /// todavía la espera o para la carta en general.
    /// </summary>
    private IQueryable<CartaDp> PorConfirmar(IQueryable<CartaDp> q) => ConCorreo(q, SiguientePasoServicio.SinRegistrar(db), Pendientes());

    /// <summary>
    /// El buzón le asoció un correo que FLIT no reconoció y nadie ha leído (<see cref="SiguientePasoServicio.PorLeer"/>). Solo mientras haya
    /// un comparendo por el que valga la pena leerlo: por los pagados ya no se insiste, y el aviso no se quitaría nunca.
    /// </summary>
    private IQueryable<CartaDp> PorLeer(IQueryable<CartaDp> q) => ConCorreo(q, SiguientePasoServicio.PorLeer(db), ConPlazo(db));

    /// <summary>Lo que cuenta y filtra la tarjeta «Respuesta por revisar»: por registrar o por leer.</summary>
    private IQueryable<CartaDp> PorRevisar(IQueryable<CartaDp> q)
    {
        // Desde las ya filtradas: con las de todas las empresas, cada una pagaría lo que tardan las demás.
        var (porConfirmar, porLeer) = (PorConfirmar(q), PorLeer(q));
        return q.Where(c => porConfirmar.Any(x => x.Id == c.Id) || porLeer.Any(x => x.Id == c.Id));
    }

    private static IQueryable<CartaDp> ConCorreo(IQueryable<CartaDp> q, IQueryable<CorreoEntrante> correos, IQueryable<DerechoPeticion> esperan) => q.Where(c => c.Estado == EstadoCartaDp.Enviada
        && correos.Any(m => m.CartaId == c.Id && m.TenantId == c.TenantId && esperan.Any(d => d.TenantId == c.TenantId && d.CartaId == c.Id && (m.DerechoPeticionId == null || m.DerechoPeticionId == d.Id))));

    /// <summary>Lo mismo para una sola: mientras sea cierto, no se insiste.</summary>
    internal Task<bool> PorConfirmarAsync(Guid tenantId, Guid cartaId, CancellationToken ct) => PorConfirmar(db.CartasDp.AsNoTracking().Where(c => c.Id == cartaId && c.TenantId == tenantId)).AnyAsync(ct);

    private IQueryable<CartaDp> Filtrar(FiltrosCartas f)
    {
        var q = db.CartasDp.AsNoTracking().Where(c => f.Empresa == null || c.TenantId == f.Empresa);
        if (f.Estado is { Count: > 0 })
        {
            var estados = f.Estado.Select(e => Enum.TryParse<EstadoCartaDp>(e, out var v) ? v : throw new ReglaException("ESTADO_INVALIDO", $"«{e}» no es un estado de carta.", StatusCodes.Status400BadRequest)).ToList();
            q = q.Where(c => estados.Contains(c.Estado));
        }

        if (f.Organismo is { } ot)
            q = q.Where(c => c.OrganismoTransitoId == ot);
        if (!string.IsNullOrWhiteSpace(f.Propietario))
            q = q.Where(c => c.PropietarioDocumento == f.Propietario.Trim());
        if (f.Desde is { } desde)
            q = q.Where(c => c.FechaRadicacion >= desde);
        if (f.Hasta is { } hasta)
            q = q.Where(c => c.FechaRadicacion <= hasta);
        if (f.Vencidas == true)
            q = Vencidas(q);
        if (f.PorConfirmar == true)
            q = PorRevisar(q);
        if (!string.IsNullOrWhiteSpace(f.Buscar))
        {
            var texto = $"%{f.Buscar.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            // Una sola búsqueda de comparendos para toda la lista, no una por carta.
            var porComparendo = from d in db.DerechosPeticion
                                join x in db.Comparendos on d.ComparendoId equals x.Id
                                where (f.Empresa == null || d.TenantId == f.Empresa) && d.CartaId != null
                                    && (EF.Functions.ILike(x.Numero, texto) || (x.Placa != null && EF.Functions.ILike(x.Placa, texto)))
                                select d.CartaId!.Value;
            q = q.Where(c => EF.Functions.ILike(c.Radicado, texto) || (c.RadicadoOrganismo != null && EF.Functions.ILike(c.RadicadoOrganismo, texto))
                || porComparendo.Contains(c.Id));
        }

        return q;
    }

    private async Task<IReadOnlyList<CartaFilaDto>> FilasAsync(IReadOnlyList<CartaDp> cartas, CancellationToken ct)
    {
        var ids = cartas.Select(c => c.Id).ToList();
        var tenants = cartas.Select(c => c.TenantId).Distinct().ToList();
        var ots = cartas.Select(c => c.OrganismoTransitoId).Distinct().ToList();
        var organismos = await db.OrganismosTransito.AsNoTracking().Where(o => ots.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Nombre, ct).ConfigureAwait(false);
        var empresas = await db.ConfiguracionesEmpresa.AsNoTracking().Where(e => tenants.Contains(e.TenantId)).ToDictionaryAsync(e => e.TenantId, e => e.EmpresaNombre, ct).ConfigureAwait(false);
        var cuentas = (await db.DerechosPeticion.AsNoTracking().Where(d => tenants.Contains(d.TenantId) && d.CartaId != null && ids.Contains(d.CartaId.Value))
                .GroupBy(d => d.CartaId!.Value)
                .Select(g => new Cuenta(g.Key, g.Count(), g.Count(d => d.RespuestaSentido != null), g.Count(d => d.RespuestaSentido == SentidoRespuestaOt.Favorable),
                    g.Count(d => d.RespuestaSentido == SentidoRespuestaOt.Desfavorable), g.Count(d => d.RespuestaSentido == SentidoRespuestaOt.SinFondo),
                    g.Count(d => d.ValorAlRadicar == null)))
                .ToListAsync(ct).ConfigureAwait(false)).ToDictionary(x => x.CartaId);
        // La misma regla de Vencidas(): la insistencia mueve el plazo de los comparendos que incluyó.
        var limites = await ConPlazo(db).Where(d => tenants.Contains(d.TenantId) && d.CartaId != null && ids.Contains(d.CartaId.Value))
            .GroupBy(d => d.CartaId!.Value).Select(g => new { g.Key, Limite = g.Min(d => d.FechaLimiteRespuestaOt) }).ToDictionaryAsync(x => x.Key, x => x.Limite, ct).ConfigureAwait(false);
        var insistencias = await db.CartaDpInsistencias.AsNoTracking().Where(i => ids.Contains(i.CartaId) && i.Estado != EstadoCartaDp.Descartada).GroupBy(i => i.CartaId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct).ConfigureAwait(false);
        var deEstas = db.CartasDp.AsNoTracking().Where(c => ids.Contains(c.Id));
        var vencidas = (await Vencidas(deEstas).Select(c => c.Id).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var porInsistir = (await PorInsistir(deEstas).Select(c => c.Id).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var porConfirmar = (await PorConfirmar(deEstas).Select(c => c.Id).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var porLeer = (await PorLeer(deEstas).Select(c => c.Id).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        return [.. cartas.Select(c =>
        {
            var n = cuentas.GetValueOrDefault(c.Id) ?? new Cuenta(c.Id, 0, 0, 0, 0, 0, 0);
            return new CartaFilaDto(
                c.Id, c.TenantId, empresas.GetValueOrDefault(c.TenantId), c.Radicado, c.PropietarioDocumento, c.PropietarioNombre, c.OrganismoTransitoId, organismos.GetValueOrDefault(c.OrganismoTransitoId) ?? string.Empty,
                c.Canal.ToString(), c.Estado.ToString(), c.Total, c.ValorTotal, n.SinValor, c.CreadoEn, c.FechaRadicacion, c.FechaLimiteRespuestaOt, limites.GetValueOrDefault(c.Id), vencidas.Contains(c.Id), n.Respondidos, n.Favorables, n.Desfavorables, n.SinFondo,
                insistencias.GetValueOrDefault(c.Id), porInsistir.Contains(c.Id), c.EnvioAutomatico, porConfirmar.Contains(c.Id), porLeer.Contains(c.Id));
        })];
    }
}
