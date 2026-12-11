# ADR-0099 — Alcance de usuarios OT: modo «Todos excepto reservados»

- **Estado:** Propuesto (aprobación exclusiva del Líder Técnico humano)
- **Fecha:** 2026-12-11
- **Épica:** #14724 (FLIT - EVOLUTION)
- **Supersedes:** ninguno (extiende el alcance por usuario OT de la mejora del 17/11, DDL 197/198)
- **Número:** confirmar contra ramas al abrir el PR (máximo visto: ADR-0098)

## Contexto
`admin.ot_user_client_scopes` admite `todos`|`especificos`, y el resolver devuelve una lista permitida (`null` = sin restricción). Se requiere un tercer modo: todo el OT excepto los clientes que algún usuario activo del OT tiene en `especificos`.

## Decisión
1. Nuevo modo `excepto_reservados` (CHECK ampliado, `mode` a `varchar(24)`).
2. El resolver deja de devolver una lista permitida y devuelve `OtClientRestriction` (lista permitida **o** lista excluida); cada consumidor la aplica a su propio universo. Es un cambio de tipo deliberado: el compilador obliga a migrar todos los consumidores y evita el fail-open de leer el modo nuevo como «sin restricción».
3. Los clientes reservados se calculan por consulta en cada petición (sin vista, función ni tabla materializada, sin caché entre peticiones): efecto inmediato al reservar, desactivar o eliminar.
4. Fuera de alcance responde 403 `OT_PROCEDURE_OUT_OF_SCOPE` (antes 404), mediante excepción de dominio mapeada por un filtro de endpoint.
5. Ausencia de fila sigue significando `todos`; el backfill solo hace explícito el estado.

## Alternativas descartadas
- Lista permitida = convenio − reservados: pierde trámites históricos de clientes sin convenio y acopla el resolver al convenio.
- Tabla materializada de reservas: deriva en cada ciclo de vida del usuario.
- Función SQL `SECURITY DEFINER`: patrón inexistente en el repo y regla «activo» duplicada.
- Estado `OutOfScope` por handler: 13 sitios de cambio frente a un filtro.

## Consecuencias
- Positivas: semántica fiel a «todo excepto», clientes nuevos entran solos, un único punto de decisión del 403.
- Negativas: ~15 sitios cambian de tipo; el 403 confirma la existencia de un trámite (aceptado por el PO); no se puede revertir el backend con filas del modo nuevo sin antes devolver a esos usuarios a `todos`.
- Operativas: desplegar backend completo antes de exponer el modo en la UI.

## Cumplimiento
Solo reduce visibilidad; sin PII nueva (el nombre visible de quien reserva se muestra únicamente a Admin OT/Super Admin del mismo OT). Sin dependencias nuevas.

## Cumplimiento de convenciones de datos
**Excepción registrada — `admin.ot_invitation_client_scopes`** (DDL 216): la tabla NO lleva `tenant_id`, RLS, `row_version`, trigger de auditoría ni borrado lógico (`deleted_at`); su PK es `invitation_id`.

Justificación:
- Precedente directo: `admin.ot_invitation_client_scope_clients` (DDL 198) y `admin.ot_user_client_scopes` / `ot_user_client_scope_clients` (DDL 197) ya operan sin RLS, con la misma razón (la app conecta como owner y el aislamiento lo da el filtro por OT en el repositorio; la RLS sería nominal).
- Es una tabla cabecera 1:1 de la invitación (`invitation_id` es PK y FK a `security.user_invitations`): el tenant se hereda de la invitación y repetirlo duplicaría el dato.
- Ciclo de vida atado a la invitación: `ON DELETE CASCADE`; no hay historia propia que conservar (por eso sin soft delete ni `row_version`: solo se inserta y se borra en cascada o se consume al aceptar).
- Sin trigger `trg_audit_log`: la función lee `NEW.id` y la tabla no tiene columna `id`. El cambio efectivo queda auditado en `security.user_permission_audit` (`CLIENT_SCOPE_CHANGED`) al materializarse el alcance del usuario.
- Sin PII (solo identificadores y el modo).

Esta excepción requiere la aprobación del Líder Técnico humano junto con el ADR; mientras tanto el estado sigue en Propuesto.

## Rollback (hallazgo de seguridad)
**No revertir el binario del backend mientras existan filas `excepto_reservados`**: un backend anterior a esta épica no conoce el modo y lo leería como «sin restricción» (fail-open), mostrando todos los clientes del OT. El `Down` de la migración 216 se niega a ejecutarse si existen esas filas (usuarios o cabeceras de invitación).

Orden obligatorio antes de revertir:
1. Verificar:
```sql
SELECT count(*) FILTER (WHERE mode = 'excepto_reservados') AS usuarios_excepto,
       (SELECT count(*) FROM admin.ot_invitation_client_scopes) AS cabeceras_invitacion
FROM admin.ot_user_client_scopes;
```
2. Convertir a `todos` (o a `especificos` con lista si el OT lo exige; `todos` es lo más amplio, así que revisar con el Admin OT antes) y limpiar las cabeceras:
```sql
BEGIN;
UPDATE admin.ot_user_client_scopes
   SET mode = 'todos', updated_at = now()
 WHERE mode = 'excepto_reservados';
DELETE FROM admin.ot_invitation_client_scopes;
COMMIT;
```
3. Repetir la verificación del paso 1 (ambos conteos en 0) y solo entonces revertir el binario y/o ejecutar el `Down`.

Desplegar el backend completo (A1–A4) antes de exponer el modo en la UI sigue siendo la mitigación principal.
