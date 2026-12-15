# Épica #14676 · Carga masiva de documentos entre trámites · Recorrido UX

> Autor: `ux-journey-agent` · Fecha: 2026-12-11 · Para: `frontend-agent` (construir), `qa-agent` (TCs), `flit-design-guardian` (validar).
> Fuentes: decisiones acordadas de la épica y prototipo navegable aprobado (5 pasos + configuración).
> No se reabren decisiones. No se toca código. Textos finales entre «comillas»; lo que va en `{llaves}` lo llena el sistema.

---

## 0. Qué se reutiliza y qué NO se toca

| Pieza existente | Archivo | Uso en esta épica |
|-----------------|---------|-------------------|
| Barra de selección del listado | `frontend/components/operacion/BarraSeleccionLote.tsx` (`children`) | El botón «Cargar documentos» entra como hijo de la barra, junto a «Descargar ZIP». Sin modificarla. |
| Selección | `frontend/hooks/useSeleccionLote.ts` (`lote.modelo`, `lote.contador`, `lote.limpiar`) | Fuente de los trámites marcados. Solo lectura. |
| Casilla de fila | `CasillaFilaLote` (misma archivo de la barra) | Ya existe en las filas de `TramitesTable.tsx`. |
| Tarjeta flotante de avance | `frontend/components/shared/LoteDescargaTracker.tsx` y `LoteDescargaAlertCard.tsx` | Es el PATRÓN (posición arriba a la derecha, minimizable con pestaña, región viva, tono por estado). Se construye una tarjeta hermana nueva con el mismo aspecto; no se modifica la existente. |
| Modal normal | `@/components/atom/Modal` (`size="xl"`, como «Nuevo trámite» en `app/tramites/page.tsx`) | Todas las ventanas del flujo. NO lateral. |
| Cargador | `Cargador` / `VehicleLoader` de `@flit/ui` (`packages/ui/src/Loader.tsx`) | Todo indicador de espera. Nunca spinner genérico. |
| Tabla | `table-styles` (`@flit/ui/table-styles`), `DataTable`, `table-cardlist.ts` para 375 px | Tabla del resultado y listas de la revisión. Sin tarjeta blanca alrededor. |
| Alertas | `InlineAlert` (`tone`: `warning`/`error`/`info`/`success`) | Todos los avisos en línea. |
| Pestañas | `SectionTabs` | «Por trámite» / «Zip con plantilla». |
| Iconos | `Icono` de `@flit/ui` (glifos `iconos-kit`): `nube-subir`, `archivo-subir`, `nube-bajar`, `carpeta`, `documento`, `archivo`, `check`, `alerta`, `ojo`, `candado`, `reloj`, `cerrar`, `mas`, `menos`, `ajustes` | Ver tabla de iconos en la sección 8. |
| Menú «Acciones» | `ActionsMenu` / `RowActionsMenu` | Solo en la fila del resultado (ver sección 3.5). No hay «Acciones» en la barra. |

**No se toca (regla dura):** `DocumentChecklist`, `BatchDropzone`, `BatchReviewPanel`, `useProcedureBatchUpload`, `CargaMasivaModal` (Excel), `LoteDescargaTracker`, `BarraSeleccionLote`, `useSeleccionLote`. Las piezas nuevas llevan nombre propio con prefijo `CargaDocumentos…` para que nadie las confunda con las anteriores.

---

## 1. Actor y objetivo

Una sola lógica para tres roles. Lo único que cambia es QUÉ trámites ve y puede marcar.

| Rol | Contexto previo | Qué ve en el listado | Nota en la ventana |
|-----|-----------------|----------------------|--------------------|
| Gestor | Su compañía | Sus trámites visibles | Sin encabezado de compañía |
| Super Admin | Elige primero la compañía en el listado (selector existente) | Solo los de esa compañía | Encabezado fijo en la ventana: «Compañía: {nombre}». La selección no cruza compañías: si cambia de compañía, la selección se limpia (comportamiento actual del listado). |
| OT con alcance de clientes | Su alcance (Todos / Específicos / excepto reservados) | Solo trámites dentro de su alcance | Sin encabezado extra |

**Objetivo:** cargar de una vez los documentos que faltan en muchos trámites (borrador y subsanación), revisar lo que el OCR entendió y confirmar. Nada se adjunta hasta confirmar.

Seguridad visible: ningún mensaje dice nunca que una placa o ID «existe en otra compañía». Todo lo que no está entre los trámites visibles/seleccionados recibe el mismo texto: «No encontramos este trámite entre los seleccionados.»

---

## 2. Recorrido (mínimo de pasos)

| # | Pantalla | Acción del usuario | Resultado |
|---|----------|--------------------|-----------|
| 1 | Listado de Trámites | Marca filas (casilla) y pulsa «Cargar documentos» en la barra de selección | Se abre la ventana «Cargar documentos». |
| 2 | Ventana «Cargar documentos» | Por trámite: suelta o elige archivos en la fila de cada trámite. O pestaña Zip: «Descargar plantilla», llena carpetas, «Subir zip». Pulsa «Analizar documentos» | La ventana se cierra; el lote pasa a segundo plano. Aparece la tarjeta flotante con el avance. |
| 3 | Tarjeta flotante (cualquier pantalla) | Sigue trabajando. Al terminar, pulsa «Revisar» en la tarjeta | Se abre la ventana «Revisa antes de cargar». |
| 4 | Ventana «Revisa antes de cargar» | Ajusta marcas, asigna lo «Sin asignar», decide reemplazos. Pulsa «Cargar N documentos» | Se adjunta (por el camino normal de adjuntos). Avanza a Resultado en la misma ventana. |
| 5 | Ventana «Carga terminada» | Lee qué entró, qué no y por qué, y qué le falta a cada trámite. «Volver al listado» o «Nueva carga» | El listado se refresca. |

