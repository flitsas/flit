# Épica #14676 · «Cargar documentos» · Ajustes de usabilidad y calidad visual

> Autor: `ux-journey-agent` · Fecha: 2026-12-12 · Para: `frontend-agent` (construir), `qa-agent` (TCs), `flit-design-guardian` (validar).
> Pedido del Tech Lead: «revisa bien el flujo, si es intuitivo y entendible para el usuario y que se vea bonito».
> Complementa `docs/design/epica-14676-recorrido-ux.md`; no reabre decisiones. Sin código. Manda `frontend/app/globals.css`.
> Revisado en el worktree `wt-15011` (rama `feature/AB-15011-carga-documentos-ui`).

---

## 1. Diagnóstico priorizado

| # | Gravedad | Qué estorba | Causa (verificada en el código) | Arreglo |
|---|----------|-------------|---------------------------------|---------|
| D1 | Alta | La ficha por trámite es una lista vertical etiqueta → valor de ~370 px. Con 10 a 100 trámites no se recorre y cuesta asociar valor con etiqueta. | `PestanaPorTramite` usa las clases `TABLA_CONTENEDOR_*` (`@max-[80rem]`), que miden el ANCHO DEL CONTENEDOR. La ventana (`size="xl"`) siempre es más angosta que 80 rem (1280 px), así que la tabla de 6 columnas SIEMPRE cae en modo tarjeta, incluso en un monitor de 1440 px. Cada celda queda como `etiqueta ··· valor` (`justify-between`, valor a la derecha). | Rediseñar la fila (sección 2): 3 columnas, cabecera de una línea, ~88 px en escritorio. Dejar de usar `TABLA_CONTENEDOR_*` aquí. |
| D2 | Alta | Cada fila repite lo que ya dicen los chips y el texto corrido (Faltan / Opcionales / Ya tiene son tres párrafos de ~12 px). Cuesta ver de un vistazo «qué le falta a este trámite». | `FaltantesTramite` pinta texto corrido separado por comas. | Chips: «Falta» (ámbar), «Opcional» (neutro), «Ya tiene» (con check). |
| D3 | Media | Un trámite completo ocupa tanto como uno vacío y la zona «Suelta aquí un archivo solo si quieres reemplazar…» (frase de 15 palabras) compite con los pendientes. | `ZonaSueltaTramite` siempre dibuja la caja punteada completa. | Trámite completo: fila atenuada de una línea con check; la zona se abre solo con «Reemplazar un documento». |
| D4 | Media | «Lo cargado por FLITO no se reemplaza» sale como texto corrido y, según la captura, también cuando ningún documento es de FLITO. | El código ya lo condiciona a `yaCargados.some(d => d.esFlito)`; si sale sin FLITO, el dato `esFlito` llega en `true` desde el backend o se coerciona mal en `tipos.ts`. | Cambiar a una marca en el documento (candado) y revisar el dato (ver sección 7, apartado «Dato»). |
| D5 | Media | La revisión muestra el tipo como «MATRICULA NUEVA» y el listado dice «Matrícula inicial». | `GrupoRevision.humanizar(tramite.procedureId)` convierte el código `MATRICULA_NUEVA` en mayúsculas sin tilde. El catálogo ya tiene el nombre (`PROCEDURE_TYPES` en `lib/constants/procedure-types.ts`, `code` → `name`). | Resolver el nombre por `code` con ese catálogo; si no existe, el nombre en minúscula con inicial (nunca el código crudo). |
| D6 | Media | Bajo cada archivo de la revisión sale «ok», un texto técnico sin sentido para el usuario. | `textoMotivo` cae en `i.ocr?.mensaje` y el OCR devuelve «ok». | Regla de la sección 4.3: el mensaje del OCR solo se muestra cuando aporta (algo salió mal o dudoso) y nunca si es trivial. |
| D7 | Baja | El fondo azul claro de hover/selección deja márgenes blancos irregulares. | `.kit-tabla tbody > tr:hover > td { background: var(--table-row-hover) }` pinta las CELDAS. En modo tarjeta la receta pone `px-0` a las celdas y el relleno (`px-3.5`) a la `<tr>`, así que el color no llega al borde de la tarjeta. | Con la fila nueva se resuelve sola (la fila en escritorio es tabla real; en celular la tarjeta se pinta en la `<tr>` con `bg-[var(--table-row-hover)]` vía `hover:`). |
| D8 | Baja | El subrayado de las pestañas «Por trámite / Zip con plantilla» no queda alineado. | `SectionTabs` pone `shrink-0` + `kit-pestana` (`padding 0 18px`, borde inferior 2 px gris y 3 px azul en la activa); el cambio de 2 a 3 px mueve la línea 1 px, y la lista (`overflow-x-auto`) recorta la sombra. | Ver 2.8: compensar el grosor, sin tocar `SectionTabs`. |
| D9 | Baja | «Faltan» contaba opcionales entre ventana/revisión y resultado. | Ya lo corrige otro agente. | Respetar la separación: «Falta» obligatorios y «Opcional» aparte, en todas las pantallas. |

