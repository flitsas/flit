# Spec UI — HU #15291 · Cotización compañía – Administrar clases y mapeos

**Fecha:** 2026-12-29  
**Agente:** ui-agent (modo B)  
**Proyecto:** 2.0  
**Sistemas externos:** ninguno — esta spec queda en el repo; no se publicó en Azure DevOps.  
**HU:** #15291 `[FRONTEND]` · Feature #15280 · Épica #15203  
**Ruta:** `/admin/plataforma/clases-tarifario`  
**Depende de:** F1-HU1 (API de catálogo y mapeos). Esta spec no implementa código.

**Fuente de diseño usada:** heredada. `docs/suite/design-system.md` no existe / no está Aprobado. Rigen `flit-design-guardian`, `frontend/app/globals.css` (tokens `@flit/ui`) y los patrones vigentes de Plataforma.

**Patrón base:** pantalla administrativa de Plataforma (`layout.tsx` + `ModuleTitle` + `SectionTabs`) con tablas del modelo único (`DataTable`, `EncabezadoFiltrable` / `useTablaFiltros`, `UiStateBoundary`). De `TarifasTab.tsx` se toma **solo** el mecanismo de tabla, filtros y estados. No se toman columnas, copy, montos ni el formulario de tarifas de Persona Natural.

---

## 1. Propósito y alcance

El Super Admin mantiene la cadena que usa el tarifario de **compañía**:

1. Clase canónica de plataforma (`CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA`).
2. Mapa clase RUNT normalizada → canónico.
3. Mapa etiqueta de clase de un organismo → el mismo canónico.

Quien solo consulta trámites no abre la pantalla ni guarda. No aparece un permiso nuevo.

Esta pantalla **no** carga tarifarios, **no** muestra montos, **no** cotiza y **no** toca el FUR.

---

## 2. Decisiones de composición

Tres alternativas evaluadas:

| Opción | Qué es | Tradeoff |
|---|---|---|
| A · Tres tablas apiladas | Clases, RUNT y OT en un solo scroll | Cumple el AC, pero mezcla tres granos y obliga a pasar por catálogos largos para llegar al mapa del organismo. |
| B · `SectionTabs` en una ruta | Una pestaña por colección; el mapa OT pide organismo arriba | Misma ruta del diseño; cada tabla conserva filtros y página; el selector de OT es filtro de consulta, no columna. |
| C · Tres rutas hijas | `/clases`, `/runt`, `/organismos` | Navegación más pesada; el diseño fija una sola ruta. |

**Recomendación: B.** Es el patrón de Plataforma → Mandatos y Persona Natural (`SectionTabs` dentro de una ruta). El AC pide ver las tres colecciones; las pestañas las separan sin inventar rutas.

---

## 3. Jerarquía de la pantalla

Chrome: el de `/admin/plataforma/*`. No se reintroduce sidebar. No se envuelve el contenido en la tarjeta `rounded-2xl border bg-card/60` de Mandatos/FUR: Persona Natural ya monta pestañas y tablas sobre `.app-bg`, y `DataTable` trae su propio contenedor.

```
Shell + dock + topbar                          ← layout.tsx (sin cambios de chrome)
└─ .app-bg
   ├─ Volver al inicio                         ← ADMIN_BACK_LINK_CLS
   ├─ ModuleTitle
   │    título: Clases de tarifario
   │    subtítulo: cadena canónica de compañía; solo SuperAdmin
   │    ilustracion: "configuracion"           ← clave existente; ver §12
   ├─ InlineAlert tone="info"                  ← aviso de alcance (sin montos, distinto de FUR y de PN)
   └─ SectionTabs  ariaLabel="Secciones de clases y mapeos"
        ├─ Clases canónicas
        ├─ Mapeos RUNT
        └─ Mapeos por organismo
```

Orden de pestañas = orden de la cadena: primero el canónico, después RUNT, después el organismo.

Cada pestaña, de arriba abajo:

1. Encabezado de sección: título `h2`, una línea de ayuda, `CreateButton` a la derecha.
2. Filtro de consulta propio, solo en «Mapeos por organismo»: `SearchableSelect` de organismo.
3. Tabla (`DataTable`) con filtros por columna, paginación y `RowActions`.
4. Modal de alta/edición (`Modal`) cuando el Super Admin crea o edita.

Montaje de pestañas: igual que `PersonaNaturalConsole` — la primera visita monta el panel; al volver, se conservan filtros y página. `SectionTabs` ya deja el panel inactivo con `hidden`.

