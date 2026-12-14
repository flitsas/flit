# Épica #14775 — Muro de mensajes por trámite (OT – Super Admin)

Fuente: [work item 14775](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14775/) en Azure DevOps, proyecto **FLIT - EVOLUTION**.  
Lectura: 14 dic 2026. Revisión del ítem: **12**. Sin comentarios en Discussion. Sin Features ni historias hijas vinculadas.

Este archivo transcribe la ficha y la descripción tal como están en el work item. No descompone la épica ni cambia su estado.

## Ficha

| Campo | Valor |
|---|---|
| ID | 14775 |
| Tipo | Epic |
| Título | [ Tramites ] Muro de mensajes por tramite (OT - Super Admin) |
| Estado | New |
| Motivo | New |
| Prioridad | 2 |
| Área de valor | Business |
| Proyecto | FLIT - EVOLUTION |
| Área | FLIT - EVOLUTION |
| Iteración | FLIT - EVOLUTION \ Sprint 19 |
| Asignado a | Juan Felipe Montoya Garcia (juan.montoya@flitsas.com) |
| Creado por | Andrés Jimenez Guerra (andres.jimenez@flitsas.com) |
| Creado | 29 nov 2026, 15:59 (America/Bogota) |
| Último cambio | 9 dic 2026, 17:20 (America/Bogota), por Andrés Jimenez Guerra |
| Tags | Ninguno |
| Story Points | No definidos en el ítem |
| Acceptance Criteria (campo) | Vacío. Los criterios están dentro de la descripción |
| Comentarios | 0 |
| Relaciones | Solo el adjunto de la demo. Sin padre ni hijos |
| Enlace | https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14775/ |

### Adjunto

| Nombre | Comentario | Tamaño | Fecha |
|---|---|---|---|
| `muro-mensajes-demo.html` | Demo interactiva autocontenida (Hoy / Pedido / Configuración general) | 31 633 bytes | 29 nov 2026, 16:03 (America/Bogota) |

La demo tiene tres pestañas: **Hoy**, **Pedido** y **Configuración general**. Fue aprobada por Andrés el 29 nov 2026. El diseño de referencia es el kit de develop de FLIT.

## Descripción

### Título

**Muro de mensajes por trámite (OT - Super Admin)**

Proyecto: FLIT 2.0. Módulo: Trámites. Diseño: kit de develop (FLIT). Demo-first aprobada por Andrés el 2026-11-29. Demo interactiva autocontenida adjunta a este work item (pestañas Hoy / Pedido / Configuración general).

### Contexto

Hoy, en el detalle del trámite, la única comunicación de ida y vuelta entre el organismo de tránsito (OT) y la plataforma (Super Admin / Ops) es el historial de estados y el motivo de rechazo. Cualquier coordinación adicional sale por canales externos (correo suelto, WhatsApp) y no queda anclada al radicado.

### Objetivo

Agregar al detalle del trámite un muro de mensajes anclado al radicado, visible solo para OT y Super Admin, con hilo y compositor, que al publicar notifique por correo al otro lado con enlace al trámite. Los destinatarios de correo y el límite de caracteres se parametrizan de forma general (no por trámite) en Administración. Los mensajes se pueden editar conservando el original.

### Cómo sabremos que funcionó

- Indicador: porcentaje de la coordinación OT – Super Admin de un trámite que ocurre dentro del muro en vez de por canales externos.
- Hoy: 0 %. La conversación vive fuera de FLIT.
- Meta: en 30 días, los trámites con rechazo o aclaración usan el muro, y cada publicación genera la notificación por correo según la configuración general.

### Alcance

- Tarjeta **Mensajes** dentro del detalle del trámite, debajo del Historial (detalle del OT y detalle equivalente del Super Admin).
- Hilo anclado al radicado más compositor.
- Visibilidad: solo OT y Super Admin. Gestor y cliente no ven el muro.
- Notificación por correo al publicar, al otro lado, con enlace al trámite.
- Configuración general (Administración, Super Admin): correos del Super Admin, correos por organismo (uno o varios) y límite de caracteres. No se configura por trámite.
- Edición de mensajes conservando el original (marca «editado» más «ver original»), visible para ambos.
- Estados de interfaz: vacío, carga, error, éxito.

No incluye:

- WhatsApp.
- Adjuntos dentro del muro.
- Mensajería masiva.
- Chat de soporte general.
- Chat de FLITO (#12757).

### Permisos

- **Super Admin / Ops:** ve y publica en cualquier trámite; edita la configuración general. Sin rol nuevo.
- **OT:** ve y publica en los trámites de su organismo; no accede a la configuración general.
- **Gestor, cliente y demás:** no ven el muro ni reciben sus notificaciones.

### Reglas de negocio

1. El muro está anclado al radicado.
2. Solo participan OT y Super Admin.
3. Al publicar se notifica por correo al otro lado (si Super Admin publica, a los correos del organismo; si el OT publica, a los correos del Super Admin), con enlace al trámite.
4. Los destinatarios se definen en la configuración general: correos del Super Admin y correos por organismo; uno o varios por lado.
5. El límite de caracteres se define en la configuración general; lo fija el Super Admin. No se publica si se excede.
6. La configuración general solo la edita el Super Admin.
7. Al editar un mensaje se conserva el texto anterior. Queda marcado como editado y ofrece ver el original con las versiones previas. Nada se borra. Es visible para ambos.
8. El mensaje se guarda siempre al publicar. Si la notificación por correo falla, el mensaje no se pierde y el correo se reintenta en segundo plano.
9. Si un organismo no tiene correo configurado, el mensaje se publica igual y el sistema registra que no había destinatario.
10. El muro no reemplaza el historial de estados ni el motivo de rechazo.

### Criterios funcionales

**Muro en el trámite.** Tarjeta Mensajes debajo del Historial. Cada mensaje muestra autor (lado OT o Super Admin), fecha-hora y texto. El compositor tiene **Publicar**, deshabilitado si no hay texto, y un contador de caracteres contra el límite configurado. Al publicar, el mensaje aparece en el hilo y se dispara la notificación.

**Editar mensaje.** El autor edita su propio mensaje. Al guardar queda marcado como editado, con «ver original» (versiones previas y fecha). El original no se pierde.

**Configuración general (Administración, Super Admin).** Correos del Super Admin, límite de caracteres y tabla por organismo con sus correos. Uno o varios por lado. Solo el Super Admin edita. Aplica a todos los trámites.

**Avisos.** Al publicar, correo a los destinatarios del otro lado con enlace al trámite. Si falla, reintento en segundo plano y el mensaje permanece.

### Casos borde

- Muro vacío: estado vacío con invitación a iniciar la conversación.
- Sin correo configurado: el mensaje se publica; el sistema registra que no había destinatario.
- Mensaje que excede el límite: no se publica; se informa.
- Fallo de correo tras publicar: el mensaje queda; reintento en segundo plano; sin duplicar.
- Edición múltiple: se conservan todas las versiones previas en «ver original».
- El OT intenta abrir la configuración general: bloqueada o solo lectura.
- Gestor o cliente abren el trámite: no ven la tarjeta Mensajes.
- Varios correos por lado: la notificación llega a todos.
- El OT solo ve y publica en los trámites de su propio organismo.

### Datos e integraciones

- Mensajes ligados al trámite (radicado), con autor (lado), texto, fecha-hora y versiones de edición (texto anterior más fecha).
- Configuración general de mensajes: correos del Super Admin, correos por organismo y límite de caracteres. Vive en Administración.
- Envío por correo institucional FLIT (SMTP). El campo Para admite uno o varios destinatarios. El cuerpo incluye el enlace al trámite.
- Cola u outbox de notificaciones con reintento y registro de resultado.
- Zona horaria: America/Bogota.

### Diseño UX

Marco replicado del código real de FLIT 2.0:

- `OtDetalleShell.tsx` y `ot-detalle-visual.ts`: modal de 900 px, encabezado fijo, cuerpo con scroll, pie Aprobar / Rechazar. Tokens: navy `#162744`, azul `#557EFF`, verde `#8CC63F`, borde `#DFE5ED`, canvas `#EEF5FF`.
- `TramiteTrackingModal.tsx`: ficha de 3 tarjetas más Historial en línea de tiempo.

Pantalla nueva de Administración: **Configuración de mensajes**.

Pendiente de construcción (no bloquea la épica): confirmar el visual en DEV y QA con el usuario de la demo, y el componente exacto del detalle del lado Super Admin donde se inserta el muro espejo.