Total para el caso feliz: marcar, subir, esperar (libre), confirmar. Paso 3 es opcional de seguir en pantalla: el usuario puede trabajar en otra cosa.

Configuración (Admin FLIT): flujo aparte, sección 3.6.

---

## 3. Pantallas y estados

### 3.1 Paso 1 · Listado, barra de selección y botón

**Dónde:** dentro de `<BarraSeleccionLote>` en `TramitesTable.tsx`, como hijo, DESPUÉS de «Descargar ZIP». No es un botón de la barra de herramientas superior.

**Botón:** «Cargar documentos» con icono `nube-subir`. Estilo primario de la barra (el mismo del botón de descarga). Con elegibles: «Cargar documentos ({n})» solo cuando `n` difiere del contador total (ver abajo); si coinciden, «Cargar documentos».

**Permiso:** el botón y las casillas de fila aparecen con el permiso de adjuntar documentos (la barra aparece con ese permiso aunque el usuario no tenga descarga masiva). Requiere un cambio aditivo en `TramitesTable` para mostrar casillas y barra a esos usuarios; sin el permiso no se ve nada de esta función.

**Elegibilidad:** solo borrador y subsanación (misma regla `PermiteEdicionDatos`). La selección es compartida con «Descargar ZIP», así que puede traer trámites de otros estados:
- Hay al menos 1 elegible: el botón está activo. Al abrir la ventana, los no elegibles quedan fuera y se avisa (ver 3.2, aviso de recorte).
- Cero elegibles: botón deshabilitado con `title` y `aria-describedby`: «Solo se pueden cargar documentos en borradores y trámites en subsanación.»
- Las filas en otros estados mantienen su casilla (no se cambia el listado); no se deshabilitan casillas por esta función.

| Estado | Qué ve el usuario |
|--------|-------------------|
| Vacío (sin selección) | La barra existente sin acciones (ya es así). El botón no aparece. |
| Cargando (listado cargando) | Barra existente deshabilitada; el botón no aparece (la barra solo muestra hijos cuando `lleno` y `contador > 0`). |
| Error (listado falló) | Igual que hoy: el error del listado. Sin botón. |
| Lleno (con selección) | Botón activo o deshabilitado con motivo, como arriba. |

**Diferenciación con «Carga masiva» (Excel):** ver sección 6.

### 3.2 Paso 2 · Ventana «Cargar documentos»

Modal normal `size="xl"`. En 375 px ocupa toda la pantalla (hoja completa), con pie fijo.

**Encabezado:** título «Cargar documentos · {n} trámites» (singular: «Cargar documentos · 1 trámite»). Ayuda bajo el título: «PDF, JPG, PNG o WEBP · hasta 20 MB por archivo · hasta 100 trámites.» Super Admin: línea «Compañía: {nombre}».

**Pestañas** (`SectionTabs`, tablist con flechas): «Por trámite» (por defecto) y «Zip con plantilla». El contenido de cada archivo ya subido se conserva si cambia de pestaña.

**Avisos de recorte (arriba, `InlineAlert tone="warning"`):**
- No elegibles: «{k} trámites no admiten carga (solo borrador y subsanación) y quedaron fuera.» (singular: «1 trámite no admite carga (solo borrador y subsanación) y quedó fuera.»)
- Más de 100: «Máximo 100 trámites por carga. Entraron los primeros 100 del listado; los demás quedaron fuera. Carga el resto en otra tanda.» El zip se genera con esos mismos 100 (ver hueco H2).

#### Pestaña «Por trámite»

Una fila por trámite (`table-styles`, sin tarjeta blanca; en 375 px cada fila pasa a bloque con `table-cardlist`):

| Columna | Contenido |
|---------|-----------|
| ID | `{id}` en negrita (enlace a nueva pestaña, icono `ojo`, `aria-label` «Abrir el trámite {id} en una pestaña nueva») |
| Placa | placa con el estilo de placa de Trámites |
| Tipo | tipo de trámite; marca «Subsanación» si aplica |
| Faltan | lista corta: «Faltan: {Liquidación de impuesto, SOAT…}». Si ya tiene alguno: «Ya tiene: {…}». Más de 4: «y {n} más» con expansión. |
| Zona | «Suelta aquí los documentos de este trámite o Elegir archivos» (botón `nube-subir`) |

Tras subir: la zona muestra una etiqueta por archivo (nombre, tamaño, botón «Quitar» con icono `cerrar`, `aria-label` «Quitar {archivo}») y el botón «Añadir más».

**Líneas especiales por fila (solo lectura, informan, no bloquean):**
- Prenda con decisión: en Faltan aparece «Registro de prenda (decisión: registrar)» (el rótulo sale del tipo que dicta la decisión: ver sección 5).
- Prenda SIN decisión guardada: `InlineAlert warning compact`: «Falta la decisión de prenda en este trámite. Complétala en el trámite para cargar su documento.» + enlace «Abrir trámite». El documento de prenda no se ofrece en Faltan.
- Acreedor pendiente: línea informativa: «Acreedor de la prenda: se completa en el trámite.»
- Sin faltantes: la fila dice «Este trámite no tiene documentos pendientes.» y la zona queda activa solo para reemplazos (se explica en la revisión). Hueco H5.

