namespace Flit.Impuestos.Api.Persistence;

/// <summary>
/// SQL de la migración M2 <c>EjecucionesCompletas</c> (HU #14959, plan C.0) que EF no genera: el backfill de los ítems que ya
/// existían y los triggers de inmutabilidad de un intento cerrado. El backfill es idempotente (solo abre el intento que falta) y
/// enciende, solo dentro de su transacción, la marca <c>impuestos.reescribir_intentos</c> que los triggers respetan para poder
/// renumerar vigencias anteriores a M2. La aplicación nunca la enciende.
/// La migración lleva una copia literal de este SQL (una migración es inmutable y no depende de código que pueda cambiar); esta
/// clase queda para los tests que ejercitan el backfill. Si cambias el SQL aquí, el cambio va en una migración nueva.
/// </summary>
/// <example>
/// <code>
/// await SqlFlota.EjecutarAsync(api, EjecucionesCompletas.SqlBackfill, ct); // test del backfill de M2
/// </code>
/// </example>
public static class EjecucionesCompletas
{
    /// <summary>
    /// <c>creado_en</c> del ítem = <c>liquidaciones.creada_en</c>; los intentos cerrados anteriores a M2 toman
    /// <c>iniciado_en = registrado_en</c> (el default <c>now()</c> de M2 quedó después del cierre) y disparo EXPRESS si el lote es
    /// INDIVIDUAL (solo los que quedaron con el default CARGA; así es idempotente); intento abierto = foto del ítem actual
    /// (numero = numero_intento, disparo EXPRESS si el lote es INDIVIDUAL); vigencias y recibos pasan al intento en curso.
    /// </summary>
    public const string SqlBackfill =
        """
        SELECT set_config('impuestos.reescribir_intentos', 'on', true);

        UPDATE impuestos.liquidacion_items i
           SET creado_en = l.creada_en
          FROM impuestos.liquidaciones l
         WHERE l.id = i.liquidacion_id AND i.creado_en IS NULL;

        UPDATE impuestos.liquidacion_item_intentos t
           SET iniciado_en = CASE WHEN t.iniciado_en > t.registrado_en THEN t.registrado_en ELSE t.iniciado_en END,
               disparo = CASE WHEN l.tipo = 'INDIVIDUAL' AND t.disparo = 'CARGA' THEN 'EXPRESS' ELSE t.disparo END
          FROM impuestos.liquidacion_items i
          JOIN impuestos.liquidaciones l ON l.id = i.liquidacion_id
         WHERE i.id = t.item_id AND NOT t.abierto
           AND (t.iniciado_en > t.registrado_en OR (l.tipo = 'INDIVIDUAL' AND t.disparo = 'CARGA'));

        INSERT INTO impuestos.liquidacion_item_intentos (
            id, item_id, tenant_id, numero, estado, error_codigo, error_clase, error_mensaje, campo_faltante, total_a_pagar,
            registrado_en, disparo, iniciado_en, terminado_en, abierto, capa_fallo, resultado_status, parcial, warnings,
            consulta_api_id, attempt_api, consulta_runt_id, resultado_cifrado, propietario_cifrado,
            origen_direccion, origen_correo, origen_telefono)
        SELECT gen_random_uuid(), i.id, i.tenant_id, i.numero_intento, i.estado, i.error_codigo, i.error_clase, i.error_mensaje,
               i.campo_faltante, i.total_a_pagar, now(),
               CASE WHEN l.tipo = 'INDIVIDUAL' THEN 'EXPRESS' ELSE 'CARGA' END,
               COALESCE(i.creado_en, l.creada_en), NULL, true, i.capa_fallo, i.resultado_status, i.parcial,
               COALESCE((SELECT jsonb_agg(jsonb_build_object('code', w, 'field', NULL, 'period', NULL)) FROM unnest(i.warnings) AS w), '[]'::jsonb),
               i.consulta_api_id, NULLIF(i.attempt_api_max, 0), i.consulta_runt_id, i.resultado_cifrado, i.documento_numero_cifrado,
               i.origen_direccion, i.origen_correo, i.origen_telefono
          FROM impuestos.liquidacion_items i
          JOIN impuestos.liquidaciones l ON l.id = i.liquidacion_id
         WHERE NOT EXISTS (SELECT 1 FROM impuestos.liquidacion_item_intentos t WHERE t.item_id = i.id AND t.numero = i.numero_intento);

        UPDATE impuestos.liquidacion_periodos p
           SET intento_numero = i.numero_intento
          FROM impuestos.liquidacion_items i
         WHERE i.id = p.item_id AND p.intento_numero <> i.numero_intento;

        UPDATE impuestos.recibos r
           SET intento_numero = i.numero_intento
          FROM impuestos.liquidacion_items i
         WHERE i.id = r.item_id AND r.intento_numero <> i.numero_intento;
        """;

    /// <summary>
    /// Un intento cerrado no admite UPDATE; las vigencias de un intento cerrado no admiten UPDATE ni DELETE. El DELETE de un
    /// intento sigue permitido (purga del ítem completo, que hoy no existe).
    /// </summary>
    public const string SqlTriggers =
        """
        CREATE OR REPLACE FUNCTION impuestos.fn_intentos_cerrados_inmutables() RETURNS trigger LANGUAGE plpgsql SET search_path = impuestos, pg_temp AS $$
        BEGIN
            IF current_setting('impuestos.reescribir_intentos', true) = 'on' THEN
                RETURN NEW;
            END IF;
            IF NOT OLD.abierto THEN
                RAISE EXCEPTION 'El intento % del ítem % está cerrado y es inmutable.', OLD.numero, OLD.item_id USING ERRCODE = 'P0001';
            END IF;
            RETURN NEW;
        END
        $$;

        CREATE TRIGGER trg_intentos_cerrados_inmutables
            BEFORE UPDATE ON impuestos.liquidacion_item_intentos
            FOR EACH ROW EXECUTE FUNCTION impuestos.fn_intentos_cerrados_inmutables();

        CREATE OR REPLACE FUNCTION impuestos.fn_vigencias_de_intento_cerrado() RETURNS trigger LANGUAGE plpgsql SET search_path = impuestos, pg_temp AS $$
        BEGIN
            IF current_setting('impuestos.reescribir_intentos', true) = 'on' THEN
                RETURN COALESCE(NEW, OLD);
            END IF;
            IF EXISTS (SELECT 1 FROM impuestos.liquidacion_item_intentos t
                        WHERE t.item_id = OLD.item_id AND t.numero = OLD.intento_numero AND NOT t.abierto) THEN
                RAISE EXCEPTION 'Las vigencias del intento % del ítem % están cerradas y son inmutables.', OLD.intento_numero, OLD.item_id
                    USING ERRCODE = 'P0001';
            END IF;
            RETURN COALESCE(NEW, OLD);
        END
        $$;

        CREATE TRIGGER trg_vigencias_intento_cerrado
            BEFORE UPDATE OR DELETE ON impuestos.liquidacion_periodos
            FOR EACH ROW EXECUTE FUNCTION impuestos.fn_vigencias_de_intento_cerrado();
        """;

    public const string SqlQuitarTriggers =
        """
        DROP TRIGGER IF EXISTS trg_vigencias_intento_cerrado ON impuestos.liquidacion_periodos;
        DROP FUNCTION IF EXISTS impuestos.fn_vigencias_de_intento_cerrado();
        DROP TRIGGER IF EXISTS trg_intentos_cerrados_inmutables ON impuestos.liquidacion_item_intentos;
        DROP FUNCTION IF EXISTS impuestos.fn_intentos_cerrados_inmutables();
        """;
}
