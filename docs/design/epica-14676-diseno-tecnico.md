# Diseño técnico — Épica #14676 · Carga masiva de documentos entre trámites

> Autor: `architecture-agent` · Fecha: 2026-12-11 · Sprint 20 · Estado: **Propuesto** (ADR-0100, con las decisiones finales del usuario del 2026-12-11 incorporadas). No se reabren las decisiones del usuario.
> Para: database-agent, backend-agent, frontend-agent, qa-agent, security-agent, infra-agent.
> Recorrido y textos de pantalla: `docs/design/epica-14676-recorrido-ux.md`. Decisión: `docs/decisions/ADR-0100-carga-masiva-documentos-entre-tramites-lote-persistido-y-faltantes.md`.
> No se escribió código de producción ni se editó `contracts/`.

## 1. Contexto

El Gestor, el Super Admin y el OT (cargando matrículas) seleccionan borradores y trámites en subsanación en el listado de Trámites y cargan de una vez los documentos de hasta 100 trámites. Se identifica el trámite por la selección (una fila por trámite, o un zip con plantilla con carpetas `ID_placa/`). El OCR obligatorio propone tipo y valida; nada se adjunta hasta confirmar la revisión.

Es una funcionalidad **nueva y aparte**. Reglas duras: no se toca la carga masiva del paso Requisitos del wizard, el Excel que crea trámites, la descarga masiva de consolidados, Convenio ni preferencias de documentos. Las fuentes de prenda, transformaciones y actores son de solo lectura.

## 2. Alternativas evaluadas (resumen; detalle y subdecisiones en ADR-0100)

| Opción | Resumen | Esfuerzo | Veredicto |
|--------|---------|----------|-----------|
| 1 | Síncrono por archivo desde el front (`/ocr/{tipo}` + presign/register) | M | Incumple segundo plano (decisión 11) |
| 2 | **Lote persistido + worker por archivo + faltantes por lote** | L | **Recomendada** |
| 3 | Híbrido: temporal efímero sin tablas, análisis disparado por el navegador | M | Sin reanudación, auditoría ni dueño verificable |

Subdecisiones: temporales cifrados en file-manager con DEK por lote (no `bytea`, no disco local); interruptor en fila única de core-api (no gRPC a core-consultas, no appsettings).

## 3. Decisión

Opción 2. Seis piezas: (1) query de faltantes por lote; (2) lote persistido en `tramites.carga_documentos_*`; (3) worker `CargaDocumentosProcessor` con dos fases (analizar y confirmar) y reclamo por archivo; (4) reutilización de `IDocumentOcrAnalyzer`, `IDocumentBatchClassifier`, `IIaConsumoAmbito` y `UploadAttachmentHandler` (este último con UNA excepción aditiva: `OcrStatus`/`OcrReason` opcionales en `UploadAttachmentInput`); (5) interruptor global en `admin.carga_documentos_ocr_settings`; (6) purga con borrado criptográfico.

### 3.2 Excepción explícita a «NO se toca»: veredicto OCR en el adjunto

Decisión del usuario: el veredicto OCR sí se guarda. Cambio **aditivo y opcional**, único en el camino de adjuntos:

- `UploadAttachmentInput` recibe `string? OcrStatus = null` y `string? OcrReason = null` al final de sus parámetros (con default, para no romper llamadores).
- `UploadAttachmentHandler` copia ambos a la entidad `ProcedureInstanceAttachment` (las columnas y el vocabulario ya existen por el registro presign/register, ADR-0085: `verified|rejected|skipped` + código cerrado de motivo) y los devuelve en el `AttachmentDto` (ya los trae).
- Con ambos `null` el comportamiento es idéntico al actual. El endpoint multipart existente no los envía.
- Pruebas de regresión obligatorias: subida multipart sin veredicto (sin cambios), con reemplazo, con FLITO primero, bolsas `otro`/`anexos_generales`, y la prueba nueva con veredicto.
- Nada más del handler ni de `AttachmentRules` cambia.

### 3.1 Qué se reutiliza SIN modificar (declarado)

| Pieza | Archivo | Uso |
|-------|---------|-----|
| `UploadAttachmentHandler` | `Flit.Tramites.Application/UseCases/ProcedureInstances/AttachmentsCommand.cs` | Único camino de adjuntar al confirmar. **EXCEPCIÓN a «no se toca»:** cambio aditivo y opcional (ver §3.2) |
| `AttachmentRules` (`AllowsUploadInState`, `Validate`, `TiposMultiples`, `ReemplazaAlSubir`, `BloqueadoPorFlito`, `MaxSizeBytes`) | mismo archivo | Validación previa en la revisión; solo lectura |
| `IDocumentOcrAnalyzer` / `DocumentOcrPrompts` | `Flit.Tramites.Application/Ocr/` | OCR por tipo; `IsSupported` decide «sin prompt = sin validación» |
| `IDocumentBatchClassifier`, `IPdfPageExtractor.CountPages` | `Flit.Tramites.Application/Ocr/` | Clasificar archivo de tipo desconocido; contar páginas |
| `IIaConsumoAmbito`, `IaProcesosTramites.OcrLote/OcrDocumento` | `Flit.Tramites.Application/Ocr/IIaConsumoAmbito.cs` | Registro de consumo (ADR-0090) |
| `ChecklistMatrixCompleteness`, `PrendaDecision.DocTipoFor`, política OT de prenda, `PrendaGate`, `CamaraComercioRequirementResolver` | ver §10 (el backend confirma rutas exactas al leer) | Lectura para componer faltantes |
| Patrón del motor de lotes | `Flit.Infrastructure/Messaging/ConsolidadoLoteProcessor.cs`, `ConsolidadoLotePurgaProcessor.cs`, DDL 133 | Solo referencia; se escriben clases nuevas |
| Filtro de visibilidad del listado y del lote de consolidados (`OtBandejaSeleccionResolver`, `IOtUserClientScopeResolver`) | `Flit.Infrastructure/ConsolidadoLotes/Ot/`, `Flit.Admin.Domain/Companies/TransitOffices/` | Se invoca para resolver trámites visibles |
| Frontend: `BarraSeleccionLote` (`children`), `useSeleccionLote`, `Modal`, `Cargador`, `table-styles`, `InlineAlert`, `SectionTabs`, `evaluateOcr` (import) | ver §11 | Composición |

## 4. Diagrama de secuencia

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuario (Gestor / Super Admin / OT)
    participant FE as Frontend (/tramites)
    participant API as core-api (endpoints carga-documentos)
    participant DB as PostgreSQL (tramites.carga_documentos_*)
    participant ST as File-manager (temporales cifrados)
    participant W as CargaDocumentosProcessor (worker)
    participant OCR as IDocumentOcrAnalyzer / IDocumentBatchClassifier
    participant UP as UploadAttachmentHandler (sin modificar)

    U->>FE: Marca trámites y pulsa «Cargar documentos»
    FE->>API: POST /carga-documentos/faltantes {instanceIds ≤100}
    API->>API: Resuelve trámites VISIBLES (tenant, alcance OT, compañía elegida)
    API->>DB: Lee checklist + prenda + transformaciones + Cámara/escritura (lote, sin N+1)
    API-->>FE: 200 {items por trámite, noDisponibles}
    opt Zip con plantilla
        FE->>API: POST /carga-documentos/plantilla {instanceIds}
        API-->>FE: 200 application/zip (carpetas ID_placa/ + faltantes.txt)
    end
    FE->>API: POST /carga-documentos/lotes {instanceIds}
    API->>DB: INSERT lote + trámites (congela el conjunto) + DEK envuelta; 409 si ya hay lote activo
    API-->>FE: 201 {loteId, estado: subiendo}
    loop por archivo (o por el zip)
        FE->>API: POST /lotes/{id}/archivos (multipart, 1 archivo; instanceId opcional)
        API->>ST: Guarda cifrado con la DEK del lote
        API->>DB: INSERT archivo (pendiente)
        API-->>FE: 202 {archivoId}
    end
    FE->>API: POST /lotes/{id}/iniciar
    API->>DB: estado = en_cola
    API-->>FE: 202
    FE-->>U: Tarjeta flotante con avance (polling GET /lotes/{id})
    loop worker: reclama archivos con SKIP LOCKED
        W->>DB: Reclama archivo (lease), lee interruptor (caché 15 s)
        opt Es zip
            W->>ST: Lee zip, expande con límites, crea un archivo por entrada
        end
        W->>W: Asigna trámite por carpeta ID (solo contra el conjunto del lote)
        alt Interruptor ENCENDIDO y tipo con prompt
            W->>OCR: AnalyzeAsync(tipo por nombre) o ClassifyAsync(tipos faltantes del trámite)
            OCR-->>W: JSON crudo o fallo
            Note over W,OCR: Fallo de OCR no frena el lote → ocr_no_disponible
        else Interruptor APAGADO o tipo sin prompt
            W->>W: Sin OCR: tipo por nombre o queda «sin tipo»
        end
        W->>DB: Guarda tipo propuesto, ocr_data, estado analizado
    end
    W->>DB: Todos analizados → estado listo_revision
    FE-->>U: Aviso «Tu revisión está lista»
    U->>FE: Abre «Revisa antes de cargar»
    FE->>API: GET /lotes/{id}/revision
    API-->>FE: grupos por trámite + archivos + ocr_data + conflictos (ya cargado)
    FE->>FE: evaluateOcr (VIN) + evaluador propio de placa → veredicto (ADR-0085, no compuerta)
    U->>FE: Ajusta marcas, tipo, trámite destino y reemplazos
    FE->>API: POST /lotes/{id}/confirmar {decisiones[] con veredicto OCR (ocrStatus, ocrReason)}
    API->>DB: Guarda decisiones; estado = confirmando; re-valida acceso
    API-->>FE: 202
    loop worker fase confirmación, archivo por archivo
        W->>DB: Re-lee trámite (estado, adjuntos vigentes) con tenant del lote
        alt No debe cargarse (ya existe sin reemplazar, estado no editable, FLITO primero)
            W->>DB: archivo omitido con motivo exacto
        else Cargar
            W->>ST: Descifra contenido
            W->>UP: HandleAsync(instanceId, tenantId, input + OcrStatus/OcrReason opcionales, uploadedBy=solicitante)
            UP-->>W: AttachmentDto o error (not_draft, blocked, file_too_large…)
            W->>DB: adjuntado o fallido con motivo
        end
    end
    W->>DB: estado = completado / completado_parcial; calcula faltantes restantes
    FE->>API: GET /lotes/{id}/resultado
    API-->>FE: por trámite y por archivo + lo que sigue faltando
    Note over W,ST: Purga a las 24 h: destruye la DEK, anula ocr_data, expira el lote
