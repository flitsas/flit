# Spec UI — HU #15295 · Cotización compañía – Cargar plantilla del tarifario del organismo

**Fecha:** 2026-12-29 (reescrita; sustituye la versión anterior)
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15295 `[FRONTEND]` · Feature #15281 · Épica #15203
**Ruta:** `/admin/transit-offices/[id]/tarifario`

**Fuente de diseño usada:** heredada. `docs/suite/design-system.md` no existe. Rigen `flit-design-guardian`, los tokens de `@flit/ui` y los patrones del hub del organismo y de `frontend/components/admin/plataforma/clases-tarifario/`.
**Mandan sobre esta spec:** `.claude/state/epica-15203/decisiones.md` y, después, `contrato-api.md` de la misma carpeta.

**Las tres specs de la pestaña, en orden de construcción**

| Spec | HU | Qué añade |
|---|---|---|
| Esta | #15295 | Pestaña, acceso, año, carga, preview, historial y tabla base |
| `spec-ui-hu-15296.md` | #15296 | Filtros, marca de impuesto y modal de TOTAL sobre la misma tabla |
| `spec-ui-tarifario-edicion-y-cobros.md` | #15318 y #15319 | Datos del archivo, cobros adicionales y filas manuales |

---

## 1. Alcance

El Super Admin, dentro de un organismo y con un año elegido: crea el año si falta, descarga la plantilla, sube el Excel, revisa el preview, confirma, ve las filas cargadas y consulta el historial.

