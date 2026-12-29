# ADR-0105: La cotización de compañía se persiste en tablas propias, legible fuera de borrador; recotizar solo en borrador

**Fecha**: 2026-12-29  
**Status**: Propuesto  
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana — regla FLIT 15), PO, arquitectura  
**Tags**: arquitectura, backend, base-de-datos, modulo-tramites, cotizacion, ciclo-vida  
**Épica**: #15203 · **Features**: #15283 F4a, #15284 F4b, #15285 F5, #15286 F6, #15287 F7  
**Supersedes**: ninguno. **Cumple** `ADR-0022-estados-negocio-ciclo-vida-tramite.md` (edición de datos solo en `borrador`; `aprobado` es final). **Sigue el precedente** de `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` (tablas propias, no `field_values`). **No altera** el expediente derivado de `ADR-0032-regeneracion-consolidado-tras-rechazo.md`.  
**Dictamen FUR**: `docs/ado-drafts/epic-15203/dictamen-fur-cotizacion.md` — NO_IMPACTA overlay/casillas; no pisar `valor_venta`; no inventar casillas.

## Contexto

El trámite de compañía debe guardar un total y sus conceptos, reemplazarlos al recotizar el mismo radicado, y mostrarlos después en el detalle. `tramites.trg_field_value_immutable` impide escribir `field_values` fuera de `borrador` (con excepciones puntuales). `ADR-0022-estados-negocio-ciclo-vida-tramite.md` deja `aprobado` como estado final sin edición de datos. El PO cerró: recotizar **solo en `borrador`**; snapshot **legible fuera de borrador**; conciliar **solo en `aprobado`**, con historial, última vigente, **aparte** de Datos comerciales.

Si la cotización viviera en `field_values` o en `procedure_instance_commercial`, ocurriría lo que ADR-0041 ya midió: fuera de borrador no se lee un modelo estructurado reparable, y se mezclaría con `valor_venta`, que el dictamen FUR exige dejar intacto.

`ADR-0032-regeneracion-consolidado-tras-rechazo.md` invalida el consolidado cuando cambian datos del expediente. La cotización **no** entra al FUR ni al consolidado (dictamen NO_IMPACTA). Recotizar no debe bajar `consolidado_wizard_vigente` ni `consolidado_maestro_vigente`.

## Decisión

1. Persistir la cotización en `tramites.procedure_instance_quotes` + `tramites.procedure_instance_quote_lines`, ancladas a `(tenant_id, procedure_instance_id)`. Una cotización `is_current` por instancia. Recotizar en `borrador` marca la anterior como no vigente e inserta una nueva (historial de cotizaciones).
2. **No** escribir montos de cotización en `procedure_instance_field_values` ni en `procedure_instance_commercial`. `valor_venta` no se reemplaza.
3. Recotizar **solo** si `status = borrador`. En cualquier otro estado, `POST` de recotización responde 409 `cotizacion_solo_borrador`. `GET` del snapshot vigente funciona en todos los estados en que el trámite es consultable.
4. Al recotizar se **reconsultan** avalúo y consultas, y se relee la venta actual. Rubro incalculable = `unavailable` (“No disponible”). Total = suma de rubros `calculated`.
5. Congelar de forma explícita (`frozen_at`) al salir de `borrador`, no por el trigger de `field_values`.
6. Conciliación en `tramites.procedure_instance_quote_reconciliations`: solo Super Admin, solo `aprobado`, historial, `is_current` = última. Compara factura del organismo contra el rubro organismo de la cotización vigente. No edita comercial ni `field_values`.
7. Simulador Super Admin: consulta **sin instancia**, por **placa** (no VIN), OT del RUNT, insumos de cotización; no persiste trámite ni snapshot de instancia. Matrícula sin placa no se simula.
8. Gates SOAT / SIMIT / impuesto **no se apagan**. Comparendos en la cotización solo advierten.

## Alternativas consideradas

### Opción 1: Snapshot JSON en `field_values` o columnas en `procedure_instance_commercial`

**Pros:**
- Cero o pocas tablas; el congelado de `field_values` sale gratis al salir de borrador.
- Datos comerciales ya se leen en detalle.

**Cons:**
- `field_values` es inmutable fuera de borrador: el detalle no podría completar un snapshot que no se escribió a tiempo (mismo fallo que ADR-0037/ADR-0041).
- Mezclar cotización con `valor_venta` contradice el dictamen FUR y la regla 12 de la épica.
- Conciliar en `aprobado` exigiría escribir en tablas comerciales inmutables o abrir el trigger.

**Esfuerzo:** S  
**Riesgos:** snapshot ilegible o irreparable; pisar valor de venta; violar ADR-0022.

### Opción 2: Tablas propias de cotización y conciliación, fuera de field_values y de comercial (elegida)

**Pros:**
- Lectura posterior garantizada, independiente del trigger de `field_values`.
- `valor_venta` y Datos comerciales quedan intactos.
- Recotizar en borrador y conciliar en aprobado son escrituras distintas, cada una con su gate de estado.
- Historial de cotizaciones y de conciliaciones auditable.
- Mismo precedente que certificaciones (ADR-0041) y prenda.

