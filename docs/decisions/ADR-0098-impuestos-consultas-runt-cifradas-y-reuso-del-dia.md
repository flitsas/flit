# ADR-0098: Impuestos guarda cifrada cada consulta al RUNT y la reutiliza el mismo día en Colombia (enmienda a DA-7 de ADR-0093)

**Fecha**: 2026-12-09
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (la aceptación es exclusiva de un humano, regla FLIT 15), PO, Security
**Tags**: backend, datos, seguridad, ley-1581, impuestos, core-impuestos
**Base de código**: `feature/ajuste-avisos-detalle-impuesto@e77d3a2f7`
**Relación**: **enmienda** la viñeta «PII (DA-7=b)» de `ADR-0093-impuestos-integracion-directa-api-liquidacion.md` (§Consecuencias → Cambios operacionales) y `docs/impuestos/plan-implementacion.md` §1.7. ADR-0093 está en Propuesto: no hay ADR Aceptado que reemplazar. **Supersedes**: ninguno.
**Origen**: hallazgo B1 de la revisión de código de la rama; decisiones del usuario del 2026-12-09: guardar cifrados los datos del RUNT que faltan, conservarlos para auditoría y proyección futura, y reutilizarlos dentro del mismo día calendario en Colombia.

> Número: `ADR-0092` no se usa (ver la nota de ADR-0093) y `ADR-0097` lo citan `contracts/openapi/core-api.v1.yaml` y el código de sesión de core-api (HU #14830-#14835) sin que exista el archivo en `docs/decisions/`. Por eso esta enmienda toma `ADR-0098`.

## Contexto

DA-7=b (ADR-0093) fijó qué datos del propietario guarda `core-impuestos`: tipo y número de documento y nombre, cifrados, más el resultado completo cifrado. **La dirección, el correo y los teléfonos no se guardan**: solo viven en memoria mientras se arma la solicitud (`DatosRunt`, `Modulos/Ejecucion/ClienteRunt.cs:7-13`; `DatosItem`, `ConstructorSolicitud.cs:9-11`).

El tope de placas por departamento en el scraper (`OpcionesEjecucion.TopePara`) se evalúa en el registro previo al POST, **después** de consultar el RUNT (`ConsumidorLiquidacion.RegistrarEnvioAsync`, `ConsumidorLiquidacion.cs:337-346`). Si el departamento está lleno, la placa se aparca en `PENDIENTE`. Cuando hay hueco, `DespachadorEnvio.SoltarAsync` la devuelve a `CONSULTANDO_RUNT` y `ProcesarAsync` llama **otra vez** a `IClienteRunt.ConsultarPorPlacaAsync` (`ConsumidorLiquidacion.cs:172`). Lo hace porque `ConstructorSolicitud.Construir` necesita modelo, marca, organismo, correo, teléfono y dirección, y esos datos no se guardaron. Pasa lo mismo con el reenvío por `rate_limited`, con el relanzamiento y con la misma placa en otra liquidación del mismo día.

Efecto medido sobre un lote real: unas 239 de 243 placas de Bogotá consultarían el RUNT dos o más veces. Eso:

- **duplica el consumo del RUNT** que `core-consultas` mide por producto y por compañía (ADR-0093, ADR-0065) y la carga sobre el `LimitadorIntempo`;
- **repite un tratamiento de datos personales** en la fuente (Ley 1581, art. 3 lit. g: la consulta es tratamiento).

Restricciones:

- Ley 1581 de 2012 y Decreto 1377 de 2013: finalidad, necesidad, temporalidad, seguridad y acceso restringido.
- DA-7=b sigue vigente en lo demás: documento y nombre sin enmascarar en pantalla y reportes, y nunca dirección, correo ni teléfono en API, exportes ni logs.
- Mecanismo de cifrado ya aprobado: Data Protection propio de `core-impuestos` con certificado, *purpose* `impuestos.pii.v1` (`Plataforma/ProteccionDatos.cs`, `IProteccionImpuestos.ProtegerPii`). Es el mismo de `documento_numero_cifrado` y `propietario_nombre_cifrado` (plan §4.2).
- Precedente: Diagnóstico ya guarda cifrada la respuesta completa de cada fuente (`diagnostico.consultas.respuesta_fuente_cifrada`, `ADR-0076-diagnostico-respuesta-completa-de-la-fuente-con-pii-cifrada.md`).

## Decisión

1. **Cada consulta al RUNT con resultado se guarda.** Toda respuesta `Encontrado` del RUNT que `core-impuestos` pida para una liquidación (lote, individual, relanzamiento, reanudación tras cupo, reenvío) se guarda como una fila de la tabla nueva **`impuestos.consultas_runt`**. La fila es de la compañía y lleva la placa, el instante de la consulta, el día calendario en Colombia y el `DatosRunt` completo cifrado. Los `DatosRunt` son tipo y número de documento, nombre, modelo, marca, organismo de tránsito, correo, teléfono, departamento, ciudad y dirección del propietario, y tipo de servicio. Las respuestas `NoEncontrado` y `Transitorio` no se guardan.
2. **Cifrado.** Con el Data Protection de `core-impuestos` y el *purpose* `impuestos.pii.v1` (`IProteccionImpuestos.ProtegerPii` sobre el JSON serializado con un número de formato). No hay *purpose*, certificado ni dependencia nuevos.
3. **Reuso el mismo día en Colombia.** Antes de llamar al RUNT, el consumidor busca la consulta más reciente de **la misma compañía y la misma placa** cuyo `dia_consulta` sea el día de hoy en `America/Bogota`, calculado con `TimeProvider`. Si la encuentra y la puede descifrar, la usa y no llama al RUNT. Desde las 00:00 de Colombia ya no hay consulta del día: se consulta el RUNT y se guarda una fila nueva. Las filas anteriores **no se borran**.
4. **Ámbito por compañía.** El reuso nunca cruza compañías:
   - el RUNT se mide y se cobra por compañía (`x-flit-tenant-id`);
   - el aislamiento del esquema (`TenantFilter`, ADR-0093 E1/E6) no permite leer filas de otra compañía;
   - reutilizar la consulta de otra compañía sería tratar sus datos para una finalidad ajena.
5. **El ítem enlaza la consulta que usó** (`liquidacion_items.consulta_runt_id`). Así la auditoría responde qué consulta alimentó cada envío.
6. **Retención: se conservan.** Las consultas no se borran. Finalidades declaradas:
   - (a) liquidar el impuesto de la placa;
   - (b) auditoría del tratamiento: qué se consultó, cuándo, y qué ítem lo usó;
   - (c) proyección futura de información del RUNT en el módulo Impuestos.
   **La conservación indefinida exige una política de retención y finalidad que fijen el PO y Security** en el gate G-12 de ADR-0093, antes de pasar a QA o PDN. Si esa política fija un plazo, la purga será otra HU: la tabla permite borrar por `consultado_en` sin tocar `liquidacion_items`, porque el FK del ítem se suelta con `ON DELETE SET NULL`.
7. **Nunca se expone.** Ni la tabla ni su contenido entran en DTOs, reportes, exportes, eventos ni logs **hasta que una HU futura defina qué se muestra y a quién**, con su propio permiso. Los logs del reuso llevan solo ids. Los tipos que llevan el dato en memoria redactan su `ToString`, como `DatosRunt` y `DatosItem`.
8. **Sin consulta del día, como antes.** Si no hay fila del día o no se puede descifrar, se consulta el RUNT. No hay backfill.

DA-7=b queda así: «La dirección, el correo y los teléfonos del propietario se guardan **solo** dentro de la consulta del RUNT cifrada (`impuestos.consultas_runt`), para liquidar, auditar y una proyección futura. Nunca se muestran, exportan ni registran en logs mientras una HU no lo defina. Su plazo de conservación lo fija la política de retención del PO y Security.»

## Alternativas consideradas

### Opción 1: Aceptar la doble consulta al RUNT

**Pros:**
- Cero cambios de esquema ni de código.
- No se guarda ningún dato de contacto.
- El dato siempre es el más reciente.

**Cons:**
- Unas 239 de 243 placas de un lote de Bogotá van dos o más veces al RUNT. Se duplican el consumo medido por compañía y la carga sobre el `LimitadorIntempo`.
- Repite el tratamiento de datos personales en la fuente.
- La segunda consulta puede fallar por un transitorio y dejar en `ERROR` una placa que ya tenía todo.

**Esfuerzo:** S
**Riesgos:** costo y cupo del RUNT. El usuario la descartó el 2026-12-09.

### Opción 2: Valor cifrado en la fila del ítem (`liquidacion_items.datos_runt_cifrado`) y reuso buscando otros ítems

**Pros:**
- No crea entidad nueva.
- El dato está junto al ítem que lo usó.
- La migración es pequeña: dos columnas.

**Cons:**
- Cada reuso copia el mismo dato cifrado a otro ítem. Hay N copias de una sola consulta y la auditoría no distingue una consulta real de una copia.
- Para buscar «la consulta del día» hay que recorrer `liquidacion_items` por compañía y placa, una tabla que crece con todo el ciclo de liquidación.
- Proyectar el RUNT a futuro obliga a leerlo desde los ítems, mezclado con el estado del envío.

**Esfuerzo:** M
**Riesgos:** duplicación de PII y una auditoría ambigua.

### Opción 3: Tabla propia `impuestos.consultas_runt` (una fila por consulta real) y FK desde el ítem — **elegida**

**Pros:**
- **Una fila = una consulta real al RUNT.** Es el rastro de auditoría natural: compañía, placa, instante y datos, más los ítems que la usaron por el FK.
- La búsqueda del reuso es un índice estrecho `(tenant_id, placa, dia_consulta, consultado_en DESC)`.
- La PII no se duplica entre ítems: N ítems apuntan a la misma consulta.
- Queda lista para la proyección futura y para una purga por plazo sin tocar los ítems.

**Cons:**
- Es una entidad nueva, con su configuración, su aislamiento por compañía y la prueba de entidades con tenant.
- Una escritura más por consulta, en su propio contexto.
- Dos ítems de la misma placa que se procesan a la vez pueden consultar los dos el RUNT. Es raro, y la auditoría refleja las dos consultas reales.

**Esfuerzo:** M
**Riesgos:** retención indefinida de PII cifrada hasta que se fije la política (ver Base legal).

## Base legal y justificación (Ley 1581)

- **Finalidades:** liquidar el impuesto vehicular de la placa que el cliente cargó; auditar el tratamiento; y proyectar a futuro datos del RUNT en Impuestos. **La finalidad (c) no está activa**: hasta que una HU la defina, el dato no se lee para ella. Las tres finalidades deben quedar en el aviso de privacidad o en el contrato con el cliente. Eso lo confirman el PO y el área legal.
- **Necesidad:** se guarda solo lo que el RUNT entregó para armar la solicitud (`DatosRunt`), no la respuesta cruda completa del rpc.
- **Menos tratamiento en la fuente:** reutilizar la consulta del día evita consultas repetidas a una fuente de datos personales.
- **Temporalidad: pendiente.** La conservación indefinida **no es una política**. El PO y Security deben fijar el plazo y la finalidad en el gate G-12. Mientras no la fijen, esta decisión no pasa de DEV.
- **Seguridad:** cifrado en reposo con el Data Protection del servicio (llaves en `impuestos.data_protection_keys`, protegidas con certificado fuera de la base y del repo). Sin exposición por API, exportes ni logs. El acceso queda solo en el proceso del servicio.

## Condiciones de Seguridad para QA y PDN (revisión del 2026-12-09)

Veredicto del security-agent: PASS condicionado. Sin bloqueantes para DEV. Antes de QA o PDN:

1. **Temporalidad (G-12).** El PO, Security y el área legal fijan plazo y finalidad de la retención, incluidos los respaldos de la base. Hasta entonces la migración R4 no pasa de DEV.
2. **Derechos del titular (arts. 8 lit. e, 14 y 15).** Falta un procedimiento para consultar y suprimir las consultas guardadas de un titular: borrado físico por compañía y placa, o por documento. Si se espera volumen, una columna con el HMAC del documento (llave del servicio, no reversible) permite localizarlas sin descifrar todo. Se define quién lo ejecuta y cómo queda la evidencia.
3. **Finalidad y minimización.** G-12 decide si, pasado el día de reuso, se eliminan los campos de contacto (correo, teléfono y dirección). La finalidad «proyección futura» queda inactiva hasta que exista su HU y su base contractual.
4. **gitleaks** corre limpio en CI.

Endurecimientos opcionales, que no bloquean: FK compuesto `(tenant_id, consulta_runt_id) → (tenant_id, id)`; trigger que rechace UPDATE en `consultas_runt` (el DELETE se permite para la purga y la supresión); y, en el runbook de rotación del certificado de Data Protection, conservar el certificado anterior para descifrar (`UnprotectKeysWithAnyCertificate`). Si no se conserva, las consultas guardadas quedan ilegibles.

## Consecuencias

### Lo que se gana

- Una consulta al RUNT por compañía, placa y día de Colombia. En el lote de Bogotá de 243 placas se pasa de unas 480 consultas a 243. Los reenvíos por `rate_limited`, los relanzamientos y otros lotes del mismo día tampoco vuelven a consultar.
- Un rastro auditable de cada consulta real y de qué ítem la usó.
- La transición `CONSULTANDO_RUNT → PENDIENTE` (sin cupo del departamento) entra en la tabla del dominio (`TransicionesItem`). Hoy se asigna a mano en `RegistrarEnvioAsync`.

### Lo que se pierde

- DA-7 deja de ser «la dirección y el contacto nunca tocan la base»: pasan a guardarse cifrados y conservados.
- Frescura del dato dentro del día. Un cambio en el RUNT antes de la medianoche no se ve hasta el día siguiente. **Excepción (decisión del usuario, 2026-12-09):** relanzar un ítem que quedó en `DATOS_INCOMPLETOS` fuerza una consulta nueva al RUNT aunque exista una del día (es cuando el usuario espera ver el dato corregido); la consulta nueva se guarda y pasa a ser la del día.

### Lo que no cambia

- `ConstructorSolicitud`, la homologación, `/fuentes` y la copia de configuración se evalúan en cada uso con la configuración vigente.
- Contratos: sin cambios en `impuestos.v1.yaml` ni en `impuestos-events.v1.yaml`.

## Aplicabilidad a las convenciones de datos (se suma a ADR-0093 §Aplicabilidad)

- **E1 y E6** (FK simples, sin RLS) aplican a `consultas_runt` y a `fk_liquidacion_items_consultas_runt`.
- **E8 (nueva). `consultas_runt` sin `created_by`/`updated_by`/`deleted_at`.**
  - **Motivo:** la escribe el servicio y no un usuario. Solo se agregan filas y nunca se actualizan. Una purga futura será física, por política.
  - **Alcance:** solo esa tabla.
  - **Mitigación:** `consultado_en`, y el FK desde el ítem para saber quién la usó.

## Notas para agentes

- **Database Agent:**
  - migración `R4_ConsultasRunt` (nombre sugerido): tabla, índice, CHECK de coherencia del día, la columna `consulta_runt_id` con su FK `ON DELETE SET NULL` y su índice, y los comentarios `@pii`;
  - `Down` borra todo eso, y con ello las consultas guardadas.
- **Backend Agent:**
  - `RepositorioConsultasRunt` (obtener la del día o consultar y guardar) con `TimeProvider` y `America/Bogota`;
  - el consumidor usa el repositorio en lugar de `IClienteRunt` directo;
  - transición `SinCupoDepartamento`;
  - ningún DTO ni log lleva el contenido.
- **QA Agent:**
  - exactamente 1 llamada al RUNT por placa al aparcar y reanudar;
  - reuso el mismo día entre liquidaciones;
  - consulta nueva después de las 00:00 de Colombia (cuidado con las 19:00 a 23:59 de Colombia, que ya son el día siguiente en UTC);
  - otra compañía no reutiliza;
  - respuestas y logs sin correo, teléfono ni dirección.
- **Security Agent:**
  - G-12: política de retención y finalidad (bloqueante para QA y PDN);
  - confirmar que ningún endpoint ni exporte lee `consultas_runt`;
  - retención de respaldos.
- **Infra Agent:**
  - sin variables nuevas;
  - la imagen debe traer los datos de zona horaria (`tzdata`/ICU) para resolver `America/Bogota`, o el servicio usa el desfase fijo −05:00 (Colombia no tiene horario de verano).

## Enmienda 1 (2026-12-11): visualización del RUNT completo y atributos de flota (HU #14959, T1)

**Status de la enmienda**: Propuesto. La aceptación es exclusiva del Líder Técnico humano. Mientras siga en Propuesto, C8 (visor) y E4 (proyección de atributos) no pasan de DEV.
**Origen**: plan `docs/impuestos/plan-correccion-flota-2026-12-10.md` §3e (C7, C8), §E4 y decisión D14 (`docs/impuestos/decisiones-flota.md`).

Esta enmienda define «la HU» que pedía el texto de DA-7 de arriba («Nunca se muestran … mientras una HU no lo defina») para dos usos, y deja todo lo demás igual.

### E1-a. Quién ve el RUNT completo y qué ve (C7, C8, D14=a)

- **Quién:** quien ya ve al propietario en el detalle del ítem, es decir, el permiso `impuestos.liquidaciones.ver` de su compañía (y el Super Admin en la vista entre compañías, que ya se audita aparte). **Sin permiso nuevo.**
- **Qué:** el JSON del vehículo guardado en `consultas_runt` (campo `Cuerpo` de `DatosRuntGuardados`), por secciones: información general, datos técnicos, SOAT, RTM, propietarios, gravámenes y limitaciones (`GET …/liquidaciones/{id}/items/{itemId}/runt`, esquema `RuntCompleto` de `impuestos.v1.yaml`).
- **Qué no:** sin descarga ni exportación, ni en reportes ni en exportes Excel/PDF. La dirección, el correo y los teléfonos del propietario siguen fuera de cualquier otro DTO, reporte y log.
- **Auditoría:** cada lectura deja una fila en `impuestos.auditoria_lectura_backoffice` (quién por su `sub`, cuándo y el recurso `runt_completo:{itemId}`) **antes** de leer: si no se puede auditar, no se lee.
- **Sin cuerpo:** si el formateo del RUNT falló, se guarda el marcador `cuerpo_no_disponible` y el evento `runt_cuerpo_no_formateado` (solo ids); la API responde `disponible=false`.

### E1-b. Atributos no personales de flota (E4)

- Se proyectan a `placas_compania` solo atributos **del vehículo**, nunca del propietario: clase, servicio, tipo de energía (combustible), año del modelo, fecha de matrícula y último avalúo informado por el portal.
- Un dato ausente queda null o conserva el anterior; nunca 0.
- La proyección desde el RUNT corre detrás de una bandera de configuración, apagada en QA y PDN mientras G-12 no se resuelva.

### E1-c. Lo que no cambia

- G-12 (retención y finalidad) sigue bloqueando QA y PDN para `consultas_runt`, y con ella C8 y la proyección E4.
- DA-7=b sigue vigente para todo lo no dicho aquí.

## ADRs relacionados

- `ADR-0093-impuestos-integracion-directa-api-liquidacion.md`: DA-7=b, que esta decisión enmienda.
- `ADR-0076-diagnostico-respuesta-completa-de-la-fuente-con-pii-cifrada.md`: precedente de respuesta de fuente cifrada y conservada (`diagnostico.consultas.respuesta_fuente_cifrada`).
- `ADR-0065-consultas-externas-capacidad-de-plataforma.md`: medición del RUNT por producto en `core-consultas`.
- `ADR-0072-diagnostico-aislamiento-por-tenant.md`: forma del aislamiento que se copia.
- Plan: `docs/impuestos/plan-implementacion.md` §1.7, §3.2, §4.1 y §4.2.
