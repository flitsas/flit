# Spec UI — HU #15299 · Cotización compañía – Cargar servicio FLIT en ficha de compañía

**Fecha:** 2026-12-29
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15299 `[FRONTEND]` · Feature #15282 · Épica #15203 · **Depende de:** #15297
**Ruta:** `/admin/companies/[tenantId]`, pestaña nueva `Servicio FLIT`

**Fuente de diseño usada:** heredada (`flit-design-guardian`, tokens y componentes de `@flit/ui`). `docs/suite/design-system.md` no está aprobado.
**Mandan sobre esta spec:** `.claude/state/epica-15203/decisiones.md` y, después, `contrato-f3-f4.md` (§0, §2.1, §2.3).
**Código de referencia:** rama `carril/15203-fe-c`, leída el 2026-12-29.

---

## 1. Alcance

El Super Admin elige un año y escribe, para cada tipo de trámite activo, cuánto cobra FLIT a esa compañía. Guarda todos los cambios juntos.

**Fuera de esta HU:** crear años, copiar valores de otro año, cargar desde Excel, valores por organismo, tarifas de Persona Natural y cualquier vista para el gestor.

Esta HU crea además las **piezas comunes de edición de montos** (§3), que #15300 reutiliza. Por eso #15300 empieza por la pestaña Tramos si las dos van en paralelo.

---

## 2. Dónde se inserta

```
Ficha de la compañía
└─ Pestañas … Integraciones externas · Servicio FLIT (nueva) · Comparendos …
   └─ FlitServiceTariffsPanel
      ├─ h2 + ayuda
      ├─ Año tarifario
      ├─ BarraCambios        (fija arriba al desplazar)
      ├─ aviso de año vacío  (si aplica)
      └─ tabla: Tipo · Familia · Valor (pesos) · Actualizado
```

- `TabId` `servicio-flit`, icono `iconoComo("pesos")`, `isConfig: false`, después de `integraciones`.
- `servicioFlitSlot` solo se inyecta si `isSuperAdmin`. Sin slot, o con `restrictedToRepresentatives`, la pestaña no existe y no se llama a la API.
- Guarda por su cuenta. El botón `Guardar todo` no aparece en esta pestaña ni incluye estos valores. Tampoco el aviso de compañía sin configuración, que pide pulsarlo.

**La pestaña conserva lo escrito.** Hoy `CompanyConfigTabs` desmonta el panel al cambiar de pestaña, y se perderían los cambios. Este panel se monta en la primera visita y después se oculta con `hidden`, sin desmontarse. Las demás pestañas no cambian. La página le pasa `visible`, que ya puede deducir de `onTabChange`.

**Cambio de compañía.** La página se reutiliza al pasar de una compañía a otra: el panel lleva `key={tenantId}` para no mostrar valores ajenos.

---

## 3. Piezas comunes de edición de montos

En `frontend/components/admin/montos-anuales/`. Nada de esto va a `packages/ui`.

| Pieza | Responsabilidad |
|---|---|
| `useMontosEditables` | Borradores por clave de fila, errores, recuento, conciliación tras recargar |
| `CeldaMonto` | `CampoPesos` + texto de estado + `Deshacer` |
| `BarraCambios` | Recuento, errores generales, `Descartar cambios`, `Guardar` |
| `SelectorAnio` | Años desde `listarAniosTarifario`, con la misma regla de año inicial de #15295. El año se fija al entrar: después solo lo cambia el selector |
| `useAvisoSalida` + `SalirSinGuardarModal` | Aviso antes de perder cambios |

**Cambios mínimos en piezas existentes del módulo**

- `CampoPesos`: props opcionales `etiquetaOculta`, que pinta la etiqueta con `sr-only`, y `anunciarError` (`true` por omisión). Sin ellas todo sigue igual.
- `columnas-tarifario.tsx`: exportar `RotuloMovil`.
- `admin-ot-tarifario.ts`: exportar `solicitar`, para conservar el código de error de los 422 en los clientes nuevos.

### 3.1 Reglas de los borradores

