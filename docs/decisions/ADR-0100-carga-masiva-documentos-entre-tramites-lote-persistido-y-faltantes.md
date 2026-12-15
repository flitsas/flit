# ADR-0100: Carga masiva de documentos entre trámites — consulta de faltantes por lote, lote persistido procesado en segundo plano y reutilización sin modificar del OCR y de los adjuntos

**Fecha**: 2026-12-11
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana, regla FLIT 15), PO de la épica #14676, architecture-agent (propuesta)
**Tags**: arquitectura, backend, frontend, seguridad, habeas-data, multi-tenant, tramites, ocr, background-jobs
**Épica**: #14676 (proyecto FLIT - EVOLUTION) · Sprint 20
**Diseño completo**: `docs/design/epica-14676-diseno-tecnico.md`
**Recorrido UX**: `docs/design/epica-14676-recorrido-ux.md`
**Supersedes**: ninguno. No contradice ningún ADR Aceptado. Se apoya en ADR-0070 (motor de lotes de consolidados, Propuesto), ADR-0085 (veredicto OCR declarativo) y ADR-0090 (consumo de IA).

> Numeración: el último ADR del repo es ADR-0099 (`docs/decisions/`, sin commitear en esta rama). Se toma 0100 en `docs/decisions/`, donde viven los ADR recientes. `services/core-api/docs/adr/` quedó en 0090 y ya tiene dos números repetidos (0070 y 0087); no se agrega ahí para no abrir una tercera fuente. Si el Líder Técnico prefiere esa carpeta, es un traslado de archivo sin cambio de contenido.

## Contexto

El Gestor, el Super Admin y el OT (al cargar matrículas) necesitan cargar de una sola vez los documentos que faltan en hasta 100 trámites en borrador o subsanación, seleccionados en el listado. Hoy el único camino masivo es el del paso Requisitos del wizard (`POST /tramites/ocr/lote`), pensado para UN trámite y que **no se toca**.

Restricciones comprobadas en el código:

