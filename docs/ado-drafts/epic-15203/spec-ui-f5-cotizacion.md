# Spec UI — F5 · Cotización del trámite (#15307, #15308, #15309)

**Fecha:** 2026-12-29
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15307 Resumen del wizard · #15308 detalle · #15309 indicador de venta · Feature #15285 · Épica #15203
**Depende de:** #15305 y #15306 (POST y GET de `/quote`). #15309 no depende de ellas.

**Fuente de diseño usada:** heredada (`flit-design-guardian`, `@flit/ui`) y, en el detalle, la skill `flit-detalle-tramite`. `docs/suite/design-system.md` no está aprobado.
**Mandan sobre esta spec, en este orden:** `ac-f5-f6-f7.md`, `decisiones.md`, `security-previa-f5-f7.md`, `contrato-f5-f7.md` y `contrato-f3-f4.md` §4 con sus enmiendas.
**Código de referencia:** `feature/AB-15203-cotizacion-tramite` @ 680286288. Los números de línea pueden moverse.

---

## 1. Alcance

Quien tramita ve cuánto cuesta el trámite, de dónde sale cada valor y qué no se pudo calcular. En borrador puede cotizar o recotizar. Quien solo consulta ve el resultado y ningún control.

**Fuera:** digitar el total o cualquier rubro, cambiar la venta, bloquear la radicación, tocar casillas u overlay del FUR, cargar tarifarios. La conciliación la registra #15313 (`spec-ui-f7-conciliacion.md`); aquí solo se lee la vigente.

---

## 2. Dónde se inserta

```
Wizard · paso Resumen (key `fur`) · FirmaFurStep.tsx
├─ … resumen, prenda, documentos
├─ <ExpedienteVisor>                       (~:856)
├─ <CotizacionTramitePanel>                NUEVO
└─ cronología, solo en borrador            (~:878)

Detalle · TramiteDetalleModal.tsx
└─ DetalleStepper: … · Cotización (nueva) · Expediente
   └─ panel `cotizacion`: un solo contenedor `flex flex-col gap-4`
      ├─ <TramiteDetalleCotizacion>
      └─ <TramiteDetalleConciliacion>      lo agrega #15313

Wizard · Datos comerciales · CommercialForm.tsx
└─ aviso bajo «Valor de venta»             #15309
```

- **Wizard:** `WizardAccordion` con título `Cotización`, `level="h3"`, `defaultOpen` y `keepMounted`. Recibe `instanceId`, `detail.status` (mientras carga, o si no carga, el estado que ya conoce el asistente), la familia y `useWizardReadOnly()`. No va dentro de `MatriculaResumen`: sus celdas se confundirían con datos del FUR. No se toca `onBeforeGenerateConsolidado`.
- **Detalle:** `SeccionId` gana `cotizacion`. Va en las tres familias de `PASOS_POR_MODALIDAD` (`:93`), antes de `expediente`, con el icono de pago existente. No va en `comercial`, que solo existe en Traspaso.
  - `[&>*]:h-full` del panel (~`:991`) debe afectar solo al contenedor. Las dos tarjetas conservan su altura natural.
  - `pasosStepper` (`:509`) marca como hechos todos los pasos salvo el último. `cotizacion` va con `completo: false`: el modal no sabe si hay cotización, y un check verde diría que sí.
  - Con seis pasos, el ancho mínimo del stepper pasa de 760 a 900 px y la pestaña activa se desplaza a la vista, solo en horizontal. Los rótulos del stepper pueden ocupar dos líneas; nunca se superponen.

---

## 3. Componente compartido `CotizacionResultado`

Presentación pura para #15307, #15308 y #15311. No llama a la API, no recalcula el total y no conoce permisos.

| Prop | Uso |
|---|---|
| `resultado` | Campos comunes de `QuoteDto` y `QuoteSimulationDto`. **`fines` es opcional** (CG-4) y `reconciliation` también |
| `contexto` | `tramite` o `simulacion`. En simulación no hay línea de conciliación |
| `nivelTitulo` | 4 en el wizard, 5 en el detalle, 3 en el simulador |
| `procedureTypeId` | Opcional. Identifica la fila del trámite en la matriz |

### 3.1 Orden de lectura