- Se guarda el **texto escrito**; se lee con `interpretarPesos` y se compara como número con el valor guardado. Escribir lo mismo con otro formato no es un cambio.
- Fila con cambio: el valor interpretado difiere del guardado, o el texto no se entiende.
- Filtrar, cambiar de página o de pestaña no borra borradores ni errores.
- El filtro de Valor usa el **valor guardado**, no el borrador: una fila no desaparece mientras se escribe en ella.
- Enter en un campo no guarda. Con muchas filas sería un envío accidental.

### 3.2 `CeldaMonto`

Etiqueta accesible: `Valor de {nombre de la fila}, en pesos`. Una sola línea de estado bajo el campo, en este orden de prioridad:

| Situación | Texto |
|---|---|
| Error del valor | El texto del error (§3.3) |
| Cambió en el servidor mientras se editaba | `Otra persona lo cambió. Valor actual: {valor o «Sin valor»}.` |
| Se vació un valor guardado | `Se retirará al guardar. Antes: {valor}.` |
| Se cambió un valor guardado | `Antes: {valor}.` |
| Vacío y sin valor guardado | `Sin valor` |
| `0`, donde sea válido | `Sin costo` |

- Si la fila tiene cambios, se añade `Deshacer` (`Button` `ghost` `sm`), con nombre `Deshacer el cambio de {fila}`. Vuelve al valor guardado y lleva el foco al campo, porque el botón desaparece.
- El vacío no lleva `0` ni un guion dentro del campo, tampoco como `placeholder`.
- La línea se asocia al campo con `aria-describedby`; el error, además, con `aria-invalid`. Lleva `role="alert"` solo si se salió de ese campo o se pegó en él; los errores que marca `Guardar` los resume la barra.

### 3.3 Errores del valor

| Caso | Texto |
|---|---|
| Centavos | `Tiene centavos. Escribe pesos enteros.` |
| No se entiende, o se pegan varias celdas | `No se reconoce el valor. Escribe solo pesos enteros, sin centavos ni signos.` |
| Más de 12 dígitos | `El valor máximo es 999.999.999.999.` |

El segundo reemplaza en estas pantallas a `ERROR_FORMATO`, que incluye un monto de ejemplo. `CeldaMonto` hace el cambio al recibir esa constante; `interpretar-pesos.ts` no se toca y #15296 conserva su texto.

### 3.4 `BarraCambios`

Va **encima** de la tabla y queda fija arriba al desplazar, como la cabecera de `Guardar todo`. Así el botón y los errores están a la vista en 375 px y el dock inferior no los tapa.

| Situación | Texto (`role="status"`) |
|---|---|
| Sin cambios | `No hay cambios por guardar.` |
| Con cambios | `{n} cambios sin guardar.` · `1 cambio sin guardar.` |
| Alguno vacía un valor | Añade `{r} se retiran.` · `1 se retira.` |
| Alguno no está en pantalla | Añade `{k} están en otra página o fuera del filtro.` · `1 está en otra página o fuera del filtro.` |
| Guardando | `Guardando…` |

- `Guardar` (`primary`) siempre recibe foco. Sin cambios usa `aria-disabled` y el texto asociado, y no llama a la API. Así no se pierde el foco al terminar de guardar.
- `Descartar cambios` (`secondary`) solo aparece con cambios. Pide confirmación (§3.6) y deja el foco en `Guardar`.
- Los errores generales van dentro de la barra, encima de los botones, en `InlineAlert tone="error"`. La barra mide como máximo media pantalla; si el aviso no cabe, se desplaza solo el aviso y los botones siguen a la vista. `Ir al siguiente` va debajo del texto, dentro del aviso.
- La barra no tapa el campo enfocado: los campos llevan `scroll-margin-top` igual o mayor que su alto.

### 3.5 Guardar

1. **Validar todas las filas con cambios**, también las de otras páginas o filtradas.
2. Si hay inválidas, **no se envía nada**. Aviso: `Hay {n} valores por corregir. No se guardó ningún cambio.` (singular: `Hay 1 valor por corregir. No se guardó ningún cambio.`). El foco va al primer campo inválido, en el orden de la tabla:
   - si está en otra página, se cambia de página;
   - si lo oculta un filtro, se limpian los filtros y el aviso añade `Se quitaron los filtros para mostrarlo.`
   - los valores correctos se conservan.
