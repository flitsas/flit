# Spec UI — Tarifario del organismo: filas manuales, datos del archivo y cobros adicionales

**Fecha:** 2026-12-29
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**Feature:** #15281 · Épica #15203
**Ruta:** `/admin/transit-offices/[id]/tarifario`, la misma pestaña de #15295 y #15296

**Fuente de diseño usada:** heredada, igual que en #15295.
**Mandan sobre esta spec:** `.claude/state/epica-15203/decisiones.md` y, después, `contrato-api.md`.

| Parte | HU de interfaz | Necesita | Contenido |
|---|---|---|---|
| **A** | #15319 | #15296 y API de #15317 | Crear, editar y retirar filas, columna Origen, aviso antes de reimportar, vista previa desactualizada |
| **B** | #15318 | #15296 y API de #15316 | Cobros adicionales y datos que trae el archivo |

El reparto sale de `mapa-carriles.md`. No se contrastó con los AC publicados en Azure DevOps, porque el sistema estaba cerrado para este encargo.
Según ese mapa, B se construye antes que A. Ninguna parte depende de la otra: donde se cruzan, se indica.

**Regla común** (#15295 §2.3): un campo ausente no se pinta; un `0` sí. La pestaña no se rompe si solo una de las dos partes está desplegada.

---

# Parte A — Filas manuales (#15319)

## A.1 Qué existe hoy y qué llega

Comprobado en el código el 2026-12-29.

| Ruta o campo | Estado |
|---|---|
| `GET` de filas, `PATCH /rows/{rowId}`, `rowVersion` | Hoy |
| `POST /rows`, `PUT /rows/{rowId}`, `DELETE /rows/{rowId}?rowVersion=` | Llega con #15317 |
| `GET /api/v1/admin/plataforma/ot-tariff-options` | Llega con #15317 |
| `origin`, `isQuotable`, `flitTypeRecognized`, `updatedAt` en la fila | Llega con #15317 |
| `GET /imports/{importId}`, `manualChanges`, `manualChangesTruncated`, `manualUpdatedCount`, `manualRetiredCount`, `isStale` | Llega con #15317 |
| 409 `lote_obsoleto` | Llega con #15317 |

Al desplegar esta parte, `Nueva fila` y `Retirar` se publican junto con su API, no antes.

## A.2 Columna Origen

Va después de `OBSERVACIÓN` y antes de `Acciones`, con filtro de selección. No es de la plantilla: la ayuda de la tabla añade `Origen y Acciones no forman parte de la plantilla.`

| `origin` | Texto | Tono |
|---|---|---|
| `import` | `Importada` | `neutral` |
| `manual` | `Manual` | `info` |
| `import_edited` | `Importada y editada` | `info` |

Si `updatedAt` llega, debajo del distintivo: `Editada el {fecha}`. Si ninguna fila trae `origin`, la columna no se monta.

## A.3 Crear y editar

- `Nueva fila` (`CreateButton`) a la derecha del `h2` `Filas del tarifario`. También en el vacío del año, como acción secundaria tras `Subir Excel`.
- El lápiz pasa a abrir `FilaTarifarioFormModal` en modo `editar`, con el mismo nombre accesible de #15296. El TOTAL se corrige ahí. Deja de haber un modal aparte para el TOTAL y la pantalla usa `PUT`; la ruta `PATCH` no se retira.
- Se amplía el modal de #15296 (§6.1): mismas secciones y orden, con campos en vez de lectura.

| Modo | Título | Botón | Aviso de éxito |
|---|---|---|---|
| `crear` | `Nueva fila` | `Crear fila` | `Fila creada.` |
| `editar` | `Editar fila` | `Guardar` | `Fila actualizada.` |

Si los filtros aplicados dejan fuera la fila guardada, el aviso añade: `Los filtros activos la ocultan.`

### Campos

| Sección | Campo | Control | Regla |
|---|---|---|---|
| Identificación | `CÓDIGO TRÁMITE` * | `SearchableSelect`, `{código} · {nombre}` | Códigos activos |
| | `TRÁMITE` | Texto, 150 | Vacío: nombre del catálogo |
| | `CLASE` * | `SearchableSelect`, `{código} · {nombre}` | Clases activas |
| | `VARIANTE` | Texto, 120 | Vacía es la fila base |
| | `TIPO EN FLIT` * | `SearchableSelect` | Tipos activos, `SIN TIPO ACTIVO` y `VARIANTE` |
| Conceptos | Los diez, con sus encabezados | `CampoPesos` | Vacío es NO APLICA |
| Total y control | `TOTAL (pesos)` | `CampoPesos` | Vacío es sin total |
| | `SUMA DE CONCEPTOS`, `CONTROL` | Lectura | Los calcula el servidor (D-4) |
| Documento | `NOMBRE EN EL DOCUMENTO` | Texto, 200 | — |
| | `PÁGINA` | Texto, 40 | — |
| | `OBSERVACIÓN` | Área de texto, 500 | — |

| Ayuda de | Texto |
|---|---|
| `TRÁMITE` | `Si lo dejas vacío se usa el nombre del catálogo.` |
| `VARIANTE` | `Vacía es la fila base. Las variantes no se cotizan.` |
| `Conceptos` | `Pesos enteros. Vacío significa NO APLICA; 0 es un valor de cero pesos.` |
| `TOTAL (pesos)` | `Vacío o 0 deja la tarifa No disponible.` |
| Suma y CONTROL al crear | `Se calculan al guardar.` |

- Con variante escrita, `TIPO EN FLIT` queda fijo en `VARIANTE`, con el texto `Las filas con variante usan siempre VARIANTE.` Al borrarla vuelve el valor anterior; si era `VARIANTE`, queda vacío. Con variante vacía, `VARIANTE` no se ofrece.
- Al editar una fila con tipo no reconocido, ese valor aparece como opción `{valor} · No reconocido`.
- Un código o una clase que ya no esté activo en el catálogo se muestra con `· Inactivo`; hay que elegir otro para guardar.
- El asterisco se explica arriba: `Los campos con * son obligatorios.`
- `PUT` reemplaza la fila: se envían siempre todos los campos, también los vacíos como `null`, más `rowVersion`.
- No se calcula la suma ni el CONTROL en el navegador, ni como vista previa.

### Salir con cambios

Cancelar, Escape, la X o el fondo, con cambios: el pie se sustituye por `Tienes cambios sin guardar.` con `Seguir editando` y `Descartar cambios`. No se abre un segundo modal. Sin cambios, cierra directo.

### Errores

| Código | Dónde | Texto |
|---|---|---|
| `codigo_tramite_obligatorio` | Campo | `Elige el código del trámite.` |
| `codigo_tramite_desconocido` | Campo | `Ese código de trámite ya no está disponible. Elige otro.` |
| `clase_obligatoria` | Campo | `Elige la clase.` |
| `clase_desconocida` | Campo | `Esa clase ya no está disponible. Elige otra.` |
| `tipo_flit_obligatorio` | Campo | `Elige el tipo en FLIT.` |
| `tipo_flit_invalido` | Campo | `Ese tipo en FLIT no es válido para esta fila.` |
| `total_invalido` | Campo | `El TOTAL debe ser un número entero de 0 en adelante.` |
| `concepto_invalido` | General | `Un concepto no es válido. Usa pesos enteros o déjalo vacío.` |
| `texto_demasiado_largo` | General | `Un texto supera el largo permitido.` |
| `grano_duplicado` | General | `Ya existe una fila vigente con ese trámite, variante y clase.` |
| `tipo_flit_duplicado` | General | `Ya hay otra fila base con ese tipo en FLIT y esa clase. Solo una puede dar el precio.` |
| `limite_filas` | General | `El tarifario ya tiene 2.000 filas, que es el máximo.` |
| `conflicto_concurrencia` | General | `Otra persona cambió esta fila. Recarga para ver los datos actuales.` + `Cerrar y recargar` |
| `fila_no_encontrada` | General | `Esta fila ya no está en el tarifario vigente.` + `Cerrar y recargar` |
| 403 | General | `No tienes permiso para administrar el tarifario de este organismo.` |
| Otro | General | `No se pudo guardar la fila. Inténtalo de nuevo.` |

El foco va al primer campo con error o, si es general, al aviso. En `grano_duplicado` y `tipo_flit_duplicado` se conserva todo lo escrito.

### Estados del modal

| Estado | Qué se ve |
|---|---|
| Cargando opciones | `Cargando opciones…`; `Guardar` deshabilitado |
| Error de opciones | `No se pudieron cargar las opciones del formulario.` + `Reintentar` |
| Vacío | Si no hay códigos o clases activos: `No hay clases o trámites activos en el catálogo. Revisa Plataforma, Clases de tarifario.` |
| Lleno | Formulario |

## A.4 Retirar una fila

Papelera en `RowActions`, nombre `Retirar {código} · {variante o Fila base} · {clase}`. Abre `RetirarFilaModal`, tamaño `md`:

| Pieza | Texto |
|---|---|
| Título | `Retirar fila` |
| Bajada | La identidad de la fila |
| Cuerpo | `La fila deja de estar vigente y no se usará al cotizar. Para volver a tenerla, créala de nuevo o vuelve a cargar el archivo.` |
| Aviso `warning`, si era cotizable | `Esta fila da el precio de su trámite y clase. Sin ella, la tarifa quedará No disponible.` |
| Botones | `Cancelar` · `Retirar fila` (`alerta`) |
| Éxito | Aviso `Fila retirada.`; el foco va al `h2` de la tabla |

409 y 404 con los textos de A.3. Otro error: `No se pudo retirar la fila. Inténtalo de nuevo.`
Se habla de «retirar», nunca de «eliminar»: el dato se conserva. No hay retiro en lote.

## A.5 Aviso de cambios manuales antes de reimportar (D-5)

En la vista previa de #15295, bajo las cifras y antes de los botones, si `manualUpdatedCount + manualRetiredCount` es mayor que 0:

- `InlineAlert tone="warning"`: `Este archivo cambia {x} y retira {y} registros creados o editados a mano. Si confirmas, manda el archivo.`
- `TarjetaPlegable` abierta, `Cambios sobre registros manuales`, con `DataTable` (`tarjeta={false}`, `ariaLabel="Cambios sobre registros manuales"`):

| Columna | Contenido |
|---|---|
| `Registro` | `label` del servidor; en cobros, precedido de `Cobro:` |
| `Origen` | Como en A.2 |
| `Qué pasa` | `Cambia` (`warning`) o `Se retira` (`danger`) |
| `Campos que cambian` | Encabezados de las columnas; `—` si se retira |
| `Valor actual` | `currentTotalCop` |
| `Valor del archivo` | `newTotalCop`; `—` si se retira |

- Un importe `null` se pinta `—`. Los `changedFields` se traducen con `columnas-tarifario.tsx`; ningún nombre técnico llega a la pantalla.
- Con `manualChangesTruncated`: `Se muestran los primeros 200 cambios.`
- El modal de confirmar repite el recuento: `Incluye {x} cambios y {y} retiros de registros hechos a mano.`
- No hay casilla para conservar filas: D-5 dice que manda el archivo. Para conservarlas, hay que incluirlas en el Excel.

## A.6 Vista previa desactualizada

- `isStale` sustituye la comprobación provisional de #15295 §8.
- `Retomar` pide `GET /imports/{importId}` y pinta el detalle completo, con los avisos guardados.
- Guardar, crear o retirar una fila con una vista previa abierta la desactualiza: se bloquea al momento con el texto de `lote_obsoleto` y se recarga el historial.

## A.7 Componentes

**Reutilizados:** los de #15295 y #15296, más `SearchableSelect` (`frontend/components/atom/`).
**Nuevos, en `frontend/components/admin/transit-offices/tarifario/`:** `RetirarFilaModal` y `CambiosManualesPreview`.
**Ampliados:** `FilaTarifarioFormModal`, `OtTarifarioFilas`, `columnas-tarifario.tsx`, `VistaPreviaTarifario`, `ConfirmarCargaTarifarioModal`, `OtTarifarioHistorial`, `admin-ot-tarifario.ts`.

## A.8 Responsive y accesibilidad

- Formulario a dos columnas desde 640 px y una por debajo; pie fijo.
- La tabla sube a `minWidth={3300}`. En tarjetas, `Origen` lleva su rótulo, como las demás (#15296 §10).
- Secciones como `fieldset` con `legend`. Etiqueta visible en cada campo y `aria-required` en los obligatorios.
- `TIPO EN FLIT` bloqueado se explica con texto asociado, no solo con color.
- Los avisos de la vista previa se leen antes que `Confirmar carga` en el orden de tabulación.
- Contraste 4.5:1, foco visible, solo tokens, ningún texto por debajo de 12 px.

## A.9 Criterios verificables

- **A-1.** Crear una fila válida la muestra con Origen `Manual` y con la suma y el CONTROL del servidor.
- **A-2.** Editar una fila importada la deja en `Importada y editada`; editar una manual no cambia su origen.
- **A-3.** La suma y el CONTROL no se pueden escribir ni se calculan en pantalla.
- **A-4.** Un concepto vacío se envía como `null` y se lee `NO APLICA`; `0` se lee `$ 0`.
- **A-5.** Escribir una variante fija `TIPO EN FLIT` en `VARIANTE`.
- **A-6.** `grano_duplicado` y `tipo_flit_duplicado` dan textos distintos y conservan lo escrito.
- **A-7.** Un 409 de concurrencia no pisa el cambio ajeno y permite recargar.
- **A-8.** Salir con cambios pide confirmación; sin cambios, no.
- **A-9.** Retirar pide confirmación, quita la fila de la tabla y avisa si daba precio.
- **A-10.** Reimportar un archivo que cambia una fila manual la lista con su valor actual y el del archivo antes de confirmar.
- **A-11.** Si el archivo trae los mismos valores, no aparece el aviso.
- **A-12.** Crear una fila entre la vista previa y la confirmación impide confirmar y muestra el texto de `lote_obsoleto`.
- **A-13.** `Retomar` recupera los avisos con los que se creó la vista previa.
- **A-14.** Un gestor recibe 403 en `POST`, `PUT` y `DELETE`, y no ve la pestaña.
- **A-15.** Cada bloque cubre cargando, vacío, error y lleno.
- **A-16.** Todo se usa solo con teclado, sin infracciones serias o críticas de axe y sin desborde a 375, 768 y 1440 px.
- **A-17.** Los criterios de #15296 siguen en verde, salvo que el modal ahora se titula `Editar fila`, tiene más campos editables y admite el TOTAL vacío (A-9, A-10 y A-11 de esa spec se actualizan).

**E2E sugeridos:** crear, editar y retirar (A-1, A-2, A-9); reimportar sobre una fila manual cambiada y otra retirada (A-10); fila creada en otra sesión antes de confirmar (A-12); dos filas base con el mismo tipo y clase (A-6); gestor por API (A-14).

---

# Parte B — Cobros adicionales y datos del archivo (#15318)

## B.1 Qué existe hoy y qué llega

Hoy no existe ninguna ruta ni tabla de cobros adicionales. Comprobado el 2026-12-29.

| Ruta o campo | Estado |
|---|---|
| `GET`, `POST /additional-charges`; `PUT`, `DELETE /additional-charges/{chargeId}` | Llega con #15316 |
| `additionalChargeCount`, `sourceFormat`, `taxFlag`, `warnings` en el preview | Llega con #15316 |
| `GET /api/v1/admin/plataforma/vehicle-tariff-classes`, para el selector de clase | Hoy |

La clase se toma de la ruta que ya existe y que usa la consola de clases. Así esta parte no espera a `ot-tariff-options`.

## B.2 Regla principal

Los cobros adicionales son **avisos**. En ninguna parte de la pantalla:

- se suman entre sí, ni al TOTAL de una fila;
- aparece un total, un subtotal o un pie con importes;
- se dice a qué trámites aplican más allá del texto que escribió el organismo: `TRÁMITES` es texto libre.

La retención en la fuente no se registra aquí: la calcula la cotización.

## B.3 Bloque

Entre `Filas del tarifario` e `Historial de cargas`. Tiene su propia llamada y sus propios estados; un fallo aquí no afecta a la tabla de filas.

| Pieza | Texto |
|---|---|
| `h2` | `Cobros adicionales` |
| `InlineAlert tone="info"`, siempre visible | `Estos cobros no están incluidos en el TOTAL. Se muestran como aviso y no se suman a la cotización.` |
| Botón | `Nuevo cobro` (`CreateButton`) |

`DataTable`, `minWidth={1200}`, `ariaLabel="Cobros adicionales {año}"`, clave `ot.tarifario.cobros`:

| Columna | Contenido | Filtro |
|---|---|---|
| `CONCEPTO` | `concept` | Texto |
| `¿APLICA?` | `Sí` (`info`) · `No aplica` (`neutral`) · `Por confirmar` (`warning`) | Selección |
| `TRÁMITES` | `proceduresText`; vacío: `—` | Texto |
| `CLASE` | `Todas` o el código | Selección |
| `TIPO DE VALOR` | `Fijo` · `Por año` · `Porcentaje del avalúo` · `Según liquidación` | Selección |
| `VALOR` | Ver tabla siguiente | Texto |
| `OBSERVACIÓN` | `observation`; vacía: `—` | Texto |
| `Origen` | Como en A.2 | Selección |
| `Acciones` | Editar y retirar | Sin filtro |

Orden: primero los que son aviso (`isNotice`), después los `No aplica`; dentro de cada grupo, el del servidor.

### Cómo se lee VALOR

Se aplica la primera regla que se cumpla:

| Caso | Celda |
|---|---|
| `applies` es `NO_APLICA` | `No aplica` |
| `FIJO` con importe | `$ 58.600` |
| `POR_ANIO` con importe | `$ 38.800 por año` |
| `PORCENTAJE_AVALUO` con tasa | `1 % del avalúo` |
| Sin importe ni tasa | `Valor por confirmar`, en texto normal, no en gris |

`$ 0` solo aparece si el importe guardado es cero. Un importe ausente nunca se pinta como cero. En `Según liquidación` también se lee `Valor por confirmar`; la columna anterior explica cómo se determina.

### Estados

| Estado | Qué se ve |
|---|---|
| Cargando | Cargador en el bloque |
| Vacío | `Este organismo no tiene cobros adicionales registrados para {año}.` + `Nuevo cobro` |
| Error | `No se pudieron cargar los cobros adicionales.` + `Reintentar` |
| Lleno | Aviso, tabla y paginación |
| Filtro sin coincidencias | `TablaFiltrosVacio` |

## B.4 Crear y editar

`CobroAdicionalFormModal`, tamaño `lg`. Títulos `Nuevo cobro adicional` y `Editar cobro adicional`. Botones `Cancelar` y `Crear cobro` o `Guardar`. Bajo el título: `No se incluye en el TOTAL.`

| Campo | Control | Regla |
|---|---|---|
| `Concepto` * | Texto, 120 | — |
| `¿Aplica?` * | `SelectorSegmentado`: `Sí`, `No aplica`, `Por confirmar` | `Sí` por defecto |
| `Trámites` | Texto, 300 | Ayuda: `Escríbelo como lo publica el organismo. FLIT no filtra por este texto.` |
| `Clase` | `SearchableSelect`, con `Todas` como valor por defecto | Clases activas |
| `Tipo de valor` * | `<select>` con las cuatro opciones | `Fijo` por defecto |
| `Valor (pesos)` | `CampoPesos` | Solo con `Fijo` o `Por año` |
| `Porcentaje del avalúo (%)` | Decimal, hasta 4 decimales, de 0 a 100 | Solo con `Porcentaje del avalúo` |
| `Observación` | Área de texto, 500 | — |

- Ayuda del valor y del porcentaje: `Si no lo conoces, déjalo vacío y se mostrará «Valor por confirmar».`
- Con `No aplica`, o con `Según liquidación`, el campo de valor no se muestra y se envía `null`. Al cambiar de tipo se envía `null` en el que ya no corresponde.
- El porcentaje se escribe como `1` y se envía como `0.01`, redondeado a 6 decimales. Se admite coma o punto.
- Salir con cambios: igual que en A.3.

| Código | Dónde | Texto |
|---|---|---|
| `concepto_obligatorio` | Campo | `Escribe el concepto.` |
| `concepto_reservado` | Campo | `La retención en la fuente no se registra aquí: la calcula la cotización.` |
| `aplica_invalido` | Campo | `Indica si el cobro aplica.` |
| `tipo_valor_invalido` | Campo | `Elige el tipo de valor.` |
| `valor_invalido` | Campo | `Escribe un valor válido o déjalo vacío.` |
| `clase_desconocida` | Campo | `Esa clase ya no está disponible. Elige otra.` |
| `texto_demasiado_largo` | General | `Un texto supera el largo permitido.` |
| `cobro_duplicado` | General | `Ya existe un cobro con ese concepto, trámites y clase.` |
| `conflicto_concurrencia` | General | `Otra persona cambió este cobro. Recarga para ver los datos actuales.` + `Cerrar y recargar` |
| `cobro_no_encontrado` | General | `Este cobro ya no está vigente.` + `Cerrar y recargar` |
| 403 | General | `No tienes permiso para administrar el tarifario de este organismo.` |
| Otro | General | `No se pudo guardar el cobro. Inténtalo de nuevo.` |

Avisos de éxito: `Cobro adicional creado.` y `Cobro adicional actualizado.`
Si las clases no cargan: `No se pudieron cargar las clases.` + `Reintentar`, sin perder lo escrito.

## B.5 Retirar

`RetirarCobroModal`, tamaño `md`. Título `Retirar cobro adicional`. Cuerpo: `El cobro «{concepto}» dejará de mostrarse como aviso. El TOTAL del tarifario no cambia.` Botones `Cancelar` y `Retirar cobro` (`alerta`). Éxito: `Cobro adicional retirado.` Error: `No se pudo retirar el cobro. Inténtalo de nuevo.`

## B.6 Datos del archivo en la vista previa

En el panel de #15295, tras los tipos no reconocidos y antes de los cambios manuales de A.5. `h4` `Qué más trae el archivo`. Sin nada que decir, el bloque no se monta.

**Marca de impuesto** (`taxFlag`, D-10):

| Caso | Texto |
|---|---|
| Cambia a sí | `Al confirmar, la marca de impuesto o semaforización pasa de No cobra a Sí cobra.` (`warning`) |
| Cambia a no | `Al confirmar, la marca de impuesto o semaforización pasa de Sí cobra a No cobra.` (`warning`) |
| Trae valor y no cambia | `La marca de impuesto o semaforización del archivo coincide con la actual.` |
| `POR_CONFIRMAR` o `null` | Nada aquí; en el primer caso habla el aviso `IMPUESTO_POR_CONFIRMAR` |

**Cobros** (`additionalChargeCount`):

| Valor | Texto |
|---|---|
| Mayor que 0 | `El archivo trae {n} cobros adicionales. Al confirmar reemplazan los vigentes. No se incluyen en el TOTAL.` |
| `null` | `El archivo no trae cobros adicionales. Los vigentes se conservan.` |
| `0` | Habla el aviso `COBROS_SIN_HOJA` |

**Avisos** (`warnings`), en lista dentro de un solo `InlineAlert tone="info"`:

| Código | Texto |
|---|---|
| `CONCEPTO_VACIO` | `{n} conceptos vacíos se cargarán como NO APLICA.` |
| `OTROS_SERVICIOS_OMITIDOS` | `{n} filas de la hoja Otros servicios no se cargan: FLIT no las cotiza.` |
| `RETENCION_OMITIDA` | `La retención en la fuente del archivo no se carga: la calcula la cotización.` |
| `COBROS_SIN_HOJA` | `La hoja Cobros adicionales no trae datos. Los cobros vigentes se conservan.` |
| `COBRO_SIN_VALOR` | `{n} cobros no traen importe. Se mostrarán con «Valor por confirmar».` |
| `IMPUESTO_POR_CONFIRMAR` | `El archivo dice que el impuesto está por confirmar. La marca actual no cambia.` |
| Otro | No se pinta; ningún código técnico llega a la pantalla |

En el modal de confirmar se repite el cambio de la marca de impuesto, si lo hay. Tras confirmar se recargan filas, marca, cobros e historial.

**Errores del archivo:** al llegar #15316, `cobro_duplicado` y `hoja_organismo_incompleta` ya tienen texto en #15295 §6.4, y la tabla de celdas ya admite las hojas `Organismo` y `Cobros adicionales`.

## B.7 Componentes

**Reutilizados:** los de #15295 y #15296, más `SearchableSelect`, `SelectorSegmentado` (`packages/ui/src/`), `sanitizeDecimalInput` (`frontend/lib/format/currency.ts`) y `listVehicleTariffClasses` (`frontend/lib/api/admin-plataforma-clases-tarifario.ts`).
**Nuevos, en `frontend/components/admin/transit-offices/tarifario/`:** `CobrosAdicionalesSection`, `CobroAdicionalFormModal`, `RetirarCobroModal`, `AvisosPreviewTarifario`.
**Ampliados:** `OtTarifarioSection`, `VistaPreviaTarifario`, `ConfirmarCargaTarifarioModal`, `admin-ot-tarifario.ts`.

## B.8 Responsive y accesibilidad

- Tabla a tarjetas por debajo de 1024 px, con el rótulo de cada columna (#15296 §10). `VALOR` nunca se corta: el texto baja de línea.
- Formulario en una columna por debajo de 640 px. `¿Aplica?` cabe en 375 px o se apila.
- Al mostrar u ocultar el valor, el foco no se mueve. El campo que aparece va justo después de `Tipo de valor`.
- El aviso «no están incluidos en el TOTAL» es texto permanente, no un tooltip.
- `¿APLICA?` y `Valor por confirmar` se entienden sin color.
- Contraste 4.5:1, foco visible, solo tokens, ningún texto por debajo de 12 px.

## B.9 Criterios verificables

- **A-1.** El bloque muestra siempre `Estos cobros no están incluidos en el TOTAL…`, también vacío.
- **A-2.** No hay ningún total o subtotal de cobros en pantalla.
- **A-3.** Crear, editar o retirar un cobro no cambia el TOTAL, la suma ni el CONTROL de ninguna fila.
- **A-4.** Un cobro `Sí` sin importe se guarda y se lee `Valor por confirmar`, nunca `$ 0` ni una celda vacía.
- **A-5.** `POR_ANIO` con 38 800 se lee `$ 38.800 por año`; una tasa de `0.01` se lee `1 % del avalúo`.
- **A-6.** Escribir `1` en el porcentaje envía `0.01`; `0,5` envía `0.005`.
- **A-7.** Cambiar de `Fijo` a `Porcentaje del avalúo` no envía el importe anterior.
- **A-8.** Con `No aplica` no se muestra ni se envía valor.
- **A-9.** Registrar la retención en la fuente se rechaza con su texto.
- **A-10.** Un cobro repetido da su texto y conserva lo escrito.
- **A-11.** Un 409 de concurrencia no pisa el cambio ajeno.
- **A-12.** Un archivo con marca de impuesto distinta lo dice antes de confirmar; al confirmar cambia el interruptor.
- **A-13.** Un Excel de una hoja no borra los cobros vigentes ni la marca (D-14), y la vista previa dice que los cobros se conservan.
- **A-14.** Cada aviso de `warnings` muestra su texto; uno desconocido no se pinta ni rompe la pantalla.
- **A-15.** Si fallan los cobros, la tabla de filas y la carga siguen usables.
- **A-16.** Un gestor recibe 403 en las cuatro rutas.
- **A-17.** Los cuatro estados del bloque, uso solo con teclado, sin infracciones serias o críticas de axe y sin desborde a 375, 768 y 1440 px.

**E2E sugeridos:** Excel de varias hojas de Sabaneta, con derechos municipales por clase y facturación sin importe (A-4, A-12, A-14); Excel de Barbosa, con semaforización por año (A-5); después, el Excel de una hoja del mismo organismo (A-13); crear, editar y retirar un cobro comprobando que los TOTAL no cambian (A-3); gestor por API (A-16).

---

# Ajustes tras contrastar con los AC de Azure DevOps (2026-12-29)

Prevalecen sobre lo anterior.

1. **Aviso de cobros (#15318 AC1 y AC4).** `Estos cobros no están incluidos en el TOTAL…` se muestra solo si hay al menos un cobro con `isNotice`. Sin ninguno no aparece, y se puede registrar el primero. Sustituye «siempre visible» de B.3 y el criterio A-1 de B.9.
2. **Cambios sobre registros manuales (#15318 AC3).** El bloque de A.5 se construye en #15318, para filas y cobros (`kind`), porque la API lo entrega con #15316. #15319 conserva el bloqueo por vista previa desactualizada (A.6) y sus pruebas con filas.
3. **Cobros del archivo (#15318 AC3).** Además del recuento, la vista previa lista los cobros que se guardarán (`additionalCharges`), en `TarjetaPlegable` cerrada `Cobros que trae el archivo`, con las columnas de B.3 menos `Origen` y `Acciones` y las mismas reglas de VALOR.
4. **Formato reconocido (#15318 AC3).** Con `sourceFormat`, el panel muestra `Formato: Excel de una hoja` o `Formato: Excel de varias hojas`.
5. **Retomar.** `GET /imports/{importId}` se usa desde #15318. Si falla, se muestra el error con `Reintentar` y no se ofrece confirmar.

## Tras el code review y la auditoría de #15318 (2026-12-29)

6. **Porcentaje del avalúo.** Se admite coma o punto, hasta 4 decimales, de 0 a 100. Un entero de 1 o más seguido de punto y exactamente 3 dígitos (`1.000`, `58.600`, `1.125`) parece un importe con separador de miles: se rechaza con `No se reconoce el porcentaje. Escribe un número de 0 a 100, por ejemplo 1,5.` `1,125` y `0.500` son válidos. No se usa `sanitizeDecimalInput`: nada se filtra, recorta ni redondea en silencio.
7. **Tasa en los cambios manuales (A.5).** En cobros, `Valor actual` y `Valor del archivo` leen `currentRate` y `newRate` cuando llegan: `1 % del avalúo`. Si no hay tasa, el importe; sin ninguno, `—`. Una tasa de 0 es `0 % del avalúo`.
8. **Fecha en Origen.** `Último cambio: {fecha}` sustituye a `Editada el {fecha}`, solo con origen `manual` o `import_edited`. Vale también para las filas de #15319 (A.2).
9. **Recuentos sin ceros (A.5).** La parte que está en 0 no se dice.

   | Caso | Aviso de la vista previa | Modal de confirmar |
   |---|---|---|
   | Solo cambios | `Este archivo cambia {n} registros creados o editados a mano. Si confirmas, manda el archivo.` | `Incluye {n} cambios de registros hechos a mano.` |
   | Solo retiros | `Este archivo retira {n} registros creados o editados a mano. Si confirmas, manda el archivo.` | `Incluye {n} retiros de registros hechos a mano.` |

   Con 1: `1 registro creado o editado a mano`, `1 cambio`, `1 retiro`. Con las dos partes mayores que 0, los textos de A.5.
10. **Marca de impuesto en el Excel de una hoja (AC3).** Con `taxFlag.fileValue` en `null`: `El archivo no trae la marca de impuesto o semaforización. La actual se conserva.` Sustituye «Nada aquí» de B.6 para ese caso.
11. **403.** En cualquier lectura de la pestaña, también al retomar una carga, la pestaña entera pasa a `No tienes permiso para administrar el tarifario de este organismo.` Al guardar o retirar un cobro, el texto sale en el modal y se conserva lo escrito; la pestaña pasa a acceso denegado al cerrarlo.
12. **Vista previa abierta.** Crear, editar o retirar un cobro la bloquea al momento con el texto de `lote_obsoleto`, sin esperar `isStale`.
13. **Conflicto al crear un cobro.** `conflicto_concurrencia` se lee `El tarifario cambió mientras guardabas. Inténtalo de nuevo.` y se puede reintentar.
14. **Retomar una carga que ya no existe.** Con `importacion_no_encontrada` no se ofrece `Reintentar`. Matiza el punto 5.
15. **Retirar un cobro que no es aviso.** `El cobro «{concepto}» se quitará de la lista. El TOTAL del tarifario no cambia.`
16. **Clases en el formulario.** Mientras cargan: `Cargando clases…`. Su error se desplaza a la vista, sin mover el foco al selector.

## Tras el code review y la auditoría de #15319 (2026-12-29)

17. **Sin modo de compatibilidad.** #15319 se despliega con #15317 o después. El lápiz abre siempre `Editar fila`; `Nueva fila` y `Retirar` se ofrecen siempre. El modal `Editar TOTAL` de #15296 se retira y el TOTAL se corrige en `Editar fila`. Un 404 o un 500 en las opciones es un error con `Reintentar`.
18. **TRÁMITE al cambiar el código.** Si TRÁMITE es igual al nombre del catálogo del código anterior, pasa al nombre del código nuevo. Si se escribió otro texto, se conserva; vacío sigue vacío. Con un código anterior inactivo no se conoce su nombre de catálogo y el texto se conserva.
19. **Leer de nuevo tras un cambio ajeno.** Después de `conflicto_concurrencia`, `fila_no_encontrada`, `grano_duplicado` o `tipo_flit_duplicado`, cerrar el modal por cualquier vía (`Cancelar`, la X, Escape, `Descartar cambios`, `Cerrar y recargar`) vuelve a leer las filas, y el foco va al `h2` de la tabla. También si después se consigue guardar. En los dos primeros, además, la vista previa abierta se bloquea y el historial se vuelve a leer. En los cobros, igual con `conflicto_concurrencia`, `cobro_no_encontrado` y `cobro_duplicado` (este último sin bloquear la vista previa).
20. **Tipo no reconocido.** Bajo TIPO EN FLIT, sin variante: `FLIT no reconoce este tipo. La fila no se usa al cotizar.` En la lista, el valor guardado lleva `· No reconocido`; un código o una clase que ya no se ofrecen, `· Inactivo`.
21. **Textos añadidos.**

   | Dónde | Texto |
   |---|---|
   | Guardar sin cambios, aviso `info` | `No hay cambios por guardar.` |
   | Lista vacía mientras cargan las opciones | `Cargando opciones…` |
   | Lista vacía si las opciones fallan | `No se pudieron cargar las opciones.` |
   | Conflicto al crear una fila | `El tarifario cambió mientras guardabas. Inténtalo de nuevo.` |
   | Campo demasiado largo | `Usa hasta {n} caracteres.` |

22. **Foco.** Al abrir va a `Los campos con * son obligatorios.`, con contorno visible, porque el primer campo es un selector y abriría su lista. Un campo con error se desplaza hasta ver también su mensaje. `Seguir editando` solo desplaza el formulario si el foco estaba en un campo.
23. **Fila nueva.** Se muestra al final de la tabla hasta la siguiente lectura, que trae el orden del servidor.