**Botón de relleno de ejemplo del prototipo («Usar archivos de ejemplo en todos»): NO va al producto.**

| Estado | Qué ve |
|--------|--------|
| Vacío | Filas con zona vacía; «Analizar documentos» deshabilitado. Debajo del pie: «Suelta al menos un archivo para continuar.» |
| Cargando (calculando faltantes de los N trámites) | `VehicleLoader` con «Buscando lo que falta en tus trámites…» en lugar de la lista. Pie: «Volver» activo, «Analizar documentos» deshabilitado. |
| Error (no se pudieron calcular los faltantes) | `InlineAlert error` con título «No se pudieron consultar los documentos pendientes» y texto «Revisa tu conexión e inténtalo de nuevo.» + botón «Reintentar». |
| Lleno | Filas y zona de cada una. «Analizar documentos» activo con ≥ 1 archivo. |

**Errores por archivo en la zona (al soltar; el archivo no se agrega y la fila sigue usable). `role="alert"` en la línea de error de la fila:**
| Causa | Texto |
|-------|-------|
| Formato no admitido | «{archivo}: formato no admitido. Usa PDF, JPG, PNG o WEBP.» |
| Pesa más de 20 MB | «{archivo}: pesa más de 20 MB. Reduce el archivo y vuélvelo a subir.» |
| Duplicado en la misma fila | «{archivo}: ya está en este trámite.» |
| Vacío (0 bytes) | «{archivo}: el archivo está vacío. Elige otro.» |

#### Pestaña «Zip con plantilla»

Pasos numerados (lista ordenada):
1. «Descarga la plantilla: una carpeta por trámite seleccionado.»
2. «Pon cada archivo en su carpeta, con el nombre sugerido en faltantes.txt.»
3. «Sube el zip completo.»

Debajo, vista previa del árbol de la plantilla (texto monoespaciado, desplazable en horizontal; `aria-label` «Estructura de la plantilla»). Botones: «Descargar plantilla» (`nube-bajar`, secundario) y «Subir zip» (`nube-subir`, primario). Tras subir: «Zip cargado: {nombre} · {tamaño}» y «Quitar zip».

Nota fija bajo los botones: «Solo cuenta el ID de la carpeta (por ejemplo FT1-0000101); la placa es de ayuda. Si cambias el ID, el documento se asigna en la revisión.»

| Estado | Qué ve |
|--------|--------|
| Vacío | Pasos y árbol; «Analizar documentos» deshabilitado. |
| Cargando | Descarga: botón con `VehicleLoader` en línea pequeña y texto «Preparando la plantilla…». Subida: «Subiendo {nombre}…» con barra de avance y `Cargador` pequeño. |
| Error | Ver tabla siguiente. |
| Lleno | «Zip cargado» y «Analizar documentos» activo. |

| Error del zip | Texto (con salida) |
|---------------|--------------------|
| No se puede abrir | «No pudimos abrir el zip. Genera uno nuevo con la plantilla y súbelo de nuevo.» |
| No es zip | «{nombre} no es un zip. Sube el archivo .zip que armaste con la plantilla.» |
| Sin carpetas con ID | «No encontramos carpetas con un ID de trámite. Descarga la plantilla y usa sus carpetas.» |
| Supera el tamaño | «El zip pesa más de {límite} MB. Divídelo en dos y súbelos en dos cargas.» (`{límite}` es el valor configurado en Plataforma; 200 por defecto.) |
| Falla la descarga de la plantilla | «No se pudo generar la plantilla. Inténtalo de nuevo.» + «Reintentar» |

**Pie (ambas pestañas):** «Volver» (secundario; cierra la ventana; si hay archivos pide confirmar: «Si sales, se descartan los archivos que subiste. ¿Salir?» con «Salir» / «Seguir aquí») y «Analizar documentos» (primario).

**Al pulsar «Analizar documentos»:** la ventana se cierra y arranca el segundo plano. Toast de éxito: «Estamos analizando tus documentos. Te avisamos aquí cuando la revisión esté lista.» Si ya hay un lote activo del usuario, error: «Ya tienes una carga de documentos en curso. Espera a que termine o revísala desde la tarjeta.» (H6).

### 3.3 Paso 3 · Tarjeta flotante de avance

Nueva tarjeta hermana de la de descarga masiva, mismo montaje del Shell (arriba a la derecha, no ocupa barra superior ni dock ni botón de Dr. FLIT). Si coincide con la tarjeta de descarga: se apilan, la de carga de documentos debajo. Mismo comportamiento de minimizar → pestaña de 40×56 px en el borde con icono y %. Recuerda el estado minimizado por lote.

Contenido de la tarjeta, según estado:

| Estado | Título | Detalle | Icono / tono | Acciones |
|--------|--------|---------|--------------|----------|
| Vacío | La tarjeta no se pinta | | | |
| Cargando | «Carga de documentos · {n} trámites» | «Analizando {x} de {y} documentos» + barra | `Cargador` pequeño (animado) / tono info | «Minimizar» |
| Lleno (lista) | «Carga de documentos · {n} trámites» | «Lista para revisar» | `check` / tono éxito | «Revisar» (primario), «Descartar» |
| Error | «Carga de documentos · {n} trámites» | «No pudimos terminar el análisis. {salida}» | `alerta` / tono error | «Reintentar», «Descartar» |

Textos de error de la tarjeta:
- Fallo general: «No pudimos terminar el análisis. Inténtalo de nuevo; si sigue igual, avisa a soporte.»
- Sin conexión al consultar el avance: «Perdimos la conexión con el análisis. Sigue en marcha; volvemos a consultar en unos segundos.»
- Expiró la revisión sin confirmar: «La revisión caducó por llevar 7 días sin actividad. Vuelve a cargar los documentos.» La revisión sin confirmar se conserva 7 días sin actividad o hasta que el usuario la cancele con «Descartar».

