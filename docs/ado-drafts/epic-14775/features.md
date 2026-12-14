# Features — Épica #14775: Muro de mensajes por trámite (OT – Super Admin)

> **Estado de registro ADO:** Registrados el 2026-12-14 en `FLIT - EVOLUTION`, asignados a Juan Felipe Montoya Garcia, tags `DOR; adopcion-ia`, estado `New`. Iteración `BACKLOG`: el Sprint 20 no existe y la cuenta no tiene permiso para crear iteraciones, así que no se usó el sprint activo (Sprint 19).
>
> - Feature 1: [#15056](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15056)
> - Feature 2: [#15057](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15057)
> **Fuente original:** `docs/ado-drafts/epic-14775/epica.md` (work item #14775, rev. 12) + demo aprobada `muro-mensajes-demo.html` (29 nov 2026) + decisiones confirmadas el 2026-12-14.

---

## Feature 1 — `[ADMIN] - Configuración general y modelo de datos del muro de mensajes por trámite`

- **Padre:** Épica `#14775`
- **Prioridad relativa:** 1 (habilitador estructural de Feature 2)
- **Valor declarado:** Centralizar una sola vez por plataforma (y no trámite por trámite) los destinatarios de correo y el límite de caracteres del muro OT – Super Admin, con un modelo de datos auditable y reversible que garantiza integridad de mensajes, historial de ediciones y cola de notificaciones.

### OBJETIVO
Disponer del modelo de persistencia completo del muro de mensajes por trámite y de la pantalla de Administración **Configuración de mensajes** exclusiva de Super Admin, donde se parametrizan de forma general los correos del Super Admin, el límite de caracteres por mensaje y los correos de notificación por cada organismo de tránsito.

### DESCRIPTION
La parametrización del muro es global de plataforma y aplica a todos los trámites:
- Correos del Super Admin (uno o varios, separados por coma, validados y deduplicados) que reciben las notificaciones cuando un organismo de tránsito publica un mensaje.
- Límite de caracteres por mensaje (entero positivo parametrizable, semilla inicial `1000`, rango `1..5000`), aplicado al publicar y editar mensajes.
- Tabla de correos de notificación por organismo de tránsito (uno o varios por organismo, puede quedar vacía si el organismo aún no configura buzón).
- Acceso exclusivo para `SuperAdmin`. Usuarios de organismo (`ot_admin` y demás roles OT), `AdminCompany` y `Radicador` reciben bloqueo `403` en API y redirección de acceso denegado en ruta `/admin/plataforma/configuracion-mensajes`.
- Persistencia mediante DDLs crudos idempotentes y migraciones reversibles EF Core para:
  - `admin.procedure_message_settings` (singleton global sin `tenant_id`, con `row_version` y auditoría)
  - `admin.transit_office_message_recipients` (global por `catalogs.transit_offices`, con `row_version` y auditoría)
  - `tramites.procedure_instance_messages` (con `tenant_id`, `transit_office_id`, RLS y auditoría)
  - `tramites.procedure_instance_message_revisions` (append-only de versiones previas al editar)
  - `tramites.procedure_message_email_dispatches` (cola/outbox con `UNIQUE(message_id)` para reintento sin duplicados y estado `omitido`)
- **Fuera de alcance:** configuración por trámite individual, WhatsApp, adjuntos, mensajería masiva, chat de soporte general y chat FLITO (#12757).

### CRITERIOS FUNCIONALES
- [ ] **CF-1.1** El Super Admin consulta y actualiza en una pantalla de Administración (`/admin/plataforma/configuracion-mensajes`) los correos del Super Admin (uno o varios), el límite de caracteres por mensaje y los correos por organismo de tránsito (uno o varios) *(fuente: `epica.md:69,93-95,105`)*.
- [ ] **CF-1.2** Los cambios en configuración general aplican a todos los trámites de forma inmediata sin requerir parametrización por trámite *(fuente: `epica.md:56,69,105`)*.
- [ ] **CF-1.3** Si el correo tiene formato inválido o el límite de caracteres está fuera de rango (`< 1` o `> 5000`), el backend rechaza con `422` y la UI muestra el error inline *(fuente: `epica.md:94,105`)*.
- [ ] **CF-1.4** Solo el `SuperAdmin` accede y edita la configuración general; si un OT, `AdminCompany` o `Radicador` intenta abrir la ruta o invocar la API, el acceso queda bloqueado (`403`) *(fuente: `epica.md:83-85,95,117`)*.
- [ ] **CF-1.5** La tabla de organismos cumple el estándar de filtros por columna (`EncabezadoFiltrable` / `useTablaFiltros`) y conserva las ediciones en memoria al filtrar antes de guardar *(fuente: regla `tablas-filtros-por-columna.mdc`, `epica.md:105`)*.
- [ ] **CF-1.6** El esquema de datos persiste configuración global, mensajes anclados al trámite, historial inmutable de ediciones y cola de notificaciones cumpliendo el checklist `db-schema-validator` y con ADR `Propuesto` (`ADR-0091-muro-mensajes-tramite-ot-superadmin.md`) *(fuente: `epica.md:123-128`)*.

### Verificación DoR-Feature (10/10)
1. Objetivo de negocio claro: PASS
2. Descripción funcional completa: PASS
3. Criterios funcionales verificables con fuente: PASS
4. Fuera de alcance explícito: PASS
5. Permisos/roles definidos (sin rol nuevo): PASS
6. Impacto de datos / PII (Ley 1581) identificado: PASS
7. Dependencias declaradas (ninguna bloqueante): PASS
8. Diseño UX de referencia (`muro-mensajes-demo.html`): PASS
9. Tamaño acotado (3 HUs / 13 SP <= 8 HUs y <= 40 SP): PASS
10. Trazable a Épica `#14775`: PASS

---

## Feature 2 — `[TRAMITES] - Muro de mensajes por trámite (OT - Super Admin) y avisos por correo`

- **Padre:** Épica `#14775`
- **Dependencia:** Feature 1 (schema + configuración general)
- **Prioridad relativa:** 2
- **Valor declarado:** Eliminar la coordinación externa (correo suelto, WhatsApp) anclando al radicado la conversación OT – Super Admin, con trazabilidad total de ediciones y avisos confiables por correo institucional FLIT con enlace directo al trámite.

### OBJETIVO
Incorporar la tarjeta **Mensajes** debajo del Historial en el detalle del trámite del lado OT y en las vistas equivalentes del Super Admin, permitiendo publicar y editar mensajes propios conservando el historial original, y disparando notificaciones por correo institucional FLIT (SMTP) al otro lado con enlace profundo al trámite y reintentos en segundo plano.

### DESCRIPTION
- **Superficies UI:**
  - Lado OT: tarjeta `Mensajes` en `ClientProcedureDetailModal.tsx` (`OtDetalleShell.tsx`), debajo de `TimelineTrackPanel` («Línea de tiempo del trámite»).
  - Lado Super Admin en `/tramites`: muro espejo en `TramiteTrackingModal.tsx` (debajo de `Historial`) y en `TramiteDetalleModal.tsx` (debajo de `TimelineTrackPanel`), visible exclusivamente para `SuperAdmin`.
  - Gestor (`AdminCompany`, `Radicador`), cabezas de red y portal público no ven la tarjeta ni pueden consumir sus endpoints (`403`).
- **Reglas del muro:**
  - Anclado al radicado del trámite ya entregado al organismo (`transit_office_id IS NOT NULL`, estados `RecibidosPorOrganismo`). Si `SuperAdmin` abre un borrador/preparado sin organismo asignado, el compositor queda deshabilitado con aviso informativo (`409 organismo_no_asignado` en API).
  - Un usuario OT solo ve y publica en trámites de su propio organismo (respetando alcance de clientes).
  - Cada mensaje muestra autor (lado `Super Admin` u `OT`), fecha-hora en `America/Bogota` y texto.
  - El compositor tiene botón `Publicar` deshabilitado si no hay texto o si se excede el límite configurado, más contador de caracteres en tiempo real.
  - Edición de mensajes: el autor edita únicamente su propio mensaje; al guardar se conserva el texto previo y su fecha en una revisión append-only, quedando marcado `(editado)` con opción `ver original` visible para ambos lados (soporta múltiples ediciones sin borrar nada). Editar no vuelve a disparar correo.
  - Cuatro estados UI: vacío, carga, error y éxito (WCAG 2.1 AA).
- **Notificación por correo (SMTP institucional FLIT):**
  - Al publicar, el mensaje y su registro de despacho se persisten en la misma transacción. Si el correo falla o el bus no responde, el mensaje nunca se pierde y el worker reintenta en segundo plano sin duplicar (`UNIQUE(message_id)`).
  - Si `SuperAdmin` publica, notifica a los correos configurados para el organismo del trámite; si el `OT` publica, notifica a los correos del `SuperAdmin`.
  - Si la contraparte tiene varios correos, todos van en el campo `Para` (`To`) del correo institucional FLIT (`PlatformTenants.Plataforma` -> `flit_smtp`).
  - Si la contraparte no tiene correos configurados, el mensaje se publica igual y el despacho queda registrado como `omitido` (`sin_destinatario_configurado`).
  - El cuerpo incluye enlace profundo directo al trámite (`?procedureId=` para OT, `?instanceId=&t=` para Super Admin).
- **No reemplaza** el historial de estados ni el motivo de rechazo.

### CRITERIOS FUNCIONALES
- [ ] **CF-2.1** En el detalle del trámite OT (`ClientProcedureDetailModal`) y en el detalle espejo Super Admin (`TramiteTrackingModal` y `TramiteDetalleModal`) se muestra la tarjeta **Mensajes** debajo del Historial, anclada al radicado *(fuente: `epica.md:65,89,102`, Decisión usuario 2026-12-14)*.
- [ ] **CF-2.2** Solo OT (en trámites de su organismo) y Super Admin (en cualquier trámite radicado) ven y publican en el muro; gestor (`AdminCompany`, `Radicador`) y cliente no ven la tarjeta ni acceden a la API (`403`), y un OT no accede a trámites de otro organismo (`404`/`403`) *(fuente: `epica.md:67,83-85,90,118,120`)*.
- [ ] **CF-2.3** En trámites sin organismo asignado (`borrador`/`preparado`), el muro informa que se habilita al radicar y la API responde `409 organismo_no_asignado` *(fuente: Decisión usuario 2026-12-14)*.
- [ ] **CF-2.4** El compositor valida texto no vacío y límite general de caracteres con contador en vivo; si excede el límite, no publica e informa *(fuente: `epica.md:94,102,114`)*.
- [ ] **CF-2.5** El autor puede editar únicamente su propio mensaje; tras guardar aparece `(editado)` y `ver original` con todas las versiones previas y sus fechas en `America/Bogota`, visibles para ambos lados sin borrar versiones *(fuente: `epica.md:70,96,104,116,128`)*.
- [ ] **CF-2.6** Al publicar se notifica por correo institucional FLIT (SMTP) a todos los destinatarios configurados del otro lado en el campo `Para`, incluyendo enlace profundo al trámite *(fuente: `epica.md:68,91-92,107,119,126`)*.
- [ ] **CF-2.7** El mensaje se guarda siempre al publicar; ante fallo de correo, el mensaje permanece y el worker reintenta en segundo plano sin duplicar; si no hay correos configurados en el lado destino, el mensaje se publica igual y el despacho queda registrado como `omitido` (`sin_destinatario_configurado`) *(fuente: `epica.md:97-98,113,115,127`)*.
- [ ] **CF-2.8** La tarjeta implementa los 4 estados de interfaz (vacío, carga, error con reintento, éxito) y respeta WCAG 2.1 AA y los tokens visuales de `ot-detalle-visual.ts` *(fuente: `epica.md:71,112,132-135`)*.

### Verificación DoR-Feature (10/10)
1. Objetivo de negocio claro: PASS
2. Descripción funcional completa: PASS
3. Criterios funcionales verificables con fuente: PASS
4. Fuera de alcance explícito: PASS
5. Permisos/roles definidos: PASS
6. Impacto de datos / PII (Ley 1581) identificado: PASS
7. Dependencias declaradas (Feature 1): PASS
8. Diseño UX de referencia (`muro-mensajes-demo.html`): PASS
9. Tamaño acotado (4 HUs / 18 SP <= 8 HUs y <= 40 SP): PASS
10. Trazable a Épica `#14775`: PASS
