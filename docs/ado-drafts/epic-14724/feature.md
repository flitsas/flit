# Feature — Épica #14724 · El organismo segmenta usuarios OT por cliente (borrador local, no registrado en ADO)

> Proyecto ADO: FLIT - EVOLUTION. Autor de la épica: Andrés Jiménez Guerra.
> Sprint: el siguiente al activo (lo fija la sesión principal). Tags: `DOR`. `Custom.Refinement = "True"` (string).
> AssignedTo: humano (no agente). Una sola rama/PR por Feature (regla vigente).
> Diseño: `docs/design/epica-14724-segmentar-ot-cliente.md` · ADR-0099 (Propuesto) · UX: `docs/design/epica-14724-recorrido-ux.md`.

## Título

`[Administración OT] - Segmentar usuarios OT por cliente: modo «Todos excepto reservados»`

## Objetivo (HTML)

```html
<p><b>OBJETIVO</b></p>
<p>Permitir que el Super Admin y el Admin OT segmenten a los usuarios de un organismo de tránsito por cliente con un tercer modo, <b>«Todos excepto reservados»</b>: el usuario ve todo el organismo menos los clientes que algún usuario activo tiene asignados con «Clientes específicos». Así un equipo concreto atiende clientes concretos y el resto del organismo atiende los demás, sin mantener listas a mano cuando entran clientes nuevos.</p>
```

## Description (HTML)

```html
<p><b>DESCRIPTION</b></p>
<p><b>Línea base (ya en producción desde el 17/11, PRs #904/#905/#909):</b> cada usuario OT tiene alcance de clientes <i>todos</i> o <i>específicos</i> (tablas <code>admin.ot_user_client_scopes</code> y <code>admin.ot_user_client_scope_clients</code>), resuelto por <code>IOtUserClientScopeResolver</code> y aplicado en bandeja, tablero, consultas, reportes, revocatorias, consolidados, Quipux y mandatarios. Esta Feature es un <b>delta</b> sobre eso.</p>
<p><b>Qué se agrega:</b></p>
<ul>
<li>Tercer modo <code>excepto_reservados</code>. Reservan solo los usuarios designados <i>activos</i> con modo «específicos» (una invitación pendiente no reserva; puede haber varios designados por cliente). El cliente se libera al desactivar o eliminar al designado, no al suspenderlo por producto.</li>
<li>Los usuarios existentes pasan a «Todos» explícito (backfill); el valor por defecto al invitar es «Todos».</li>
<li>Se conserva el recorte por alcance en reportes, consultas, revocatorias, consolidados (también en procesos de fondo), Quipux y mandatarios, y el Inicio OT recibe el mismo recorte.</li>
<li>Reglas del actor restringido: quien tiene lista no puede dar «Todos» ni «Todos excepto reservados»; quien tiene «Todos excepto reservados» no puede dar «Todos», pero sí «Todos excepto reservados» y «específicos» dentro de lo que alcanza; el invitado de un actor «excepto reservados» hereda el modo. Nadie cambia su propio alcance; solo Super Admin y Admin OT asignan.</li>
<li>Fuera de alcance por URL, detalle o acción: 403 con «No tienes alcance sobre este trámite: el cliente no está en tu asignación.» y pantalla «Sin alcance» sin datos del trámite (hoy responde 404). En el buscador de la bandeja el trámite simplemente no aparece («No hay trámites en tu alcance.»).</li>
<li>«Reservado por …» en el selector de clientes: solo informa, no bloquea.</li>
<li>Filtro Empresa de la bandeja limitado al alcance; si llega un valor fuera de alcance se limpia con el aviso «Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.»</li>
<li>Confirmación «Asignación de clientes guardada.» al editar. Auditoría solo en el usuario editado.</li>
</ul>
<p><b>Decisión técnica clave (ADR-0099):</b> el resolver deja de devolver una lista permitida y devuelve <code>OtClientRestriction</code> (lista permitida o lista excluida), de modo que el compilador obliga a migrar todos los consumidores y el modo nuevo nunca se lee como «sin restricción» (fail-closed). Los reservados se calculan por consulta en cada petición, sin caché entre peticiones, para que el efecto sea inmediato. DDL 216.</p>
<p><b>Orden de despliegue:</b> backend completo (HUs A1-A5) antes de exponer el modo en la UI (HUs B1-B3). No revertir el backend con filas <code>excepto_reservados</code> sin devolver antes a esos usuarios a «Todos».</p>
<p><b>Alcance:</b> 5 HUs backend (A1-A5) + 3 HUs frontend (B1-B3) = 8 HUs, 33 SP.</p>
```