3. Mientras haya inválidas, el aviso añade `Ir al siguiente` (`ghost`), que repite la misma búsqueda. Desaparece al corregir la última.
4. Si todo es válido, se envía **un** `PUT` solo con las filas cambiadas. Mientras viaja: campos de solo lectura, `Guardar` con `cargando`, año y `Descartar cambios` deshabilitados. Los filtros y las páginas siguen activos.
5. **Éxito:** la respuesta reemplaza los datos sin desmontar la tabla, se vacían los borradores, se muestra el aviso y el foco se queda en `Guardar`.
6. **Fallo:** se conserva todo lo escrito. El foco se queda en `Guardar`, salvo cuando lo sustituye `Recargar`; entonces va a `Recargar`.

El `PUT` no se cancela al ocultar la pestaña. Si falla con la pestaña oculta, además del aviso en la barra se muestra un toast de error. Con la pestaña oculta nunca se mueve el foco.

### 3.6 Salir con cambios

`SalirSinGuardarModal`, tamaño `sm`, el mismo para todos los casos:

| Acción | Título | Cuerpo | Botones |
|---|---|---|---|
| Cambiar de año | `Tienes cambios sin guardar` | `Si cambias de año se pierden {n} cambios de {año}.` | `Seguir editando` · `Descartar y cambiar` |
| Salir de la pantalla o ir a otra compañía | `Tienes cambios sin guardar` | `Si sales se pierden {n} cambios.` | `Seguir editando` · `Descartar y salir` |
| `Descartar cambios` | `Descartar cambios` | `Se pierden {n} cambios sin guardar.` | `Seguir editando` · `Descartar cambios` |
| Salir mientras guarda | `Aún se están guardando los cambios` | `Si sales ahora no verás si se guardaron.` | `Quedarme` · `Salir` |

- Con `n` = 1: `se pierde 1 cambio`.
- El botón que descarta es `alerta`. El foco inicial va a `Seguir editando` o `Quedarme`; Escape equivale a ese botón.
- Al cancelar, el foco vuelve al control que abrió el aviso y el selector sigue mostrando el año anterior.
- Tras cambiar de año, el foco queda en el selector.
- Si el guardado termina bien con el aviso abierto, el aviso se cierra y el usuario se queda en la pantalla. Si falla, el modal pasa al caso `Salir de la pantalla`.
- Cambiar de pestaña **no** pregunta: lo escrito se conserva.

`useAvisoSalida(pendiente)` cubre:

| Salida | Cómo |
|---|---|
| Recargar o cerrar el navegador | `beforeunload` |
| Enlaces del dock, la barra superior y la página | Escucha de clic en fase de captura sobre `document`, para enlaces del mismo origen que cambian de ruta. Ignora clic con tecla modificadora y `target="_blank"` |
| Botones que navegan (`Volver al listado`) | La página pasa la navegación por la función del hook |
| Corte de sesión | `useUnsavedWorkSource`, que ya existe |

El botón Atrás del navegador no se puede detener de forma fiable en el App Router: queda como limitación conocida.

### 3.7 Conflicto y recarga

Ante 409, `Guardar` se sustituye por `Recargar`. `Recargar` vuelve a leer el año sin desmontar la tabla y concilia fila por fila:

| Fila con borrador | Resultado |
|---|---|
| El servidor ya tiene el mismo valor | Deja de ser un cambio |
| El servidor no cambió | El borrador sigue, con el `rowVersion` nuevo |
| El servidor tiene otro valor | El borrador sigue y la celda muestra `Otra persona lo cambió. Valor actual: …` |
| La fila ya no se puede editar | El borrador se descarta y se nombra en el aviso |

Después aparece `Guardar`, con el foco, y un aviso `info`:

- Con choques: `Datos actualizados. {n} valores cambiaron mientras editabas. Revísalos antes de guardar.` (singular: `1 valor cambió`).
- Sin choques: `Datos actualizados. Tus cambios siguen sin guardar.`
- Sin borradores: `Datos actualizados. No quedan cambios por guardar.`
- Con descartes añade: `Se descartaron los cambios de {nombres}, porque ya no se pueden editar.`