Lo que funciona y NO se toca: botón en la barra de selección, tarjeta «Lista para revisar» (Revisar/Descartar con confirmación), revisión con chips «OCR válido» y selects de trámite/tipo, resultado con las tres cifras y la tabla «Lo que le sigue faltando» con chip «Completo».

---

## 2. Pestaña «Por trámite» · nueva ficha

### 2.1 Decisión de estructura

Se mantiene el modelo de tabla de Trámites (`table-styles`, sin tarjeta blanca; encabezado `TABLA_HEADER_BG/FG`) pero se pasa de 6 a **3 columnas** y se usan las clases `TABLA_MOVIL_*` (corte por ventana `max-lg`, 1024 px) en lugar de `TABLA_CONTENEDOR_*` (corte por contenedor, que aquí nunca llega a modo tabla).

| Columna (encabezado) | Contenido | Ancho en escritorio |
|----------------------|-----------|---------------------|
| «Trámite» | Una sola línea: ID con ojo · placa · tipo · estado (ver 2.2). Si no cabe, baja a dos líneas con el mismo orden. | `w-[34%]` |
| «Qué falta» | Chips «Falta», «Opcional», «Ya tiene» y avisos (ver 2.3). | `w-[36%]` |
| «Documentos» | Zona para soltar compacta (ver 2.4). | `w-[30%]` |

Las 6 etiquetas viejas (ID, Placa, Tipo, Estado, Faltan, Documentos) dejan de ser columnas: eran la causa de D1. El `<caption class="sr-only">` se conserva. Cada `<th scope="col">` se conserva con los textos nuevos.

### 2.2 Columna «Trámite» (cabecera de una línea)

Orden y componentes existentes:

1. **ID** en negrita (`font-bold text-foreground text-sm`). Si hay enlace: `<a>` con icono `ojo` (`h-3.5 w-3.5`) a la derecha, misma `aria-label` actual («Abrir el trámite {id} en una pestaña nueva»). Sin enlace (OT): solo el texto.
2. **Placa**: `<Placa placa={t.placa} />` de `@flit/ui/Placa` (amarilla, `md` = 92 px de ancho). Se deja en tamaño `md`; si la línea no cabe, baja a la siguiente. Sin placa: no se pinta nada (se quita el «—»).
3. **Tipo**: texto `text-xs text-[color:var(--di-text-secondary)]` con el nombre del listado («Matrícula inicial»), no el código.
4. **Estado**: chip del listado, NO texto plano. Mismo componente/estilo que `TramitesTable`: clase `estadoChipClass()` (`di-estado`) y `style={{ background, color, borderColor }}` con `estadoChipStyle(t.estado)` y texto `estadoLabel(t.estado)` (de `@/lib/tramites/estados`). Para no repetir el JSX del listado, crear un componente pequeño `ChipEstadoTramite` dentro de `carga-documentos/` (no tocar `TramitesTable`).

