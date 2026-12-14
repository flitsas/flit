# Épica #14724 · El organismo segmenta usuarios OT por cliente — recorrido UX

Delta sobre lo existente: `OtClientScope.tsx` (`ClientScopeFields`, `useOtEditClientScope`), `OtUsersSection.tsx` (modal «Invitar usuario») y `EditUserModal`. Selector múltiple: `MultiSelectBuscable` (ya admite `detalle` y `ariaLabel` por opción). Sin pantallas nuevas.

## 1. Actor y objetivo
- Super Admin / Admin OT: decide qué clientes ve cada usuario del OT, y reserva clientes para equipos concretos.
- Usuario OT con alcance: solo ve y actúa sobre trámites de sus clientes.

## 2. Cómo se ve hoy (línea base)
Fieldset «Clientes que gestiona», 2 radios en línea («Todos los clientes» / «Clientes específicos»), selector con chips y buscador «Buscar cliente por nombre o NIT», ayuda de 10 px bajo el grupo. Admin OT restringido: radio «Todos» deshabilitado + nota «Solo puedes asignar los clientes que tú gestionas.». Fila propia: texto «No puedes cambiar tu propio alcance…». El listado de usuarios muestra «Todos los clientes» / «N clientes».

## 3. Qué cambia (delta)
1. Aparece un tercer radio: **«Todos excepto reservados»**.
2. En la lista de clientes, cada cliente reservado muestra **«Reservado por …»**.
3. Mensaje de éxito explícito: **«Asignación de clientes guardada.»**
4. Mensaje y pantalla de **fuera de alcance** en detalle y en acciones.
5. Filtro Empresa de la bandeja limitado al alcance, con aviso al limpiarse.
6. Estado vacío de bandeja: «No hay trámites en tu alcance.»
7. Etiqueta del listado de usuarios: añadir «Todos excepto reservados».
8. El texto de ayuda de «Clientes específicos» deja de prometer lista cerrada de módulos.

## 4. Textos exactos

### 4.1 Radios (orden y ayuda; la ayuda cambia según el radio activo, un solo `<p>` bajo el grupo)
| Radio | Ayuda |
|---|---|
| Todos los clientes (default al invitar) | Verá todos los clientes del organismo, también los reservados y los que se agreguen después. |
| Todos excepto reservados | Verá los clientes que nadie tiene reservados, incluidos los que se agreguen después. |
| Clientes específicos | Solo verá y gestionará los clientes elegidos: en bandeja, tablero, reportes y demás. |

Notas para el PO sobre redacción: «excepto reservados» = clientes que algún usuario tiene asignado con «Clientes específicos». Se evita «solo» y «nunca» en la ayuda de «Todos excepto…» para no prometer de más (el reservado deja de verse en cuanto otro lo tiene asignado; si se libera, vuelve a verse). La ayuda de «Todos los clientes» añade «también los reservados» porque hoy no lo dice y es la diferencia clave entre las dos primeras opciones.

Etiqueta corta del listado de usuarios (`clientScopeLabel`): «Todos los clientes» / «Todos excepto reservados» / «1 cliente» / «N clientes».

### 4.2 Lista de clientes (solo visible con «Clientes específicos»)
- Opción libre: `Nombre · NIT 900…`
- Opción reservada: `Nombre · NIT 900… · Reservado por Ana Gómez` (1 persona) / `Reservado por Ana Gómez y 2 más` (≥2). Los nombres completos van en el nombre accesible y en `title`.
- «Reservado por …» es **informativo, no bloquea**: se puede elegir un cliente reservado (el actor puede compartirlo). Si el PO decide que reservar es exclusivo, se vuelve deshabilitado (ver decisiones abiertas).
- Invitaciones pendientes no reservan: no aparecen en «Reservado por».
- No se muestra el propio usuario editado como reservante de sus propios clientes.
- Se muestra el nombre de quien reserva solo al Super Admin/Admin OT que asigna (ya son los únicos con la sección). Admin OT restringido ve «Reservado por» solo de usuarios dentro de su alcance; si lo reserva alguien fuera de su alcance muestra «Reservado por otro usuario» (no filtra identidades).

