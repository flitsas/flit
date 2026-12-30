# Spec UI — HU #15300 · Cotización compañía – Mantener tabla SOAT

**Fecha:** 2026-12-29
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15300 `[FRONTEND]` · Feature #15282 · Épica #15203 · **Depende de:** #15298 y las piezas comunes de #15299 (§3 de `spec-ui-hu-15299.md`)
**Ruta:** `/admin/plataforma/tarifas-soat`

**Fuente de diseño usada:** heredada, igual que en #15299.
**Mandan sobre esta spec:** `.claude/state/epica-15203/decisiones.md` y, después, `contrato-f3-f4.md` (§0, §2.2, §2.4).
**Precedente de pantalla:** `frontend/components/admin/plataforma/clases-tarifario/`.

---

## 1. Alcance

El Super Admin mantiene dos cosas:

1. **Tarifas:** la prima de renovación por clase, tramo y año.
2. **Tramos:** los rangos de cilindraje, comunes a todas las clases y años.

**Fuera de esta HU:** crear años, copiar un año, cargar desde Excel, borrar tramos, tramos por clase y las tarifas de Persona Natural.

**Sin datos inventados.** Los cortes de cilindraje y las primas están pendientes de confirmar (P-1 del contrato). La pantalla no sugiere cortes ni montos, no trae `placeholder` con cifras y ningún texto de ayuda o error da un ejemplo numérico. Las pruebas usan valores ficticios y nunca se siembran.

---

## 2. Navegación y acceso

| Pieza | Valor |
|---|---|
| Dock | Hijo de Plataforma, justo después de `Clases de tarifario` |
| Key · etiqueta | `admin-tarifas-soat` · `Tarifas SOAT` |
| Icono | `iconoComo("pesos")` |
| Visibilidad | `superAdmin(...)`, sin permiso nuevo |
| Sin acceso | `NoAccess`: `No tienes permiso para administrar las tarifas SOAT.` No se llama a ninguna API |

`frontend/components/atom/dock/__tests__/clases-tarifario-dock.test.ts:33` exige que `Confirmación RUNT` vaya justo después de `Clases de tarifario`. Hay que actualizar esa línea, porque la entrada nueva queda en medio.

---

## 3. Estructura

```
Volver al inicio
ModuleTitle «Tarifas SOAT»        (ilustracion="configuracion")
aviso de alcance
SectionTabs «Secciones de tarifas SOAT»
├─ Tarifas   (inicial)
└─ Tramos
```

| Pieza | Texto |
|---|---|
| Subtítulo | `Prima de renovación por clase, cilindraje y año.` |
| Aviso `info`, `vivo={false}` | `Estos valores se usan al cotizar cuando el SOAT está vencido. No son las tarifas de Persona Natural.` |