Si la recarga deja la tabla sin filas, el aviso se muestra encima del texto de vacío y el foco va al `h2`.

Si la recarga falla: `No se pudieron recargar los valores. Inténtalo de nuevo.` La tabla, los borradores y `Recargar` siguen.

Este camino también resuelve un corte de red en el que el servidor sí guardó: el reintento da 409, la recarga encuentra los mismos valores y no queda nada pendiente.

---

## 4. Panel del servicio FLIT

| Pieza | Texto |
|---|---|
| `h2` | `Servicio FLIT` |
| Ayuda | `Lo que FLIT cobra a esta compañía por cada tipo de trámite en el año. No cambia según el organismo.` |
| Selector | `Año tarifario` |
| Leyenda sobre la tabla | `Vacío: No disponible en la cotización. 0: sin costo.` |
| Éxito | `Valores del servicio FLIT guardados.` |

Año inicial: el año en curso si existe; si no, el más reciente. No va en la URL, porque la pestaña tampoco.

### 4.1 Tabla

`DataTable`, `minWidth={860}`, `ariaLabel="Servicio FLIT {año}"`, paginación `companias.servicio-flit`. Orden del servidor: familia y nombre.

| Columna | Celda | Filtro |
|---|---|---|
| `Tipo` | `name`; si está inactivo, `StatusBadge` `neutral` `Inactivo` | Texto |
| `Familia` | `familiaLabel(family)` | Selección |
| `Valor (pesos)` | `CeldaMonto` | Selección: `Con valor`, `Sin costo`, `Sin valor` |
| `Actualizado` | `formatFechaHora(updatedAt)` o `—` | Texto |

- El filtro de Valor es por estado y no por número: sirve para encontrar lo que falta.
- **Tipo inactivo:** valor en texto, sin campo, y `Retirar valor` (`ghost`, nombre `Retirar el valor de {tipo}`). Al pulsarlo la celda dice `Se retirará al guardar. Antes: {valor}.` con `Deshacer`, que recibe el foco. Es lo único que admite el servidor.
- Más de 200 cambios: no se envía. `Guarda máximo 200 cambios a la vez. Tienes {n}.`
- El `PUT` lleva `procedureTypeId`, `amountCop` y `rowVersion`: el leído si la fila existe, `null` si no.

### 4.2 Los cuatro estados

| Estado | Qué se ve |
|---|---|
| Cargando años o valores | Cargador del bloque. Al recargar por 409, la tabla sigue montada |
| Vacío: sin años | `Primero crea el año en el tarifario de un organismo.` + enlace `Ir a Organismos` (`otHubListPath()`). Sin selector ni tabla |
| Vacío: año sin valores | `InlineAlert tone="info"`: `Aún no hay valores para {año}. Los trámites de esta compañía mostrarán el servicio FLIT como No disponible.` **y debajo la tabla con los campos vacíos**, que es donde se cargan |
| Vacío: sin tipos | `No hay tipos de trámite activos.` |
| Vacío: filtro sin coincidencias | `TablaFiltrosVacio` en `emptyContent`, con la cabecera visible |
| Error de años | `No se pudieron cargar los años tarifarios.` + `Reintentar` |
| Error de valores | `No se pudieron cargar los valores del servicio FLIT.` + `Reintentar`; el selector sigue usable |
| Lleno | Leyenda, barra, tabla y paginación |

El aviso de año vacío se mantiene mientras no haya valores **guardados**, aunque existan borradores.

### 4.3 Códigos de error

