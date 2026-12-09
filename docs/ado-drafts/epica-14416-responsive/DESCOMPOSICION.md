# Épica #14416 — [suite] Ajustar la visual de escritorio para que quepa en celular

Borrador local, Modo B. No se creó ni modificó nada en Azure DevOps. Proyecto FLIT - EVOLUTION. Rama de trabajo: `feature/AB-14416-responsive-suite`.

Contraste hecho contra el texto literal de la épica en ADO (leído en esta sesión). Los criterios de cada HU citan esa fuente con «(épica)».
- Sprint activo: **Sprint 18** (30/11 a 04/12). Las HU van al **Sprint 19**, el siguiente al activo. La épica sigue en Sprint 17 y no se cambia.
- AssignedTo: Willyn Londoño Calle (humano) en todas.
- Reglas de diseño (`docs/design/rediseno-ui/REGLAS.md`): solo cambia aspecto (className, style, CSS). Sin cambios de hooks, handlers, textos, rutas ni permisos. `packages/ui` y `packages/shell` solo los toca la sesión coordinadora. Las zonas anotan lo que necesiten ahí en `PEDIDOS.md`.
- Cada HU debe quedar en un PR de 800 líneas o menos. Commits con formato `HU<id>: descripción`.

## Estado ya hecho en la rama (commits a78c62bea y 3ab7d3b87)

- `frontend/components/operacion/TramitesFiltrosBar.tsx`: búsqueda a lo ancho por debajo de 640 px.
- `frontend/components/operacion/TramitesTable.tsx:1400` (`useEsMovil`), `:1411` (botón en cabecera si no es móvil), `:1587` (botón a lo ancho bajo los contadores si es móvil).
- `frontend/hooks/useEsMovil.ts`: hook nuevo.
- `frontend/e2e-responsive/epica-14416-responsive.spec.ts`: 3 pruebas solo para `/tramites` (desborde fuera del viewport, un único «Nuevo trámite», búsqueda a lo ancho). Función `desbordesFueraDelViewport` reutilizable.
- `frontend/playwright.responsive.config.ts`: configuración de medición. Usa `E2E_STORAGE_STATE`, porque el stub `flit:authed` ya no sirve.
- `frontend/tsconfig.json`: excluye `e2e-responsive`.

Ya existe y no se rehace (hallazgos de la investigación previa):
- `FranjaEstados` / `EstadoFunnel`: dos columnas en celular, sin carrusel.
- `frontend/styles/tramites-propuesta.css`: la bandeja pasa a tarjetas por debajo de 1024 px (`@media (max-width: 1023.98px)`, línea 82).
- `packages/shell/src/dock/DockMobile.tsx`: existe.
- `Modal` de `packages/ui`: ya tiene max-h y scroll.
- Tablas de admin con scroll: `RulesSection` y `OtUsersSection` (DataTable). `DocumentPreviewModal` ya usa vh.

## HU propuestas (5 HU, 18 SP)

Total 18 SP, dentro del límite de 40 SP y 8 HU.

### HU-1 [FRONTEND] Medición responsive automatizada reutilizable de la suite (3 SP)

Como líder técnico, quiero una medición automatizada a 375, 768 y 1440 px que corra sobre todas las pantallas de la suite, para detectar desbordes antes de cada PR y no depender de revisión manual.

Alcance:
- Extraer a un helper común (`frontend/e2e-responsive/helpers.ts`) `desbordesFueraDelViewport`. Hoy vive dentro del spec, en las líneas 18-41.
- Lista de rutas declarativa por producto: trámites, reportes, validaciones, usuarios, administración, asistente y recuadros. Las rutas de hub OT y de comparendos pertenecen a otras apps; ver HU-4 y la pregunta 1.
- Proyectos de Playwright en la config (`playwright.responsive.config.ts`) con los tres anchos, si no están ya.
- Prueba de zoom 200%: viewport de 1440 px con `deviceScaleFactor` y `zoom` equivalentes a 720 px efectivos, sin desborde ni contenido recortado.
- Script `pnpm test:responsive` y documentación breve de `E2E_STORAGE_STATE`.

