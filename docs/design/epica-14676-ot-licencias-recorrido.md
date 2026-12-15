# Épica #14676 · HU #15067 · Recorrido: el OT carga Licencias de Tránsito en bloque

Estado: propuesta de diseño (solo UX; sin código). Entrega al `frontend-agent`, al `qa-agent` y a `flit-design-guardian`.
Lo decidido por el usuario no se reabre: el OT solo adjunta (no aprueba ni cambia el estado), solo LT, solo PDF hasta 20 MB, sin Quipux, lo dudoso llega desmarcado, el OCR caído no bloquea.

## 1. Actor y objetivo

Funcionario del Organismo de Tránsito (OT). Quiere adjuntar a muchos trámites ya Entregados o Aprobados su Licencia de Tránsito (LT) sin abrir trámite por trámite, y estar seguro de que cada LT quedó en el vehículo correcto.

## 2. Qué se reutiliza y qué cambia

| Pieza | Existe en | Decisión |
|---|---|---|
| Barra de selección de la bandeja OT (`BarraSeleccionLote`, hijos por `children`; hoy lleva «Descargar ZIP» / `BotonDescargaMaestrosOt`) | `components/operacion/BarraSeleccionLote.tsx`, usada en `ClientProceduresSection.tsx` ~L1863 | **Tal cual.** El botón nuevo entra por `children`, junto a «Descargar ZIP». Se reutiliza la misma selección (`lote.modelo`). No se reintroduce el botón «Cargar documentos» de subsanación. |
| Botón + ventana (`BotonCargarDocumentos`, `CargaDocumentosModal`) | `components/operacion/` | **Mismo esqueleto, variante «licencias»:** título, texto y reglas de elegibilidad propios; sin pestañas ni selector de tipo. |
| `ZonaSueltaTramite` (zona por fila) | `carga-documentos/` | **No se usa.** Se recomienda una sola zona general (ver §7). Se reutiliza su estilo (borde punteado, chips con «Quitar», errores por archivo con `role="alert"`, input oculto con teclado). |
| `PestanaZip`, plantilla zip | `carga-documentos/` | **No se usa** (ver §7). |
| Tarjeta flotante «Carga de documentos» (Revisar / Descartar), `useMostrarCargaDocumentos`, `VistaAnalizando` | `shared/CargaDocumentosTracker.tsx` | **Tal cual**, con el mismo ciclo (Analizando → Lista para revisar → Adjuntando → Carga terminada). Cambio: el título de la tarjeta dice «Carga de licencias» cuando el lote es de LT. |
| Revisión «Revisa antes de cargar» (`RevisionCargaModal`, `GrupoRevision`, `FilaArchivoRevision`, `ConflictosCarga`, `ChipRevisionCarga`) | `shared/revision-carga/`, `lib/.../revision.ts` | **Tal cual** en estructura, cifras y «Marcar todos». Cambios puntuales (§5): sin select de tipo (siempre LT), select de trámite para «Sin asignar», línea de cotejo placa/VIN, chips nuevos. |
| Resultado «Carga terminada» (`ResultadoCargaModal`) | `shared/` | **Tal cual**, texto por trámite cambia (§5.6). |
| Panel de veredicto de la LT individual (`LtOcrPanel`, `cotejarVehiculo`, `campoOcr`, textos «Parece…», «NO parece…», «OTRO vehículo») | `ClientProceduresSection.tsx` L363-448 | **Misma lógica y mismos textos**, extraídos a un componente compartido y usados dentro de cada fila de la revisión (versión compacta). La modal individual de aprobar sigue igual. |
| Tabla | modelo Trámites (`table-styles`, sin tarjeta blanca) | Lista de trámites de la ventana con las mismas clases. |
| Cargando | `Cargador` / `VehicleLoader` | En todos los estados «cargando». Nunca spinner genérico. |

## 3. Recorrido (5 pasos del usuario)

