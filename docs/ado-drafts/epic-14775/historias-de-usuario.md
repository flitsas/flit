# Historias de Usuario — Épica #14775: Muro de mensajes por trámite (OT – Super Admin)

> **Estado de registro ADO:** Registradas el 2026-12-14. Total: **7 HUs · 31 Story Points**. Estado `New`, tag `DOR`, `Custom.Refinement = True`, iteración `BACKLOG`, asignadas a Juan Felipe Montoya Garcia. Description y Acceptance Criteria en HTML; Commits y Evidences vacíos.
>
> | HU | ID | SP | Padre |
> |---|---|---|---|
> | 1.1 Persistir modelo | [#15058](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15058) | 5 | #15056 |
> | 1.2 API configuración | [#15059](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15059) | 3 | #15056 |
> | 1.3 Pantalla configuración | [#15060](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15060) | 5 | #15056 |
> | 2.1 API del muro | [#15061](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15061) | 5 | #15057 |
> | 2.2 Correo SMTP | [#15062](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15062) | 5 | #15057 |
> | 2.3 Muro OT | [#15063](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15063) | 5 | #15057 |
> | 2.4 Muro Super Admin | [#15064](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15064) | 3 | #15057 |

---

## Feature 1 — `[ADMIN] - Configuración general y modelo de datos del muro de mensajes por trámite` (13 SP)

### HU 1.1 `[BACKEND]` — Modelo de datos y migraciones del muro de mensajes y configuración general
- **Story Points:** 5 | **Agente:** `database-agent` + `db-schema-validator` | **Dependencias:** ninguna
- **Descripción:** Como arquitecto de plataforma, quiero contar con las tablas, restricciones, índices, RLS, triggers de auditoría/concurrencia y migraciones EF reversibles para la configuración general y el muro de mensajes por trámite, para garantizar persistencia íntegra, historial inmutable de ediciones y despacho confiable de notificaciones.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Migraciones idempotentes y reversibles para configuración y muro
    Given una base PostgreSQL 17 con las migraciones previas aplicadas
    When se aplican los DDLs 217 y 218 vía migraciones EF Core
    Then existen admin.procedure_message_settings (sembrada con max_characters=1000) y admin.transit_office_message_recipients
    And existen tramites.procedure_instance_messages, tramites.procedure_instance_message_revisions y tramites.procedure_message_email_dispatches
    And todas las tablas de tramites tienen tenant_id, RLS tenant_isolation, triggers row_version/audit y comentarios @pii
    And ejecutar Down revierte limpiamente triggers y tablas nuevas

  Scenario: Garantía de no duplicación en cola de despacho
    Given existe un mensaje publicado en tramites.procedure_instance_messages
    When se intenta insertar una segunda fila de despacho para el mismo message_id
    Then la restricción uq_pm_email_dispatches_message rechaza el duplicado
  ```

### HU 1.2 `[BACKEND]` — API Super Admin de configuración general de mensajes
- **Story Points:** 3 | **Agente:** `backend-agent` | **Dependencias:** HU 1.1
- **Descripción:** Como Super Admin, quiero consultar y actualizar mediante API los correos del Super Admin, el límite de caracteres y los correos por organismo de tránsito, para parametrizar de forma general las notificaciones y reglas del muro.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Super Admin consulta y guarda configuración general válida
    Given estoy autenticado como SuperAdmin
    When consulto GET /api/v1/superadmin/procedure-message-settings
    Then recibo superAdminEmails, maxCharacters y el listado de organismos activos con sus correos configurados
    When envío PUT /api/v1/superadmin/procedure-message-settings con correos válidos y maxCharacters=1200
    Then responde 200 OK, persiste los cambios deduplicados case-insensitive y registra auditoría sin PII en logs de aplicación

  Scenario: Validación de correos inválidos y límite fuera de rango
    Given estoy autenticado como SuperAdmin
    When envío PUT con un correo mal formado o maxCharacters=0
    Then responde 422 Unprocessable Entity con detalle de validación y no modifica la configuración vigente

  Scenario: Bloqueo de acceso a roles distintos de SuperAdmin
    Given estoy autenticado como ot_admin, AdminCompany o Radicador
    When invoco GET o PUT /api/v1/superadmin/procedure-message-settings
    Then responde 403 Forbidden
  ```

### HU 1.3 `[FRONTEND]` — Pantalla Administración › Configuración de mensajes
- **Story Points:** 5 | **Agente:** `ui-agent` + `frontend-agent` | **Dependencias:** HU 1.2
- **Descripción:** Como Super Admin, quiero una pantalla en Administración (`Plataforma › Configuración de mensajes`) para gestionar los correos del Super Admin, el límite de caracteres y la tabla filtrable de correos por organismo de tránsito.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Super Admin visualiza, filtra y guarda la configuración general
    Given inicié sesión como SuperAdmin y abro /admin/plataforma/configuracion-mensajes
    When edito correos del Super Admin, cambio el límite de caracteres y filtro la tabla de organismos por columna
    Then mis ediciones en otros organismos se conservan al filtrar y al pulsar Guardar se persisten con confirmación visual

  Scenario: Estados de interfaz y validación de correos en formulario
    Given la pantalla está cargando o el API devuelve error
    Then muestra estado de carga accesible o estado de error con botón Reintentar
    And al ingresar un correo inválido bloquea el guardado informando el campo con error

  Scenario: Acceso bloqueado para OT y gestor
    Given inicié sesión como ot_admin, AdminCompany o Radicador
    When intento abrir /admin/plataforma/configuracion-mensajes
    Then el guard de rutas me impide acceder (403) y la entrada no aparece en mi dock
  ```

---

## Feature 2 — `[TRAMITES] - Muro de mensajes por trámite (OT - Super Admin) y avisos por correo` (18 SP)

### HU 2.1 `[BACKEND]` — API de hilo, publicación y edición con historial inmutable (OT y Super Admin)
- **Story Points:** 5 | **Agente:** `backend-agent` | **Dependencias:** HU 1.1, HU 1.2
- **Descripción:** Como usuario OT o Super Admin, quiero listar, publicar y editar mis propios mensajes en el muro de un trámite radicado conservando todas las versiones previas, para coordinar aclaraciones ancladas al radicado con trazabilidad completa.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Publicar mensaje dentro del límite y generar despacho de correo
    Given existe un trámite radicado con transit_office_id asignado y límite configurado en 1000
    When SuperAdmin o un usuario del OT titular publica un mensaje de 80 caracteres
    Then el mensaje se guarda con author_side derivado del rol autenticado y fecha en America/Bogota
    And en la misma transacción se inserta el despacho en procedure_message_email_dispatches (pendiente si hay destinatarios, omitido si no hay)

  Scenario: Rechazar publicación por exceso de caracteres o trámite sin organismo
    Given un mensaje supera maxCharacters o el trámite está en borrador sin transit_office_id
    When intento publicarlo
    Then responde 422 limite_caracteres_excedido o 409 organismo_no_asignado y no crea ningún registro

  Scenario: Editar mensaje propio conservando múltiples versiones previas
    Given publiqué un mensaje en el muro
    When lo edito dos veces consecutivas
    Then el mensaje queda marcado isEdited=true y su historial contiene las 2 versiones anteriores con su fecha en orden cronológico
    And si otro usuario intenta editar mi mensaje recibe 403 Forbidden

  Scenario: Aislamiento de permisos entre OT, SuperAdmin y gestor
    Given un trámite pertenece al organismo A
    When un usuario del organismo B intenta leer o publicar recibe 404/403
    And cuando un AdminCompany o Radicador intenta acceder recibe 403 Forbidden
  ```

### HU 2.2 `[BACKEND]` — Notificación SMTP institucional con `Para` múltiple, enlaces profundos y worker con reintentos
- **Story Points:** 5 | **Agente:** `backend-agent` | **Dependencias:** HU 2.1
- **Descripción:** Como operación FLIT y organismo de tránsito, quiero recibir un correo institucional FLIT (SMTP) en `Para` (uno o varios destinatarios) con enlace directo al trámite cada vez que el otro lado publique un mensaje, con reintento automático en segundo plano ante fallos.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Envío a múltiples destinatarios en campo Para por SMTP institucional
    Given un mensaje publicado tiene 2 correos configurados en la contraparte
    When el worker ProcedureMessageEmailDispatchProcessor procesa el despacho pendiente
    Then construye un EmailMessage con TenantId=Plataforma (canal flit_smtp), ToEmail=correo1 y AdditionalToEmails=[correo2]
    And SmtpEmailSender agrega ambos correos a MimeMessage.To
    And el HTML incluye radicado, autor, fecha America/Bogota y enlace profundo al trámite (?procedureId= para OT o ?instanceId=&t= para SuperAdmin)
    And el despacho pasa a estado encolado/enviado sin duplicarse en ciclos posteriores

  Scenario: Reintento en segundo plano ante fallo sin perder el mensaje
    Given el transporte devuelve fallo transitorio ProviderUnavailable
    When el worker procesa el despacho
    Then el mensaje permanece en el hilo, attempts incrementa y next_attempt_at se reprograma con backoff exponencial
    And en el siguiente intento exitoso el despacho pasa a encolado sin crear filas duplicadas

  Scenario: Sin correos configurados en contraparte
    Given el organismo destino no tiene correos configurados
    When se publica el mensaje
    Then el mensaje queda guardado en el hilo y el despacho queda en estado omitido con failure_reason=sin_destinatario_configurado sin ser reclamado por el worker
  ```

### HU 2.3 `[FRONTEND]` — Componente `TramiteMuroMensajesCard` en detalle OT y enlace profundo
- **Story Points:** 5 | **Agente:** `ui-agent` + `frontend-agent` | **Dependencias:** HU 2.1
- **Descripción:** Como usuario de organismo de tránsito, quiero ver e interactuar con la tarjeta **Mensajes** debajo del Historial dentro del detalle del trámite OT (`ClientProcedureDetailModal`), pudiendo publicar, editar mis mensajes, consultar «ver original» y abrir el trámite directamente desde el enlace del correo.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Publicar, editar y ver original desde el detalle OT
    Given abro un trámite en ClientProcedureDetailModal
    Then debajo del bloque de Línea de tiempo veo la tarjeta Mensajes con el radicado y el compositor con contador
    When escribo y publico un mensaje
    Then el botón Publicar se habilita solo con texto válido dentro del límite y al publicar el mensaje aparece en el hilo
    When edito mi propio mensaje y guardo
    Then aparece la marca (editado) y al pulsar ver original se despliegan todas las versiones previas con su fecha

  Scenario: Estados de interfaz y deep-link desde correo
    Given el muro está vacío, cargando o en error
    Then muestra el estado correspondiente (invitación vacía, indicador de carga o alerta con Reintentar)
    When abro /admin/transit-offices/{id}/client-procedures?procedureId={uuid}
    Then la bandeja abre automáticamente el modal de detalle de ese trámite
  ```

### HU 2.4 `[FRONTEND]` — Muro espejo Super Admin en Operación y exclusión de gestor/cliente
- **Story Points:** 3 | **Agente:** `ui-agent` + `frontend-agent` | **Dependencias:** HU 2.3
- **Descripción:** Como Super Admin, quiero ver y usar la misma tarjeta **Mensajes** en el detalle del trámite desde Operación (`/tramites`), mientras gestor (`AdminCompany`, `Radicador`) y cliente no ven la tarjeta en ninguna vista.
- **Criterios de Aceptación (Gherkin):**
  ```gherkin
  Scenario: Super Admin usa el muro espejo en Operación y abre desde correo
    Given inicié sesión como SuperAdmin
    When abro TramiteTrackingModal o TramiteDetalleModal sobre un trámite radicado
    Then veo la tarjeta Mensajes debajo del Historial con enlace a Configuración general
    And si el trámite está en borrador sin organismo asignado veo el aviso informativo con compositor deshabilitado
    When abro /tramites?instanceId={uuid}&t={tenantId}
    Then se abre directamente el detalle de ese trámite

  Scenario: Gestor y cliente no ven el muro ni disparan llamadas
    Given inicié sesión como AdminCompany o Radicador
    When abro TramiteTrackingModal o TramiteDetalleModal
    Then la tarjeta Mensajes no se renderiza en el DOM y no se ejecuta ninguna petición a /messages
  ```