### 4.3 Mensajes
| Situación | Texto |
|---|---|
| Éxito al guardar (editar) / al invitar con alcance | Asignación de clientes guardada. (toast de éxito; al invitar se mantiene el toast de invitación existente y no se duplica) |
| Sin clientes en «específicos» | Elige al menos un cliente o vuelve a «Todos los clientes». (existente; ahora menciona sin cambiar: ver 4.4) |
| Admin restringido, sin clientes | Elige al menos un cliente. (existente) |
| Propio alcance | No puedes cambiar tu propio alcance de clientes. Pídeselo a otro administrador. (existente) |
| Fuera de alcance | No tienes alcance sobre este trámite: el cliente no está en tu asignación. |
| Filtro Empresa limpiado | Se quitó el filtro de empresa: ese cliente ya no está en tu alcance. |
| Bandeja vacía por alcance | No hay trámites en tu alcance. |

### 4.4 Ajuste menor
El mensaje «Elige al menos un cliente o vuelve a «Todos los clientes».» se mantiene; no se menciona la tercera opción para no alargarlo.

## 5. Recorridos

### 5.1 Invitar usuario (Super Admin / Admin OT) — 0 pasos extra
1. Usuarios > **Invitar usuario** (modal normal). El radio «Todos los clientes» viene marcado (Admin OT restringido: «Clientes específicos», «Todos» y «Todos excepto reservados» deshabilitados con la nota existente).
2. Elige rol, correo (sin cambios). Si quiere segmentar: radio «Todos excepto reservados» (sin más campos) o «Clientes específicos» (abre selector con «Reservado por …»).
3. **Enviar invitación** → toast «Invitación enviada…» (existente). El alcance viaja en la misma petición; no hay toast adicional de asignación para evitar dos mensajes.

### 5.2 Editar usuario — mismo modal, sección «Clientes que gestiona»
1. Fila > **Acciones** > Editar. La sección carga el alcance actual (esqueleto).
2. Cambia radio y/o clientes. Si cambia a «Todos excepto reservados» no hay selector y el botón Guardar se habilita.
3. **Guardar** → se cierra el modal y toast «Asignación de clientes guardada.» (si solo se cambió el alcance; si también se editaron datos, un único toast con el texto de la edición existente y el de asignación no se repite).
4. Si el usuario editado es el propio: sin radios, texto existente.

### 5.3 Ver bandeja (usuario con alcance)
1. Entra a Bandeja OT: solo trámites de clientes en su alcance; tablero/Inicio, reportes y demás igual de recortados.
2. Filtro **Empresa** (barra de filtros estándar `TablaFiltrosBar`): lista solo clientes en alcance. Sin alcance restringido, lista completa menos la lógica de «todos excepto reservados» (solo los no reservados).
3. Si el valor guardado del filtro (persistido por usuario) ya no está en su alcance: se quita, se recarga y se muestra un aviso (`role="status"`, cierre automático 6 s o manual) «Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.» Ocurre al abrir la bandeja, no a mitad de sesión.
4. Sin resultados por alcance (sin filtros activos) → «No hay trámites en tu alcance.» Con filtros activos se mantiene el vacío existente de filtros («Sin resultados…» + «Limpiar filtros»); no se mezclan.

### 5.4 Abrir fuera de alcance (enlace directo, buscar por ID, notificación)
- **Detalle** (`/…/tramites/{id}`): pantalla completa dentro del layout, sin cabecera ni datos del trámite (ni placa, ni cliente, ni estado, ni título de pestaña con datos). Contenido: icono `ShieldOff` (lucide), título «Sin alcance», texto «No tienes alcance sobre este trámite: el cliente no está en tu asignación.», botón primario-enlace **Volver a la bandeja** (es navegación: `<Link>`). Código 403, `role="alert"`, foco en el título.
- **Buscar por ID** en bandeja: si el ID existe pero está fuera de alcance, resultado idéntico a «no hay resultados» de bandeja salvo cuando se abre el enlace: no revelar existencia en la lista. Al navegar al detalle por URL, aplica la pantalla anterior.
- **Acción** (Acciones de fila, botones del detalle, acciones masivas): llega 403 del servidor. Toast de error con el texto «No tienes alcance sobre este trámite: el cliente no está en tu asignación.» (duración estándar de error). Sin modal, no se pierde el contexto. En masivas, se omiten los fuera de alcance y el resumen los cuenta con el mismo texto.
- Los enlaces de correo/notificación de trámites fuera de alcance llevan a la misma pantalla.