1. **Avisos:** comparendos y venta menor al avalúo.
2. **Total**, con su línea de estimación y el aviso de impuesto.
3. **Costo del trámite:** organismo, retención, servicio FLIT.
4. **Para poder hacer el trámite:** SOAT, comparendos.
5. **Vehículo y fecha:** clases, organismo, año, venta y avalúo usados.
6. **Tarifas del organismo** (matriz).
7. **Otros cobros informados.**

El total va primero porque es la pregunta del usuario. Los avisos van antes porque cambian cómo se lee.

### 3.2 Rubros

Cada rubro es una fila con nombre, valor a la derecha y, debajo, fuente y notas. No es una tabla: así se lee igual a 375 px.

| `concept` | Nombre en pantalla |
|---|---|
| `organism` | `Organismo de tránsito` |
| `retention` | `Retención en la fuente (1 %)` |
| `flit_service` | `Servicio FLIT` |
| `soat` | `Renovación del SOAT` |
| `fines` | `Comparendos` |
| otro | El `label` recibido |

| `status` | Valor | Debajo |
|---|---|---|
| `calculated` | COP con `formatCOP` y cifras tabulares. Un cero real se lee `$ 0` | `Fuente: {source}` y `warning`, si llega |
| `unavailable` | `No disponible`, con icono de alerta | Motivo (§6.1) y `Fuente: {source}` |
| `not_applicable` | `No aplica`, en texto secundario | Motivo (§6.1) y `Fuente: {source}` |

- `No disponible` no es rojo ni un cero: es un dato que falta. Usa el tono de advertencia.
- **Desglose del organismo:** si `organismBreakdown` trae más de un concepto, un botón `Ver desglose` / `Ocultar desglose` con `aria-expanded` abre la lista. Un importe `null` se lee `—`, con `Sin valor` para lectores.
- `warning` y los conceptos del tarifario se pintan como texto de React, nunca como HTML (SG-18).

### 3.3 Total

| Situación | Texto |
|---|---|
| Etiqueta | `Total estimado` |
| Todos los rubros con valor o sin aplicar | Solo la cifra |
| Algún rubro No disponible | Debajo: `No incluye: {rubros}. Falta el valor de {ese rubro / esos rubros}.` |
| Ningún rubro calculado | La cifra se reemplaza por `No disponible` y se lee: `No se pudo calcular ningún valor.` |
| Sin conciliar | `Estimación hasta conciliar.` |
| Conciliación comparable | `La conciliación cubre lo que cobra el organismo, no el total.` |
| Conciliación no comparable | `Estimación hasta conciliar.` y `La última conciliación corresponde a una cotización anterior.` |
| Impuesto (`taxOrSemaforizacionNotice`) | `Este organismo cobra impuesto / semaforización. Según las vigencias de impuesto pendientes, el total puede ser mayor. Se recomienda estar al día para garantizar la totalidad.` |

- La etiqueta sigue siendo `Total estimado` tras conciliar: la conciliación no cubre el total, que nunca se reemplaza por la factura.
- El aviso de impuesto es un `InlineAlert` informativo justo bajo el total, sin cifra. Si el organismo no cobra impuesto, no aparece nada.
- **Conciliación comparable, en el rubro organismo:** `Factura {valor}. Diferencia {valor}.` La diferencia lleva signo (`+` si la factura cobró más, `−` si menos). Si no es comparable, no se muestra la diferencia.

### 3.4 Comparendos

- **Aviso** si `hasFines`: `Hay comparendos pendientes. El trámite no procede hasta pagarlos.` Tono de advertencia. No deshabilita ningún botón.
- **Por fuente**, bajo el rubro: `{Vehículo | Comprador | Vendedor}: {resultado}`.

| Fuente | Texto del resultado |
|---|---|
| `answered`, cantidad 0 | `sin comparendos` |
| `answered`, cantidad n | `1 comparendo por {valor}` / `{n} comparendos por {valor}` |
| `answered`, `amountCop` null | `1 comparendo sin valor informado` / `{n} comparendos; hay valores sin informar` |
| `answered`, `count` null | `hay comparendos, sin cantidad ni valor informados` |
| `failed` | `no se pudo consultar` |
| `failed` por `consulta_simulada` | `la consulta es de prueba y no se usa para cotizar` |
| `not_applicable` | `no aplica` |
| `not_requested` (solo simulación) | `no se indicó su documento` |