| Código | Al leer | Al guardar (en la barra) |
|---|---|---|
| 409 `conflicto_concurrencia` | — | `Otra persona cambió estos valores. Recarga para ver los actuales.` + `Lo que escribiste se conserva.` + `Recargar` |
| 401 `actor_requerido` | — | `No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.` |
| 401, otro | `Tu sesión expiró. Vuelve a iniciar sesión.` | Igual |
| 403 | `No tienes permiso para administrar el servicio FLIT.` | Igual |
| `compania_no_encontrada` | `No se encontró la compañía.` Sin `Reintentar` ni tabla | Mismo texto |
| `compania_no_aplica` | `Esta compañía es de Persona Natural. Sus tarifas se administran en Plataforma, Persona Natural.` Sin `Reintentar` ni tabla | Mismo texto |
| `anio_no_encontrado` | `Ese año tarifario ya no existe. Elige otro.` y se releen los años | Mismo texto; lo escrito sigue visible hasta que elija otro año |
| `anio_invalido` | `El año tarifario no es válido.` | Mismo texto |
| `tipo_inactivo`, `tipo_no_encontrado` | — | `Uno de los tipos de trámite ya no está disponible. Recarga para ver los actuales.` + `Recargar` |
| `monto_invalido` | — | `Hay un valor que no es válido. Usa pesos enteros de 0 a 999.999.999.999.` |
| `sin_cambios` | — | `No hay cambios por guardar.` |
| `tipo_duplicado`, red, 500 u otro | Texto de §4.2 | `No se pudieron guardar los valores. Inténtalo de nuevo.` |

El servidor no dice qué fila causó un `tipo_inactivo`; `Recargar` la identifica y la nombra (§3.7).

---

## 5. Responsive

- **1024 px o más:** tabla. El campo mide 180 px como mínimo y el texto de estado se ajusta en varias líneas.
- **Menos de 1024 px:** tarjetas del kit. `Tipo` es el título. `Familia` y `Actualizado` llevan `RotuloMovil`. `Valor (pesos)` se apila: rótulo arriba, campo a todo el ancho y estado debajo, para que el error se lea completo en 375 px.
- Encabezados con filtro: `className="max-lg:hidden"`, para no dejar embudos invisibles en el Tab; celdas con `max-lg:before:hidden`, para no duplicar rótulos.
- Con filtros aplicados se ve `Limpiar filtros` junto a `Se muestran {m} de {n}.` en cualquier ancho; al pulsarlo, el foco va al `h2`.
- Filtrar por debajo de 1024 px sigue siendo un hueco del kit.
- Vacío por filtro: contenido con `lg:sticky lg:left-0 lg:w-fit`, visible a 1440 px sin desplazar.
- `BarraCambios` en 375 px: texto arriba y los dos botones debajo, sin desborde. Con error ocupa como máximo media pantalla y `Guardar` sigue a la vista.

## 6. Accesibilidad (WCAG 2.1 AA)

- `h2` del panel con `tabIndex={-1}` y foco visible; es el destino cuando desaparece un control.
- Orden del Tab: año, barra, filtros, campos, paginación.
- El recuento de la barra se anuncia con `aria-live="polite"`, no en cada tecla: se actualiza al salir del campo o tras una pausa de 500 ms.
- El error de una celda se anuncia al salir del campo; al guardar con varias inválidas se anuncia solo el resumen de la barra.
- Foco visible con `focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]`, nunca `outline-none` sin sustituto.
- El estado de cada fila va en texto, no solo en color. Contraste 4.5:1, solo tokens, ningún texto por debajo de 12 px.

---

## 7. Archivos

**Crear:** `frontend/components/admin/companies/flit-service/FlitServiceTariffsPanel.tsx`, `frontend/lib/api/admin-company-flit-service.ts`, las piezas de §3 y sus pruebas.

**Modificar:** `CompanyConfigTabs.tsx`; `frontend/app/admin/companies/[tenantId]/page.tsx`; y los tres cambios mínimos de §3.

**Reutilizar:** `DataTable`, `EncabezadoFiltrable`, `TablaFiltrosVacio`, `useTablaFiltros`, `filtrarFilas`, `usePaginacion`, `UiStateBoundary`, `InlineAlert`, `StatusBadge`, `Modal`, `Button`, `Toast`, `CampoPesos`, `interpretarPesos`, `listarAniosTarifario`, `familiaLabel`, `formatCOP`, `formatFechaHora`, `codigoError`.

**No usar:** `TablaEditable`, que guarda fila por fila cuando aquí el guardado es único y atómico; ni piezas de `plataforma/persona-natural/`. No se toca `packages/ui` ni `packages/shell`.

---

## 8. Criterios verificables