**Cons:**
- DDL, repositorio y endpoints nuevos.
- Hay que congelar `frozen_at` en el lifecycle al salir de borrador.
- GET de detalle suma una lectura más.

**Esfuerzo:** M  
**Riesgos:** divergencia si alguien proyecta el total a `field_values`; se acota prohibiendo esa proyección. Recotizar en `rechazado` con subsanación queda fuera: el PO dijo solo `borrador`.

### Opción 3: No persistir; recalcular en cada GET del Resumen o detalle

**Pros:**
- Siempre fresco respecto a tarifas y consultas.
- Sin historial que mantener.

**Cons:**
- Cada lectura dispara RUNT/SIMIT/Fasecolda (costo y PII).
- Fuera de borrador el total cambiaría si Super Admin edita tarifas, y la conciliación perdería el rubro organismo cotizado.
- Contradice “guardar el total en el trámite”.

**Esfuerzo:** M  
**Riesgos:** totales no reproducibles; factura conciliada contra un número que ya no existe.

## Tradeoff aceptado

Se elige la **Opción 2**. Se acepta persistir y congelar a cambio de un total reproducible, legible fuera de borrador y conciliable en `aprobado` sin tocar Datos comerciales ni el FUR. La Opción 1 choca con ADR-0022, ADR-0041 y el dictamen. La Opción 3 no cumple persistencia ni conciliación.

## Consecuencias

### Lo que se gana
- Snapshot legible en detalle y en estados posteriores a borrador.
- Recotización alineada con ADR-0022.
- Conciliación aislada, con historial.
- Simulador sin crear trámite.

### Lo que se pierde
- Un trámite que sale de borrador sin cotizar no se cotiza después, salvo que vuelva a `borrador` (`rechazado → borrador`).
- En `rechazado` con subsanación se pueden editar datos, pero **no** recotizar (cierre PO).

### Cambios operacionales
- `TramiteLifecycleService`: al transicionar fuera de `borrador`, fijar `frozen_at` de la cotización vigente. No invalidar consolidado por cotizar/recotizar/conciliar.
- Consultas del simulador reutilizan proveedores existentes **sin** hidratar `field_values` ni crear instancia.
- Logs: ids, códigos y duración; nunca placa, VIN ni documentos (misma regla que derivación).

## ADRs relacionados

- `ADR-0022-estados-negocio-ciclo-vida-tramite.md` — recotizar solo en `borrador`; `aprobado` final.
- `ADR-0033-subsanacion-septimo-estado-negocio-tramite.md` — subsanación reabre edición de datos; **este ADR no autoriza recotizar ahí**.
- `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` — tablas propias vs `field_values`.
- `ADR-0032-regeneracion-consolidado-tras-rechazo.md` — la cotización no forma parte del expediente derivado.
- `ADR-0027-ot-traspaso-fijado-runt-sin-cambio-manual.md` — OT de traspaso.
- `ADR-0029-avaluo-comercial-multiproveedor.md` — avalúo sugerido Fasecolda como base del 1 %.
- `ADR-0020-consultas-multiproveedor.md` — consultas normalizadas.
- `ADR-0059-estados-preasignado-asignado-matricula-inicial.md` — estados extra; recotizar sigue siendo solo `borrador`.
- ADR-0104 — tarifario que este snapshot congela (ids de celda y año).

## Notas para agentes

- **Backend Agent**: motor puro `CotizadorCompania` (no `CotizadorPersonaNatural`). POST quote/requote exige `borrador`. GET quote no exige borrador. Conciliar exige Super Admin + `aprobado`. No escribir FUR, mandato ni `valor_venta`.
- **Frontend Agent**: bloque en paso `fur` y tarjeta propia en detalle, separada de `TramiteDetalleComercial`. Recotizar visible solo en borrador. Conciliar visible solo Super Admin en aprobado.
- **QA Agent**: recotizar en `entregado` → 409; GET en `aprobado` devuelve snapshot; conciliar en `borrador` → 409; `valor_venta` igual antes y después de cotizar; gates SOAT/SIMIT/impuesto siguen bloqueando radicación.
- **Security Agent**: simulador y conciliación Super Admin; documentos de actores en snapshot con `@pii`; no loguear placa/VIN/documentos; Ley 1581 en consultas del simulador (tratamiento con finalidad de simulación, sin persistir trámite).
- **Infra Agent**: sin servicio nuevo; consultas siguen el camino actual a core-consultas.
- **Database Agent**: RLS + `tenant_id` en quotes, lines y reconciliations. Historial sin soft-delete de filas de conciliación (append + `is_current`).

## Referencias externas

- `docs/ado-drafts/epic-15203/analisis-para-plan-implementacion.md` §8.1
- `docs/ado-drafts/epic-15203/dictamen-fur-cotizacion.md`
- `docs/ado-drafts/epic-15203/diseno-tecnico.md`