- En el trámite y en la simulación, cantidad y valor salen de `count` y `amountCop` de cada fuente. `fines` solo alimenta la lista de números.
- **En el trámite**, un botón `Ver números de comparendo` / `Ocultar números de comparendo`, cerrado al entrar, abre la lista `{número} · {valor}`. Sin número: `Sin número`. Sin valor: `Valor sin informar`.
- **En la simulación**, sin `fines` no existe el botón.
- Si el rubro quedó No disponible pero hay comparendos encontrados, se muestran con la nota `Estos comparendos no se sumaron al total.`
- Si el rubro se calculó y las fuentes suman más que él, o a una fuente con comparendos le falta el valor: `Un mismo comparendo puede aparecer en varias consultas. En el total se cuenta una sola vez.` Las dos notas son excluyentes.

### 3.5 Vehículo y fecha

`ListaDefinicion` de dos columnas desde 768 px:

| Término | Valor | Si es null |
|---|---|---|
| `Clase en el RUNT` | `runtClass` | `Sin dato` |
| `Clase para tarifas` | `canonicalClass.name` | `Sin equivalencia` |
| `Organismo` | `transitOffice.name` | `Sin identificar` |
| `Año de tarifas` | `tariffYear` | `Sin dato` |
| `Venta usada` | `saleCop` | `Sin dato` |
| `Avalúo Fasecolda` | `appraisalCop` | `Sin dato` |
| `Cotizado el` (simulación: `Simulado el`) | `formatFechaHora` | — |

`Venta usada` y `Avalúo Fasecolda` solo aparecen si la retención es `calculated` o `unavailable`, o si hay valor. Con `saleBelowAppraisal`, en los avisos: `El valor de venta es menor al avalúo sugerido (Fasecolda).`

### 3.6 Matriz trámite × clase

Título: `Tarifas de {organismo} · {año}`. Ayuda: `Valor que cobra el organismo por trámite y clase de vehículo.` Los valores son pesos. Está siempre desplegada: los AC piden verla.

| Situación | Texto |
|---|---|
| `matrix: null` | `No hay tarifas de {organismo} para {año}.` |
| `matrix: null` y organismo null | `No se identificó el organismo, así que no hay tarifas para mostrar.` |
| `matrix: null` y año null | `No hay tarifas de {organismo} para mostrar.` |
| Hay matriz, ninguna celda usada | Sobre la tabla: `Ninguna de estas tarifas se usó en la cotización.` |
| Celda omitida | `—`; para lectores, `Sin tarifa` |

**Desde 1024 px, tabla:**
- `<table>` con `<caption>` oculto, `th scope="col"` por clase y `th scope="row"` por trámite.
- Primera columna fija, de 220 a 280 px, con fondo opaco. Encabezado fijo. Alto máximo 420 px.
- El desplazamiento ocurre dentro del contenedor, nunca en el modal ni en la página. El contenedor es `role="region"`, `tabIndex=0`, con nombre `Tarifas por trámite y clase; se puede desplazar`.
- **Celda usada:** fondo de selección, borde y el texto `Usada`. Al mostrarse, el contenedor se desplaza hasta ella sin mover el foco ni la página.

**Por debajo de 1024 px, sin rejilla:**
- Un selector `Clase de vehículo` con todas las clases de `matrix.classes`. Empieza en la clase cotizada; si no está, en la primera. La cotizada se lee `{clase} (la de este vehículo)`.
- Primero, destacada, la fila del trámite: la de la celda usada o, si no hay, la de `procedureTypeId`.
- Debajo, un botón `Ver los demás trámites ({n})` abre la lista `{trámite} · {valor}`. Si no se conoce la fila del trámite, la lista va abierta y sin botón.
- Al cambiar de clase, `Usada` aparece solo si la celda visible es la usada.

Solo una de las dos vistas queda en el árbol de accesibilidad (`display: none` en la otra). Sus ids son distintos.

### 3.7 Otros cobros informados

