using Flit.Comparendos.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Cuántas filas se completaron, de cada tipo.</summary>
internal sealed record DatosCompletados(int SinCarta, int Atrasadas, int CorreosEnviados, int CorreosRecibidos, int EnviosMasivos)
{
    public static readonly DatosCompletados Nada = new(0, 0, 0, 0, 0);
}

/// <summary>
/// DP 2.0: si después de la migración se volvió a la versión anterior y luego se avanzó otra vez, completa lo que esa versión escribió, que no
/// sabe de cartas. Corre al arrancar, antes de atender a nadie; sin nada que completar no cambia nada.
/// </summary>
/// <remarks>
/// La versión nueva mueve la carta y sus comparendos en el mismo guardado. Por eso, si no coinciden, el que va adelante es el derecho de
/// petición: solo la versión anterior lo mueve sin su carta. Solo se tocan las cartas de antes, que usan el id de su derecho de petición.
/// </remarks>
internal static partial class DatosAnteriores
{
    // Como en GDC_DP2Base: el décimo dígito de un NIT se quita solo si es el de verificación, y sin organismo en el catálogo se queda sin carta.
    private const string CrearCartas = """
        INSERT INTO comparendos.carta_dp (id, tenant_id, radicado, propietario_documento, propietario_nombre, organismo_transito_id,
            tipologia_id, canal, estado, total, valor_total, correos_destino, correos_copia, representante_legal_id,
            peticionario_snapshot, documento_archivo_id, anexos, envio_automatico, enviado_por, enviada_en, fecha_radicacion,
            fecha_limite_respuesta_ot, radicado_organismo, parte_solicitud, intentos, creado_en, creado_por)
        SELECT d.id, d.tenant_id, d.radicado,
            CASE WHEN length(p.doc) = 10 AND (c.tipo_documento_infractor = 'NIT'
                    OR (c.tipo_documento_infractor IS NULL AND left(p.doc, 9) = p.nit))
                    AND right(p.doc, 1)::int = (SELECT CASE WHEN s.r > 1 THEN 11 - s.r ELSE s.r END
                        FROM (SELECT sum(substr(p.doc, g, 1)::int * (ARRAY[41,37,29,23,19,17,13,7,3])[g]) % 11 AS r FROM generate_series(1, 9) g) s)
                    THEN left(p.doc, 9)
                 ELSE left(COALESCE(NULLIF(p.doc, ''), p.nit), 20) END,
            c.nombre_infractor, d.organismo_transito_id, t.id, 'Correo',
            CASE WHEN d.estado IN ('Enviado', 'Respondido') THEN 'Enviada' ELSE d.estado END,
            1, d.valor_al_radicar, d.correos_destino, ARRAY[]::text[], d.representante_legal_id, d.peticionario_snapshot, d.documento_archivo_id,
            '[]', d.envio_automatico, NULLIF(d.enviado_por, '00000000-0000-0000-0000-000000000000'),
            CASE WHEN d.estado IN ('Enviado', 'Respondido')
                 THEN (SELECT min(m.enviado_en) FROM comparendos.comunicacion_saliente m WHERE m.id = ANY (d.comunicacion_ids || d.comunicacion_id)) END,
            d.fecha_radicacion, d.fecha_limite_respuesta_ot, d.radicado_organismo, 1, 0, d.creado_en, d.creado_por
        FROM comparendos.derecho_peticion d
        JOIN comparendos.comparendo c ON c.id = d.comparendo_id
        JOIN comparendos.organismo_transito o ON o.id = d.organismo_transito_id
        LEFT JOIN comparendos.tipologia_dp t ON t.id = d.tipologia_id
        CROSS JOIN LATERAL (SELECT
            ltrim(regexp_replace(COALESCE(c.numero_documento_infractor, ''), '\D', '', 'g'), '0') AS doc,
            ltrim(regexp_replace(COALESCE(c.nit_consultado, ''), '\D', '', 'g'), '0') AS nit) p
        WHERE d.carta_id IS NULL
        ON CONFLICT DO NOTHING
        """;

    private const string PonerCarta = """
        UPDATE comparendos.derecho_peticion d SET carta_id = d.id
        WHERE d.carta_id IS NULL AND EXISTS (SELECT 1 FROM comparendos.carta_dp k WHERE k.id = d.id AND k.tenant_id = d.tenant_id)
        """;

    // Una carta en preparación con su derecho de petición «Enviando» está al día. Con el mismo estado, las fechas solo difieren si la versión
    // anterior la volvió a enviar, o si hubo una insistencia: entonces la carta conserva las suyas a propósito.
    private const string PonerAlDia = """
        UPDATE comparendos.carta_dp k SET estado = e.debe, motivo_fallo = NULL, tomada_en = NULL,
            enviada_en = CASE WHEN e.debe = 'Enviada'
                THEN COALESCE((SELECT min(m.enviado_en) FROM comparendos.comunicacion_saliente m WHERE m.id = ANY (d.comunicacion_ids || d.comunicacion_id)), k.enviada_en) END,
            fecha_radicacion = d.fecha_radicacion, fecha_limite_respuesta_ot = d.fecha_limite_respuesta_ot, radicado_organismo = d.radicado_organismo,
            correos_destino = d.correos_destino, documento_archivo_id = d.documento_archivo_id, actualizado_en = now()
        FROM comparendos.derecho_peticion d
        CROSS JOIN LATERAL (SELECT CASE WHEN d.estado IN ('Enviado', 'Respondido') THEN 'Enviada' ELSE d.estado END AS debe) e
        WHERE k.id = d.id AND d.carta_id = k.id AND k.tenant_id = d.tenant_id
            AND ((k.estado <> e.debe AND NOT (k.estado = 'EnPreparacion' AND e.debe = 'Enviando'))
                OR (k.estado = 'Enviada' AND e.debe = 'Enviada'
                    AND (k.fecha_radicacion, k.radicado_organismo) IS DISTINCT FROM (d.fecha_radicacion, d.radicado_organismo)
                    AND NOT EXISTS (SELECT 1 FROM comparendos.carta_dp_insistencia i WHERE i.carta_id = k.id)))
        """;

