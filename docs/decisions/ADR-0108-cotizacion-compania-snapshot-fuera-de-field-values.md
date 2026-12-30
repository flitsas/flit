# ADR-0108: La cotización de compañía se persiste en tablas propias, legible fuera de borrador; recotizar solo en borrador

**Fecha**: 2026-12-29  
**Status**: Propuesto  
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana — regla FLIT 15), PO, arquitectura  
**Tags**: arquitectura, backend, base-de-datos, modulo-tramites, cotizacion, ciclo-vida  
**Épica**: #15203 · **Features**: #15283 F4a, #15284 F4b, #15285 F5, #15286 F6, #15287 F7  
**Supersedes**: ninguno. **Cumple** `ADR-0022-estados-negocio-ciclo-vida-tramite.md` (edición de datos solo en `borrador`; `aprobado` es final). **Sigue el precedente** de `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` (tablas propias, no `field_values`). **No altera** el expediente derivado de `ADR-0032-regeneracion-consolidado-tras-rechazo.md`.  
**Dictamen FUR**: `docs/ado-drafts/epic-15203/dictamen-fur-cotizacion.md` — NO_IMPACTA overlay/casillas; no pisar `valor_venta`; no inventar casillas.  
**Enmienda 1 (2026-12-29)**: año sin FK, motivo y desglose por rubro, `currentQuoteId`, congelado por trigger, control de insumos, límites de uso, datos simulados y tiempos. Sigue **Propuesto**.  
**Enmienda 2 (2026-12-30)**: reglas de la conciliación (#15312): historial no editable, cotización del mismo trámite y empresa, y comparabilidad calculada al leer. Sigue **Propuesto**.  
**Esquema**: scripts DDL 229 (tablas), 231 (ajustes del snapshot y trigger) y 232 (conciliación).

## Contexto

El trámite de compañía debe guardar un total y sus conceptos, reemplazarlos al recotizar el mismo radicado, y mostrarlos después en el detalle. `tramites.trg_field_value_immutable` impide escribir `field_values` fuera de `borrador` (con excepciones puntuales). `ADR-0022-estados-negocio-ciclo-vida-tramite.md` deja `aprobado` como estado final sin edición de datos. El PO cerró: recotizar **solo en `borrador`**; snapshot **legible fuera de borrador**; conciliar **solo en `aprobado`**, con historial, última vigente, **aparte** de Datos comerciales.

Si la cotización viviera en `field_values` o en `procedure_instance_commercial`, ocurriría lo que ADR-0041 ya midió: fuera de borrador no se lee un modelo estructurado reparable, y se mezclaría con `valor_venta`, que el dictamen FUR exige dejar intacto.

`ADR-0032-regeneracion-consolidado-tras-rechazo.md` invalida el consolidado cuando cambian datos del expediente. La cotización **no** entra al FUR ni al consolidado (dictamen NO_IMPACTA). Recotizar no debe bajar `consolidado_wizard_vigente` ni `consolidado_maestro_vigente`.

Al contrastar el diseño con el código aparecieron estas restricciones:

- Un cambio de estado administrativo no pasa por `TramiteLifecycleService`.
- Las consultas externas pueden durar decenas de segundos y el gateway corta core-api a los 30 s sin respuesta.
- Cada cotización gasta consultas pagas, y las rutas de pre-vuelo no tienen límite de uso.
- Los proveedores pueden estar en modo simulado, y no todo dato simulado llega marcado.
- La auditoría de BD copia completas las filas de cotización y de rubros.

## Decisión

1. Persistir la cotización en `tramites.procedure_instance_quotes` + `tramites.procedure_instance_quote_lines`, ancladas a `(tenant_id, procedure_instance_id)`. Una cotización `is_current` por instancia. Recotizar en `borrador` marca la anterior como no vigente e inserta una nueva (historial de cotizaciones). El año se guarda **sin FK** a la cabecera de años: si el año no existe, la cotización se guarda con sus rubros No disponible.
2. **No** escribir montos de cotización en `procedure_instance_field_values` ni en `procedure_instance_commercial`. `valor_venta` no se reemplaza.
3. Recotizar **solo** si `status = borrador`. En cualquier otro estado, `POST` de recotización responde 409 `cotizacion_solo_borrador`. `GET` del snapshot vigente funciona en todos los estados en que el trámite es consultable.
4. Al recotizar se **reconsultan** avalúo y consultas, y se relee la venta actual. Rubro incalculable = `unavailable` (“No disponible”). Total = suma de rubros `calculated`. Si el RUNT no responde o no encuentra el vehículo, no se guarda nada y la cotización anterior sigue vigente.
5. Congelar (`frozen_at`) al salir de `borrador`, y descongelar al volver, con un **trigger propio** sobre el estado del trámite. Cubre cualquier camino que cambie el estado, no solo el lifecycle.
6. Conciliación en `tramites.procedure_instance_quote_reconciliations`: solo Super Admin, solo `aprobado`, historial, `is_current` = última. Compara factura del organismo contra el rubro organismo de la cotización vigente. No edita comercial ni `field_values`. Su FK a la cotización se conserva `ON DELETE RESTRICT`: impide borrar una cotización conciliada. Borrar el trámite sí borra ambas; se comprobó en PostgreSQL 16 sobre las tablas reales.
   - **No editable:** un trigger (DDL 232) solo admite cambiar `is_current`, `updated_at`, `updated_by` y `row_version`. No impide borrar una fila a mano en la base.
   - **Misma cotización, trámite y empresa:** lo garantiza una FK compuesta. Rubro, diferencia, autor y fecha los pone el servidor; la base comprueba que diferencia = factura − rubro.
   - **Comparable:** se calcula al leer, comparando con la cotización vigente. Tras recotizar, la última conciliación sigue siendo la vigente, pero deja de ser comparable.
   - **Organismo No disponible:** no se guarda la factura y se informa. Pendiente de confirmar por el PO, porque un trámite aprobado ya no se puede recotizar.
   - **Quién la ve:** quien ve el trámite ve la factura y la diferencia vigentes; el historial y el autor, solo el Super Admin.
7. Simulador Super Admin: consulta **sin instancia**, por **placa** (no VIN), OT del RUNT, insumos de cotización; no persiste trámite ni snapshot de instancia. Matrícula sin placa no se simula.
8. Gates SOAT / SIMIT / impuesto **no se apagan**. Comparendos en la cotización solo advierten.
9. **Rubro explicable:** hay una línea por concepto. Un rubro sin monto lleva `reason_code`, un código estable. `detail` (JSON) guarda el desglose, la matriz usada y los cobros informativos sin su observación, que es texto libre, para que el snapshot no cambie si cambia el tarifario.
10. **Datos personales:** la cotización, los rubros y `detail` nunca llevan placa, VIN, documento, nombre ni número de comparendo, porque se auditan completos. Los números de comparendo van solo en `procedure_instance_quote_fines`, sin auditoría. El documento del actor **no se guarda**, y un CHECK lo impide.
11. **Concurrencia:** el cliente envía `currentQuoteId`, el id de la cotización vigente que ve. Las consultas externas van sin transacción abierta. Al guardar, una transacción corta bloquea la fila del trámite, relee estado, vigente **e insumos** (tipo, placa, VIN, organismo, propietario, venta y actores). Si algo cambió, 409 `conflicto_concurrencia` y no se guarda.
12. **Límites de uso**, en memoria, por réplica y configurables. Por trámite: 1 en curso y 10 por hora. Por usuario: 10 por minuto y 2 en curso. En curso, además: 10 por empresa y 20 por proceso. Se responde 409 `cotizacion_en_curso` o 429 `limite_cotizaciones` **antes** de llamar a un proveedor.
13. **Datos simulados:** `Cotizacion:PermitirSimulado` es `false` por omisión. Así, un RUNT marcado como simulado no cotiza (503) y unos comparendos simulados dejan el rubro No disponible. En `true`, para DEV y QA, el rubro lleva un aviso. Lo que no llega marcado depende de DH-1.
14. **Tiempos:** la cotización es síncrona, con tope de 50 s: 25 s para RUNT y 20 s para avalúo y comparendos en paralelo. El POST usa una ruta propia del gateway con 60 s; el resto de rutas conserva 30 s.
15. **Fallo cerrado:** solo se afirma «sin comparendos» si todas las fuentes aplicables respondieron. La retención usa solo el avalúo de Fasecolda, no el sugerido de otra fuente.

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
- Hay que congelar `frozen_at` al salir de borrador, con un trigger propio.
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

### Decisiones de la enmienda 1

| Tema | Elegida | Descartadas |
|---|---|---|
| Año sin cabecera | Quitar la FK y validar el rango; S | Crear el año solo: lo crea el Super Admin. Responder 422: el requisito es mostrar No disponible |
| Congelado | Trigger sobre el estado; S | En el lifecycle: omite el cambio administrativo. Llamarlo en cada escritor: el siguiente escritor puede olvidarlo |
| Token de concurrencia | `currentQuoteId`; S | `rowVersion`: cada cotización nueva empieza en 0 y dos pestañas coincidirían. Clave de idempotencia: tabla y limpieza nuevas |
| Insumos cambiados durante la consulta | Compararlos bajo el candado; S | No compararlos: guarda datos viejos. Bloquear durante la consulta: transacción abierta hasta 50 s |
| Tiempos | Síncrono con ruta de 60 s; S | Tope de 25 s con la ruta actual: muchos fallos si RUNT tarda. Trabajo asíncrono con sondeo: estado y UI nuevos; L |
| Límites de uso | En memoria; S | Contar en BD: los intentos fallidos no dejan fila. Sin límite: costo abierto |
| Datos simulados | Clave propia, `false` por omisión; S | Usar el nombre del ambiente: los tres corren como Development. Solo avisar: un valor de prueba sumaría en producción |
| Matriz y desglose | `detail` de la línea del organismo; S | Columna en la cotización: cada recotización la duplica en auditoría. Leer el tarifario vigente: el snapshot cambiaría |
| FK de conciliación | Conservar RESTRICT | CASCADE: borrar una cotización se llevaría su conciliación. NO ACTION diferible: mismo efecto, más difícil de leer |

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
- Una matrícula sin placa deja siempre el rubro comparendos No disponible: el proveedor necesita la placa.
- Con 25 s para RUNT, un proveedor principal colgado da 503 antes de que actúe el respaldo. Se acepta y se mide.
- Los límites en memoria frenan el abuso, pero no son una cuota de facturación: cada réplica cuenta aparte.

### Cambios operacionales
- `TramiteLifecycleService` no cambia: congela el trigger. No invalidar consolidado por cotizar/recotizar/conciliar.
- El trigger corre con los permisos de quien actualiza. Si se activa `FORCE ROW LEVEL SECURITY` o cambia el rol de la aplicación, hay que revisarlo: podría no actualizar ninguna fila sin avisar.
- Gateway: ruta y cluster propios para el POST de cotización, con su dirección por ambiente en el compose.
- Configuración nueva: `Cotizacion:Tiempos`, `Cotizacion:Limites` y `Cotizacion:PermitirSimulado`.
- Consultas del simulador reutilizan proveedores existentes **sin** hidratar `field_values` ni crear instancia.
- Logs: ids, códigos y duración; nunca placa, VIN ni documentos (misma regla que derivación).

## Pendiente de decisión humana

**DH-1 bloquea encender la cotización en producción**, no programarla. Lo demás tiene una regla provisional.

| # | Quién | Pregunta | Mientras tanto |
|---|---|---|---|
| P-1 | PO | Cortes y primas SOAT; si clase y tramo bastan | SOAT vencido: No disponible |
| P-2 | PO | Servicio FLIT por compañía, tipo y año | Servicio: No disponible |
| P-3 | PO | Clase canónica de siete clases RUNT (lista en ADR-0107) | Organismo y SOAT vencido: No disponible |
| P-4 | PO, criterio tributario | Retención con vendedores mixtos (natural y NIT) o por porcentaje de propiedad | Basta un vendedor natural; 1 % sobre la base completa |
| P-5 | PO | Consultar comparendos por placa siempre en Verifik, único proveedor que la admite, aunque la empresa use otra fuente: consumo y costo | Se consulta en Verifik |
| DH-1 | Líder Técnico | Confirmar que RUNT, comparendos y Fasecolda están en modo real en producción | No encender en producción |
| DH-2 | PO, responsable de datos | Cuánto se conservan los números de comparendo de cotizaciones no vigentes | Se conservan; la API nunca los devuelve |
| DH-3 | PO, responsable de datos | Si la autorización de datos vigente cubre consultar a todos los copropietarios, y al comprador en matrícula | Se consulta, como pide el requisito |
| DH-4 | PO | Si el contrato con Verifik cubre a empresas que eligieron otra fuente (P-5 visto como destinatario de datos) | Se consulta en Verifik |

## ADRs relacionados

- `ADR-0022-estados-negocio-ciclo-vida-tramite.md` — recotizar solo en `borrador`; `aprobado` final.
- `ADR-0033-subsanacion-septimo-estado-negocio-tramite.md` — subsanación reabre edición de datos; **este ADR no autoriza recotizar ahí**.
- `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` — tablas propias vs `field_values`.
- `ADR-0032-regeneracion-consolidado-tras-rechazo.md` — la cotización no forma parte del expediente derivado.
- `ADR-0027-ot-traspaso-fijado-runt-sin-cambio-manual.md` — OT de traspaso.
- `ADR-0029-avaluo-comercial-multiproveedor.md` — avalúo sugerido Fasecolda como base del 1 %.
- `ADR-0020-consultas-multiproveedor.md` — consultas normalizadas.
- `ADR-0059-estados-preasignado-asignado-matricula-inicial.md` — estados extra; recotizar sigue siendo solo `borrador`.
- ADR-0107 — tarifario que este snapshot congela (id de fila y año).

## Notas para agentes

- **Backend Agent**: motor puro `CotizadorCompania` (no `CotizadorPersonaNatural`). POST quote/requote exige `borrador`. GET quote no exige borrador ni consulta proveedores. Filtrar siempre por `tenant_id`: RLS está sin `FORCE`. Conciliar exige Super Admin + `aprobado`. No escribir FUR, mandato ni `valor_venta`.
- **Frontend Agent**: bloque en paso `fur` y tarjeta propia en detalle, separada de `TramiteDetalleComercial`. Recotizar visible solo en borrador. Ante un 409, volver a leer la cotización. Conciliar visible solo Super Admin en aprobado.
- **QA Agent**: recotizar en `entregado` → 409; GET en `aprobado` devuelve snapshot; conciliar en `borrador` → 409; `valor_venta` igual antes y después de cotizar; gates SOAT/SIMIT/impuesto siguen bloqueando radicación. Congelado por lifecycle, cambio administrativo y anulación; cambiar la venta durante la consulta → 409; dos POST simultáneos → una sola consulta RUNT; un proveedor caído nunca se muestra como «sin comparendos».
- **Security Agent**: simulador y conciliación Super Admin; los documentos de actores no se guardan en el snapshot; no loguear placa/VIN/documentos; Ley 1581 en consultas del simulador (tratamiento con finalidad de simulación, sin persistir trámite).
- **Infra Agent**: sin servicio nuevo; consultas siguen el camino actual a core-consultas. Añadir la ruta de 60 s del gateway y confirmar DH-1 antes de producción.
- **Database Agent**: RLS + `tenant_id` en quotes, lines, fines y reconciliations. Sin auditoría en fines. Máximos de monto y tamaño de `detail` con CHECK. Historial sin soft-delete de filas de conciliación (append + `is_current`).

## Referencias externas

- `docs/ado-drafts/epic-15203/analisis-para-plan-implementacion.md` §8.1
- `docs/ado-drafts/epic-15203/dictamen-fur-cotizacion.md`
- `docs/ado-drafts/epic-15203/diseno-tecnico.md`