Pestaña inicial: **Clases canónicas**.

---

## 4. Navegación y dock

| Pieza | Spec |
|---|---|
| Layout | Reutilizar `frontend/app/admin/plataforma/layout.tsx` (`Shell` + dock). No crear otro layout. |
| Entrada dock | Hijo de **Plataforma** (`admin-plataforma`) en `tramitesNav.ts`. |
| Key | `admin-clases-tarifario` |
| Label | `Clases de tarifario` |
| Href | `/admin/plataforma/clases-tarifario` |
| Visibilidad | `superAdminOnly: true` (helper `superAdmin(...)` ya usado en Plataforma). |
| Permiso | Ninguno nuevo. No copiar el `permission: ["platform.persona_natural.manage"]` de Persona Natural. |
| Icono de línea | `iconoComo("tipos-tramite")` — glifo de catálogo ya existente. No crear glifo. |
| Descripción del dock | Omitir. `DOCK_ITEM_DESCRIPCION` no inventa textos para entradas que el prototipo no tiene. |
| Ilustración del dock | No hay clave `admin-clases-tarifario` en `ilustraciones.ts`. Queda el icono de línea. No inventar ilustración. |
| Posición | Después de «Tipos de trámites» y antes de «Confirmación RUNT»: es catálogo de plataforma, no consulta RUNT. |
| Ruta | El catch-all `/admin` ya es `superAdminOnly`. Defensa en profundidad en la página: si `!isSuperAdmin`, mismo bloque `NoAccess` que Persona Natural (icono de aviso + texto). No montar tablas ni disparar las APIs de F1. |

Copy de no acceso: `No tienes permiso para administrar las clases de tarifario.`

Un usuario que solo consulta trámites: no ve la entrada, no abre la URL, y si llegara a un guardado la API responde 403. La UI no ofrece un modo «solo lectura» para ese rol: el AC2 pide que no pueda cargar ni editar.

---

## 5. Componentes a reutilizar

No crear componentes nuevos en `packages/ui` ni en `packages/shell`. Componer con lo vigente:

| Pieza | Dónde | Uso |
|---|---|---|
| `ModuleTitle` | `@/components/atom/modules/ModuleTitle` | Cabecera de módulo |
| `ADMIN_BACK_LINK_CLS` | `@/components/admin/admin-ui-styles` | Volver al inicio |
| `SectionTabs` | `@/components/atom/SectionTabs` | Tres secciones |
| `InlineAlert` | `@/components/atom/InlineAlert` | Aviso de alcance; error de guardado; 403 de API |
| `CreateButton` | `@/components/atom/CreateButton` | Alta. Tamaño `md` (el `sm` baja a 11 px y rompe el piso de 12 px) |
| `DataTable` | `@/components/atom/DataTable` | Las tres tablas. `tarjeta` por defecto |
| `EncabezadoFiltrable` | `@/components/atom/TablaFiltrosBar` | Filtro en cada columna con datos |
| `useTablaFiltros` | `@/lib/tablas/useTablaFiltros` | Estado de filtros |
| `filtrarFilas` | `@/lib/tablas/filtrar-filas` | Filtro en cliente (las listas F1 no paginan en servidor) |
| `TablaFiltrosVacio` | `@/components/atom/TablaFiltrosBar` | Cero filas por filtro |
| `usePaginacion` | `@/components/atom/usePaginacion` | Una clave por tabla |
| `RowActions` | `@/components/atom/RowActions` | Editar / desactivar / reactivar |
| `StatusBadge` | `@/components/atom/StatusBadge` | Activa / Inactiva |
| `UiStateBoundary` | `@/components/admin/UiStateBoundary` | Vacío, error, lleno |
| `CarLoaderModal` | vía `DataTable` `status="loading"` o el mismo loader de TarifasTab | Carga |
| `Modal` | `@/components/atom/Modal` | Alta, edición, confirmación |
| `Button` | `@flit/ui/Button` | Guardar (`primary`), cancelar (`secondary`), desactivar (`alerta`) |
| `SearchableSelect` | `@/components/atom/SearchableSelect` | Organismo; clase canónica en formularios de mapeo |
| `Toast` / `useToast` | `@/components/admin/Toast` | Éxito de guardado |
| `usePermissions` | `@/hooks/usePermissions` | `isSuperAdmin` |

