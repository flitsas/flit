# Épica #14676 · [trámites] Carga masiva de documentos — descomposición (BORRADOR LOCAL)

Proyecto ADO: FLIT - EVOLUTION. Modo B del tech-lead-agent, 2026-12-11. **Nada se ha creado ni modificado en ADO.**
Fuentes: `epica-14676-contexto.md` (decisiones finales) y el prototipo `art14676-proceso/index.html`.
AssignedTo de todo: Willyn Londoño Calle. Story Points Fibonacci; ninguna HU supera 8.

## Mapa Épica → Features → HUs

| Feature | Archivo | HUs | SP |
|---|---|---|---|
| F1 Faltantes documentales por lote | `F1-faltantes-por-lote.md` | 1.1 consulta (8) · 1.2 endpoint+contrato, ID o placa (5) · 1.3 visibilidad y elegibilidad por canal (3) | 16 |
| F2 Recepción del lote y plantilla zip | `F2-recepcion-lote-plantilla.md` | 2.1 schema con canal e idempotencia (3) · 2.2 recepción por API (8) · 2.3 plantilla (3) · 2.4 limpieza (3) | 17 |
| F3 Procesamiento y confirmación del lote | `F3-procesamiento-confirmacion.md` | 3.1 worker/clasificación (5) · 3.2 OCR reusado, placa+VIN (5) · 3.3 avance y revisión (5) · 3.4 confirmación manual/automática (5) · 3.5 reemplazo y reglas (5) · 3.6 resultado (3) · 3.7 veredicto OCR en el adjunto (3) | 31 |
| F4 Interruptor global de OCR y límite de zip | `F4-interruptor-ocr.md` | 4.1 backend en Plataforma (5) · 4.2 pantalla de Plataforma (3) | 8 |
| F5 Experiencia en el listado | `F5-experiencia-listado.md` | 5.1 inicio, permiso y ventana (5) · 5.2 por trámite (5) · 5.3 zip (3) · 5.4 tarjeta de avance (5) · 5.5 revisión (8) · 5.6 conflictos y avisos (3) · 5.7 resultado (3) · 5.8 verificación por rol (3) | 35 |

**Total: 5 Features, 24 HUs, 107 SP** (antes 23 HUs y 96 SP; +3 por la HU 3.7, +3 en F4, +3 en 2.2, +2 en 5.1). Ningún Feature pasa de 8 HUs ni de 40 SP (regla). Se partió la sugerencia original de F2 en dos (recepción vs. procesamiento/confirmación) porque juntas sumaban 10 HUs y 42 SP.

### Decisiones de estructura (criterio del Tech Lead)
- Interruptor de OCR con Feature propio (F4): es configuración global de Admin FLIT/Trámites, otra pantalla y otro rol, y bloquea poco (el worker lo lee con encendido por defecto si no existe valor).
- Seguridad/permisos no es Feature aparte: la HU 1.3 centraliza «trámites visibles y elegibles» (tenant, alcance de clientes OT, compañía elegida por Super Admin, estado `PermiteEdicionDatos`) y TODA consulta/lote la usa; la HU 5.8 verifica los 3 enfoques de rol de punta a punta.
- Datos: una HU `[DATOS]` (2.1, database-agent) antes de las HUs que persisten lotes.
- ADR: se crea en estado `Propuesto` dentro de la HU 1.1 (arquitectura de faltantes) y se amplía en la 3.1 (procesamiento en segundo plano). Lo acepta solo el Líder Técnico humano.
- Reuso sin modificar (declarado): `UploadAttachmentHandler`/`AttachmentDocumentEventBuilder`, OCR de adjuntos (ADR-0085), registro de consumo IA (ADR-0090), `ChecklistMatrixCompleteness`, `PrendaDecision.DocTipoFor`, `PrendaGate`, `CamaraComercioRequirementResolver`, `BarraSeleccionLote`/`useSeleccionLote`, `LoteDescargaTracker`, `Cargador`/`VehicleLoader` de @flit/ui, patrón de lotes ADR-0070 (solo como referencia). **Excepciones aditivas declaradas (decisión final del usuario):** (1) `UploadAttachmentInput`/`UploadAttachmentHandler` aceptan `OcrStatus`/`OcrReason` opcionales, sin cambio para lo existente y con pruebas de regresión (HU 3.7); (2) `TramitesTable` del listado muestra casillas y botón con el permiso de adjuntar documentos, cambio aditivo con regresión (HU 5.1). La validación de placa/VIN del OCR dentro del trámite NO se modifica: la comparación placa+VIN de la carga masiva es lógica nueva.
- **No se toca:** `DocumentChecklist`, `BatchDropzone`, `BatchReviewPanel`, `useProcedureBatchUpload`, `AnalyzeBatchHandler`, `POST /tramites/ocr/lote`, `BulkTramites`/`CargaMasivaModal`, descarga masiva de consolidados, Convenio, preferencias de documentos, `PrendaForm`, `VehicleTransformationsCard`, `ActorsForm`.

