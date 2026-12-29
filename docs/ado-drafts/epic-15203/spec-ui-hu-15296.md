# Spec UI — HU #15296 · Cotización compañía – Ver filas, editar TOTAL y marcar impuesto

**Fecha:** 2026-12-29  
**Agente:** ui-agent (modo B)  
**Proyecto:** 2.0  
**Sistemas externos:** ninguno — esta spec queda en el repo; no se publicó en Azure DevOps.  
**HU:** #15296 `[FRONTEND]` · Feature #15281 · Épica #15203  
**Rama de contexto:** `feature/AB-15203-cotizacion-tramite`  
**Ruta:** `/admin/transit-offices/[id]/tarifario`  
**Depende de:** HU #15294 (GET de filas y PATCH de TOTAL; aún en curso), HU #15292 (años y PUT de settings; ya existe), HU #15295 (carga de plantilla en la misma pestaña). Esta spec no implementa código.

**Fuente de diseño usada:** heredada. `docs/suite/design-system.md` no existe / no está Aprobado. Rigen `flit-design-guardian`, `frontend/app/globals.css` (tokens `@flit/ui`) y los patrones vigentes del hub OT, de Plataforma → Clases de tarifario (HU #15291) y de la spec de carga `docs/ado-drafts/epic-15203/spec-ui-hu-15295.md`.

**Patrón base:** hub OT (`OtHubLayout` + `OtTabBar` solo SuperAdmin) con pestaña exclusiva de SuperAdmin, igual que Reglas / Requisitos / Configuración. Tabla del modelo único (`DataTable` con región de scroll horizontal nombrada, `EncabezadoFiltrable`, `UiStateBoundary`, `Pagination`). Flag de año con el interruptor de Requisitos (`INTERRUPTOR_CLS`). Edición puntual en `Modal`. De Persona Natural **no** se toman tarifas, montos de portal ni `TarifasTab`.

---

## 1. Propósito y alcance

El Super Admin, en el hub de **un** organismo y con un año tarifario elegido:

1. Ve las filas vigentes del año: las **21 columnas de la plantilla**, incluida `CONTROL`.
2. Ve variantes, bloques del PDF y filas `SIN TIPO ACTIVO`.
3. Filtra por columna.
4. Corrige un `TOTAL`, incluido pasar de `0` o vacío a un valor.
5. Marca si ese organismo cobra impuesto o semaforización en ese año.
6. Un año nuevo se muestra vacío hasta la primera carga.

Quien solo consulta el trámite no ve la pestaña, no abre la URL y no edita TOTAL ni el flag.

El gestor del trámite, en Datos comerciales, **no** escribe el valor que cobra el organismo.

Esta pantalla **no** descarga plantilla, **no** sube Excel, **no** previsualiza ni confirma carga (eso es #15295), **no** cotiza, **no** muestra el bloque de cotización del trámite (F5) y **no** toca el FUR.

### Aclaración de columnas (AC1)

La plantilla tiene **21 columnas (A–U)**. `CONTROL` es la columna 19 de esas 21, no una columna 22. El AC dice «21 columnas más CONTROL»; la UI muestra las 21 de la plantilla **con CONTROL visible**. No se duplica CONTROL. La columna **Acciones** es de la tabla FLIT, no de la plantilla.

---

## 2. Decisiones de composición

### 2.1 Dónde vive

**Recomendación: la misma pestaña Tarifario de #15295.** No se abre otra ruta ni otro ítem de dock.

### 2.2 Cómo se edita el TOTAL

| Opción | Qué es | Tradeoff |
|---|---|---|
| A · Celda editable en la tabla | Input de TOTAL en cada fila | Rápido, pero la tabla ya es ancha; un clic accidental cambia un precio; el foco y el error quedan lejos del contexto de la fila. |
| B · Modal puntual | `RowActions` abre un `Modal` con identidad de la fila (solo lectura) y un campo TOTAL | Un solo valor editable; cabe el copy de cotizable / No disponible; trampa de foco y Escape del kit. |
| C · `TablaEditable` de fila completa | Guardar por fila con varios campos | Invita a editar conceptos, variante o CONTROL. El AC solo pide TOTAL. La plantilla sigue siendo la vía masiva. |

**Recomendación: B.** El AC pide edición puntual. El modal muestra código, trámite, variante, clase, TIPO EN FLIT, TOTAL actual y CONTROL, y solo deja escribir TOTAL.

### 2.3 Flag de impuesto

| Opción | Qué es | Tradeoff |
|---|---|---|
| A · Interruptor en la misma pestaña, ligado al año | Un `role="switch"` por OT × año | Cumple el AC; el flag no viene en la plantilla. |
| B · Columna en la tabla de filas | El flag se repetiría en cada fila | El grano es OT × año, no fila. |
| C · Otra pestaña | Configuración o Requisitos | El diseño fija el flag en Tarifario. |

**Recomendación: A.** Mismo patrón visual que Requisitos (`ToggleRow` + `INTERRUPTOR_CLS`). Guardado inmediato con `PUT .../settings`.

### 2.4 Convivencia con #15295

#15295 dejó la región «Filas del tarifario» como hueco. #15296 **llena esa región**. No se reescribe el flujo de carga.

Orden vertical acordado (de arriba abajo), para que carga y tabla no se pisen:

1. Aviso de alcance (compartido).
2. Selector de año (compartido; ya lo define #15295).
3. **Flag impuesto / semaforización (#15296)** — es de cabecera OT × año; se ve aunque el año esté vacío.
4. Bloque de carga #15295 (pasos, descarga, `ZonaArrastre`, preview, confirmar).
5. **Filas del tarifario (#15296)** — sustituye el `EstadoVacio` de hueco de #15295.
6. Historial de lotes (#15295).

Tras confirmar una carga (#15295), se **recarga** el GET de filas de #15296. Un fallo de la tabla no borra un preview ya obtenido, y un fallo del historial no borra la tabla.

Si #15295 aún no está en la rama cuando se implemente #15296: montar igual la página, el selector, el flag y la tabla; dejar el bloque de carga como hueco visible de #15295, sin inventar upload.

---

## 3. Jerarquía de la pantalla

Chrome: el de `/admin/transit-offices/[id]/*`. `OtHubLayout` con `surface="plano"` (la `DataTable` ya trae su contenedor; no envolver la tabla en otra tarjeta).

```
Shell + dock + topbar
└─ OtHubLayout  surface="plano"  activeTab="tarifario"
   ├─ Volver al listado de OT
   ├─ ModuleTitle  título: Administración OT — Tarifario
   ├─ OtTabBar
   └─ OtTarifarioSection
        ├─ InlineAlert tone="info"                 ← alcance compartido
        ├─ Selector de año                         ← compartido con #15295
        ├─ Bloque flag impuesto (#15296)
        ├─ Bloque de carga (#15295)
        ├─ h2 Filas del tarifario
        │    ├─ ayuda de una línea
        │    ├─ aviso de recuento (sobre TODAS las filas, no las filtradas)
        │    └─ DataTable 21 columnas + Acciones
        │         ├─ filtros por columna
        │         ├─ Modal editar TOTAL
        │         └─ Pagination  clave ot.tarifario.filas
        └─ Historial de lotes (#15295)
```

`h1`: el `ModuleTitle` del hub.  
`h2` de esta HU: `Filas del tarifario`.  
`h2` del flag: `Impuesto o semaforización`.

Año por defecto y `?year=`: **igual que #15295**. `currentYear` del GET de años si está en la lista; si no, el año más reciente. Cambiar de año limpia filtros de la tabla de filas, vuelve a página 1 y recarga GET de filas + flag.

Orden de pestañas: **Tarifario** al final, después de Configuración (igual que #15295).

---

## 4. Navegación, dock y acceso

| Pieza | Spec |
|---|---|
| Layout | Reutilizar `frontend/app/admin/transit-offices/layout.tsx` y `OtHubLayout`. |
| Entrada | Pestaña del hub, **no** ítem nuevo del dock. |
| Dock OT | **No** añadir Tarifario. |
| Dock Plataforma | **No** añadir. |
| Tab id / segment | `tarifario` (si #15295 ya lo creó, no duplicar). |
| Label | `Tarifario` |
| Href | `/admin/transit-offices/{id}/tarifario` |
| Ruta | `tarifario` en el grupo `superAdminOnly` de Reglas / Requisitos / Configuración en `module-access.ts`. |
| Defensa en página | Si `!isSuperAdmin`, bloque `NoAccess` **antes** de pedir APIs de tarifario. |
| Permiso nuevo | Ninguno. |

Copy de no acceso (unificar con #15295 cuando ambas HUs convivan):  
`No tienes permiso para administrar el tarifario de este organismo.`

Si #15295 ya publicó `No tienes permiso para cargar el tarifario de este organismo.`, #15296 actualiza ese copy al unificado. No dejar dos `NoAccess` distintos en la misma ruta.

### Qué ve un no-SuperAdmin

| Superficie | Comportamiento |
|---|---|
| Hub del organismo | No aparece la pestaña Tarifario. El dock OT no gana entrada. |
| URL directa | Guard de ruta → acceso denegado. Si llegara a montar, `NoAccess` sin tabla, sin interruptor, sin modal, sin llamadas a GET de filas ni PATCH ni PUT settings. |
| APIs de tarifario | 403. La UI no finge éxito. |
| Modo solo lectura | **No** se ofrece. El AC no pide consulta para Admin OT ni para el gestor. |

Admin OT, gestor y quien consulta el trámite quedan fuera de esta pestaña.

---

## 5. Componentes a reutilizar

No crear componentes nuevos en `packages/ui` ni en `packages/shell`. Componer con lo vigente:

| Pieza | Dónde | Uso |
|---|---|---|
| `OtHubLayout` | `@/components/admin/transit-offices/OtHubLayout` | Chrome del hub; `surface="plano"` |
| `OtTabBar` | vía layout | Pestañas SuperAdmin |
| `ModuleTitle` | vía layout | `Administración OT — Tarifario` |
| `InlineAlert` | `@/components/atom/InlineAlert` | Aviso de alcance; error de guardado; 403 |
| `<select>` + `<label>` | nativo, mismo patrón que #15295 | Año tarifario |
| Interruptor | `@flit/ui/Interruptor` (`INTERRUPTOR_CLS`) | Flag impuesto; mismo dibujo que Requisitos |
| `DataTable` | `@/components/atom/DataTable` | Filas del año. `allowHorizontalScroll` por defecto. `minWidth` suficiente para 21 columnas + Acciones (orientativo: ≥ 2800). `ariaLabel="Filas del tarifario {año}"` |
| `EncabezadoFiltrable` | `@/components/atom/TablaFiltrosBar` | Filtro en cada columna con datos |
| `useTablaFiltros` | `@/lib/tablas/useTablaFiltros` | Estado de filtros |
| `filtrarFilas` | `@/lib/tablas/filtrar-filas` | Filtro en cliente: el GET previsto no pagina en servidor |
| `TablaFiltrosVacio` | `@/components/atom/TablaFiltrosBar` | Cero filas por filtro |
| `usePaginacion` | `@/components/atom/usePaginacion` | Clave `ot.tarifario.filas` |
| `RowActions` | `@/components/atom/RowActions` | Una acción: editar TOTAL |
| `StatusBadge` | `@/components/atom/StatusBadge` | CONTROL; marcas `SIN TIPO ACTIVO` / `VARIANTE` |
| `UiStateBoundary` | `@/components/admin/UiStateBoundary` | Vacío, error, lleno de **este** bloque |
| Loader vigente | vía `DataTable` `status="loading"` | Carga de filas |
| `Modal` | `@/components/atom/Modal` | Editar TOTAL |
| `Button` | `@flit/ui/Button` | Guardar (`primary`), Cancelar (`secondary`) |
| `Toast` / `useToast` | `@/components/admin/Toast` | Éxito de TOTAL y de flag |
| `usePermissions` | `@/hooks/usePermissions` | `isSuperAdmin` |
| `formatCOP` | `@/lib/format/currency` | Celdas de dinero. **No** usar `formatPesos` de Persona Natural |
| `digitsOnly` / `groupThousands` | `@/lib/format/currency` | Campo TOTAL del modal |

Campos del modal: `<label>` real + input. Un `placeholder` no sustituye el label.

**No reutilizar:** `TarifasTab`, `TarifaFormModal`, `TarifaHistorialModal`, `formatPesos` de `admin-pn-tarifas`, `TablaEditable` (editaría de más), `SelectorColumnas` como requisito (el AC pide **ver** las 21 columnas; no ocultarlas por defecto), `CreateButton` tamaño `sm`.

**No crear** un segundo scroll horizontal a mano: `DataTable` ya envuelve la tabla en `role="region"` con `tabIndex={0}`, `overflow-x-auto` y foco visible (HU #14695). Pasar `ariaLabel` para que el nombre no quede en «Tabla desplazable».

---

## 6. APIs que esta HU puede llamar

No inventar endpoints. Contrato de esta spec:

| Método | Path | Estado | Uso en UI |
|---|---|---|---|
| GET | `/api/v1/admin/plataforma/company-tariff-years` | Existe (#15292) | Selector de año. Campos: `timeZone`, `currentYear`, `items[].year`. |
| GET | `/api/v1/admin/transit-offices/{id}/tariffs/{year}` | Previsto (#15294, en curso) | Filas vigentes + flag. **No** llamar hasta que exista. Si #15296 se implementa antes, la región de filas queda en error de dependencia, no con datos inventados. |
| PATCH | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/rows/{rowId}` | Previsto (#15294) | Solo TOTAL. |
| PUT | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/settings` | Existe (#15292) | Body `{ chargesTaxOrSemaforizacion: boolean }`. Respuesta: `id`, `transitOfficeId`, `year`, `chargesTaxOrSemaforizacion`. |

**No llamar** desde esta HU: preview, confirm, historial de imports, descarga de plantilla, POST de años. Esos son #15295 / #15292.

**No existe** `GET .../settings`. El flag se lee del GET de filas, como fija el diseño (`GET .../tariffs/{year}` = filas + flag). Si #15294 publica el GET **sin** el flag, **no** inventar un GET de settings: el interruptor queda en hueco documentado hasta que el GET lo traiga. El PUT sí puede guardar; al guardar se usa la respuesta del PUT.

### 6.1 Qué debe pintar el GET de filas (sin inventar nombres si #15294 publica otros)

La UI asume el grano persistido. Si el JSON de #15294 nombra distinto, el cliente se adapta. Campos de negocio:

| Dato | Persistido | Celda |
|---|---|---|
| Id de fila | `id` | `rowId` del PATCH |
| Código trámite | `template_procedure_code` | texto |
| Trámite | `procedure_name` | texto o `—` |
| Variante | `variant` (`''` = fila base) | ver §7.2 |
| Clase | código canónico (join a catálogo) | `CARRO` / `MOTO` / … |
| Nombre en el documento | `document_name` | texto o `—` |
| Tipo en FLIT | `flit_type_raw` | texto original, incluido `SIN TIPO ACTIVO` y `VARIANTE` |
| 10 conceptos | `*_cop` NULL | ver §7.3 |
| TOTAL | `total_cop` | ver §7.4 |
| Suma de conceptos | `concepts_sum_cop` | dinero o `—` |
| CONTROL | `control_status` | badge + texto |
| Página | `source_page` | texto (puede ser `fila 2`) |
| Observación | `observation` | texto o `—` |
| Flag | `chargesTaxOrSemaforizacion` | interruptor |

Solo filas **vigentes** (`is_current`). El historial de lote retirado no entra en esta tabla.

Si el GET pagina en servidor, los filtros de columna van a la API (`condicionesAParams`); **no** filtrar solo la página visible. Si el GET devuelve todas las filas del año (Funza 125, Envigado 122), filtro y paginación en cliente.

---

## 7. Tabla de filas

### 7.1 Encabezados visibles (copy = plantilla)

Usar los encabezados de la plantilla, en el mismo orden. El filtro de cada columna usa ese mismo texto.

| # | Encabezado | Filtro | Alineación |
|---|---|---|---|
| 1 | `CÓDIGO TRÁMITE` | texto | izquierda |
| 2 | `TRÁMITE` | texto | izquierda |
| 3 | `VARIANTE` | selección; opciones = lo que pinta la celda, incluida `Fila base` | izquierda |
| 4 | `CLASE` | selección | izquierda |
| 5 | `NOMBRE EN EL DOCUMENTO` | texto | izquierda |
| 6 | `TIPO EN FLIT` | selección | izquierda |
| 7 | `DERECHOS DEL ORGANISMO` | texto | derecha |
| 8 | `DERECHOS MINISTERIO` | texto | derecha |
| 9 | `DERECHOS RUNT` | texto | derecha |
| 10 | `CUPL (MINISTERIO + RUNT EN UN COBRO)` | texto | derecha |
| 11 | `LICENCIA, TARJETA O LÁMINA` | texto | derecha |
| 12 | `ESPECIE VENAL PLACA` | texto | derecha |
| 13 | `EXPEDICIÓN DE PLACA` | texto | derecha |
| 14 | `PERMISO PROVISIONAL SIN PLACA` | texto | derecha |
| 15 | `AUTOADHESIVOS (TAXI)` | texto | derecha |
| 16 | `TARJETA DE OPERACIÓN` | texto | derecha |
| 17 | `TOTAL` | texto | derecha |
| 18 | `SUMA DE CONCEPTOS` | texto | derecha |
| 19 | `CONTROL` | selección | izquierda |
| 20 | `PÁGINA` | texto | izquierda |
| 21 | `OBSERVACIÓN` | texto | izquierda |
| — | `Acciones` | **sin** embudo | centro |

Opciones de casillas = la **misma** función que pinta la celda.

Ayuda bajo el `h2`:  
`Estas filas son el tarifario vigente del año. Las variantes, los bloques del PDF y SIN TIPO ACTIVO se ven aquí y no se usan al cotizar. El motor toma el TOTAL de la fila base.`

Aviso de recuento (sobre **todas** las filas vigentes, no las filtradas), `InlineAlert` `tone="info"` compacto, solo en estado lleno:

`{n} filas vigentes. {sinTipo} con SIN TIPO ACTIVO. {variantes} con variante. {sinTotal} sin TOTAL cotizable (cero o vacío).`

Si algún conteo es 0, igual se muestra el número: el Super Admin ve que no hay hueco.

### 7.2 Variante, bloques PDF y TIPO EN FLIT

| Valor | Celda |
|---|---|
| `variant === ''` | Texto `Fila base`. No dejar la celda en blanco: el vacío no se distingue de un dato faltante. |
| Variante cualquiera, incluidos `Bloque 1 del PDF`, `Bloque 2 del PDF`, `Segundo bloque del PDF` | El texto **tal cual**. Badge `info` `No se cotiza` junto al texto, o en la misma celda. |
| `flit_type_raw === 'SIN TIPO ACTIVO'` | Texto `SIN TIPO ACTIVO` + badge `warning`. Title: `Se carga y se ve; no se cotiza hasta que exista el tipo FLIT.` |
| `flit_type_raw === 'VARIANTE'` | Texto `VARIANTE` + badge `info` `No se cotiza`. |
| Código FLIT real | El código, sin badge extra. |

El estado **nunca** va solo por color: siempre hay texto.

### 7.3 Conceptos y `NO APLICA`

DDL: concepto `NULL` = `NO APLICA` (no se convierte a 0). El análisis también admite concepto vacío en filas `SIN DESGLOSE`.

| Lo que publique #15294 | Celda |
|---|---|
| Número | `formatCOP` |
| Marca explícita de no aplica, si el DTO la trae | `NO APLICA` |
| `null` sin marca | `NO APLICA` **solo si** #15294 documenta que null = NO APLICA. Si #15294 distingue vacío y NO APLICA, pintar `—` y `NO APLICA` según el DTO. **No** inventar la distinción en el cliente parseando el Excel. |

Hueco: si el GET solo manda `null` y no documenta el significado, la celda muestra `—` y se anota en la HU. No pintar `$ 0` por un null.

### 7.4 TOTAL y CONTROL

| TOTAL | Celda |
|---|---|
| `> 0` | `formatCOP` |
| `0` | `$ 0` (es un valor, no un vacío) |
| `null` | `—` y el CONTROL ya dice `FALTA TOTAL` |

| CONTROL | Badge | Texto |
|---|---|---|
| `OK` | `success` | `OK` |
| `SIN DESGLOSE` | `info` | `SIN DESGLOSE` |
| `TOTAL EN CERO` | `warning` | `TOTAL EN CERO` |
| `FALTA TOTAL` | `danger` | `FALTA TOTAL` |

`SIN DESGLOSE` con TOTAL `> 0` **sí** puede cotizar si la fila es base y el tipo FLIT es real. El badge `info` no debe leerse como error.

Fila con TOTAL `0` o vacío: el rubro organismo queda **No disponible** hasta que Super Admin corrija el TOTAL. Eso se explica en el modal, no hace falta una columna extra.

### 7.5 Scroll horizontal accesible

- `DataTable` con scroll horizontal activo y `minWidth` para que las 21 columnas no se aplasten.
- La región desplazable tiene nombre (`ariaLabel` de la tabla) y entra en el orden de Tab.
- Flechas del teclado desplazan cuando la región tiene el foco (comportamiento nativo del contenedor con `tabIndex={0}`).
- Cabecera fija (`sticky`) del modelo único: al bajar, se sigue viendo qué columna es.
- Primera columna (`CÓDIGO TRÁMITE`) es el título de la tarjeta bajo 1024 px (`DataTable` ya lo hace).
- No fijar columnas con CSS inventado: el kit no ofrece sticky de columna. El scroll nombrado es el patrón vigente.
- Texto de ayuda visible encima de la tabla, una línea: `Desplaza la tabla en horizontal para ver las 21 columnas y CONTROL.` Asociar con `aria-describedby` a la región si el `DataTable` lo permite; si no, el texto visible basta y el `ariaLabel` nombra la región.

### 7.6 Paginación

`Pagination` estándar: «Filas por página» 10/20/30/50, primera/última, numerada. Clave `ot.tarifario.filas`. Aunque un OT chico tenga 40 filas, la tabla pagina. Prohibido «Anterior / Siguiente».

Al aplicar o quitar un filtro: página 1.

---

## 8. Editar TOTAL (modal)

Disparador: `RowActions` con icono de lápiz (`iconoComo("lapiz")` o el lápiz ya usado en catálogos).  
Nombre accesible: `Editar TOTAL de {código} {clase}` y, si hay variante, ` variante {variante}`; si es fila base, ` fila base`.  
Objetivo 40 px. Prohibido un botón de texto «Editar» suelto en la fila.

`Modal` (`role="dialog"`, trampa de foco, Escape, foco de vuelta al disparador):

- Título: `Editar TOTAL`
- Identidad en solo lectura (`ListaDefinicion` o pares label/valor): código, trámite, variante (o `Fila base`), clase, TIPO EN FLIT, CONTROL actual, TOTAL actual.
- Campo único editable: label `TOTAL ($)`, `inputMode="numeric"`, valor agrupado con `groupThousands`.
- Ayuda: `Pesos enteros. 0 deja el rubro organismo en No disponible. Un valor mayor que 0 permite cotizar solo si la fila es base y TIPO EN FLIT es un tipo real.`
- Si la fila es variante, bloque PDF o `SIN TIPO ACTIVO`, aviso `InlineAlert` `tone="info"`: `Puedes corregir el TOTAL. Esta fila sigue sin usarse al cotizar.`
- CTA: `Guardar` (`Button` `primary`, `cargando` mientras PATCH) y `Cancelar` (`secondary`).

Validación de UI (el servidor manda):

| Caso | Copy junto al campo |
|---|---|
| Vacío al guardar, si #15294 no admite null | `Ingresa el TOTAL en pesos.` |
| No numérico | `El TOTAL debe ser un número entero de pesos.` |
| Negativo | no alcanzable si solo hay dígitos; si llega, `El TOTAL no puede ser negativo.` |

Se admite `0` y se admite pasar de `0` a un valor `> 0`.  
Si #15294 admite `null` para vaciar el TOTAL, el campo vacío envía null y el copy lo dice: `Déjalo vacío si el organismo no informó el total.` Si #15294 **no** admite null, el vacío no se envía.

PATCH: solo el TOTAL (y `rowVersion` si #15294 lo exige). No reenviar conceptos ni CONTROL. El CONTROL nuevo lo devuelve el servidor o se obtiene al recargar el GET. **No** recalcular CONTROL en el cliente.

Estados del modal:

- Guardando: modal ocupado, botón con `cargando`.
- Éxito: cierra, toast `TOTAL actualizado.`, recarga la tabla (o sustituye la fila si el PATCH devuelve la fila completa). Conservar filtros y página.
- 422 / validación: `InlineAlert` **dentro** del modal; no cerrar.
- 404: `No se encontró esa fila del tarifario.`
- 409 concurrencia, si #15294 lo publica: `Otra persona actualizó esta fila. Recarga e inténtalo de nuevo.`
- 403: `No tienes permiso para editar el tarifario de este organismo.`
- 401: flujo de sesión vigente.

Copy de éxito no afirma que la fila ya cotiza. Si tras el guardado la fila es base, tipo FLIT real y TOTAL `> 0`, el toast puede añadir: `Si la fila es cotizable, el motor ya puede usarla.`

---

## 9. Flag impuesto / semaforización

Bloque propio, visible en cuanto hay año elegido (también con tarifario vacío).

Patrón: la fila de interruptor de Requisitos.

- `h2`: `Impuesto o semaforización`
- Label visible asociado al switch: `Este organismo cobra impuesto o semaforización en {año}`
- Descripción: `Si lo marcas, la cotización avisará. Ese valor no se suma al total.`
- `role="switch"`, `aria-checked`, nombre accesible = el label.
- Estado **apagado por defecto** cuando el GET informa `false` o cuando aún no hay settings (el PUT hace upsert; el default persistido es `false`).
- Texto de estado junto al interruptor, no solo el color del dibujo: `Sí cobra` / `No cobra`.

Al cambiar:

1. PUT `.../settings` con el booleano nuevo.
2. Mientras guarda: switch `disabled` + `aria-busy`.
3. Éxito: toast `Marca de impuesto actualizada.` El texto `Sí cobra` / `No cobra` se actualiza con la respuesta.
4. Error: revertir el switch al valor anterior + `InlineAlert` `No se pudo guardar la marca de impuesto.`
5. 404 año u organismo: `Ese año tarifario no existe.` / `No se encontró el organismo.`
6. 403: `No tienes permiso para marcar el impuesto de este organismo.`

Sin año elegido: no se pinta el interruptor (igual que no se llama al GET de filas).

Este flag **no** liquida impuesto y **no** aparece como campo en Datos comerciales.

---

## 10. Los 4 estados

Cada bloque cubre vacío, carga, error y lleno **por su cuenta**. El flag, la tabla de filas, la carga #15295 y el historial no se tumban entre sí.

Carga de tabla: loader de `DataTable` / `UiStateBoundary`. Vacío y error: `UiStateBoundary`. Lleno: `DataTable` + `Pagination`.

### 10.1 Selector de año (compartido)

| Estado | Qué se ve |
|---|---|
| Carga de años | Loader breve. Hub y pestañas siguen visibles. |
| Sin años | `Aún no hay años tarifarios. Crea el año antes de cargar o consultar el tarifario.` Esta HU **no** crea años (igual que #15295). Sin tabla, sin flag. |
| Error de años | `No se pudieron cargar los años tarifarios.` + Reintentar. |
| Lleno | Select con los años. |

### 10.2 Flag

| Estado | Qué se ve |
|---|---|
| Sin año | No se monta. |
| Carga | Interruptor deshabilitado; texto `Cargando marca de impuesto…` |
| Error | `No se pudo cargar la marca de impuesto.` + Reintentar. El interruptor no se muestra en un valor inventado. |
| Lleno | Interruptor + `Sí cobra` / `No cobra`. |
| Año vacío de filas | El flag **sí** se muestra: es cabecera OT × año, no depende de haber cargado el Excel. |

### 10.3 Filas del tarifario

| Estado | Qué se ve |
|---|---|
| Sin año | No se llama al GET. Mensaje: `Elige un año tarifario para ver las filas.` |
| Carga | Loader de la tabla. Flag y carga #15295 pueden seguir visibles. |
| Vacío (año nuevo o OT sin carga) | `Este año aún no tiene tarifario cargado. Descarga la plantilla y súbela para ver las filas.` Si el bloque #15295 está montado, el CTA puede enfocar la zona de carga (`Subir Excel`); no inventar un segundo upload. **No** es el vacío por filtro. |
| Error | `No se pudieron cargar las filas del tarifario.` + Reintentar. |
| Lleno | Tabla con 21 columnas + Acciones. |
| Filtro sin filas | `TablaFiltrosVacio` («Ningún registro coincide con los filtros» + «Limpiar filtros»). La cabecera y los embudos siguen visibles (`emptyContent` de `DataTable`). |

El vacío de año nuevo **no** usa el copy de filtro ni el de error.

### 10.4 Acceso denegado

No es el estado «error» de la tabla. Es `NoAccess` **antes** de pedir APIs. El dock no muestra Tarifario.

---

## 11. AC2 — Datos comerciales (gestor)

El gestor consulta o edita Datos comerciales y **no** puede escribir el valor que cobra el organismo.

Hoy `CommercialForm` captura avalúo y **valor de venta**. No hay campo de tarifa de organismo. El detalle muestra valor de venta y, si vinieran persistidos, tasa y derechos en **solo lectura**.

Spec de esta HU:

1. **No añadir** en Datos comerciales ningún input, ni en captura ni en detalle editable, para TOTAL, derechos del organismo, tarifa OT o rubro organismo.
2. El valor de venta **sigue** en Datos comerciales. No se sustituye por el TOTAL del tarifario.
3. El rubro organismo, cuando exista UI de cotización, vive en el bloque de cotización (F5), no dentro del formulario comercial. Esta HU **no** implementa ese bloque.
4. Defensa de UI: prueba de regresión que el formulario `Datos comerciales del trámite` no contiene campos etiquetados como tarifa, derechos del organismo, TOTAL del organismo o impuesto del tarifario.
5. Si una revisión encuentra un campo editable de cobro del organismo, se retira. No se deja en solo lectura disfrazado de captura.

Copy si hiciera falta un aviso (solo si producto lo pide; no es obligatorio para el AC): no mezclar con el valor de venta.

El gestor **tampoco** entra a la pestaña Tarifario.

---

## 12. Copy en español

| Pieza | Copy |
|---|---|
| Título hub | `Administración OT — Tarifario` |
| h2 tabla | `Filas del tarifario` |
| h2 flag | `Impuesto o semaforización` |
| Aviso de alcance | `El tarifario es del organismo y del año. El gestor no escribe estos valores. El impuesto no se suma al total.` |
| Año | `Año tarifario` |
| Vacío de año nuevo | `Este año aún no tiene tarifario cargado. Descarga la plantilla y súbela para ver las filas.` |
| Sin años | `Aún no hay años tarifarios. Crea el año antes de cargar o consultar el tarifario.` |
| Error filas | `No se pudieron cargar las filas del tarifario.` |
| Error años | `No se pudieron cargar los años tarifarios.` |
| Fila base | `Fila base` |
| No cotiza | `No se cotiza` |
| TOTAL 0 | `$ 0` |
| TOTAL vacío | `—` |
| Modal título | `Editar TOTAL` |
| Guardar | `Guardar` |
| Cancelar | `Cancelar` |
| Toast TOTAL | `TOTAL actualizado.` |
| Toast flag | `Marca de impuesto actualizada.` |
| Sí / No cobra | `Sí cobra` / `No cobra` |
| No acceso | `No tienes permiso para administrar el tarifario de este organismo.` |
| 403 PATCH | `No tienes permiso para editar el tarifario de este organismo.` |
| 403 PUT | `No tienes permiso para marcar el impuesto de este organismo.` |

Errores de PUT ya conocidos (#15292): `anio_invalido`, `anio_no_encontrado`, `organismo_no_encontrado`, `flag_obligatorio`. Copy: `El año tarifario no es válido.` / `Ese año tarifario no existe.` / `No se encontró el organismo.` / `Indica si el organismo cobra impuesto o semaforización.`

Códigos de PATCH: usar el `title` / mensaje que publique #15294; no inventar códigos. Mientras no existan, el fallback es `No se pudo actualizar el TOTAL.`

---

## 13. Accesibilidad WCAG 2.1 AA

| Criterio | Spec |
|---|---|
| Nombre de página | `h1` del hub. `h2` de filas y de flag. |
| Pestañas | `OtTabBar`: `role="tablist"`, `aria-selected`. |
| Tabla | `<table>` vía `DataTable`. `ariaLabel` propio. Acciones con nombre que incluye código, clase y variante. |
| Scroll | Región nombrada, `tabIndex={0}`, foco visible. El teclado desplaza en horizontal. |
| Filtros | Embudo con nombre (`Filtrar por CONTROL`). Activo no solo por color. |
| Flag | `<label>` + `role="switch"` + texto `Sí cobra` / `No cobra`. |
| Modal | `role="dialog"`, `aria-modal`, trampa de foco, Escape, retorno al disparador. Label real del TOTAL. |
| Estado | CONTROL, `SIN TIPO ACTIVO` y `No se cotiza` = badge **y** texto. |
| Contraste | Texto ≥ 4.5:1. Badges tintados. Prohibido badge sólido con texto blanco. |
| Foco | Anillo visible. Prohibido `outline-none` sin sustituto. |
| Teclado | Pestañas, año, switch, región de tabla, filtros, paginación, `RowActions`, modal. |
| Carga | `aria-busy` / `aria-live` del loader vigente. |
| Error | `role="alert"` del `UiStateBoundary`. |
| Tamaño | Ningún texto bajo 12 px. Cabecera del kit (13 px) se reutiliza; no bajar a 10–11 px. |
| Movimiento | `prefers-reduced-motion` del loader vigente. |
| Color | Tokens de `globals.css` / `@flit/ui`. Cero HEX sueltos. No `slate-*`. Paleta `chrome` solo en el dock. |

---

## 14. Responsive

- Escritorio: 21 columnas + Acciones con scroll horizontal de la `DataTable`. Flag e interruptor en la fila de Requisitos (texto a la izquierda, switch a la derecha).
- &lt; 1024 px: `DataTable` convierte cada fila en tarjeta; cada concepto muestra su `data-label`. 21 campos por tarjeta es largo y aceptable: es el patrón del kit. Acciones alcanzables (40 px).
- El scroll horizontal no debe ser la única vía en móvil: las tarjetas ya apilan las columnas.
- Modal: ancho estándar; campos en una columna.
- El dock inferior no tapa la paginación: conservar el padding inferior del hub.

---

## 15. Tokens y huecos del design system

No hace falta token nuevo. No hace falta componente compartido nuevo.

| Hueco | Qué hacer en esta HU |
|---|---|
| GET/PATCH #15294 aún no publicados | No inventar el JSON. Cliente alineado al DDL; adaptar nombres cuando #15294 cierre. Si el GET no existe al implementar, la tabla no finge filas. |
| GET de filas sin flag | No inventar GET settings. Documentar el hueco; el PUT sigue existiendo. |
| Distinción null / `NO APLICA` / vacío | Seguir el DTO de #15294. Sin DTO, `—` y hueco. |
| Sticky de columnas | El kit no lo tiene. Scroll horizontal nombrado. No abrir Modo D salvo pedido. |
| Crear año desde esta pestaña | Fuera de alcance. POST de años existe en API; la UI de alta de año no es esta HU. |
| `docs/suite/design-system.md` | Sigue sin existir. Esta spec no lo crea (eso sería Modo A). |
| Ilustración `tarifario` | `ModuleTitle` resuelve por título (`organismo` → `organismos`). No inventar ilustración. |

---

## 16. Qué NO hacer

1. No reutilizar tarifas de Persona Natural ni `formatPesos` de ese módulo.
2. No tocar el FUR.
3. No crear permiso nuevo.
4. No poner Tarifario en el dock OT.
5. No editar conceptos, variante, clase, CONTROL ni TIPO EN FLIT. Solo TOTAL.
6. No ocultar variantes, bloques PDF ni `SIN TIPO ACTIVO`.
7. No cotizar ni pintar el bloque F5.
8. No añadir el valor del organismo a Datos comerciales.
9. No inventar GET de filas, GET de settings ni conteos.
10. No parsear el Excel en el cliente para armar la tabla.
11. No envolver la tabla en una segunda tarjeta.
12. No filtrar a mano con inputs en la cabecera.
13. No paginar con «Anterior / Siguiente».
14. No hardcodear HEX ni `slate-*`.
15. No implementar en esta entrega: la spec es para `frontend-agent`.
16. No reescribir el flujo de #15295; solo insertar flag + tabla en los huecos acordados.

---

## 17. Archivos que frontend-agent tocará (orientación, no implementación)

Crear, si #15295 aún no los creó:

- `frontend/app/admin/transit-offices/[id]/tarifario/page.tsx`
- `frontend/components/admin/transit-offices/tarifario/OtTarifarioSection.tsx` (orquestar año + flag + carga + tabla)
- cliente API de tarifario OT (años, GET filas, PATCH, PUT settings)

Crear para esta HU:

- `frontend/components/admin/transit-offices/tarifario/OtTarifarioFilas.tsx` — tabla, filtros, 4 estados
- `frontend/components/admin/transit-offices/tarifario/EditarTotalTarifarioModal.tsx`
- `frontend/components/admin/transit-offices/tarifario/OtTarifarioImpuestoFlag.tsx`
- tests de página / tabla / modal / flag / no-acceso / Datos comerciales sin campo de organismo

Modificar:

- `frontend/components/admin/transit-offices/ot-nav.ts` — pestaña `tarifario` si #15295 no lo hizo
- `frontend/lib/nav/module-access.ts` — `tarifario` en el grupo SuperAdmin
- `OtTarifarioSection.tsx` de #15295 — sustituir el hueco «Filas del tarifario» y montar el flag
- copy de `NoAccess` unificado
- tests de `ot-nav` / `module-access` si la pestaña es nueva

No modificar: portal Persona Natural, overlay FUR, `TarifasTab`, `CommercialForm` salvo que aparezca un campo editable de cobro del organismo (hoy no está). No tocar `packages/ui` ni `packages/shell`.

---

## 18. Criterios de aceptación → UI

| AC | Cómo se ve |
|---|---|
| AC1 Super Admin abre el año | Pestaña Tarifario. Selector. 21 columnas con CONTROL. Variantes, bloques PDF y `SIN TIPO ACTIVO` visibles. Filtro por columna. Modal para corregir TOTAL, incluido 0 → valor. Interruptor de impuesto. Año nuevo vacío hasta la primera carga. 4 estados. |
| AC2 gestor en Datos comerciales | No hay campo para escribir lo que cobra el organismo. El valor de venta permanece. El gestor no entra a Tarifario. |

---

## 19. Checklist para la auditoría posterior (modo C)

- [ ] Misma pestaña que #15295; orden año → flag → carga → filas → historial
- [ ] 21 columnas de plantilla, CONTROL visible, sin duplicar CONTROL
- [ ] Variantes, bloques PDF y `SIN TIPO ACTIVO` visibles y marcados como no cotizables
- [ ] `DataTable` con scroll horizontal nombrado y foco
- [ ] Filtros `EncabezadoFiltrable` en las 21 columnas; Acciones sin embudo
- [ ] Paginación `ot.tarifario.filas`
- [ ] Modal de TOTAL; no edición masiva
- [ ] Flag con switch, texto Sí/No y PUT settings
- [ ] Vacío de año nuevo distinto de filtro y de error
- [ ] No-SuperAdmin: sin pestaña, `NoAccess`, sin APIs
- [ ] Datos comerciales sin captura del valor organismo
- [ ] 4 estados por bloque
- [ ] WCAG 2.1 AA de §13
- [ ] Sin endpoints inventados
- [ ] Captura o lectura de código; no aprobar porque compile

**Veredicto de esta entrega:** spec lista para inyectar a `frontend-agent`. No hay implementación que auditar.

**Publicación:** sistemas externos cerrados. Spec no publicada en ADO.

**Coordinación #15295:** esa spec reservó «Filas del tarifario» y dejó el flag fuera. Esta spec llena ambos huecos y unifica el copy de no acceso.