Campos de texto del modal: `<label>` real + input del kit / clases de formulario admin ya usadas en Plataforma. Un `placeholder` no sustituye el label.

**No reutilizar:** `TarifasTab`, `TarifaFormModal`, `TarifaHistorialModal`, `PnSeccionHeader`, `PnButton`, `pn-ui`, `formatPesos`, `admin-pn-tarifas`, ni ninguna pieza del portal Persona Natural.

---

## 6. Contenido por pestaña

### 6.1 Clases canónicas

**API:** `GET/POST /api/v1/admin/plataforma/vehicle-tariff-classes` · `PATCH .../vehicle-tariff-classes/{id}`

**Ayuda de sección:** `Catálogo de plataforma para el tarifario de compañía. No es la clasificación del FUR ni las tarifas de Persona Natural.`

**CreateButton:** `Nueva clase`

**Columnas** (todas con `EncabezadoFiltrable` salvo Acciones):

| Columna | Celda | Filtro |
|---|---|---|
| Código | `code` en mayúsculas | texto |
| Nombre | `name` | texto |
| Estado | `StatusBadge` Activa (`success`) / Inactiva (`neutral`) | selección; opciones = lo que pinta la celda |
| Acciones | `RowActions` | — |

**Clave de paginación:** `plataforma.clases-tarifario.clases`

**Alta (modal):** Código (obligatorio, máx. 40), Nombre (obligatorio, máx. 80), Activa (sí por defecto).  
**Edición:** Código en solo lectura (el tarifario y SOAT se apoyan en esta clave). Nombre y estado editables. El `PATCH` reenvía el mismo código si el contrato lo exige.

**Códigos prohibidos en copy de validación:** no usar `CAR`, `MOTORCYCLE` ni `TRAILER` como clase de tarifario. Los canónicos de plantilla son `CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA`. El Super Admin puede crear otra clase si el catálogo lo necesita; el código se guarda en mayúsculas.

**Semilla esperada:** las cinco clases activas, sin montos. Si el GET devuelve esa semilla, el estado es **lleno**, no vacío.

### 6.2 Mapeos RUNT

**API:** `GET/PUT /api/v1/admin/plataforma/runt-vehicle-class-maps`

**Ayuda:** `Traduce la clase que entrega el RUNT a la clase canónica. Si falta el mapa, el rubro organismo de la cotización queda No disponible.`

**CreateButton:** `Nuevo mapeo RUNT`

**Columnas:**

| Columna | Celda | Filtro |
|---|---|---|
| Clase RUNT | valor normalizado persistido | texto |
| Clase canónica | código + nombre (`CARRO · Carro`) | selección; opciones = clases que aparecen en las celdas |
| Estado | Activa / Inactiva | selección |
| Acciones | Editar; Desactivar o Reactivar | — |

**Clave de paginación:** `plataforma.clases-tarifario.runt`

**Alta / edición (modal):**

- Clase RUNT: texto obligatorio, máx. 80. Ayuda bajo el campo: `Se guarda normalizada: mayúsculas, sin tildes, sin espacios de más.`
- Clase canónica: `SearchableSelect` solo con clases **activas**. Label `Clase canónica`.
- Activa.

En edición, la clase RUNT normalizada es la clave única: solo lectura. Se puede cambiar el canónico y el estado.

**Semilla esperada:** mapas del DDL (`AUTOMOVIL` → `CARRO`, `MOTOCICLETA` → `MOTO`, …). Estado **lleno**.

### 6.3 Mapeos por organismo

**API:** `GET/PUT /api/v1/admin/transit-offices/{id}/vehicle-class-maps`  
**Catálogo de organismos (ya existe, no es API F1):** `GET /api/v1/admin/transit-offices`

**Ayuda:** `Úsalo cuando el organismo nombra la clase distinto. El tarifario sigue usando el canónico.`

**Filtro de consulta (arriba, se combina con los de columna):**

- `SearchableSelect` con label `Organismo`.
- Opción visible: nombre del organismo; hint: código OT si el listado lo trae.
- Sin organismo elegido: no se llama al GET de mapeos. Estado propio, distinto del vacío de colección (ver §7).

**CreateButton:** `Nuevo mapeo` — deshabilitado mientras no haya organismo elegido. Nombre accesible: `Nuevo mapeo del organismo {nombre}`.

**Columnas** (el organismo no va en columna: ya está fijado arriba):

