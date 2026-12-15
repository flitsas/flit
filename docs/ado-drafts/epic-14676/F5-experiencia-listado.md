# F5 · [ trámites ] Experiencia de carga masiva en el listado

Épica #14676. Tag `DOR`. Sprint: siguiente al activo. AssignedTo: Willyn Londoño Calle. 8 HUs · 35 SP.

## OBJETIVO
Que el Gestor, el Super Admin (con compañía elegida) y el OT (con su alcance de clientes) carguen los documentos de muchos borradores desde el listado de Trámites, con la misma lógica y sin salir de la pantalla.

## DESCRIPTION
Botón «Cargar documentos» en la barra de selección del listado (reusa `BarraSeleccionLote`/`useSeleccionLote`; **excepción declarada a «no se toca»:** cambio aditivo en `TramitesTable` para que las casillas y el botón aparezcan con el permiso de adjuntar documentos). Ventana modal normal con dos formas: Por trámite y Zip con plantilla. Tarjeta flotante de avance (patrón `LoteDescargaTracker`). Revisión por trámite y resultado. Todo según el prototipo navegable. Sin tocar la carga masiva del wizard ni el Excel de trámites.

## CRITERIOS FUNCIONALES
- Solo se pueden marcar borradores y trámites en subsanación; los demás quedan deshabilitados.
- Dos formas en la misma ventana; si hay que recortar a 100, primero el zip.
- El procesamiento corre en segundo plano con tarjeta de avance y aviso de revisión lista.
- Nada se adjunta hasta confirmar la revisión.
- Indicador siempre con el cargador del carrito de FLIT 2.
- Resultado por trámite y por archivo con motivo exacto y faltantes restantes.

---

## HU 5.1 · [FRONTEND] Botón «Cargar documentos», permiso y ventana de carga
**Capa:** FRONTEND (`frontend/`). **SP:** 5. **Dependencias:** ninguna (ola 1; usa mock del contrato hasta 1.2).

**Como** usuario **quiero** iniciar la carga desde la barra de selección **para** trabajar solo con los trámites que marqué.

**AC**
```gherkin
Escenario: Botón con selección
  Dado que marqué 4 borradores en el listado
  Entonces la barra de selección muestra «Cargar documentos» habilitado junto a «Descargar consolidados»

Escenario: Sin selección
  Entonces el botón está deshabilitado

Escenario: Solo elegibles
  Entonces las casillas de trámites no editables (Radicado, Aprobado, etc.) están deshabilitadas

Escenario: Límite
  Dado que marqué 101 trámites
  Cuando pulso el botón
  Entonces veo un mensaje claro del máximo de 100 y se me propone usar primero el zip con los primeros 100 o reducir la selección

Escenario: Ventana
  Cuando pulso el botón
  Entonces se abre un modal normal (no lateral) con título «Cargar documentos · N trámites», texto «PDF, JPG o PNG · hasta 20 MB por archivo» y pestañas «Por trámite» y «Zip con plantilla»

Escenario: Permiso de adjuntar documentos
  Dado un usuario con el permiso de adjuntar documentos al trámite pero sin otros permisos de edición masiva
  Entonces las casillas de selección y «Cargar documentos» aparecen en el listado
  Y sin ese permiso no aparecen ni la casilla ni el botón

Escenario: Cambio aditivo en la tabla del listado
  Entonces el cambio en TramitesTable solo agrega la condición por ese permiso: el listado, la selección y las demás acciones de quien ya las veía se comportan igual (pruebas de regresión)

Escenario: Distinto del Excel
  Entonces la carga masiva por Excel (CargaMasivaModal) y la descarga de consolidados se comportan igual que antes

Escenario: Alcance por rol
  Dado un Super Admin sin compañía elegida
  Entonces el botón no aparece o está deshabilitado con la explicación «elige una compañía»
```
**NFR:** WCAG AA (modal con foco atrapado, Esc cierra, `aria-modal`); reusa `BarraSeleccionLote` sin modificarla (se extiende por composición); única excepción: el cambio aditivo de `TramitesTable` por permiso.
**Manual:** `flit-manual-updater` (artículo «Cargar documentos de varios trámites»).

---

## HU 5.2 · [FRONTEND] Carga «Por trámite»: filas con faltantes y zona de suelta
**Capa:** FRONTEND. **SP:** 5. **Dependencias:** 1.2, 5.1.