```

## 5. Contratos de endpoints nuevos

Base `/api/v1/tramites/carga-documentos`. Autenticación y tenant como el resto de `/tramites` (`TenantEnforcementMiddleware`); Super Admin envía `X-Tenant-Id` de la compañía elegida. Permiso: el mismo que hoy habilita cargar adjuntos en un trámite (el backend lo confirma al leer `AttachmentEndpoints`); no se crea permiso por rol. Errores en `ProblemDetails` con `code` estable y `detail` en texto de negocio.

| # | Método y ruta | Propósito |
|---|---------------|-----------|
| 1 | `GET /config` | Parámetros para la UI: `ocrHabilitado`, `maxTramites` (100), `maxAdjuntoMb` (20), `maxZipMb`, `maxArchivos` |
| 2 | `POST /faltantes` | Faltantes documentales por lote de ids |
| 3 | `POST /plantilla` | Zip con carpetas `ID_placa/` y `faltantes.txt` |
| 4 | `POST /lotes` | Crea el lote (congela el conjunto de trámites) |
| 5 | `POST /lotes/{id}/archivos` | Sube UN archivo (o el zip) al lote |
| 6 | `POST /lotes/{id}/iniciar` | Pasa a `en_cola` y arranca el análisis |
| 7 | `GET /lotes/activo` | Lote activo del usuario (rehidrata la tarjeta tras recargar) |
| 8 | `GET /lotes/{id}` | Estado y avance |
| 9 | `GET /lotes/{id}/revision` | Pantalla de revisión |
| 10 | `POST /lotes/{id}/confirmar` | Decisiones del usuario; arranca la carga |
| 11 | `GET /lotes/{id}/resultado` | Resultado por trámite y por archivo |
| 12 | `POST /lotes/{id}/cancelar` | Cancela antes de confirmar o durante el análisis |
| 13 | `GET /api/v1/admin/platform/carga-documentos-ocr` y `PUT` (mismo recurso) | Interruptor global (Admin FLIT) |

### 5.1 `POST /faltantes`

Request `{ "instanceIds": ["uuid", …] , "tramites": [{ "id": "FLT-000123" , "placa": "ABC123" }] }` — al menos uno de los dos, **hasta 100 trámites en total**. La UI envía `instanceIds` (el conjunto seleccionado); otros canales pueden identificar por ID o por placa (ver §17). Siempre se resuelve dentro del alcance del principal que llama.
Response 200:

```json
{
  "items": [{
    "instanceId": "uuid", "procedureId": "traspaso", "id": "FLT-000123", "placa": "ABC123", "vin": "…",
    "estado": "borrador",
    "faltantes": [{
      "docTipo": "prenda_registro", "label": "Registro de prenda",
      "obligatorio": true, "origen": "prenda",
      "cargableEnLote": true, "motivoNoCargable": null,
      "sugerenciaNombreArchivo": "prenda_registro.pdf", "tieneOcr": true
    }],
    "yaCargados": [{ "docTipo": "soat", "adjuntoId": "uuid", "filename": "…", "source": "user", "esFlito": false }]
  }],
  "noDisponibles": [{ "instanceId": "uuid|null", "referencia": "FLT-000123|ABC123|null", "codigo": "no_encontrado|no_editable|placa_ambigua", "motivo": "No encontramos este trámite entre los seleccionados." }]
}
```

`origen` ∈ `checklist | prenda | gravamen | transformacion | camara_comercio | escritura`. `cargableEnLote=false` con `motivoNoCargable`, p. ej. prenda sin decisión vigente («Primero define la decisión de prenda en el trámite.», evita el borrado de Bug #13240) o acreedor/entidad («Se completa en el trámite.»). El nombre sugerido para Cámara/escritura incluye el rol del actor (`camara_comercio_vendedor.pdf`).
Errores: 400 `seleccion_vacia` («Selecciona al menos un trámite.»); 422 `excede_tope_tramites` («Puedes cargar hasta 100 trámites a la vez. Quita {n} de la selección.»).

Composición (backend; solo lectura): (a) `ChecklistMatrixCompleteness` para los ítems de la tipología; (b) prenda por repositorio + `PrendaDecision.DocTipoFor` + política OT + `PrendaGate`; (c) transformaciones desde `field_values` `cambio_*`; (d) Cámara/escritura con `CamaraComercioRequirementResolver` por rol del actor. Un trámite fuera del estado `PermiteEdicionDatos` no aparece en `items` sino en `noDisponibles` con «Este trámite ya no admite cambios.» (el usuario seleccionó trámites que sí ve, así que no se revela nada ajeno).

### 5.2 `POST /plantilla`

Request `{ "instanceIds": [...] }`. Response 200 `application/zip`, `Content-Disposition: attachment; filename="plantilla-carga-documentos.zip"`. Estructura: `{ID}_{placa}/faltantes.txt` y carpeta vacía lista para soltar archivos. `faltantes.txt` lista por línea «nombre sugerido — etiqueta (obligatorio/opcional)». Se genera en memoria con `System.IO.Compression` (sin dependencia nueva). Mismos errores que `/faltantes`.

### 5.3 `POST /lotes`

Request `{ "instanceIds": [...], "tramites": [{ "id": "…", "placa": "…" }], "origen": "porTramite" | "zip", "confirmacion": "manual" }`. Cabecera opcional `Idempotency-Key` (≤ 100 caracteres). `confirmacion` admite `manual` (único activo; `automatica_por_regla` responde 422 `confirmacion_automatica_no_habilitada`: «La confirmación automática todavía no está habilitada.»). El canal y el tipo de principal los fija el servidor, no el cliente.
Response 201 `{ "id": "uuid", "estado": "subiendo", "totalTramites": 37, "limites": { "maxAdjuntoMb": 20, "maxZipMb": 200, "maxArchivos": 600 } }`.
Congela el conjunto de trámites visibles (los no visibles se descartan igual que en `/faltantes`). Idempotencia: misma clave y mismo contenido → 200 con el lote existente (no crea otro); misma clave y contenido distinto → 409 `idempotencia_conflicto` («Esta clave ya se usó con otro contenido.»). Errores: 409 `lote_activo` («Ya tienes una carga en proceso. Termínala o cancélala para iniciar otra.», con `loteActivoId`); 422 `excede_tope_tramites`; 403/404 homogéneos.

### 5.4 `POST /lotes/{id}/archivos`

`multipart/form-data`: `file` (obligatorio), `instanceId` (opcional; se envía en el modo «Por trámite»; en modo zip no se envía). El endpoint desactiva `MaxRequestBodySize` hasta el tope de zip, como `ExternalAttachmentEndpoints` y `OtCajaEndpoints`.
Response 202 `{ "archivoId": "uuid", "nombre": "…", "tamanoBytes": 123 }`.
Errores (texto de negocio):

| Código | HTTP | Texto |
|--------|------|-------|
| `lote_no_encontrado` | 404 | «No encontramos esta carga.» |
| `lote_no_admite_archivos` | 409 | «Esta carga ya está en proceso y no admite más archivos.» |
| `archivo_vacio` | 400 | «El archivo está vacío.» |
| `archivo_muy_grande` | 413 | «Supera el máximo de 20 MB por archivo.» (zip: «Supera el máximo de {n} MB para el comprimido.») |
| `formato_no_admitido` | 400 | «Formato no admitido. Usa PDF, JPG, PNG o WEBP.» |
| `tramite_no_seleccionado` | 422 | «No encontramos este trámite entre los seleccionados.» |
| `excede_tope_archivos` | 422 | «La carga admite hasta {n} archivos.» |

El formato se valida por magic bytes (no por extensión). WEBP se admite como adjunto pero no se analiza con OCR (el modelo de visión no lo lee): queda «OCR no disponible».

### 5.5 `POST /lotes/{id}/iniciar`

202 sin cuerpo. 409 `lote_sin_archivos` («Agrega al menos un documento.»). Idempotente.

### 5.6 `GET /lotes/activo`, `GET /lotes/{id}`

```json
{ "id": "uuid", "estado": "en_cola|analizando|listo_revision|confirmando|completado|completado_parcial|fallido|cancelado|expirado",
  "ocrHabilitado": true,
  "avance": { "archivosTotal": 120, "archivosAnalizados": 45, "archivosConError": 2, "tramitesTotal": 37,
              "fase": "analisis|confirmacion", "confirmados": 0 },
  "creadoEn": "…", "expiraEn": "…" }
```

`GET /activo` responde 204 si no hay. Un lote ajeno responde 404 (nunca 403): solo el dueño (`requested_by_user_id = sub`) lo ve.

### 5.7 `GET /lotes/{id}/revision`

```json
{ "id": "uuid", "ocrHabilitado": true,
  "tramites": [{ "instanceId": "uuid", "id": "FLT-000123", "placa": "ABC123", "procedureId": "traspaso", "vin": "…",
                 "faltantes": [{ "docTipo": "…", "label": "…" }] }],
  "archivos": [{
     "archivoId": "uuid", "nombre": "…", "tamanoBytes": 123, "mimetype": "application/pdf",
     "instanceId": "uuid|null", "docTipoPropuesto": "soat|null", "origenTipo": "nombre|ocr|ninguno",
     "ocr": { "estado": "ok|no_disponible|omitido_interruptor|sin_prompt", "ok": true, "data": { }, "mensaje": null },
     "conflicto": { "existe": true, "adjuntoId": "uuid", "esFlito": false, "reemplazable": true },
     "errorCodigo": null, "errorTexto": null }],
  "sinAsignar": ["archivoId"] }
