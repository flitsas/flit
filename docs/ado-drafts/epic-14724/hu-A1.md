# HU-A1 — DDL 216, entidades EF, backfill y hook de activación (borrador local)

| Campo | Valor |
|---|---|
| Título | `[BACKEND] – Administración OT – Esquema del modo «excepto_reservados»: DDL 216, backfill y alta explícita de alcance` |
| Story Points | 5 |
| Depende de | Ninguna. Bloquea A2, A3, A4 |
| Agente | database-agent (DDL/migración) + backend-agent (entidades, hook) |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | N/A — sin cambio visible para el usuario |

## Title

```
[BACKEND] – Administración OT – Esquema del modo «excepto_reservados»: DDL 216, backfill y alta explícita de alcance
```

## Description (HTML)

```html
<p><b>Como</b> Super Admin o Admin OT<br>
<b>quiero</b> que la base de datos admita el modo de alcance «Todos excepto reservados» y que todo usuario del organismo tenga su alcance escrito de forma explícita<br>
<b>para</b> poder segmentar usuarios por cliente sin que ningún usuario quede en un estado indefinido.</p>
<p><b>Contexto técnico:</b> DDL <code>216-HU{n}-ot-alcance-modo-excepto-reservados.sql</code> (el máximo libre confirmado es 211; 209-215 reservados) más migración EF con Designer (o atributos <code>[DbContext]/[Migration]</code> inline, o no corre).</p>
<ul>
<li><code>admin.ot_user_client_scopes.mode</code> pasa a <code>varchar(24)</code> y el CHECK acepta <code>todos</code>, <code>especificos</code> y <code>excepto_reservados</code> (sin reescritura de tabla).</li>
<li>Índice parcial <code>ix_ot_user_client_scopes_office_especificos</code> sobre <code>(transit_office_id) INCLUDE (user_id) WHERE mode = 'especificos'</code>.</li>
<li>Tabla nueva <code>admin.ot_invitation_client_scopes(invitation_id, mode)</code>, FK a <code>security.user_invitations</code> con cascade, CHECK <code>mode = 'excepto_reservados'</code>, sin RLS ni trigger de auditoría (igual que DDL 197/198). Solo se escribe con el modo nuevo; «específicos» sigue en la tabla hija y «todos» sigue siendo ausencia.</li>
<li>Backfill idempotente: cada usuario del organismo sin fila queda con <code>todos</code> explícito (confirmar el nombre real de la tabla de perfiles de OT y las columnas de <code>identity.users</code>; correr con <code>row_security = off</code> si hace falta).</li>
<li><code>OtInvitationClientScopeActivationHook</code> escribe siempre una fila al activar la cuenta (<code>todos</code> por defecto) y copia el modo de la cabecera de invitación cuando exista.</li>
<li>Entidades y configuración: <code>OtUserClientScopeEntity</code>/<code>OtUserClientScopeConfiguration</code> (<code>HasMaxLength(24)</code>), nueva <code>OtInvitationClientScopeEntity</code> + configuración, <code>FlitDbContext</code>, constante <code>OtClientScopeModes.ExceptoReservados</code>, snapshot y Designer.</li>
<li>Verificar el largo de <code>security.user_permission_audit.reason_code</code>: la cadena <code>antes&gt;despues:n</code> crece con el modo nuevo (usar código corto <code>exc</code> si no cabe).</li>
</ul>
<p><b>Decisión vigente:</b> la ausencia de fila sigue significando «todos» (compatibilidad, rollback seguro); el backfill solo lo hace explícito.</p>
<p><b>NFR:</b> el DDL pasa <code>db-schema-validator</code>; sin PII nueva; el backfill es idempotente y se prueba sobre copia de PDN (conteo antes/después = usuarios OT sin fila). El <code>down</code> solo revierte CHECK y ancho si no hay filas con el modo nuevo. <b>Riesgo de despliegue:</b> código previo que lea una fila <code>excepto_reservados</code> la trataría como «sin restricción»; por eso esta HU no expone el modo en ninguna API (lo hace A4, después de migrar los consumidores en A2/A3).</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: el esquema acepta el modo nuevo
Dado que la migración 216 se aplicó sobre una base con el esquema previo
Cuando se inserta en admin.ot_user_client_scopes una fila con mode = 'excepto_reservados'
Entonces la inserción es válida
Y el CHECK sigue rechazando cualquier otro valor distinto de todos, especificos y excepto_reservados

AC2 - positivo: backfill explícito
Dado un organismo con usuarios activos sin fila en admin.ot_user_client_scopes
Cuando se ejecuta el backfill
Entonces cada uno queda con una fila mode = 'todos' para ese organismo
Y los usuarios que ya tenían fila conservan su modo y sus clientes

AC3 - borde: idempotencia
Dado que el backfill ya se ejecutó
Cuando se ejecuta de nuevo
Entonces no crea filas duplicadas ni modifica filas existentes
Y la migración completa se puede reaplicar sin error

AC4 - positivo: alta explícita al activar la cuenta
Dado una invitación aceptada sin cabecera de alcance ni clientes
Cuando el hook de activación crea la cuenta
Entonces escribe una fila con mode = 'todos' para el organismo
Y el usuario ve lo mismo que veía antes del cambio

AC5 - positivo: herencia del modo desde la invitación
Dado una invitación con cabecera mode = 'excepto_reservados'
Cuando la cuenta se activa
Entonces el usuario queda con mode = 'excepto_reservados' y sin clientes asociados

AC6 - negativo: la cabecera no admite otros modos
Dado la tabla admin.ot_invitation_client_scopes
Cuando se intenta insertar mode = 'todos' o mode = 'especificos'
Entonces la base lo rechaza por el CHECK

AC7 - borde: eliminar la invitación
Dado una invitación con cabecera de alcance
Cuando se elimina la invitación
Entonces la cabecera se elimina en cascada

AC8 - negativo, fail-closed del contrato: sin exposición anticipada
Dado que A2 (contrato OtClientRestriction) todavía no está en la rama
Cuando se revisa la API de esta HU
Entonces ningún endpoint permite escribir mode = 'excepto_reservados'
Y el modo solo puede existir en base de datos por la migración

AC9 - borde: migración descubierta y reversible
Dado la migración EF con Designer o atributos inline
Cuando se ejecuta dotnet ef database update en una base limpia y en una con datos
Entonces corre en ambas
Y el down solo revierte CHECK y ancho cuando no existen filas con el modo nuevo
</pre>
```
