# Spec UI — HU #15295 · Cotización compañía – Cargar plantilla del tarifario del organismo

**Fecha:** 2026-12-29  
**Agente:** ui-agent (modo B)  
**Proyecto:** 2.0  
**Sistemas externos:** ninguno — esta spec queda en el repo; no se publicó en Azure DevOps.  
**HU:** #15295 `[FRONTEND]` · Feature #15281 · Épica #15203  
**Rama de contexto:** `feature/AB-15203-cotizacion-tramite`  
**Ruta:** `/admin/transit-offices/[id]/tarifario`  
**Depende de:** HU #15293 (plantilla, preview, confirmación, historial) y HU #15292 (años). El GET de filas es HU #15294. Esta spec no implementa código.

**Fuente de diseño usada:** heredada. `docs/suite/design-system.md` no existe / no está Aprobado. Rigen `flit-design-guardian`, `frontend/app/globals.css` (tokens `@flit/ui`) y los patrones vigentes del hub OT y de Plataforma → Clases de tarifario (HU #15291).

**Patrón base:** hub OT (`OtHubLayout` + `OtTabBar` solo SuperAdmin) con pestaña exclusiva de SuperAdmin, igual que Reglas / Requisitos / Configuración. Carga de archivo con `ZonaArrastre` de `@flit/ui`. Tablas del modelo único (`DataTable`, filtros por columna, `UiStateBoundary`). De Persona Natural **no** se toman tarifas, montos de portal ni `TarifasTab`.

---

## 1. Propósito y alcance

El Super Admin, en el hub de **un** organismo y con un año tarifario elegido:

1. Descarga la plantilla vacía de 21 columnas.
2. Sube el Excel.
3. Revisa el preview (altas, actualizaciones, marcas `SIN TIPO ACTIVO` y `VARIANTE`).
4. Confirma. El tarifario de ese OT × año queda cargado.

Quien solo consulta el trámite no ve la pestaña, no abre la URL y no puede subir ni confirmar.

Esta pantalla **no** edita TOTAL, **no** marca impuesto/semaforización, **no** cotiza y **no** toca el FUR. Eso es #15296 / otras HUs.

---

## 2. Decisiones de composición

**Recomendación: pestaña Tarifario en el hub OT.** Entrada: dock SuperAdmin → **Organismos** → hub del OT → pestaña **Tarifario**. No se añade ítem al dock del Admin OT ni a Plataforma.

### Tras confirmar, sin GET de filas (#15294)

**Recomendación:** resumen del lote + historial + región reservada. «Filas cargadas» se materializa como el lote confirmado: `{rowCount}` filas vigentes de `{archivo}` para `{OT}` `{año}`, más el historial. El listado de las 21 columnas + CONTROL **no** se inventa. Queda documentado como hueco de AC hasta #15294/#15296.

### CONTROL distinto de OK

El AC1 pide ver ese conteo en el preview. `OtTariffImportResponse` **no** lo publica. **No** calcularlo parseando el Excel en el navegador. En el preview se reserva la métrica y se declara el hueco. Hasta que el DTO o el GET de filas lo permitan, no se muestra un número inventado.

---

## 3. Jerarquía de la pantalla

Chrome: el de `/admin/transit-offices/[id]/*`. `OtHubLayout` con `surface="plano"`.

```
Shell + dock + topbar
└─ OtHubLayout  surface="plano"
   ├─ Volver al listado de OT
   ├─ ModuleTitle  título: Administración OT — Tarifario
   ├─ OtTabBar
   └─ OtTarifarioSection
        ├─ InlineAlert tone="info"
        ├─ Selector de año
        ├─ PasosHorizontal
        ├─ Barra de acciones — Descargar plantilla
        ├─ ZonaArrastre — .xlsx
        ├─ Panel de preview
        ├─ Panel de lote confirmado
        ├─ Región «Filas del tarifario» — hueco #15296
        └─ Historial de lotes — DataTable
```

Orden de pestañas: **Tarifario** al final, después de Configuración.

Año por defecto: `currentYear` del GET de años si está en la lista; si no, el año más reciente. Persistirlo en `?year=`.

---

## 4. Navegación, dock y acceso

| Pieza | Spec |
|---|---|
| Layout | Reutilizar `frontend/app/admin/transit-offices/layout.tsx` y `OtHubLayout`. |
| Entrada | Pestaña del hub, **no** ítem nuevo del dock. |
| Dock OT | **No** añadir Tarifario. |
| Dock Plataforma | **No** añadir. |
| Tab id / segment | `tarifario` |
| Label | `Tarifario` |
| Href | `/admin/transit-offices/{id}/tarifario` |
| Ruta | Añadir `tarifario` al grupo `superAdminOnly` de Reglas / Requisitos / Configuración en `module-access.ts`. |
| Defensa en página | Si `!isSuperAdmin`, bloque `NoAccess` **antes** de pedir APIs de tarifario. |
| Permiso nuevo | Ninguno. |

Copy de no acceso: `No tienes permiso para cargar el tarifario de este organismo.`

### Qué ve un no-SuperAdmin (AC2)

| Superficie | Comportamiento |
|---|---|
| Hub del organismo | No aparece la pestaña Tarifario. El dock OT no gana entrada. |
| URL directa | Guard de ruta → acceso denegado. Si llegara a montar, `NoAccess` sin dropzone, sin Confirmar, sin llamadas a preview/confirm. |
| APIs #15293 | 403. La UI no finge éxito. |
| Modo solo lectura | **No** se ofrece. |

---

## 5. Componentes a reutilizar

No crear componentes en `packages/ui` ni `packages/shell`. Componer: `OtHubLayout`, `OtTabBar`, `ModuleTitle`, `InlineAlert`, `PasosHorizontal`, `ZonaArrastre`, `<select>` con label para año, `TarjetaMetrica`, `ListaDefinicion`, `Button`, `Modal`, `DataTable`, `EncabezadoFiltrable` + `useTablaFiltros` + `filtrarFilas`, `TablaFiltrosVacio`, `usePaginacion` (clave `ot.tarifario.lotes`), `StatusBadge`, `UiStateBoundary`, loader vigente, `Toast`, `usePermissions`.

**No reutilizar:** `LtPdfDropzone`, `BatchDropzone`, `TarifasTab` / portal Persona Natural, `CreateButton` tamaño `sm`.

`ZonaArrastre` exige `maxBytes`. Usar **10 MiB** en UI, con ayuda visible. Campo multipart: `file`.

---

## 6. Flujo descargar → subir → preview → confirmar

Pasos (`PasosHorizontal`, `aria-label="Pasos para cargar el tarifario"`): Descargar plantilla → Subir Excel → Revisar preview → Confirmar.

### 6.1 Año

- Label visible: `Año tarifario`.
- Fuente: `GET /api/v1/admin/plataforma/company-tariff-years`.
- Sin año elegido: no se llama imports/preview/confirm.
- Esta HU **no** crea años. Si la lista viene vacía, estado vacío.
- Ayuda: `El Excel debe titularse con este organismo y este año. Si el código o el año no coinciden, la carga se rechaza.`

### 6.2 Descargar

- Botón `Descargar plantilla de 21 columnas`.
- `GET /api/v1/admin/plataforma/ot-tariff-template` → archivo `plantilla-tarifas-ot.xlsx`.
- `Button` `secondary`.

### 6.3 Subir y previsualizar

- `ZonaArrastre`: `etiqueta="Archivo Excel del tarifario"`, `aceptar={[".xlsx"]}`.
- Con archivo elegido: botón `Previsualizar carga`. No previsualizar al soltar el archivo.
- `POST .../tariffs/{year}/imports/preview`.

### 6.4 Preview (AC1)

Métricas: `rowCount`, `insertedCount`, `updatedCount`, `retiredCount`, `sinTipoActivoCount`, `varianteCount`. CONTROL distinto de OK: hueco de API; no pintar `0` ni un conteo local. Texto: `El lote no informa cuántas filas tienen CONTROL distinto de OK.`

Siempre modal de confirmación.

### 6.5 Confirmar

`POST .../imports/{importId}/confirm`. Toast `Tarifario cargado.` 409: `Otra carga se confirmó al mismo tiempo. Vuelve a previsualizar el archivo.`

### 6.6 Tras confirmar

Sin GET de filas: aviso de éxito + métricas del lote confirmado + `{rowCount} filas cargadas` + historial. Región `Filas del tarifario` con `EstadoVacio` que no inventa tabla.

---

## 7. Copy en español (errores de API)

| Código | Copy |
|---|---|
| `archivo_requerido` | `Elige un archivo Excel para previsualizar.` |
| `archivo_invalido` | `El archivo no es la plantilla de 21 columnas. Revisa la hoja Tarifas, los encabezados y el título.` |
| `codigo_ot_no_coincide` | `El código del título no coincide con este organismo. Descarga la plantilla y corrige el título.` |
| `anio_no_coincide` | `El año del título no coincide con el año seleccionado.` |
| `anio_no_encontrado` | `Ese año tarifario no existe. Créalo antes de cargar.` |
| `anio_invalido` | `El año tarifario no es válido.` |
| `organismo_no_encontrado` | `No se encontró el organismo.` |
| `clase_desconocida` | `Hay una clase que no está en el catálogo canónico. Revisa Clases de tarifario.` |
| `codigo_tramite_desconocido` | `Hay un código de trámite que la plantilla no admite.` |
| `grano_duplicado` | `El archivo repite la misma combinación de trámite, variante y clase.` |
| `importacion_no_pendiente` | `Esta vista previa ya no se puede confirmar.` |
| `importacion_no_encontrada` | `No se encontró esa carga.` |
| `conflicto_concurrencia` | `Otra carga se confirmó al mismo tiempo. Vuelve a previsualizar el archivo.` |
| 403 | `No tienes permiso para cargar el tarifario de este organismo.` |
| red / 500 | `No se pudo completar la carga. Inténtalo de nuevo.` |

---

## 8. Los 4 estados

Vacío, carga, error y lleno **por bloque**. Un fallo del historial no borra un preview ya obtenido.

Año vacío distinto de tarifario vacío. Acceso denegado es `NoAccess`, no error de tabla.

---

## 9. Historial de lotes

`GET /api/v1/admin/transit-offices/{id}/tariffs/{year}/imports`. Columnas: Fecha, Archivo, Título, Estado, Filas, Altas, Actualizaciones, Retiros, SIN TIPO ACTIVO, VARIANTE, Acciones (retomar preview). Paginación `ot.tarifario.lotes`.

---

## 10. Accesibilidad WCAG 2.1 AA

`h1` del hub, `h2` `Tarifario del organismo`. Labels reales. Live regions. Modal con trampa de foco. Ningún texto bajo 12 px. Cero HEX sueltos. No `slate-*`.

---

## 11. Responsive

Métricas en grilla; historial a tarjetas bajo 1024 px; padding inferior para el dock.

---

## 12. Huecos documentados

| Hueco | Qué hacer en esta HU |
|---|---|
| GET de filas (#15294) no existe | Tras confirmar, resumen del lote + `{rowCount} filas cargadas`. |
| Preview no publica conteo `CONTROL ≠ OK` | No inventar el número. Dejar el texto de hueco. |
| Flag de impuesto | No pintarlo. #15296. |

---

## 13. Qué no hacer

No poner Tarifario en el dock OT. No reutilizar tarifas PN. No tocar FUR. No editar TOTAL ni impuesto. No parsear el Excel en el cliente. No inventar GET de filas.

---

## 14. Archivos

Crear: `frontend/app/admin/transit-offices/[id]/tarifario/page.tsx`, `OtTarifarioSection.tsx`, `OtTarifarioHistorial.tsx`, `ConfirmarCargaTarifarioModal.tsx`, `frontend/lib/api/admin-ot-tarifario.ts`, tests.

Modificar: `ot-nav.ts`, `module-access.ts`, tests de `ot-nav` / `module-access`.

---

## 15. AC → UI

- AC1: flujo de carga, 4 estados, preview con altas/actualizaciones/SIN TIPO ACTIVO/VARIANTE. CONTROL: hueco de API. Listado 21 columnas: diferido a #15296.
- AC2: no-SuperAdmin no carga ni confirma.