| Columna | Celda | Filtro |
|---|---|---|
| Etiqueta del organismo | valor normalizado | texto |
| Clase canónica | código + nombre | selección |
| Estado | Activa / Inactiva | selección |
| Acciones | Editar; Desactivar o Reactivar | — |

**Clave de paginación:** `plataforma.clases-tarifario.ot`  
Al cambiar de organismo: limpiar filtros de columna y volver a página 1.

**Alta / edición:** Etiqueta del organismo (alta) o solo lectura (edición), `SearchableSelect` de clase canónica activa, Activa. Misma ayuda de normalización.

**Semilla:** no hay. El vacío por organismo es el estado inicial habitual.

---

## 7. Los 4 estados

Cada pestaña cubre vacío, carga, error y lleno **por su cuenta**. Un fallo en RUNT no tumba Clases.

Carga de tabla: `CarLoaderModal` / `DataTable` en `loading` (modelo único). Vacío y error: `UiStateBoundary`. Lleno: `DataTable` + `Pagination` («Filas por página» 10/20/30/50, primera/última, numerada).

### 7.1 Clases canónicas

| Estado | Qué se ve |
|---|---|
| Carga | Loader. Cabecera, aviso y pestañas siguen visibles. |
| Vacío | `Aún no hay clases canónicas. Crea la primera para armar el tarifario de compañía.` CTA: `Nueva clase`. |
| Error | `No se pudieron cargar las clases canónicas.` + Reintentar. |
| Lleno | Tabla. Si los filtros no dejan filas: `TablaFiltrosVacio`. |

### 7.2 Mapeos RUNT

| Estado | Qué se ve |
|---|---|
| Carga | Loader de esta pestaña. |
| Vacío | `Aún no hay mapeos RUNT. Sin mapa, la cotización no puede resolver la clase.` CTA: `Nuevo mapeo RUNT`. |
| Error | `No se pudieron cargar los mapeos RUNT.` + Reintentar. Si falló el catálogo de clases (necesario para el formulario), la tabla puede verse y el alta avisa: `No se pudieron cargar las clases canónicas para el formulario.` |
| Lleno | Tabla + `TablaFiltrosVacio` si aplica. |

### 7.3 Mapeos por organismo

| Estado | Qué se ve |
|---|---|
| Sin organismo | No es el vacío de colección. Mensaje: `Elige un organismo para ver y mantener sus mapeos de clase.` El selector permanece. Sin tabla. |
| Carga del listado de organismos | Loader breve en el selector / pestaña. |
| Error del listado de organismos | `No se pudieron cargar los organismos.` + Reintentar. |
| Carga de mapeos | Loader de la tabla. |
| Vacío (organismo sin filas) | `{Nombre} aún no tiene mapeos de clase. Créalos solo si ese organismo nombra distinto.` CTA: `Nuevo mapeo`. |
| Error de mapeos | `No se pudieron cargar los mapeos de {Nombre}.` + Reintentar. |
| Lleno | Tabla + `TablaFiltrosVacio` si aplica. |

### 7.4 Guardado

- Mientras guarda: modal `busy`, botón con `cargando`.
- Éxito: cierra modal, toast (`Clase guardada.` / `Mapeo RUNT guardado.` / `Mapeo del organismo guardado.`), recarga la tabla de esa pestaña.
- Error de validación o 409 de unicidad: `InlineAlert` **dentro** del modal; el modal no se cierra.
- 403 al guardar: `InlineAlert` `No tienes permiso para guardar este cambio.` No fingir éxito.
- 401: el flujo de sesión vigente; no inventar pantalla.

### 7.5 Acceso denegado (AC2)

No es el estado «error» de la tabla. Es la pantalla `NoAccess` **antes** de pedir las APIs F1. El dock no muestra la entrada.

---

## 8. Acciones de fila y baja

No hay `DELETE` en el contrato §6.1. La baja es **desactivar** (`is_active = false`) con `PATCH` (clases) o `PUT` (mapeos). Las FK son `RESTRICT`: no se ofrece borrar.

| Acción | Icono | Label accesible (ejemplo) |
|---|---|---|
| Editar | `lapiz` | `Editar clase CARRO` / `Editar mapeo RUNT AUTOMOVIL` / `Editar mapeo {etiqueta}` |
| Desactivar | el de baja ya usado en `RowActions` de catálogos (`tone: "danger"`) | `Desactivar clase CARRO` |
| Reactivar | acción `primary` | `Reactivar clase CARRO` |