## 6. Estados por pantalla
| Pantalla | Vacío | Cargando | Error | Lleno |
|---|---|---|---|---|
| Sección «Clientes que gestiona» (invitar/editar) | Sin clientes en el organismo: «Este organismo aún no tiene compañías cliente.» (existente); «específicos» sin elegidos: «Elige los clientes que podrá gestionar.» | Esqueleto + «Cargando alcance de clientes…» / «Cargando clientes…» | «No se pudo cargar el alcance de clientes.» / «No se pudo cargar la lista de clientes.» + Reintentar; guardado: «No se pudo guardar el alcance de clientes. Inténtalo de nuevo.» | Radios + lista con «Reservado por …» |
| Listado de usuarios | existente | existente | existente | Columna alcance con 4 etiquetas |
| Bandeja OT | «No hay trámites en tu alcance.» | Esqueleto de tabla existente | Error de carga existente + Reintentar | Tabla Trámites, filtro Empresa acotado |
| Filtro Empresa | Alcance sin clientes: lista vacía «Sin empresas en tu alcance» | Cargando opciones | Reintentar en el desplegable; el filtro no bloquea la tabla | Opciones en alcance |
| Detalle fuera de alcance | n/a | Esqueleto existente hasta que el servidor responde 403 | Si falla por red: error genérico existente (no se asume fuera de alcance) | Pantalla «Sin alcance» |

## 7. Controles e iconos
- Radios nativos en `fieldset` + `legend` (patrón actual). Orden: Todos / Todos excepto reservados / Específicos.
- «Reservado por …» como texto secundario en la opción (no un botón). Opcional icono `Lock` de 12 px decorativo (`aria-hidden`).
- Pantalla sin alcance: `ShieldOff`. Volver: enlace. Guardar/Enviar: botones.
- Sin pantallas ni modales nuevos; modal normal, no lateral.

## 8. Accesibilidad
- `fieldset`+`legend` ya forman el radio group; añadir `aria-describedby` apuntando a la ayuda activa (`<p id>`), que se anuncia al cambiar de radio (`aria-live="polite"`).
- Cada casilla de cliente: nombre accesible `Nombre (NIT 900…), reservado por Ana Gómez` (vía `ariaLabel`), así el lector anuncia la reserva sin depender del color. «Reservado por» nunca solo con color/icono.
- Flechas del teclado cambian de radio (comportamiento nativo). Radios deshabilitados conservan la nota con `aria-describedby` (existente).
- Toasts de éxito `role="status"`, errores `role="alert"`. Aviso del filtro limpiado: `role="status"`.
- Pantalla sin alcance: foco al `h1`, `role="alert"` en el texto, contraste con tokens de `globals.css`.

## 9. Celular (375 px)
- Los 3 radios pasan a columna (`flex-col` bajo `sm`), cada uno con área táctil mínima 44 px (label con `min-h-11`).
- «Reservado por …» baja a segunda línea dentro del chip/opción, con `line-clamp-2` y nombre completo en `title`/nombre accesible; nunca desborda horizontalmente.
- Modal: ancho completo con margen estándar, el selector con `max-h-44` y scroll interno; botones Guardar/Cancelar apilados sin tapar la lista.
- Aviso de filtro y vacío de bandeja: texto en 1 columna, sin tabla horizontal extra; pantalla «Sin alcance» centrada, botón a ancho completo.
- Probar a 375/768/1440 (responsive-web-agent).

## 10. Decisiones abiertas para el PO
1. ¿«Reservado por» es solo informativo (propuesto) o impide elegir ese cliente en «Clientes específicos» para otro usuario?
2. Nombre de la tercera opción: «Todos excepto reservados» (propuesto) vs «Sin reservados».
3. ¿Admin OT restringido ve nombres de quienes reservan fuera de su alcance? (propuesto: «otro usuario»).
4. ¿Mostrar la pantalla «Sin alcance» también al buscar un ID fuera de alcance, o tratarlo como «no encontrado» (propuesto, para no confirmar existencia)?
5. ¿El usuario con «Todos excepto reservados» que hoy ve un trámite de un cliente que luego se reserva pierde acceso de inmediato? (propuesto: sí; el aviso del filtro cubre el caso visible).
