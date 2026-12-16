# Bug #15095 — El muro del trámite reenvía el mismo aviso por correo

- **Work item:** [Bug #15095](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15095)
- **Padre:** Épica [#14775](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14775) — muro de mensajes por trámite
- **Ambiente reportado:** QA
- **Severidad en ADO:** 2 - High
- **Estado al documentar:** New
- **Fecha del reporte:** 15/12/2026

## Descripción del error

Al publicar **un** mensaje en el muro de un trámite, los destinatarios reciben el correo «Se ha publicado un nuevo mensaje en el muro del trámite» una y otra vez. QA lo observó con cadencia de cerca de un minuto, y el envío no se detiene.

Luis Carlos Lezcano complementó el bug: **anular el trámite no corta los correos**. Siguen llegando después de que el trámite ya está en estado anulado.

Lo esperado es un solo correo por mensaje publicado. Si el trámite se anula antes de que ese aviso salga, no debe seguir notificándose.

El texto del correo lo arma `ProcedureMessageEmailComposer` (`services/core-api/src/Flit.Infrastructure/ProcedureMessages/ProcedureMessageEmailComposer.cs`). El síntoma no es un texto mal escrito: es el mismo aviso, reencolado.

## Pasos para reproducir

1. En QA, abrir un trámite con muro habilitado y destinatarios de correo configurados para el hilo (organismo, plataforma o empresa gestora).
2. Publicar un único mensaje en el muro.
3. Esperar y revisar el buzón del destinatario.
4. Resultado observado: a partir de ese mensaje llegan correos repetidos del mismo aviso (QA: aproximadamente cada minuto).
5. Anular ese trámite.
6. Resultado observado: los correos continúan.
7. Resultado esperado: un solo correo por ese mensaje, y ninguno más después de anular el trámite.

Evidencia adjunta en el work item: `EvidenciaEpica14775.png`.

## Diagnóstico

Publicar un mensaje crea **una** fila en `tramites.procedure_message_email_dispatches` (índice único por `message_id`) en estado `pendiente`. El worker `ProcedureMessageEmailDispatchProcessor` la reclama y `ProcedureMessageEmailDispatcher` pide el envío.

En core-api el `IEmailSender` registrado es `CorreoPorBusEmailSender`. No manda el SMTP él mismo: inserta un trabajo `notificaciones.email.send` en la outbox y responde `EmailSendResult.Queued` con `Success = true`. Cada llamada crea un trabajo nuevo. core-notificaciones lo entrega de verdad.

El cierre de la fila (pasar a `encolado` y dejar `next_attempt_at` y `lease_until` en null) ocurre **después**, en `MarkDeliveredAsync`, sobre el mismo `FlitDbContext` que acaba de hacer el UPDATE del arriendo.

Esa tabla tiene el trigger `tr_pm_email_dispatches_row_version` (`public.trg_row_version`), que en cada UPDATE hace `NEW.row_version := OLD.row_version + 1`. En EF, `RowVersion` es token de concurrencia y **no** está marcado como valor generado por la base, así que el contexto no se entera del incremento del trigger.

Secuencia de un ciclo:

1. `ClaimDueDispatchesAsync` lee la fila (`pendiente`), escribe `lease_until` y hace `SaveChanges`. El trigger sube `row_version` en PostgreSQL. El valor que EF sigue usando es el anterior.
2. `SendAsync` encola el correo en otra transacción y ya quedó persistido. El destinatario va a recibir ese correo.
3. `MarkDeliveredAsync` vuelve a guardar la misma instancia rastreada. El `WHERE row_version = …` no coincide con la base y `SaveChanges` lanza conflicto de concurrencia.
4. Esa excepción no se captura en `ProcessSingleAsync`. El ciclo del worker la traga, registra «el ciclo de despacho de correos falló» y sigue. La fila **sigue en `pendiente`**. `attempts` no sube, porque solo se incrementa en `MarkDeliveredAsync` o `MarkFailedAsync`, que chocan con el mismo token.
5. Mientras `lease_until` esté en el futuro, nadie la reclama. Al vencer el arriendo (`LeaseSeconds`, 120 por defecto; el sondeo es cada 15 s) el paso 1 se repite y se encola **otro** correo del mismo mensaje.

Por eso no se agota `MaxAttempts` (5) y el bucle no tiene fin. La cadencia que ve la persona es la del arriendo, no un cron de «un correo por minuto» escrito así. Con el default son unos 2 minutos; si en QA `ProcedureMessages:EmailDispatch:LeaseSeconds` está en 60, coincide con «cada minuto».

Anular el trámite no entra en esta decisión. `LoadDispatchPayloadAsync` solo descarta el mensaje o el trámite si `DeletedAt` no es null. El estado `anulado` (`TramiteEstado.Anulado`) sigue siendo una fila viva, así que el worker la sigue despachando.

Los tests de `ProcedureMessageEmailDispatchTests` no ejecutan `trg_row_version`. Por eso el segundo `SaveChanges` pasa en la prueba y el bug no aparece ahí.

Los otros despachadores de correo del mismo proyecto (`ProcedureStateChangeEmailDispatchProcessor`, `RevocationRequestEmailDispatchProcessor`, `PlateAssignmentEmailDispatchProcessor`) llaman `db.ChangeTracker.Clear()` antes de volver a leer la fila. Este despachador no lo hace.

## Propuesta de solución

### 1. Cerrar la fila aunque el trigger haya subido `row_version`

Después del `SaveChanges` del reclamo, soltar el rastreo (`ChangeTracker.Clear()`) y volver a leer la fila en `MarkDeliveredAsync`, `MarkFailedAsync` y `MarkSkippedAsync`, para que el `WHERE` use el `row_version` ya incrementado. Es el mismo arreglo que ya usan los otros workers de correo.

Con eso, el primer encolado exitoso deja la fila en `encolado`. El worker deja de reclamarla (`ClaimDueDispatchesAsync` solo toma `pendiente` y `fallido`) y no se genera otro trabajo `notificaciones.email.send`.

Hay que cubrirlo con una prueba que simule el trigger: tras el primer guardado, el token en base queda +1 respecto del valor rastreado, y el segundo guardado igual debe dejar `encolado` y `attempts = 1`.

### 2. No avisar un trámite anulado

En `LoadDispatchPayloadAsync` (o justo antes de encolar), si `procedure.Status` es un estado final y en particular `anulado`, no encolar. Marcar el despacho `omitido` con un motivo sin datos personales (por ejemplo `tramite_anulado`) y limpiar `next_attempt_at` y `lease_until`.

Así, un aviso que todavía no salió se corta al anular, que es lo que pidió el complemento del bug. No borra correos que ya están en el buzón.

### 3. Cortar las filas que ya están en bucle en QA

El arreglo de código no retira los trabajos ya encolados ni las filas `pendiente` que siguen reabriéndose. En QA, localizar en `tramites.procedure_message_email_dispatches` las filas `pendiente` o `fallido` de mensajes cuyo correo ya se envió de más y pasarlas a `omitido` (o a `encolado` si el único envío válido debe considerarse hecho), con `next_attempt_at` y `lease_until` en null. Revisar también la outbox de `notificaciones.email.send` de ese mensaje para no dejar un trabajo pendiente que vuelva a salir.

### Qué no cambiar

- El compositor del correo y el índice único por `message_id`: el diseño ya es un despacho por mensaje.
- El backoff de 1 / 5 / 15 / 60 minutos: es para un fallo real de encolado. Hoy no frena el bucle porque `attempts` nunca avanza.
- Reintentos de core-notificaciones (10 s, 1 min, 10 min): aplican cuando el SMTP falla. No explican un reenvío indefinido del mismo aviso con el proveedor aceptando el correo.