## Criterios funcionales (HTML)

```html
<p><b>CRITERIOS FUNCIONALES</b></p>
<ol>
<li>El Super Admin o Admin OT puede asignar a un usuario del organismo el modo «Todos excepto reservados» al invitarlo, al editarlo y en invitación masiva.</li>
<li>Un usuario en «Todos excepto reservados» no ve, en ninguna superficie, trámites de clientes que otro usuario activo tiene en «Clientes específicos»; sí ve los clientes nuevos que ingresen al organismo.</li>
<li>Al desactivar o eliminar al usuario designado, sus clientes vuelven a verse en la siguiente petición; suspenderlo por producto no los libera. Una invitación pendiente no reserva.</li>
<li>El recorte aplica en bandeja, tablero e Inicio OT, consultas, reportes, métricas, revocatorias, consolidados (incluidos procesos de fondo), Quipux y mandatarios; ningún consumidor trata el modo nuevo como «sin restricción».</li>
<li>Abrir o accionar un trámite fuera de alcance responde 403 con el texto definido y sin datos; un trámite inexistente o de otro organismo sigue respondiendo 404.</li>
<li>Las reglas de asignación del actor restringido se cumplen en edición, invitación e invitación masiva; nadie cambia su propio alcance.</li>
<li>La UI muestra los tres modos con la ayuda exacta del recorrido UX, «Reservado por …», la etiqueta «Todos excepto reservados» en el listado y los mensajes definidos, usable a 375 px.</li>
<li>El usuario ve «Sin alcance» al abrir por URL un trámite fuera de alcance, un toast al accionarlo y el filtro Empresa acotado y limpiado con aviso.</li>
<li>Los usuarios existentes quedan con «Todos» explícito sin cambiar lo que ven hoy.</li>
</ol>
```

## DoR-Feature (10 criterios)

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Objetivo claro y valor de negocio | PASS | Sección Objetivo |
| 2 | Descripción con alcance y fuera de alcance | PASS | Delta explícito sobre la mejora del 17/11; no se reabren decisiones cerradas |
| 3 | Criterios funcionales verificables | PASS | 9 criterios |
| 4 | Diseño técnico disponible | PASS | `docs/design/epica-14724-segmentar-ot-cliente.md` |
| 5 | ADR creado en Propuesto | PASS | ADR-0099 (aprobación pendiente del Líder Técnico humano; número a confirmar contra ramas al abrir el PR) |
| 6 | Recorrido UX con textos y estados | PASS | `docs/design/epica-14724-recorrido-ux.md` |
| 7 | Descomposición en 8 HUs (límite 8) con SP Fibonacci y dependencias | PASS | 33 SP; ver `resumen.md` |
| 8 | Sin placeholders ni datos sensibles | PASS | Sin PII; `reservedBy` expone solo nombre visible a Admin OT/Super Admin del mismo OT |
| 9 | NFR (seguridad, Habeas Data, rendimiento) cubiertos | PASS | Notas NFR en cada HU; índice parcial y consulta de reservados medida |
| 10 | Sprint siguiente al activo y tag `DOR` | PENDIENTE de registro | Lo fija la sesión principal al crear en ADO; no asignar al sprint activo |

## Decisiones abiertas con valor por defecto (no bloquean; confirmar con el PO)

1. Suspender por producto (#14587) no libera la reserva (default aplicado en A2).
2. «Buscar por ID» en bandeja: solo detalle/acciones dan 403; la lista no revela existencia (default aplicado).
3. Origen del filtro Empresa «guardado»: el front lo confirma al empezar B3 (puede mover B3 de 2 a 3 SP si requiere persistencia nueva).