**Fuera de esta HU:** filtros por columna, marca de impuesto y edición de TOTAL (#15296); crear, editar o retirar filas (#15319); cobros adicionales y avisos del archivo (#15318). No se dejan botones ni textos que anuncien esas funciones.

**Aclaración del AC:** la plantilla tiene 21 columnas y `CONTROL` es la número 19. La tabla muestra esas 21, sin duplicar `CONTROL`.

---

## 2. Qué existe hoy y qué llega después

Comprobado en el código de la rama (`OtTariffImportResults.cs`, `OtTariffRowResults.cs`, `CompanyTariffYearResults.cs`, `OtTariffXlsxParser.cs`) el 2026-12-29.

### 2.1 Rutas

Base de tarifario: `/api/v1/admin/transit-offices/{id}/tariffs/{year}`.

| Ruta | Estado | Uso |
|---|---|---|
| `GET /api/v1/admin/plataforma/company-tariff-years` | Hoy | Años y `currentYear` |
| `POST /api/v1/admin/plataforma/company-tariff-years` | Hoy | Alta de año: `{ "year": 2026 }` |
| `GET /api/v1/admin/plataforma/ot-tariff-template` | Hoy | Plantilla de una hoja |
| `GET` base | Hoy | Filas vigentes, tope de 2 000 |
| `POST /imports/preview` | Hoy | Multipart, campo `file` |
| `POST /imports/{importId}/confirm` | Hoy | Sin cuerpo |
| `GET /imports` | Hoy | Historial, tope de 100 lotes |
| `GET /imports/{importId}` | Llega con #15317 | Detalle al retomar |

### 2.2 Campos del lote

| Campo | Estado | En pantalla |
|---|---|---|
| `id`, `sourceFilename`, `sourceTitle`, `status`, `createdAt`, `confirmedAt` | Hoy | Panel e historial |
| `rowCount`, `insertedCount`, `updatedCount`, `retiredCount` | Hoy | Cifras |
| `sinTipoActivoCount`, `varianteCount` | Hoy | Cifras |
| `controlNoOkCount` | Se añade antes de esta HU | Cifra. Prerrequisito del AC1 |
| `controlCounts` | Llega después | Desglose de CONTROL |
| `tipoNoReconocidoCount`, `unrecognizedTypes` | Llega con #15316 | Cifra y lista |
| `isStale` | Llega con #15317 | Bloquea confirmar |

### 2.3 Regla para los campos que aún no llegan

- En los tipos de TypeScript van como opcionales (`?`).
- Ausente (`undefined`): el elemento **no se pinta**. Ni `0`, ni «—», ni un texto de hueco.
- Presente con valor `0`: se pinta `0`.
- Nunca se calculan leyendo el Excel en el navegador.

### 2.4 Tres comportamientos de hoy que la pantalla debe cubrir

1. **`apiFetch` pierde el código de los 422.** Convierte `{ "error": "..." }` en `ApiValidationError([])`, sin código ni `details` (`frontend/lib/api/client.ts`). El cliente del tarifario usa su propia función de petición y lanza `ApiError(status, mensaje, cuerpo)`, como `solicitudMarca` en `frontend/lib/api/admin-ot-portal-marca.ts`. No se modifica `apiFetch`.
2. **El Excel de varias hojas se rechaza hoy** con `archivo_invalido`, porque su celda A1 no trae código ni año. Se acepta cuando llegue #15316. Los textos de esta spec valen para ambos momentos y no prometen un formato concreto.
3. **Un archivo sin filas puede responder 200 con `rowCount: 0`** mientras no exista el error `archivo_sin_filas`. Confirmarlo retiraría todo el tarifario. La pantalla no ofrece confirmar si `rowCount` es `0`.

---

## 3. Composición

| Opción | Tradeoff |
|---|---|
| A · Carga siempre abierta arriba | Simple, pero con el año ya cargado empuja la tabla, que es lo que más se consulta |
| **B · Carga en una tarjeta plegable (elegida)** | Abierta si el año no tiene filas o hay un preview en curso; plegada si ya hay tarifario |
| C · Carga en un modal | El preview con cifras, errores por celda y avisos no cabe con comodidad |

```
OtHubLayout  surface="plano"  activeTab="tarifario"
└─ OtTarifarioSection
   ├─ InlineAlert info: alcance
   ├─ Año tarifario (select) + Nuevo año
   ├─ [#15296: Impuesto o semaforización]
   ├─ TarjetaPlegable «Cargar tarifario desde Excel»
   │    ├─ PasosHorizontal
   │    ├─ Descargar plantilla
   │    ├─ ZonaArrastre + Previsualizar carga
   │    ├─ Errores del archivo
   │    └─ Vista previa
   ├─ h2 Filas del tarifario → tabla base
   ├─ [#15318: Cobros adicionales]
   └─ h2 Historial de cargas
```

`h1` es el título del hub. No se envuelve ninguna tabla en otra tarjeta: `DataTable` ya trae la suya.

**Carga:** cada bloque usa `UiStateBoundary status="loading"`, dentro de su sitio. No se pasa `status="loading"` a `DataTable` ni se usa `CarLoaderModal`: los dos cubren la pantalla entera y aquí hay tres bloques que cargan por separado.

---

## 4. Pestaña y acceso

| Pieza | Valor |
|---|---|
| `OtHubTabId` y `segment` | `tarifario` |
| Etiqueta | `Tarifario`, al final, después de Configuración |
| Título del hub | `Administración OT — Tarifario` |
| Ruta protegida | Añadir `tarifario` al patrón de `admin-transit-offices-config` (`rules`, `requirements`, `configuracion`), que es solo Super Admin |
| Defensa en la página | Si `usePermissions().isSuperAdmin` es falso, `NoAccess` antes de llamar a cualquier API |
| Dock y Plataforma | No se añade ninguna entrada |
| Permiso nuevo | Ninguno |

Texto sin acceso, único para toda la pestaña: `No tienes permiso para administrar el tarifario de este organismo.`

Quien no es Super Admin no ve la pestaña, no monta la pantalla por URL y recibe 403 de las APIs. No hay modo de solo lectura.

---

## 5. Año tarifario

- `<select>` nativo con `<label>` visible `Año tarifario`; opciones de mayor a menor.
- Por defecto: el de `?year=` si existe en la lista; si no, `currentYear` si está; si no, el más reciente. El año elegido se guarda en `?year=`.
- Al cambiar de año se descartan el archivo elegido, el preview en pantalla y la página de las tablas. Las respuestas del año anterior se cancelan con `AbortController`.
- Mientras se previsualiza o se confirma, el selector queda deshabilitado.

**Alta.** Botón `Nuevo año` (`CreateButton`) que abre un `Modal` tamaño `sm`:

| Pieza | Texto |
|---|---|
| Título | `Nuevo año tarifario` |
| Campo | `Año` — numérico, 4 dígitos; propone el año siguiente al más reciente o, sin años, `currentYear` |
| Ayuda | `El año se crea vacío y queda disponible para todos los organismos. No copia tarifas de otro año.` |
| Botones | `Cancelar` · `Crear año` |
| Éxito | Aviso `Año {año} creado.` y ese año queda elegido |
| `anio_obligatorio` | `Escribe el año.` |
| `anio_invalido` | `El año debe estar entre 2020 y 2100.` |
| `anio_duplicado` | `Ese año ya existe. Elígelo en la lista.` |
| Otro error | `No se pudo crear el año. Inténtalo de nuevo.` |

| Estado | Qué se ve |
|---|---|
| Cargando | Cargador en el bloque; el resto no se monta |
| Vacío | `Aún no hay años tarifarios. Crea el primero para cargar el tarifario.` + `Nuevo año` |
| Error | `No se pudieron cargar los años tarifarios.` + `Reintentar` |
| Lleno | Selector y `Nuevo año` |

---

## 6. Carga del Excel

### 6.1 Pasos

`PasosHorizontal`, `ariaLabel="Pasos para cargar el tarifario"`: `Descargar plantilla` · `Subir Excel` · `Revisar vista previa` · `Confirmar`. Son informativos, sin `onClick`. El primero no es obligatorio: queda «hecho» en cuanto hay archivo elegido.

### 6.2 Descargar

`Button` secundario `Descargar plantilla`, con `downloadFile` (`frontend/lib/api/download.ts`) y nombre de respaldo `plantilla-tarifas-ot.xlsx`.
Texto junto al botón: `Plantilla de 21 columnas. En el título escribe el organismo, el año y el código: Tarifas {OT} {año} (código {código}).`
Error: `No se pudo descargar la plantilla. Inténtalo de nuevo.`

### 6.3 Subir

- `ZonaArrastre`: `etiqueta="Archivo Excel del tarifario"`, `aceptar={[".xlsx"]}`, `maxBytes={5 * 1024 * 1024}` (**5 MiB**, el tope real del servidor).
- Ayuda: `Archivo .xlsx de hasta 5 MB. El código del organismo y el año del archivo deben coincidir con esta pantalla.`
- Con archivo elegido aparece `Previsualizar carga` (`Button` primario). Soltar el archivo no lo envía.
- Mientras viaja: botón con `cargando` y texto `Leyendo el archivo…`.
- Elegir otro archivo o quitarlo borra el preview y los errores anteriores.
- Tras cada previsualización, con éxito o rechazada, se recarga el historial: el servidor también guarda los rechazos.

### 6.4 Errores del archivo

`InlineAlert tone="error"` dentro de la tarjeta, con el foco en él. El archivo queda elegido. El texto se escoge por **código**, no por estado HTTP.

| Código | Estado | Texto |
|---|---|---|
| `archivo_requerido` | Hoy | `Elige un archivo Excel para previsualizar.` |
| `archivo_invalido` | Hoy | `No se pudo leer el archivo como tarifario. Revisa que tenga la hoja Tarifas con los 21 encabezados de la plantilla, y el código y el año del organismo.` |
| `codigo_ot_no_coincide` | Hoy | `El código del organismo que trae el archivo no es el de este organismo.` |
| `anio_no_coincide` | Hoy | `El año del archivo no coincide con el año seleccionado.` |
| `codigo_tramite_desconocido` | Hoy | `El archivo trae un código de trámite que FLIT no reconoce.` |
| `clase_desconocida` | Hoy | `El archivo trae una clase que no está en el catálogo. Revisa Plataforma, Clases de tarifario.` |
| `grano_duplicado` | Hoy | `El archivo repite la misma combinación de trámite, variante y clase.` |
| `conflicto_concurrencia` | Hoy | `Otra persona cambió este tarifario al mismo tiempo. Vuelve a previsualizar el archivo.` |
| `anio_invalido` | Hoy | `El año tarifario no es válido.` |
| `anio_no_encontrado` | Hoy | `Ese año tarifario ya no existe. Elige otro.` |
| `organismo_no_encontrado` | Hoy | `No se encontró el organismo.` |
| `archivo_sin_filas` | Llega después | `El archivo no trae filas de tarifas.` |
| `celda_invalida` | Llega después | `Hay celdas que no se pueden leer. Corrígelas y vuelve a subir el archivo.` |
| `tipo_flit_duplicado` | Llega después | `Dos filas base usan el mismo tipo de trámite y la misma clase.` |
| `limite_filas` | Llega después | `El archivo supera las 2.000 filas.` |
| `hoja_organismo_incompleta` | Llega con #15316 | `Completa el código del organismo y el año en la hoja Organismo.` |
| `cobro_duplicado` | Llega con #15316 | `Un cobro adicional está repetido.` |
| 403 | Hoy | `No tienes permiso para administrar el tarifario de este organismo.` |
| Red, 500 o código desconocido | Hoy | `No se pudo completar la carga. Inténtalo de nuevo.` |

**Detalle por celda.** Si el error trae `details` con elementos, debajo del aviso va una `DataTable` (`ariaLabel="Celdas con error"`, `tarjeta={false}`) con `Hoja`, `Fila`, `Columna` y `Motivo`. Sin `details`, no hay tabla.

- `Columna`: letra y encabezado, por ejemplo `G · DERECHOS DEL ORGANISMO`. El encabezado solo se añade en la hoja Tarifas; en otra, solo la letra.
- Un campo del detalle que llegue vacío se pinta `—`.
- Con 50 elementos, que es el tope del servidor: `Se muestran los primeros 50 errores. Puede haber más.`

| `reason` | Motivo |
|---|---|
| `no_numerico` | `No es un número.` |
| `con_centavos` | `Tiene centavos. Escribe pesos enteros.` |
| `negativo` | `Es un valor negativo.` |
| `fuera_de_rango` | `El valor es demasiado grande.` |
| `error_excel` | `La celda tiene un error de Excel.` |
| `formula_sin_valor` | `La fórmula no tiene resultado. Abre el archivo en Excel, guárdalo y súbelo otra vez.` |
| `obligatorio` | `Falta un dato obligatorio.` |
| `fuera_de_lista` | `El valor no está en la lista permitida.` |
| `duplicado` | `Está repetido.` |
| `desconocido` | `FLIT no reconoce este valor.` |
| Otro | `Revisa esta celda.` |

### 6.5 Vista previa

`h3` `Vista previa`. Debajo, `ListaDefinicion`: `Archivo` (`sourceFilename`), `Título` (`sourceTitle`), `Leído el` (fecha y hora de Colombia).

Cifras con `TarjetaMetrica` en `METRICAS_GRID_CLS`, en este orden:

| Etiqueta | Campo | Pie |
|---|---|---|
| `Filas` | `rowCount` | — |
| `Altas` | `insertedCount` | — |
| `Actualizaciones` | `updatedCount` | `Ya existen y se reemplazan` |
| `Retiros` | `retiredCount` | `No vienen en el archivo`; `pendiente` si es mayor que 0 |
| `CONTROL distinto de OK` | `controlNoOkCount` | `Incluye SIN DESGLOSE, que es válido` |
| `SIN TIPO ACTIVO` | `sinTipoActivoCount` | `Se cargan y no se cotizan` |
| `VARIANTE` | `varianteCount` | `Se cargan y no se cotizan` |
| `Tipo no reconocido` | `tipoNoReconocidoCount` | `Se cargan y no se cotizan`; `pendiente` si es mayor que 0 |

`CONTROL distinto de OK` no se pinta en naranja: en Funza, Guarne y Sabaneta casi todas las filas son `SIN DESGLOSE` y están bien.

**Si llega `controlCounts`**, bajo las cifras: `CONTROL: {ok} OK · {sinDesglose} SIN DESGLOSE · {totalEnCero} TOTAL EN CERO · {faltaTotal} FALTA TOTAL · {revisar} REVISAR`.

**Si llega `unrecognizedTypes` con elementos**, `InlineAlert tone="warning"`: `FLIT no reconoce estos valores de TIPO EN FLIT. Las filas se cargan, pero no se cotizan:` y una lista `{valor} · {n} filas`. Si además llega `unrecognizedTypesTruncated` en `true`, después de la lista y dentro del mismo aviso: `Se muestran los primeros 50 valores. Puede haber más.`

Acciones: `Descartar vista previa` (`ghost`; solo limpia la pantalla, el lote sigue en el historial) y `Confirmar carga` (primario).

Sin `Confirmar carga`:

| Caso | Aviso |
|---|---|
| `rowCount` es `0` | `El archivo no trae filas de tarifas. No se puede confirmar.` |
| Vista previa desactualizada (§8) | `El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo.` |

### 6.6 Confirmar

`ConfirmarCargaTarifarioModal`, siempre, tamaño `md`:

| Pieza | Texto |
|---|---|
| Título | `Confirmar carga del tarifario` |
| Cuerpo | `Se publicarán {n} filas como tarifario {año} de este organismo: {altas} altas, {actualizaciones} actualizaciones y {retiros} retiros.` |
| Aviso `warning`, si hay actualizaciones o retiros | `El archivo reemplaza todo el tarifario vigente de {año}, también los valores corregidos a mano.` |
| Botones | `Cancelar` · `Confirmar carga` |

- Enviando: `busy`, botón con `cargando`.
- Éxito: cierra, aviso `Tarifario cargado.`, limpia archivo y preview, pliega la tarjeta, recarga filas e historial y lleva el foco al `h2` `Filas del tarifario`.
- `lote_obsoleto` (llega con #15317) y `conflicto_concurrencia`: el error queda **dentro** del modal, sin `Confirmar carga`; al cerrar, la vista previa queda bloqueada con el mismo aviso. Texto de `lote_obsoleto`: `El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo.`
- `importacion_no_pendiente`: `Esta vista previa ya no se puede confirmar.`
- `importacion_no_encontrada`: `No se encontró esa carga.`
- Red o 500: `No se pudo confirmar la carga. Inténtalo de nuevo.` Se puede reintentar: reconfirmar un lote confirmado no duplica nada.

### 6.7 Los cuatro estados de la carga

| Estado | Qué se ve |
|---|---|
| Vacío | Descarga y zona de arrastre, sin panel de vista previa |
| Cargando | `Leyendo el archivo…`; selector de año y zona deshabilitados |
| Error | Aviso y, si hay, tabla de celdas |
| Lleno | Vista previa con cifras y `Confirmar carga` |

---

## 7. Filas del tarifario: tabla base

`h2` `Filas del tarifario`. Una sola llamada al GET base alimenta esta tabla y, en #15296, la marca de impuesto.

Ayuda: `Tarifario vigente de {año}. Se cotiza con el TOTAL de la fila base. Desplaza la tabla en horizontal para ver todas las columnas.` La última frase solo aparece desde 1024 px; por debajo son tarjetas.

Recuento: `{n} filas vigentes · {a} SIN TIPO ACTIVO · {b} con variante · {c} sin TOTAL (cero o vacío)`.

### 7.1 Columnas

Se definen una sola vez en `columnas-tarifario.tsx`: identificador, letra, encabezado, texto plano, celda y alineación. De ahí salen la tabla, los filtros de #15296, las etiquetas del modal y el detalle por celda. Los encabezados son los de la plantilla, sin el asterisco.

| Letra | Encabezado | Campo |
|---|---|---|
| A | `CÓDIGO TRÁMITE` | `templateProcedureCode` |
| B | `TRÁMITE` | `procedureName` |
| C | `VARIANTE` | `variant` |
| D | `CLASE` | `vehicleClassCode` |
| E | `NOMBRE EN EL DOCUMENTO` | `documentName` |
| F | `TIPO EN FLIT` | `flitTypeRaw` |
| G | `DERECHOS DEL ORGANISMO` | `organismRightsCop` |
| H | `DERECHOS MINISTERIO` | `ministryRightsCop` |
| I | `DERECHOS RUNT` | `runtRightsCop` |
| J | `CUPL (MINISTERIO + RUNT EN UN COBRO)` | `cuplCop` |
| K | `LICENCIA, TARJETA O LÁMINA` | `licenseOrPlateCop` |
| L | `ESPECIE VENAL PLACA` | `plateSpeciesCop` |
| M | `EXPEDICIÓN DE PLACA` | `plateIssueCop` |
| N | `PERMISO PROVISIONAL SIN PLACA` | `provisionalPermitCop` |
| O | `AUTOADHESIVOS (TAXI)` | `taxiStickersCop` |
| P | `TARJETA DE OPERACIÓN` | `operationCardCop` |
| Q | `TOTAL` | `totalCop` |
| R | `SUMA DE CONCEPTOS` | `conceptsSumCop` |
| S | `CONTROL` | `controlStatus` |
| T | `PÁGINA` | `sourcePage` |
| U | `OBSERVACIÓN` | `observation` |

G a R van alineadas a la derecha.

### 7.2 Celdas

| Dato | Celda |
|---|---|
| Texto vacío (B, E, T, U) | `—` |
| `variant` vacía | `Fila base` |
| Variante, incluidos los bloques del PDF | El texto tal cual y `No se cotiza` (`StatusBadge` `info`) |
| `SIN TIPO ACTIVO` | `StatusBadge` `warning` con ese texto |
| `VARIANTE` en TIPO EN FLIT | `VARIANTE`, sin repetir `No se cotiza` |
| Tipo no reconocido | El texto y `No reconocido` (`warning`) |
| Tipo activo | El código, sin distintivo |
| Concepto con valor | `formatCOP` |
| Concepto `null` | `NO APLICA` (significado cerrado en el contrato §2.2) |
| TOTAL `0` · `null` | `$ 0` · `—` |
| SUMA `null`, solo en filas anteriores | `—` |

Tipo no reconocido: `flitTypeRecognized === false` si el campo llega (#15317). Mientras tanto: `procedureTypeId` es `null` y el texto no es `SIN TIPO ACTIVO` ni `VARIANTE`.

| CONTROL | Tono |
|---|---|
| `OK` | `success` |
| `SIN DESGLOSE` | `info` |
| `TOTAL EN CERO` | `warning` |
| `REVISAR` (llega después) | `warning` |
| `FALTA TOTAL` | `danger` |
| Valor desconocido | `neutral`, con su texto |

### 7.3 Comportamiento y estados

- `DataTable` con `minWidth={3000}`, `ariaLabel="Filas del tarifario {año}"` y paginación en cliente con la clave `ot.tarifario.filas`. Se conserva el orden del servidor.
- En esta HU no hay filtros ni columna Acciones.

| Estado | Qué se ve |
|---|---|
| Cargando | Cargador en el bloque |
| Vacío | `Este año aún no tiene tarifario. Descarga la plantilla y sube el Excel para ver las filas.` + `Subir Excel`, que abre la tarjeta de carga y enfoca `Elegir archivo` |
| Error | `No se pudieron cargar las filas del tarifario.` + `Reintentar`. La tarjeta de carga sigue usable |
| Lleno | Recuento, tabla y paginación |

---

## 8. Historial de cargas

`h2` `Historial de cargas`. Ayuda: `Se muestran las últimas 100 cargas de este año.` `DataTable`, `minWidth={1200}`, `ariaLabel="Historial de cargas {año}"`, clave de paginación `ot.tarifario.lotes`.

| Columna | Contenido |
|---|---|
| `Fecha` | `createdAt`, hora de Colombia |
| `Archivo` | `sourceFilename` y debajo `sourceTitle` |
| `Estado` | `Sin confirmar` (`info`) · `Confirmada` (`success`) · `Rechazada` (`danger`) · `Desactualizada` (`neutral`) |
| `Filas` · `Altas` · `Actualizaciones` · `Retiros` | Conteos |
| `CONTROL distinto de OK` · `SIN TIPO ACTIVO` · `VARIANTE` | Conteos |
| `Acciones` | `Retomar`, solo en `Sin confirmar` |

En lotes `Rechazada` los conteos van como `—`: el servidor guarda ceros porque no se leyó ninguna fila.

**Retomar** (`RowActions`, icono `reintento`, nombre `Retomar carga de {archivo}, {fecha}`): abre la tarjeta de carga con la vista previa del lote y lleva el foco a `Vista previa`.

- Hoy se pinta con los datos de la propia fila del historial; no hace falta otra llamada.
- Con #15317 se pide `GET /imports/{importId}`. Durante la espera, cargador en el panel. Error: `No se pudo abrir esa carga. Inténtalo de nuevo.`

**Desactualizada:** si llega `isStale`, manda ese valor. Mientras no llegue: un lote `preview` lo está si existe otro lote del mismo año con `confirmedAt` posterior a su `createdAt`. No lleva `Retomar`. Esta comprobación no detecta un TOTAL editado a mano después del preview; por eso el modal lo advierte siempre.

| Estado | Qué se ve |
|---|---|
| Cargando | Cargador en el bloque |
| Vacío | `Aún no hay cargas para este año.` |
| Error | `No se pudo cargar el historial de cargas.` + `Reintentar` |
| Lleno | Tabla y paginación |

---

## 9. Textos comunes

| Pieza | Texto |
|---|---|
| Aviso de alcance | `El tarifario es de este organismo y de un año. Solo Super Admin lo administra.` |
| Tarjeta de carga | `Cargar tarifario desde Excel` |

Con cantidad 1 se usa el singular: `1 fila`, `1 alta`, `1 actualización`, `1 retiro`.

---

## 10. Componentes

**Reutilizados**

| Componente | Ruta |
|---|---|
| `OtHubLayout`, `OtTabBar`, `ot-nav.ts` | `frontend/components/admin/transit-offices/` |
| `NoAccess`: patrón local de la página | `frontend/app/admin/plataforma/clases-tarifario/page.tsx` |
| `ToastProvider`, `useToast` | `frontend/components/admin/Toast` |
| `UiStateBoundary` | `frontend/components/admin/UiStateBoundary` |
| `DataTable`, `RowActions`, `CreateButton`, `Modal`, `StatusBadge`, `InlineAlert`, `usePaginacion` | `frontend/components/atom/` |
| `ZonaArrastre`, `PasosHorizontal`, `TarjetaPlegable`, `TarjetaMetrica`, `ListaDefinicion`, `Button` | `packages/ui/src/` |
| `LABEL_CLS`, `INPUT_CLS`, `HINT_CLS`, `FIELD_ERROR_CLS`, `esAborto` | `frontend/components/admin/plataforma/clases-tarifario/clases-tarifario-ui.ts` |
| `formatCOP` | `frontend/lib/format/currency.ts` |
| `downloadFile` | `frontend/lib/api/download.ts` |

**Nuevos, todos de módulo.** En `frontend/components/admin/transit-offices/tarifario/`: `OtTarifarioSection`, `NuevoAnioModal`, `CargaTarifarioCard`, `VistaPreviaTarifario`, `DetalleErroresArchivo`, `ConfirmarCargaTarifarioModal`, `OtTarifarioFilas`, `OtTarifarioHistorial`, `columnas-tarifario.tsx`. Además `frontend/lib/api/admin-ot-tarifario.ts` y `frontend/app/admin/transit-offices/[id]/tarifario/page.tsx`.

**Modificados:** `ot-nav.ts`, `frontend/lib/nav/module-access.ts`, sus pruebas y `frontend/e2e-responsive/rutas.ts`.

No se toca `packages/ui` ni `packages/shell`. No se usan `LtPdfDropzone`, `BatchDropzone` ni `TarifasTab` o `formatPesos` de Persona Natural.

---

## 11. Responsive

- 1024 px o más: tablas con desplazamiento horizontal dentro de su región; la página no se desborda.
- Menos de 1024 px: `DataTable` pasa cada fila a tarjeta con el nombre de cada columna. Son 21 datos por tarjeta; es el patrón del kit.
- 375 px: año y `Nuevo año` se apilan; las cifras pasan a una o dos columnas; `PasosHorizontal` se desliza dentro de su caja; los botones del modal siguen visibles.
- Con zoom del 200 % no se pierde contenido ni acciones.

## 12. Accesibilidad (WCAG 2.1 AA)

- Orden de títulos: `h1` del hub, `h2` por bloque, `h3` `Vista previa`. `TarjetaPlegable` con `nivelTitulo={2}`.
- Todo campo con `<label>` real. Los errores de campo se asocian con `aria-describedby` y `aria-invalid`.
- Foco: al terminar la previsualización, en `Vista previa` o en el error; al confirmar, en `Filas del tarifario` (`tabIndex={-1}`); al cancelar un modal, en su disparador.
- Las regiones con desplazamiento horizontal tienen nombre, reciben foco y se mueven con las flechas.
- CONTROL, estado del lote y `No se cotiza` siempre llevan texto, no solo color.
- Contraste mínimo 4.5:1 en texto y 3:1 en bordes y foco. Ningún texto por debajo de 12 px. Solo tokens; sin HEX ni `slate-*`.
- Los cargadores respetan `prefers-reduced-motion`.

---

## 13. Criterios verificables

- **A-1.** Super Admin ve `Tarifario` como última pestaña y entra a `/admin/transit-offices/{id}/tarifario`.
- **A-2.** Quien no es Super Admin no ve la pestaña y por URL queda sin acceso; no sale ninguna petición de tarifario.
- **A-3.** El año sigue la prioridad `?year=`, `currentYear`, más reciente; al recargar se conserva.
- **A-4.** `Nuevo año` crea, elige el año y lo muestra vacío; un año repetido da su texto dentro del modal.
- **A-5.** `Descargar plantilla` entrega un `.xlsx`.
- **A-6.** Un archivo que no es `.xlsx` o pesa más de 5 MiB se rechaza sin llamar al servidor.
- **A-7.** Soltar un archivo no lo envía; `Previsualizar carga` sí.
- **A-8.** Cada código de §6.4 muestra su texto, también con estado 422; ningún código técnico llega a la pantalla.
- **A-9.** Un 422 con `details` pinta hoja, fila, columna y motivo; sin `details`, no hay tabla ni fallo.
- **A-10.** La vista previa muestra altas, actualizaciones, retiros, `CONTROL distinto de OK`, `SIN TIPO ACTIVO` y `VARIANTE` con los valores de la API.
- **A-11.** Con una respuesta que solo trae los campos de hoy más `controlNoOkCount`, no aparecen `undefined`, `NaN` ni las piezas que aún no llegan.
- **A-12.** Con `controlCounts`, `tipoNoReconocidoCount` y `unrecognizedTypes`, esas piezas se pintan sin cambiar el código.
- **A-13.** Con `rowCount: 0` no existe `Confirmar carga`.
- **A-14.** Nada se confirma sin pasar por el modal; con actualizaciones o retiros aparece el aviso de reemplazo.
- **A-15.** Tras confirmar se ven las filas cargadas con las 21 columnas en orden, incluida `CONTROL`.
- **A-16.** Un concepto `null` se lee `NO APLICA`; TOTAL `0` se lee `$ 0`; TOTAL `null` se lee `—`.
- **A-17.** `Retomar` abre la vista previa de un lote sin confirmar y permite confirmarlo; en uno desactualizado no aparece.
- **A-18.** Cada bloque cubre cargando, vacío, error y lleno; el fallo de uno no borra los demás.
- **A-19.** Cambiar de año descarta archivo y vista previa, y no se mezclan datos de dos años.
- **A-20.** El flujo completo se hace solo con teclado y sin infracciones serias o críticas de axe.
- **A-21.** Sin desborde horizontal de página a 375, 768 y 1440 px.

**E2E sugeridos** (los define el qa-agent)

1. Flujo completo con un archivo de `docs/cotizacion-tramite/tarifas-por-ot/` y el organismo de su código (A-1, A-7, A-10, A-14, A-15).
2. Código de otro organismo y año distinto (A-8), comprobando que las filas vigentes no cambian.
3. Año nuevo vacío y primera carga (A-4, A-18).
4. Previsualizar, salir, volver y retomar (A-17).
5. Usuario sin rol Super Admin por URL y por API: sin acceso y 403 (A-2).
6. Responsive y axe (A-20, A-21).
7. Cuando llegue #15316: el mismo organismo con el Excel de `plantillas/` da las mismas filas.

## 14. AC → criterios

| AC | Criterios |
|---|---|
| AC1 | A-5, A-7, A-10, A-14, A-15, A-18 |
| AC2 | A-2 |

**Condición para cerrar el AC1:** `controlNoOkCount` publicado en el preview.