1. No existe una consulta única de faltantes. `GET /instances/{id}/checklist` no incluye `prenda_*` ni Cámara de Comercio/escritura, y los soportes de color y combustible son opcionales solo en la UI. Hay que componer cuatro fuentes sin modificarlas.
2. Todo adjunto debe pasar por `UploadAttachmentHandler`: es el único camino que deja bitácora (`AttachmentDocumentEventBuilder`), auto-marca el checklist, respeta «gana quien carga primero» (HU #13265) y retira el adjunto anterior del mismo tipo.
3. `AnalyzeBatchHandler` no es reutilizable como está: es síncrono, tope de 20 archivos y 32 MB, sin trámite destino, y devuelve el binario en base64. Sí son reutilizables sin cambios `IDocumentOcrAnalyzer`, `IDocumentBatchClassifier` y `IIaConsumoAmbito`.
4. El veredicto OCR (cruce de VIN, validez de tipo) hoy lo calcula el frontend (`evaluateOcr`, exportada en `useProcedureDocuments.ts`). ADR-0085 lo declara informativo: no es compuerta.
5. `FileManagerAttachmentStorage.Delete` es un no-op (ADR-0070, restricción 4): «purgar los temporales» no se cumple borrando objetos.
6. Hay una sola instancia de core-api por ambiente, sin Hangfire ni colas externas; el patrón es `BackgroundService` con `FOR UPDATE SKIP LOCKED` (ADR-0059, ADR-0070).
7. El worker corre sin JWT: el aislamiento por compañía lo pone la aplicación (RLS decorativa, convención vigente).
8. La contingencia del proveedor RUNT (Épica #14644) vive en core-consultas porque es allí donde se aplica. El OCR se ejecuta en core-api.

Decisiones del usuario que no se reabren: OCR obligatorio con el mismo OCR, y si falla no frena el lote; interruptor global de OCR encendido por defecto; hasta 100 trámites; segundo plano con avance; nada se adjunta hasta confirmar; reemplazo opcional por documento; seguridad sin revelar existencia en otras compañías.

## Decisión

**Opción B (lote persistido en `tramites`, procesado por un `BackgroundService` propio, con consulta de faltantes por lote como query separada)**, con estas piezas:

1. **Faltantes:** un `GetFaltantesDocumentalesHandler` nuevo, que recibe hasta 100 ids y compone las cuatro fuentes leyendo, sin N+1 y sin modificar ninguna.
2. **Lote:** tablas propias `tramites.carga_documentos_*` (lote, trámites del lote, archivos, auditoría) y fila única de parámetros. Los archivos se suben **uno por petición** al lote (no un multipart gigante), se guardan cifrados con una clave por lote (borrado criptográfico, mismo principio que ADR-0070) y se analizan en segundo plano con reclamo por archivo.
3. **OCR:** el worker llama `IDocumentOcrAnalyzer` (tipo conocido por el nombre) o `IDocumentBatchClassifier` (tipo desconocido, acotado a los faltantes del trámite). Guarda el JSON crudo; el veredicto (VIN con la misma `evaluateOcr` y placa con lógica propia de la carga masiva) se calcula en la revisión y se guarda en el adjunto al confirmar (ADR-0085). Si el OCR falla, el archivo queda `ocr_no_disponible` y el lote sigue.
4. **Confirmación:** segunda fase del mismo worker. Por cada archivo marcado llama a `UploadAttachmentHandler` con el `tenantId` del lote y el usuario solicitante y el veredicto OCR (parámetros opcionales aditivos).
5. **Interruptor global de OCR:** fila única en core-api (`admin.carga_documentos_ocr_settings`), editada desde Admin FLIT › Trámites, con el patrón de permiso `excluded`, motivo y auditoría de plataforma de la contingencia RUNT. Se lee con una caché de 15 s en cada archivo reclamado.
6. **Consumo de IA (ADR-0090):** se reutilizan los procesos existentes `ocr_lote` y `ocr_documento` abriendo `IIaConsumoAmbito` con placa y trámite. No se agrega proceso al catálogo (opción futura `ocr_carga_masiva`).
7. **Extensibilidad por canal:** el servicio se diseña para ser consumido después por otros canales sin construirlos ahora (ver sección «Extensibilidad por canal»).

## Alternativas consideradas

### Opción 1: Síncrono por archivo desde el frontend

El navegador pide los faltantes y, por cada archivo, llama `POST /ocr/{tipo}` y luego presign/register contra cada trámite. El estado vive en el navegador.

**Pros:**
- Cero tablas y cero worker; todo son endpoints existentes.
- El adjunto sale por el camino de siempre, incluido `OcrStatus` declarado en el registro (ADR-0085).
- Esfuerzo de backend mínimo (solo la query de faltantes).
- Sin temporales en servidor: no hay purga ni Habeas Data adicional.

**Contras:**
- Incumple la decisión 11: no hay segundo plano. Cerrar la pestaña o refrescar pierde el lote; 100 trámites con 4 a 6 archivos son del orden de 500 llamadas de IA con la sesión abierta.
- No hay tarjeta flotante con avance real ni aviso cuando la revisión esté lista, y el usuario no puede cambiar de pantalla.
- El zip habría que abrirlo en el navegador (dependencia nueva de descompresión) o subirlo y expandirlo en un endpoint síncrono con riesgo de 413 y de timeouts de nginx.
- El tope de concurrencia contra el proveedor de IA lo decide cada navegador; sin cola central no hay control de costo.

**Esfuerzo:** M
**Riesgos:** Pérdida de trabajo del usuario en el caso grande (el principal del cliente). Presión no controlada sobre el proveedor de IA.

### Opción 2: Lote persistido, archivos cifrados en el almacenamiento y worker propio por archivo (elegida)

**Pros:**
- Cumple las decisiones 4, 5, 8, 11 y 13 tal cual: segundo plano, avance, aviso, reanudación tras reinicio y resultado por archivo con el motivo exacto.
- Reutiliza un patrón ya revisado (ADR-0070: reclamo por ítem con `SKIP LOCKED`, lease, purga con borrado criptográfico, un lote activo por usuario).
- El control de concurrencia y de costo de IA queda en el servidor (`item_slots`, un lote activo por usuario).
- La revisión se puede abrir desde otro equipo o más tarde (lote persistido).
- El zip se expande en servidor con las protecciones de zip bomb, sin dependencia nueva en el frontend.

**Contras:**
- Cuatro tablas nuevas, un `BackgroundService` de análisis/confirmación y otro de purga: es la opción más grande.
- Guardar documentos de personas fuera del trámite exige retención corta, cifrado y auditoría (Ley 1581). Hay que probar la purga.
- Requiere un cambio aditivo y opcional en `UploadAttachmentInput`/`UploadAttachmentHandler` para guardar el veredicto OCR (ver «Tradeoff aceptado»).
- Un segundo patrón de lote en el repo (por archivo), distinto del de #12211.

**Esfuerzo:** L (≈ 34 a 42 SP repartidos en 3 Features).
**Riesgos:** El volumen de IA se concentra en un worker (mitigado por tope de concurrencia y por el interruptor). Error de cifrado por framing (mitigado con pruebas de ida y vuelta).

### Opción 3: Híbrido — el navegador sube a un temporal efímero y analiza por archivo, sin persistir el lote

Los archivos se suben al servidor a un área temporal con TTL (sin tablas), el análisis es una llamada síncrona por archivo disparada por el navegador y la confirmación es un endpoint síncrono que adjunta todo.

**Pros:**
- Sin tablas de lote ni worker de análisis; menos código que la Opción 2.
- Los archivos viven en servidor, así que el zip no se abre en el navegador.
- Tamaño de petición acotado (un archivo por llamada).

**Cons:**
- Sigue sin haber segundo plano real: el avance depende de la pestaña abierta (el navegador orquesta). Incumple la decisión 11 en el caso de 100 trámites.
- Sin estado persistido no hay reanudación, ni auditoría del lote, ni resultado consultable después, ni forma de aplicar «un lote activo por usuario».
- El temporal efímero sin tabla no tiene dueño verificable: la seguridad multi-tenant (decisión 12) queda en una clave de acceso y no en una fila con `tenant_id` y `requested_by_user_id`.
- La confirmación síncrona de 500 adjuntos supera el timeout razonable de una petición.

**Esfuerzo:** M
**Riesgos:** Resultado no reproducible y difícil de auditar. Se termina agregando una tabla de estado de todas formas.

### Sub-decisión A: dónde se guardan los archivos antes de confirmar

| Opción | Descripción | Veredicto |
|--------|-------------|-----------|
| A1 (elegida) | File-manager (S3) con cifrado por la aplicación (DEK por lote envuelta con Data Protection); la purga destruye la DEK | Soporta 100 × varios × 20 MB sin cargar la BD; la purga se cumple aunque `Delete` sea no-op; mismo principio que ADR-0070 |
| A2 | `bytea` en PostgreSQL | Más simple, pero hasta ~2 GB por lote en la base transaccional, con backups y vacuum afectados. Descartada |
| A3 | Disco local del contenedor | Se pierde en cada despliegue y no escala a más de una instancia. Descartada |

Como `IAttachmentStorage.SaveAsync` exige un `procedureInstanceId` y nombra el objeto por trámite, el temporal necesita un puerto propio (`ICargaDocumentosTemporales`) sobre el mismo cliente del file-manager. No se modifica `IAttachmentStorage`.

### Sub-decisión B: dónde vive el interruptor global de OCR

| Opción | Descripción | Veredicto |
|--------|-------------|-----------|
| B1 (elegida) | Fila única en core-api (`admin.carga_documentos_ocr_settings`), mismo patrón que `admin.dr_flit_settings` y que la edición de la contingencia RUNT (permiso `excluded`, motivo obligatorio, auditoría de plataforma con `TenantId = null`) | El OCR se ejecuta en core-api: la lectura es local, sin gRPC. Cambio efectivo en ≤ 15 s |
| B2 | En core-consultas vía gRPC, igual que la contingencia RUNT | Seguiría la letra del patrón, pero esa contingencia vive allí porque core-consultas aplica el proveedor. Aquí agregaría un salto de red y una dependencia de disponibilidad para leer un booleano, y sacaría del servicio equivocado un dato de Trámites |
| B3 | `appsettings`/variable de entorno | Exige despliegue para cambiar; no es operable por el Admin FLIT. Descartada |

Se sigue de la contingencia RUNT el **contrato de operación** (pantalla en Admin FLIT, permiso exclusivo del SuperAdmin con marcador `excluded`, motivo, auditoría de plataforma), no su almacenamiento.

## Tradeoff aceptado

Se acepta el costo de tablas y de un worker nuevo a cambio de lo que las otras dos opciones no dan juntas: segundo plano real con reanudación, resultado auditable, control de costo de IA en servidor y aislamiento multi-tenant verificable por fila.

Decisiones finales del usuario sobre los hallazgos de esta propuesta (2026-12-11):

1. **El veredicto OCR SÍ se guarda en el adjunto.** Se hace con un cambio **aditivo y opcional** en `UploadAttachmentInput` (`OcrStatus`, `OcrReason`, ambos `null` por defecto) y su persistencia en `UploadAttachmentHandler`, con el mismo vocabulario del registro presign/register (ADR-0085: `verified`/`rejected`/`skipped` y códigos cerrados de motivo). Con `null` el comportamiento actual no cambia. Es la **única excepción** a «no se modifica el camino de adjuntos» y exige pruebas de regresión de la carga multipart existente.
2. **El OCR de la carga masiva cruza placa y VIN.** La comparación de la placa es lógica **nueva y propia de la carga masiva** (evaluador del lote); no se modifica `evaluateOcr` ni la validación del trámite. El VIN se evalúa con la misma `evaluateOcr` por import.
3. **PDF con varios documentos:** se propone el de mayor confianza y se avisa. El recorte o división (`IPdfPageExtractor`) queda para una fase 2.
4. **Consumo de IA:** no se agrega proceso al catálogo en esta entrega (se usan `ocr_lote` y `ocr_documento`). Distinguir el gasto con `ocr_carga_masiva` queda como opción futura, con cambio de contrato.
5. **Carpeta:** el ADR permanece en `docs/decisions/` como ADR-0100.
6. **Interruptor** en Plataforma junto a la contingencia RUNT; **zip** de 200 MB por defecto, configurable; **permiso** de la carga masiva = el de adjuntar documentos (cambio aditivo en `TramitesTable`); **Sprint 20**.

## Consecuencias

### Lo que se gana
- Carga de hasta 100 trámites sin pantalla abierta, con avance y aviso.
- Un solo camino de adjuntos: bitácora, auto-marcado del checklist, «gana quien carga primero» y reemplazo funcionan igual que en el trámite.
- Aislamiento: el cruce de carpetas e IDs se hace contra el conjunto de trámites congelado al crear el lote (ya filtrado por tenant y alcance), nunca contra una búsqueda global, así que no hay oráculo de existencia entre compañías.
- Fallos de OCR no bloquean; el interruptor global corta el gasto de IA sin desplegar.

### Lo que se pierde
- Dos patrones de lote por ítem en el repo (consolidados y documentos): deuda de unificación futura.
- Datos de personas (cédulas, tarjetas) quedan hasta 24 h en almacenamiento cifrado y en `ocr_data` fuera del expediente; mitigado con retención corta, borrado criptográfico y anulación de `ocr_data`.
- Un cambio aditivo en un handler compartido y en PDN (`UploadAttachmentInput`/`UploadAttachmentHandler`), cubierto con pruebas de regresión.
- Mientras el file-manager no borre, el texto cifrado queda huérfano hasta su ciclo de vida de 30 días.

### Cambios operacionales
- DDL nuevo: 216 (parámetros e interruptor) y 217 (lote, trámites, archivos y auditoría); migración EF con `Designer.cs`.
- Dos `BackgroundService` nuevos (análisis/confirmación y purga). Una sola instancia por ambiente; correcto si se escala por el reclamo `SKIP LOCKED`.
- Permiso nuevo `carga_documentos_ocr.manage` con marcador `excluded`.
- Permiso de la carga masiva: el mismo de adjuntar documentos (sin permiso nuevo para usuarios); solo el interruptor global tiene permiso propio.
- Appsettings: tope de cuerpo de la petición del endpoint de archivos (hasta el tope de zip). Con `appsettings.Development` apuntando al bucket de PDN, las pruebas locales deben usar otro bucket o un mock.

## Extensibilidad por canal

Requisito nuevo: el servicio debe poder ser consumido más adelante por ICT/integración, un formulario aparte o un buzón de correo con trámites. **No se construyen ahora**; se dejan las costuras para no rehacer el modelo. Decisiones:

1. **Canal en el lote.** Columnas `channel` (mismos valores del catálogo `TramiteCanal` de la Épica #14296: `tramites`, `pn_web`, `pn_punto`, `integracion`, `aplicacion`; hoy solo `tramites`; ICT usaría `integracion`; correo y formulario exigirían valores nuevos en ese catálogo), `principal_type` (`usuario` | `integracion_ict` | `buzon_correo` | `formulario`) y `principal_key`. El canal lo fija el servidor según el principal autenticado, nunca lo envía el cliente.
2. **API sin dependencia de la UI.** Casos de uso en Application sin `HttpContext`; reciben un principal de canal (tipo, id, tenant y resolvedor de alcance). La UI es un cliente más. El seguimiento por polling (`GET /lotes/{id}`, `/resultado`) basta para cualquier canal.
3. **Identificación del trámite** por ID o por placa, además de «el conjunto seleccionado» de la UI, **siempre dentro del alcance del principal que llama**. Una placa con más de un trámite en alcance no se adivina: se informa `placa_ambigua`. Lo no hallado recibe el mismo texto genérico (sin oráculo entre compañías).
4. **Modo de confirmación**: `manual` (único activo) y `automatica_por_regla` (previsto: columna y valor válidos, pero el servidor responde 422 `confirmacion_automatica_no_habilitada` hasta que exista una regla aprobada). La confirmación automática, cuando exista, usará exactamente la misma fase de confirmación del worker.
5. **Idempotencia por envío**: `idempotency_key` (cabecera `Idempotency-Key`) con índice único por `(tenant_id, idempotency_key)` y huella del contenido (`request_hash`). Repetir la clave con el mismo contenido devuelve el lote existente; con contenido distinto, 409 `idempotencia_conflicto`.
6. **Resultado**: consulta (`GET /resultado`) y un punto de extensión `ICargaDocumentosResultadoNotifier` (por defecto no-op) invocado al finalizar el lote con el evento `carga_documentos.lote_finalizado`. Un webhook o un correo serían implementaciones futuras, sin tocar el motor.
7. **Autenticación por principal de canal:** hoy solo el usuario del JWT. Una integración ICT o un buzón se autenticarán con su propio principal (credencial de integración o remitente verificado) cuyo alcance de trámites y de compañía lo resuelve el mismo `ICargaDocumentosVisibilidad`. El lote activo por usuario pasa a ser **un lote activo por principal**.

Tradeoff: se agregan seis columnas y una interfaz sin uso hoy a cambio de no migrar una tabla viva cuando llegue el primer canal; no se agrega ningún endpoint ni lógica de canal adicional.

## Adenda — lote de licencias de tránsito del OT (HU #15066, Épica #14676)

El estado del ADR sigue **Propuesto**. Esta adenda registra cómo se procesa el lote de **licencias de tránsito del OT** sin duplicar el motor.

**Decisión: un discriminador `kind` sobre el mismo lote, no tablas ni worker nuevos.**

- **DDL 220** (`220-Epica14676-carga-licencias-ot.sql`, migración `20261214110000_Epica14676_CargaLicenciasOt`, atributos inline, `Down` seguro): `carga_documentos_batches.kind text NOT NULL DEFAULT 'documentos'` con CHECK (`documentos` | `licencias_ot`) y `carga_documentos_files.assign_source text NULL` (con qué se asignó el archivo: `nombre_id`, `nombre_placa`, `nombre_vin`, `ocr_placa`, `ocr_vin`, `fila`). Aditiva e idempotente; no cambia el índice `uq_cd_batches_active_per_principal`, así que una persona sigue con **una** carga en curso de cualquier tipo. Los lotes existentes quedan `documentos`.
- Se reutilizan sin cambios la subida cifrada con DEK por lote, el worker (`CargaDocumentosProcessor`: reclamo, lease, intentos), los estados, la purga por retención/inactividad, la auditoría, «Ver» (apertura descifrada sin caché) y los handlers de iniciar, cancelar, reintentar y consulta del lote. Se ramifican por `kind`: la creación, la restricción de la subida (solo PDF `%PDF-`), el análisis, la revisión/decisiones, la confirmación/adjuntado y el resultado. Los handlers de documentos responden `lote_no_encontrado` para un lote de licencias y viceversa.
- **Rutas** propias bajo `/api/v1/admin/ot/licencias/lotes` (no bajo `carga-documentos`): la autorización de adjuntar una LT es `OtModulePolicy` (sin `tramites.create`), el tenant sale del claim y el Super Admin opera un organismo con `?transitOfficeId`, como los consolidados OT. Un OT con Quipux recibe 403 `QUIPUX_READONLY` al crear y al confirmar, y se revalida por archivo en el worker.
- **Asignación** solo contra los trámites del lote: ID, placa o VIN como token completo del nombre del archivo (ID, luego placa, luego VIN; ambigüedad ⇒ ninguna); si no, la placa y luego el VIN que lea el OCR; si nada coincide, queda sin asignar y se elige en la revisión entre los trámites del lote.
- **OCR** por archivo con el mismo servicio y prompt de la LT individual (`tarjeta_propiedad`, sin modificarlo), respetando el interruptor global. Es declarativo: caído o apagado no detiene el lote ni desmarca. Otro vehículo ⇒ `otro_vehiculo`; no parece LT ⇒ `no_es_licencia` (ambos desmarcados). En `ocr_data` se guarda el JSON completo del OCR (PII alta: propietario, documento) más `_veredicto.lt` (placa y VIN leídos y si parece LT), porque el adjuntado lo necesita ya calculado. Cuando el archivo queda en estado terminal en la confirmación (adjuntado, omitido o fallido no reintentable) el repositorio deja solo `_veredicto`; el resto lo anula la purga. `AdjuntarLicenciaTransitoHandler` guarda el OCR únicamente donde ya lo hace la LT individual (cotejo en el adjunto y la bitácora), sin cambios.
- **Reglas de la revisión** (orden): error de análisis, `sin_tramite`, `estado_invalido`, `repetida`, `no_es_licencia`, `otro_vehiculo`, `ya_cargado`. Dos archivos para el mismo trámite ⇒ ambos `repetida` y desmarcados; marcar uno desmarca a los demás del mismo trámite (regla del servidor) y dos marcados en una misma petición es 400 `decision_no_marcable`. Una LT vigente de cualquier origen (OT, compañía, FLITO) es reemplazable; marcar un «ya tiene una» implica reemplazarla.
- **Confirmar** adjunta cada LT marcada reusando `AdjuntarLicenciaTransitoHandler` dentro del scope RLS del tenant cliente del trámite, pasando el OCR ya calculado como `ocrPrecomputado` (con OCR sin lectura va un objeto vacío, nunca `null`, para no volver a llamar al proveedor). **Nunca cambia el estado de ningún trámite.** Antes de adjuntar revalida con el estado de ese momento (Quipux, acceso, Entregado/Aprobado, LT nueva que nadie decidió reemplazar) y reporta por archivo el motivo (`quipux_solo_lectura`, `estado_invalido`, `tramite_no_disponible`, `ya_cargado`).
- Tope de 100 trámites por lote (el menor entre el tope configurado y 100).

## ADRs relacionados

- ADR-0070 (motor de lotes de consolidados) — patrón de reclamo por ítem, DEK por lote y purga que se replica sin modificar.
- ADR-0085 — veredicto OCR declarativo, no compuerta: sostiene que el veredicto lo calcule el frontend y que un OCR caído no bloquee.
- ADR-0090 — registro de consumo de IA: se reusan `ocr_lote` y `ocr_documento`.
- ADR-0059 — estándar de procesos automáticos periódicos.
- ADR-0099 — alcance OT con modo «excepto reservados»: el cruce de visibilidad debe respetarlo (el filtro es el mismo del listado).
- Épica #14644 (contingencia RUNT) — patrón de operación del interruptor.
- Épica #14296 (canal del trámite) — catálogo de canales al que se alinea `channel`.

## Notas para agentes

- **Database Agent**: materializar DDL 216 y 217 según `checklist-validacion-schema.md`; migración EF con `Designer.cs` o atributos `[DbContext]`/`[Migration]` inline. Sin `trg_audit_log` en la tabla de lotes (guarda `dek_wrapped`).
- **Backend Agent**: única modificación permitida a lo existente: `UploadAttachmentInput` y `UploadAttachmentHandler` con `OcrStatus`/`OcrReason` opcionales (default `null`, sin cambio de comportamiento, con pruebas de regresión). No modificar `AnalyzeBatchHandler`, `AttachmentRules`, `ChecklistQuery`, `PrendaDecision`, `ChecklistMatrixCompleteness` ni `CamaraComercioRequirementResolver`; solo consumirlos. Lista exacta en el diseño.
- **Frontend Agent**: nombres con prefijo `CargaDocumentos…`; no tocar los componentes listados en «NO se toca». Reusar `evaluateOcr` por import.
- **QA Agent**: casos de aislamiento entre compañías, OCR caído, interruptor apagado, reemplazo, FLITO primero, estado fuera de edición, purga y zip hostil.
- **Security Agent**: revisar cifrado por lote, zip bomb, oráculo de existencia, retención de `ocr_data`, y que ningún log lleve nombres de archivo ni contenido OCR.
- **Infra Agent**: tope de cuerpo (`client_max_body_size`/`MaxRequestBodySize`) para el endpoint de archivos y el zip; bucket de pruebas distinto al de PDN en local.

## Referencias externas

- Ley 1581 de 2012 (Habeas Data): finalidad y retención mínima de datos personales.
- ZIP bomb: OWASP File Upload Cheat Sheet (límites por entrada, por total y por número de entradas).