Aviso de «revisión lista»: solo dentro de FLIT (tarjeta y toast); no se envía correo ni otra notificación externa.

«Descartar» pide confirmar con la ventana pequeña estándar: título «Descartar la carga», texto «Se pierde el análisis y no se adjunta nada. Los archivos no se guardan.», botones «Descartar» / «Cancelar».

Accesibilidad: región viva (`role="status"`, `aria-live="polite"`, `aria-atomic`) montada desde el primer render y vacía hasta tener lote (mismo criterio que `BarraSeleccionLote`). Se anuncia solo cada 10 % o al cambiar de estado, no en cada consulta. Anuncios exactos: «Analizando documentos: {p} %.», «La revisión está lista.», «No pudimos terminar el análisis.»

Con «menos movimiento» (`prefers-reduced-motion`) el `Cargador` queda quieto y el texto sigue informando; la barra no anima. El foco NO se mueve cuando el análisis termina; el aviso es de la región viva y de la tarjeta.

### 3.4 Paso 4 · Ventana «Revisa antes de cargar»

Se abre desde «Revisar» de la tarjeta. Modal normal `size="xl"`, 375 px a hoja completa.

**Encabezado:** «Revisa antes de cargar». Ayuda: «Marca lo que se carga. Lo dudoso viene desmarcado. Nada se adjunta hasta que confirmes.»

**Avisos en línea (arriba):**
- OCR apagado en configuración: `InlineAlert info`: «La lectura OCR está apagada: los tipos salen del nombre del archivo o de lo que elijas.»
- Hay «Ya cargado»: `InlineAlert warning` con texto «{k} documentos ya estaban cargados en su trámite. Marca los que quieras reemplazar.» y botón de texto «Reemplazar en todos» (al activarse pasa a «Dejar de reemplazar en todos»; no toca los bloqueados).
- Hay «Sin asignar»: `InlineAlert info`: «{k} documentos esperan que elijas su tipo o su trámite.»

**Estructura:** un grupo por trámite (cabecera: ID, placa, tipo; si es carpeta sin trámite: etiqueta «Carpeta sin trámite»). Cada grupo es una lista de filas-archivo (no tarjeta blanca; borde fino y cabecera con el fondo de cabecera de tabla). Cada fila: casilla · nombre del archivo → tipo · motivo en una línea · chip de estado · selector si aplica.

**Casos de fila (una tabla de verdad para el frontend):**

| Caso | Chip | Marcada por defecto | Texto del motivo (línea gris) | Control |
|------|------|---------------------|-------------------------------|---------|
| OCR válido | «OCR válido» (verde) | Sí | «OCR: placa {placa} coincide.» (o el detalle del veredicto: «OCR: vigente, placa coincide.») | Casilla |
| OCR no disponible | «OCR no disponible» (ámbar) | Sí | «OCR no disponible: se carga sin validar.» | Casilla |
| No coincide | «No coincide» (rojo) | No | «OCR: la placa del documento es {placaDoc}, no {placaTramite}.» (variante VIN: «OCR: el VIN del documento no es el de este trámite.») | Casilla (el usuario puede forzar marcarla; al hacerlo la fila muestra «Se cargará aunque no coincide.») |
| Ya cargado (opción C) | «Ya cargado» (ámbar) | No | «Ya tiene {tipo}. Márcalo para reemplazarlo.» | Casilla; «Reemplazar en todos» arriba |
| PDF con varios documentos | «Revisar tipo» (ámbar, `alerta`) | Sí, con el tipo de mayor confianza | «Este archivo parece traer varios documentos: revisa el tipo.» | Casilla + selector «Cambiar tipo» (solo faltantes del trámite); se carga como un solo documento |
| Gana quien carga primero | «No reemplazable» (gris, `candado`) | No, no marcable | «Ya lo cargó otra persona o proceso primero y no se puede reemplazar.» (H8) | Casilla deshabilitada con `aria-describedby` al motivo |
| Bolsa `otro` / `anexos_generales` | «Se agrega» (azul) | Sí | «Se suma a los que ya hay; no reemplaza ninguno.» | Casilla |
| Sin OCR (tipo sin lectura) | «Sin OCR» (gris) | Sí | «Este tipo no tiene lectura OCR: se carga por el nombre del archivo.» | Casilla |
| OCR apagado (interruptor global) | «OCR apagado» (gris) | Sí si el tipo salió del nombre; No si no | «OCR apagado · tipo por nombre.» | Casilla |
| Sin asignar (tipo) | «Sin asignar» (ámbar) | No, deshabilitada hasta elegir | «No pudimos saber el tipo de este documento.» (con OCR apagado: «El nombre no dice el tipo.») | Selector «Elegir tipo…» con SOLO los faltantes de ese trámite. Al elegir, la casilla se marca. |
| Carpeta con ID no seleccionado | «Trámite no seleccionado» (rojo) | No, deshabilitada hasta asignar | «No encontramos este trámite entre los seleccionados.» | Selector «Asignar a trámite…» con SOLO los trámites seleccionados (muestra «{ID} · {placa}»). Tras asignar, el archivo pasa al grupo de ese trámite y se evalúa de nuevo (puede quedar «Sin asignar» si no hay tipo). |
| Prenda sin decisión | Sin chip de archivo; aviso de grupo `warning` | n/a | «Falta la decisión de prenda en el trámite. Puedes cargar los demás documentos; la prenda se carga después de completar la decisión.» + enlace «Abrir trámite» | El archivo de prenda no se ofrece: queda en el aviso, no en la lista marcable |
| Acreedor pendiente | Línea informativa en el grupo | n/a | «Acreedor de la prenda: se completa en el trámite.» + enlace «Abrir trámite» | Ninguno |
| Archivo defectuoso (ilegible/protegido) | «No se pudo leer» (rojo) | No, deshabilitada | «El archivo está protegido o dañado. Súbelo de nuevo en otra carga.» | Ninguno |

