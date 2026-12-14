# HU-B1 — UI de asignación: tres modos, «Reservado por …», reglas del actor (borrador local)

| Campo | Valor |
|---|---|
| Título | `[FRONTEND] – Administración OT – Asignar «Todos excepto reservados» y ver «Reservado por …» en Usuarios` |
| Story Points | 5 |
| Depende de | A4 desplegada en DEV (y A1-A3, A5 antes). Independiente de B2 y B3 |
| Agente | frontend-agent (+ responsive-web-agent a 375/768/1440) |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | **Manual: aplica** (flit-manual-updater): artículo de usuarios OT en `frontend/lib/manual/`, capturas y `pnpm manual:export` en la misma sesión |

## Title

```
[FRONTEND] – Administración OT – Asignar «Todos excepto reservados» y ver «Reservado por …» en Usuarios
```

## Description (HTML)

```html
<p><b>Como</b> Super Admin o Admin OT<br>
<b>quiero</b> elegir entre «Todos los clientes», «Todos excepto reservados» y «Clientes específicos» al invitar o editar un usuario, viendo qué clientes ya están reservados y por quién<br>
<b>para</b> repartir los clientes entre equipos sin pisarme con otros usuarios.</p>
<p><b>Contexto técnico (recorrido UX, sin pantallas ni modales nuevos):</b></p>
<ul>
<li><code>frontend/components/admin/transit-offices/OtClientScope.tsx</code>: tercer radio en el orden Todos / Todos excepto reservados / Específicos; un solo <code>&lt;p&gt;</code> de ayuda según el radio activo, con <code>aria-describedby</code> y <code>aria-live="polite"</code>. Ayudas exactas: «Verá todos los clientes del organismo, también los reservados y los que se agreguen después.» / «Verá los clientes que nadie tiene reservados, incluidos los que se agreguen después.» / «Solo verá y gestionará los clientes elegidos: en bandeja, tablero, reportes y demás.». Con «excepto reservados» no hay selector y Guardar se habilita. Se actualizan <code>clientScopeLabel</code>, <code>toClientScopeInput</code> e <code>isClientScopeValid</code>.</li>
<li>Selector (<code>MultiSelectBuscable</code> con <code>detalle</code> y <code>ariaLabel</code>): cliente reservado con «Nombre · NIT … · Reservado por Ana Gómez» o «… y 2 más»; nombres completos en <code>title</code> y nombre accesible; sin el propio usuario editado (<code>excludeUserId</code>); «Reservado por otro usuario» si no se puede identificar; solo informa, no bloquea.</li>
<li>Reglas del actor restringido en la UI (espejo de A4, el servidor manda): con lista, «Todos» y «Todos excepto reservados» deshabilitados con la nota «Solo puedes asignar los clientes que tú gestionas.»; actor «excepto reservados»: «Todos» deshabilitado. Fila propia sin radios (texto existente).</li>
<li><code>OtUsersSection.tsx</code>: columna de alcance con «Todos los clientes» / «Todos excepto reservados» / «1 cliente» / «N clientes»; default «Todos los clientes» al invitar; toast «Asignación de clientes guardada.» al editar (un único toast si también se editaron datos; al invitar se mantiene el toast de invitación sin duplicar).</li>
<li><code>frontend/lib/api/admin-ot-security.ts</code>: <code>OtClientScopeMode</code>, <code>reservedBy</code>, <code>excludeUserId</code>. Mensajes de error existentes se conservan («No se pudo guardar el alcance de clientes. Inténtalo de nuevo.»).</li>
<li>Celular 375 px: radios en columna con <code>min-h-11</code> (44 px), «Reservado por …» en segunda línea con <code>line-clamp-2</code>, selector <code>max-h-44</code> con scroll interno, botones apilados sin tapar la lista. Tests: <code>OtUsersSection.client-scope.test.tsx</code> y demás <code>OtUsersSection.*.test.tsx</code>.</li>
</ul>
<p><b>NFR:</b> accesibilidad (fieldset/legend, nombre accesible con la reserva, no depender solo del color o icono); el nombre de quien reserva solo se muestra a quienes ya tienen la sección (Super Admin / Admin OT), sin correo; reutilizar patrones de mandatos (modal normal, no lateral). Prohibido salir a producción antes de que el backend (A1-A5) esté desplegado: la UI no debe ofrecer el modo contra un servidor que no lo conoce.</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: tres radios y ayuda
Dado el modal Invitar usuario o Editar usuario de un Admin OT sin restricción
Cuando abre la sección «Clientes que gestiona»
Entonces ve tres radios en el orden Todos / Todos excepto reservados / Específicos
Y la ayuda cambia con el radio activo con el texto exacto definido
Y «Todos los clientes» viene marcado al invitar

AC2 - positivo: excepto reservados sin selector
Dado el radio «Todos excepto reservados»
Cuando lo selecciona
Entonces no aparece selector de clientes y el botón Guardar queda habilitado
Y al guardar se envía mode = 'excepto_reservados' sin clientTenantIds

AC3 - positivo: Reservado por
Dado el radio «Clientes específicos» y un cliente reservado por Ana Gómez
Cuando abre la lista
Entonces la opción muestra «Reservado por Ana Gómez» (o «Ana Gómez y 2 más»)
Y se puede elegir igualmente (solo informa)
Y el nombre accesible incluye la reserva

AC4 - borde: sin autorreferencia ni invitaciones
Dado que el usuario editado es el reservante de un cliente, o hay una invitación pendiente
Cuando abre la lista
Entonces ese cliente no muestra «Reservado por» con su propio nombre ni con el invitado pendiente

AC5 - positivo: reglas del actor restringido
Dado un actor con lista
Cuando abre la sección
Entonces «Todos» y «Todos excepto reservados» están deshabilitados con la nota existente
Y dado un actor excepto_reservados, «Todos» está deshabilitado y los otros dos disponibles

AC6 - negativo: propio alcance
Dado la fila del propio usuario
Cuando abre Editar
Entonces no hay radios y se muestra el texto existente

AC7 - positivo: mensajes
Dado que cambia solo el alcance en edición y guarda
Cuando el servidor responde éxito
Entonces el modal se cierra y aparece el toast «Asignación de clientes guardada.»
Y si el servidor responde 403 CLIENT_SCOPE_EXCEEDS_ACTOR o falla, muestra «No se pudo guardar el alcance de clientes. Inténtalo de nuevo.» sin cerrar el modal

AC8 - positivo: listado
Dado un usuario en modo excepto_reservados
Cuando se ve el listado de usuarios
Entonces la columna de alcance dice «Todos excepto reservados»

AC9 - negativo, fail-closed del contrato
Dado un mode desconocido recibido del servidor
Cuando la UI lo renderiza
Entonces no lo muestra como «Todos los clientes» sino con un estado de error o etiqueta neutra
Y no envía un valor que el servidor no conozca

AC10 - borde: 375 px
Dado un celular de 375 px
Cuando abre el modal
Entonces los radios van en columna con área táctil de 44 px
Y «Reservado por …» no desborda horizontalmente

AC11 - manual
Dado el cambio visible
Cuando se cierra la HU
Entonces el artículo del manual de usuarios OT está actualizado y regenerado, o consta «Manual: N/A — motivo»
</pre>
```