1. **Bandeja del OT** — marca trámites con las casillas (o «Seleccionar todos (del filtro)»). Aparece «N trámites seleccionados» y el botón **«Cargar licencias»** (icono `nube-subir`) junto a «Descargar ZIP».
2. **Ventana «Cargar licencias»** — suelta los PDF (o «elige archivos») en la zona general. Los archivos quedan como chips. Pulsa **«Analizar licencias»**.
3. **Tarjeta flotante** «Carga de licencias» — «Analizando documentos…»; el OT sigue trabajando. Al terminar: «Lista para revisar» con **Revisar** / **Descartar**.
4. **Ventana «Revisa antes de cargar»** — ve cada archivo con su trámite, el cotejo y su motivo; corrige, marca o desmarca, y pulsa **«Cargar N licencias»**.
5. **Resultado «Carga terminada»** — cuántas se adjuntaron, cuáles quedaron pendientes y por qué. **Cerrar** o **Nueva carga**.

Sin pasos intermedios por trámite: cero selects antes de analizar. Las decisiones solo se piden cuando hay duda (paso 4).

## 4. Paso 2 · Ventana «Cargar licencias»

Modal normal (no lateral). Título: **«Cargar licencias · N trámites»** (singular: «1 trámite»).

Contenido, de arriba abajo:

1. Ayuda en una línea: «Suelta las licencias en PDF (máx. 20 MB). Las asignamos al trámite por el ID, la placa o el VIN del nombre, o por lo que leemos en el documento.»
2. **Zona general de soltado** (única): «Suelta aquí o **elige archivos**» / al arrastrar: «Suéltalos aquí». Acepta varios. Teclado: el botón «elige archivos» abre el selector.
3. Chips de archivos (nombre + icono `archivo` + «Quitar {archivo}» con icono `cerrar`) con contador «N archivos» si hay más de 3. Botón «Añadir» (icono `mas`).
4. Errores por archivo, rojo, `role="alert"`, sin frenar al resto: «{archivo}: solo se admite PDF.» · «{archivo}: pesa más de 20 MB.» · «{archivo}: ya lo añadiste.»
5. **Trámites de la carga** como tabla compacta (modelo Trámites): columnas ID · Placa · VIN · Estado · Licencia. La columna Licencia muestra «Sin licencia» (neutro) o «Ya tiene una» (neutro, con la nota «Solo se reemplaza si tú lo decides al revisar.»). Vista móvil: tarjeta por fila (clases `TABLA_MOVIL_*` ya usadas en la ventana de la compañía). Esta lista sirve para que el OT sepa contra qué se compara; no hay controles por fila.
6. Aviso (si aplica) en `InlineAlert` amarillo: «N trámites no entran: solo se cargan licencias en trámites Entregados o Aprobados.» y, si se pasó de 100: «Entran los primeros 100; el resto quedó marcado en la bandeja.» (mismo tope de la ventana de la compañía).
7. Pie: **«Analizar licencias»** (primario, deshabilitado sin archivos; texto de ayuda `aria-describedby`: «Añade al menos una licencia.») y **«Cancelar»**.

Si el OT intenta cerrar con archivos subidos al servidor sin analizar: confirmación existente («Si sales, se descartan los archivos que subiste. ¿Salir?» / «Seguir aquí»).

Al pulsar «Analizar licencias»: «Enviando tus licencias a analizar…» con `VehicleLoader` y se entrega el lote a la tarjeta flotante (comportamiento actual de la ventana de la compañía). Si ya hay una carga en curso del mismo usuario: «Ya tienes una carga en curso. Termínala antes de empezar otra.» (texto existente `TEXTO_LOTE_ACTIVO`).

### Estados de la ventana

| Estado | Qué se ve |
|---|---|
| Vacío | Zona general vacía + tabla de trámites. «Analizar licencias» deshabilitado. |
| Cargando | «Enviando tus licencias a analizar…» con `Cargador`; controles deshabilitados. |
| Error | Por archivo: texto rojo bajo la zona. Envío: «No se pudo subir los documentos. Revisa tu conexión e inténtalo de nuevo.» con «Reintentar». Demasiados: «Subiste demasiadas licencias para una sola carga. Quita algunas.» |
| Lleno | Chips + tabla + «Analizar licencias» habilitado. |

## 5. Paso 4 · Revisión «Revisa antes de cargar» (variante licencias)

Modal normal, mismo layout validado. Cifras: **Archivos · Para cargar · Por revisar**, «Marcar todos». Botón de pie: **«Cargar N licencias»** (deshabilitado con «Marca al menos una licencia» si ninguna marcada); secundarios «Volver» y «Cancelar la carga».

### 5.1 Agrupación

