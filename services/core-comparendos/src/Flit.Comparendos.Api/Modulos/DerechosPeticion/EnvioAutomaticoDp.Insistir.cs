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

    private async Task InsistirAsync(Corrida r, CancellationToken ct)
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
        // alguien ya se encargó.
        var vencidas = await db.CartasDp.AsNoTracking()
            .Where(c => c.TenantId == r.Tenant && c.Estado == EstadoCartaDp.Enviada && c.DatosDocumento != null && c.FechaLimiteRespuestaOt <= corte
                && !db.CartaDpInsistencias.Any(i => i.CartaId == c.Id)
                && db.DerechosPeticion.Any(d => d.TenantId == r.Tenant && d.CartaId == c.Id && d.Estado == EstadoDp.Enviado && (d.RespuestaSentido == null || d.RespuestaSentido == SentidoRespuestaOt.SinFondo)))
            .OrderBy(c => c.FechaLimiteRespuestaOt).ThenBy(c => c.CreadoEn).ToListAsync(ct).ConfigureAwait(false);
        if (porReintentar.Count + vencidas.Count == 0)
            return;

        var correcciones = await CorreccionesAsync([.. porReintentar.Select(x => x.Carta).Concat(vencidas).Select(c => c.OrganismoTransitoId).Distinct()], ct).ConfigureAwait(false);
        var canal = (await capacidades.DeAsync(r.Tenant, ct).ConfigureAwait(false)).CanalCorreo;
        var sinLeer = await BuzonSinLeerAsync(ct).ConfigureAwait(false);
        async Task<string?> FrenoAsync(CartaDp carta) =>
            correcciones[carta.OrganismoTransitoId].Correccion is { } correccion ? $"El organismo no recibe insistencias automáticas: {correccion.Replace("arma la carta desde la bandeja", "insiste desde la ficha de la carta", StringComparison.Ordinal)}."
            : !RemitenteDp.ContestaAFlit(DatosCongelados.Leer<PeticionarioCongelado>(carta.PeticionarioSnapshot).CorreoRespuesta, canal, configuration)
                ? "El organismo contesta a un correo de la empresa que FLIT no lee: revisa si ya respondió y, si no, insiste desde la ficha de la carta."
            : sinLeer ?? await preparadorInsistencia.PorLeerAsync(carta, ct).ConfigureAwait(false);

        var seguidas = 0;
        foreach (var x in porReintentar)
        {
            if (await FrenoAsync(x.Carta).ConfigureAwait(false) is { } freno)
            {
                r.SinInsistir.Add((x.Carta.Radicado, freno));
                continue;
            }

            // Ya contó en el tope del día en que se creó.
            var salio = await IntentarAsync(r, x.Carta, async () =>
            {
                await insistencias.ReintentarAsync(r.Tenant, x.Carta.Id, x.Insistencia.Id, _ => { }, Actor.Scheduler, ct).ConfigureAwait(false);
                return x.Insistencia.Id;
            }, ct).ConfigureAwait(false);
            seguidas = salio == false ? seguidas + 1 : 0;
            if (seguidas == MaxErroresConsecutivos)
                return;
        }

        foreach (var carta in vencidas)
        {
            if (await FrenoAsync(carta).ConfigureAwait(false) is { } freno)
            {
                r.SinInsistir.Add((carta.Radicado, freno));
                continue;
            }

            var salio = await IntentarAsync(r, carta, async () =>
            {
                var p = await preparadorInsistencia.ArmarAsync(r.Tenant, carta.Id, null, ct).ConfigureAwait(false);
                // Solo hay una insistencia automática: se espera a que venza el último de los que siguen pendientes.
                if (p.Renglones.Any(x => x.Dp.FechaLimiteRespuestaOt > corte))
                    return null;
                // HU #14610: solo con un representante que firma.
                if (p.Representante?.FirmaArchivoId is null)
                    throw new ReglaException("SIN_FIRMA_REPRESENTANTE", p.Representante is null ? "No hay un representante legal activo con permiso para firmar derechos de petición." : "El representante legal no tiene su firma cargada.");
                return await insistencias.CrearAutomaticaAsync(p, () => ExigirCupoAsync(r.Tenant, insistencia: true, ct), ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
            seguidas = salio == false ? seguidas + 1 : 0;
            if (r.SinMasInsistencias || seguidas == MaxErroresConsecutivos)
                return;
        }
    }

    /// <summary>Crea o reintenta una insistencia y la despacha.</summary>
    /// <param name="poner">Devuelve la que quedó en preparación. Vacío = todavía no toca.</param>
    /// <returns>Falso = falló y puede ser un servicio caído. Vacío = no había nada que enviar.</returns>
    private async Task<bool?> IntentarAsync(Corrida r, CartaDp carta, Func<Task<Guid?>> poner, CancellationToken ct)
    {
        Guid id;
        try
        {
            if (await poner().ConfigureAwait(false) is not { } puesta)
                return null;
            id = puesta;
            await insistencias.ProcesarAsync(id, ct).ConfigureAwait(false);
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

        var quedo = await db.CartaDpInsistencias.AsNoTracking().Where(i => i.Id == id && i.TenantId == r.Tenant).Select(i => new { i.Estado, i.MotivoFallo }).FirstAsync(ct).ConfigureAwait(false);
        if (quedo.Estado == EstadoCartaDp.EnvioFallido)
        {
            r.SinInsistir.Add((carta.Radicado, $"La insistencia no salió. {quedo.MotivoFallo}."));
            return false;
        }

        if (quedo.Estado != EstadoCartaDp.Descartada)
            r.Insistidas++;
        return true;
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
        return estado is { UltimoError: null } && estado.UltimaLecturaEn >= InicioDeHoy()
            ? null
            : "FLIT no pudo leer hoy completo el buzón donde contestan los organismos, así que no sabe si ya respondieron. Lo intentará en la siguiente corrida.";
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la insistencia automática de la carta {Carta}; se anota y se sigue con la siguiente.")]
    private static partial void LogInsistencia(ILogger logger, Guid carta, Exception ex);
}
