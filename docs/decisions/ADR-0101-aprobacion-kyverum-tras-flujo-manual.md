# ADR-0101: La aprobación de Kyverum se recupera si llega después de activar el flujo manual y la persona aún no envió la captura

**Fecha**: 2026-12-12
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (la aceptación es exclusiva de un humano, regla FLIT 15), PO
**Tags**: backend, frontend, identidad, kyverum, flujo-manual
**Relación**: **modifica** la regla de la HU #13286 (Épica #13202): «el flujo manual cancela Kyverum y un aviso tardío no decide la validación». **Supersedes**: ninguno.
**Origen**: Bug #15020 (FLIT - SOPORTE), trámite FT2-0001177, decisión del Líder Técnico del 2026-12-12.

> Número: `ADR-0100` ya lo usa la rama de la HU #14992. Este ADR toma `ADR-0101`.

## Contexto

Al activar el flujo manual, `ProcedureInstanceBiometricValidation.ActivarFlujoManual` cambia el proveedor a `manual` y **borra** el ID de la verificación de Kyverum, su enlace y su secreto. La HU #13286 lo diseñó así para que un aviso tardío de Kyverum no pudiera decidir la validación.

En PDN (11-dic-2026, 15:56) un Super Admin activó el flujo manual y, 22 segundos después, la persona terminó y aprobó la verificación de Kyverum. El aviso entró por Consultas y el bus (`KyverumVerifyCommand.HandleVerifiedAsync`, HU #13351). Esa vía **no tenía** la protección de la HU #13286, que solo existía en el aviso directo (`HandleAsync`). El resultado se aplicó sobre la fila ya manual. La validación quedó aprobada sin ID de Kyverum, sin firma, sin certificado y sin carta manual. Los documentos salieron sin firma y hubo que repararla con un script en PDN.

Con solo tapar el hueco, la persona que sí aprobó en Kyverum tendría que repetir la validación en manual, aunque Kyverum ya tiene su firma y su certificado.

## Decisión

1. **El ID de Kyverum no se pierde.** Al activar el flujo manual se copia a `kyverum_verification_id_previous`. Las filas anteriores a este cambio lo recuperan del registro `kyverum_cancelado_por_manual` de `identity_validation_audit`.
2. **Kyverum gana mientras no haya captura manual.** Si llega un aviso de Kyverum para una validación en `manual_activo`, por cualquiera de las dos vías, FLIT **consulta a Kyverum** (GET, no confía en el cuerpo del aviso). Si está aprobada, la validación vuelve a Kyverum (`provider = kyverum`, ID restaurado, origen `automatica`), se anula el enlace manual y se aplica la aprobación. El evento de aprobación descarga la firma y el certificado y encadena el FUR.
3. **El manual gana si ya empezó la revisión.** En `pendiente_revision_manual`, aprobada por revisión manual o rechazada con motivo manual, el aviso se ignora y queda en la bitácora (`WebhookIgnoradoManual`).
4. **Botón «Actualizar desde Kyverum»** (solo Super Admin) en el detalle de Identidad. Hace lo mismo bajo demanda y también repara las filas que ya quedaron mezcladas (manual + aprobada sin revisión manual).
5. **Barreras:** `IdentityValidationResultApplier` nunca aplica un resultado de Kyverum a una fila manual. La activación manual y la recuperación se serializan con bloqueo de fila.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| A. Solo poner la guarda de la HU #13286 en la vía del bus | Evita el daño, pero la persona que aprobó en Kyverum tiene que repetir en manual y se pierde la firma que ya existe. |
| B. Conservar el ID y solo un botón manual | Funciona, pero depende de que alguien note el caso. El 99 % de las veces la recuperación automática lo resuelve sola. |
| **C. Conservar el ID, recuperación automática y botón de respaldo** (elegida) | Repara solo el caso común, deja un camino manual para avisos perdidos y filas viejas, y no cambia nada si la revisión manual ya empezó. |

## Consecuencias

- **Positivas:** no vuelven a salir documentos sin firma por esta carrera; la persona no repite la validación; el Super Admin repara casos viejos sin scripts en PDN.
- **Negativas / riesgos:** una columna nueva en `procedure_instance_biometric_validations`; una consulta extra a Kyverum por cada aviso tardío; la regla de la HU #13286 cambia y el manual del Super Admin debe explicarla.
- **Operación:** la consulta de la bitácora (`manual_activado` seguido de `webhook_applied`) localiza en PDN las filas afectadas antes de este cambio; se reparan con el botón.

---

## Cambio propuesto el 2026-12-22 (Bug #15224) — reemplaza las decisiones 2 y 4

Regla del Líder Técnico: **no pueden existir dos validaciones vivas**. Sigue en estado Propuesto.

- Al activar el manual, FLIT cancela primero la validación en Kyverum (`POST /v1/validations/{id}/cancel`). Si Kyverum ya aprobó, aplica la aprobación y no
  activa; si no lo confirma, no activa (se pierde la contingencia mientras Kyverum no responda).
- Los avisos sobre una fila manual se ignoran. «Actualizar desde Kyverum» queda solo para activaciones anteriores y filas mezcladas.
- El aviso y la activación se serializan con el bloqueo de la fila.
- **Cancelación por API (contrato de Kyverum del 2026-12-22):** reemplaza la reemisión sin correo, que no cortaba una captura
  ya abierta. Un 409 se aclara consultando: aprobada → se aplica; cerrada → nada que cancelar; fotos en análisis → no se activa.
  Una validación cancelada o reemplazada no admite reenvío: FLIT crea una nueva. No se usa `cancel-open` (cancelaría las de otros
  trámites de la misma persona).
- **Un solo enlace por persona:** con un flujo manual abierto (en captura, por revisar o rechazado con motivo) no se activa otro ni se inicia o reenvía una verificación de Kyverum para la misma persona en la compañía. El mandatario se cuenta aparte.
- **Reintentos tras la aprobación:** solo las fallas pasajeras (certificado aún no disponible, almacenamiento o mandato no disponible, excepciones). Lo que requiere una acción de una persona no se reintenta.
- **Despliegue:** `core-consultas` sale antes o a la vez que `core-api` (RPC `AnularEnlace`).
- **Comprobado el 2026-12-23:** «Cancelar validación» en el panel de Verify sí cierra el enlace (ya no deja entrar a los pasos) y
  Verify avisa con `validation.expired`. FLIT lo registra como enlace vencido o cancelado, sin contar intento. No se probó con las
  fotos ya a punto de enviarse.