Criterios:
```gherkin
Escenario: Detección de desborde en cualquier pantalla de la lista
  Dado una sesión de prueba válida en E2E_STORAGE_STATE
  Cuando se ejecuta la medición en 375, 768 y 1440 px sobre cada ruta de la lista
  Entonces ninguna ruta tiene elementos fuera del viewport fuera de un contenedor con scroll propio
  Y el reporte indica ruta, ancho y los primeros elementos que se salen

Escenario: Sin sesión de prueba
  Dado que E2E_STORAGE_STATE no está definida
  Cuando se ejecuta la medición
  Entonces falla con un mensaje claro que pide la sesión

Escenario: Zoom del 200 %
  Dado la ruta de la bandeja a 1440 px con zoom del 200 %
  Cuando se carga la pantalla
  Entonces no hay desborde horizontal de la página
  Y el contenido principal sigue siendo legible y accionable

Escenario: Celular horizontal (épica)
  Dado la suite en 740 px de ancho y orientación horizontal
  Cuando se recorre la bandeja y un formulario
  Entonces los campos siguen uno debajo del otro y no se arma una grilla de lado

Escenario: Escritorio sin cambios (épica)
  Dado la suite a 1440 px
  Cuando se compara con la línea base de escritorio
  Entonces el aspecto no cambia

Escenario: Padding (épica)
  Dado la suite a 375 px y 768 px
  Cuando se mide el contenido
  Entonces el padding es de 16 px, y de 24 px desde escritorio
```

Dependencias: ninguna. Todas las demás HU la usan para su evidencia.
Cobertura parcial en la rama: sí, parcial. Hay config, función de desborde y 3 pruebas solo para `/tramites`. Falta generalizar a otras rutas, el zoom 200 % y el script. No requiere tocar `packages/*`.

### HU-2 [FRONTEND] Ajuste móvil de la bandeja de trámites y su cabecera (2 SP)

Como operador de un OT, quiero ver y usar la bandeja de trámites en el celular sin desplazamiento lateral, para consultar y crear trámites desde el teléfono.

Alcance:
- Cerrar lo que ya está hecho: búsqueda y botón único «Nuevo trámite» (`TramitesTable.tsx:1411` y `:1587`; `TramitesFiltrosBar.tsx`).
- Asistente (épica): «Anterior» va debajo o encima de «Guardar y continuar», los dos a lo ancho; no quedan en una fila que se sale.
- Listado con muchas columnas (épica): los datos de la fila bajan; no aparece barra lateral. Incluye el selector de columnas.
- Falta verificar a 768 px (zona entre 640 y 1024 px, donde la tabla ya es tarjeta) y la barra de filtros por columna (`TablaFiltrosBar`).
- Falta verificar la paginación y las acciones por fila, además de `app/tramites/nuevo`, `app/tramites/revocatorias` y `app/tramites/[instanceId]`. La ficha del trámite y el asistente de traspaso deben caber en 375 px.

Criterios:
```gherkin
Escenario: Bandeja en celular
  Dado la bandeja de trámites a 375 px
  Cuando se carga la pantalla
  Entonces la búsqueda ocupa todo el ancho
  Y «Nuevo trámite» aparece una sola vez, a lo ancho, bajo los contadores
  Y la franja de estados muestra dos columnas
  Y no hay desborde fuera del viewport

Escenario: Bandeja en tableta
  Dado la bandeja a 768 px
  Cuando se carga la pantalla
  Entonces los trámites se ven como tarjetas legibles
  Y «Nuevo trámite» está en la cabecera, una sola vez

Escenario: Anterior y Guardar a lo ancho (épica)
  Dado el asistente de un trámite a 375 px en el paso con «Anterior» y «Guardar y continuar»
  Cuando se mira la barra de navegación
  Entonces los dos botones van a lo ancho, apilados, y ninguno se sale

Escenario: Listado con muchas columnas (épica)
  Dado la bandeja con todas las columnas visibles a 375 px
  Cuando se recorre una fila
  Entonces sus datos bajan y no aparece una barra lateral

Escenario: Objetivos táctiles (épica)
  Dado la bandeja y el asistente en celular (375 px)
  Cuando se pulsan los controles
  Entonces cada botón tiene un área táctil de al menos 24 × 24 px

Escenario: Ficha y asistente del trámite
  Dado la ficha del trámite y el asistente de nuevo trámite a 375 px
  Cuando se recorren sus pasos
  Entonces ningún campo, botón o texto queda fuera de la pantalla
```