**Como** usuario **quiero** una fila por trámite con lo que le falta y su zona para soltar archivos **para** no tener que nombrar nada.

**AC**
```gherkin
Escenario: Fila por trámite
  Entonces cada fila muestra ID, placa, tipo de trámite, estado y «Faltan: …» (básicos, prenda, transformaciones, Cámara)

Escenario: Suelta archivos
  Cuando suelto 2 PDF en la zona «Suelta aquí los documentos de este trámite» o los elijo con «Elegir archivos»
  Entonces quedan atados a esa fila y se listan con «Quitar»

Escenario: Prenda sin decisión
  Dado un trámite con gravamen y sin decisión de prenda
  Entonces la fila muestra el aviso «Falta la decisión de prenda: complétala en el trámite para cargar su documento»

Escenario: Pendiente de acreedor
  Dado un trámite con prenda
  Entonces muestra «Acreedor de la prenda: se completa en el trámite»

Escenario: Archivo inválido
  Cuando suelto un .exe o uno de más de 20 MB
  Entonces se rechaza al instante con mensaje claro y el resto sigue

Escenario: Analizar
  Dado al menos un archivo en alguna fila
  Entonces «Analizar documentos» se habilita
  Y sin archivos está deshabilitado

Escenario: Trámite con todo cargado
  Entonces su fila dice que no tiene faltantes pero permite soltar archivos para reemplazo

Escenario: 100 trámites
  Entonces la lista se mantiene fluida (virtualizada o paginada) y la ventana usable en celular y tableta
```
**NFR:** una sola llamada de faltantes para todas las filas; zonas operables con teclado; áreas táctiles ≥ 44 px; cargador del carrito mientras llegan los faltantes.
**Manual:** `flit-manual-updater`.

---

## HU 5.3 · [FRONTEND] Carga «Zip con plantilla»
**Capa:** FRONTEND. **SP:** 3. **Dependencias:** 2.3, 5.1.

**Como** usuario **quiero** descargar la plantilla y subir mi zip **para** cargar muchos trámites sin soltar archivo por archivo.

**AC**
```gherkin
Escenario: Pasos
  Entonces la pestaña muestra los 3 pasos (descargar, ordenar, subir) y un ejemplo de la estructura de carpetas

Escenario: Descargar plantilla
  Cuando pulso «Descargar plantilla»
  Entonces se descarga plantilla-carga.zip con una carpeta por trámite seleccionado
  Y mientras se genera veo el cargador del carrito

Escenario: Subir zip
  Cuando subo un zip válido
  Entonces veo «Zip cargado» con su nombre y tamaño y «Analizar documentos» se habilita

Escenario: Zip no válido
  Cuando subo un archivo que no es zip o supera el límite vigente (200 MB por defecto, configurable)
  Entonces veo un mensaje claro con el motivo y el límite vigente

Escenario: Cambiar de pestaña
  Cuando paso de «Por trámite» a «Zip» y regreso
  Entonces no pierdo lo ya elegido

Escenario: Error de red
  Cuando falla la descarga o la subida
  Entonces veo mensaje claro y puedo reintentar sin reiniciar la ventana
```
**NFR:** subida con progreso; WCAG AA.
**Manual:** `flit-manual-updater`.

---

## HU 5.4 · [FRONTEND] Tarjeta flotante de avance y aviso de «revisión lista»
**Capa:** FRONTEND. **SP:** 5. **Dependencias:** 3.3, 5.1.

**Como** usuario **quiero** seguir el análisis sin quedarme esperando **para** seguir trabajando y volver cuando esté lista.

**AC**
```gherkin
Escenario: Inicio del análisis
  Cuando pulso «Analizar documentos»
  Entonces veo «Analizando documentos…» con el cargador del carrito grande, barra de avance y «N de M documentos»
  Y se me indica que puedo cerrar la ventana y seguir trabajando

Escenario: Tarjeta flotante
  Cuando cierro la ventana con el lote en proceso
  Entonces aparece una tarjeta flotante «Carga de documentos · N trámites» con el cargador del carrito y el avance, visible en cualquier pantalla de Trámites

Escenario: Revisión lista
  Cuando termina el análisis
  Entonces la tarjeta cambia a «Lista para revisar» con aviso accesible y al pulsar abre la revisión

Escenario: Recuperación
  Dado que recargué la página o volví otro día
  Entonces la tarjeta recupera mi lote activo

Escenario: Cancelar
  Cuando cancelo el lote en proceso
  Entonces se me pide confirmación, nada se adjunta y la tarjeta desaparece

Escenario: Error del lote
  Dado un fallo general
  Entonces veo mensaje claro y la opción de reintentar

Escenario: Movimiento reducido
  Dado prefers-reduced-motion
  Entonces el cargador y la barra no animan, solo muestran el valor
```
**NFR:** `aria-live` polite en avance; sondeo cada pocos segundos sin saturar; reusa `LoteDescargaTracker` sin modificarlo (composición/estilo).
**Manual:** `flit-manual-updater`.