Si `additionalCharges` está vacío, no aparece el bloque. Si no:
- Título `Otros cobros del organismo` y, siempre visible, `Otros cobros informados por el organismo. No se suman al total.`
- Un botón `Ver cobros ({n})` / `Ocultar cobros`, cerrado al entrar, con `aria-expanded`. No se usa `TarjetaPlegable`: su título llega a nivel 4 y el detalle necesita 5. Cada cobro: nombre, valor y `proceduresText` si llega.

| `applies` · `valueType` | Valor |
|---|---|
| `NO_APLICA` | `No aplica` |
| `POR_CONFIRMAR` | El valor, si llega, y `Por confirmar si aplica` |
| `FIJO` | `{COP}` |
| `POR_ANIO` | `{COP} por año` |
| `PORCENTAJE_AVALUO` | `{tasa} % del avalúo` |
| `SEGUN_LIQUIDACION` | `Según liquidación` |
| Importe o tasa null | `Valor por confirmar` |

`valorCobro` y `textoTasa` de `columnas-cobros.tsx` (`carril/15203-fe-f`) ya resuelven casi todo. Ampliar su tipo de entrada a un subconjunto; no copiar la función.

---

## 4. Lectura y cotización: `useCotizacionTramite`

### 4.1 Reglas

1. **Abrir nunca cotiza** (SG-17). Al montar solo hay GET.
2. **El vacío solo sale con `cotizacion_no_encontrada`** (CG-5). `tramite_no_encontrado`, 403, 5xx, red o un 404 sin código muestran error, sin `Cotizar` ni «no tiene cotización».
3. La clave es `tenantId` + `instanceId`. Una respuesta de otra clave se descarta: ni datos, ni avisos, ni foco.
4. El POST envía `currentQuoteId` de la vigente o `null`. **No usa `withRetry`**: un reintento automático pagaría otra consulta.
5. `tenantId` se reenvía en GET y POST.
6. Si cambia el estado del trámite, se vuelve a leer.

### 4.2 Quién ve los botones

`Cotizar` o `Recotizar` aparece solo si se cumple **todo**:
- estado `borrador`;
- sin `readOnly` ni `consultaMode`;
- `useFamilyAccess().canCreate(familia)`;
- con cotización, además, `canRequote`.

**El tercer punto es necesario:** `TramitesTable` solo abre el detalle en `readOnly` si el trámite es de otra empresa (`:2019`). Sin él, quien solo tiene «Ver» vería el botón en un borrador propio, contra SG-16.

### 4.3 Espera de hasta 50 s

| Momento | Qué se ve |
|---|---|
| Al pulsar | El botón pasa a `Cotizando…` con `cargando`: conserva el foco y lleva `aria-disabled`. Bajo él, `role="status"`: `Consultando RUNT, avalúo y comparendos. Puede tardar hasta un minuto.` |
| A los 25 s | Se agrega: `Sigue en proceso. No cierres esta ventana.` |
| Con cotización anterior | Sigue visible, con la nota `Esta es la cotización anterior.` No se atenúa el texto |
| Primera vez | El vacío da paso al esqueleto de rubros |
| Al terminar | Resultado nuevo, `Cotización actualizada.` en `role="status"` y foco en el título del resultado, solo si el foco seguía en el botón |

No hay barra de avance ni porcentaje: el servidor no informa progreso.

**Doble envío:** una referencia síncrona bloquea el segundo clic antes del nuevo render. Además, un registro en memoria por clave guarda la petición en curso. Si el usuario cambia de sección o cierra el modal, la petición **no se aborta**; al volver, la pantalla se une a esa petición y muestra la espera, sin otro POST. El registro se borra al terminar y no guarda datos en el navegador.

**Respuesta perdida** (red, 502 o 504): el botón sigue bloqueado mientras se hace un GET.
- Si el id cambió, se muestra la nueva como éxito.
- Si no, aviso `No recibimos la respuesta. La cotización no cambió.` y el botón vuelve.
- Si el GET también falla: `No pudimos comprobar si la cotización se guardó.` con `Comprobar de nuevo`, que hace GET.

---

## 5. Estados

