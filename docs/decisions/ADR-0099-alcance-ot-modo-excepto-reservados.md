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