- **A-1.** Super Admin ve la pestaña `Servicio FLIT`; un Administrador de Compañía no, y su ficha no llama a la API del servicio.
- **A-2.** La tabla muestra todos los tipos activos de matrícula, traspaso y otros. No hay ningún campo ni columna de organismo.
- **A-3.** Escribir valores en varias filas y guardar hace **un** `PUT` solo con las cambiadas; al recargar la página persisten.
- **A-4.** `0` se guarda como `0` y se lee `Sin costo`. Vacío se lee `Sin valor` y nunca se envía como `0`.
- **A-5.** Vaciar un valor guardado envía `amountCop: null`; antes de guardar, la celda y la barra lo advierten.
- **A-6.** Un año sin valores muestra su aviso **y** la tabla editable.
- **A-7.** Sin años se ve el texto con el enlace a Organismos, sin tabla.
- **A-8.** Con varias filas cambiadas y una inválida en otra página, no sale ninguna petición, el foco llega al campo inválido y las demás conservan lo escrito.
- **A-9.** Si a la inválida la oculta un filtro, el filtro se quita y el aviso lo dice.
- **A-10.** Un importe con centavos, ambiguo o de más de 12 dígitos se rechaza sin alterar lo escrito. Ningún texto de la pantalla trae un monto de ejemplo.
- **A-11.** Un 409 conserva lo escrito; `Recargar` muestra el valor actual en las filas que chocan y el siguiente `PUT` lleva el `rowVersion` nuevo.
- **A-12.** Cada código de §4.3 muestra su texto. `actor_requerido` usa el texto unificado y conserva lo escrito.
- **A-13.** Cambiar de año con cambios pregunta; `Seguir editando` deja el año y los valores como estaban.
- **A-14.** Ir a otra pestaña de la ficha y volver conserva borradores, filtros y página, también con un guardado en curso.
- **A-15.** Salir por `Volver al listado`, por el dock o por `Panel de red` pregunta. Sin cambios, no.
- **A-16.** Al pasar a otra compañía no se ve ningún valor de la anterior.
- **A-17.** Mientras guarda, no se puede editar, cambiar de año ni enviar dos veces.
- **A-18.** El foco nunca queda en `body`: tras guardar, sigue en `Guardar`; tras deshacer, en el campo; tras 409, en `Recargar`; tras recargar, en `Guardar`; al cerrar el aviso, en su origen.
- **A-19.** Un tipo inactivo con valor solo permite retirarlo.
- **A-20.** El filtro `Sin valor` lista lo que falta; escribir en una de esas filas no la saca de la vista.
- **A-21.** Un filtro sin coincidencias se ve a 1440 px sin desplazar, con la cabecera visible.
- **A-22.** Por debajo de 1024 px cada dato conserva su rótulo y ningún embudo oculto recibe el Tab.
- **A-23.** En 375 px, con la página desplazada, el botón `Guardar` y el error están a la vista y no tapan el campo enfocado.
- **A-24.** Cargando, vacío, error y lleno se distinguen; un error de valores no rompe el resto de la ficha.
- **A-25.** Sin infracciones serias o críticas de axe en claro y oscuro, y sin desborde a 375, 768 y 1440 px.
- **A-26.** Un gestor o un Administrador de Compañía recibe 403 en `GET` y `PUT`.
- **A-27.** `Guardar todo`, los formularios y las demás pestañas de la ficha funcionan como antes.

**E2E sugeridos** (los define el qa-agent): cargar, poner 0, retirar y recargar (A-3 a A-6); inválida en otra página y bajo un filtro (A-8, A-9); dos sesiones (A-11); salidas con cambios (A-13 a A-16); gestor por API y por URL (A-1, A-26); 375 px con error, teclado y axe (A-18, A-22, A-23, A-25).

## 9. AC → criterios

| AC | Criterios |
|---|---|
| AC1 · carga o actualiza por tipo y año | A-3 a A-5, A-8 a A-13, A-17 a A-20 |
| AC1 · ve los valores de esa gestora | A-2, A-14 a A-16 |
| AC1 · el organismo no forma parte de la clave | A-2 |
| AC1 · vacío, carga, error y lleno | A-6, A-7, A-21 a A-25 |
| AC2 · quien consulta no puede abrir ni guardar | A-1, A-26 |
| No regresión | A-27 |