```

`ocr.data` es el JSON crudo del prompt del tipo (mismo contrato que el cargue campo a campo). La revisión devuelve también `vin` y `placa` del trámite para el cruce (ver §8). `conflicto.reemplazable=false` cuando el tipo es «gana quien carga primero» (FLITO) y `reemplazable` no aplica a `otro`/`anexos_generales` (se agregan). El selector de tipo de cada archivo se limita a los faltantes del trámite destino más las bolsas.

### 5.8 `POST /lotes/{id}/confirmar`

```json
{ "decisiones": [{ "archivoId": "uuid", "incluir": true, "docTipo": "soat", "instanceId": "uuid", "reemplazar": false, "ocrStatus": "verified|rejected|skipped|null", "ocrReason": "código cerrado|null" }] }
```

`ocrStatus`/`ocrReason` los calcula el cliente de la revisión (UI) y el servidor los valida contra el vocabulario cerrado de ADR-0085; un canal sin revisión visual puede omitirlos (`null`). Valida: cada `instanceId` pertenece al lote; cada `docTipo` ∈ `AttachmentRules.ValidTipos`; archivos con `incluir=true` tienen tipo y trámite. Errores: 409 `lote_no_listo` («La revisión todavía no está lista.»); 422 `decision_incompleta` («Asigna tipo y trámite a los documentos marcados.»); 409 `lote_expirado` («Esta carga venció. Vuelve a subir los documentos.»). Response 202.

### 5.9 `GET /lotes/{id}/resultado`

```json
{ "id": "uuid", "estado": "completado_parcial",
  "tramites": [{ "instanceId": "uuid", "id": "FLT-000123", "placa": "ABC123", "cargados": 2, "noCargados": 1,
                 "siguenFaltando": [{ "docTipo": "…", "label": "…" }] }],
  "archivos": [{ "archivoId": "uuid", "nombre": "…", "instanceId": "uuid", "docTipo": "…",
                 "resultado": "adjuntado|omitido|fallido|descartado", "motivoCodigo": "…", "motivo": "…" }] }
```

Motivos de negocio por `motivoCodigo`:

| Código | Texto |
|--------|-------|
| `ya_cargado_sin_reemplazo` | «Ya tenía este documento y no marcaste reemplazarlo.» |
| `gano_flito` | «Este documento lo cargó antes el cliente externo y no se reemplaza.» (mapea `ExternalAttachmentRules.BlockedCode`) |
| `no_editable` | «El trámite ya no admite cambios.» (mapea `not_draft`) |
| `tipo_invalido` | «Este tipo de documento no se puede cargar aquí.» (`invalid_tipo`) |
| `archivo_muy_grande` | «Supera el máximo de 20 MB.» |
| `ocr_no_disponible` | «Se cargó sin lectura automática (OCR no disponible).» (resultado `adjuntado`, informativo) |
| `no_coincide_desmarcado` | «No coincide con el trámite; lo dejaste sin cargar.» |
| `descartado_usuario` | «Lo quitaste de la carga.» |
| `error_guardado` | «No pudimos guardarlo. Inténtalo de nuevo desde el trámite.» |
| `sin_tipo` | «No tenía tipo asignado.» |
| `carpeta_no_seleccionada` | «La carpeta no corresponde a un trámite seleccionado.» |

### 5.10 `POST /lotes/{id}/cancelar`

204. 409 `lote_en_confirmacion` («Ya se están cargando los documentos; espera a que termine.»). Cancelar destruye la DEK (borrado criptográfico inmediato).

### 5.11 Interruptor `GET|PUT /api/v1/admin/platform/carga-documentos-ocr`

GET → `{ "habilitado": true, "motivo": null, "actualizadoPorNombre": "…", "actualizadoEn": "…" }`. PUT `{ "habilitado": false, "motivo": "…" }`; motivo obligatorio y ≤ 500 caracteres (igual que `SaveRuntContingencyHandler`: «Escribe el motivo del cambio.»). Permiso `carga_documentos_ocr.manage` solo SuperAdmin. Escribe auditoría de plataforma con `TenantId = null` (mismo `IAdminAuditWriter`), cuya falla no revierte el cambio.

### 5.12 Fragmento OpenAPI propuesto (no aplicado a `contracts/`)

```yaml
# contracts/openapi/core-api.v1.yaml — PROPUESTO (Épica #14676). No editar hasta aprobar el ADR-0100.
paths:
  /api/v1/tramites/carga-documentos/config:
    get:
      operationId: getCargaDocumentosConfig
      tags: [carga-documentos]
      responses:
        '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/CargaDocumentosConfig' } } } }
  /api/v1/tramites/carga-documentos/faltantes:
    post:
      operationId: postCargaDocumentosFaltantes
      tags: [carga-documentos]
      requestBody:
        required: true
        content: { application/json: { schema: { $ref: '#/components/schemas/CargaDocumentosSeleccion' } } }
      responses:
        '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/FaltantesDocumentalesResponse' } } } }
        '400': { $ref: '#/components/responses/Problem' }
        '422': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/plantilla:
    post:
      operationId: postCargaDocumentosPlantilla
      tags: [carga-documentos]
      requestBody:
        required: true
        content: { application/json: { schema: { $ref: '#/components/schemas/CargaDocumentosSeleccion' } } }
      responses:
        '200': { description: Zip con plantilla, content: { application/zip: { schema: { type: string, format: binary } } } }
        '422': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/lotes:
    post:
      operationId: postCargaDocumentosLote
      tags: [carga-documentos]
      parameters:
        - { name: Idempotency-Key, in: header, required: false, schema: { type: string, maxLength: 100 }, description: Mismo contenido → mismo lote (200); contenido distinto → 409 idempotencia_conflicto. }
      requestBody:
        required: true
        content: { application/json: { schema: { $ref: '#/components/schemas/CrearLoteCargaDocumentosRequest' } } }
      responses:
        '200': { description: Repetición idempotente, content: { application/json: { schema: { $ref: '#/components/schemas/LoteCargaDocumentos' } } } }
        '201': { description: Creado, content: { application/json: { schema: { $ref: '#/components/schemas/LoteCargaDocumentos' } } } }
        '409': { $ref: '#/components/responses/Problem' }
        '422': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/lotes/activo:
    get:
      operationId: getCargaDocumentosLoteActivo
      tags: [carga-documentos]
      responses:
        '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/LoteCargaDocumentos' } } } }
        '204': { description: Sin lote activo }
  /api/v1/tramites/carga-documentos/lotes/{id}:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    get:
      operationId: getCargaDocumentosLote
      tags: [carga-documentos]
      responses:
        '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/LoteCargaDocumentos' } } } }
        '404': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/lotes/{id}/archivos:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    post:
      operationId: postCargaDocumentosArchivo
      tags: [carga-documentos]
      requestBody:
        required: true
        content:
          multipart/form-data:
            schema:
              type: object
              required: [file]
              properties:
                file: { type: string, format: binary }
                instanceId: { type: string, format: uuid }
      responses:
        '202': { description: Aceptado, content: { application/json: { schema: { $ref: '#/components/schemas/ArchivoCargaDocumentos' } } } }
        '400': { $ref: '#/components/responses/Problem' }
        '409': { $ref: '#/components/responses/Problem' }
        '413': { $ref: '#/components/responses/Problem' }
        '422': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/lotes/{id}/iniciar:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    post: { operationId: postCargaDocumentosIniciar, tags: [carga-documentos], responses: { '202': { description: Aceptado }, '409': { $ref: '#/components/responses/Problem' } } }
  /api/v1/tramites/carga-documentos/lotes/{id}/revision:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    get:
      operationId: getCargaDocumentosRevision
      tags: [carga-documentos]
      responses:
        '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/RevisionCargaDocumentos' } } } }
        '404': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/lotes/{id}/confirmar:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    post:
      operationId: postCargaDocumentosConfirmar
      tags: [carga-documentos]
      requestBody:
        required: true
        content: { application/json: { schema: { $ref: '#/components/schemas/ConfirmarCargaDocumentosRequest' } } }
      responses:
        '202': { description: Aceptado }
        '409': { $ref: '#/components/responses/Problem' }
        '422': { $ref: '#/components/responses/Problem' }
  /api/v1/tramites/carga-documentos/lotes/{id}/resultado:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    get:
      operationId: getCargaDocumentosResultado
      tags: [carga-documentos]
      responses:
        '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/ResultadoCargaDocumentos' } } } }
  /api/v1/tramites/carga-documentos/lotes/{id}/cancelar:
    parameters: [{ name: id, in: path, required: true, schema: { type: string, format: uuid } }]
    post: { operationId: postCargaDocumentosCancelar, tags: [carga-documentos], responses: { '204': { description: Cancelado }, '409': { $ref: '#/components/responses/Problem' } } }
  /api/v1/admin/platform/carga-documentos-ocr:
    get:
      operationId: getCargaDocumentosOcrInterruptor
      tags: [admin-platform]
      responses: { '200': { description: OK, content: { application/json: { schema: { $ref: '#/components/schemas/CargaDocumentosOcrInterruptor' } } } } }
    put:
      operationId: putCargaDocumentosOcrInterruptor
      tags: [admin-platform]
      requestBody:
        required: true
        content: { application/json: { schema: { $ref: '#/components/schemas/GuardarCargaDocumentosOcrInterruptor' } } }
      responses: { '200': { description: OK }, '400': { $ref: '#/components/responses/Problem' } }
