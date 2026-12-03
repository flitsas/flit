# ADR-0096: Diagnóstico guarda preferencias por usuario en su propio schema y filtra el Excel del lote por códigos de columna estables

**Fecha**: 2026-12-01
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT. La aceptación es exclusiva del Líder Técnico humano, en su propio PR (regla FLIT 15).
**Épica / Feature / HU**: épica #14776; Feature #14804 «Excel con nombre y columnas»; HUs #14812 (BE preferencia), #14813 (BE nombre y columnas), #14814 (FE selector).
**Tags**: arquitectura, backend, datos, diagnostico, excel, preferencias
**Supersedes**: ninguno.
**Contrato**: `contracts/openapi/diagnostico.v1.yaml` 1.8.0 (`leerPreferenciaColumnasExcel`, `guardarPreferenciaColumnasExcel`, parámetro `columnas` de `descargarExcelLote`).

## Contexto

- Hay una sola descarga de Excel con el catálogo `ColumnasExcel`: `GET /diagnosticos/{id}/excel` (`DescargaExcelLote`). La usan los lotes **Express** (un vehículo, «individual») y **Masivo** (lote por archivo).
- El nombre del archivo era `diagnostico-{8 primeros del id}.xlsx`; el lote ya tiene un nombre obligatorio de hasta 150 caracteres.
- El Excel es **evidencia** (`ServicioEvidencias`, una vigente por lote): misma huella → mismos bytes; si cambia, se regenera e invalida la anterior.
- core-diagnostico no tenía ninguna tabla de preferencias por usuario. core-api sí (`admin.user_ui_preferences`), pero core-diagnostico no la consume (solo gRPC de usuarios y empresas, ADR-0089).
- ADR-0072: aislamiento por filtro global EF (`IEntidadDeEmpresa`), sin RLS y sin FK a `identity.*` (otra base).
- Decisiones del PO (2026-12-01): ninguna columna obligatoria (mínimo una); sin preferencia, todas las columnas del reporte actual y el Excel idéntico al de hoy; el catálogo es exactamente el conjunto de encabezados actual de la hoja «Vehículos»; individual = Express y masivo = lote Masivo comparten descarga y preferencia.

## Decisión

**A1 + B1 + C1 + D1.**

- **A1 — Tabla propia `diagnostico.preferencias_usuario`** (`S5_PreferenciasUsuario`): `tenant_id`, `usuario_id` (`@pii:low`, `sub` del token), `clave` (CHECK `EXCEL_COLUMNAS`), `valor jsonb`, `actualizada_en`, `xmin`; único `(tenant_id, usuario_id, clave)`. Clase (a) de ADR-0072, cumple (d) 1–8 sin excepción. Se guardan las columnas **excluidas** (`{"version":1,"excluidas":[…]}`) y la API expone las seleccionadas = catálogo − excluidas: sin fila, todas; una columna nueva del catálogo sale marcada. El filtro por usuario es explícito (`UsuarioId == sub`) además del filtro de empresa.
- **B1 — Query `columnas=` con la preferencia como respaldo.** Presente manda; ausente, la preferencia; sin preferencia, todas. Todas las columnas del alcance → el camino de evidencia de siempre (mismos bytes). Un subconjunto se genera al vuelo desde las mismas hojas y **no** se guarda como evidencia. 400 `EXCEL_SIN_COLUMNAS` y `COLUMNA_EXCEL_DESCONOCIDA` con `campo: "columnas"`, después del 404/409.
- **C1 — Código estable por columna** en `ColumnasExcel` (90 códigos, `^[a-z0-9_]+(\.[a-z0-9_]+)?$`), independiente del rótulo. `Encabezados()`, la huella y `VersionPlantilla` no cambian.
- **D1 — Nombre del archivo = nombre del lote normalizado** (NFC, sin controles, bidi ni `\ / : * ? " < > |`, espacios colapsados, sin puntos/espacios finales ni puntos iniciales, reservado de Windows con prefijo `diagnostico-`, máximo 100 caracteres sin partir pares sustitutos) + `.xlsx`, con `filename*=UTF-8''`. Vacío → `diagnostico-{8 primeros del id}.xlsx`.

## Alternativas consideradas

| | Opción | Pros | Contras |
|---|---|---|---|
| A1 | Tabla propia en `diagnostico` (**elegida**) | Dentro del servicio; la lee el servidor al descargar sin red; genérica por `clave` | Migración nueva; segunda tabla de preferencias en el ecosistema; huérfanas si la plataforma borra el usuario (inocuo) |
| A2 | Reusar `admin.user_ui_preferences` de core-api | Sin migración; una sola base de preferencias | Toca core-api, proto y cliente gRPC; cada descarga depende de core-api |
| A3 | `localStorage` del navegador | Sin backend | No viaja entre equipos; el servidor no puede aplicar la preferencia |
| B1 | Query `columnas=` + preferencia (**elegida**) | Descarga sin estado oculto; funciona aunque falle el guardado | URL de hasta ~2,5 KB |
| B2 | Solo preferencia en servidor | Una fuente de verdad | Obliga a guardar antes de descargar; carrera PUT/GET |
| B3 | `POST /excel` con cuerpo | Sin límite de URL | Un POST para leer; rompe el patrón GET |
| C1 | Código estable por columna (**elegida**) | Cambiar un rótulo no rompe preferencias | 90 códigos que mantener |
| C2 | Texto del encabezado | Sin catálogo nuevo | Tildes y «—» en la URL; un cambio de rótulo invalida preferencias en silencio |
| C3 | Por fuente (grupo) | UI corta | No cumple «subconjunto de columnas» |
| D1 | Nombre Unicode normalizado + `filename*` (**elegida**) | Es el nombre que escribió el usuario | Más reglas que probar |
| D2 | Slug ASCII | Sin sorpresas de codificación | Ya no es el nombre del usuario |
| D3 | Nombre + sufijo del id | Únicos entre homónimos | No es literalmente el nombre |

## Tradeoff aceptado

- Segunda tabla de preferencias en el ecosistema (frente a la de core-api) a cambio de no acoplar la descarga a core-api.
- El Excel parcial no es evidencia guardada: la evidencia sigue siendo el libro completo del lote. Así dos usuarios con selecciones distintas no se invalidan la evidencia vigente en cada descarga.
- El nombre del lote, que escribe el usuario y puede contener datos personales, ya salía en la hoja «Diagnóstico»; ahora también en el nombre del archivo.

## Consecuencias

- `diagnostico.preferencias_usuario` queda en la tabla de aplicabilidad de ADR-0072 sin excepción; su GET tiene escenario en `EscenariosDeFuga.Todos`.
- Todo cambio de `ColumnasExcel` exige un código estable para cada columna nueva (prueba de catálogo en `Hu14813*`). Un código retirado se ignora en las preferencias guardadas.
- Rollback: `Down` de `S5_PreferenciasUsuario` hace `DROP TABLE` (solo se pierden preferencias; sin preferencia el Excel sale con todas las columnas).

## ADRs relacionados

- ADR-0072 — aislamiento por empresa en core-diagnostico (clase (a), criterios (d)).
- ADR-0076 — datos personales en claro del Excel del lote (el subconjunto puede quitar columnas, nunca agregarlas).
- ADR-0089 — usuarios de Diagnóstico delegados en la plataforma.
