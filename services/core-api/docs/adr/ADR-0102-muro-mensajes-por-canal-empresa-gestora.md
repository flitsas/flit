# ADR-0102: Muro de mensajes por canal con la empresa gestora

**Fecha**: 2026-12-14
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aprobación), Product Owner (alcance F#15070 / F#15071)
**Tags**: arquitectura, backend, frontend, seguridad, modulo-tramites, muro-mensajes
**Relacionado**: `ADR-0091-muro-mensajes-tramite-ot-superadmin.md` (Propuesto; se cita por nombre de archivo porque el número 0091 está duplicado con `docs/decisions/ADR-0091-diagnostico-llave-ia-cifrada-desde-configuracion-de-ia.md`). Este ADR **no** lo reemplaza: conserva sus decisiones A1, B1 y C1 y **enmienda** su alcance («Gestor, cliente y demás: no ven el muro», §Consecuencias «separación estricta… usuarios de empresa gestora»). Si el Líder Técnico prefiere enmendar el ADR-0091 en lugar de aceptar uno nuevo (gate GH-4), este texto se puede usar como adenda.
**Numeración**: siguiente número libre real. Ya existen `docs/decisions/` hasta ADR-0101 y `services/core-api/docs/adr/` hasta ADR-0091. Hay referencias a ADR-0092, 0097 y 0100 en otros archivos. No hay ADR-0102 en ninguna rama local ni remota (verificado 2026-12-14).

## Contexto

El muro de mensajes del trámite (Épica #14775, PR #1207) une a dos lados, el organismo de tránsito (OT) y la plataforma (Super Admin), en un único hilo por trámite. La empresa gestora, que radica el trámite, no tiene un canal escrito con el organismo ni con la plataforma. Hoy usa la observación del cambio de estado o canales externos. Las Features #15070 (A) y #15071 (B) piden abrir dos canales nuevos, Gestor↔Organismo y Gestor↔Plataforma, sin que la empresa vea el canal privado Organismo↔Plataforma. También piden que la plataforma supervise Gestor↔Organismo en solo lectura y que la cabeza de red consulte los canales de sus hijas sin escribir.

Restricciones:

1. **La RLS es decorativa.** El repositorio abre cada transacción con `SET LOCAL row_security = off` y la app es dueña de las tablas. El `tenant_id` del mensaje es el de la empresa gestora, así que el aislamiento entre canales depende solo de un filtro de aplicación (hallazgo B1 de la crítica).
2. Un mensaje produce **un** despacho de correo (`UNIQUE(message_id)`) hacia **un** lado.
3. Los correos al lado gestor deben salir con el canal, el tema y el dominio de la empresa (marca blanca, Renting).
4. Los endpoints actuales de OT y SA no pueden cambiar de significado.

## Decisión

Se agrega a `tramites.procedure_instance_messages` una **columna discriminadora de canal `thread`**, `NOT NULL` y **sin DEFAULT**, con CHECK de valores (`organismo-plataforma`, `gestor-organismo`, `gestor-plataforma`) y un CHECK de coherencia canal–lado. Los mensajes existentes pasan a `organismo-plataforma`. Una **matriz única de acceso** (viewer × canal → ninguno / lectura / escritura) decide toda operación, y **toda consulta exige el canal**. Al lado gestor se le dan **rutas propias** con el mismo alcance que el detalle del trámite (tenant y red). Sus avisos reutilizan `INotificationChannelResolver`, `IEmailThemeResolver` (los del correo de cambio de estado) y `INetworkUrlBaseResolver` (el de las invitaciones).

## Alternativas consideradas

### Opción 1: Columna discriminadora `thread` en la tabla actual + matriz de acceso única (elegida)

**Pros:**
- Reutiliza la tabla, las revisiones append-only, el despacho con `UNIQUE(message_id)`, el worker y la tarjeta de UI. Es un solo repositorio y un solo flujo de edición.
- El fail-closed queda en la base de datos: sin DEFAULT, un INSERT que olvide el canal falla (23502), y un canal con un lado ajeno se rechaza por CHECK (23514).
- Los endpoints actuales quedan intactos con un valor por defecto en la ruta (`organismo-plataforma`), sin migrar el FE de OT y SA de golpe.
- El backfill es trivial (un UPDATE). En la práctica toca 0 filas, porque el publish actual no persistía en Postgres (ver Consecuencias).

**Cons:**
- El aislamiento sigue dependiendo de que **cada** consulta filtre por `thread` (la RLS no ayuda). Se mitiga con el parámetro obligatorio en el repositorio, un test de arquitectura que prohíbe consultas sin canal y pruebas negativas por actor.
- La tabla mezcla tres audiencias. Un error de código en un `WHERE` se vuelve una fuga entre canales.
- Las revisiones no llevan canal propio: su aislamiento depende de leerlas solo por mensajes ya filtrados.

**Esfuerzo:** M
**Riesgos:** una consulta futura sin `thread`. Se mitiga con el test de arquitectura y con la revisión de seguridad GH-6.

### Opción 2: Tablas separadas por canal (`procedure_gestor_ot_messages`, `procedure_gestor_sa_messages`)

**Pros:**
- Aislamiento físico: una consulta a la tabla equivocada es imposible por construcción.
- Cero riesgo de regresión en `organismo-plataforma`, porque su tabla no se toca.
- Políticas y comentarios `@pii` distintos por audiencia.

**Cons:**
- Triplica el modelo: tres tablas de mensajes, tres de revisiones (o una con FK polimórfica), tres outbox o un outbox con FK polimórfica. Esto rompe `UNIQUE(message_id)` como garantía simple.
- Duplica el repositorio, los handlers, el worker y los tests. La edición y el «ver original» divergen con el tiempo.
- La UI con pestañas igual necesita una API uniforme, así que habría que unificar en la capa de aplicación lo que se separó en BD.

**Esfuerzo:** L
**Riesgos:** divergencia funcional entre canales y más superficie para revisar. El aislamiento extra no compensa, porque la fuga entre tenants (el riesgo real con RLS desactivada) sigue dependiendo del filtro de app.

### Opción 3: Hilo único de tres lados con visibilidad por mensaje (bandera de audiencia)

**Pros:**
- Un solo hilo cronológico. No hay pestañas.
- Esquema mínimo: una columna `audience` o un arreglo de lados visibles.

**Cons:**
- Lo descartó explícitamente el refinamiento («Sale: hilo único 3 lados; gestor ve OT↔SA»).
- La visibilidad se decide por mensaje y no por canal. Cada mensaje es una oportunidad de fuga, y la UI no puede explicar quién ve qué.
- Romper G2 (los endpoints OT/SA devolverían mensajes del gestor) o filtrarlo por mensaje complica el despacho (¿a qué lado avisar?).

**Esfuerzo:** M
**Riesgos:** fuga del canal privado Organismo↔Plataforma hacia la empresa (G3), el peor resultado posible para el producto.

### Sub-decisión: correo al lado gestor

- **(a) elegida:** igual que el correo de cambio de estado (`ProcedureStateChangeEmailDispatchProcessor`). Se envía con `TenantId` del trámite, con canal `INotificationChannelResolver` y tema `IEmailThemeResolver` (FLIT si el canal es `TenantApi`). La base del enlace sale de `INetworkUrlBaseResolver.ForTenantAsync`. El segundo destinatario va en CCO, que soportan ambos canales. *Pro:* marca blanca y Renting correctos, y un enlace que no choca con `NETWORK_DOMAIN_REQUIRED`. *Contra:* el composer del muro gana una variante de marca (`BrandedEmailChrome`).
- **(b)** SMTP institucional FLIT para todos, como en ADR-0091 C1. *Pro:* sin cambios en el dispatcher. *Contra:* una empresa de marca blanca o Renting recibe un correo FLIT con un enlace que su usuario no puede abrir (403 `NETWORK_DOMAIN_REQUIRED`). Contradice `docs/decisions/ADR-0060-marca-blanca-identidad-dominio-y-tema-de-correo.md`.

### Sub-decisión: acceso del gestor

- **(a) elegida:** rutas propias. Bajo `/api/v1/tramites/instances/{id}/messages` (tenant del JWT, `TenantWriteGuardMiddleware` y `FamilyReadEnforcementMiddleware` por prefijo) y `/api/v1/tramites/network/instances/{id}/messages` (solo lectura, `GroupHeadReadFilter` y auditoría de red). El acceso es exactamente el del detalle del trámite.
- **(b)** Abrir las rutas OT/SA a usuarios de empresa con más ramas por rol. *Contra:* mezcla policies (`OtModulePolicy`, `SuperAdminPolicy`) con usuarios a los que esas policies existen para excluir, y rompe G2 en la práctica.

## Tradeoff aceptado

Se acepta que el aislamiento entre canales siga siendo un filtro de aplicación (Opción 1) en lugar del aislamiento físico de la Opción 2. Los motivos:

1. El riesgo dominante con RLS desactivada es entre tenants, y las tablas separadas no lo resuelven.
2. La columna `NOT NULL` sin DEFAULT más el CHECK de coherencia canal–lado da un fail-closed en BD comparable para los errores de escritura.
3. La Opción 2 triplica el código de edición, revisiones y despacho, que acaba de entrar en PR #1207.

A cambio, el ADR exige:

- el canal como parámetro obligatorio del repositorio;
- un test de arquitectura contra consultas sin canal;
- pruebas negativas por actor (N1–N12 de `security-previa.md`);
- la revisión de seguridad antes del merge de A (GH-6).

## Consecuencias

### Lo que se gana
- Canal escrito y trazable empresa ↔ organismo y empresa ↔ plataforma, sin exponer el canal privado organismo ↔ plataforma (G3/G5).
- La plataforma supervisa Gestor↔Organismo y la cabeza de red consulta a sus hijas, sin escribir.
- Los avisos al gestor salen con su marca, su canal y un enlace válido para su dominio.
- Se corrige un defecto latente del muro actual: `PublishAsync` no asignaba `transit_office_id` (NOT NULL + FK), así que el POST fallaba en Postgres. Los tests en memoria no lo detectaban.

### Lo que se pierde
- El supuesto de ADR-0091 de que la empresa gestora nunca ve el muro.
- `authorUserId`, `revisions[].editedBy` y el conteo de destinatarios salen de las respuestas que no son SA (contrato `core-api.v1.yaml` 1.1.8). El único consumidor es el FE de la misma ola.
- El POST del gestor queda limitado por usuario (429), un cambio de comportamiento menor y deliberado contra el envío masivo de correo.

### Cambios operacionales
- DDL `220-Epica14775-muro-hilos-gestor.sql` y migración `20261215022148_Epica14775_MuroHilosGestor`. El `Down` borra los mensajes de los canales nuevos (destructivo, documentado; ver la nota operativa en «Riesgos aceptados»).
- `recipients` del despacho pasa a `@pii:high`.
- La configuración opcional `ProcedureMessages:GestorPostsPerUserPerMinute` vale 10 por defecto. El limitador vive en memoria por réplica.
- Sin servicios nuevos ni variables obligatorias.
- Retención de mensajes y auditoría: pendiente de definir por el Líder Técnico (SP-21).

### Riesgos aceptados

Registrados tras la revisión de código y la de seguridad (fase 3) de la ola, 2026-12-15:

- **Rate limit en memoria por réplica (SF-2).** El tope de 10 POST por minuto y usuario (`muro-mensajes-gestor`) vive en memoria de cada réplica de `Flit.Api`. Con N réplicas el tope efectivo es N×10 por minuto, y se reinicia con cada despliegue. No hay tope horario (60/h) ni partición por trámite. Se acepta como freno anti-abuso del correo; un contador distribuido queda para cuando haya más de una réplica en PDN.
- **El cupo se consume antes de autorizar (CR-2 / SF-2).** El filtro del limitador corre antes del handler, así que una petición que después responde 403 o 404 (otro tenant, trámite inexistente, hilo no visible) también gasta un permiso del usuario. Solo afecta al propio usuario autenticado: no abre una vía para agotar el cupo de otro.
- **`counterpartHasRecipients` visible al gestor (SF-4).** El gestor recibe el booleano «la contraparte tiene destinatarios configurados» (nota S-a del contrato), que solo es `true` en hilos donde puede publicar. El conteo (`counterpartRecipientsCount`) sale solo al Super Admin. Es un desvío aceptado de SP-11: el booleano no revela correos ni cantidades y permite avisar al gestor de que su mensaje no generará correo.
- **Tope de 20 ediciones por mensaje (SP-19).** Cuando un mensaje ya tiene 20 revisiones, el siguiente `PATCH` (rutas del gestor, OT y Super Admin) responde `422 { code: "limite_revisiones_excedido", error: "Este mensaje alcanzó el límite de ediciones; publica uno nuevo." }` y no crea revisión. El tope está fijo en código (`ProcedureMessageLimits.MaxRevisionsPerMessage`), no es configurable.
- **Nota operativa: el `Down` de `20261215022148_Epica14775_MuroHilosGestor` borra los mensajes de los hilos `gestor-organismo` y `gestor-plataforma`** (y todo mensaje con `author_side = 'GESTOR'`), además de los despachos con destinatario `GESTOR`, antes de restaurar los CHECK de dos lados y quitar la columna `thread`. Revertir la migración en un ambiente con uso real pierde esos mensajes: respaldar antes.
- **Retención pendiente (D-sec-2 / SP-21).** La política de retención de mensajes, revisiones, despachos y auditoría la define el Líder Técnico. Mientras no exista, la capa de Habeas Data (Ley 1581) queda condicionada.

## ADRs relacionados

- `ADR-0091-muro-mensajes-tramite-ot-superadmin.md`: se enmienda el alcance y se conservan A1/B1/C1.
- `ADR-0045-disparador-correo-cambio-estado-tramite.md`: se reutilizan su política de destinatarios (`tramite_state_email_recipients`) y sus resolvedores de canal y tema. El ADR no se modifica.
- `services/core-api/docs/adr/ADR-0057-jerarquia-de-clientes-alcance-tipado-fail-closed.md` (0057 también está duplicado): el alcance de red (`TenantScope`, `GroupHeadReadFilter`) rige la lectura de la cabeza.
- `docs/decisions/ADR-0060-marca-blanca-identidad-dominio-y-tema-de-correo.md` (el número 0060 también está duplicado): dominio activo de la red para los enlaces de correo.

## Notas para agentes

- **Database Agent:** DDL 220 idempotente según `diseno.md` §1.2. Columna `thread` sin DEFAULT, CHECK de canal y de canal–lado, `GESTOR` en ambos CHECK de lado, índice `(procedure_instance_id, thread, created_at, id)`, `@pii:high` en `recipients`. Test contra la 5433.
- **Backend Agent:** matriz `ProcedureMessageThreadPolicy` en una sola función. Repositorio con canal obligatorio. Paridad de acceso con `GetProcedureInstanceHandler` y `NetworkGetProcedureInstanceHandler`. Corregir `TransitOfficeId` en `PublishAsync`. Despacho por tabla (canal, lado) con `default ⇒ throw`. Se reutilizan los resolvedores y `FindGestorCandidateAsync`.
- **Frontend Agent:** pestañas a partir de `availableThreads`. Deep link `hilo=`. Sin roles calculados en el cliente para decidir canales.
- **QA Agent:** pruebas negativas N1–N12, paridad de acceso, y E2E de gestor→OT y de OT→correo al gestor con enlace.
- **Security Agent:** GH-6 sobre G1/G3/G5/G8, la nota S-a de `contrato-api.md` (bool `counterpartHasRecipients` al gestor) y la retención (SP-21).
- **Infra Agent:** nada obligatorio. Documentar la configuración opcional del rate limit.

## Referencias externas

- Ninguna.