## Dependencias y olas (qué se puede paralelizar)

```
Ola 0 (arranque, en paralelo):  1.1 · 1.3 · 2.1 · 3.7 · 4.1
Ola 1 (en paralelo):            1.2 (1.1,1.3) · 2.2 (2.1,1.3,4.1) · 4.2 (4.1) · 5.1 (solo UI, sin backend)
Ola 2 (en paralelo):            2.3 (1.2) · 3.1 (2.2,1.2) · 5.2 (1.2, 5.1) · 5.3 (2.3, 5.1) · 2.4 (2.1)
Ola 3 (en paralelo):            3.2 (3.1,4.1) · 3.3 (3.1) · 5.4 (3.3)
Ola 4 (en paralelo):            3.4 (3.3, 3.7) · 5.5 (3.3, 5.4)
Ola 5 (en paralelo):            3.5 (3.4) · 5.6 (5.5, 3.5) · 5.7 (3.4)
Ola 6:                          3.6 (3.4) · 5.8 (todo lo anterior)
```
Carriles sugeridos: backend (F1→F2→F3) y frontend (F5) corren juntos desde la ola 1 usando el contrato OpenAPI de la 1.2 y de la 3.3 como puente (el frontend puede avanzar con mocks del contrato). F4 es independiente. Ramas: una por Feature, un commit por HU.

## Sprint
**Decisión final del usuario: Sprint 20 para todo** (Features y HUs), el siguiente al activo (Sprint 19). La Épica #14676 sigue en Sprint 19; no se mueve sin instrucción. No se registra nada en ADO hasta el «sí» del usuario.

## Estado DoR por Feature (a registrar)
HUs sin cambio de puntos: 1.1, 1.2, 1.3, 2.1, 2.3, 2.4, 3.1, 3.2, 3.3, 3.4, 3.5, 3.6, 5.2 a 5.8. Con cambio: 2.2 (5→8), 4.1 (3→5), 4.2 (2→3), 5.1 (3→5), y HU nueva 3.7 (3).

Tag `DOR` obligatorio antes de Active; HU con `Custom.Refinement = "True"` (picklist string) y Story Points. Sin marcadores de pendiente en ninguna HU (verificado). Crear en ADO las HUs de TODOS los Features antes de codificar.

## Constancia transversal de NFR (aplica a toda HU; cada HU repite lo específico)
- Rendimiento: lote de 100 trámites, consultas por lote (sin N+1: máximo un número constante de consultas, no proporcional a los trámites); respuestas de lectura < 2 s con 100 trámites.
- Accesibilidad WCAG AA en toda HU de UI: foco visible, áreas táctiles ≥ 44 px, `aria-live` en avance, `prefers-reduced-motion`, no depender solo del color.
- Indicador de carga: siempre el cargador del carrito de FLIT 2 (`Cargador`/`VehicleLoader`), nunca spinner genérico.
- Seguridad: tenant en backend, RLS en tablas nuevas, nunca revelar que un ID/placa existe en otra compañía (misma respuesta que «no encontrado»).
- UI: modal normal (no lateral), tablas con el modelo de Trámites, textos cortos.

## Decisiones finales del usuario incorporadas
1. Veredicto OCR se guarda en el adjunto (HU 3.7, aditivo). 2. OCR compara placa y VIN (HU 3.2). 3. Interruptor en **Plataforma**, solo Super Admin, con motivo y auditoría (F4). 4. Permiso de adjuntar documentos reutilizado; cambio aditivo en `TramitesTable` (HU 5.1). 5. Zip 200 MB por defecto, configurable por Super Admin (F4/HU 2.2). 6. Sprint 20. 7. PDF con varios documentos: toma el de mayor confianza y avisa; dividir es fase 2. 8. Servicio agnóstico del canal (ver abajo).