Medidas: línea con `flex flex-wrap items-center gap-x-2 gap-y-1`; alto de la fila de la cabecera 28 px (placa 92×~45 px es la pieza más alta: ver nota). Nota de alto: la placa `md` mide ~45 px de alto (`aspect-[33/16]`); por eso la fila completa queda en ~72–88 px. Es aceptable (un trámite = una placa visible) y es 4 veces menos que hoy.

### 2.3 Columna «Qué falta»

Una pila `flex flex-col gap-1.5` con hasta tres líneas, cada una opcional:

| Línea | Cuándo | Aspecto |
|-------|--------|---------|
| **Falta** | Hay obligatorios cargables | Chips con tono `warning`: `background: var(--badge-warning-bg); color: var(--badge-warning-fg); border: 1px solid var(--badge-warning-border)`, `rounded-full px-2 py-0.5 text-xs font-semibold`. Icono `alerta` `h-3 w-3` solo en el primero (no repetir). Máximo 3 visibles + chip-botón «+N» (`aria-expanded`, `min-h-11!` en táctil, mismo estilo con borde punteado). Expandido: todos, y el botón dice «Ver menos». |
| **Opcional** | Hay opcionales | Chips neutros: `--badge-neutral-bg/fg/border`, borde punteado (`border-dashed`), prefijo visible «Opcional: » en el primer chip; en los demás solo el nombre. Máximo 2 + «+N». NO suman al conteo de «Falta». |
| **Ya tiene** | `yaCargados.length > 0` | Texto, no chips, para que no compita: `text-xs text-[color:var(--di-text-tertiary)]` con icono `check` `h-3.5 w-3.5` en `--badge-success-fg` y los nombres separados por « · ». Cada documento de FLITO lleva el icono `candado` `h-3 w-3` antes del nombre y `title="Cargado por FLITO: no se reemplaza"` (más `aria-label`). Sin FLITO no hay candado ni nota. |

Colores por contraste: todos los chips usan los pares `--badge-*-bg/fg` del sistema (ya cumplen AA); no inventar colores. La leyenda de «Ya tiene» se reduce a una sola vez al pie de la ventana solo si algún trámite tiene documentos de FLITO: «[icono candado] = cargado por FLITO; no se reemplaza.» (con el icono `candado` real). Si ninguno lo tiene, no aparece nada.

Avisos que se conservan (solo lectura, no bloquean) con `InlineAlert tone="warning" compact` dentro de la celda:
- Prenda sin decisión: «Falta la decisión de prenda. Complétala en el trámite.» + enlace «Abrir trámite» (icono `ojo`).
- Acreedor pendiente: línea `text-xs` «Acreedor de la prenda: se completa en el trámite.»
- Otros bloqueados: «{documento}: {motivo}» en `text-xs` muted.

### 2.4 Columna «Documentos» (zona compacta)

Dentro de la celda, un solo contenedor `role="group"` (igual que hoy) con:

- **Vacía**: caja punteada baja: `rounded-lg border border-dashed border-[var(--border-strong)] px-3 py-2`, en una línea: icono `nube-subir` (`h-4 w-4`, muted) + «Suelta aquí o» + botón de texto «elige archivos» (enlace de acción en `text-flit-brand-ink underline`, es un `<button type="button">`, `min-h-11!`). Alto ~44 px. Texto corto: **«Suelta aquí o elige archivos»**.
- **Arrastrando encima**: `border-flit-brand bg-flit-brand/5` (ya existe) + texto «Suéltalos aquí».
- **Con archivos**: los archivos como **chips en línea** (`flex flex-wrap gap-1.5`), cada uno `inline-flex max-w-full items-center gap-1 rounded-full bg-secondary pl-2.5 pr-1 py-0.5 text-xs`: icono `archivo` `h-3 w-3`, nombre truncado (`truncate max-w-[12rem]`, `title` = nombre completo + tamaño), y un botón **solo icono** `cerrar` (`h-4 w-4`, en un área táctil `min-h-11! min-w-11!` en táctil / `h-7 w-7` en escritorio) con `aria-label="Quitar {nombre}"`. Ya no hay palabra «Quitar» repetida en cada archivo. Al final de los chips, botón fantasma «Añadir» (icono `mas`).
- **Contador** cuando hay más de 3 archivos: línea `text-xs` «{n} archivos» sobre los chips.

