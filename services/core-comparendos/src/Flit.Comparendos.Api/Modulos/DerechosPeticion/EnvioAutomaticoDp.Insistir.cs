using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>
/// DP 2.0: la insistencia automática. A los <see cref="EsperaInsistencia"/> días hábiles de vencido el plazo, el sistema insiste una sola vez
/// por carta; las siguientes las decide una persona.
/// </summary>
/// <remarks>
/// El escrito afirma que el organismo no contestó y advierte que se acudirá a la autoridad disciplinaria. Por eso solo sale si FLIT lo sabe:
/// las respuestas llegan al buzón que lee, hoy lo leyó completo y no hay ningún correo suyo por revisar. Si algo de eso falta, la carta va en
/// el resumen para que decida una persona.
/// </remarks>
public sealed partial class EnvioAutomaticoDp
{
    /// <summary>Días hábiles que se esperan desde que venció el plazo, por si la respuesta viene en camino.</summary>
    public const int EsperaInsistencia = 3;

    /// <summary>Un correo guardado hace más de este tiempo y todavía sin revisar puede ser la respuesta de cualquiera.</summary>
    public static readonly TimeSpan EsperaRevision = TimeSpan.FromMinutes(30);

    private async Task InsistirAsync(Corrida r, CancellationToken ct)
    {
        try
        {
            await InsistirEnVencidasAsync(r, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Las cartas nuevas y el resumen no dependen de esto.
            db.ChangeTracker.Clear();
            LogInsistencias(logger, r.Tenant, ex);
            r.InsistenciasDetenidas = true;
        }
    }

    private async Task InsistirEnVencidasAsync(Corrida r, CancellationToken ct)
    {
        var suyas = db.CartaDpInsistencias.AsNoTracking().Where(i => i.TenantId == r.Tenant && i.EnvioAutomatico);
        var limite = reloj.Ahora - EsperaReaccion;
        var colgadas = await suyas.Where(i => i.Estado == EstadoCartaDp.Enviando && (i.ActualizadoEn ?? i.CreadoEn) < limite)
            .Join(db.CartasDp, i => i.CartaId, c => c.Id, (i, c) => c.Radicado).ToListAsync(ct).ConfigureAwait(false);
        r.SinInsistir.AddRange(colgadas.Select(x => (x, $"La insistencia lleva más de {(int)EsperaReaccion.TotalHours} horas en «Enviando» sin confirmación: mira en el Centro de Mensajes si salió.")));

        var fallidas = await suyas.Where(i => i.Estado == EstadoCartaDp.EnvioFallido).OrderBy(i => i.ActualizadoEn ?? i.CreadoEn)
            .Join(db.CartasDp.AsNoTracking(), i => i.CartaId, c => c.Id, (i, c) => new { Insistencia = i, Carta = c, TuvoCorreo = db.Comunicaciones.Any(m => m.TenantId == r.Tenant && m.CartaInsistenciaId == i.Id) })
            .ToListAsync(ct).ConfigureAwait(false);
        // La que tuvo correo pudo llegarle a alguien, y la otra volvería a fallar: las decide una persona.
        r.SinInsistir.AddRange(fallidas.Where(x => x.TuvoCorreo || !EstadosCarta.ReintentoPuedeServir(x.Insistencia)).Select(x => (x.Carta.Radicado, $"La insistencia no salió. {x.Insistencia.MotivoFallo}.")));
        var porReintentar = fallidas.Where(x => !x.TuvoCorreo && EstadosCarta.ReintentoPuedeServir(x.Insistencia)).ToList();

        var corte = await CorteAsync(ct).ConfigureAwait(false);
        // Las de antes de DP 2.0 no guardaron lo que decían: ahí decide una persona. Con cualquier insistencia, aunque se haya descartado,
        // alguien ya se encargó. Y si ya no hay por quién insistir (los pagaron), tampoco se pide leer lo que llegó.
        var conPlazo = LecturaCartas.ConPlazo(db);
        var vencidas = await db.CartasDp.AsNoTracking()
            .Where(c => c.TenantId == r.Tenant && c.Estado == EstadoCartaDp.Enviada && c.DatosDocumento != null && c.FechaLimiteRespuestaOt <= corte
                && !db.CartaDpInsistencias.Any(i => i.CartaId == c.Id)
                && conPlazo.Any(d => d.TenantId == r.Tenant && d.CartaId == c.Id))
            .OrderBy(c => c.FechaLimiteRespuestaOt).ThenBy(c => c.CreadoEn).ToListAsync(ct).ConfigureAwait(false);
        if (porReintentar.Count + vencidas.Count == 0)
            return;

        var correcciones = await CorreccionesAsync([.. porReintentar.Select(x => x.Carta).Concat(vencidas).Select(c => c.OrganismoTransitoId).Distinct()], ct).ConfigureAwait(false);
        var canal = (await capacidades.DeAsync(r.Tenant, ct).ConfigureAwait(false)).CanalCorreo;
        var sinLeer = await BuzonSinLeerAsync(ct).ConfigureAwait(false);
        var ids = porReintentar.Select(x => x.Carta.Id).Concat(vencidas.Select(c => c.Id)).ToList();
        var porFlit = (await db.Comunicaciones.AsNoTracking()
            .Where(m => m.TenantId == r.Tenant && m.CartaId != null && ids.Contains(m.CartaId.Value) && m.Tipo == TipoComunicacion.DpOt
                && (m.Estado == EstadoComunicacion.Enviado || m.Estado == EstadoComunicacion.Entregado || m.Estado == EstadoComunicacion.Abierto)
                && (m.CanalCorreo == null || m.CanalCorreo == CanalCorreo.FlitSmtp))
            .Select(m => m.CartaId!.Value).Distinct().ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        async Task<string?> FrenoAsync(CartaDp carta) =>
            correcciones[carta.OrganismoTransitoId].Correccion is { } correccion ? $"El organismo no recibe insistencias automáticas: {correccion.Replace("arma la carta desde la bandeja", "insiste desde la ficha de la carta", StringComparison.Ordinal)}."
            : carta.Canal != CanalRadicacionDp.Correo || !porFlit.Contains(carta.Id)
                ? "La carta no salió por el correo de FLIT y la respuesta pudo llegar por otro lado: revisa si ya respondió y, si no, insiste desde la ficha de la carta."
            : !RemitenteDp.ContestaAFlit(DatosCongelados.Leer<PeticionarioCongelado>(carta.PeticionarioSnapshot).CorreoRespuesta, canal, configuration)
                ? "El organismo contesta a un correo de la empresa que FLIT no lee: revisa si ya respondió y, si no, insiste desde la ficha de la carta."
            : sinLeer ?? await preparadorInsistencia.PorLeerAsync(carta, ct).ConfigureAwait(false);

        void Dejar(IEnumerable<CartaDp> resto, string motivo) => r.SinInsistir.AddRange(resto.Select(c => (c.Radicado, $"Quedó para la siguiente corrida: {motivo}.")));

        var seguidas = 0;
        foreach (var (n, x) in porReintentar.Index())
        {
            var salio = await IntentarAsync(r, x.Carta, FrenoAsync, async () =>
            {
                await insistencias.ReintentarAsync(r.Tenant, x.Carta.Id, x.Insistencia.Id, _ => { }, Actor.Scheduler, ct, () => ExigirCupoAsync(r.Tenant, insistencia: true, ct, x.Insistencia.Id)).ConfigureAwait(false);
                return x.Insistencia.Id;
            }, ct).ConfigureAwait(false);
            if (r.SinMasInsistencias)
            {
                if (r.TopeAlcanzado)
                    Dejar(porReintentar.Skip(n).Select(y => y.Carta), TopeDeHoy);
                return;
            }

            seguidas = Seguidas(seguidas, salio);
            // Van demasiadas seguidas sin salir: casi seguro es un servicio caído, y las demás quedan para otro día.
            if (seguidas == MaxErroresConsecutivos)
            {
                // Pueden fallar por algo suyo: no detienen a las que nunca se han intentado.
                Dejar(porReintentar.Skip(n + 1).Select(y => y.Carta), VariasFallaron);
                break;
            }
        }

        seguidas = 0;
        foreach (var (n, carta) in vencidas.Index())
        {
            var salio = await IntentarAsync(r, carta, FrenoAsync, async () =>
            {
                var p = await preparadorInsistencia.ArmarAsync(r.Tenant, carta.Id, null, ct).ConfigureAwait(false);
                // Solo hay una insistencia automática: se espera a que venza el último de los que siguen pendientes.
                if (p.Renglones.Any(x => x.Dp.FechaLimiteRespuestaOt > corte))
                    return null;
                // HU #14610: solo con un representante que firma.
                if (p.Representante?.FirmaArchivoId is null)
                    throw new ReglaException("SIN_FIRMA_REPRESENTANTE", p.Representante is null ? "No hay un representante legal activo con permiso para firmar derechos de petición." : "El representante legal no tiene su firma cargada.");
                return await insistencias.CrearAutomaticaAsync(p, async () =>
                {
                    await ExigirCupoAsync(r.Tenant, insistencia: true, ct).ConfigureAwait(false);
                    // La lista se leyó al empezar: mientras tanto una persona pudo insistir por algunos, y hasta descartarla.
                    if (await db.CartaDpInsistencias.AnyAsync(i => i.TenantId == r.Tenant && i.CartaId == carta.Id, ct).ConfigureAwait(false))
                        throw ReglaException.Conflicto("INSISTENCIA_EN_CURSO", "Alguien ya insistió en esta carta.");
                }, ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
            if (r.SinMasInsistencias)
                return;
            seguidas = Seguidas(seguidas, salio);
            if (seguidas == MaxErroresConsecutivos)
            {
                Dejar(vencidas.Skip(n + 1), VariasFallaron);
                r.InsistenciasDetenidas = true;
                return;
            }
        }
    }

    private const string VariasFallaron = "antes fallaron varias seguidas";

    /// <summary>Las que se frenan no dicen nada de si el servicio está caído.</summary>
    private static int Seguidas(int van, bool? salio) => salio switch { null => van, true => 0, false => van + 1 };

    /// <summary>Crea o reintenta una insistencia y la despacha.</summary>
    /// <param name="freno">Por qué no puede salir sola. Vacío = puede.</param>
    /// <param name="poner">Devuelve la que quedó en preparación. Vacío = todavía no toca.</param>
    /// <returns>Falso = falló y puede ser un servicio caído. Vacío = no había nada que enviar.</returns>
    private async Task<bool?> IntentarAsync(Corrida r, CartaDp carta, Func<CartaDp, Task<string?>> freno, Func<Task<Guid?>> poner, CancellationToken ct)
    {
        Guid id;
        try
        {
            if (await freno(carta).ConfigureAwait(false) is { } motivo)
            {
                r.SinInsistir.Add((carta.Radicado, motivo));
                return null;
            }

            if (await poner().ConfigureAwait(false) is not { } puesta)
                return null;
            id = puesta;
        }
        catch (ReglaException ex) when (ex.Codigo is SinCupo or Apagado)
        {
            (r.SinMasInsistencias, r.TopeAlcanzado) = (true, ex.Codigo == SinCupo);
            return null;
        }
        catch (ReglaException ex)
        {
            // Lo que cambió en este momento (contestaron, pagaron, otra persona insistió) no es para avisar: se mira en la siguiente corrida.
            if (!SinNovedad.Contains(ex.Codigo))
                r.SinInsistir.Add((carta.Radicado, ex.Message));
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            LogInsistencia(logger, carta.Id, ex);
            r.SinInsistir.Add((carta.Radicado, "Ocurrió un error al insistir; el equipo técnico lo revisará."));
            // Para que las que fallan siempre no tapen a las otras.
            await db.CartaDpInsistencias.Where(i => i.CartaId == carta.Id && i.TenantId == r.Tenant && i.EnvioAutomatico && i.Estado == EstadoCartaDp.EnvioFallido)
                .ExecuteUpdateAsync(u => u.SetProperty(i => i.ActualizadoEn, reloj.Ahora), ct).ConfigureAwait(false);
            return false;
        }

        var termino = true;
        try
        {
            await insistencias.ProcesarAsync(id, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Ya está guardada, y su correo puede estar en cola: lo que se diga depende de cómo quedó.
            termino = false;
            db.ChangeTracker.Clear();
            LogInsistencia(logger, carta.Id, ex);
        }

        var quedo = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.Id == id && i.TenantId == r.Tenant).Select(i => new { i.Estado, i.MotivoFallo }).FirstAsync(ct).ConfigureAwait(false);
        switch (quedo.Estado)
        {
            case EstadoCartaDp.EnvioFallido:
                r.SinInsistir.Add((carta.Radicado, $"La insistencia no salió. {quedo.MotivoFallo}."));
                return false;
            case EstadoCartaDp.EnPreparacion:
                r.SinInsistir.Add((carta.Radicado, "La insistencia no alcanzó a salir: se intenta otra vez en la siguiente corrida."));
                return termino;
            case EstadoCartaDp.PorRadicar:
                r.SinInsistir.Add((carta.Radicado, "El organismo dejó de recibir por correo: la insistencia quedó lista para que la radiques desde la ficha de la carta."));
                return termino;
            case EstadoCartaDp.Descartada:
                return termino;
            default:
                r.Insistidas++;
                return termino;
        }
    }

    /// <summary>Ya no hay por qué insistir, o alguien se encargó mientras tanto.</summary>
    private static readonly string[] SinNovedad =
        ["CARTA_NO_ENVIADA", "INSISTENCIA_EN_CURSO", "INSISTENCIA_CAMBIO", "INSISTENCIA_NO_REINTENTABLE", "SIN_PENDIENTES", "PLAZO_SIN_VENCER", "COMPARENDO_PAGADO", "COMPARENDO_INACTIVADO", "COMPARENDO_SALIO_ANTES", "COMPARENDO_YA_CONTESTADO"];

    /// <summary>El último vencimiento que ya completó la espera.</summary>
    private async Task<DateOnly> CorteAsync(CancellationToken ct)
    {
        var habiles = await calendario.ActualAsync(ct).ConfigureAwait(false);
        var corte = reloj.Hoy.AddDays(-EsperaInsistencia);
        while (habiles.HabilesTranscurridos(corte, reloj.Hoy) < EsperaInsistencia)
            corte = corte.AddDays(-1);
        return corte;
    }

    /// <summary>Por qué no se sabe si los organismos contestaron. Vacío = hoy se leyó el buzón completo.</summary>
    private async Task<string?> BuzonSinLeerAsync(CancellationToken ct)
    {
        var estado = buzon.Conectado ? await db.BuzonEstado.AsNoTracking().FirstOrDefaultAsync(e => e.Id == 1, ct).ConfigureAwait(false) : null;
        // El trabajo los revisa apenas los lee: si uno lleva rato sin revisar es que hay más atrasados.
        var atrasado = reloj.Ahora - EsperaRevision;
        return estado is { UltimoError: null } && estado.UltimaLecturaEn >= InicioDeHoy()
            && !await db.CorreosEntrantes.AnyAsync(c => c.Estado == EstadoCorreoEntrante.Pendiente && c.Intentos < LecturaBuzonDp.MaximoIntentos && c.CreadoEn < atrasado, ct).ConfigureAwait(false)
            ? null
            : "FLIT no pudo leer hoy completo el buzón donde contestan los organismos, así que no sabe si ya respondieron. Lo intentará en la siguiente corrida.";
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la insistencia automática de la carta {Carta}; se anota y se sigue con la siguiente.")]
    private static partial void LogInsistencia(ILogger logger, Guid carta, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Se detuvo la insistencia automática de la empresa {Empresa}; siguen sus cartas nuevas y su resumen.")]
    private static partial void LogInsistencias(ILogger logger, Guid empresa, Exception ex);
}