## Servicio agnóstico del canal (puerta abierta, sin construir canales)
Reflejado en AC de HUs existentes, sin Features nuevos: 1.2 (ID o placa, sin UI), 1.3 (identidad y alcance por canal), 2.1 (canal/origen alineado con la Épica #14296, modo de confirmación, clave de idempotencia con unicidad), 2.2 (API sin UI, ID o placa, idempotencia por envío, canal registrado), 3.3 y 3.6 (consulta y evento de lote terminado por identidad del canal), 3.4 (modo manual; modo «automática por regla» previsto y rechazado con 400 mientras no se active).

## Fuera de alcance
- Los canales en sí: ICT/integración, formulario aparte y correo con trámites (solo queda la puerta abierta).
- Activar la confirmación automática por regla.
- Dividir un PDF con varios documentos o placas (fase 2).
- Aviso por correo de «revisión lista».

## Preguntas del PO (Andrés): quedan con la propuesta del equipo
Se asumen como propuestas vigentes salvo que Andrés indique otra cosa; no bloquean el registro:
1. Cómo llegan los archivos: solo subida desde el navegador (listado); otros canales, fuera de alcance. 2. PDF consolidado: primera entrega toma el de mayor confianza y avisa; división en fase 2. 3. Zip: 200 MB por defecto, configurable (resuelto por el usuario; antes 500). 4. Retención de temporales: 7 días sin actividad o al cancelar. 5. Un lote activo por usuario. 6. Aviso de revisión lista solo dentro de FLIT, sin correo. 7. Permiso: el de adjuntar documentos (resuelto por el usuario). 8. Prenda sin decisión: no se ofrece y se avisa (Bug #13240). 9. Sprint 20 (resuelto por el usuario).

## Riesgos
| # | Riesgo | Mitigación |
|---|---|---|
| R1 | `prenda_*` subido sin decisión vigente se borra en el siguiente PUT /prenda (Bug #13240) | Solo se ofrece prenda con decisión; AC en 1.1 y 3.4 |
| R2 | Costo/latencia del OCR con 100 trámites × varios archivos y consumo IA (ADR-0090) | Procesamiento en segundo plano con concurrencia acotada; interruptor global; registro de consumo reusado |
| R3 | Límite de cuerpo 32 MB de `/ocr/lote` y proxy (posible 413), y zip de hasta 200 MB | Esta épica NO usa `/ocr/lote`; recepción en streaming con límite propio (200 MB configurable) y ajuste de proxy documentado en el ADR |
| R11 | Cambios aditivos en `UploadAttachmentInput` y `TramitesTable` podrían alterar comportamiento existente | Opcionales, pruebas de regresión en 3.7 y 5.1; el endpoint público ignora OcrStatus del cliente |
| R12 | Canales futuros acoplados a la UI o con alcance mal resuelto | AC de canal/idempotencia/identidad en 1.2, 1.3, 2.2, 3.3 |
| R4 | Zip malicioso (zip-slip, bomba de descompresión, rutas con ID de otra compañía) | Validaciones en HU 2.2; solo se lee el ID de la carpeta y se cruza contra visibles |
| R5 | Fuga multi-tenant por IDs/placas | HU 1.3 y AC explícitos en 2.2, 3.1, 3.4; pruebas de 3 roles en 5.8 |
| R6 | Escrituras concurrentes sobre el mismo trámite (otro usuario cargando a la vez) → «gana quien carga primero» | HU 3.5 con control de concurrencia e idempotencia |
| R7 | Pruebas locales escriben al bucket de PDN (appsettings.Development) | Pruebas con otro bucket o mock del FileManager; consta en cada HU backend |
| R8 | Cámara/escritura dependen del rol del actor (nombre sugerido debe incluir el rol) | AC en 1.1 y 2.3 |
| R9 | Acreedor/entidad no vienen en el archivo | «Se completa en el trámite»: se muestra en revisión y en resultado |
| R10 | Fallos preexistentes de la suite del frontend (~77) | Comparar contra baseline por nombre, no por conteo |