Dependencias: HU-1 (medición).
Cobertura parcial en la rama: sí, alrededor del 60 %. Está hecha la bandeja principal a 375 px. Faltan 768 px, ficha, `nuevo` y `revocatorias`.

### HU-3 [FRONTEND] Ajuste móvil de reportes, validaciones y consultas (5 SP)

Como analista, quiero consultar reportes, validaciones y consultas guardadas desde el celular, para revisar métricas y resultados sin abrir un computador.

Alcance (auditar y corregir solo aspecto):
- Reportes: pestaña de reportes del dashboard y sus filtros propios (Épica #13271).
- Validaciones: pantallas de validaciones y prevalidación de identidad.
- Consultas: `frontend/components/consultas/*` (`QueryConsole`, `QueryFilterBar`, `SavedQueryList`, `ColumnPicker`). `ColumnPicker` y la tabla de resultados son los candidatos a desborde.
- Gráficos y tarjetas de métricas: reflujo a una columna a 375 px.

Criterios:
```gherkin
Escenario: Reportes en celular
  Dado la sección de reportes a 375 px
  Cuando se aplican los filtros
  Entonces los filtros se apilan y los gráficos se adaptan al ancho
  Y no hay desborde fuera del viewport

Escenario: Consultas y validaciones
  Dado las pantallas de consultas y validaciones a 375, 768 y 1440 px
  Cuando se ejecuta la medición automatizada
  Entonces no hay desborde fuera de un contenedor con scroll propio
  Y las tablas anchas se desplazan dentro de su propio contenedor

Escenario: Sin cambios de comportamiento
  Dado el diff de la HU
  Cuando se revisa
  Entonces solo cambian className, estilos o CSS
  Y no hay cambios en hooks, handlers, textos, rutas ni permisos
```

Dependencias: HU-1.
Cobertura en la rama: ninguna. Es la HU con mayor incertidumbre; se auditó poco. Si la medición de HU-1 encuentra más de 800 líneas de ajustes, partirla por pantalla (reportes / validaciones / consultas).

### HU-4 [FRONTEND] Ajuste móvil de usuarios, administración y hub OT (5 SP)

Como administrador de una empresa o de un OT, quiero gestionar usuarios y la configuración desde el celular, para atender una novedad sin estar frente a un escritorio.

Alcance:
- Usuarios y roles (`app/admin/rbac`), compañías (`app/admin/companies`), oficinas de tránsito (`app/admin/transit-offices`, `OtBandejaCounters`), banners, causales de rechazo, documentos, generación documental, improntas, jobs, migración, plataforma y Quipux.
- Verificar las tablas de admin que no usan `DataTable` (las que sí lo usan, `RulesSection` y `OtUsersSection`, ya tienen scroll y no se tocan).
- Hub OT: `frontend-hub` (`app/page.tsx`, `connect`, `proximamente`) y el portal del OT en `frontend/components/admin`.
- Formularios y paneles laterales: ancho completo en 375 px.
- Modales: verificar caso por caso; el `Modal` de `packages/ui` ya tiene max-h y scroll. Si un modal necesita ajuste en `packages/ui`, anotarlo en `PEDIDOS.md` y no tocarlo.

Criterios:
```gherkin
Escenario: Administración en celular
  Dado cualquiera de las pantallas de administración a 375 px
  Cuando se carga con un usuario con permiso
  Entonces las tablas se desplazan dentro de su contenedor
  Y los formularios caben sin desplazamiento lateral de la página

Escenario: Título y Crear se apilan (épica)
  Dado una pantalla de listado de administración a 375 px
  Cuando se mira la cabecera
  Entonces el título y el botón «Crear» se apilan y el botón cabe entero, a lo ancho

Escenario: Filas apiladas (épica)
  Dado un listado de administración a 375 px
  Cuando se recorre una fila
  Entonces sus datos se apilan hacia abajo, igual que en trámites

Escenario: Formularios en tableta (épica)
  Dado un formulario de administración a 768 px
  Cuando se mira la distribución de los campos
  Entonces los campos largos y los textos van en una columna
  Y solo los pares cortos (documento y tipo, fecha inicio y fin, ciudad y departamento) pueden ir en dos columnas

Escenario: Tablas de administración con muchas columnas (épica)
  Dado una tabla de administración con más columnas que el ancho de 375 px
  Cuando se recorre
  Entonces la tabla se desplaza dentro de su propio contenedor y la página no se recorre de lado

Escenario: Hub OT en celular
  Dado el hub OT a 375, 768 y 1440 px
  Cuando se carga la página
  Entonces las tarjetas de productos se reacomodan en una columna en celular
  Y todas las acciones siguen visibles

Escenario: Modal alto en celular
  Dado un modal con contenido largo a 375 px
  Cuando se abre
  Entonces el contenido hace scroll dentro del modal y los botones de acción quedan accesibles

Escenario: Sin permisos nuevos
  Dado un usuario sin permiso sobre una pantalla de admin
  Cuando entra en celular
  Entonces ve exactamente lo mismo que en escritorio
```

Dependencias: HU-1.
Cobertura en la rama: ninguna.

### HU-5 [FRONTEND] Ajuste móvil del asistente, recuadros y navegación de la suite (3 SP)

Como usuario de la suite, quiero que el asistente Dr. FLIT, los recuadros y el dock quepan en el celular, para usarlos sin que tapen el contenido.

Alcance:
- Dr. FLIT: `frontend/components/dr-flit/*` (`DrFlitChatPanel`, `DrFlitComposer`, `DrFlitFab`). Panel a pantalla completa en 375 px; el botón flotante no debe tapar el dock móvil ni el botón de acción de página.
- Recuadros: banners, avisos, tarjetas de cifras de inicio (`frontend/components/inicio/CifrasEstado.tsx`) y `CoverageNotice`.
- Navegación: verificar `packages/shell/src/dock/DockMobile.tsx` y la paleta Ctrl K en 375 px. Solo verificación; cualquier ajuste va a `PEDIDOS.md`.
- Las otras apps (`frontend-comparendos`, `frontend-diagnostico`) quedan en la pregunta 1.

Criterios:
```gherkin
Escenario: Asistente en celular
  Dado el panel del asistente abierto a 375 px
  Cuando se escribe un mensaje largo
  Entonces el panel ocupa la pantalla sin desborde
  Y el campo de escritura y el botón de enviar quedan visibles junto al teclado

Escenario: Botón flotante y dock
  Dado el botón del asistente y el dock móvil a 375 px
  Cuando se muestran juntos
  Entonces no se superponen

Escenario: Recuadros de inicio
  Dado las cifras y avisos de inicio a 375 px y a zoom del 200 %
  Cuando se carga la pantalla
  Entonces ningún texto queda recortado ni fuera de su tarjeta

Escenario: Objetivos táctiles en dock y asistente (épica)
  Dado el botón redondo del dock y el botón de Dr. FLIT a 375 px
  Cuando se pulsan
  Entonces cada uno tiene un área táctil de al menos 24 × 24 px y no tapa el botón principal de la pantalla

Escenario: Estados de pantalla (épica)
  Dado una pantalla de la suite a 375 px en estado vacío, cargando, con error y con éxito
  Cuando se muestra cada estado
  Entonces el mensaje está centrado y completo, el esqueleto cabe en el ancho y el motivo del error se lee entero con el botón de reintentar visible

Escenario: Acción no disponible en ese ancho (épica)
  Dado una acción que no se puede hacer en 375 px
  Cuando se muestra la pantalla
  Entonces se informa el motivo exacto; el botón no se esconde sin decir por qué
```

Dependencias: HU-1.
Cobertura en la rama: ninguna.

## Orden y dependencias

HU-1 primero (medición). HU-2 a HU-5 son independientes entre sí y se pueden paralelizar. Archivos distintos, así que no hay conflicto, siempre que se use una rama por Feature, como indica la convención.

## Cobertura criterio de la épica → HU (texto literal de ADO)

| Criterio de la épica (texto) | HU | Estado |
|---|---|---|
| Nada se recorre de lado a 375 px ni a 768 px: página y formulario; filas de trámites como tarjeta; tablas de administración con scroll propio (rev 5) | HU-1 (medición), HU-2 a HU-5 | Por medir |
| Campos uno debajo del otro; en tableta, solo pares cortos en dos columnas (rev 5) | HU-4 y HU-2 a HU-5 | Resuelto en la épica |
| Botones caben, se apilan; ninguno tapado por el menú; área táctil de 24 px (rev 5) | HU-2, HU-4, HU-5 | Por medir |
| Textos caben y se alinean (títulos, contadores, vacíos, errores) | HU-2 a HU-5, estados de pantalla en HU-5 | Por medir |
| Menú: botón redondo que abre las mismas opciones | HU-5 (verificación) | Ya existe `DockMobile` |
| Recuadros caben, con scroll hacia abajo | HU-5 (recuadros), HU-4 (modales) | Modal ya tiene max-h |
| Escritorio no cambia de aspecto a 1440 px | HU-1 (escenario de no regresión) | Por medir |
| Ampliación al 200 %: no se pierde contenido | HU-1 (zoom), HU-5 (recuadros de inicio) | Por medir |
| Si una acción no cabe, se informa el motivo exacto | HU-5 (escenario de motivo) | Por definir el texto |
| Padding 16 px; 24 px desde escritorio | HU-1 (escenario) | Por medir |
| Bandeja: pestañas, búsqueda y filtros bajan; búsqueda a lo ancho | HU-2 | Hecho en la rama (búsqueda) |
| Contadores de estado a dos columnas en celular | HU-2 | Ya resuelto (`FranjaEstados`) |
| Nuevo trámite debajo de los contadores, a lo ancho, solo en celular (rev 5) | HU-2 | Hecho en la rama |
| Fila-tarjeta con datos uno debajo del otro | HU-2 | Ya resuelto bajo 1024 px |
| Asistente: campos a todo el ancho; Anterior y Guardar apilados | HU-2 | Por verificar |
| Administración: título y Crear apilados; filas apiladas | HU-4 | Por verificar |
| Recuadros de inicio y títulos completos | HU-5 | Por verificar |
| Permisos: sin permisos nuevos; no gana ni pierde menús | HU-4 (escenario) y regla de diff de todas | Restricción |
| Datos e integraciones: sin cambio de datos ni servicio nuevo | Regla de diff de todas | Restricción, no es HU |
| Muchas opciones de menú (SuperAdmin) | HU-5 | Por verificar |
| Celular horizontal | HU-1 (escenario) | Por medir |

**Contradicción resuelta en la épica (rev 5):** la regla «no hay grilla de 2 o 3 columnas» chocaba con «contadores a dos columnas». Ahora la regla es explícita: los contadores son la excepción, y en tableta se permiten dos columnas solo para pares cortos. Fuente de diseño: la línea base vigente (`docs/design/rediseno-ui/REGLAS.md`), no el kit con colores fijos.

## Riesgos y decisiones humanas

1. Alcance de las otras apps: ¿la épica incluye `frontend-comparendos`, `frontend-diagnostico` y `frontend-hub`, o solo la app `frontend`? Las dos primeras tienen pantallas de reportes, pagos, mensajes y OCR que no están cubiertas. Mi decisión por defecto en este borrador: el hub OT entra (HU-4) y comparendos/diagnóstico quedan fuera. Incluirlas sumaría una HU de 5 SP.
2. Medición en CI: la prueba exige una sesión real (`E2E_STORAGE_STATE`), y la sesión es una cookie cifrada del servidor. ¿Se corre solo en local como verificación manual de cada HU, o se monta una cuenta de prueba y una guarda de CI? Por defecto, solo local; si se quiere en CI hay que acordarlo con infra y sumar 2 SP a HU-1.
3. Cambios en `packages/ui` y `packages/shell`: si la medición revela desbordes en componentes compartidos (modal, dock, tabla genérica), solo la sesión coordinadora puede tocarlos. ¿Quién asume ese trabajo y en qué HU entra? Por defecto: se anota en `PEDIDOS.md` y se atiende aparte, sin bloquear las HU de zona.

## Verificación de reglas FLIT

Formato Como/quiero/para: sí. AC en Gherkin: sí. SP Fibonacci: 3, 2, 5, 5 y 3. Sin placeholders. Trazabilidad a #14416: cada HU se crea como hija de la épica; en la descripción, referenciar `#14416`. Sprint: el siguiente al activo (activo = Sprint 18, destino = Sprint 19). AssignedTo humano: sí. DoR: la épica no requiere el tag; cada HU necesita `Refinement=true` (con el valor `"True"`, porque es una lista de texto) y Story Points antes de pasar a Active.