### 2.5 Trámite completo (sin pendientes)

Condición actual `sinPendientes` (no hay faltantes cargables) sumada a «sin avisos de prenda»:

- Fila atenuada: `opacity-80` en el texto (sin bajar el contraste de la cabecera por debajo de AA: usar tinta `--di-text-secondary`, no `opacity` sobre texto pequeño), alto de ~56 px.
- Columna «Qué falta»: una sola frase con icono `check` verde: **«Completo · sin pendientes»**, y «Ya tiene: …» debajo en la misma celda como arriba.
- Columna «Documentos»: no hay caja punteada. Solo un botón terciario **«Reemplazar un documento»** (icono `nube-subir`, `text-xs`, `min-h-11!`) con `aria-expanded`. Al pulsarlo se muestra la zona compacta normal con la ayuda **«Solo si quieres reemplazar uno que ya tiene.»**. Si ya hay archivos añadidos, la zona se muestra abierta (no se oculta lo que el usuario puso).
- Un trámite «solo opcionales» NO es completo: mantiene la línea «Sin obligatorios pendientes» (texto actual `TEXTO_SIN_OBLIGATORIOS_PENDIENTES`) y los chips «Opcional», con la zona normal.

### 2.6 Estados de la ficha

| Estado | Qué se ve |
|--------|-----------|
| Vacío (sin archivos) | Cabecera + chips «Falta» + zona punteada «Suelta aquí o elige archivos». |
| Con archivos | Chips de archivo en la zona; la zona y el contador del pie («{n} archivos listos para analizar.») se actualizan. |
| Completo | Fila atenuada de una línea con check y «Reemplazar un documento». |
| Error de archivo | Debajo de la zona (dentro de la celda), `role="alert"`, `text-xs font-semibold text-destructive`, con icono `alerta` delante; el archivo NO entra y la fila sigue usable. Textos en 4.1. |
| Sin datos de faltantes de ese trámite | «No se pudo calcular lo que falta. Puedes cargar igual.» en la columna 2 (la zona sigue activa). |
| Cargando la pestaña | `VehicleLoader` «Buscando lo que falta en tus trámites…» (ya está). |
| Error de la pestaña | `InlineAlert error` + «Reintentar» (ya está). |

### 2.7 Densidad y lista larga

- Fila en escritorio: `py-2.5`, separadores `border-b border-[color:var(--di-border)]`; sin zebra.
- Mantener la paginación por tandas de 25 («Mostrar más trámites (N restantes)»). Con la fila nueva caben ~5 trámites visibles sin desplazarse en un modal de 70 vh (hoy 1,5).
- Encabezado de la tabla `sticky top-0` (ya lo trae `TABLA_HEADER_CELL_CLS`): al recorrer 100 trámites el usuario no pierde las columnas.
- **Pie del cuerpo, no del modal**: resumen compacto sobre la tabla (`text-xs text-muted-foreground`): «{n} trámites · {k} con documentos añadidos · {m} completos». Solo si n ≥ 6 (no estorba en cargas pequeñas).

### 2.8 Pestañas alineadas (D8)

Sin tocar `SectionTabs` ni los estilos `kit-pestana`: envolver el `SectionTabs` en un `div` con `className="[&_.kit-pestanas]:border-b [&_.kit-pestanas]:border-[var(--kit-gris)] [&_.kit-pestana]:border-b-0! [&_.kit-pestana--activa]:shadow-[inset_0_-3px_0_var(--kit-azul-texto)]"`. Con eso la línea base gris es una sola (la de la lista) y la activa dibuja su subrayado por dentro con `inset box-shadow`, sin crecer 1 px. Si el frontend-agent prefiere el arreglo en la fuente, proponer el cambio a `@flit/ui/Pestanas` en otra HU (afecta a toda la app: NO hacerlo aquí).

---

## 3. Pestaña «Zip con plantilla»

