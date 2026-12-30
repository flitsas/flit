# Spec UI — HU #15296 · Cotización compañía – Ver filas, editar TOTAL y marcar impuesto

**Fecha:** 2026-12-29 (reescrita; sustituye la versión anterior)
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15296 `[FRONTEND]` · Feature #15281 · Épica #15203
**Ruta:** `/admin/transit-offices/[id]/tarifario`, la misma pestaña de #15295
**Se construye después de** `spec-ui-hu-15295.md`, que ya deja la pestaña, el acceso, el año y la tabla de 21 columnas.

**Fuente de diseño usada:** heredada, igual que en #15295.
**Mandan sobre esta spec:** `.claude/state/epica-15203/decisiones.md` y, después, `contrato-api.md`.

---

## 1. Alcance

Sobre la tabla que creó #15295:

1. Filtro en cada una de las 21 columnas.
2. Marca de impuesto o semaforización del organismo en ese año.
3. Modal para corregir el TOTAL, incluido pasar de `0` o vacío a un valor.
4. Comprobación de que Datos comerciales no permite escribir el valor del organismo.

**Fuera de esta HU:** editar otros campos, crear o retirar filas y la columna Origen (#15319); cobros adicionales (#15318). No se crea otra tabla, otra pestaña ni otra llamada al GET de filas.

---

## 2. Qué existe hoy y qué llega después

Comprobado en `OtTariffRowResults.cs`, `OtTariffRowHandlers.cs` y `CompanyTariffYearResults.cs` el 2026-12-29. Todo lo que esta HU necesita ya existe.

| Ruta o campo | Estado | Uso |
|---|---|---|
| `GET /api/v1/admin/transit-offices/{id}/tariffs/{year}` | Hoy | Filas y `chargesTaxOrSemaforizacion` |
| `PATCH .../rows/{rowId}` con `{ totalCop, rowVersion }` | Hoy | Corregir TOTAL; devuelve la fila completa |
| `PUT .../settings` con `{ chargesTaxOrSemaforizacion }` | Hoy | Guardar la marca |
| Los 27 campos de la fila, con `procedureTypeId` y `rowVersion` | Hoy | Tabla y modal |
| Valor `REVISAR` en `controlStatus` | Llega después | Distintivo `warning`, ya previsto en #15295 §7.2 |
| `isQuotable`, `flitTypeRecognized`, `origin`, `updatedAt` | Llega con #15317 | Opcionales en los tipos |

- El `PATCH` de hoy exige un TOTAL: no se puede dejar vacío. Vaciarlo llega con la edición completa.
- El `PATCH` de hoy puede devolver `OK` aunque la suma no cuadre; el servidor lo corregirá. La pantalla pinta lo que recibe y no recalcula CONTROL.
- `PATCH` y `PUT` usan la función de petición propia del tarifario (#15295 §2.4), para no perder los códigos 422.

**Una sola regla de «se puede cotizar».** Función `esCotizable(fila)` junto a las columnas: devuelve `isQuotable` si llega; si no, `variant === ""`, `procedureTypeId` no nulo y `totalCop > 0`. Ningún componente repite esa condición.

---

## 3. Dónde se inserta

```
OtTarifarioSection
├─ aviso de alcance · año                      (#15295)
├─ Impuesto o semaforización                   ← nuevo
├─ Cargar tarifario desde Excel                (#15295)
├─ Filas del tarifario                         (#15295)
│    └─ encabezados con filtro + Acciones      ← se amplía
└─ Historial de cargas                         (#15295)
```

---

## 4. Filtros por columna

Los encabezados de `columnas-tarifario.tsx` pasan a `EncabezadoFiltrable`, con `useTablaFiltros` y `filtrarFilas` en cliente: el servidor entrega todas las filas del año.

| Tipo | Columnas |
|---|---|
| Selección | `VARIANTE`, `CLASE`, `TIPO EN FLIT`, `CONTROL` |
| Texto | Las otras 17 |
| Sin filtro | `Acciones` |

- Las opciones de selección salen de las filas del año y usan el mismo texto que la celda, incluida `Fila base`.
- El filtro de texto usa el mismo texto plano que pinta la celda. En dinero se encuentra tanto `279.000` como `279000`, porque `filtrarFilas` ignora puntos y espacios; `NO APLICA` también se puede buscar.
- Aplicar o quitar un filtro lleva a la página 1. Cambiar de año los limpia todos.
- El recuento de #15295 sigue contando **todas** las filas. Con filtros se añade: `Se muestran {m} de {n}.`
- Sin coincidencias: `TablaFiltrosVacio` en `emptyContent`; la cabecera y los filtros siguen visibles.
- No se añade buscador general ni `TablaFiltrosBar`.

---

## 5. Marca de impuesto

`h2` `Impuesto o semaforización`. Bloque propio, visible también si el año no tiene filas. El dibujo es el de `ToggleRow` en Requisitos, con `Interruptor` de `packages/ui`.

| Pieza | Texto |
|---|---|
| Etiqueta | `Este organismo cobra impuesto o semaforización en {año}` |
| Descripción | `La cotización lo mostrará como aviso. No se suma al total.` |
| Estado | `Sí cobra` / `No cobra` |
| Éxito | Aviso `Marca de impuesto actualizada.` |

- Se guarda al pulsar. Mientras viaja: interruptor deshabilitado, `aria-busy` y texto `Guardando…`.
- El valor final es el de la respuesta. Si falla, vuelve al anterior.
- Tras confirmar una carga se vuelve a leer: con #15316 el archivo podrá cambiarla.

| Error | Texto, en `InlineAlert` del bloque |
|---|---|
| `anio_no_encontrado` | `Ese año tarifario ya no existe. Elige otro.` |
| `organismo_no_encontrado` | `No se encontró el organismo.` |
| 409 `conflicto_concurrencia` | `Otra persona cambió este tarifario al mismo tiempo. Revisa el valor actual e inténtalo de nuevo.` Se vuelven a leer las filas y el aviso sigue visible |
| 403 | `No tienes permiso para administrar el tarifario de este organismo.` |
| Otro | `No se pudo guardar la marca de impuesto. Inténtalo de nuevo.` |

| Estado | Qué se ve |
|---|---|
| Cargando | `Cargando la marca de impuesto…`, sin interruptor |
| Vacío (sin años) | El bloque no se monta |
| Error de lectura | `No se pudo cargar la marca de impuesto.` + `Reintentar`, que repite el GET de filas. Nunca se pinta un valor supuesto |
| Lleno | Interruptor y `Sí cobra` / `No cobra` |

---

## 6. Modal de la fila

### 6.1 Un componente que la edición completa amplía

Se llama desde ahora `FilaTarifarioFormModal`, no `EditarTotalTarifarioModal`. Tiene una prop `modo`; esta HU implementa solo `"total"`. #15319 añade `"editar"` y `"crear"`.

| Sección | En `total` (esta HU) | En `editar` y `crear` (#15319) |
|---|---|---|
| `Identificación` | Lectura | Campos |
| `Conceptos` | Lectura | Campos |
| `Total y control` | TOTAL editable; suma y CONTROL en lectura | Igual |
| `Documento` | Lectura | Campos |

Para que ampliarlo no obligue a rehacerlo:

- Las cuatro secciones existen desde esta HU, en ese orden, y toman sus etiquetas de `columnas-tarifario.tsx`.
- En lectura se pintan con `ListaDefinicion` a dos columnas. #15319 solo cambia esa lista por campos.
- El estado del formulario es un objeto por identificador de columna, no un `useState` suelto para el TOTAL.
- Los errores se guardan por identificador de columna, más uno general.
- Guardar es una función que recibe el modo: hoy `PATCH`; después, `PUT` o `POST`.
- Tamaño `xl` desde el principio. Pie fijo del `Modal`.
- El campo de dinero es un componente del módulo, `CampoPesos`, que #15319 reutiliza en los diez conceptos.

No se dejan campos deshabilitados ni textos sobre lo que vendrá.

### 6.2 Abrir

Columna `Acciones`, la última. `RowActions` con el lápiz.
Nombre accesible, que no cambiará con #15319: `Editar {código} · {variante o Fila base} · {clase}`.

### 6.3 Contenido

| Pieza | Texto |
|---|---|
| Título | `Editar TOTAL` |
| Bajada | `{código} · {variante o Fila base} · {clase}` |
| Campo | `TOTAL (pesos)`, obligatorio |
| Ayuda | `Pesos enteros, sin centavos. Con 0 la tarifa queda No disponible.` |
| Suma y CONTROL | Valor actual, y debajo `El servidor los calcula al guardar.` |
| Botones | `Cancelar` · `Guardar` |

- `CampoPesos`: `inputMode="numeric"`; interpreta el texto completo, agrupa miles al salir y rechaza centavos, formatos ambiguos y más de 12 dígitos sin alterar lo escrito.
  - Centavos: `Tiene centavos. Escribe pesos enteros.`
  - Formato: `No se reconoce el valor. Escribe solo pesos enteros, por ejemplo 279.000.`
  - Máximo: `El valor máximo es 999.999.999.999.`
- TOTAL `null` abre el campo vacío; `0` abre `0`.
- El foco inicial va al TOTAL. `Total y control` es la única sección con campo; en 375 px queda a la vista al abrir, porque el foco la desplaza.
- Si la fila no se cotiza por su tipo o variante, `InlineAlert tone="info"`: `Puedes corregir el TOTAL, pero esta fila no se usa al cotizar.`

### 6.4 Validar y guardar

| Caso | Texto junto al campo |
|---|---|
| Vacío o `total_obligatorio` | `Escribe el TOTAL en pesos.` |
| `total_invalido` | `El TOTAL debe ser un número entero de 0 en adelante.` |
| Sin cambios | `No hay cambios por guardar.` No se llama a la API |

| Resultado | Comportamiento |
|---|---|
| Guardando | `busy`, `Guardar` con `cargando` |
| Éxito | Cierra; sustituye la fila por la de la respuesta; conserva filtros y página; el foco vuelve al lápiz |
| Éxito, si antes no era cotizable y ahora sí | Aviso `TOTAL actualizado. La fila ya se puede usar al cotizar.` |
| Éxito, en otro caso | Aviso `TOTAL actualizado.` |
| 409 `conflicto_concurrencia` | Dentro del modal: `Otra persona cambió esta fila. Recarga para ver los datos actuales.` `Guardar` se sustituye por `Cerrar y recargar` |
| 404 `fila_no_encontrada` | `Esta fila ya no está en el tarifario vigente.` + `Cerrar y recargar` |
| `row_version_obligatorio`, red o 500 | `No se pudo actualizar el TOTAL. Inténtalo de nuevo.` |
| 403 | `No tienes permiso para administrar el tarifario de este organismo.` |

Si tras guardar la fila deja de cumplir un filtro, desaparece de la vista y el foco pasa al `h2` `Filas del tarifario`.

### 6.5 Estados del modal

Lleno al abrir, porque la fila ya está en memoria; guardando; error de campo; error general. No tiene estado vacío ni de carga propio.

---

## 7. Datos comerciales (AC2)

Comprobado hoy: `frontend/components/operacion/CommercialForm.tsx` captura avalúo y valor de venta. No hay campo para lo que cobra el organismo.

- No se modifica el formulario ni se le añade ningún campo, tampoco en lectura.
- Se añade una prueba de regresión: el formulario no contiene campos editables de tarifa, derechos o TOTAL del organismo.
- El gestor no ve la pestaña Tarifario y recibe 403 en `PATCH` y `PUT`.
- El valor del organismo se verá en el bloque de cotización de F5, no aquí.

---

## 8. Estados de la tabla

Se mantienen los de #15295 §7.3 y se añade el vacío por filtro. Son tres vacíos distintos y no comparten texto: sin años, año sin tarifario y filtro sin coincidencias.

---

## 9. Componentes

**Reutilizados, además de los de #15295:** `EncabezadoFiltrable` y `TablaFiltrosVacio` (`frontend/components/atom/TablaFiltrosBar`), `useTablaFiltros` y `filtrarFilas` (`frontend/lib/tablas/`), `Interruptor` y `ListaDefinicion` (`packages/ui/src/`), `RowActions` y `Modal` (`frontend/components/atom/`), `groupThousands` y `formatCOP` (`frontend/lib/format/currency.ts`).

**Nuevos, en `frontend/components/admin/transit-offices/tarifario/`:** `MarcaImpuesto`, `FilaTarifarioFormModal`, `CampoPesos`.

**Modificados:** `OtTarifarioSection`, `OtTarifarioFilas`, `columnas-tarifario.tsx` (tipo de filtro y `esCotizable`) y `admin-ot-tarifario.ts` (`PATCH` y `PUT`).

No se usa `TablaEditable`: permitiría editar varias celdas y un clic accidental cambiaría un precio. No se usa `SelectorColumnas`: el AC pide ver las 21. No se toca `packages/ui` ni `packages/shell`.

---

## 10. Responsive

- 1024 px o más: tabla con desplazamiento en su región; `minWidth` sube a 3100 por `Acciones`.
- Menos de 1024 px: tarjetas del kit; `Acciones` conserva 40 px de zona pulsable.
- **Etiquetas en las tarjetas.** `DataTable` solo rotula cada dato si el encabezado es texto. Al pasar a `EncabezadoFiltrable` se perderían los 21 rótulos y quedarían cifras sin nombre. Desde esta HU, la celda que genera `columnas-tarifario.tsx` incluye el encabezado en un texto visible solo por debajo de 1024 px (`lg:hidden`), salvo en la primera columna, que es el título de la tarjeta. Vale para toda tabla con filtros de la pestaña.
- **Filtros en las tarjetas.** El kit oculta la cabecera a la vista, y con ella los filtros. Si hay filtros aplicados, se muestra `Limpiar filtros` junto al recuento. Filtrar por debajo de 1024 px queda como hueco del kit, no de esta HU.
- Interruptor: texto a la izquierda y control a la derecha; en 375 px no se corta.
- Modal: dos columnas desde 640 px; una por debajo. El pie queda siempre visible.

## 11. Accesibilidad (WCAG 2.1 AA)

- Interruptor con `role="switch"`, `aria-checked`, nombre igual a la etiqueta visible y descripción asociada. El estado también va en texto.
- Los filtros se abren, aplican y cierran con teclado y anuncian si están activos.
- Modal con foco atrapado, cierre con Escape y retorno al lápiz. Secciones con `h3`.
- Errores del campo con `role="alert"`, `aria-invalid` y `aria-describedby`.
- Contraste 4.5:1, foco visible, solo tokens, ningún texto por debajo de 12 px.

---

## 12. Criterios verificables

- **A-1.** Las 21 columnas tienen filtro; `Acciones` no.
- **A-2.** Filtrar `CONTROL` por `SIN DESGLOSE` deja solo esas filas y vuelve a la página 1.
- **A-3.** Buscar `279000` en `TOTAL` encuentra `$ 279.000`.
- **A-4.** Un filtro sin coincidencias muestra `TablaFiltrosVacio` con la cabecera visible y no el texto de año vacío.
- **A-5.** Variantes, bloques del PDF y `SIN TIPO ACTIVO` se ven sin aplicar nada.
- **A-6.** La marca muestra el valor del servidor con texto, también en un año sin filas.
- **A-7.** Cambiar la marca hace un `PUT` y persiste al recargar; si falla, vuelve al valor anterior y muestra el error.
- **A-8.** Si el GET de filas falla, no se pinta un interruptor apagado.
- **A-9.** El modal `Editar TOTAL` muestra las cuatro secciones y un solo campo editable.
- **A-10.** Pasar un TOTAL de `0` a un valor envía solo `totalCop` y `rowVersion`; la fila cambia sin perder filtros ni página.
- **A-11.** El TOTAL vacío no se envía; `0` sí se admite.
- **A-12.** Un 409 deja el modal abierto con su texto y permite recargar; no se pisa el cambio ajeno.
- **A-13.** El CONTROL mostrado tras guardar es el de la respuesta.
- **A-14.** En una variante, el modal avisa que la fila no se usa al cotizar.
- **A-15.** Un año nuevo se ve vacío hasta la primera carga.
- **A-16.** `CommercialForm` no tiene ningún campo editable del valor del organismo.
- **A-17.** Un gestor recibe 403 en `PATCH` y `PUT`, y no ve la pestaña.
- **A-18.** Con respuestas que no traen `isQuotable`, `flitTypeRecognized` ni `origin`, la pantalla funciona igual.
- **A-19.** Filtros, interruptor y modal se usan solo con teclado, sin infracciones serias o críticas de axe.
- **A-20.** Sin desborde de página a 375, 768 y 1440 px, también con el modal abierto.
- **A-21.** Por debajo de 1024 px cada dato de la tarjeta conserva el nombre de su columna.

**E2E sugeridos** (los define el qa-agent)

1. Funza 2025: filtrar `TOTAL EN CERO`, poner un valor y comprobarlo tras recargar (A-2, A-10, A-13, A-14).
2. Piedecuesta 2025: corregir la fila `FALTA TOTAL` de `CANCELACION_MATRICULA` · `MAQUINARIA` (A-10).
3. Dos sesiones sobre la misma fila: la segunda recibe el 409 (A-12).
4. Marcar y desmarcar impuesto, y recargar (A-7).
5. Gestor: wizard en Datos comerciales sin campo del organismo; 403 por API (A-16, A-17).
6. Responsive y axe con el modal abierto (A-19 a A-21).

## 13. AC → criterios

| AC | Criterios |
|---|---|
| AC1 | A-1 a A-15 |
| AC2 | A-16, A-17 |
