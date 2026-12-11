# HU-A4 — Reglas de asignación, invitaciones, auditoría, client-companies con reservedBy y OpenAPI (borrador local)

| Campo | Valor |
|---|---|
| Título | `[BACKEND] – Administración OT – Asignar el modo «Todos excepto reservados»: reglas del actor, invitaciones y «Reservado por»` |
| Story Points | 5 |
| Depende de | A1, A2 (y A3 mergeada en la misma rama antes de habilitar el modo). Bloquea B1 |
| Agente | backend-agent |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | N/A — el cambio visible se documenta en B1 |

## Title

```
[BACKEND] – Administración OT – Asignar el modo «Todos excepto reservados»: reglas del actor, invitaciones y «Reservado por»
```

## Description (HTML)

```html
<p><b>Como</b> Super Admin o Admin OT<br>
<b>quiero</b> asignar «Todos excepto reservados» al editar, invitar o invitar en masa, y saber qué usuarios reservan cada cliente<br>
<b>para</b> segmentar equipos sin que un administrador restringido amplíe su propio alcance.</p>
<p><b>Contexto técnico:</b></p>
<ul>
<li>Constante <code>OtClientScopeModes.ExceptoReservados</code>; <code>IsValid</code> y <code>SetAsync/GetAsync/GetSummariesAsync</code> en <code>OtUserClientScopeRepository</code> aceptan el modo nuevo (<code>clientTenantIds</code> se ignora con «todos» y «excepto_reservados»). Es la HU que <b>expone</b> el modo en la API, por eso solo se habilita con A2 y A3 ya migrados.</li>
<li>Reglas del actor (<code>OtActorClientScope.Exceeds</code> reescrito sobre <code>OtClientRestriction.Allows</code>): sin restricción da cualquier modo; con lista (<code>Specific</code>) no da «todos» ni «excepto_reservados» y solo ids de su lista; con <code>ExceptReserved</code> no da «todos», sí da «excepto_reservados» y «específicos» con ids que alcanza (no reservados por otros). Nadie cambia su propio alcance; solo Super Admin y Admin OT asignan.</li>
<li>Herencia al invitar (<code>InheritFromActor</code>): actor con lista hereda la lista; actor «excepto_reservados» hereda el modo (no una foto de ids). Se escribe en <code>admin.ot_invitation_client_scopes</code>; aplica también a <code>BulkInvitationService</code>. Default al invitar: «todos».</li>
<li><code>GET /api/v1/admin/ot/client-companies</code>: query opcional <code>excludeUserId</code> y, por cliente, <code>reservedBy: [{ userId, name }]</code> (solo nombre visible, sin correo ni documento; solo clientes que el actor ve; sin reservar el propio usuario editado ni invitaciones pendientes). Para un actor restringido, quien reserva fuera de su alcance se devuelve como «otro usuario» sin identidad.</li>
<li>Auditoría <code>CLIENT_SCOPE_CHANGED</code> solo en el usuario editado, con código corto para el modo nuevo.</li>
<li>Errores: <code>CLIENT_SCOPE_INVALID_MODE</code> (mensaje actualizado) y <code>CLIENT_SCOPE_EXCEEDS_ACTOR</code> (403). Archivos: <code>OtUserClientScopeHandlers.cs</code>, <code>OtUserClientScopeRepository.cs</code>, <code>OtInvitationClientScopeActivationHook.cs</code>, <code>BulkInvitationService.cs</code>, <code>AdminOtEndpoints.cs</code> (<code>ClientScopeError</code>, <code>ListClientCompaniesAsync</code>, invitaciones ~2742-2880, listado ~3056) y <code>contracts/openapi/core-api.v1.yaml</code> (PUT/GET <code>client-scope</code>, <code>client-companies</code>, invitar, invitación masiva, listado de usuarios).</li>
</ul>
<p><b>NFR:</b> seguridad: validar el rol en el servidor, no confiar en el modo que envíe el cliente; <code>reservedBy</code> solo para Admin OT/Super Admin del mismo organismo (Habeas Data, Ley 1581: nombre visible, sin PII adicional); rendimiento: el cálculo de «reservado por» reutiliza <code>OtClientReservations</code> en una sola consulta agrupada por cliente, sin consulta por fila. Orden de despliegue: esta HU y A1-A3 y A5 salen antes que cualquier cambio de UI.</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: asignar el modo nuevo
Dado un Super Admin o Admin OT sin restricción
Cuando hace PUT client-scope de un usuario con mode = 'excepto_reservados'
Entonces el servidor lo guarda y responde éxito
Y GET client-scope y el listado de usuarios devuelven el modo con clientCount = 0

AC2 - positivo: invitar con modo nuevo e invitación masiva
Dado un Admin OT sin restricción
Cuando invita un usuario, o hace invitación masiva, con clientScope.mode = 'excepto_reservados'
Entonces la invitación guarda su cabecera de modo
Y al aceptar la cuenta nace con ese modo

AC3 - positivo: default al invitar
Dado una invitación sin clientScope
Cuando se acepta
Entonces el usuario queda con mode = 'todos' explícito

AC4 - negativo: actor con lista
Dado un Admin OT con modo especificos
Cuando intenta dar 'todos' o 'excepto_reservados', o ids fuera de su lista
Entonces recibe 403 CLIENT_SCOPE_EXCEEDS_ACTOR y no se guarda nada

AC5 - positivo y negativo: actor excepto_reservados
Dado un Admin OT con modo excepto_reservados
Cuando asigna 'excepto_reservados' o 'especificos' con ids que alcanza
Entonces se guarda
Y cuando asigna 'todos' o un cliente reservado por otro, recibe 403 CLIENT_SCOPE_EXCEEDS_ACTOR

AC6 - positivo: herencia al invitar
Dado un actor excepto_reservados que invita
Cuando la invitación no trae alcance explícito
Entonces el invitado hereda el modo excepto_reservados (no una lista de ids)
Y si el actor tiene lista, el invitado hereda esa lista

AC7 - negativo: propio alcance y roles
Dado cualquier usuario
Cuando intenta cambiar su propio alcance
Entonces recibe el error existente y no se guarda
Y un rol distinto de Super Admin y Admin OT recibe 403 al asignar

AC8 - negativo: modo inválido
Dado un valor de modo distinto de los tres válidos
Cuando se llama al PUT
Entonces responde CLIENT_SCOPE_INVALID_MODE con el mensaje actualizado

AC9 - positivo: reservedBy
Dado C1 reservado por U2 y U3 activos con especificos, y una invitación pendiente de U4 con C1
Cuando se pide client-companies con excludeUserId = U2
Entonces C1 trae reservedBy con solo U3 (nombre visible)
Y no incluye a U2 ni a U4, ni correo ni documento

AC10 - borde: actor restringido y reservante fuera de su alcance
Dado un actor restringido y un cliente reservado por alguien que el actor no ve
Cuando pide client-companies
Entonces el cliente aparece como reservado por «otro usuario» sin identidad
Y los clientes que el actor no ve no aparecen

AC11 - positivo: auditoría
Dado un cambio de alcance de U2
Cuando se guarda
Entonces queda un solo registro CLIENT_SCOPE_CHANGED en U2
Y no se crean registros en otros usuarios afectados

AC12 - negativo, fail-closed del contrato
Dado que el servidor guarda el modo excepto_reservados
Cuando se despliega
Entonces A2 y A3 ya migraron todos los consumidores
Y ningún usuario con el modo nuevo ve datos de clientes reservados por otros desde el primer momento

AC13 - contrato
Dado contracts/openapi/core-api.v1.yaml
Cuando se valida
Entonces documenta el enum de tres valores, excludeUserId, reservedBy y los errores nuevos
</pre>
```