| Estado | Resumen y detalle |
|---|---|
| **Cargando** | `SeccionCargando` con etiqueta `Cargando la cotización` |
| **Vacío, puede cotizar** | `Este trámite todavía no tiene cotización.` y `Consulta el RUNT, el avalúo y los comparendos para calcular el costo.` Botón `Cotizar` |
| **Vacío, no puede** | `Este trámite no tiene cotización.` Sin botón |
| **Error de lectura** | Mensaje de §6.3 y `Reintentar`, que hace GET. Sin `Cotizar` |
| **Lleno** | §3. En borrador y con permiso, `Recotizar` y la ayuda `Si cambias los datos del trámite, vuelve a cotizar.` |
| **Error al cotizar** | Aviso junto al botón; vuelve el estado anterior, lleno o vacío |
| **Trámite de empresa hija** (`consultaMode`) | `COPY_SECCION_FUERA_DE_ALCANCE`, sin llamada ni reintento, como `TramiteDetalleComercial` |

---

## 6. Literales de códigos

Todos viven en `cotizacion-textos.ts`. Nunca se muestra el código ni el cuerpo del servidor.

### 6.1 Motivos de los rubros

| `reasonCode` | Texto |
|---|---|
| `clase_runt_ausente` | `El RUNT no informó la clase del vehículo.` |
| `clase_sin_mapeo` | `La clase del vehículo no tiene equivalencia en las tarifas.` |
| `organismo_no_identificado` | `No se identificó el organismo de tránsito.` |
| `organismo_no_habilitado` (sim.) | `El organismo del vehículo no está habilitado para esta gestora.` |
| `anio_sin_tarifario` | `No hay tarifas para este año.` |
| `tarifa_organismo_no_encontrada` | `El organismo no tiene tarifa para este trámite y esta clase.` |
| `no_es_traspaso` | `Solo aplica en traspasos.` |
| `sin_vendedor` | `El trámite no tiene vendedor registrado.` |
| `vendedor_juridico` | `El vendedor es persona jurídica.` |
| `avaluo_no_disponible` | `No se obtuvo el avalúo de Fasecolda.` |
| `venta_no_registrada` | `Falta el valor de venta.` |
| `vendedor_no_informado` (sim.) | `No se indicó si el vendedor es persona natural o jurídica.` |
| `servicio_flit_sin_tarifa` | `No hay tarifa del servicio FLIT para este trámite y año.` |
| `soat_vigente` | `El SOAT está vigente.` |
| `soat_sin_vigencia` | `El RUNT no informó la vigencia del SOAT.` |
| `cilindraje_no_disponible` | `El RUNT no informó el cilindraje.` |
| `cilindraje_sin_tramo` | `El cilindraje no corresponde a ningún tramo de tarifas SOAT.` |
| `soat_sin_tarifa` | `No hay tarifa SOAT para esta clase y cilindraje.` |
| `sin_comparendos` | `No hay comparendos pendientes.` |
| `comparendos_inhabilitados` | `La consulta de comparendos no está habilitada.` |
| `sin_placa` | `El vehículo no tiene placa para consultar comparendos.` |
| `comparendos_consulta_fallida` | `No se pudo completar la consulta de comparendos.` |
| `comparendo_sin_valor` | `Hay comparendos sin valor informado.` |
| `consulta_simulada` | `La consulta es de prueba y no se usa para cotizar.` |
| `documento_no_informado` (sim.) | `Falta un documento para completar la consulta de comparendos.` |
| Desconocido o null | Solo `No disponible` o `No aplica` |

Con `sin_comparendos` el valor se lee `No aplica`, como fija el contrato.

### 6.2 Errores al cotizar