**Selector:** `select` nativo estilizado (accesible, abre bien en móvil). Su `aria-label`: «Elegir tipo para {archivo}» / «Asignar {archivo} a un trámite». Si el trámite ya no tiene faltantes asignables, la opción única es «Otro documento» (bolsa `otro`), salvo que el PO decida lo contrario (H5).

**Contador y confirmación (pie fijo):**
- Línea a la izquierda, región viva: «{c} de {t} documentos marcados · {n} trámites».
- Si hay reemplazos marcados, línea de advertencia sobre el pie: «Se reemplazarán {r} documentos que ya estaban cargados.»
- «Volver» (secundario): vuelve a la tarjeta sin perder la revisión («Tu revisión sigue disponible desde la tarjeta.»); no descarta.
- «Cargar {c} documentos» (primario; singular «Cargar 1 documento»). Deshabilitado con 0 marcados y `title` «Marca al menos un documento.» No hay segundo cuadro de confirmación: el botón con el número ES la confirmación (menos pasos). Si hay reemplazos, el aviso de arriba los nombra y el botón dice «Cargar {c} documentos ({r} reemplazos)».
- Navegación por teclado: Tab recorre casilla → selector → siguiente fila; Espacio marca; no hay atajos propios.

| Estado | Qué ve |
|--------|--------|
| Vacío (todo desmarcado o lote sin archivos útiles) | «No hay documentos marcados para cargar.» + «Marca los que quieras cargar o vuelve y sube otros.» Botón primario deshabilitado. |
| Cargando (abriendo la revisión o confirmando) | Abriendo: `VehicleLoader` «Abriendo la revisión…». Confirmando: ver paso 5 (Cargando). Controles deshabilitados mientras confirma. |
| Error | Abrir: `InlineAlert error` «No se pudo abrir la revisión. Cierra e inténtalo de nuevo desde la tarjeta.» + «Reintentar». Confirmar (falla total): «No se pudo cargar los documentos. No se adjuntó nada. Inténtalo de nuevo.» + «Reintentar». |
| Lleno | Grupos y filas como arriba. |

### 3.5 Paso 5 · Resultado («Carga terminada»), misma ventana

Se muestra en la misma ventana tras confirmar. Mientras se adjunta:

| Estado | Qué ve |
|--------|--------|
| Cargando | `VehicleLoader` grande: «Cargando documentos…» + «{x} de {y} documentos» (región viva con el avance cada 10 %, no por documento). Sin botones (salvo «Cerrar», que deja seguir en la tarjeta: «Sigue en segundo plano»). |
| Error total | «No se pudo completar la carga. Lo que ya entró aparece abajo.» + «Reintentar los pendientes». |
| Vacío | No existe: confirmar exige ≥ 1 documento. |
| Lleno | Ver abajo. |

**Lleno:** título «Carga terminada». Ayuda: «Cada documento quedó en su trámite, con su bitácora y el veredicto OCR guardado en el documento.»
- Tres cifras: «{x} cargados» (éxito), «{y} no cargados» (ámbar si > 0), «{n} trámites».
- Si todo entró: `InlineAlert success`: «Se cargaron los {x} documentos.» y se oculta «No se cargaron».
- Tabla «No se cargaron» (`table-styles`): columnas Trámite · Archivo · Motivo · (Acciones). Motivos exactos:

| Motivo | Texto en la tabla |
|--------|-------------------|
| No coincide, desmarcado | «No coincide con el trámite (lo desmarcaste).» |
| Ya cargado, no reemplazado | «Ya estaba cargado; no se reemplazó.» |
| Gana quien carga primero | «Ya lo cargó otra persona o proceso primero; no se puede reemplazar.» |
| Sin tipo asignado | «Sin tipo asignado.» |
| Trámite no seleccionado | «No encontramos este trámite entre los seleccionados.» |
| Desmarcado | «Lo desmarcaste.» |
| Prenda sin decisión | «Falta la decisión de prenda en el trámite.» |
| Estado cambió | «El trámite ya no admite cambios (estado: {estado}).» |
| Bloqueo de compañía | «El trámite está bloqueado: {motivo}. Resuélvelo y vuelve a cargar.» (H9) |
| Falló el adjunto | «No se pudo adjuntar. Inténtalo de nuevo desde el trámite.» |
| Archivo no se pudo leer | «El archivo está protegido o dañado.» |

  La columna de acciones usa «Acciones» (`ActionsMenu`) por fila con «Abrir trámite» (enlace a nueva pestaña) y, si fue por fallo de adjunto, «Reintentar». Si una fila solo tiene un enlace, basta el enlace «Abrir trámite» sin menú.
- Tabla «Lo que le sigue faltando a cada trámite»: Trámite · Cargados · Faltan. Cuando no falta nada: chip «Completo». Con acreedor pendiente: «Acreedor de la prenda: se completa en el trámite.»
- Pie: «Nueva carga» (secundario; vuelve al paso 2 con los mismos trámites) y «Volver al listado» (primario; cierra, limpia la selección y refresca la lista).