Está bien resuelta. Solo ajustes de cuidado:

- Los tres pasos: reemplazar `list-decimal` por una lista numerada con número en círculo (`h-6 w-6 rounded-full bg-secondary text-xs font-bold`), una línea cada paso, para que se lea como recorrido. Texto igual.
- Botones: «Descargar plantilla» y «Subir zip» ya tienen `min-h-11`. En 375 px apilarlos a ancho completo (`w-full sm:w-auto`).
- «Quitar zip» queda como enlace subrayado; pasarlo a botón terciario con icono `cerrar` y nombre accesible actual (ya es así): solo quitar `underline` y usar `hover:bg-secondary rounded-lg px-3`.
- El `<pre>` del árbol: añadir `max-h-48 overflow-y-auto` (con 100 trámites hoy puede medir miles de píxeles). `aria-label` y `tabIndex=0` se conservan.

---

## 4. Textos finales

### 4.1 Ventana

| Dónde | Texto actual | Texto final |
|-------|--------------|-------------|
| Encabezados de columna | ID · Placa · Tipo · Estado · Faltan · Documentos | «Trámite» · «Qué falta» · «Documentos» |
| Chips | «Faltan: a, b, c» | Chip por cada uno (el rótulo «Falta» va como prefijo del primer chip: «Falta · Factura») |
| Opcionales | «Opcionales: x» | Primer chip «Opcional · x» |
| Ya tiene | «Ya tiene: a, b · Lo cargado por FLITO no se reemplaza.» | «Ya tiene: a · b · [candado] c» (el candado lleva «Cargado por FLITO: no se reemplaza») |
| Completo | «Este trámite no tiene documentos pendientes.» | «Completo · sin pendientes» |
| Zona vacía | «Suelta aquí los documentos de este trámite» + «Elegir archivos» | «Suelta aquí o elige archivos» |
| Zona reemplazo | «Suelta aquí un archivo solo si quieres reemplazar uno de los que ya tiene.» | Botón «Reemplazar un documento»; ayuda «Solo si quieres reemplazar uno que ya tiene.» |
| Botón con archivos | «Añadir más» | «Añadir» (icono `mas`) |
| Quitar archivo | «Quitar» con texto | Solo icono `cerrar`, nombre accesible «Quitar {archivo}» |
| Prenda | «Falta la decisión de prenda: complétala en el trámite para cargar su documento. Abrir trámite» | «Falta la decisión de prenda. Complétala en el trámite.» + «Abrir trámite» |
| Pie, sin archivos | «Suelta al menos un archivo para continuar.» | Igual |
| Pie, con archivos | «N archivos listos para analizar.» | Igual |
| Errores de archivo | (ya definidos en el recorrido) | Igual. El nombre del archivo va en negrita: «**{archivo}**: formato no admitido. Usa PDF, JPG, PNG o WEBP.» |

### 4.2 Revisión (ajustes de texto)

| Dónde | Final |
|-------|-------|
| Tipo del trámite en la cabecera del grupo | Nombre del listado: «FT1-0000101 · Matrícula inicial» |
| Sin faltantes en la cabecera del grupo | «Completo» con icono `check` (en vez de «No le falta ningún documento») |
| Con faltantes | «Falta: a, b y 2 más» (se cambia «Faltan N:» por «Falta:» para que cuadre con el chip de la ventana; opcionales NO entran) |

### 4.3 Qué hacer con el mensaje del OCR («ok») en la revisión

Regla única en `textoMotivo` (fuente: `lib/tramites/carga-documentos/revision.ts`):

1. Si hay `motivo` del servidor o `ocrReason`: se muestra (ya es un texto pensado).
2. El `ocr.mensaje` crudo se muestra SOLO si `ocr.ok === false` o el chip es de tono `warning`/`danger`, Y no es trivial. «Trivial» = vacío, de menos de 4 letras o uno de `ok`, `ok.`, `válido`, `valido`, `valid`, `success` (sin importar mayúsculas).
3. Con chip «OCR válido» (tono success): no se escribe ninguna línea de motivo. El chip ya lo dice. Se retira el texto por defecto «OCR: coincide con el trámite.» (redundante).
4. Los demás textos por defecto («OCR apagado · tipo por nombre.», «Se suma a los que ya hay; no reemplaza ninguno.», etc.) se conservan: aportan.