- Cada pestaña se monta en la primera visita y después se oculta: conserva borradores, filtros y página.
- Cambiar de pestaña no pregunta. Salir de la pantalla o cambiar de año con cambios, sí (#15299 §3.6). `Volver al inicio` pasa por el mismo aviso.
- La pestaña `Tarifas` muestra `count` solo si hay cambios: `· {n}` con `countLabel="sin guardar"`. Así se ven desde Tramos.

---

## 4. Pestaña Tarifas

### 4.1 Contenido

| Pieza | Texto |
|---|---|
| `h2` | `Tarifas` |
| Ayuda | `Prima de renovación en pesos. Si una clase no usa un tramo, déjalo vacío.` |
| Selector | `Año tarifario`, con el año en la URL (`?year=`). La URL solo decide el año al entrar; si después lo pierde, el año y lo escrito siguen y la URL lo recupera |
| Leyenda | `Vacío: la renovación sale No disponible. El valor mínimo es 1.` |
| Éxito | `Tarifas SOAT guardadas.` |

Año, barra, borradores, guardado, salida y conflicto son los de #15299 §3, sin cambios. Aquí solo van las diferencias.

### 4.2 Tabla

`DataTable`, `minWidth={760}`, `ariaLabel="Tarifas SOAT {año}"`, paginación `plataforma.tarifas-soat.tarifas`.

Filas: cada clase activa por cada tramo activo, tenga o no valor, más las combinaciones con valor guardado cuya clase o tramo esté inactivo. Orden: clase según el catálogo, y después `minCc`.

| Columna | Celda | Filtro |
|---|---|---|
| `Clase` | `{código} · {nombre}`; `Inactiva` si aplica | Selección |
| `Tramo` | Nombre y debajo el rango (§5.2); `Inactivo` si aplica | Selección, por nombre |
| `Valor (pesos)` | `CeldaMonto` | Selección: `Con valor`, `Sin valor` |

- Etiqueta accesible del campo: `Valor de {clase}, {tramo}, en pesos`.
- **`0` no es válido.** Al salir del campo y al guardar: `El valor mínimo es 1. Si no hay tarifa, deja el campo vacío.` El `0` escrito se conserva; no se convierte en vacío. No existe el estado `Sin costo`.
- Clase o tramo inactivo con valor: texto y `Retirar valor`, como el tipo inactivo de #15299 §4.1.
- El `PUT` lleva `vehicleTariffClassId`, `soatDisplacementBandId`, `amountCop` y `rowVersion` (`null` si la celda no existe).
- Más de 500 cambios: no se envía. `Guarda máximo 500 cambios a la vez. Tienes {n}.` No se parte en varias peticiones, porque dejaría de ser todo o nada.

Se descartó una matriz de clases por tramos: no admite un filtro por columna como pide el AC y crece a lo ancho con cada tramo.

### 4.3 Los cuatro estados

| Estado | Qué se ve |
|---|---|
| Cargando | Cargador del bloque; las pestañas siguen visibles |
| Vacío: sin años | `Primero crea el año en el tarifario de un organismo.` + `Ir a Organismos`. Tramos sigue usable |
| Vacío: sin tramos | `Crea primero los tramos de cilindraje.` + `Ir a Tramos`, que cambia de pestaña y enfoca `Nuevo tramo` |
| Vacío: todos los tramos inactivos | `No hay tramos activos. Crea uno o reactívalo.` + `Ir a Tramos` |
| Vacío: sin clases activas | `No hay clases activas. Revísalas en Plataforma, Clases de tarifario.` + enlace |
| Vacío: año sin valores | `InlineAlert tone="info"`: `Aún no hay tarifas SOAT para {año}. La renovación saldrá como No disponible.` y debajo la tabla con los campos vacíos |
| Vacío: filtro sin coincidencias | `TablaFiltrosVacio`, con la cabecera visible |
| Error de años | `No se pudieron cargar los años tarifarios.` + `Reintentar` |
| Error de tarifas | `No se pudieron cargar las tarifas SOAT.` + `Reintentar`; el selector sigue usable |
| Lleno | Leyenda, barra, tabla y paginación |

Con tramos o clases todos inactivos pero valores guardados, la tabla se muestra con esas filas y el aviso va encima. Si faltan varias cosas, solo se muestra la primera de la lista.

### 4.4 Códigos de error

| Código | Texto |
|---|---|
| 409 `conflicto_concurrencia` | `Otra persona cambió estas tarifas. Recarga para ver las actuales.` + `Lo que escribiste se conserva.` + `Recargar` |
| `clase_inactiva`, `clase_no_encontrada` | `Una de las clases ya no está disponible. Recarga para ver las actuales.` + `Recargar` |
| `tramo_inactivo`, `tramo_no_encontrado` | `Uno de los tramos ya no está disponible. Recarga para ver los actuales.` + `Recargar` |
| `monto_invalido` | `Hay un valor que no es válido. Usa pesos enteros de 1 a 999.999.999.999.` |
| 401 `actor_requerido` | `No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.` |
| 401, otro | `Tu sesión expiró. Vuelve a iniciar sesión.` |
| 403 | `No tienes permiso para administrar las tarifas SOAT.` |
| `anio_no_encontrado` · `anio_invalido` · `sin_cambios` | Los de #15299 §4.3 |
| `celda_duplicada`, red, 500 u otro | `No se pudieron guardar las tarifas. Inténtalo de nuevo.` |

---

## 5. Pestaña Tramos

### 5.1 Contenido

| Pieza | Texto |
|---|---|
| `h2` | `Tramos de cilindraje` |
| Ayuda | `Son los mismos para todas las clases y años. Un cilindraje sin tramo activo deja la renovación como No disponible.` |
| Botón | `Nuevo tramo` (`CreateButton` `md`), siempre en el encabezado, también con la lista vacía |

### 5.2 Tabla

`DataTable`, `minWidth={880}`, `ariaLabel="Tramos de cilindraje"`, paginación `plataforma.tarifas-soat.tramos`. Orden por `minCc`; activos e inactivos.

| Columna | Celda | Filtro |
|---|---|---|
| `Código` | `code` | Texto |
| `Nombre` | `name` | Texto |
| `Rango` | Ver abajo | Texto |
| `Tarifas` | `Con tarifas` · `Sin tarifas` (`hasTariffs`, en cualquier año) | Selección |
| `Estado` | `StatusBadge`: `Activo` (`success`) · `Inactivo` (`neutral`) | Selección |
| `Acciones` | `Editar tramo {nombre}`; `Inactivar tramo {nombre}` o `Reactivar tramo {nombre}` | — |

Rango: `{desde} a {hasta} cc`; sin tope, `{desde} cc en adelante`; si son iguales, `{desde} cc`. Miles con punto. Ambos límites están incluidos.

### 5.3 Los cuatro estados

| Estado | Qué se ve |
|---|---|
| Cargando | Cargador del bloque |
| Vacío | `Aún no hay tramos de cilindraje. Crea el primero con los cortes confirmados.` El botón es el del encabezado |
| Vacío por filtro | `TablaFiltrosVacio`, con la cabecera visible |
| Error | `No se pudieron cargar los tramos de cilindraje.` + `Reintentar` |
| Lleno | Tabla y paginación |

### 5.4 `TramoFormModal`

Tamaño `md`. Títulos `Nuevo tramo` y `Editar tramo`; botones `Cancelar` y `Guardar`.

| Campo | Regla | Ayuda |
|---|---|---|
| `Código` * | Solo al crear; al editar, en lectura. Mayúsculas, números y `_`, hasta 40 | `Mayúsculas, números y guion bajo. No se puede cambiar después.` |
| `Nombre` * | Hasta 80 | — |
| `Desde (cc)` * | Entero de 0 a 99.999 | `Los dos límites están incluidos.` |
| `Hasta (cc)` | Entero de 0 a 99.999, mayor o igual que Desde | — |
| `Sin tope` | Casilla. Marcada, `Hasta` queda deshabilitado y se envía `null`; al desmarcarla vuelve lo escrito | `Cubre desde ese cilindraje en adelante.` |

- Se empieza en blanco: sin código, límites ni casilla marcados.
- **Hasta vacío no es lo mismo que Sin tope.** Vacío sin la casilla es un error: olvidar el dato no debe crear un tramo abierto.
- `0` es válido en Desde y no equivale a vacío.
- Los límites se leen completos: solo dígitos, hasta 5. Puntos, comas, signos o letras son error; nunca se filtran en silencio. No se usa `CampoPesos`.
- El código se pasa a mayúsculas al salir del campo; un espacio u otro símbolo es error.
- Los campos no usan `maxLength`, que recortaría un pegado sin avisar.
- **Tramo con tarifas:** Desde, Hasta y Sin tope van en lectura con `Este tramo tiene tarifas y sus límites no se pueden cambiar. Inactívalo y crea otro.` El nombre sigue editable.
- El estado no se edita en el modal. El `PUT` envía siempre todos los campos, con el `isActive` actual y el `rowVersion`.
- Cancelar, Escape, la X o el fondo, con cambios: el pie muestra `Tienes cambios sin guardar.` con `Seguir editando` y `Descartar cambios`. Sin cambios, cierra. Mientras guarda no se puede cerrar.

**Validación en pantalla, junto al campo**

| Caso | Texto |
|---|---|
| Código vacío | `Escribe el código.` |
| Código no válido o `codigo_invalido` | `Usa solo mayúsculas, números y guion bajo, máximo 40.` |
| Nombre vacío o `nombre_obligatorio` | `Escribe el nombre.` |
| Nombre largo | `El nombre admite máximo 80 caracteres.` |
| Nombre con tabulador, salto de línea u otro carácter de control, o `nombre_invalido` | `Usa máximo 80 caracteres, sin tabulaciones ni saltos de línea.` |
| Desde vacío | `Escribe desde qué cilindraje aplica.` |
| Hasta vacío sin la casilla | `Escribe hasta qué cilindraje aplica o marca Sin tope.` |
| Límite no entero o fuera de rango | `Escribe un número entero de 0 a 99.999, sin puntos ni comas.` |
| Hasta menor que Desde o `rango_invalido` | En Hasta: `Debe ser igual o mayor que Desde.` |
| Sin cambios al editar | General: `No hay cambios por guardar.` |

**Respuesta del servidor.** Los errores generales van en el pie, encima de los botones, para que se vean en 375 px.

| Código | Dónde | Texto y comportamiento |
|---|---|---|
| 409 `tramo_duplicado` | Código | `Ya existe un tramo con ese código, activo o inactivo.` |
| `tramo_traslapado` | General; foco a Desde | `El rango se cruza con otro tramo activo. Cambia los límites o inactiva el otro tramo.` Si el cruce se reconoce en la lista cargada, añade `Se cruza con {nombre}, {rango}.` |
| `tramo_con_tarifas` | General | El texto del tramo con tarifas. Los límites vuelven a los guardados y pasan a lectura; el nombre escrito se conserva |
| 409 `conflicto_concurrencia` | General | `Otra persona cambió este tramo. Recarga para ver los datos actuales.` + `Lo que escribiste se conserva.` `Guardar` se sustituye por `Recargar` |
| `tramo_no_encontrado` | General | `Este tramo ya no existe.` + `Cerrar y recargar` |
| 401 y 403 | General | Los de §4.4 |
| Red, 500 u otro | General | `No se pudo guardar el tramo. Inténtalo de nuevo.` |

`Recargar` no cierra el modal: vuelve a leer los tramos, conserva lo escrito, toma el `rowVersion` nuevo y, bajo cada campo que cambió, muestra `Valor actual: {valor}`. Después vuelve `Guardar`, con el foco. Si ahora el tramo tiene tarifas, se aplica el caso `tramo_con_tarifas`; si ya no existe, el de `tramo_no_encontrado`.

**Éxito:** `Tramo creado.` o `Tramo actualizado.` La lista se actualiza con la respuesta, sin volver al cargador. El foco vuelve al botón o al lápiz de origen; si un filtro oculta la fila, va al `h2` y el aviso añade `Los filtros activos lo ocultan.`

### 5.5 Inactivar y reactivar

`EstadoTramoModal`, tamaño `md`, con el `PUT` del tramo.

| Pieza | Inactivar | Reactivar |
|---|---|---|
| Título | `Inactivar tramo` | `Reactivar tramo` |
| Bajada | `{nombre} · {rango}` | Igual |
| Cuerpo | `Los vehículos de ese cilindraje quedarán sin tarifa SOAT al cotizar, hasta que otro tramo activo los cubra.` | `Volverá a usarse al cotizar, con las tarifas que tenga guardadas.` |
| Aviso, si hay borradores en ese tramo | `Hay {n} valores sin guardar de este tramo en Tarifas. Se perderán.` | — |
| Botón | `Inactivar` (`alerta`) | `Reactivar` (`primary`) |
| Éxito | `Tramo inactivado.` | `Tramo reactivado.` |

- Errores dentro del modal, en el pie, con los textos de §5.4. `tramo_traslapado` al reactivar: `No se puede reactivar porque se cruza con otro tramo activo.`, más el nombre si se reconoce.
- 409: `Cerrar y recargar`; aquí no hay nada escrito que conservar.
- No se ofrece borrar. Se dice «inactivar», nunca «eliminar».
- El foco inicial va a `Cancelar` al inactivar. Al terminar, vuelve a la acción de esa fila, que cambió de nombre; si un filtro la oculta, al `h2`.

### 5.6 Las dos pestañas se mantienen al día

- Crear, editar, inactivar o reactivar un tramo relee Tarifas si ya se visitó, con la conciliación de #15299 §3.7: conserva los borradores y nombra los que se pierden.
- Guardar tarifas relee Tramos si ya se visitó, porque puede cambiar `Con tarifas`.
- Mientras un guardado de Tarifas está en curso, `Nuevo tramo` y las acciones de Tramos quedan deshabilitados, con el motivo `Espera a que terminen de guardarse las tarifas.`
- Estas relecturas no muestran cargador ni mueven el foco. Si una falla, su pestaña muestra al abrirla un aviso con `Reintentar`, sin perder lo escrito.

---

## 6. Responsive y accesibilidad

Rige #15299 §5 y §6: barra fija arriba, celdas de Valor apiladas en tarjetas, `RotuloMovil` en columnas con filtro, encabezados con `max-lg:hidden`, `Limpiar filtros` visible y vacío por filtro visible a 1440 px. Además:

- En tarjetas, el título de Tarifas es la clase y el tramo va debajo con su rótulo. En Tramos, el título es el código.
- `Desde` y `Hasta` van en dos columnas desde 640 px y en una por debajo. Se agrupan en un `fieldset` con `legend` `Límites`.
- `Sin tope` es una casilla con etiqueta pulsable de 40 px de alto. Al marcarla se anuncia que `Hasta` no aplica mediante texto asociado.
- El asterisco se explica arriba: `Los campos con * son obligatorios.`
- `RowActions` conserva 40 px de zona pulsable.

---

## 7. Archivos

**Crear**

- `frontend/app/admin/plataforma/tarifas-soat/page.tsx`. Lee `useSearchParams`, así que el contenido va dentro de `Suspense`.
- `frontend/components/admin/plataforma/tarifas-soat/`: `TarifasSoatConsole`, `TarifasTab`, `TramosTab`, `TramoFormModal`, `EstadoTramoModal`, `tramos-ui.ts` (rango y lectura de cilindraje) y sus pruebas.
- `frontend/lib/api/admin-plataforma-tarifas-soat.ts`.

**Modificar:** `tramitesNav.ts` y `clases-tarifario-dock.test.ts` (§2).

**Reutilizar:** las piezas de `montos-anuales/`, `CampoPesos`, `interpretarPesos`, `SectionTabs`, `CreateButton`, `RowActions`, las clases de `clases-tarifario-ui.ts` y los componentes de tabla de #15299 §7.

`EstadoTramoModal` es propio porque `ConfirmarEstadoModal` tiene fijos los textos de clases y mapeos. No se reutiliza el `TarifasTab` de Persona Natural. No se toca `packages/ui` ni `packages/shell`.

---

## 8. Criterios verificables

**Acceso**

- **A-1.** Super Admin entra por el dock, justo después de `Clases de tarifario`, y por URL.
- **A-2.** Otro rol no ve la entrada; por URL no accede y no se llama a ninguna API de SOAT.
- **A-3.** Un gestor recibe 403 en todas las rutas de tramos y tarifas.

**Tarifas**

- **A-4.** Con tramos y un año sin valores se ven el aviso y todas las combinaciones activas, vacías y editables.
- **A-5.** Guardar varias celdas hace **un** `PUT` solo con las cambiadas y persiste al recargar.
- **A-6.** `0` se rechaza con su texto, no se envía y no se convierte en vacío. `1` se acepta.
- **A-7.** Vaciar un valor guardado envía `amountCop: null` y antes lo advierte.
- **A-8.** Cada columna tiene filtro; `Sin valor` lista lo que falta.
- **A-9.** Una celda inválida en otra página o bajo un filtro impide guardar todo, se lleva el foco y conserva las demás.
- **A-10.** Un 409 conserva lo escrito; `Recargar` muestra los valores actuales donde chocan.
- **A-11.** Cambiar de año o salir con cambios pregunta; cambiar de pestaña conserva lo escrito y la pestaña indica cuántos faltan por guardar.
- **A-12.** Sin años, sin tramos, con todos los tramos inactivos y sin clases activas se ven textos distintos, cada uno con su salida.
- **A-13.** `Ir a Tramos` cambia de pestaña y enfoca `Nuevo tramo`.
- **A-14.** Un valor con clase o tramo inactivo se ve y solo se puede retirar.

**Tramos**

- **A-15.** Crear un tramo con límites y otro sin tope los muestra con su rango correcto.
- **A-16.** `Hasta` vacío sin marcar `Sin tope` no se envía.
- **A-17.** Un límite con puntos, comas, signos, letras o más de 5 dígitos se rechaza sin alterar lo escrito.
- **A-18.** Un tramo traslapado muestra su texto, conserva el formulario y, si se reconoce, nombra el otro tramo. Un hueco entre tramos se permite.
- **A-19.** Un código repetido, también de un tramo inactivo, muestra su error junto al campo.
- **A-20.** Un tramo con tarifas deja editar el nombre, pero no los límites.
- **A-21.** Un 409 al editar un tramo conserva lo escrito y permite recargar sin cerrar el modal.
- **A-22.** Inactivar y reactivar piden confirmación; inactivar avisa si se perderán valores sin guardar.
- **A-23.** Crear o inactivar un tramo se refleja en Tarifas sin recargar la página ni perder los demás borradores.
- **A-24.** No hay ninguna acción de borrar.

**Generales**

- **A-25.** La pantalla no contiene cortes ni montos sugeridos en `placeholder`, ayudas, avisos ni errores.
- **A-26.** Cada código de §4.4 y §5.4 muestra su texto; `actor_requerido` usa el unificado.
- **A-27.** El foco nunca queda en `body` tras guardar, fallar, cerrar, recargar, inactivar o limpiar filtros.
- **A-28.** Cada pestaña cubre cargando, vacío, error y lleno por su cuenta; si una falla, la otra sigue usable.
- **A-29.** En 375 px, `Guardar` y los errores están a la vista, en la página y en los modales.
- **A-30.** Por debajo de 1024 px cada dato conserva su rótulo y ningún embudo oculto recibe el Tab; a 1440 px el vacío por filtro se ve sin desplazar.
- **A-31.** Sin infracciones serias o críticas de axe en claro y oscuro, y sin desborde a 375, 768 y 1440 px.
- **A-32.** Las tarifas de Persona Natural no cambian.

**E2E sugeridos** (los define el qa-agent): sin tramos, crear tramos y cargar tarifas (A-4, A-5, A-13, A-15); traslape, código repetido y tramo con tarifas (A-18 a A-20); inactivar con valores sin guardar (A-22, A-23); dos sesiones en tarifas y en un tramo (A-10, A-21); inválida en otra página (A-9); gestor por URL y API (A-2, A-3); 375 px, teclado y axe (A-27, A-29 a A-31).

## 9. AC → criterios

| AC | Criterios |
|---|---|
| AC1 · elige un año y mantiene tramos y tarifas | A-1, A-5 a A-7, A-9 a A-11, A-13 a A-27, A-29 |
| AC1 · tabla con filtros por columna | A-8, A-30 |
| AC1 · un año nuevo se muestra vacío | A-4, A-25 |
| AC1 · vacío, carga, error y lleno | A-4, A-12, A-28, A-31 |
| AC2 · quien consulta no puede abrir ni guardar | A-2, A-3 |
| No regresión | A-32 |