Desactivar pide confirmación en `Modal` (`role="dialog"`, trampa de foco, Escape, foco de vuelta al disparador):

- Título: `Desactivar clase` / `Desactivar mapeo`
- Cuerpo: `Si desactivas esta clase o este mapa, la cotización no inventa otra clase: el rubro organismo queda No disponible cuando falte la cadena.`
- Confirmar: `Button` `alerta` `Desactivar`
- Cancelar: `Button` `secondary`

Reactivar no exige el mismo tono de alerta; sí un modal corto de confirmación para no cambiar el estado con un clic accidental.

`RowActions`: objetivo 40 px, `aria-label` + tooltip. Prohibidos botones de texto sueltos en la fila.

---

## 9. Formularios — copy y validación de UI

Validar en cliente lo obvio; el servidor manda.

| Campo | Regla visible |
|---|---|
| Código | Obligatorio. Mayúsculas. Sin espacios. |
| Nombre | Obligatorio. |
| Clase RUNT / etiqueta OT | Obligatorio. |
| Clase canónica | Obligatoria. Solo activas. |
| Duplicado | Mensaje: `Ya existe un registro con esa clave.` |

Errores junto al campo, texto ≥ 12 px, no solo color. El primer campo inválido recibe el foco al intentar guardar.

CTA del modal: `Guardar` (`Button` `primary`) y `Cancelar` (`secondary`). Guardar no es botón de consulta: no usar el sólido de «Buscar».

---

## 10. Accesibilidad WCAG 2.1 AA

| Criterio | Spec |
|---|---|
| Nombre de página | `ModuleTitle` es el `h1`. Cada pestaña tiene `h2` de sección. |
| Pestañas | `SectionTabs`: `role="tablist"`, flechas, Home/End, `aria-selected`, panel `tabpanel`. |
| Tablas | `<table>` semántica vía `DataTable`. Cabecera con nombre. Acciones con nombre que incluye el registro. |
| Filtros | Embudo con nombre (`Filtrar por Código`). Activo no solo por color: el control anuncia el filtro aplicado. |
| Formularios | `<label>` visible. `SearchableSelect` ya expone `label`. |
| Estado | Activa/Inactiva = badge **y** texto. Nunca solo color. |
| Contraste | Texto ≥ 4.5:1. Badges tintados de `StatusBadge`. Prohibido badge sólido con texto blanco. |
| Foco | Anillo visible en todo interactivo. Prohibido `outline-none` sin sustituto. |
| Teclado | Dock, pestañas, selector, filtros, paginación, `RowActions` y modales. |
| Modal | `role="dialog"`, `aria-modal`, trampa de foco, Escape, retorno al disparador. |
| Carga | `aria-busy` / `aria-live` del loader vigente. |
| Error | `role="alert"` del `UiStateBoundary`. |
| Tamaño | Ningún texto bajo 12 px. `CreateButton` `md`. |
| Movimiento | Respetar `prefers-reduced-motion` del loader vigente. |
| Color | Tokens de `globals.css` / `@flit/ui`. Cero HEX sueltos. No usar `slate-*`. Paleta `chrome` solo en el dock. |

---

## 11. Responsive

- Escritorio: pestañas en una fila; tabla completa; selector de organismo a ancho de campo, no a todo el viewport.
- &lt; 1024 px: `DataTable` ya convierte filas en tarjetas. Las acciones siguen alcanzables (40 px).
- Pestañas: si no caben, desplazamiento horizontal del `tablist`; no pasar a un `<select>` ajeno.
- Modal: ancho estándar del `Modal`; campos en una columna.
- El dock inferior no tapa la paginación: conservar el `pb-10` de las páginas de Plataforma.

---

## 12. Tokens y componentes que faltan

No hace falta token nuevo. No hace falta componente compartido nuevo.

Huecos **documentados**, sin inventarlos en frontend:

| Hueco | Qué hacer en esta HU |
|---|---|
| No existe ilustración ni clave de dock `admin-clases-tarifario` | Icono de línea `tipos-tramite`. En `ModuleTitle`, pasar `ilustracion="configuracion"` (clave existente de Plataforma). El título «Clases de tarifario» no matchea el mapa por título y caería en `inicio`. |
| No existe descripción de dock para esta entrada | Dejarla sin descripción. |
| El contrato §6.1 no publica DTO de GET/POST/PATCH/PUT | La UI asume los campos del DDL: `id`, `code`, `name`, `isActive`, `runtClassNormalized`, `otClassNormalized`, `vehicleTariffClassId`, `transitOfficeId`. Si F1-HU1 nombra distinto, el cliente se adapta; no se inventan campos de dinero ni de FUR. |
| `PUT` de mapeos no dice si reemplaza la colección o hace upsert de un ítem | La UI mantiene **un** mapeo por modal. El cliente arma el PUT según el contrato que entregue F1-HU1. Si el PUT reemplaza la colección, reenviar la lista vigente tras el cambio local. No pintar un editor masivo. |
| `GET` de mapeos por OT exige `{id}` | El selector de organismo es obligatorio. No listar todos los OT en una sola tabla inventando un GET que el diseño no tiene. |

`CreateButton` tamaño `sm` usa `text-[11px]`: no usarlo aquí.

---

## 13. Qué NO hacer

1. **No reutilizar la UI de tarifas de Persona Natural** (`TarifasTab`, conceptos, pesos, vigencia, historial de tarifa, `admin.persona_natural_tariffs`). Esta pantalla no muestra dinero.
2. **No tratar estas clases como tarifas.** El título, el copy y las columnas hablan de clases y mapeos.
3. **No tocar el FUR:** ni overlay, ni casillas, ni firmas, ni observaciones, ni `tramites.vehicle_classification_fur`, ni la entrada dock «FUR», ni el simulador FUR.
4. **No crear un permiso nuevo** ni un módulo RBAC. Solo Super Admin (`superAdminOnly` + catch-all `/admin`).
5. **No poner esta UI en el hub del organismo.** El tarifario por año vive en F2 (`/admin/transit-offices/[id]/tarifario`). Aquí solo el mapa de etiquetas de clase.
6. **No incluir SOAT, servicio FLIT, simulador ni conciliación.**
7. **No usar códigos `CAR` / `MOTORCYCLE` / `TRAILER`.**
8. **No inventar clase** cuando falte un mapa: el copy habla de No disponible, no de un valor por defecto.
9. **No envolver las tablas en una segunda tarjeta** ni sustituir `DataTable` por una grilla de `div`.
10. **No filtrar a mano** con inputs en la cabecera. Estándar: `EncabezadoFiltrable` + `useTablaFiltros`.
11. **No paginar con «Anterior / Siguiente».**
12. **No hardcodear HEX** ni paleta `slate-*`.
13. **No implementar** en esta entrega: la spec es para `frontend-agent`.

---

## 14. Archivos que frontend-agent tocará (orientación, no implementación)

Crear, según diseño §8.3:

- `frontend/app/admin/plataforma/clases-tarifario/page.tsx`
- componentes de las tres pestañas y los modales, bajo `frontend/components/admin/plataforma/` (nombre a criterio de frontend; no meterlos en `persona-natural/`)
- cliente API de las rutas §6.1

Modificar:

- `frontend/components/atom/dock/tramitesNav.ts` — entrada `superAdminOnly`
- tests de dock / acceso si el repo los exige para entradas nuevas de Plataforma

No modificar: portal Persona Natural, overlay FUR, `TarifasTab`, layout de plataforma salvo que el chrome ya cubra la ruta (hoy sí).

---

## 15. Criterios de aceptación → UI

| AC | Cómo se ve |
|---|---|
| AC1 Super Admin consulta y mantiene | Entra por dock o URL. Tres pestañas. Tablas con filtro por columna. Alta/edición/desactivación. Vacío, carga, error y lleno en cada pestaña. |
| AC2 consulta no abre ni guarda | Sin entrada dock. URL cortada. Página `NoAccess`. Guardado 403 sin éxito falso. Cero permiso nuevo en RBAC y en el dock. |

---

## 16. Checklist para la auditoría posterior (modo C)

- [ ] Patrón Plataforma: layout, `ModuleTitle`, `SectionTabs`, dock `superAdminOnly`
- [ ] Tres tablas modelo único + filtros por columna + paginación
- [ ] 4 estados por pestaña; OT distingue «sin organismo» de «sin mapeos»
- [ ] Copy distinto de Persona Natural y de FUR
- [ ] Sin permiso nuevo
- [ ] WCAG 2.1 AA de §10
- [ ] Sin tokens ni componentes inventados
- [ ] Captura o lectura de código; no aprobar porque compile

**Veredicto de esta entrega:** spec lista para inyectar a `frontend-agent`. No hay implementación que auditar.

**Publicación:** sistemas externos cerrados. Spec no publicada en ADO.