Resultado: la fila de un archivo bueno queda de 2 líneas (nombre + chip, «Tipo · tamaño») y las líneas de motivo solo aparecen cuando hay algo que leer.

### 4.4 Resultado (ajustes de texto)

Sin cambios de textos. Solo mantener la separación Faltan / «Opcionales: …» (ya está en `TablasResultado`).

---

## 5. Tarjeta flotante, revisión, resultado y bandeja del OT · solo lo que mejora

### 5.1 Tarjeta flotante (`CargaDocumentosAlertCard`)

Es sólida. Solo tres cambios:

1. **Estado «lista para revisar» con contexto.** Hoy dice «Lista para revisar» sin cantidad. Añadir una línea `text-xs` bajo el texto: «{n} documentos · {t} trámites» cuando `lote.avance.archivosTotal > 0` (datos que ya vienen en el lote). Así se ve qué se va a revisar sin abrir.
2. **Texto de espera más corto.** `TEXTO_PUEDES_CERRAR` pasa de «Puedes cerrar la ventana y seguir trabajando. Te avisamos aquí cuando la revisión esté lista.» a **«Sigue trabajando; te avisamos aquí cuando esté lista.»** (la ventana ya está cerrada cuando se ve la tarjeta).
3. **Jerarquía de botones.** «Descartar» hoy compite en color rojo con el botón principal. Dejarlo como texto con `--badge-danger-fg` SIN fondo (ya es así) pero con icono `cerrar` `h-3.5 w-3.5` para que se lea como acción y no como etiqueta. Sin cambio de lógica ni de confirmación (la confirmación ya existe).

Se mantiene: región viva, minimizar con `ChevronsRight`, Cargador de carrito, barra de progreso, `min-h-11!`.

### 5.2 Revisión (`RevisionCargaModal`, `GrupoRevision`, `FilaArchivoRevision`)

1. **Cabecera del grupo**: tipo por nombre del listado (D5) y «Completo» con check (4.2). La barra oscura de `TABLA_HEADER_BG` se conserva.
2. **Placa**: añadir la placa como texto en la cabecera del grupo, ya viene en `etiquetaTramite` («ID · PLACA»). No usar `<Placa>` amarilla aquí (la barra es de color y competiría).
3. **Fila**: aplicar la regla del OCR (4.3). Con eso desaparece el «ok».
4. **Selects**: ya cumplen 44 px (`min-h-11`). En 375 px ya bajan a una columna bajo el nombre (`col-start-2`). Sin cambios.
5. **Resumen superior** (`revision-resumen`): conservar.

### 5.3 Resultado (`ResultadoCargaModal`, `TablasResultado`)

Sin cambios de diseño. Una sola mejora de texto en la celda «Cargados» (ya incluye «N no cargados» en `TABLA_CELDA_SECUNDARIA_CLS`, 10 px a 55 % de opacidad: **no cumple AA ni tamaño legible**). Subirlo a `text-xs` con `text-[color:var(--di-text-tertiary)]` en esa celda y en «Opcionales: …». No se cambia la clase global `TABLA_CELDA_SECUNDARIA_CLS` (afecta a todas las tablas): se usa clase local.

### 5.4 Bandeja del OT (`ClientProceduresSection`)

El botón ya está bien ubicado en la barra. Una mejora:

- En modo «todos los del filtro», la barra muestra el texto suelto `«Cargar documentos» aplica a trámites marcados uno a uno`. Reemplazarlo por un aviso con icono `info`/`alerta` pequeño y texto corto, **«Para cargar documentos, marca los trámites uno a uno.»**, con `text-xs text-muted-foreground` y `role="note"`. Sin comillas guillemet ni nombre de botón.
- `TEXTO_OT_SIN_ELEGIBLES` («Para cargar documentos, filtra los trámites en subsanación (Rechazado).») se conserva: es claro y dice qué hacer.