| HTTP · código | Texto | Después |
|---|---|---|
| 401 `actor_requerido` | `No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.` | — |
| 401 otro | `Tu sesión expiró. Vuelve a iniciar sesión.` | — |
| 403 | `No tienes permiso para cotizar este trámite.` | Se retira el botón y el foco pasa al aviso |
| 400 | `No pudimos identificar la empresa del trámite. Cierra y vuelve a abrirlo.` | — |
| 404 `tramite_no_encontrado` | `No encontramos este trámite.` | Se retira el botón |
| 409 `cotizacion_solo_borrador` | `El trámite ya no está en borrador. No se puede cotizar.` | GET y se retira el botón |
| 409 `conflicto_concurrencia` | `Algo cambió en el trámite o en su cotización mientras tanto. Revisa los datos antes de cotizar de nuevo.` | GET automático. Si falla: `La cotización cambió, pero no pudimos cargarla.` y `Reintentar` |
| 409 `cotizacion_en_curso` | `Ya hay una cotización en curso para este trámite. Espera un momento.` | `Actualizar`, que hace GET |
| 422 `vehiculo_no_consultable` | `No hay placa o VIN para consultar el vehículo.` | — |
| 422 `vehiculo_no_encontrado` | `El vehículo no aparece en el RUNT. No se puede cotizar.` | — |
| 422 `cotizacion_no_aplica` | `Este trámite no se cotiza.` | — |
| 422 `total_fuera_de_rango` | `El total supera el máximo permitido. Revisa el valor de venta.` | — |
| 429 `limite_cotizaciones` con espera | `Llegaste al límite de cotizaciones. Inténtalo de nuevo en {n} segundos.` / `en {n} minutos.` | El botón se bloquea ese tiempo |
| 429 sin espera legible | `Llegaste al límite de cotizaciones. Inténtalo más tarde.` | El botón no se bloquea |
| 503 `cotizacion_no_habilitada` | `La cotización aún no está habilitada.` | Tono informativo, sin `Reintentar` |
| 503 `runt_no_disponible` | `El RUNT no respondió. Intenta de nuevo en unos minutos.` | — |
| Otro | `No pudimos cotizar el trámite. Inténtalo de nuevo.` | — |

- Singular en `1 segundo` y `1 minuto`. Desde 60 s se redondea hacia arriba a minutos. La cuenta no se anuncia segundo a segundo.
- Si había cotización, los errores de 422, 429 y 503 agregan: `Se conserva la cotización anterior.`
- El bloqueo dura mientras el bloque siga montado. Al volver, el botón está disponible y, si el límite sigue, el servidor responde 429 con el tiempo restante.
- `cotizacion_no_habilitada` solo afecta al POST: las cotizaciones guardadas se siguen leyendo.

### 6.3 Errores de lectura

| Caso | Texto |
|---|---|
| 403 | `No tienes permiso para ver la cotización de este trámite.` Sin reintento |
| 404 `tramite_no_encontrado` | `No encontramos este trámite.` Sin reintento |
| 400 y 401 | Como en §6.2 |
| 5xx, red u otro | `No pudimos cargar la cotización.` Con `Reintentar` |

---

## 7. Indicador de venta (#15309)

1. `AvaluoComercialCard` gana la prop opcional `onLoaded(data)`. **Cero llamadas nuevas.**
2. `CommercialForm` toma la fuente con `source === "fasecolda"`, `status === "ok"` y valor mayor que cero.
3. Si `valorVenta` es mayor que cero y **menor** que ese avalúo, bajo el campo aparece `El valor de venta es menor al avalúo sugerido`. Si la fuente principal mostrada es otra, agrega ` (Fasecolda)`.

- Contenedor `role="status"` siempre montado, con icono y tono de advertencia. El campo lo referencia en `aria-describedby` y **no** lleva `aria-invalid`: no es un error.
- El texto se actualiza al salir del campo o tras 600 ms sin escribir, para no anunciarlo en cada tecla.
- No cambian `valid`, `submit` ni la venta. Si es igual o mayor, no hay avalúo de Fasecolda o el formulario está en solo lectura, no hay indicador.
- No usar `suggestedValue` guardado: puede corresponder a otra fuente.
- Puede diferir del aviso de la cotización, que usa la venta al cotizar, hasta recotizar.

---

## 8. Responsive

| Ancho | Comportamiento |
|---|---|
| **375 px** | Una columna. Nombre del rubro y valor en la misma línea; si no caben, el valor baja, a la derecha. `Cotizar` a todo el ancho. Matriz con selector (§3.6). Los botones de los avisos van dentro del cuerpo, no en `action` |
| **768 px** | Los dos grupos de rubros, uno bajo otro. Datos del vehículo en dos columnas. Matriz con selector |
| **1440 px** | Los dos grupos de rubros en dos columnas, si el contenedor supera 900 px. Matriz en tabla |

