# ADR-0105: El mandatario del organismo asignado o asociado a la compañía prevalece sobre el propio

**Fecha**: 2026-12-28
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana, regla FLIT 15)
**HU origen**: #15269 (Épica #15144, proyecto ADO FLIT - EVOLUTION)
**Enmienda parcial de**: [ADR-0066](ADR-0066-prelacion-del-mandatario-y-gate-de-radicacion.md) (Propuesto), niveles 1 a 3 de la prelación.

## Contexto

ADR-0066 pone en el nivel 1 al mandatario que el organismo asigna a la compañía (regla compañía×OT) y a los vínculos propietarios de origen `organismo` o `super_admin`. El mandatario del organismo que solo está **asociado** a la compañía no era candidato: el directorio exigía un vínculo propietario. La compañía lo veía en su lista (HU #15268) pero el documento lo firmaba su mandatario propio.

## Decisión

1. **Mandatario del organismo** = sin compañía propietaria activa ni vínculo retirado en ese organismo, y asignado por la regla compañía×OT o asociado a la compañía en ese organismo. El mandatario general del organismo, por sí solo, no cuenta: sigue en el nivel «default del OT».
2. Ambos casos entran en el nivel `OtParaCompania`. El asignado por la regla gana. Sin asignado, los asociados del organismo prevalecen sobre cualquier vínculo con compañía propietaria, incluidos los de origen `organismo` o `super_admin`. Con dos o más asociados del organismo y sin asignado, el nivel es ambiguo y el OT elige al aprobar.
3. Solo cuenta si está activo, vigente y con firma válida; si no, sigue la prelación de ADR-0066 con el siguiente nivel.
4. El mandatario propio no se borra ni se desvincula. Queda bloqueado (409 `mandatario_del_organismo_existente`) crearlo, reactivarlo o asociarlo donde ya hay uno del organismo (HU #15268, AC3).
5. Borradores y subsanaciones recalculan el firmante; los radicados y finales conservan el guardado (sin cambio frente a ADR-0066).

## Relación con el mandatario de FLIT

El mandatario de FLIT (Feature A de la Épica #15144) se implementa aparte y define su prioridad respecto de este nivel. Este ADR no la fija: aplica cuando no hay mandatario de FLIT asignado. La HU «Aplicar prioridad de firma FLIT» debe actualizar este ADR o crear el suyo.

## Alternativas consideradas

| Alternativa | Veredicto | Motivo |
|---|---|---|
| Nivel nuevo en `MandateSignerLevel` | Descartada | Cambia el vocabulario de la API y del gate sin ganar nada: es «lo que configuró el OT para la compañía». |
| Marca `DelOrganismo` en el candidato, dentro del nivel 1 | Elegida | Sin DDL ni contratos nuevos; pantalla, documento y aprobación usan el mismo resolver. |
| Colapsar o desactivar el vínculo propio al asignar | Descartada | Destruye datos; al caducar la firma del mandatario del organismo no habría a quién volver. |

## Consecuencias

- Compañías con propio y un asociado del organismo cambian de firmante en borradores y subsanaciones.
- Un documento ya generado conserva al firmante anterior hasta que se regenere.
- El simulador de mandatos del OT no considera la asociación: sigue mostrando elección, asignado o general.
- Sin DDL.
