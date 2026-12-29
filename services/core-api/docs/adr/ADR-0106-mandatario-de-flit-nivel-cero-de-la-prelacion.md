# ADR-0106: El mandatario de FLIT asignado a la compañía es el nivel 0 de la prelación

**Fecha**: 2026-12-28
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana, regla FLIT 15)
**HU origen**: #15264 (Épica #15144, proyecto ADO FLIT - EVOLUTION)
**Enmienda parcial de**: [ADR-0066](ADR-0066-prelacion-del-mandatario-y-gate-de-radicacion.md) (Propuesto) y [ADR-0105](ADR-0105-mandatario-del-organismo-prevalece-sobre-el-propio.md) (Propuesto).

## Contexto

El Super Admin asigna compañías al Mandatario de FLIT (HU #15263). En esas compañías debe firmar él, en todos sus organismos, sin borrar la configuración anterior. ADR-0105 dejó su prioridad por definir.

## Decisión

1. Nivel nuevo `MandatarioFlit` (código `mandatario_flit`), por encima de la elección del OT, del asignado por el organismo, del propio, del asociado y del general. Vive en `MandateSignerDefaultResolver`, el mismo que usan pantalla, documento, aprobación, gate, vista previa y vistas de solo lectura.
2. Solo cuenta con la ficha activa y la validación de identidad aprobada y vigente (`FlitPuedeFirmar`). Si no, se ignora sin contar como descarte y aplica la prelación anterior; la asignación se conserva.
3. Cuando cuenta es el único candidato válido: elegir a otro al aprobar obliga a volver a elegir.
4. La asignación vigente aplica solo en borrador y subsanación. Fuera de ahí el nivel 0 aplica únicamente si el firmante guardado del trámite es un Mandatario de FLIT: se conserva aunque la asignación se quite, y un radicado firmado por otro no cambia al asignar.
5. Exclusiones: mandato institucional o abierto y mandato personalizado de la compañía (se evalúan antes del resolver). Las compañías hijas no heredan.

## Alternativas consideradas

| Alternativa | Veredicto | Motivo |
|---|---|---|
| Superponer FLIT fuera del resolver (como hacía la vista previa de #15263) | Descartada | Duplica la regla y pantalla y documento pueden discrepar. |
| Crear vínculos compañía×organismo para el de FLIT | Descartada | No cubre organismos futuros y altera la configuración que debe conservarse. |
| Nivel nuevo resuelto en el resolver | Elegida | Una sola regla, sin DDL. |

## Consecuencias

- Los borradores y subsanaciones recalculan el firmante al asignar o quitar; un documento ya generado conserva al anterior hasta regenerarlo.
- Un radicado cuyo firmante FLIT pierde la vigencia se comporta como cualquier firmante guardado inválido (ADR-0066).
- La acción de regenerar de Super Admin sobre un radicado no introduce al de FLIT si no era ya su firmante.
- El nivel se expone en la API (`mandatario_flit`): el frontend debe reconocerlo.