Sin desplazamiento horizontal de página ni de modal en ningún ancho. El stepper se desplaza dentro de su propio contenedor. Textos largos: `max-lg:[overflow-wrap:anywhere] lg:[overflow-wrap:break-word]`.

## 9. Accesibilidad

- Cada grupo de rubros es una lista con título. Cada rubro se lee nombre, valor, motivo, fuente.
- `No disponible`, `Usada` y los avisos se entienden sin color. Contraste mínimo 4.5:1 en claro y oscuro; texto mínimo 12 px.
- Cada error se anuncia una sola vez. Si responde a una acción del usuario (cotizar, reintentar, comprobar), con `role="alert"`; si sale al abrir o al releer, con `role="status"`. `cotizacion_no_habilitada` usa siempre `role="status"`. `InlineAlert` con `vivo` no se envuelve en otro anuncio.
- El foco nunca cae en `body`: si desaparece el botón, pasa al aviso o al título del bloque (`tabIndex=-1`).
- Un aviso de error fuera de la vista se desplaza a la vista, respetando `prefers-reduced-motion`.
- Botones y pestañas con área táctil de al menos 44 px de alto en móvil.

---

## 10. Archivos

**Crear (en `frontend/`):**
- `lib/api/tramites-cotizacion.ts`
- `components/cotizacion/CotizacionResultado.tsx`, `MatrizTarifas.tsx`, `cotizacion-textos.ts`, `useCotizacionTramite.ts`
- `components/operacion/CotizacionTramitePanel.tsx`
- `components/operacion/detalle/TramiteDetalleCotizacion.tsx`

**Modificar:** `FirmaFurStep.tsx`, `TramiteDetalleModal.tsx`, `detalle/DetalleStepper.tsx`, `AvaluoComercialCard.tsx`, `CommercialForm.tsx` (todos en `components/operacion/`) y el tipo de entrada de `columnas-cobros.tsx`.

**Reutilizar:** `WizardAccordion`, `TarjetaDetalle`, `SeccionCargando`, `SeccionError`, `SeccionVacia`, `InlineAlert`, `Button`, `ListaDefinicion`, `formatCOP`, `formatFechaHora`, `useFamilyAccess`, `tenantHeader`, `TramitesApiError`.

**No usar:** `withRetry` en el POST, `DataTable` para la matriz (sus tarjetas móviles repetirían todas las clases por trámite), colores sueltos.

**Componentes nuevos, por qué:** `CotizacionResultado` sirve a tres pantallas; `MatrizTarifas` se separa por su doble vista. Ninguno va en `packages/ui`: dependen del dominio.

---

## 11. Criterios verificables

**Componente**
- **A-1.** Se ven los dos grupos, los cinco rubros en orden y un único total igual a `totalCop`, aunque los rubros no sumen eso.
- **A-2.** Cada `reasonCode` de §6.1 muestra su texto; uno desconocido, solo `No disponible` o `No aplica`.
- **A-3.** Un rubro No disponible aparece en `No incluye:` y nunca como `$ 0`.
- **A-4.** Cada rubro muestra su fuente.
- **A-5.** Clases null se leen `Sin dato` y `Sin equivalencia`.
- **A-6.** La celda usada tiene fondo **y** `Usada`; hay como máximo una.
- **A-7.** Matriz null, sin organismo y sin celda usada muestran cada una su texto.
- **A-8.** Por debajo de 1024 px hay selector con la clase cotizada y primero la fila del trámite; no hay rejilla.
- **A-9.** El aviso de impuesto aparece solo con la marca y no cambia el total.
- **A-10.** Con comparendos aparece la advertencia y radicar sigue habilitado.
- **A-11.** Los números de comparendo no están en el DOM hasta desplegarlos. Sin `fines`, el componente funciona y no hay botón.
- **A-12.** Los cobros informados muestran `No se suman al total` aun plegados.
- **A-13.** `reconciliation` null, comparable y no comparable muestran los textos de §3.3; el total no cambia.
- **A-14.** `<img onerror=…>` en un concepto se lee como texto.