- Un grupo por trámite (`GrupoRevision`, encabezado: «ID · placa»).
- Grupo final **«Sin asignar»** (reemplaza a «Carpeta sin trámite»): archivos que no cuadraron con ningún trámite. Ayuda del grupo: «No supimos de qué trámite son. Elige el trámite en cada una.»
- Trámites de la carga sin archivo: grupo plegado **«Sin licencia en esta carga (N)»**, lista solo ID · placa. Sirve para que el OT vea qué le falta; no tiene acciones.

### 5.2 Fila de archivo (misma anatomía validada)

- Casilla (44 px de área táctil) · **nombre en línea propia** · debajo: tamaño · «Ver» (icono `ojo`) · chips · línea «Se asignó por…» · motivo (qué hacer) · acción discreta.
- Columna derecha (≥ sm): select **«Asignar a trámite…»** solo si el archivo está «Sin asignar» (o el OT quiere cambiarlo: ver 5.4). No hay select de tipo; la fila no muestra «Tipo:».
- Línea «Se asignó por…» (texto terciario, una sola): «Por el ID en el nombre» · «Por la placa en el nombre» · «Por el VIN en el nombre» · «Por la placa leída en el documento» · «Por el VIN leído en el documento» · «Elegido por ti».

### 5.3 Resultados posibles de cada archivo (chip · marcada · texto)

| Caso | Chip | Marcada | Texto que dice qué hacer |
|---|---|---|---|
| Asignada y el OCR confirma | «Coincide» (éxito) | Sí | (sin texto; el chip lo dice) |
| Asignada por nombre, OCR dice mismo vehículo | «Coincide» | Sí | — |
| OCR caído / sin lectura | «OCR no disponible» (aviso) | Sí | «No pudimos leer el documento: se carga sin validar. Ábrelo con «Ver» si quieres comprobarlo.» |
| OCR apagado | «OCR apagado» (neutro) | Sí | «OCR apagado: se asigna por el nombre.» |
| El trámite ya tiene LT | «Ya tiene una» (neutro, como en la compañía) | No | «Este trámite ya tiene una licencia.» + botón discreto **«Reemplazar por este»** (marca la fila y la deja como reemplazo; «Conservar el actual» deshace) |
| OCR: otro vehículo | «Otro vehículo» (rojo) | No | Cotejo (5.5) + «Revisa que sea la licencia de este trámite. Márcala solo si está bien.» |
| OCR: no parece LT | «No parece licencia» (rojo) | No | «El documento NO parece una Licencia de Tránsito. Márcalo solo si está bien.» |
| No cuadra con ningún trámite | «Sin asignar» (aviso) | No | «No supimos de qué trámite es. Elígelo en la lista y márcala.» |
| Placa/VIN con un carácter distinto | «Revisar» (aviso) | No | «La placa o el VIN coinciden salvo un carácter: puede ser un error de lectura. Compruébalo.» |
| Documento ilegible o dañado | «No se pudo leer» (rojo) | No, no marcable | «El archivo está dañado o vacío. Quítalo y sube otro.» |
| Dos archivos para el mismo trámite | «Repetida» (aviso) en ambos | No, ninguno | Ver 5.4 |
| Legibilidad regular del OCR | (junto al chip existente) | según caso | «El documento se leyó con dificultad: comprueba los datos antes de darlos por buenos.» |

Regla: lo que dispara aviso rojo o es dudoso llega desmarcado; el OT decide. Mensajes en rojo siempre con texto, nunca solo color (WCAG).

### 5.4 Dos archivos para el mismo trámite (una LT por trámite)

Ambos van al mismo grupo del trámite, **ninguno marcado**, con chip «Repetida» y el motivo: «Subiste dos archivos para este trámite. Marca el que sirve.» Marcar uno **desmarca el otro** automáticamente (comportamiento tipo radio; la casilla sigue siendo checkbox para teclado y lector de pantalla, y se anuncia: «Se desmarcó {otro archivo}»). No se adivina cuál es mejor. Si ya había LT, aplica además «Ya tiene una» sobre el elegido.

Cambiar el trámite de un archivo que ya está asignado: el select «Asignar a trámite…» aparece también en filas con duda (cotejo rojo o «Repetida»), con opciones «ID · placa»; opciones de trámites que ya tienen LT llevan el sufijo « · ya tiene una». Al cambiar, se recalcula cotejo y conflicto en la fila.