---

## HU 5.5 · [FRONTEND] Revisión por trámite: marcado, tipo y archivos sin asignar
**Capa:** FRONTEND. **SP:** 8. **Dependencias:** 3.3, 5.4.

**Como** usuario **quiero** revisar lo analizado agrupado por trámite **para** confirmar solo lo correcto y arreglar lo dudoso en el mismo lugar.

**AC**
```gherkin
Escenario: Agrupación
  Entonces los archivos aparecen en un bloque por trámite (ID, placa, tipo) con casilla, nombre, tipo asignado, mensaje y estado

Escenario: Marcado por defecto
  Entonces viene marcado lo que llena un faltante y pasa el OCR; lo dudoso viene desmarcado

Escenario: PDF con varios documentos
  Dado un PDF que parece traer varios documentos
  Entonces se ve el aviso «parece traer varios documentos», se usa el de mayor confianza y queda desmarcado

Escenario: VIN no coincide
  Dado un documento cuyo VIN no es el del trámite
  Entonces se ve «No coincide» con el mensaje «el VIN del documento es X, no Y» y desmarcado

Escenario: OCR no coincide
  Dado un documento con placa distinta
  Entonces se ve «No coincide» en rojo con el mensaje «la placa del documento es X, no Y» y desmarcado

Escenario: OCR no disponible
  Dado un fallo del OCR en un archivo
  Entonces se ve «OCR no disponible: se carga sin validar», marcado y cargable

Escenario: OCR apagado
  Dado el interruptor apagado
  Entonces se ve el aviso «La lectura OCR está apagada en la configuración: los tipos salen del nombre del archivo o del selector»
  Y cada ítem dice «OCR apagado»

Escenario: Tipo sin OCR
  Entonces se ve «Sin OCR» y se carga por nombre

Escenario: Sin asignar
  Dado un archivo sin tipo
  Entonces su casilla está deshabilitada hasta elegir un tipo del selector, que solo ofrece lo que le falta a ese trámite
  Y al elegirlo se marca solo

Escenario: Carpeta con ID no seleccionado
  Entonces aparece en un bloque «Carpeta sin trámite» con un selector «Asignar a trámite…» que solo lista trámites seleccionados
  Y nunca se dice si ese ID existe en otra compañía

Escenario: Contador del botón
  Entonces «Cargar N documentos» refleja solo los marcados y listos, y se deshabilita con 0

Escenario: Volver
  Cuando vuelvo a «Cargar documentos»
  Entonces no pierdo mis decisiones

Escenario: Teclado y lector de pantalla
  Entonces cada casilla y selector tiene etiqueta con el nombre del archivo y todo se opera con teclado

Escenario: Celular
  Entonces en pantallas de 375 px cada ítem se apila sin desbordar horizontalmente

Escenario: 100 trámites
  Entonces la revisión se mantiene fluida
```
**NFR:** estado de revisión en el cliente con guardado al backend (3.3); WCAG AA; no depender solo del color (cada estado trae texto).
**Manual:** `flit-manual-updater`.

---

## HU 5.6 · [FRONTEND] Revisión: conflictos «ya cargado» y avisos de prenda
**Capa:** FRONTEND. **SP:** 3. **Dependencias:** 5.5, 3.5.

**Como** usuario **quiero** decidir qué reemplazar **para** no pisar documentos buenos.