**Lectura y cotización**
- **A-15.** Abrir el Resumen y el detalle hace cero POST.
- **A-16.** Solo `cotizacion_no_encontrada` da el vacío. 404 de trámite, 404 sin código, 403 y 500 dan error sin `Cotizar`.
- **A-17.** Dos clics seguidos hacen un POST.
- **A-18.** Salir de la sección durante la espera y volver muestra la espera, sin otro POST.
- **A-19.** Una respuesta lenta del trámite A no aparece en B, ni con el mismo trámite y otro `tenantId`.
- **A-20.** Cada código de §6.2 muestra su texto; con cotización previa, esta sigue en pantalla.
- **A-21.** 409 `conflicto_concurrencia` hace un GET y muestra la vigente.
- **A-22.** Un 504 hace un GET antes de liberar el botón y nunca repite el POST.
- **A-23.** 503 `cotizacion_no_habilitada` muestra su texto y la cotización guardada sigue visible.
- **A-24.** El botón no aparece fuera de borrador, en solo lectura, en `consultaMode` ni sin permiso de crear en la familia.
- **A-25.** `consultaMode` hace cero llamadas.
- **A-26.** GET y POST llevan el `tenantId` del modal.

**Ubicación**
- **A-27.** En el Resumen, el bloque va tras `ExpedienteVisor` y fuera de `MatriculaResumen`. Ningún test del FUR cambia.
- **A-28.** `Cotización` está en las tres familias, antes de Expediente, y sin check verde.
- **A-29.** No hay ningún campo para escribir el total ni el valor del organismo.

**Indicador de venta**
- **A-30.** Venta menor: aparece el texto y se puede guardar. Igual o mayor: no aparece.
- **A-31.** Con otra fuente principal, el texto dice `(Fasecolda)`. Sin Fasecolda, no hay indicador.
- **A-32.** Abrir Datos comerciales hace una sola llamada de avalúo.
- **A-33.** Cotizar y recotizar no cambian la venta guardada.

**Transversal**
- **A-34.** A 375, 768 y 1440 px no hay desplazamiento horizontal de página ni de modal.
- **A-35.** Tras cotizar, fallar o perder el botón, el foco no está en `body`.
- **A-36.** Cada error se anuncia una sola vez.

## 12. E2E sugeridos

1. Traspaso en borrador: abrir el Resumen (vacío), cotizar, ver total y celda usada, abrir el detalle y ver lo mismo.
2. Recotizar con RUNT caído: aviso y cotización anterior intacta.
3. Usuario de consulta: ve la cotización y ningún botón.
4. 375 px: cambiar de clase en la matriz.

## 13. AC → criterios

| AC | Criterios |
|---|---|
| #15307 AC1 | A-1 a A-10, A-12, A-15 a A-24, A-27 |
| #15307 AC2 | A-9, A-24, A-29 |
| #15308 AC1 | A-1 a A-7, A-13, A-24, A-28 |
| #15308 AC2 | A-3, A-16 |
| #15309 AC1 | A-30, A-31 |
| #15309 AC2 | A-30, A-32, A-33 |
| CG-1, CG-4, CG-5 | A-23, A-11, A-16 |
| SG-16, SG-17, SG-18 | A-24 a A-26, A-15 y A-19, A-14 |

## 14. Enmiendas propuestas al contrato

| # | Propuesta | Mientras tanto |
|---|---|---|
| **EU-1** | El cuerpo del 429 agrega `retryAfterSeconds`. El backend no expone `Retry-After` por CORS (no hay `WithExposedHeaders`), así que el navegador no lo lee si la API está en otro origen. Precedente: `lib/api/domain-client.ts:77` | Se lee la cabecera y luego el cuerpo; si faltan, texto sin tiempo |
| **EU-2** | `finesSources` de `QuoteDto` también trae `count` y `amountCop`, como en la simulación | La UI agrupa `fines` por fuente |
| **EU-3** | Fijar los textos de `warning`: `Consulta de prueba.` y `Esta tarifa está marcada para revisar.` | Se muestra el texto recibido |
| **EU-4** | Aclarar cómo se guarda un comparendo sin valor: el DTO y `comparendo_sin_valor` lo admiten, pero `quote_fines.amount_cop` del DDL 229 es `NOT NULL` | La UI acepta null y muestra `Valor sin informar` |
| **EU-5** | Confirmar que `transitOffice`, `tariffYear`, `saleCop` y `appraisalCop` pueden ser null | La UI lo admite |
