# HU-A2 — Contrato OtClientRestriction, reservados y consumidores de consulta/métricas/fondo (borrador local)

| Campo | Valor |
|---|---|
| Título | `[BACKEND] – Administración OT – Contrato OtClientRestriction y cálculo de clientes reservados` |
| Story Points | 5 |
| Depende de | A1. Bloquea A3, A4, A5 |
| Agente | backend-agent |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | N/A — sin cambio visible |

## Title

```
[BACKEND] – Administración OT – Contrato OtClientRestriction y cálculo de clientes reservados
```

## Description (HTML)

```html
<p><b>Como</b> Super Admin o Admin OT<br>
<b>quiero</b> que el sistema calcule qué clientes están reservados y aplique ese recorte a cada usuario en «Todos excepto reservados»<br>
<b>para</b> que ese usuario nunca vea trámites, cifras ni reportes de clientes que otro usuario tiene designados.</p>
<p><b>Contexto técnico (ADR-0099):</b> hoy <code>OtUserClientScopeReader.ReadAsync</code> devuelve <code>null</code> (sin restricción) para todo modo distinto de «específicos», lo que haría fallar abierto el modo nuevo. Se cambia el contrato de forma que no compile hasta migrar todos los sitios:</p>
<ul>
<li><code>OtClientRestriction(Kind: Specific | ExceptReserved, Ids)</code> con <code>Allows</code> y <code>Apply</code> (sobre lista y sobre <code>IQueryable</code>). <code>Specific</code> con lista vacía no ve nada. <code>ExceptReserved</code> excluye los reservados por otros.</li>
<li><code>IOtUserClientScopeResolver.GetRestrictionAsync / GetRestrictionForUserAsync</code> devuelven <code>OtClientRestriction?</code>; <code>null</code> sigue siendo «sin restricción» solo para Super Admin, jobs e integraciones por API key.</li>
<li>Nueva clase <code>OtClientReservations</code> (Infrastructure): un único cálculo de «reservado» = scope del organismo con modo <code>especificos</code>, usuario <code>status = 'active'</code> y <code>deleted_at IS NULL</code>, excluyendo al propio usuario. No filtra por suspensión de producto. Sin caché entre peticiones (la caché por petición y organismo se conserva).</li>
<li><code>OtUserClientScopeReader</code> pasa a <code>internal</code> y es la única lectura; la usan el resolver, <code>ConsolidadoLoteAccessChecker</code> y <code>OtInvitationClientScopeActivationHook</code>.</li>
<li>Consumidores migrados en esta HU: <code>OtTenantScope</code> (<code>Intersect</code> a <code>Apply</code>), <code>OtQueryRepository</code>, <code>OtMetricsReadRepository</code>, <code>ReportePortalReadRepository</code> (~línea 134), <code>OtConsolidadoLoteEntregador</code> (~72) y <code>ConsolidadoLoteAccessChecker</code> (~113, revalida por ítem en segundo plano).</li>
<li>El resolver ya no depende del convenio: cada consumidor aplica el recorte sobre su propio universo (convenio efectivo en <code>OtTenantScope</code>).</li>
</ul>
<p><b>NFR rendimiento:</b> una consulta <code>SELECT DISTINCT</code> por petición y organismo, solo si el usuario está en el modo nuevo, apoyada en el índice parcial de A1; objetivo de milisegundos con decenas de usuarios y cientos de filas por organismo; verificar el plan con <code>EXPLAIN</code> y que el filtro <code>NOT IN</code> reciba una lista pequeña. Sin RLS en las tablas de alcance ni en <code>identity.users</code>, por lo que el cálculo no requiere <code>row_security = off</code>.</p>
<p><b>NFR seguridad / Habeas Data:</b> solo reduce visibilidad, sin PII nueva. El efecto es inmediato (la siguiente petición ya excluye el cliente recién reservado) y el proceso de fondo revalida por ítem, de modo que un lote consolidado creado antes de reservar no entrega trámites de un cliente reservado después.</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: el usuario excepto_reservados no ve reservados
Dado un organismo con los clientes C1, C2 y C3
Y un usuario activo U2 con modo especificos y C1 asignado
Y un usuario U1 con modo excepto_reservados
Cuando U1 consulta trámites, métricas, consultas, reportes PN y lotes consolidados
Entonces ve C2 y C3
Y no ve nada de C1

AC2 - positivo: clientes nuevos entran solos
Dado U1 con modo excepto_reservados
Cuando el organismo recibe un cliente nuevo C4 que nadie reservó
Entonces U1 lo ve sin ninguna acción adicional

AC3 - positivo: varios designados por cliente
Dado C1 asignado a U2 y a U3 en especificos
Cuando se desactiva U2
Entonces C1 sigue reservado por U3
Y U1 sigue sin verlo

AC4 - positivo: liberación inmediata
Dado C1 reservado solo por U2
Cuando U2 se desactiva o se elimina
Entonces en la siguiente petición U1 ve C1

AC5 - borde: la suspensión por producto no libera
Dado C1 reservado por U2
Cuando U2 queda suspendido por producto (HU #14587)
Entonces C1 sigue reservado y U1 no lo ve

AC6 - borde: la invitación pendiente no reserva
Dado una invitación pendiente de U4 con modo especificos y C2
Cuando U1 consulta su bandeja
Entonces U1 sigue viendo C2
Y C2 empieza a reservarse solo cuando U4 activa su cuenta

AC7 - borde: todo reservado
Dado que todos los clientes del organismo están reservados por otros
Cuando U1 consulta
Entonces ve cero trámites y cero cifras sin error
Y la lista no se interpreta como «sin restricción»

AC8 - negativo, fail-closed del contrato
Dado el modo excepto_reservados guardado para un usuario
Cuando cualquier consumidor del resolver evalúa su alcance
Entonces nunca recibe null por ese modo
Y un consumidor que no migre al tipo OtClientRestriction no compila
Y una lista Specific huérfana o vacía no ve nada

AC9 - positivo: sin restricción conservada
Dado un Super Admin, un job o una integración por API key
Cuando se resuelve su alcance
Entonces el resultado es null y ven todo como hoy

AC10 - borde: histórico fuera de convenio
Dado un trámite entregado de un cliente que ya no tiene convenio vigente y que nadie reservó
Cuando U1 lo consulta donde el repositorio no cruza el convenio
Entonces sigue visible (el resolver no acopla el convenio)

AC11 - borde: proceso de fondo
Dado un lote consolidado creado por U1 antes de que C1 fuera reservado
Cuando el entregador procesa el lote después de la reserva
Entonces omite los ítems de C1 al revalidar por ítem

AC12 - negativo: rendimiento
Dado un organismo con 50 usuarios y 500 filas de clientes asignados
Cuando se calcula el alcance de un usuario en el modo nuevo
Entonces se ejecuta una sola consulta de reservados por petición
Y el plan usa el índice parcial de A1

AC13 - cobertura
Dado la suite de pruebas
Cuando se ejecuta
Entonces existe al menos una prueba por consumidor migrado que verifica que un cliente reservado no aparece
</pre>
```