---

## 6. Accesibilidad y táctil

- **44 px**: toda acción nueva lleva `max-lg:min-h-11!` (o `min-h-11!` si siempre es táctil) por la regla global `button { min-height }` que está fuera de capa y pisa las utilidades normales. Aplica a: botón-enlace «elige archivos», chip «+N», botón-icono `cerrar` de cada archivo (también `min-w-11!`), «Añadir», «Reemplazar un documento».
- **Foco**: `focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand` en todo control nuevo (igual que el resto de la ventana). En chips-botón sobre fondo de color usar `ring-offset-1`.
- **Contraste AA**: chips con los pares `--badge-{tono}-bg/fg`; texto secundario `--di-text-secondary` (no `opacity-*` sobre texto pequeño). El candado y el check llevan siempre texto al lado o `aria-label`; nunca solo color.
- **Significado sin color**: «Falta» tiene el icono `alerta` y la palabra; «Opcional» la palabra y el borde punteado; «Ya tiene» el check.
- **Lectores de pantalla**: `<caption>` y `th scope="col"` se mantienen; la columna «Qué falta» tiene `aria-label` por celda solo si el contenido no es autoexplicativo: cada chip es texto. Los errores de archivo siguen en `role="alert"`. La región viva del pie sigue en `aria-live="polite"`.
- **Teclado**: orden natural ID → «elige archivos» → quitar de cada archivo → «Añadir». «Reemplazar un documento» usa `aria-expanded` y `aria-controls`. Se conserva el arrastre como atajo, nunca como única vía.
- **Menos movimiento**: sin animaciones nuevas; el expandir/contraer es instantáneo.

---

## 7. Comportamiento en 375 px

- Modal en hoja completa (ya es así). Tabla en modo tarjeta bajo 1024 px de VENTANA (`TABLA_MOVIL_*`): una tarjeta por trámite, `gap-2.5`.
- Dentro de la tarjeta (sin etiquetas «etiqueta ··· valor»; las 3 celdas se apilan con `block`, quitando `data-label`):
  1. Cabecera: ID (con ojo) + chip de estado en la misma línea (`justify-between`); debajo, placa y tipo en la siguiente línea.
  2. «Qué falta»: chips con `flex-wrap`; «Ya tiene» debajo.
  3. Zona: ancho completo; botón «elige archivos» a ancho completo (`min-h-11!`) si no hay archivos; chips de archivo con `max-w-full` y truncado.
- Alto de una tarjeta típica: ~170–210 px (hoy ~370). Trámite completo: ~84 px.
- Sin desplazamiento horizontal: la lista de chips siempre `flex-wrap`, nombres de archivo con `truncate`/`[overflow-wrap:anywhere]`.
- El pie del modal (Volver / Analizar documentos) queda fijo; en 375 px los dos botones comparten fila con el texto de estado arriba (`flex-wrap`, ya es así). Revisar que el texto «N archivos listos para analizar.» no se corte.
- La tarjeta flotante a 375 px: ancho `calc(100vw - 1.5rem)`, sin cambios.

**Dato a verificar antes de pintar «Ya tiene»** (D4): confirmar con el backend que `yaCargados[].esFlito` es `true` solo para documentos cargados por FLITO. Si llega `true` en todos, es un bug de datos (no de UI) y debe ir como hallazgo; el frontend no debe taparlo.

---

## 8. Lista de archivos

### 8.1 Tocar (todos en `C:\FLIT 2.0\wt-15011\frontend\`)