**AC**
```gherkin
Escenario: Ya cargado
  Dado un archivo de un tipo que el trámite ya tiene
  Entonces viene desmarcado con «Ya cargado · márcalo para reemplazar»

Escenario: Reemplazar uno
  Cuando lo marco
  Entonces se carga reemplazando al confirmar

Escenario: Reemplazar en todos
  Dado N conflictos
  Entonces un aviso «N trámites ya tienen ese documento cargado» ofrece «Reemplazar en todos» que marca todos los reemplazables

Escenario: Protegido
  Dado un tipo protegido por «gana quien carga primero»
  Entonces no se puede marcar y dice por qué

Escenario: Bolsas
  Entonces los archivos «otro» o «anexos generales» no muestran conflicto

Escenario: Prenda sin decisión
  Entonces se muestra el aviso por trámite «El impuesto se puede cargar, pero el documento de prenda no: falta la decisión de prenda en el trámite» y su casilla está deshabilitada
```
**NFR:** WCAG AA; textos cortos.
**Manual:** `flit-manual-updater`.

---

## HU 5.7 · [FRONTEND] Resultado de la carga
**Capa:** FRONTEND. **SP:** 3. **Dependencias:** 3.4, 3.6.

**Como** usuario **quiero** ver qué entró y qué no **para** cerrar el ciclo.

**AC**
```gherkin
Escenario: Totales
  Entonces veo tres cifras: cargados, no cargados y trámites

Escenario: No cargados
  Dado archivos no cargados
  Entonces una tabla con el modelo de Trámites lista trámite, archivo y motivo exacto

Escenario: Faltantes restantes
  Entonces una tabla muestra por trámite cuántos se cargaron y qué le sigue faltando, o «Completo»

Escenario: Todo cargado
  Dado que todo entró
  Entonces no se muestra la tabla de no cargados y el mensaje es positivo y corto

Escenario: Acciones
  Entonces puedo «Nueva carga» (vuelve al paso de carga con lo mismo seleccionado) o «Volver al listado», y el listado refleja los nuevos documentos

Escenario: Fallo parcial
  Dado errores de almacenamiento en algunos archivos
  Entonces se ofrece reintentar solo esos

Escenario: Accesibilidad
  Entonces las tablas tienen encabezados asociados y el foco llega al título al abrir
```
**NFR:** tablas con `table-styles` de Trámites, sin tarjeta blanca; WCAG AA.
**Manual:** `flit-manual-updater`.

---

## HU 5.8 · [FRONTEND] Verificación de los tres enfoques de rol y de seguridad de punta a punta
**Capa:** FRONTEND (pruebas E2E sobre el flujo completo). **SP:** 3. **Dependencias:** todo lo anterior (ola 6).

**Como** Líder Técnico **quiero** pruebas del flujo completo con los tres perfiles **para** asegurar la misma lógica y cero fugas entre compañías.

**AC**
```gherkin
Escenario: Gestor
  Dado un Gestor de la compañía A con 3 borradores
  Cuando completa el flujo (por trámite y por zip)
  Entonces los documentos quedan en sus trámites con bitácora y veredicto OCR

Escenario: Super Admin con compañía elegida
  Dado un Super Admin que eligió la compañía A
  Entonces solo ve y puede cargar trámites de A, y un zip con una carpeta de B termina como «Carpeta sin trámite» sin pistas de que existe

Escenario: OT con alcance de clientes
  Dado un OT con alcance a los clientes X e Y
  Entonces solo ve y carga trámites de X e Y

Escenario: OCR falla
  Entonces el flujo termina con «OCR no disponible» y los archivos cargados

Escenario: OCR apagado
  Entonces el flujo termina sin llamadas al OCR y con tipos por nombre o selector

Escenario: Conflicto opción C y gana-quien-carga-primero
  Entonces ambos se respetan de punta a punta

Escenario: Prenda sin decisión
  Entonces el documento de prenda nunca se adjunta

Escenario: Estado no editable a mitad del flujo
  Entonces el ítem falla con motivo claro y el resto se carga

Escenario: Límites
  Entonces 101 trámites, archivo de más de 20 MB y zip hostil se rechazan con mensajes claros

Escenario: Regresión de lo no tocado
  Entonces el wizard (paso Requisitos con su carga masiva) y el Excel de trámites funcionan igual que antes

Escenario: Responsive
  Entonces el flujo es usable a 375, 768 y 1440 px
```
**NFR:** replicar el CI antes del PR (`pnpm -r format:check/lint/typecheck/build` y build-test del backend); comparar fallos preexistentes por nombre contra baseline; bucket de pruebas distinto al de PDN.
**Manual:** `flit-manual-updater` (revisión final del artículo y capturas con Playwright).