Toast al cerrar: «Se cargaron {x} documentos en {n} trámites.» (si hubo no cargados: «Se cargaron {x} documentos; {y} no entraron.»)

### 3.6 Configuración · Admin FLIT › Trámites

Ubicación (decidida): en Plataforma, página hermana de «Contingencia RUNT» (`tramitesNav.ts`, hijos de `admin-plataforma`): «Carga de documentos» (`/admin/plataforma/carga-documentos`, solo Super Admin, icono `documento`, grupo del dock con subtítulo «Lectura OCR y tamaño del zip»), con el mismo armazón que `ContingenciaRuntPage` (volver, título, guarda de permiso). La página tiene dos ajustes: el interruptor y el tamaño máximo del zip.

**Tamaño máximo del zip:** campo numérico «Tamaño máximo del zip (MB)», valor por defecto 200. Ayuda: «Aplica a todas las compañías. Los zips más pesados se rechazan.» Botón «Guardar» (el campo no guarda al instante). Validación: entero mayor que 0; error «Escribe un número entero mayor que 0.» Toast al guardar: «Tamaño máximo del zip: {n} MB.» Error al guardar: «No se pudo guardar el tamaño. Inténtalo de nuevo.» Misma bitácora y línea «Último cambio».

**Interruptor** (control `role="switch"`, ya usado en admin):
- Etiqueta: «Lectura OCR en la carga masiva»
- Encendido (por defecto): «Encendida: cada archivo se valida contra su trámite y se extraen sus datos.»
- Apagado: «Apagada: los archivos se cargan sin OCR; el tipo sale del nombre sugerido o de lo que elija el usuario.»
- Texto fijo debajo: «Aplica a todas las compañías. No cambia el OCR dentro de cada trámite.»
- Cambio: guarda al instante con toast «Lectura OCR en la carga masiva: encendida.» / «…: apagada.» Apagarlo no pide confirmación (es reversible). Cada cambio queda en bitácora (quién y cuándo) y se muestra «Último cambio: {usuario} · {DD/MM/YYYY HH:mm}» (formato de la Épica #12552).

| Estado | Qué ve |
|--------|--------|
| Vacío | No aplica: el interruptor siempre existe. |
| Cargando | `CarLoader`/`Cargador`: «Cargando la configuración…» |
| Error | `InlineAlert error` «No se pudo cargar la configuración.» + «Reintentar». Al guardar: toast error «No se pudo guardar el cambio. El interruptor volvió a su valor anterior. Inténtalo de nuevo.» |
| Lleno | Interruptor con su texto y «Último cambio». |

Teclado: Espacio/Enter alternan; `aria-checked`; el texto de estado en región viva.

---

## 4. Estados globales del lote (resumen para QA)

`Nuevo` → `Analizando` → `Revisión lista` → `Adjuntando` → `Terminado` (también `Fallido`, `Descartado`, `Caducado`). La tarjeta refleja Analizando/Revisión lista/Fallido/Caducado; la ventana refleja Adjuntando/Terminado.

---

## 5. Plantilla del zip

### 5.1 Carpetas

- Una por trámite seleccionado y elegible, con el nombre `{ID}_{placa}`, por ejemplo `FT1-0000101_AAA123/`. Si el trámite no tiene placa aún (matrícula inicial): `{ID}_sin-placa/`.
- Solo cuenta el ID (lo anterior a `_`); la placa es ayuda visual.
- En la raíz del zip, un archivo `LEEME.txt` de una línea: «Pon cada documento en la carpeta de su trámite y sube este zip completo.» (H10 si el PO no lo quiere.)
- Si hay recorte a 100, la plantilla trae solo esas 100 carpetas.

### 5.2 `faltantes.txt` (dentro de cada carpeta)

Texto plano UTF-8 con BOM, saltos de línea de Windows. Contenido exacto (las partes con `{}` las llena el sistema; los bloques sin elementos se omiten con su título):

```
TRÁMITE {ID} · PLACA {placa}
{Tipo de trámite} · Estado: {Borrador | Subsanación}

LO QUE FALTA
Pon cada archivo en esta carpeta con el nombre sugerido (la extensión puede ser pdf, jpg, png o webp).

[ ] {nombre-sugerido}   {Rótulo del documento}   ({Obligatorio | Opcional})
[ ] ...

YA CARGADO (no hace falta subirlo)
- {Rótulo del documento}
Si subes uno de estos, en la revisión podrás elegir si lo reemplazas.

PENDIENTE EN EL TRÁMITE
- Acreedor de la prenda: se completa en el trámite.
- Falta la decisión de prenda: complétala en el trámite para cargar el documento de prenda.

NOTAS
- Formatos: PDF, JPG, PNG o WEBP · hasta 20 MB por archivo.
- No cambies el ID de la carpeta ni lo borres.
- Si usas otro nombre, igual lo analizamos; el tipo se propone solo o lo eliges en la revisión.
```

Reglas del contenido:
- Cada línea `[ ]` lleva el nombre de archivo SIN extensión en `kebab-case`, sin tildes ni mayúsculas, que es el campo `sugerenciaNombreArchivo` del contrato de faltantes. El reconocimiento por nombre compara sin extensión y sin mayúsculas.
- Orden: obligatorios primero, luego opcionales; dentro de cada grupo, primero básicos, luego prenda, transformaciones, Cámara de Comercio/escritura.
- Si un documento admite varios (tipos múltiples): se agrega « (puedes poner varios: -1, -2…)» al final de su línea y los nombres sugeridos terminan en `-1`, `-2`.
- Prenda sin decisión: no aparece como línea `[ ]`, solo en PENDIENTE EN EL TRÁMITE.

### 5.3 Nombres de archivo sugeridos por tipo

La fuente única es `sugerenciaNombreArchivo` del backend; esta tabla fija la convención y los casos conocidos para que front, back y QA hablen igual. Los básicos del checklist siguen la misma regla (slug del rótulo del catálogo; los confirma el backend, H4).

| Grupo | Documento | Nombre sugerido (sin extensión) | Condición para aparecer |
|-------|-----------|---------------------------------|-------------------------|
| Básicos del checklist | {Rótulo del catálogo}, ej. «Liquidación de impuesto» | slug del rótulo, ej. `liquidacion-de-impuesto` | Falta y está en el checklist del tipo de trámite |
| Prenda | Solicitud de prenda | `prenda-solicitud` | Decisión vigente: registrar |
| Prenda | Levantamiento de prenda | `prenda-levantamiento` | Decisión vigente: levantar |
| Prenda | Paz y salvo de prenda | `paz-salvo-prenda` | Decisión vigente que lo exija |
| Prenda | Limitación a la propiedad | `limitacion-propiedad` | Decisión vigente que lo exija |
| Transformaciones | Soporte del cambio de color | `soporte-cambio-color` | El trámite declara cambio de color |
| Transformaciones | Soporte de conversión de combustible | `soporte-conversion-combustible` | Declara conversión de combustible |
| Transformaciones | Factura de carrocería | `factura-carroceria` | Declara cambio de carrocería |
| Transformaciones | Certificado de blindaje | `certificado-blindaje` | Declara blindaje |
| Cámara de Comercio | Cámara de Comercio de {rol} | `camara-comercio-{rol}`, ej. `camara-comercio-vendedor` | Actor de ese rol es persona jurídica que la requiere (el resolver de Cámara decide) |
| Escritura | Escritura del representante de {rol} | `escritura-representante-{rol}`, ej. `escritura-representante-comprador` | Actor de ese rol sin Cámara vigente que la sustituya |
| Bolsas | Otro documento | `otro` (y `otro-1`, `otro-2`) | Siempre admitido; no cuenta como faltante |
| Bolsas | Anexo general | `anexos-generales` (y `-1`, `-2`) | Siempre admitido; no cuenta como faltante |

Notas: los roles salen del catálogo de roles del actor del trámite, en minúscula y sin tildes (H4 pide la lista exacta). Los soportes de color/combustible son «Opcional» en la lista. Los tipos sin lectura OCR (prenda_solicitud, prenda_levantamiento, paz_salvo_prenda, limitacion_propiedad, soportes, factura de carrocería, certificado de blindaje, escrituras) se identifican solo por este nombre o por el selector.

---

## 6. Cómo diferenciar «Cargar documentos» de «Carga masiva» (Excel)

Hoy «Carga masiva» (icono `archivo-subir`, `data-testid="tramites-carga-masiva"`) vive en la barra de herramientas superior y crea trámites desde un Excel. Para que nadie confunda:

| Aspecto | «Carga masiva» (existente) | «Cargar documentos» (nuevo) |
|---------|----------------------------|------------------------------|
| Dónde | Barra de herramientas superior del listado | Barra de selección, SOLO cuando hay trámites marcados |
| Verbo | Sustantivo («Carga masiva») | Verbo + objeto («Cargar documentos») |
| Icono | `archivo-subir` | `nube-subir` |
| Qué crea | Trámites nuevos desde Excel | Documentos en trámites que ya existen |
| `aria-label` | «Cargar trámites de forma masiva desde un archivo Excel» (sin cambios) | «Cargar documentos en los trámites seleccionados» |
| `title` | «Carga masiva desde Excel» (sin cambios) | «Sube los documentos de los trámites que marcaste» |
| Título de la ventana | «Carga masiva de trámites» (sin cambios) | «Cargar documentos · {n} trámites» |
| Texto de apoyo | Habla de Excel y de crear trámites | Habla de PDF/JPG/PNG/WEBP y de «documentos» |

No se renombra ni se mueve el botón existente (no se toca). La ayuda de la ventana nueva incluye: «¿Quieres crear trámites desde un Excel? Usa «Carga masiva» en la barra superior.» con enlace de texto que cierra esta ventana y abre la otra.

---

## 7. Responsive

| Ancho | Barra / botón | Ventana «Cargar documentos» | Revisión | Resultado | Tarjeta |
|-------|---------------|-----------------------------|----------|-----------|---------|
| 375 | La barra ya envuelve (`flex-wrap`); el botón queda en su línea, ancho completo si no cabe. Altura táctil ≥ 44 px. | Hoja completa; pie fijo con «Volver» y «Analizar documentos» apilados o en dos columnas iguales. Cada trámite es un bloque (ID+placa arriba, faltantes debajo, zona de ancho completo). Pestañas con desplazamiento horizontal. La zona NO depende de arrastrar: el botón «Elegir archivos» es el control principal. Árbol del zip con desplazamiento horizontal. | Una columna: casilla + nombre + chip; el selector pasa debajo (ancho completo). Casillas de 24 px mínimo (patrón `max-lg:h-6 max-lg:w-6`). Pie fijo con el contador arriba y el botón abajo. | Las dos tablas pasan a lista (`table-cardlist`). KPIs en una columna. | Ancho completo menos márgenes; minimizada es la pestaña lateral de 40×56 px. |
| 768 | Igual que 1440. | Modal centrado con márgenes; filas en dos líneas. | Selector a la derecha del chip. | Tablas normales con desplazamiento horizontal si hace falta. | Igual que 1440. |
| 1440 | Barra en una línea. | Modal `xl`; filas en tabla. | Grupos con filas en rejilla casilla / texto / chip+selector. | Tablas y KPIs de 3 columnas. | `max-w-xs` arriba a la derecha. |

Sin desplazamiento horizontal de la página en ningún ancho. Áreas táctiles ≥ 44 px en botones y ≥ 24 px en casillas. Con teclado virtual abierto en móvil el pie fijo no tapa el campo enfocado. Arrastrar y soltar es una mejora de escritorio; en táctil se usa el selector de archivos del sistema (permite cámara/galería).

---

## 8. Iconos y controles

| Acción | Control | Icono | Nota |
|--------|---------|-------|------|
| Abrir la carga desde la barra | Botón «Cargar documentos» | `nube-subir` | Botón (actúa) |
| Descargar plantilla | Botón secundario | `nube-bajar` | |
| Subir zip / elegir archivos | Botones | `nube-subir` | |
| Quitar archivo o zip | Botón de texto | `cerrar` | `aria-label` con el nombre |
| Abrir el trámite | Enlace (nueva pestaña) | `ojo` | Navegar = enlace |
| Reemplazar en todos | Botón de texto | `check` | Actúa sobre las filas |
| No reemplazable | Chip | `candado` | |
| Aviso | `InlineAlert` | `alerta` | |
| Avance | Tarjeta | `Cargador` | Nunca spinner |
| Revisión lista | Tarjeta | `check` | |
| Esperando | Texto | `reloj` | Solo si hace falta |
| Configuración | Interruptor | — | `role="switch"` |

Cada botón hace lo que dice: «Volver» nunca descarta sin avisar; «Descartar» sí descarta (y confirma).

---

## 9. Accesibilidad (WCAG 2.1 AA)

- Foco: al abrir cada ventana, al título; al cerrar, al botón que la abrió (o al listado si ya no existe). Al pasar a Resultado, el foco va al título «Carga terminada». Al asignar un archivo, el foco se queda en el selector.
- Atrapar foco en el modal y cerrar con Esc (con confirmación si hay archivos sin analizar); Tab y Shift+Tab en orden visual.
- Pestañas: patrón tablist (flechas, Home/End).
- Zona de archivos: es un `<button>` real asociado a un `<input type="file" multiple>`; arrastrar es opcional.
- Regiones vivas montadas desde el primer render: contador de la revisión, avance de la tarjeta, avance de adjuntar, mensajes de error por fila (`role="alert"`).
- El estado nunca se dice solo con color: cada chip lleva texto; cada fila deshabilitada explica su motivo con `aria-describedby`.
- Contraste ≥ 4.5:1 en texto y ≥ 3:1 en bordes y focos; modo claro y oscuro con los tokens de `globals.css`.
- Casillas y selectores con nombre accesible que incluye el nombre del archivo.
- `prefers-reduced-motion`: el `Cargador` queda quieto; la barra no anima; el texto informa.
- Lista de chips: no usar solo el color para «Ya cargado» vs «No coincide».

---

## 10. Huecos y decisiones

Resueltos por el usuario (decisión final):

| # | Resolución |
|---|------------|
| H1 | Interruptor en Plataforma, página hermana de Contingencia RUNT, solo Super Admin. En la misma página, tamaño máximo del zip editable. |
| H2 | Con más de 100 seleccionados entran los primeros 100 del listado (ambas pestañas; el zip se genera con esos 100). |
| H3 | Zip máximo 200 MB por defecto, configurable en esa página. |
| H6 | Un lote activo por usuario; si intenta otro, sale el texto de 3.2. |
| H7 | La revisión sin confirmar se conserva 7 días sin actividad o hasta cancelar. |
| H11 | El botón y las casillas aparecen con el permiso de adjuntar documentos (cambio aditivo en `TramitesTable`). |
| H12 | Aviso en línea; el documento anterior queda en la bitácora. |
| Aviso | «Revisión lista» solo dentro de FLIT. |
| OCR | Compara placa y VIN; el veredicto queda guardado en el documento del trámite. PDF con varios documentos: se toma el de mayor confianza y se avisa (caso agregado a la tabla de 3.4). |

Resueltos con mi propuesta (el usuario los dejó así):

| # | Resolución |
|---|------------|
| H4 | Roles y nombres de los básicos los toma el backend del catálogo; la sección 5.3 es la convención. |
| H5 | Trámite sin faltantes: fila informativa; archivo extra solo como «Otro documento». |
| H8 | Texto genérico del motivo de «gana quien carga primero». |
| H9 | Se muestra el motivo que devuelva el backend. |
| H10 | `LEEME.txt` en la raíz del zip. |
| H13 | Se monta la tarjeta nueva en el `Shell` junto a la de descarga masiva. |
| H14 | Sin descarga CSV del resultado. |

Sin huecos abiertos.

---

## 11. Entrega

- `frontend-agent`: construir con los componentes de la sección 0; archivos nuevos con prefijo `CargaDocumentos…`. No reinterpretar textos ni estados.
- `qa-agent`: derivar TCs de la tabla de casos de la sección 3.4, los 4 estados de cada pantalla, los roles de la sección 1 y la separación de compañías (el mensaje nunca revela otra compañía).
- `flit-design-guardian`: validar fidelidad con `globals.css` y los patrones de Trámites (la maqueta usa otra paleta solo para ilustrar; manda `globals.css`).