| Archivo | Cambio |
|---------|--------|
| `components/operacion/CargaDocumentosModal.tsx` | `PestanaPorTramite`: tabla de 3 columnas con `TABLA_MOVIL_*`, cabecera de una línea, resumen de pie del cuerpo, envoltorio de pestañas (2.8). Quita `COLUMNAS` de 6 y el `data-label` de 6 celdas. |
| `components/operacion/carga-documentos/FaltantesTramite.tsx` | Chips «Falta»/«Opcional», línea «Ya tiene» con check y candado por documento, estado «Completo». Se mantienen los `export const TEXTO_*` que usen tests; actualizar tests que busquen los textos viejos. |
| `components/operacion/carga-documentos/ZonaSueltaTramite.tsx` | Zona compacta de una línea, chips de archivo con botón-icono, «Reemplazar un documento» (modo `soloReemplazo`), textos nuevos. Misma firma de props (se añade solo, si hace falta, `completo?: boolean`). |
| `components/operacion/carga-documentos/PestanaZip.tsx` | Pasos numerados con círculo, botones a ancho completo en 375 px, `max-h` del árbol, «Quitar zip» como botón terciario. |
| `components/operacion/carga-documentos/ChipEstadoTramite.tsx` (NUEVO) | Chip de estado con `estadoChipClass`/`estadoChipStyle`/`estadoLabel`. |
| `components/operacion/carga-documentos/ChipsFaltantes.tsx` (NUEVO, opcional) | Si `FaltantesTramite` supera ~150 líneas, aquí van los chips «+N». |
| `components/shared/revision-carga/GrupoRevision.tsx` | Tipo por nombre del listado, «Completo» con check, «Falta:» sin opcionales. |
| `components/shared/revision-carga/FilaArchivoRevision.tsx` | Solo si la regla del OCR necesita llegar aquí; si basta con `textoMotivo`, no se toca. |
| `lib/tramites/carga-documentos/revision.ts` | `textoMotivo` con la regla 4.3; nuevo helper `nombreTipoTramite(code)` (usa `PROCEDURE_TYPES` por `code`, fallback con inicial en mayúscula, nunca el código crudo). Textos nuevos. |
| `components/shared/CargaDocumentosAlertCard.tsx` | Línea «{n} documentos · {t} trámites» en «lista», icono en «Descartar». |
| `lib/tramites/carga-documentos/lote.ts` | Solo el texto `TEXTO_PUEDES_CERRAR`. |
| `components/shared/resultado-carga/TablasResultado.tsx` | Tamaño/contraste de las notas secundarias (5.3). |
| `components/admin/transit-offices/ClientProceduresSection.tsx` | Solo el aviso del modo «todos» (5.4); nada más de ese archivo. |
| Tests de esos componentes | Actualizar queries de texto; añadir casos de las 4 variantes de fila (vacía, con archivos, completa, error de archivo) y de la regla del OCR («ok» no sale; mensaje real sí). |

### 8.2 NO tocar

- Carga masiva dentro del trámite: `DocumentChecklist`, `BatchDropzone`, `BatchReviewPanel`, `useProcedureBatchUpload`.
- `CargaMasivaModal` (Excel), `BarraSeleccionLote`, `useSeleccionLote`, `LoteDescargaTracker`, `LoteDescargaAlertCard`.
- `@flit/ui` (`Pestanas`, `table-styles`, `Placa`, `StatusBadge`), `SectionTabs`, `TramitesTable`, `globals.css` y cualquier token.
- La lógica de «Faltan»/opcionales que otro agente está corrigiendo (`separarObligatorios`, `resultado.ts`): solo se CONSUME.

---

## 9. Decisiones abiertas para el PO

| # | Decisión | Mi recomendación |
|---|----------|------------------|
| A1 | ¿La zona de suelta de un trámite completo queda oculta tras «Reemplazar un documento»? | Sí. Es lo menos común y libera la lista. |
| A2 | ¿Mostrar el mensaje crudo del OCR cuando es dudoso? | Sí, solo si aporta (4.3). |
| A3 | ¿Resumen del pie del cuerpo («{n} trámites · {k} con documentos · {m} completos») desde 6 trámites? | Sí. |
| A4 | ¿Corregir `esFlito` en backend si llega siempre en `true`? | Verificar primero (sección 7); si es dato, abrir Bug aparte. |
| A5 | ¿Arreglar el subrayado de pestañas en `@flit/ui` para toda la app? | HU aparte; aquí solo el envoltorio local. |