    private const string EnlazarEnviados = """
        UPDATE comparendos.comunicacion_saliente m SET carta_id = d.id
        FROM comparendos.derecho_peticion d
        WHERE m.carta_id IS NULL AND m.tipo = 'DpOt' AND m.comparendo_id = d.comparendo_id AND m.tenant_id = d.tenant_id AND d.carta_id = d.id
        """;

    private const string EnlazarRecibidos = """
        UPDATE comparendos.correo_entrante r SET carta_id = d.id
        FROM comparendos.derecho_peticion d
        WHERE r.carta_id IS NULL AND r.derecho_peticion_id = d.id AND r.tenant_id = d.tenant_id AND d.carta_id = d.id
        """;

    private const string OmitirPendientes = """
        UPDATE comparendos.lote_dp_item SET estado = 'Omitido', motivo = 'El envío masivo ahora se hace con cartas. Arma una carta con este comparendo.'
        WHERE estado = 'Pendiente'
        """;

    private const string CerrarEnviosMasivos = """
        UPDATE comparendos.lote_dp l SET estado = CASE WHEN l.fallidos > 0 THEN 'CompletadoConErrores' ELSE 'Completado' END, terminado_en = now(),
            omitidos = (SELECT count(*) FROM comparendos.lote_dp_item i WHERE i.lote_id = l.id AND i.estado = 'Omitido')
        WHERE l.estado = 'EnCurso'
        """;

    /// <summary>Si falla, no completa nada, lo registra y deja arrancar: se repite en el siguiente arranque. Vacío = falló.</summary>
    public static async Task<DatosCompletados?> CompletarAsync(ComparendosDb db, ILogger logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var tiempoNormal = db.Database.GetCommandTimeout();
        try
        {
            // Más que lo normal, pero dentro de los cinco minutos que tiene el servidor para arrancar.
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(2));
            var hecho = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                // Dos servidores que arrancan a la vez van de a uno, y ninguno espera más de 20 segundos por nada.
                await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '20s'; SELECT pg_advisory_xact_lock(hashtextextended('comparendos.datos_anteriores', 0))", ct).ConfigureAwait(false);
                await db.Database.ExecuteSqlRawAsync(CrearCartas, ct).ConfigureAwait(false);
                var sinCarta = await db.Database.ExecuteSqlRawAsync(PonerCarta, ct).ConfigureAwait(false);
                var atrasadas = await db.Database.ExecuteSqlRawAsync(PonerAlDia, ct).ConfigureAwait(false);
                var enviados = await db.Database.ExecuteSqlRawAsync(EnlazarEnviados, ct).ConfigureAwait(false);
                var recibidos = await db.Database.ExecuteSqlRawAsync(EnlazarRecibidos, ct).ConfigureAwait(false);
                await db.Database.ExecuteSqlRawAsync(OmitirPendientes, ct).ConfigureAwait(false);
                var masivos = await db.Database.ExecuteSqlRawAsync(CerrarEnviosMasivos, ct).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
                return new DatosCompletados(sinCarta, atrasadas, enviados, recibidos, masivos);
            }).ConfigureAwait(false);
            if (hecho != DatosCompletados.Nada)
                LogCompletados(logger, hecho.SinCarta, hecho.Atrasadas, hecho.CorreosEnviados, hecho.CorreosRecibidos, hecho.EnviosMasivos);
            if (await db.DerechosPeticion.CountAsync(d => d.CartaId == null, ct).ConfigureAwait(false) is > 0 and var sinCarta)
                LogSinCarta(logger, sinCarta);
            return hecho;
        }
#pragma warning disable CA1031 // Un servidor caído es peor que unas filas atrasadas.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogFallo(logger, ex);
            return null;
        }
        finally
        {
            db.Database.SetCommandTimeout(tiempoNormal);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Se completó lo que escribió la versión anterior: {SinCarta} derechos de petición sin carta, {Atrasadas} cartas atrasadas, {Enviados} correos enviados, {Recibidos} correos recibidos y {Masivos} envíos masivos en curso.")]
    private static partial void LogCompletados(ILogger logger, int sinCarta, int atrasadas, int enviados, int recibidos, int masivos);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Cuantos} derechos de petición siguen sin carta y no se ven en la lista de cartas: su organismo no está en el catálogo o su radicado ya es de otra.")]
    private static partial void LogSinCarta(ILogger logger, int cuantos);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo completar lo que escribió la versión anterior; se vuelve a intentar en el siguiente arranque.")]
    private static partial void LogFallo(ILogger logger, Exception ex);
}
