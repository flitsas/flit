# F3 · [ trámites ] Procesamiento y confirmación del lote

Épica #14676. Tag `DOR`. Sprint: siguiente al activo. AssignedTo: Willyn Londoño Calle. 7 HUs · 31 SP.

## OBJETIVO
Analizar en segundo plano los archivos de un lote (tipo y OCR), dejar una revisión lista y, solo tras confirmarla, adjuntar los documentos por el mismo camino que usa el trámite, con un resultado exacto.

## DESCRIPTION
Un worker procesa cada archivo: propone el tipo (nombre sugerido → OCR → manual en revisión), corre el OCR existente sin modificarlo cuando el interruptor global está encendido, tolera fallos por archivo y detecta conflictos. La confirmación adjunta usando `UploadAttachmentHandler` (bitácora e invalidación del consolidado) y nunca escribe directo a BD. Se amplía el ADR de F1 con el procesamiento en segundo plano (referencia ADR-0070).

## CRITERIOS FUNCIONALES
- El procesamiento no bloquea al usuario y expone avance.
- Nada se adjunta hasta confirmar la revisión.
- El OCR es el mismo servicio del trámite; en la carga masiva compara **placa y VIN** (lógica nueva de la carga masiva, sin tocar la validación actual del trámite) y su veredicto se guarda en el adjunto (HU 3.7); si falla, el archivo sigue con «OCR no disponible».
- Un PDF con varios documentos toma el de mayor confianza y avisa «parece traer varios documentos»; dividirlo por documento/placa es fase 2 (fuera de alcance).
- Servicio agnóstico del canal: confirmación manual (UI) o automática por regla (prevista, no activada), resultado consultable y notificable por canal.
- Documento ya cargado: opción C. «Gana quien carga primero» (HU #13265) nunca se reemplaza; `otro` y `anexos_generales` se agregan.
- Resultado por trámite y por archivo con el motivo exacto y lo que sigue faltando.

---

## HU 3.1 · [BACKEND] Worker del lote: clasificación y detección de conflictos
**Capa:** BACKEND. **SP:** 5. **Dependencias:** 2.2, 1.2.

**Como** usuario **quiero** que el sistema ubique cada archivo en su trámite y tipo **para** revisar solo lo dudoso.

**AC**
```gherkin
Escenario: Tipo por nombre sugerido
  Dado un archivo "soat.pdf" en un trámite que falta SOAT
  Cuando el worker lo procesa
  Entonces propone tipo SOAT con fuente "nombre" y queda marcado por defecto

Escenario: Tipo desconocido
  Dado "scan01.pdf" sin tipo reconocible
  Entonces queda "sin asignar" y desmarcado, con los tipos que le faltan a ese trámite como únicas opciones

Escenario: Tipo que el trámite no necesita
  Dado un archivo cuyo tipo no figura entre los faltantes del trámite
  Entonces queda desmarcado con motivo "el trámite no lo necesita"

Escenario: Documento ya cargado
  Dado un trámite que ya tiene Liquidación de impuesto
  Entonces el archivo de ese tipo queda desmarcado con estado "ya cargado" (opción C)

Escenario: Carpeta no seleccionada
  Dado un ítem sin trámite
  Entonces queda "sin asignar" y solo ofrece asignarse a un trámite seleccionado

Escenario: Prenda sin decisión
  Dado un archivo de prenda en un trámite sin decisión vigente
  Entonces no se adjuntará: queda desmarcado con motivo "falta la decisión de prenda en el trámite"

Escenario: Estado cambió durante el proceso
  Dado un trámite que pasó a Radicado mientras tanto
  Entonces sus ítems quedan bloqueados con motivo "estado no editable"

Escenario: Fallo de un archivo
  Dado un archivo corrupto
  Entonces ese ítem queda "con error" con motivo exacto y el lote continúa

Escenario: Reintento del worker
  Cuando el worker se reinicia a mitad del lote
  Entonces retoma sin duplicar ítems ni reprocesar los terminados

Escenario: Aislamiento
  Entonces el worker opera siempre dentro del tenant del lote
```
**NFR:** concurrencia acotada por lote y por tenant; avance persistido para consulta; sin N+1 al cruzar faltantes (una carga por lote); ADR ampliado en `Propuesto`.
**Manual:** N/A — proceso interno.

---

## HU 3.2 · [BACKEND] OCR reusado en el lote con tolerancia a fallos
**Capa:** BACKEND. **SP:** 5. **Dependencias:** 3.1, 4.1.

**Como** usuario **quiero** que cada archivo pase por el mismo OCR del trámite **para** validar placa y VIN y extraer datos sin trabajo extra.

**AC**
```gherkin
Escenario: OCR coincide
  Dado OCR encendido y un documento cuya placa coincide con la del trámite
  Entonces el ítem queda "OCR válido", marcado, con los campos extraídos y un veredicto listo para guardarse en el adjunto

Escenario: OCR no coincide por placa
  Dado un documento con placa de otro vehículo
  Entonces queda "no coincide" y desmarcado

Escenario: Comparación de VIN
  Dado un documento que trae VIN
  Cuando el VIN no coincide con el del trámite
  Entonces queda "no coincide" y desmarcado con motivo "el VIN del documento es X, no Y"
  Y si placa y VIN coinciden queda "OCR válido"

Escenario: Lógica propia de la carga masiva
  Entonces la comparación placa+VIN vive en la carga masiva y la validación de placa/VIN del OCR dentro del trámite no cambia (pruebas de regresión del trámite en verde)

Escenario: PDF con varios documentos
  Dado un PDF que parece traer varios documentos
  Entonces se toma el documento de mayor confianza, el ítem avisa «parece traer varios documentos» y queda desmarcado por defecto
  Y dividir el PDF por documento o placa queda fuera de alcance (fase 2)

Escenario: Tipo propuesto por OCR
  Dado un archivo sin tipo por nombre y OCR encendido
  Cuando el OCR reconoce el tipo
  Entonces propone ese tipo con fuente "ocr"

Escenario: OCR falla
  Dado un error o timeout del proveedor de OCR
  Entonces el archivo sigue con «OCR no disponible», conserva su tipo por nombre y se puede cargar
  Y el lote no se detiene ni se marca fallido

Escenario: OCR apagado
  Dado el interruptor global apagado al crear el lote
  Entonces ningún archivo se envía al OCR, el tipo sale del nombre o del selector y el ítem indica «OCR apagado»

Escenario: Tipo sin prompt OCR
  Dado prenda_solicitud (u otro tipo sin prompt)
  Entonces se carga sin validación y se indica «Sin OCR»

Escenario: Consumo IA
  Entonces cada llamada se registra igual que en el trámite (ADR-0090)

Escenario: Interruptor cambia a mitad del lote
  Entonces el lote usa el valor vigente al crearse (ocr_aplicado)
```
**NFR:** reutiliza el servicio OCR de adjuntos (ADR-0085) sin modificarlo (la comparación placa+VIN es lógica nueva encima, no un cambio al servicio) ni tocar `AnalyzeBatchHandler`/`/ocr/lote`; tiempo máximo por archivo; reintento acotado.
**Manual:** N/A — sin pantalla propia.

---

## HU 3.3 · [BACKEND] Consulta de avance y de revisión del lote, y cancelación
**Capa:** BACKEND. **SP:** 5. **Dependencias:** 3.1.

**Como** frontend **quiero** consultar el avance y la revisión del lote **para** mostrar la tarjeta y la ventana de revisión.

**AC**
```gherkin
Escenario: Avance
  Dado un lote en proceso con 40 de 100 archivos analizados
  Cuando consulto su estado
  Entonces recibo estado "procesando", procesados 40 y total 100

Escenario: Revisión lista
  Dado un lote terminado
  Entonces recibo la revisión agrupada por trámite con cada ítem: tipo propuesto y fuente, veredicto OCR, marcado por defecto, conflicto, motivo y opciones de tipo o de trámite permitidas

Escenario: Marcado por defecto
  Entonces vienen marcados los que llenan un faltante y pasan OCR (o no tienen OCR); vienen desmarcados los que no coinciden, los ya cargados, los sin asignar y los de prenda sin decisión

Escenario: Guardar decisiones de revisión
  Cuando el usuario asigna un tipo o un trámite
  Entonces solo se aceptan opciones válidas (faltantes de ese trámite, trámites seleccionados) y otras reciben 400

Escenario: Lote ajeno
  Cuando otro usuario o tenant consulta
  Entonces recibe 404

Escenario: Cancelar
  Cuando cancelo antes de confirmar
  Entonces el lote queda cancelado, no se adjunta nada y se programa la limpieza

Escenario: Consulta por canal
  Entonces el estado y la revisión se consultan por la API con la identidad del canal que creó el lote, y otro canal o identidad recibe 404

Escenario: Lote activo del usuario
  Cuando consulto mi lote activo
  Entonces recupero su estado aunque haya cerrado la ventana
```
**NFR:** consulta sin N+1 con 100 trámites; polling liviano (campos mínimos de avance).
**Manual:** N/A — contrato interno; el contrato OpenAPI se actualiza en esta HU.

---

## HU 3.4 · [BACKEND] Confirmación del lote: adjuntar por el camino del trámite
**Capa:** BACKEND. **SP:** 5. **Dependencias:** 3.3, 3.7.

**Como** usuario **quiero** confirmar la revisión **para** que los documentos marcados queden en sus trámites como si los hubiera cargado dentro de cada uno.

**AC**
```gherkin
Escenario: Adjuntar lo marcado
  Dado una revisión con 7 ítems marcados válidos
  Cuando confirmo
  Entonces cada uno se adjunta mediante UploadAttachmentHandler
  Y queda la bitácora (AttachmentDocumentEventBuilder), el veredicto OCR y la invalidación del consolidado

Escenario: Veredicto OCR guardado en el adjunto
  Dado un ítem con veredicto OCR (válido, no coincide o no disponible) y su motivo
  Cuando se adjunta
  Entonces el adjunto queda con OcrStatus y OcrReason mediante el cambio opcional de la HU 3.7

Escenario: Modo de confirmación manual
  Dado un lote de modo "manual"
  Entonces solo se adjunta tras la confirmación explícita de la revisión por el usuario

Escenario: Modo automático por regla (previsto, no activado)
  Dado un lote de modo "automatica_por_regla"
  Entonces hoy se rechaza con 400 y mensaje claro porque el modo no está activado
  Y el diseño deja la regla definida: cargar solo lo que pase OCR y no tenga conflicto, y dejar el resto pendiente de revisión

Escenario: Lo desmarcado no se adjunta
  Entonces los desmarcados no se adjuntan y figuran en el resultado con su motivo

Escenario: Idempotencia
  Cuando confirmo dos veces el mismo lote (doble clic o reintento)
  Entonces la segunda no duplica adjuntos y devuelve el mismo resultado

Escenario: Estado no editable al confirmar
  Dado un trámite que pasó a Radicado
  Entonces sus ítems fallan con 409 not_draft traducido a motivo claro y el resto sigue

Escenario: Gate FLITO
  Dado un trámite con 409 BlockedCode
  Entonces sus ítems quedan no cargados con el motivo del gate

Escenario: Prenda sin decisión
  Entonces el documento de prenda no se adjunta aunque alguien lo haya marcado manualmente

Escenario: Fallo parcial
  Dado que 2 de 10 adjuntos fallan por error del almacenamiento
  Entonces los 8 restantes quedan cargados, los 2 figuran con motivo y se pueden reintentar

Escenario: Trámite no visible
  Dado un ítem asignado a un trámite que el usuario ya no ve
  Entonces no se adjunta y el motivo no revela su existencia

Escenario: Sin escritura directa a BD
  Entonces ninguna ruta del lote escribe en ProcedureInstanceAttachment fuera del handler existente
```
**NFR:** concurrencia por trámite sin bloqueos largos; la confirmación recibe el modo y la identidad del canal como parámetros (sin depender de la UI); prueba de 100 trámites; bucket de pruebas distinto al de PDN.
**Manual:** N/A — sin pantalla propia.

---

## HU 3.5 · [BACKEND] Reemplazo (opción C), «gana quien carga primero» y bolsas
**Capa:** BACKEND. **SP:** 5. **Dependencias:** 3.4.

**Como** usuario **quiero** decidir cuáles documentos ya cargados se reemplazan **para** no perder lo bueno por accidente.

**AC**
```gherkin
Escenario: Reemplazo explícito
  Dado un ítem de un tipo ya cargado, marcado explícitamente para reemplazar
  Cuando confirmo
  Entonces el documento anterior se reemplaza por el nuevo con bitácora

Escenario: Sin marca no reemplaza
  Dado un ítem de tipo ya cargado sin marca
  Entonces no se reemplaza y el resultado dice "ya estaba cargado"

Escenario: Reemplazar en todos
  Cuando uso «Reemplazar en todos»
  Entonces todos los ítems en conflicto quedan marcados y se reemplazan al confirmar

Escenario: Gana quien carga primero
  Dado un tipo protegido por la regla de HU #13265
  Entonces nunca se reemplaza, aunque esté marcado, y el motivo lo dice

Escenario: Bolsas
  Dado archivos de tipo otro o anexos_generales
  Entonces se agregan sin reemplazar y sin conflicto

Escenario: Tipos múltiples
  Dado un tipo de TiposMultiples
  Entonces se agrega como un adjunto más, no reemplaza

Escenario: Carrera con otro usuario
  Dado que otro usuario cargó ese tipo mientras revisaba
  Entonces se trata como conflicto: no reemplaza salvo marca explícita sobre lo vigente al confirmar, y el resultado lo indica
```
**NFR:** verificación del estado vigente en el momento de adjuntar; sin N+1.
**Manual:** N/A — la interacción se documenta en 5.6.

---

## HU 3.6 · [BACKEND] Resultado del lote: por trámite, por archivo y lo que sigue faltando
**Capa:** BACKEND. **SP:** 3. **Dependencias:** 3.4.

**Como** usuario **quiero** un resultado exacto **para** saber qué entró, qué no y por qué, y qué le falta a cada trámite.

**AC**
```gherkin
Escenario: Totales
  Dado un lote confirmado
  Entonces el resultado trae cargados, no cargados y trámites

Escenario: Motivo exacto por archivo
  Entonces cada archivo no cargado trae un motivo de un catálogo cerrado (no coincide, ya estaba cargado, sin tipo, trámite no seleccionado, estado no editable, falta decisión de prenda, bloqueo FLITO, error de almacenamiento, desmarcado por el usuario)

Escenario: Faltantes restantes
  Entonces por trámite informa lo que le sigue faltando (recalculado con la consulta de 1.1) o "Completo"

Escenario: Pendientes del trámite
  Dado un trámite con prenda cuyo acreedor no viene en el archivo
  Entonces el resultado dice «se completa en el trámite»

Escenario: Lote ajeno
  Entonces responde 404

Escenario: Persistencia
  Entonces el resultado se puede consultar de nuevo mientras el lote no expire

Escenario: Consultable y notificable por canal
  Entonces el resultado se consulta por API con la identidad del canal que creó el lote
  Y al terminar se emite un evento de lote terminado que el canal puede usar para notificar (la tarjeta del listado lo usa; otros canales futuros se suscriben sin cambios)
```
**NFR:** sin N+1 (recalculo por lote).
**Manual:** N/A — la pantalla se documenta en 5.7.

---

## HU 3.7 · [BACKEND] Veredicto OCR opcional en la carga de adjuntos (cambio aditivo)
**Capa:** BACKEND. **SP:** 3. **Dependencias:** ninguna (ola 0). Es la única modificación a `UploadAttachmentHandler`/`UploadAttachmentInput` y es aditiva.

**Como** equipo técnico **quiero** que `UploadAttachmentInput` acepte `OcrStatus` y `OcrReason` opcionales **para** que el veredicto OCR del lote quede guardado en el adjunto, igual que si se hubiera cargado dentro del trámite.

**AC**
```gherkin
Escenario: Sin los campos nuevos
  Dado una carga de adjunto existente que no envía OcrStatus ni OcrReason
  Entonces el comportamiento, el resultado y el OCR informativo son idénticos a hoy

Escenario: Con veredicto
  Dado una carga que envía OcrStatus "valid" y OcrReason
  Entonces el adjunto guarda ambos valores y los expone donde hoy se expone el veredicto OCR

Escenario: Valores inválidos
  Cuando OcrStatus no pertenece al catálogo (válido, no coincide, no disponible, apagado, sin OCR)
  Entonces recibo 400 con mensaje claro

Escenario: No se confía en el cliente externo
  Dado una carga hecha por el endpoint público del trámite (no por el lote)
  Entonces OcrStatus y OcrReason enviados por el cliente se ignoran; solo el servicio de lote, por el camino interno, puede fijarlos

Escenario: Bitácora e invalidación
  Entonces la bitácora (AttachmentDocumentEventBuilder) y la invalidación del consolidado siguen igual

Escenario: Regresión
  Entonces las pruebas existentes de adjuntos pasan sin cambios y se agregan pruebas de regresión del camino sin los campos nuevos
```
**NFR:** cambio estrictamente aditivo y opcional; sin migración si el adjunto ya guarda el veredicto (si no, coordinar con HU 2.1).
**Manual:** N/A — sin cambio visible.