components:
  schemas:
    CargaDocumentosSeleccion:
      type: object
      description: Al menos instanceIds o tramites; máximo 100 trámites en total. Siempre dentro del alcance del principal que llama.
      properties:
        instanceIds: { type: array, maxItems: 100, items: { type: string, format: uuid } }
        tramites:
          type: array
          maxItems: 100
          items:
            type: object
            properties:
              id: { type: string, description: ID de negocio del trámite }
              placa: { type: string }
    CrearLoteCargaDocumentosRequest:
      allOf:
        - $ref: '#/components/schemas/CargaDocumentosSeleccion'
        - type: object
          required: [origen]
          properties:
            origen: { type: string, enum: [porTramite, zip] }
            confirmacion: { type: string, enum: [manual, automatica_por_regla], default: manual, description: Solo manual está activo; automatica_por_regla responde 422. }
    FaltanteDocumental:
      type: object
      required: [docTipo, label, obligatorio, origen, cargableEnLote, tieneOcr]
      properties:
        docTipo: { type: string }
        label: { type: string }
        obligatorio: { type: boolean }
        origen: { type: string, enum: [checklist, prenda, gravamen, transformacion, camara_comercio, escritura] }
        cargableEnLote: { type: boolean }
        motivoNoCargable: { type: string, nullable: true }
        sugerenciaNombreArchivo: { type: string }
        tieneOcr: { type: boolean }
    FaltantesDocumentalesResponse:
      type: object
      required: [items, noDisponibles]
      properties:
        items:
          type: array
          items:
            type: object
            required: [instanceId, procedureId, id, placa, estado, faltantes, yaCargados]
            properties:
              instanceId: { type: string, format: uuid }
              procedureId: { type: string }
              id: { type: string }
              placa: { type: string, nullable: true }
              vin: { type: string, nullable: true }
              estado: { type: string }
              faltantes: { type: array, items: { $ref: '#/components/schemas/FaltanteDocumental' } }
              yaCargados:
                type: array
                items:
                  type: object
                  properties:
                    docTipo: { type: string }
                    adjuntoId: { type: string, format: uuid }
                    filename: { type: string }
                    source: { type: string }
                    esFlito: { type: boolean }
        noDisponibles:
          type: array
          items:
            type: object
            properties:
              instanceId: { type: string, format: uuid, nullable: true }
              referencia: { type: string, nullable: true }
              codigo: { type: string, enum: [no_encontrado, no_editable, placa_ambigua] }
              motivo: { type: string }
    LoteCargaDocumentos:
      type: object
      required: [id, estado]
      properties:
        id: { type: string, format: uuid }
        estado: { type: string, enum: [subiendo, en_cola, analizando, listo_revision, confirmando, completado, completado_parcial, fallido, cancelado, expirado] }
        ocrHabilitado: { type: boolean }
        totalTramites: { type: integer }
        avance:
          type: object
          properties:
            archivosTotal: { type: integer }
            archivosAnalizados: { type: integer }
            archivosConError: { type: integer }
            tramitesTotal: { type: integer }
            fase: { type: string, enum: [analisis, confirmacion] }
            confirmados: { type: integer }
        limites:
          type: object
          properties:
            maxAdjuntoMb: { type: integer }
            maxZipMb: { type: integer }
            maxArchivos: { type: integer }
        canal: { type: string, description: Canal del lote (catálogo de la Épica #14296); lo fija el servidor. }
        tipoPrincipal: { type: string, enum: [usuario, integracion_ict, buzon_correo, formulario] }
        confirmacion: { type: string, enum: [manual, automatica_por_regla] }
        creadoEn: { type: string, format: date-time }
        expiraEn: { type: string, format: date-time, nullable: true }
    ArchivoCargaDocumentos:
      type: object
      properties:
        archivoId: { type: string, format: uuid }
        nombre: { type: string }
        tamanoBytes: { type: integer, format: int64 }
    CargaDocumentosConfig:
      type: object
      properties:
        ocrHabilitado: { type: boolean }
        maxTramites: { type: integer }
        maxAdjuntoMb: { type: integer }
        maxZipMb: { type: integer }
        maxArchivos: { type: integer }
    RevisionCargaDocumentos:
      type: object
      properties:
        id: { type: string, format: uuid }
        ocrHabilitado: { type: boolean }
        tramites: { type: array, items: { type: object } }
        archivos:
          type: array
          items:
            type: object
            properties:
              archivoId: { type: string, format: uuid }
              nombre: { type: string }
              tamanoBytes: { type: integer, format: int64 }
              mimetype: { type: string }
              instanceId: { type: string, format: uuid, nullable: true }
              docTipoPropuesto: { type: string, nullable: true }
              origenTipo: { type: string, enum: [nombre, ocr, ninguno] }
              ocr:
                type: object
                properties:
                  estado: { type: string, enum: [ok, no_disponible, omitido_interruptor, sin_prompt] }
                  ok: { type: boolean }
                  data: { type: object, additionalProperties: true, nullable: true }
                  mensaje: { type: string, nullable: true }
              conflicto:
                type: object
                nullable: true
                properties:
                  existe: { type: boolean }
                  adjuntoId: { type: string, format: uuid }
                  esFlito: { type: boolean }
                  reemplazable: { type: boolean }
              errorCodigo: { type: string, nullable: true }
              errorTexto: { type: string, nullable: true }
        sinAsignar: { type: array, items: { type: string, format: uuid } }
    ConfirmarCargaDocumentosRequest:
      type: object
      required: [decisiones]
      properties:
        decisiones:
          type: array
          items:
            type: object
            required: [archivoId, incluir]
            properties:
              archivoId: { type: string, format: uuid }
              incluir: { type: boolean }
              docTipo: { type: string, nullable: true }
              instanceId: { type: string, format: uuid, nullable: true }
              reemplazar: { type: boolean, default: false }
              ocrStatus: { type: string, enum: [verified, rejected, skipped], nullable: true }
              ocrReason: { type: string, nullable: true }
    ResultadoCargaDocumentos:
      type: object
      properties:
        id: { type: string, format: uuid }
        estado: { type: string }
        tramites: { type: array, items: { type: object } }
        archivos:
          type: array
          items:
            type: object
            properties:
              archivoId: { type: string, format: uuid }
              nombre: { type: string }
              instanceId: { type: string, format: uuid, nullable: true }
              docTipo: { type: string, nullable: true }
              resultado: { type: string, enum: [adjuntado, omitido, fallido, descartado] }
              motivoCodigo: { type: string, nullable: true }
              motivo: { type: string, nullable: true }
    CargaDocumentosOcrInterruptor:
      type: object
      properties:
        habilitado: { type: boolean }
        motivo: { type: string, nullable: true }
        actualizadoPorNombre: { type: string, nullable: true }
        actualizadoEn: { type: string, format: date-time, nullable: true }
    GuardarCargaDocumentosOcrInterruptor:
      type: object
      required: [habilitado, motivo]
      properties:
        habilitado: { type: boolean }
        motivo: { type: string, maxLength: 500 }
```

## 6. Modelo de datos

### 6.1 Conceptual

Bounded context: `tramites` (lote, trámites del lote, archivos, auditoría) y `admin` (interruptor, fila única global como `admin.dr_flit_settings`, DDL 207).

```
admin.carga_documentos_ocr_settings (1 fila, global)
tramites.carga_documentos_batches 1 ── N tramites.carga_documentos_batch_tramites ── N→1 tramites.procedure_instances
tramites.carga_documentos_batches 1 ── N tramites.carga_documentos_files
tramites.carga_documentos_audit  (append-only, por lote)
```

Un lote es de UNA compañía (`tenant_id NOT NULL`): para el Super Admin es la compañía elegida; la selección no cruza compañías. Es una diferencia deliberada con ADR-0070 (que admite lote sin tenant).

### 6.2 DDL de referencia (borrador; lo materializa database-agent)

Numeración: la última del repo (`origin/develop`, `staging` y ramas remotas) es **215**. Se reservan **216** y **217**.

```sql
-- 216-Epica14676-carga-documentos-ocr-interruptor.sql  (migración EF Epica14676_CargaDocumentosOcrInterruptor)
CREATE TABLE IF NOT EXISTS admin.carga_documentos_ocr_settings (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_ocr_settings PRIMARY KEY (id),
    ocr_enabled boolean NOT NULL DEFAULT true,           -- ENCENDIDO por defecto (decisión 6)
    reason text NULL CONSTRAINT ck_carga_documentos_ocr_settings_reason CHECK (reason IS NULL OR length(reason) <= 500),
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NULL,
    updated_by uuid NULL,
    updated_by_name text NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_carga_documentos_ocr_settings_singleton ON admin.carga_documentos_ocr_settings ((true));
-- triggers tr_..._row_version y tr_..._audit (patrón DDL 207); sin tenant_id ni RLS (global de plataforma)
INSERT INTO admin.carga_documentos_ocr_settings (ocr_enabled)
SELECT true WHERE NOT EXISTS (SELECT 1 FROM admin.carga_documentos_ocr_settings);
-- marcador enforced del permiso nuevo (patrón DDL 204)
UPDATE security.permissions p SET enforced = 'excluded'
 WHERE p.slug = 'carga_documentos_ocr.manage' AND p.enforced IS DISTINCT FROM 'excluded';
```

```sql
-- 217-Epica14676-carga-documentos-lotes.sql  (migración EF Epica14676_CargaDocumentosLotes)
CREATE TABLE IF NOT EXISTS tramites.carga_documentos_settings (   -- parámetros del motor, fila única global
    id uuid NOT NULL DEFAULT uuidv7(), CONSTRAINT pk_carga_documentos_settings PRIMARY KEY (id),
    max_tramites_per_batch integer NOT NULL DEFAULT 100 CONSTRAINT ck_cd_settings_max_tramites CHECK (max_tramites_per_batch BETWEEN 1 AND 100),
    max_files_per_batch integer NOT NULL DEFAULT 600 CONSTRAINT ck_cd_settings_max_files CHECK (max_files_per_batch BETWEEN 1 AND 2000),
    max_zip_mb integer NOT NULL DEFAULT 200 CONSTRAINT ck_cd_settings_zip CHECK (max_zip_mb BETWEEN 1 AND 1024),
    max_total_mb integer NOT NULL DEFAULT 600 CONSTRAINT ck_cd_settings_total CHECK (max_total_mb BETWEEN 1 AND 4096),
    item_slots smallint NOT NULL DEFAULT 2 CONSTRAINT ck_cd_settings_slots CHECK (item_slots BETWEEN 1 AND 6),
    item_timeout_seconds integer NOT NULL DEFAULT 180,
    item_lease_seconds integer NOT NULL DEFAULT 420,
    max_item_attempts smallint NOT NULL DEFAULT 2 CONSTRAINT ck_cd_settings_attempts CHECK (max_item_attempts BETWEEN 1 AND 5),
    retention_hours integer NOT NULL DEFAULT 24 CONSTRAINT ck_cd_settings_retention CHECK (retention_hours BETWEEN 1 AND 72),
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NULL, updated_by uuid NULL, row_version bigint NOT NULL DEFAULT 0,
    CONSTRAINT ck_cd_settings_lease CHECK (item_lease_seconds > item_timeout_seconds AND item_lease_seconds <= 3600)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_carga_documentos_settings_singleton ON tramites.carga_documentos_settings ((true));

CREATE TABLE IF NOT EXISTS tramites.carga_documentos_batches (
    id uuid NOT NULL DEFAULT uuidv7(), CONSTRAINT pk_carga_documentos_batches PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    requested_by_user_id uuid NULL,                  -- NULL cuando el principal no es un usuario (ICT, buzón)
    requested_role_code text NULL,
    -- Extensibilidad por canal (ADR-0100). Hoy solo channel='tramites' y principal_type='usuario' están activos.
    channel text NOT NULL DEFAULT 'tramites' CHECK (channel IN ('tramites','pn_web','pn_punto','integracion','aplicacion')), -- mismos valores de ck_procedure_instances_channel (DDL 172, HU #14317); correo/formulario = valores nuevos futuros
    principal_type text NOT NULL DEFAULT 'usuario'
        CONSTRAINT ck_cd_batches_principal_type CHECK (principal_type IN ('usuario','integracion_ict','buzon_correo','formulario')),
    principal_key uuid NOT NULL,                     -- id del usuario, de la integración o del buzón: base del «1 lote activo por principal»
    confirmation_mode text NOT NULL DEFAULT 'manual'
        CONSTRAINT ck_cd_batches_confirmation_mode CHECK (confirmation_mode IN ('manual','automatica_por_regla')),
    idempotency_key text NULL CONSTRAINT ck_cd_batches_idem_len CHECK (idempotency_key IS NULL OR length(idempotency_key) <= 100),
    request_hash text NULL,                          -- huella del contenido para distinguir repetición de conflicto
    result_notified_at timestamptz NULL,             -- punto de extensión: resultado ya notificado (webhook/evento futuro)
    origin text NOT NULL CONSTRAINT ck_cd_batches_origin CHECK (origin IN ('por_tramite','zip')),
    status text NOT NULL DEFAULT 'subiendo' CONSTRAINT ck_cd_batches_status CHECK (status IN
        ('subiendo','en_cola','analizando','listo_revision','confirmando','completado','completado_parcial','fallido','cancelado','expirado')),
    total_tramites integer NOT NULL CONSTRAINT ck_cd_batches_total CHECK (total_tramites BETWEEN 1 AND 100),
    files_count integer NOT NULL DEFAULT 0, analyzed_count integer NOT NULL DEFAULT 0, error_count integer NOT NULL DEFAULT 0,
    confirmed_count integer NOT NULL DEFAULT 0,
    dek_wrapped bytea NULL,
    last_claimed_at timestamptz NULL, started_at timestamptz NULL, ready_at timestamptz NULL, confirmed_at timestamptz NULL,
    finished_at timestamptz NULL, expires_at timestamptz NULL, purged_at timestamptz NULL, error_code text NULL,
    created_at timestamptz NOT NULL DEFAULT now(), created_by uuid NOT NULL, updated_at timestamptz NULL, updated_by uuid NULL,
    row_version bigint NOT NULL DEFAULT 0,
    CONSTRAINT fk_cd_batches_tenants FOREIGN KEY (tenant_id) REFERENCES identity.tenants (id) ON DELETE RESTRICT,
    CONSTRAINT fk_cd_batches_users FOREIGN KEY (requested_by_user_id) REFERENCES identity.users (id) ON DELETE RESTRICT,
    CONSTRAINT ck_cd_batches_user_principal CHECK (principal_type <> 'usuario' OR requested_by_user_id IS NOT NULL),
    CONSTRAINT ck_cd_batches_dek_active CHECK (status IN ('completado','completado_parcial','fallido','cancelado','expirado') OR dek_wrapped IS NOT NULL),
    CONSTRAINT ck_cd_batches_purged CHECK (purged_at IS NULL OR dek_wrapped IS NULL)
);
-- 1 lote activo por principal (409 lote_activo)
CREATE UNIQUE INDEX IF NOT EXISTS uq_cd_batches_active_per_principal ON tramites.carga_documentos_batches (principal_key)
    WHERE status IN ('subiendo','en_cola','analizando','listo_revision','confirmando');
-- Idempotencia por envío, por compañía
CREATE UNIQUE INDEX IF NOT EXISTS uq_cd_batches_idempotency ON tramites.carga_documentos_batches (tenant_id, idempotency_key) WHERE idempotency_key IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_cd_batches_channel ON tramites.carga_documentos_batches (tenant_id, channel, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_cd_batches_tenant_created ON tramites.carga_documentos_batches (tenant_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_cd_batches_claim ON tramites.carga_documentos_batches (last_claimed_at NULLS FIRST, created_at)
    WHERE status IN ('en_cola','analizando','confirmando');
CREATE INDEX IF NOT EXISTS ix_cd_batches_purge ON tramites.carga_documentos_batches (expires_at) WHERE purged_at IS NULL AND expires_at IS NOT NULL;

CREATE TABLE IF NOT EXISTS tramites.carga_documentos_batch_tramites (   -- el conjunto congelado y ya validado por visibilidad
    id uuid NOT NULL DEFAULT uuidv7(), CONSTRAINT pk_carga_documentos_batch_tramites PRIMARY KEY (id),
    tenant_id uuid NOT NULL, batch_id uuid NOT NULL, procedure_instance_id uuid NOT NULL,
    tramite_code text NOT NULL, plate text NULL, procedure_id text NOT NULL,
    vin text NULL,                                  -- para el cruce de VIN en la revisión
    requested_reference text NULL,                  -- ID o placa con que el canal identificó el trámite (NULL si vino por selección)
    CONSTRAINT fk_cd_bt_batches FOREIGN KEY (batch_id) REFERENCES tramites.carga_documentos_batches (id) ON DELETE CASCADE,
    CONSTRAINT fk_cd_bt_instances FOREIGN KEY (procedure_instance_id) REFERENCES tramites.procedure_instances (id) ON DELETE RESTRICT,
    CONSTRAINT uq_cd_bt_batch_instance UNIQUE (batch_id, procedure_instance_id)
);
CREATE INDEX IF NOT EXISTS ix_cd_bt_tenant_batch ON tramites.carga_documentos_batch_tramites (tenant_id, batch_id);
CREATE INDEX IF NOT EXISTS ix_cd_bt_instance ON tramites.carga_documentos_batch_tramites (procedure_instance_id);

CREATE TABLE IF NOT EXISTS tramites.carga_documentos_files (
    id uuid NOT NULL DEFAULT uuidv7(), CONSTRAINT pk_carga_documentos_files PRIMARY KEY (id),
    tenant_id uuid NOT NULL, batch_id uuid NOT NULL,
    parent_file_id uuid NULL,                       -- entrada de un zip → archivo zip padre
    target_instance_id uuid NULL,                   -- NULL = sin asignar
    original_name text NOT NULL, folder_code text NULL,
    mimetype text NOT NULL, size_bytes bigint NOT NULL CONSTRAINT ck_cd_files_size CHECK (size_bytes > 0),
    sha256 text NOT NULL, storage_path text NULL,   -- NULL tras la purga
    is_zip boolean NOT NULL DEFAULT false,
    analysis_status text NOT NULL DEFAULT 'pendiente' CONSTRAINT ck_cd_files_analysis CHECK (analysis_status IN ('pendiente','analizando','analizado','error')),
    attempts smallint NOT NULL DEFAULT 0, lease_until timestamptz NULL,
    proposed_doc_tipo text NULL, doc_tipo_source text NULL CONSTRAINT ck_cd_files_source CHECK (doc_tipo_source IS NULL OR doc_tipo_source IN ('nombre','ocr','manual')),
    ocr_state text NOT NULL DEFAULT 'sin_prompt' CONSTRAINT ck_cd_files_ocr_state CHECK (ocr_state IN ('ok','no_disponible','omitido_interruptor','sin_prompt')),
    ocr_ok boolean NULL, ocr_data jsonb NULL, ocr_message text NULL,
    error_code text NULL,
    decision_include boolean NULL, decision_doc_tipo text NULL, decision_instance_id uuid NULL, decision_replace boolean NOT NULL DEFAULT false,
    confirm_status text NOT NULL DEFAULT 'pendiente' CONSTRAINT ck_cd_files_confirm CHECK (confirm_status IN ('pendiente','adjuntado','omitido','fallido','descartado')),
    confirm_reason_code text NULL, attachment_id uuid NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NULL, row_version bigint NOT NULL DEFAULT 0,
    CONSTRAINT fk_cd_files_batches FOREIGN KEY (batch_id) REFERENCES tramites.carga_documentos_batches (id) ON DELETE CASCADE,
    CONSTRAINT fk_cd_files_parent FOREIGN KEY (parent_file_id) REFERENCES tramites.carga_documentos_files (id) ON DELETE CASCADE,
    CONSTRAINT fk_cd_files_target FOREIGN KEY (target_instance_id) REFERENCES tramites.procedure_instances (id) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS ix_cd_files_tenant_batch ON tramites.carga_documentos_files (tenant_id, batch_id);
CREATE INDEX IF NOT EXISTS ix_cd_files_claim ON tramites.carga_documentos_files (batch_id, analysis_status, lease_until) WHERE analysis_status IN ('pendiente','analizando');
CREATE INDEX IF NOT EXISTS ix_cd_files_target ON tramites.carga_documentos_files (target_instance_id) WHERE target_instance_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS tramites.carga_documentos_audit (   -- append-only (Ley 1581): quién, cuándo, qué trámites, qué se adjuntó
    id uuid NOT NULL DEFAULT uuidv7(), CONSTRAINT pk_carga_documentos_audit PRIMARY KEY (id),
    tenant_id uuid NOT NULL, batch_id uuid NOT NULL, event text NOT NULL
        CONSTRAINT ck_cd_audit_event CHECK (event IN ('lote_creado','analisis_listo','lote_confirmado','lote_finalizado','lote_cancelado','lote_purgado','interruptor_ocr_apagado','idempotencia_repetida')),
    actor_user_id uuid NULL, detail jsonb NULL, created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_cd_audit_tenant_batch ON tramites.carga_documentos_audit (tenant_id, batch_id, created_at);
-- Para las 5 tablas con tenant_id: ENABLE ROW LEVEL SECURITY + policy tenant_isolation (decorativa, patrón DDL 133).
-- Sin trg_audit_log en batches (dek_wrapped) ni en files (ocr_data lleva datos de personas): E6 de ADR-0070.
-- Triggers tr_..._row_version en batches, files y settings.
```

Notas para database-agent: `procedure_instances` puede tener otro nombre de tabla (confirmar con el checklist §A); `tramites.carga_documentos_settings` puede fusionarse con la de `admin` si se prefiere una sola fila de parámetros. El `CHECK total_tramites <= 100` coincide con el tope funcional; si el PO lo sube, se cambia por DDL nuevo.

## 7. Seguridad multi-tenant

1. **Conjunto congelado.** `POST /faltantes` y `POST /lotes` resuelven los trámites visibles con el mismo filtro del listado (tenant del JWT, alcance de clientes del OT con sus tres modos incluido «excepto reservados» ADR-0099, compañía elegida por el Super Admin vía `X-Tenant-Id`). Solo ese conjunto entra a `carga_documentos_batch_tramites`.
2. **Nunca búsqueda global.** El cruce del zip (carpeta `ID_placa/`) y el `instanceId` por archivo se resuelven **contra el conjunto del lote**, no contra `procedure_instances`. No hay consulta por ID/placa a toda la tabla, así que no hay oráculo ni por contenido ni por tiempo. De la carpeta solo se lee el ID (la placa del nombre se ignora). Todo lo no encontrado recibe el mismo texto: «No encontramos este trámite entre los seleccionados.»
3. **`noDisponibles` homogéneo:** un id inexistente, de otra compañía, fuera del alcance OT o en estado no editable no se distingue por el texto de «no encontrado»; los no editables sí dicen «ya no admite cambios» porque son trámites que el usuario sí ve.
4. **Dueño del lote.** Todo endpoint `/lotes/{id}*` filtra por `requested_by_user_id = sub` y `tenant_id`; ajeno = 404 (no 403). Un lote activo por usuario.
5. **Revalidación al confirmar.** El worker re-lee cada trámite con el `tenant_id` del lote (nunca el de una entrada de archivo), comprueba `AllowsUploadInState` y que el solicitante sigue con acceso (rol activo y alcance OT vigente). Un alcance recortado entre la subida y la confirmación → `acceso_revocado`: «Ya no tienes acceso a este trámite.» y el archivo se omite.
6. **El worker no tiene JWT:** el `tenant_id` va explícito en cada consulta (como el procesador de consolidados) y se prueba con un test de arquitectura: ninguna consulta del módulo sin filtro de tenant, y ningún `IgnoreQueryFilters`.
7. **Sin datos personales en logs:** ni nombres de archivo, ni `ocr_data`, ni placa; solo ids de lote/archivo y códigos.
8. **Zip hostil:** límite de entradas, de bytes descomprimidos por entrada (20 MB) y total (`max_total_mb`), sin confiar en la cabecera; se descartan rutas con `..`, absolutas, `__MACOSX` y archivos ocultos; el zip con contraseña o dañado → «No se pudo abrir el comprimido: puede estar dañado o tener contraseña.»; no se expanden zips anidados («Los zip dentro de zip no se procesan.»).

## 8. Veredicto OCR (VIN y placa) y fallos de OCR (no bloquea)

**Veredicto.** Doble cruce, calculado en la revisión por el módulo nuevo `evaluarCargaDocumentos.ts`:
1. VIN, validez de tipo y `ok` de la API: se importa y reutiliza `evaluateOcr` **sin modificarla**.
2. Placa: lógica **nueva y propia de la carga masiva**. Compara la placa que el documento trae en sus campos (`placa`, `vehiculo_placa`, según el prompt del tipo; el backend lista los campos por tipo al leer `DocumentOcrPrompts`) con la del trámite, normalizadas (mayúsculas, sin espacios ni guiones). Si el documento no trae placa, no se rechaza (igual que el VIN ausente). Si no coincide: `rechazado` con código `placa_mismatch` y texto «La placa del documento ({placa}) no coincide con la del trámite.»
3. Resultado: `verified` (sin hallazgos), `rejected` (+ código) o `skipped` (+ motivo `ocr_no_disponible`/`sin_prompt`/`omitido_interruptor`). Es lo que viaja en `ocrStatus`/`ocrReason` al confirmar. Informativo (ADR-0085), no compuerta.
No se modifica `evaluateOcr` ni la validación del trámite. Si un canal sin UI necesita el veredicto, la misma regla se replica en un evaluador de servidor (Application) con una prueba de paridad.

**Fallos de OCR**

| Situación | `ocr_state` | Efecto |
|-----------|-------------|--------|
| Interruptor apagado | `omitido_interruptor` | Tipo por nombre o selector; sin llamada a IA |
| Tipo sin prompt (`!DocumentOcrPrompts.IsSupported`) | `sin_prompt` | Se carga sin validación |
| Error del proveedor, timeout, JSON ilegible, WEBP | `no_disponible` | Se conserva el archivo; la revisión muestra «OCR no disponible»; se puede cargar |
| OCR devuelve `ok=false` o no coincide (VIN, placa o tipo) | `ok` con datos | En la revisión el veredicto lo deja **desmarcado** (decisión 4); el usuario puede marcarlo |
| Clasificador sin documentos reconocidos | `ok`, `proposed_doc_tipo = NULL` | «Sin asignar» en la revisión |

Un error de IA se reintenta hasta `max_item_attempts` (2); agotados, `no_disponible`, y el archivo sigue. Un fallo de infraestructura (almacenamiento) en el análisis marca `analysis_status = error` con `error_code` y el lote sigue con los demás.

## 9. Interruptor global

Almacenamiento: `admin.carga_documentos_ocr_settings` (fila única). Lectura: `ICargaDocumentosOcrSwitch` (singleton con caché de 15 s; escribe invalida la caché local) consultado por el worker **antes de cada archivo**, y por `GET /config` y `GET /lotes/{id}` para la UI. Apagado: el lote nuevo y los archivos aún no analizados de un lote en curso van sin OCR. Un lote ya listo para revisión conserva lo que leyó. Escritura: handler `SaveCargaDocumentosOcrHandler` con la misma forma que `SaveRuntContingencyHandler` (valida motivo, guarda, escribe auditoría de plataforma con `TenantId = null` sin revertir si la auditoría falla). Pantalla: sección «Lectura OCR en la carga masiva» en Admin FLIT › Trámites junto a la contingencia RUNT (`frontend/app/admin/plataforma/contingencia-runt/`), con modal de motivo. No afecta `POST /ocr/{tipo}` ni el OCR dentro del trámite.

Diferencia consciente con la contingencia RUNT: aquella guarda el valor en core-consultas por gRPC porque core-consultas lo aplica; aquí el consumidor es core-api, así que el valor se guarda en core-api (ADR-0100, subdecisión B).

## 10. Límites

| Límite | Valor | Dónde se aplica |
|--------|-------|-----------------|
| Trámites por lote | 100 | `faltantes`, `lotes` y `CHECK` de BD; 422 `excede_tope_tramites` |
| Peso por adjunto | 20 MB (`AttachmentRules.MaxSizeBytes`) | subida de archivo y entrada de zip |
| Zip | 200 MB por defecto, configurable (`max_zip_mb`, 1–1024) | endpoint de archivos |
| Archivos por lote | 600 por defecto (`max_files_per_batch`) | endpoint de archivos y expansión del zip |
| Total del lote | 600 MB por defecto (`max_total_mb`) | creación de archivos y expansión del zip |
| `MaxRequestBodySize` | `null` solo en `POST /lotes/{id}/archivos`, acotado por la validación propia (precedentes `ExternalAttachmentEndpoints.cs:49`, `OtCajaEndpoints.cs:162`). Se sube 1 archivo por petición para no repetir el 413 de `/ocr/lote` (32 MB) | endpoint |
| Formatos | PDF, JPG, PNG, WEBP por magic bytes | subida |
| Páginas por PDF para OCR | 100 (igual que el cargue masivo) | worker, con `IPdfPageExtractor.CountPages`; si lo supera se carga sin OCR («Tiene {n} páginas; se cargó sin lectura automática.») |
| Concurrencia IA | `item_slots` = 2 | worker |
| Lote activo por usuario | 1 | índice único parcial |

Los topes de la tabla son parámetros de `tramites.carga_documentos_settings`; los de 100 y 20 MB son contrato funcional y no se editan.

## 11. Purga de temporales

- `CargaDocumentosPurgaProcessor` (nuevo, no modifica `ConsolidadoLotePurgaProcessor`): cada ciclo busca lotes con `expires_at <= now()` y `purged_at IS NULL`.
- `expires_at`: terminal + `retention_hours` (24 h); `listo_revision` sin confirmar → 24 h desde `ready_at`; `subiendo` abandonado → 2 h desde la última subida.
- Purga: pone `dek_wrapped = NULL` (borrado criptográfico, porque `Delete` del file-manager es no-op), `storage_path = NULL`, `ocr_data = NULL`, `ocr_message = NULL`, `purged_at = now()`, estado `expirado` si no era terminal, y escribe `lote_purgado` en la auditoría. Se conservan nombre, tipo, trámite y resultado para consultar el resultado.
- Cancelar un lote hace lo mismo de inmediato.
- Un adjunto ya cargado al trámite **no** depende de esta purga: `UploadAttachmentHandler` lo guardó con su propia copia.

## 12. Consumo de IA (ADR-0090)

El worker abre `IIaConsumoAmbito.Abrir(IaProcesosTramites.OcrLote, placa, IaProcesosTramites.EntidadTramite, instanceId)` para la clasificación y `Abrir(IaProcesosTramites.OcrDocumento, …)` para el análisis, por archivo. Con esto cada llamada al proveedor queda en el registro con placa y trámite. **No se agrega proceso al catálogo del contrato ia-consumo** en esta entrega (decisión del usuario), así que no hay cambio de contrato ni de core-consultas. Opción futura: agregar `ocr_carga_masiva` para distinguir el gasto de la carga masiva del del wizard (cambio de contrato). El ámbito es ambiental (async local): se abre dentro de la tarea del archivo, nunca en el constructor del worker.

## 13. Lista EXACTA de archivos

Rutas de `services/core-api/src/` salvo que se indique. «Nuevo» = crear; «Mod» = modificar (solo registros y mapeos aditivos).

### 13.1 Base de datos (database-agent)

| Acción | Archivo |
|--------|---------|
| Nuevo | `Flit.Infrastructure/Persistence/Sql/Ddl/216-Epica14676-carga-documentos-ocr-interruptor.sql` |
| Nuevo | `Flit.Infrastructure/Persistence/Sql/Ddl/217-Epica14676-carga-documentos-lotes.sql` |
| Nuevo | `Flit.Infrastructure/Migrations/2026121xxxxxxx_Epica14676_CargaDocumentosOcrInterruptor.cs` + `.Designer.cs` (ejecuta DDL 216) |
| Nuevo | `Flit.Infrastructure/Migrations/2026121xxxxxxx_Epica14676_CargaDocumentosLotes.cs` + `.Designer.cs` (ejecuta DDL 217) |
| Mod | `Flit.Infrastructure/Migrations/FlitDbContextModelSnapshot.cs` (se regenera) |

El sello de tiempo de la migración lo fija database-agent al generarla. Sin `Designer.cs` o los atributos inline la migración no corre.

### 13.2 Backend

| Capa | Acción | Archivo |
|------|--------|---------|
| Domain (`Flit.Tramites.Domain`) | Nuevo | `Entities/CargaDocumentosBatch.cs`, `CargaDocumentosBatchTramite.cs`, `CargaDocumentosFile.cs`, `CargaDocumentosAudit.cs`, `CargaDocumentosSettings.cs` |
| Domain | Nuevo | `Repositories/ICargaDocumentosRepository.cs` |
| Domain | Nuevo | `CargaDocumentos/CargaDocumentosEstados.cs` (constantes de estado y `motivoCodigo`) |
| Application (`Flit.Tramites.Application`) | Nuevo | `UseCases/CargaDocumentos/GetFaltantesDocumentalesHandler.cs` (+ DTOs) |
| Application | Nuevo | `UseCases/CargaDocumentos/GenerarPlantillaCargaHandler.cs` |
| Application | Nuevo | `UseCases/CargaDocumentos/CrearLoteCargaDocumentosHandler.cs`, `SubirArchivoCargaDocumentosHandler.cs`, `IniciarLoteCargaDocumentosHandler.cs`, `CancelarLoteCargaDocumentosHandler.cs` |
| Application | Nuevo | `UseCases/CargaDocumentos/GetLoteCargaDocumentosHandler.cs`, `GetRevisionCargaDocumentosHandler.cs`, `ConfirmarLoteCargaDocumentosHandler.cs`, `GetResultadoCargaDocumentosHandler.cs` |
| Application | Nuevo | `UseCases/CargaDocumentos/CargaDocumentosAnalizador.cs` (analiza un archivo: nombre → OCR; usa `IDocumentOcrAnalyzer` y `IDocumentBatchClassifier` por inyección) |
| Application | Nuevo | `UseCases/CargaDocumentos/CargaDocumentosCargador.cs` (adjunta un archivo vía `UploadAttachmentHandler`) |
| Application | Nuevo | `UseCases/CargaDocumentos/ZipPlantillaLector.cs` (expansión con límites; no reutiliza `AnalyzeBatchHandler.ExpandZip`, que es privado) |
| Application | Nuevo | `Storage/ICargaDocumentosTemporales.cs`, `ICargaDocumentosOcrSwitch.cs`, `ICargaDocumentosVisibilidad.cs` (recibe el principal de canal) |
| Application | Nuevo | `UseCases/CargaDocumentos/CargaDocumentosPrincipal.cs` (tipo, id, tenant, alcance), `ICargaDocumentosResultadoNotifier.cs` + `NoopCargaDocumentosResultadoNotifier.cs` (punto de extensión), `CargaDocumentosIdempotencia.cs`, `CargaDocumentosResolverTramites.cs` (por ID o placa dentro del alcance) |
| Application | **Mod (excepción aditiva, §3.2)** | `UseCases/ProcedureInstances/AttachmentsCommand.cs`: `UploadAttachmentInput` (+`OcrStatus`, `OcrReason` opcionales) y `UploadAttachmentHandler` (los copia a la entidad). Nada más del archivo |
| Tests | **Nuevo/Mod** | Pruebas de regresión de `UploadAttachmentHandler` y del endpoint multipart existente (sin veredicto = sin cambios) |
| Infrastructure | Nuevo | `Persistence/Configurations/Tramites/CargaDocumentos*Configuration.cs` (5) |
| Infrastructure | Nuevo | `Persistence/Repositories/CargaDocumentosRepository.cs` (reclamo `SKIP LOCKED` con SQL parametrizado, `tenant_id` explícito) |
| Infrastructure | Nuevo | `CargaDocumentos/CargaDocumentosTemporales.cs` (cifrado AES-GCM por lote, DEK con Data Protection; cliente file-manager) |
| Infrastructure | Nuevo | `CargaDocumentos/CargaDocumentosVisibilidad.cs` (invoca el filtro del listado y `IOtUserClientScopeResolver`) |
| Infrastructure | Nuevo | `CargaDocumentos/CargaDocumentosOcrSwitch.cs` (caché 15 s) |
| Infrastructure | Nuevo | `Messaging/CargaDocumentosProcessor.cs`, `Messaging/CargaDocumentosPurgaProcessor.cs` |
| Admin.Application | Nuevo | `Plataforma/CargaDocumentosOcr/CargaDocumentosOcr.cs` (get/save, auditoría, igual forma que `RuntContingency.cs`) |
| Api | Nuevo | `Endpoints/Tramites/CargaDocumentosEndpoints.cs` |
| Api | Nuevo | `Endpoints/AdminCargaDocumentosOcrEndpoints.cs` (permiso `carga_documentos_ocr.manage`) |
| Api | Mod | `Hosting/ApiEndpoints.cs` (registrar los dos `Map…`) |
| Api/Infra | Mod | `Flit.Infrastructure/InfrastructureExtensions.cs` (DI, `AddHostedService` de los dos procesadores); `Flit.Admin.Application/DependencyInjection.cs` (handler del interruptor) |
| Seguridad | Mod | `Flit.Infrastructure/Security/DevelopmentAuthSeeder.cs` (sembrar `carga_documentos_ocr.manage` solo a SuperAdmin, patrón `SeedRuntContingencyPermissionsAsync`). Los endpoints de carga usan el permiso existente de adjuntar documentos (sin permiso nuevo) |
| Tests | Nuevo | `tests/**/CargaDocumentos*Tests.cs` (faltantes, aislamiento, reclamo, confirmación, purga, zip hostil, interruptor, arquitectura de tenant) |
| Contrato | Mod (al aprobar el ADR) | `contracts/openapi/core-api.v1.yaml` con el fragmento de §5.12 |

### 13.3 Frontend

| Acción | Archivo |
|--------|---------|
| Nuevo | `frontend/lib/api/carga-documentos-client.ts`, `frontend/lib/api/types/carga-documentos.ts` |
| Nuevo | `frontend/hooks/useCargaDocumentosLote.ts` (estado del lote, polling, rehidratación con `GET /lotes/activo`) |
| Nuevo | `frontend/components/operacion/carga-documentos/CargaDocumentosModal.tsx` (pestañas «Por trámite» / «Zip con plantilla») |
| Nuevo | `.../CargaDocumentosFilaTramite.tsx`, `.../CargaDocumentosZipPaso.tsx`, `.../CargaDocumentosRevision.tsx`, `.../CargaDocumentosResultado.tsx` |
| Nuevo | `.../CargaDocumentosTracker.tsx` (tarjeta flotante hermana de `LoteDescargaTracker`; usa `Cargador`) |
| Nuevo | `.../evaluarCargaDocumentos.ts` (importa `evaluateOcr` para el VIN y agrega la comparación de placa nueva; aplica el desmarcado) |
| Mod | `frontend/components/operacion/TramitesTable.tsx` (cambio ADITIVO: la barra de selección muestra «Cargar documentos» con el mismo permiso que adjuntar documentos; el comportamiento actual de la tabla no cambia) |
| Mod | `frontend/app/tramites/page.tsx` (agregar el botón «Cargar documentos» como `children` de `BarraSeleccionLote` y montar el tracker) |
| Nuevo | `frontend/components/admin/plataforma/carga-documentos-ocr/CargaDocumentosOcrPanel.tsx` y su modal de motivo |
| Mod | `frontend/components/admin/plataforma/contingencia-runt/ContingenciaRuntPage.tsx` (solo montar la nueva sección junto a la contingencia; el panel RUNT no cambia) |
| Nuevo | `frontend/lib/manual/` artículos de «Cargar documentos en lote» (skill `flit-manual-updater`) |
| Nuevo | Pruebas de componentes y de cliente (`__tests__`) |

### 13.4 Infra

`nginx` / ingress: `client_max_body_size` ≥ `max_zip_mb` para la ruta `/api/v1/tramites/carga-documentos/lotes/*/archivos`. Variable de bucket de pruebas local distinta de PDN.

### 13.5 NO se toca (marcado explícito)

Ninguno de estos archivos aparece en las tablas anteriores como creación ni modificación:

- `frontend/components/operacion/DocumentChecklist.tsx`, `BatchDropzone`, `BatchReviewPanel.tsx`, `frontend/hooks/useProcedureBatchUpload.ts`
- `Flit.Tramites.Application/Ocr/AnalyzeBatchHandler.cs`, `POST /tramites/ocr/lote` (`OcrEndpoints.cs`)
- `AttachmentRules` y el resto de `AttachmentsCommand.cs` (de `UploadAttachmentHandler` solo cambian los dos parámetros opcionales de §3.2), `ChecklistQuery.cs`
- `BulkTramites*`, `CargaMasivaModal` (Excel), descarga masiva de consolidados (`ConsolidadoLote*`, `LoteDescargaTracker`, `LoteDescargaAlertCard`), Convenio, preferencias de documentos
- `PrendaForm`, `VehicleTransformationsCard`, `ActorsForm` (solo lectura de sus fuentes en backend)
- `BarraSeleccionLote.tsx`, `useSeleccionLote.ts` (se usan por `children` y por import)
- `IAttachmentStorage` y `FileManagerAttachmentStorage` (el temporal usa un puerto propio)
- `frontend/hooks/useProcedureDocuments.ts` y `evaluateOcr` (solo se importa; la comparación de placa es código nuevo aparte)

`frontend/app/tramites/page.tsx`, `TramitesTable.tsx` y `ContingenciaRuntPage.tsx` se modifican solo para montar piezas nuevas; su comportamiento actual no cambia.

## 14. Notas operativas por agente

- **Database**: DDL 216 y 217; verificar nombre real de `procedure_instances`; RLS decorativa; sin `trg_audit_log` en batches y files; `Designer.cs`.
- **Backend**: orden sugerido: (F1) faltantes + plantilla; (F2) lote, archivos, worker de análisis, revisión; (F3) confirmación, resultado, purga; (F4) interruptor. Reclamo por archivo con lease > timeout. `UploadAttachmentHandler` recibe el `Stream` descifrado, `uploadedBy = solicitante` y `OcrStatus`/`OcrReason` (opcionales). No registrar nombres ni contenido OCR en logs. Verificar cómo el worker fija el tenant en el repositorio de instancias (ver `ConsolidadoLoteProcessor`).
- **Frontend**: indicador de carga siempre `Cargador`/`VehicleLoader`; modal normal; tabla con `table-styles`; subir archivos de a uno con progreso; la ventana se cierra al iniciar y sigue la tarjeta; rehidratar con `GET /lotes/activo`.
- **QA**: ver riesgos; casos clave: selección con id de otra compañía (mismo texto), OT con alcance recortado, OCR apagado, OCR con error, FLITO cargó primero, reemplazo individual y masivo, `otro` se agrega, trámite pasó a Asignado entre subida y confirmación, zip con carpeta no seleccionada, zip hostil, recarga de página durante el análisis.
- **Security**: revisar cifrado por lote, retención y purga, oráculo de existencia, `ocr_data`, límites de zip.
- **Infra**: tope de cuerpo, bucket de pruebas, observar `item_slots` frente a límites de tasa del proveedor de IA.

## 15. Riesgos y mitigaciones

| # | Riesgo | Prob. | Impacto | Mitigación |
|---|--------|-------|---------|------------|
| R1 | `prenda_*` cargado sin decisión vigente se borra en el siguiente `PUT /prenda` (Bug #13240) | Alta | Alto | Prenda `cargableEnLote=false` sin decisión vigente, con motivo claro; prueba de regresión |
| R2 | Acreedor y entidad no vienen en el archivo | Alta | Medio | Mensaje «Se completa en el trámite.»; no se prellena nada |
| R3 | Cámara de Comercio/escritura dependen del rol del actor | Media | Medio | Nombre sugerido con el rol; `CamaraComercioRequirementResolver` por actor; el selector solo ofrece los códigos por rol del trámite |
| R4 | Oráculo de existencia entre compañías | Baja | Crítico | Cruce solo contra el conjunto congelado; texto único; 404 homogéneo; pruebas de seguridad dedicadas |
| R5 | Datos de personas en temporales y `ocr_data` | Media | Alto | Cifrado por lote, retención 24 h, borrado criptográfico, `ocr_data` anulado, sin trg de auditoría genérica, sin logs |
| R6 | Mientras el file-manager no borre, queda texto cifrado huérfano hasta 30 días | Alta | Bajo | Inservible sin la DEK; declarado en ADR |
| R7 | Zip bomb o zip con rutas maliciosas | Media | Alto | Límites por entrada/total/número; descarte de rutas; sin anidados; prueba hostil |
| R8 | 413 por cuerpo grande (como `/ocr/lote`, 32 MB) | Media | Medio | Un archivo por petición; override acotado; `client_max_body_size` en infra |
| R9 | Costo y límite de tasa del proveedor de IA | Media | Medio | `item_slots`, un lote activo por usuario, interruptor global inmediato (≤ 15 s), nombre sugerido evita clasificar |
| R10 | El cambio aditivo en `UploadAttachmentInput`/`UploadAttachmentHandler` afecta el camino de adjuntos en PDN | Baja | Alto | Parámetros opcionales con default `null`; pruebas de regresión de la subida multipart; revisión de code-review explícita de ese archivo |
| R11 | Cruce de placa nuevo con falsos rechazos (formatos, OCR leyó mal) | Media | Medio | Normalización, ausencia no rechaza, el veredicto es informativo y el usuario puede marcar el documento |
| R12 | Doble carga del mismo tipo con FLITO en paralelo («gana quien carga primero») | Baja | Medio | `SaveGanaElPrimero` lo cubre dentro de `UploadAttachmentHandler`; se mapea a `gano_flito` |
| R13 | Trámite cambia de estado entre revisión y confirmación | Media | Medio | Revalidación en el worker con `AllowsUploadInState`; `no_editable` con motivo |
| R14 | Alcance del OT recortado entre subida y confirmación | Baja | Alto | Revalidación del acceso al confirmar (`acceso_revocado`) |
| R15 | Caída del worker a mitad | Media | Medio | Lease por archivo, reintento y confirmación idempotente: `attachment_id` ya puesto → no se vuelve a subir |
| R16 | Pruebas locales escriben en el bucket de PDN (`appsettings.Development`) | Media | Alto | Bucket distinto o mock del puerto `ICargaDocumentosTemporales`; aviso al equipo |
| R17 | Dos patrones de lote en el repo | Alta | Bajo | Deuda declarada en ADR; sin unificación en esta épica |
| R18 | Un PDF multi-documento propone un solo tipo | Media | Bajo | Mayor confianza + aviso; recorte/división = fase 2 |
| R20 | Costuras de canal sin uso hoy (columnas, notifier, idempotencia) | Baja | Bajo | Solo el canal `tramites` y la confirmación `manual` están activos; pruebas de que lo previsto responde 422 |
| R21 | Identificación por placa en canales futuros enumera trámites | Media | Alto | Siempre dentro del alcance del principal; texto único para «no encontrado»; `placa_ambigua` sin revelar datos; límite de intentos por principal al construir el canal |
| R19 | Número de DDL en colisión con otra rama | Media | Medio | Verificar contra `origin/develop` al abrir el PR (216 y 217 libres hoy) |

## 16. Decisiones resueltas (antes preguntas abiertas)

| # | Tema | Resolución del usuario |
|---|------|------------------------|
| O-1 | `OcrStatus` en el adjunto | Sí se guarda; cambio aditivo y opcional en `UploadAttachmentInput` (§3.2), con regresión |
| O-2 | Cruce de placa | Sí; lógica nueva de la carga masiva, sin tocar `evaluateOcr` (§8) |
| O-3 | PDF con varios documentos | Mayor confianza + aviso; recorte = fase 2 |
| O-4 | Proceso de IA nuevo | No ahora; `ocr_lote`/`ocr_documento`; `ocr_carga_masiva` como opción futura |
| O-5 | Carpeta del ADR | `docs/decisions/ADR-0100` |
| — | Interruptor | En Plataforma junto a la contingencia RUNT |
| — | Zip | 200 MB por defecto, configurable |
| — | Permiso | El de adjuntar documentos (cambio aditivo en `TramitesTable`) |
| — | Sprint | 20 |

Sigue pendiente para el Líder Técnico: aceptar el ADR-0100 y validar el nombre y los valores del catálogo de canales de la Épica #14296 para la columna `channel`.

## 17. Extensibilidad por canal (prevista, NO se construye ahora)

Objetivo: que ICT/integración, un formulario aparte o un buzón de correo con trámites consuman el servicio después sin rehacer el modelo. Sustento y tradeoff: ADR-0100, sección «Extensibilidad por canal».

| Costura | Qué existe hoy | Qué se activa después |
|---------|----------------|-----------------------|
| Canal/origen | Columnas `channel` (valor `tramites`, catálogo TramiteCanal de DDL 172), `principal_type` (`usuario`), `principal_key`; el servidor las fija desde el principal autenticado; índice `ix_cd_batches_channel` | Nuevos valores del catálogo de #14296 por canal |
| API sin dependencia de la UI | Handlers de Application sin `HttpContext`; reciben `CargaDocumentosPrincipal`; la UI es un cliente del mismo contrato | Endpoints propios de integración si hace falta, sobre los mismos handlers |
| Identificación del trámite | `instanceIds` (selección) y `tramites[{id, placa}]` en `faltantes` y `lotes`, resueltos por `CargaDocumentosResolverTramites` **dentro del alcance del principal**; `placa_ambigua` y texto único de «no encontrado» | Sin cambio |
| Confirmación | `confirmation_mode`: `manual` activo; `automatica_por_regla` válido en BD pero 422 `confirmacion_automatica_no_habilitada` | Una regla aprobada que dispare la misma fase de confirmación del worker |
| Idempotencia | `idempotency_key` + `request_hash` + índice único `(tenant_id, idempotency_key)`; cabecera `Idempotency-Key` | Sin cambio |
| Resultado | `GET /lotes/{id}` y `/resultado`; `ICargaDocumentosResultadoNotifier` (no-op) con evento `carga_documentos.lote_finalizado`; `result_notified_at` | Implementación de webhook, evento o correo |
| Autenticación | Usuario del JWT; `ICargaDocumentosVisibilidad` recibe el principal y resuelve alcance de trámites y de compañía | Credencial de integración ICT o remitente verificado de buzón, cada uno con su alcance; «un lote activo por principal» |

Alcance de esta entrega: solo las costuras (columnas, interfaces, idempotencia y resolución por ID/placa en el contrato) con pruebas de que lo no activado responde 422 y de que el canal `tramites` queda igual. Ningún canal nuevo se construye ni se prueba extremo a extremo.