### 5.5 Cotejo placa/VIN (central)

Bloque compacto bajo el nombre cuando el OCR leyó algo (siempre visible en rojo si difiere; en verde una sola línea cuando coincide):

- Coincide: «Placa ABC123 · VIN …1234 coinciden con el trámite» (texto terciario, icono `check`).
- Difiere (rojo, fondo `--badge-danger-bg`, mismo patrón de `LtOcrPanel`):
  «**Placa** — el trámite es **ABC123** y la licencia dice **XYZ789**»
  «**VIN** — el trámite es **…** y la licencia dice **…**»
- No se repite el recuadro de campos completo (propietario, etc.): eso queda para «Ver».

### 5.6 Estados de la revisión

| Estado | Texto |
|---|---|
| Cargando (abrir revisión) | `Cargador` + «Abriendo la revisión…» |
| Error al abrir | «No se pudo abrir la revisión. Inténtalo de nuevo.» + Reintentar |
| Vacío | «Esta carga no tiene documentos para revisar.» |
| Lleno | Grupos + cifras |
| Confirmando | `Cargador` + botón «Cargando licencias…» deshabilitado; «Guardando…» al editar |
| Error al confirmar | texto existente `TEXTO_ERROR_CONFIRMAR`; no se pierde la revisión |

## 6. Pasos 3 y 5 · Tarjeta y resultado

**Tarjeta flotante** (reutilizada; textos existentes): «Analizando documentos…» · «Sigue trabajando; te avisamos aquí cuando esté lista.» · «Lista para revisar» [Revisar] [Descartar] · «Adjuntando documentos…» · «Carga terminada». Descartar pide confirmar: «Descartar la carga» (texto existente).

**Resultado «Carga terminada»** (o «Carga terminada con pendientes»):

- Línea principal: «**N licencias adjuntadas.** Los trámites siguen en su estado.» (esto evita la duda de si se aprobó algo).
- Si hubo reemplazos: «De ellas, M reemplazaron la que ya tenían.»
- Lista por trámite (modelo Trámites): ID · placa · resultado: «Adjuntada» / «Reemplazada» / «No se cargó: {motivo}» (motivo breve, p. ej. «Falló la subida. Inténtalo de nuevo.»).
- Pendientes: botón «Reintentar pendientes» (existente). Fallo total: texto existente `TEXTO_FALLO_TOTAL`.
- Pie: «Cerrar» y «Nueva carga» (vuelve a abrir la ventana con los mismos marcados; mismo comportamiento que HU 5.7). Tras «Cerrar», la bandeja se recarga y la selección se limpia; no hay «Ir a trámite» (el OT no tiene `/tramites/{id}`; ver `sinEnlaces`).
- Cargando el resultado: `VehicleLoader` + «Cargando documentos…» (existente); «Sigue en segundo plano. Puedes cerrar esta ventana.»

## 7. Respuestas a las diferencias con la carga de la compañía

1. **Selector de tipo:** no existe. El lote es de tipo LT; nada pregunta por tipo.
2. **Trámite elegible para «Sin asignar»:** select «Asignar a trámite…» de la fila, con los trámites de la carga (ID · placa). Reutiliza el select de `FilaArchivoRevision` (`puedeElegirTramite`). No se pueden elegir trámites fuera de los marcados.
3. **Cotejo central:** línea en cada fila con chip y rojo + «Se asignó por…» (5.2 y 5.5); cifras «Por revisar» cuentan todo lo desmarcado.
4. **Una LT por trámite:** dos archivos = «Repetida», ninguno marcado, marcar uno desmarca el otro (5.4). Lo mismo si el trámite ya tenía una: «Ya tiene una».
5. **Zona general vs. por fila: recomiendo SOLO la general.** Razones: la asignación automática hace innecesario soltar por fila; una sola forma = menos pasos y una sola cosa que explicar; el control por fila se resuelve en la revisión con el select de trámite. Con 100 trámites la zona por fila obligaría a desplazarse mucho y duplicaría el patrón. Quien necesite forzar un archivo a un trámite lo hace en la revisión.
6. **Zip con plantilla: recomiendo NO.** La plantilla existe para decir «en qué carpeta va cada documento de cada tipo»; aquí hay un solo tipo y el archivo ya se asigna por nombre/OCR. Un zip solo ahorra arrastrar muchos archivos; la zona general ya acepta cientos (hasta 100 por carga). Si en pruebas piden subir una carpeta comprimida, se evalúa como mejora aparte.

