# ADR-0105: Las versiones anteriores de un documento reemplazado viven en una tabla reservada de solo inserción

**Fecha**: 2026-12-28
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana)
**Tags**: trámites, documentos, evidencia, base de datos
**Épica**: #14659 (Feature #15248, HU #15249) · **Relacionados**: Bug #14604, HU #12166, HU #12570

## Contexto
«Actualizar documento» (Bug #14604) dejaba el anterior en `procedure_instance_attachments` con `is_historico = true`.
Esa marca significa «visible pero ya no vigente» (también la usa la revocatoria): el anterior lo veían y descargaban
gestor, red, organismo y FLITO, y podía destruirse por las vías que borran o regeneran adjuntos. La épica exige que se
conserve sin quedar a la vista de otros roles.

## Decisión
1. Tabla `tramites.procedure_instance_attachment_versions`, con el mismo id que tenía el adjunto, motivo obligatorio,
   autor, fecha, hash y el id del reemplazo. RLS por tenant.
2. **Solo inserción**: un trigger rechaza `UPDATE` y `DELETE`; la FK al trámite no tiene cascada.
3. El reemplazo **mueve** la fila (copia y retira) en el mismo guardado que el adjunto nuevo y el evento. El binario no
   se borra ni se mueve.
4. El adjunto que una solicitud de revocatoria referencia (FK `ON DELETE RESTRICT`) no se mueve: queda en el trámite como
   histórico. Los históricos por revocatoria tampoco se tocan.
5. Las versiones creadas antes por `documento_cargado_admin` se migran (DDL 226), solo si el trámite tiene un vigente
   del mismo tipo (si no, ese histórico es el documento efectivo) y no son del sistema ni de la compañía. La migración
   apaga `row_security` para que un rol filtrado por RLS falle en vez de migrar cero filas.
6. **El `Down` no hace nada**: la tabla es evidencia. Revertir no la borra ni devuelve a la vista lo reservado.
7. La auditoría de impronta firmada del adjunto movido recibe el mismo soft-delete que en las demás rutas de reemplazo.

## Ampliación HU #15250 (vías de escritura)
- El cambio con motivo cubre cualquier documento (usuario, sistema, compañía, FLITO) menos los consolidados.
- En las vías del asistente, un Super Admin no reemplaza sin motivo: subida, presign y registro responden
  `motivo_requerido` y remiten a «Actualizar documento»; la carga masiva no reemplaza. Adjuntar sin retirar nada sigue
  igual. El borrado exige motivo y es un retiro al almacén, sin id de reemplazo. Los demás roles no cambian.
- Quedan fuera las regeneraciones y los borrados de rebote (HU #15251).

## Alternativa descartada
**Marca en la misma tabla** (columna «reservado»): obliga a filtrar cada lectura de adjuntos (detalle, descargas,
consolidado, PDF, API externa, red, organismo); una sola omisión expone el documento, y la inmutabilidad tendría que
convivir con los borrados y regeneraciones de esa tabla.

## Consecuencias
- A favor: ninguna lectura actual ve las versiones sin pedirlo; los borrados de adjuntos no las alcanzan.
- En contra: las referencias sin FK al id anterior (historial, eventos) dejan de resolver contra la tabla de adjuntos
  hasta que existan los endpoints de versiones (HU #15252).
- Un rollback de la versión deja los documentos reservados sin ninguna pantalla que los muestre; recuperarlos es una
  operación manual y deliberada.
- Un trámite con versiones no se puede borrar físicamente.
- La retención y supresión (Ley 1581) queda sin definir: requiere PO y Legal.

## Ampliación HU #15251 (procesos posteriores)
- El documento puesto o reemplazado por el Super Admin se marca en el adjunto (`is_super_admin_upload`, DDL 227, con
  relleno desde los eventos `documento_cargado_admin`). `source` no basta: el gestor también carga como `user`.
- Regeneración, cargas del gestor, portal, lotes, licencia de tránsito y borrado del gestor no lo pisan, duplican ni
  retiran (`documento_de_super_admin` / `adjunto_protegido`). La firma automática de impronta no reescribe su archivo.
- Las rutas que sí deben retirarlo (cambio de la persona de un actor: certificado de identidad, RUES y escritura; cambio
  de decisión de prenda: su soporte) lo mueven al almacén, sin id de reemplazo y sin borrar el binario.
- La revocatoria no cambia: queda histórico, visible, como los demás.

## Ampliación HU #15252 (quién ve el anterior)
- Versiones: `GET /api/v1/admin/tramites/{id}/documentos/versiones` (`/{versionId}/preview-url`, `/{versionId}/download`),
  solo rol SuperAdmin; cualquier otro recibe 404 (no 403).
- Cuentan como versión las del almacén y los históricos que un `documento_cargado_admin` nombra como reemplazados y aún
  tienen reemplazo o vigente de su tipo. Los históricos por revocatoria no cambian.
- Filtrado en servidor para los demás roles: adjuntos (listado, vista, descarga, borrado, red, organismo), historial,
  detalle y PDF de seguimiento. Sin contexto HTTP se oculta. El retiro del Super Admin guarda su motivo en la bitácora.
- El historial marca `documento.esVersion` y `documento.anteriorEsVersion` para que el Super Admin abra la versión.

## Ajuste HU #15251 (decisión del usuario)
- En subsanación el gestor sí reemplaza el documento del Super Admin (subida y presign/register, también por carga masiva):
  el nuevo queda vigente y el anterior pasa al almacén con `replacement_attachment_id`, sin borrar el binario. Procesos
  automáticos, portal, lotes de integración, licencia de tránsito y borrado del gestor no cambian.
- Lo que un Super Admin adjunta por primera vez (asistente o carga masiva) también queda marcado y protegido. Lo cargado
  así antes de esta versión no se puede identificar y el DDL 227 no lo marca.

## Ampliación HU #15253 (auditoría y consolidados)
- La línea de Auditoría (`admin.tenant_config_audit_logs`, `module=tramites`, `entity_name=tramite_documento`) se escribe
  con el mismo contexto y en la misma transacción que el documento; no se usa `IAdminAuditWriter`, que traga errores. Un
  trigger rechaza `UPDATE` y `DELETE` de esas líneas (DDL 228) y la auditoría por compañía las excluye. La IP sale de
  `X-Forwarded-For` contada desde la derecha (misma regla que el visor).
- Los consolidados ya armados contienen el documento anterior y varias vías sirven el PDF guardado sin mirar la vigencia
  (descarga del organismo, adjunto por id, lectura estricta en estado final, cargado a mano, radicado). Por eso, cuando un
  cambio del Super Admin retira algo, los consolidados pasan también al registro reservado. Consecuencias: el consolidado
  cargado a mano deja de prevalecer, el maestro radicado ante Quipux deja de poder verse desde el trámite (queda como
  versión) y un trámite migrado en estado final se queda sin consolidado (no se puede regenerar). Pendiente de PO.
- No alcanza a lo ya entregado (descargas, ZIP de lotes, envíos a Quipux) ni a los cambios hechos antes de esta versión.