## 8. Reglas de elegibilidad y estados del botón «Cargar licencias»

Visible para los perfiles del OT que ya ven la barra de selección (`puedeLote`). Estados:

| Situación | Botón | Texto de ayuda visible (también `aria-describedby`/`title`) |
|---|---|---|
| Nada marcado | Oculto (la barra solo muestra acciones con ≥ 1 marcado, como hoy) | — |
| ≥ 1 trámite Entregado o Aprobado | Habilitado «Cargar licencias» (si hay no elegibles: «Cargar licencias (N de M)») | — |
| Ninguno Entregado/Aprobado | Deshabilitado | «Solo se cargan licencias en trámites Entregados o Aprobados.» |
| OT con Quipux | Deshabilitado | «Tu organismo radica con Quipux: aquí no se cargan licencias.» |
| Tabla cargando / error / vacía | Barra visible, botón no (igual que «Descargar ZIP» hoy) | — |
| «Todos del filtro» marcado y más de 100 elegibles | Habilitado | Aviso en la ventana: «Entran los primeros 100; el resto queda marcado en la bandeja.» |

Alternativa menos recomendada: ocultar el botón en OT con Quipux. Se recomienda mostrarlo deshabilitado con el motivo, porque si no el funcionario cree que la función no existe.

## 9. Accesibilidad y responsive

- WCAG 2.1 AA: foco visible en todo (anillo de marca), contraste con tokens de `globals.css`, el rojo siempre acompañado de texto e icono `alerta`, `role="alert"` en errores por archivo, región `aria-live="polite"` con los anuncios («Se desmarcó…», «N archivos añadidos»), modal con foco atrapado y Escape = Volver.
- Áreas táctiles ≥ 44 px bajo `lg` (clases `max-lg:min-h-11!` ya usadas).
- 375 px: ventana a ancho completo; zona general arriba; lista de trámites como tarjetas; en la revisión el select de trámite pasa debajo del motivo (grid ya existente `col-start-2`). 768/1440: select a la derecha.
- Cargando = `Cargador`/`VehicleLoader` en: enviar a analizar, abrir revisión, ver archivo, confirmar, resultado.

## 10. Dependencias técnicas que el diseño supone (confirmar con backend-agent)

1. El lote de LT debe asignar por ID/placa/VIN del nombre y por placa/VIN leídos por el OCR **solo contra los trámites marcados**, y devolver por archivo: origen de la asignación, cotejo (esperado vs leído), veredicto «parece LT» y conflicto «ya tiene una».
2. El servidor debe rechazar en la confirmación cualquier trámite que ya no sea Entregado/Aprobado o que tenga Quipux, con motivo por archivo.
3. Adjuntar nunca toca el estado del trámite ni dispara transiciones.

## 11. Decisiones abiertas para el usuario (con recomendación)

1. **Dos archivos para el mismo trámite:** ¿ninguno marcado y el OT elige (recomendado), o marcar por defecto el que el OCR valide mejor? Recomiendo lo primero: no adivinar.
2. **Botón en OT con Quipux:** ¿deshabilitado con motivo (recomendado) u oculto?
3. **Título de la tarjeta flotante:** ¿«Carga de licencias» (recomendado, evita confundir con la de la compañía) o dejar «Carga de documentos»?
4. **Tope por carga:** ¿100 trámites como en la compañía (recomendado) o más para bandejas grandes del OT?
5. **Licencia cargada por otra vía (p. ej. FLITO o la compañía):** ¿el OT puede reemplazarla (recomendado, igual que cualquier LT) o se muestra «No reemplazable» como en la compañía?

## 12. Insumos para QA (derivar TCs)

Un TC por fila de §5.3, más: selección mixta (elegibles y no), OT con Quipux, nombre con ID/placa/VIN, asignación solo por OCR, «Sin asignar» + elección manual, dos archivos para un trámite, reemplazo con «Ya tiene una», archivo no PDF y > 20 MB, OCR caído (no bloquea), 100+ marcados, descartar desde la tarjeta, reintento de pendientes, verificación de que el estado del trámite no cambia, 375/768/1440, teclado y lector de pantalla.
