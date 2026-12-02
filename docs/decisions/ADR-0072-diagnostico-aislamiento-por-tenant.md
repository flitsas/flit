# ADR-0072: Diagnóstico aísla por empresa con un filtro global de EF, una prueba de fuga por endpoint y una regla propia de schema

**Fecha**: 2026-10-21
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana, regla FLIT 15). Redactado durante la implementación de la HU #13722.
**Tags**: arquitectura, backend, datos, seguridad, multi-tenant
**Épica / Feature / HU**: #12881 / #13715 / #13722 (F00.1-H2), ampliado en #13736 (configuración por compañía) y #13738 (cabecera e historial de estados), y convertido en regla general del schema `diagnostico` para D1 y D2 · **Plan**: `docs/diagnosticos/plan-implementacion-diagnostico-vehicular-v2.md` §4 (b), §5, RD-3
**Enmendado por**: [ADR-0086](ADR-0086-diagnostico-ajuste-flit-dictamen-y-notificaciones.md) (Propuesto, HU #14563): versión de fila en `vehiculos` (R1), ajuste FLIT en `dictamenes` (R7) y excepciones acotadas a `notificaciones` (R8). Este ADR sigue en Propuesto.
**Enmendado por ADR-0088 (Propuesto)**: [ADR-0088](ADR-0088-diagnostico-estadisticas-y-reportes-en-vivo.md) (HU #14579) agrega la tabla `accesos_reporte`, clase (b), solo inserción y sin PII salvo `usuario_id` (`@pii:low`); ver su fila en «Aplicabilidad a las tablas existentes». Este ADR sigue en Propuesto.

## Contexto

`core-diagnostico` es un servicio nuevo con base y esquema propios (`diagnostico`), dueño de sus tablas. Varias empresas
comparten la misma base. En el repo ya hubo fugas por un filtro olvidado: el aislamiento de `core-api` dependía de RLS sin
`FORCE ROW LEVEL SECURITY` con la app como dueña de las tablas. Comparendos filtra a mano con `Where(TenantId)` en cada
consulta. El backoffice FLIT necesita leer entre empresas (D-16), pero solo de forma acotada y auditada (ADR-0069).

El checklist de datos (`.claude/skills/db-schema-validator/checklist-validacion-schema.md`) está pensado para `core-api`:
columnas genéricas `created_*`/`updated_*`/`deleted_*`, `row_version` con trigger, `audit_log` común y FK con `ON UPDATE`
explícito. Ese modelo no encaja con un servicio que no tiene `audit_log`, no borra nada (R-18) y lleva su propia
auditoría de negocio. Justificar las mismas desviaciones tabla por tabla en cada migración no escala: D1 y D2 añaden
vehículos, celdas, intentos, dictámenes, derivaciones y evidencias (plan §5). Por eso este ADR fija una **regla general
del schema `diagnostico`** y deja las excepciones por tabla solo para lo que se salga de ella.

## Decisión

### Parte 1: aislamiento por empresa

1. **Filtro global (B2).** Toda entidad de negocio implementa `IEntidadDeEmpresa` (`TenantId`). `TenantFilter.Aplicar`
   le pone por convención un `HasQueryFilter` con la empresa del token (`IPlatformTenantAccessor`, vía
   `DiagnosticoDb.EmpresaActual`). Es cerrado por defecto: sin empresa no se ve ninguna fila. El SuperAdmin **no** se lo salta.
2. **Escritura.** Antes de `SaveChanges`, `TenantFilter.ValidarEscritura` hace tres cosas. Una entidad nueva sin
   `TenantId` toma el del token. Una fila de otra empresa, nueva, modificada o borrada, hace fallar todo el guardado
   (`EscrituraEntreEmpresasException`). Sin empresa en el token no se escribe nada.
3. **Lectura entre empresas.** Solo en `/backoffice/*`, con `IgnoreQueryFilters()`, la empresa explícita en `?empresa=` y
   una fila en `diagnostico.lecturas_backoffice` (F00.1-H5, patrón ADR-0069). `IgnoreQueryFilters()` no aparece en ningún
   otro módulo, y una prueba de arquitectura lo vigila (F00.1-H5). La **escritura** del backoffice sobre otra empresa no
   está decidida: ver «Pendiente: vía de escritura del backoffice».
4. **Pruebas obligatorias** en `tests/Flit.Diagnostico.Tests/Aislamiento/`:
   - `EntidadesConTenantTests` falla si una entidad mapeada que no es del SDK no implementa `IEntidadDeEmpresa` o no tiene el filtro.
   - `FugaEntreEmpresasTests` enumera los GET registrados (`EndpointDataSource`), salvo `/health*` y `/backoffice/*`. Si un
     GET no tiene escenario en `EscenariosDeFuga.Todos`, falla y lo nombra. Con dos empresas sembradas en el mismo
     Postgres, ninguna respuesta con el token de A contiene identificadores de B.
5. **CI no omite.** Con `CI=true`, el fixture falla si falta `ConnectionStrings__Core` o si Postgres no responde.

### Parte 2: regla del schema `diagnostico` frente al checklist de datos

Toda tabla del schema con `tenant_id` pertenece a una de dos clases, y solo a una.

**(a) Entidades de negocio** (estado mutable: `configuracion_empresa`, `diagnosticos`, y en D1/D2 `vehiculos`,
`consultas`, `dictamenes`, `derivaciones`, `evidencias`).

- **Concurrencia con `xmin`** mapeada con `IsRowVersion()`, en lugar de `row_version` + trigger `BEFORE UPDATE` (A16, B8).
  `xmin` es la columna de sistema que Postgres cambia en cada `UPDATE`, también los que llegan por SQL crudo, sin
  columna ni trigger que mantener. La comparación es por igualdad, así que el desbordamiento de 32 bits no afecta, y
  `VACUUM FREEZE` no reescribe `xmin` desde Postgres 9.4. B8 se cumple en lo funcional.
- **Autoría propia del dominio**, en lugar de `created_*`/`updated_*` genéricos (A5). Cada tabla guarda quién y cuándo
  con columnas que nombran el hecho de negocio (`usuario_creador_id`/`creado_en`, `contrato_actualizado_por/en`,
  `operativa_actualizada_por/en`, `usuario_override_id`/`override_en`, `canjeado_en`…), en `timestamptz` y con el usuario
  como seudónimo (`claim sub`, comentario `@pii:low`). Un `updated_*` único mezclaría hechos con dueños distintos. Cuando
  la historia de un cambio importa, la lleva un historial de la clase (b), no un trigger.
- **Sin borrado lógico** (A5, A6). No hay `deleted_at/by`: el producto no tiene flujo de baja ni retención ni purga
  (R-18). Lo que deja de valer se marca con su propio estado de negocio (`vigente`, `estado`, `cerrado_en`), y las FK con
  `RESTRICT` impiden además el borrado físico de filas con historia.
- **Sin triggers de auditoría genéricos** (A16). El schema no tiene `audit_log` (es otro servicio y otra base). La
  auditoría la dan los historiales de la clase (b) y las columnas de autoría.

**(b) Historiales y auditorías** (`lecturas_backoffice`, `cambios_contrato`, `historial_estado_diagnostico`, y en D2
`intentos_consulta`).

- **Solo inserción.** No llevan `updated_*`, `deleted_*`, `row_version`/`xmin` ni trigger de `audit_log` (A5, A6, A16):
  son ellas mismas el registro. Sus columnas de actor e instante (`usuario_id`, `fecha`/`en`/`inicio`) cumplen el papel
  de `created_by/at`; el actor es nulo solo cuando el hecho lo produce el procesador.
- La entidad expone solo `init` (salvo `TenantId`, que asigna `ValidarEscritura`) y el código no las modifica ni las borra.
  Hoy la base **no** lo impide: ver «Pendiente: solo inserción».

**(c) FK internas** (entre tablas del schema).

- **Preferiblemente compuestas con `tenant_id`**: la hija apunta a `(tenant_id, <padre>_id)` y el padre expone
  `uq_<tabla>_tenant_id UNIQUE (tenant_id, id)` (en EF, `HasPrincipalKey(x => new { x.TenantId, x.Id })`). Así la fila y su
  padre son de la misma empresa también ante SQL crudo, que el filtro global no cubre. La FK simple solo vale cuando la
  clave del padre ya es `tenant_id` (caso `cambios_contrato` → `configuracion_empresa`). El DDL de referencia del plan §5
  dibuja FK simples en `vehiculos`, `consultas`, `intentos_consulta`, `dictamenes` y `derivaciones`; al materializarlas,
  el `database-agent` las crea compuestas o las justifica como excepción en este ADR.
- **`ON UPDATE` implícito (`NO ACTION`)** (A8). EF Core no modela `ON UPDATE` y no lo emite. Es correcto porque las claves
  referenciadas son inmutables: `id` es uuid v7 generado por la aplicación (`ValueGeneratedNever`, sin setter público) y
  `tenant_id` no se reasigna (`ValidarEscritura` rechaza el cambio). Si alguien la cambiara por SQL crudo, `NO ACTION`
  rechaza el cambio; en una FK no diferible, `NO ACTION` y `RESTRICT` solo se distinguen en el momento de la comprobación.
- **`ON DELETE` explícito.** `RESTRICT` por defecto, y siempre que la hija sea un historial o auditoría (b): `CASCADE`
  reescribiría la historia. `CASCADE` solo se admite para una hija de composición pura de una entidad (a), sin valor de
  auditoría propio, y debe figurar en la tabla de aplicabilidad. Hoy ninguna tabla lo usa.

**(d) Criterios para que una tabla nueva quede cubierta sin tocar este ADR.** Una tabla con `tenant_id` queda cubierta
si cumple todos; si falla uno, la migración no se mergea sin una excepción escrita en la sección de excepciones por tabla.

1. `tenant_id uuid NOT NULL`, la entidad implementa `IEntidadDeEmpresa` y `EntidadesConTenantTests` pasa.
2. Pertenece a una sola clase, (a) o (b), y el comentario de la tabla lo dice (las de (b) terminan en «Solo inserción.»).
3. Clase (a): `xmin` con `IsRowVersion()`; autoría con columnas del dominio en `timestamptz`; sin `deleted_*`; sin triggers.
4. Clase (b): sin token de concurrencia, sin columnas de edición ni borrado, con actor e instante; entidad con `init`.
5. Toda columna `<tabla>_id` que apunte a una tabla del schema tiene FK, compuesta con `tenant_id` según (c), con
   `ON DELETE` explícito y sin `ON UPDATE` emitido.
6. PK `id uuid` v7 generada por la aplicación (`ValueGeneratedNever`), salvo relación 1:1 con la empresa (PK `tenant_id`).
7. Nombres en `snake_case` y en español según el plan §5; enumeraciones cerradas con `CHECK`; `jsonb` (nunca `json`) con
   `CHECK` de forma (`jsonb_typeof`); PII con comentario `@pii:*` y documentos cifrados (plan §9.3).
8. Si un GET la expone, su escenario está en `EscenariosDeFuga.Todos`.

**Fuera de la regla:** las tablas sin `tenant_id` (catálogos globales del plan §5: `reglas_dictamen`, `organismos`,
`departamentos_impuesto`) y las del SDK (outbox, inbox, historial de migraciones). `EntidadesConTenantTests` las
rechazaría si no están en la lista cerrada `CatalogosGlobales`. `organismos` y `departamentos_impuesto` conservan la
excepción de la HU #13723. `reglas_dictamen` ya tiene la suya en esta sección (corte 4, ADR-0077).

### Aplicabilidad a las tablas existentes

| Tabla | HU · migración | Clase | Concurrencia | Autoría | FK internas | Excepciones particulares |
|-------|----------------|-------|--------------|---------|-------------|--------------------------|
| `lecturas_backoffice` | #13722 · `D0_AislamientoYAuditoria` | (b) | — | `usuario_id`, `fecha` | Ninguna (`empresa_consultada` es otra empresa, sin FK) | `tenant_id` es la empresa **del lector** (FLIT), no la consultada |
| `configuracion_empresa` | #13736 · `D1_ConfiguracionEmpresa` | (a) | `xmin` | `contrato_actualizado_por/en`, `operativa_actualizada_por/en` | — | A3: PK `tenant_id`; A2: nombre en singular |
| `cambios_contrato` | #13736 · `D1_ConfiguracionEmpresa` | (b) | — | `usuario_id`, `fecha` | `tenant_id` → `configuracion_empresa(tenant_id)`, `RESTRICT` (simple, válida por (c)) | A13: `valor_anterior`/`valor_nuevo` en `jsonb` |
| `diagnosticos` | #13738 · `D1_CabeceraDiagnostico` | (a) | `xmin` | `usuario_creador_id`, `creado_en`, `cerrado_en`; transiciones en el historial | — (expone `uq_diagnosticos_tenant_id`) | Ninguna |
| `historial_estado_diagnostico` | #13738 · `D1_CabeceraDiagnostico` | (b) | — | `usuario_id` (nulo si fue el procesador), `en` | `(tenant_id, diagnostico_id)` → `diagnosticos(tenant_id, id)`, `RESTRICT` | Ninguna |
| `vehiculos` | #13735 · `D1_Vehiculos`; #13723 · `D2_MotorConsultas`; #13730b · `D2_LocatarioDeclaradoRespaldo`; #14563 · `R1_VersionFilaTablero`; #14582 · `S3_PropietarioDeclarado` | (a) | `xmin` | Del lote (`diagnosticos`); `runt_consultado_en` | `(tenant_id, diagnostico_id)` → `diagnosticos(tenant_id, id)`, `RESTRICT`; expone `uq_vehiculos_tenant_id` (D2) | Ninguna. PII `@pii:high`: `propietario_doc_cifrado`, `locatario_doc_cifrado` y, desde #14582 (`S3_PropietarioDeclarado`), `propietario_declarado_doc_cifrado` (propietario actual declarado por el cliente, con `propietario_declarado_doc_tipo`; solo se compara con el propietario del RUNT; `ck_vehiculos_propietario_declarado`). La S3 copia los bytes del declarado sin descifrar y **retira** `locatario_declarado_doc_tipo`/`locatario_declarado_doc_cifrado` (#13730b) con sus checks `ck_vehiculos_locatario_declarado` y `ck_vehiculos_locatario_declarado_con_proveedor`. `cambio_propietario` (boolean nulo, **sin PII**: resultado persistido de la comparación, `ck_vehiculos_cambio_propietario`). Desde #14563 (ADR-0086 D-1): `version_tablero` (bigint, default 0, sin PII), `ck_vehiculos_version_tablero` (`>= 0`) e `ix_vehiculos_tablero` (`tenant_id, diagnostico_id, version_tablero`). Desde la HU de saneamiento · `S1_Saneamiento` (ADR-0087): `saneamiento_estado` (varchar(16) nulo, sin PII, copia del estado del saneamiento no anulado que solo escribe `EscritorSaneamiento` con `ExecuteUpdate` junto con `version_tablero`), `ck_vehiculos_saneamiento_estado`, `ix_vehiculos_saneamiento (tenant_id, saneamiento_estado) WHERE saneamiento_estado IS NOT NULL` e `ix_vehiculos_identificador_prefijo (tenant_id, identificador_norm varchar_pattern_ops)` |
| `consultas` | #13723 · `D2_MotorConsultas`; #13746 · `D2_ReprocesoUsuarioCelda`; #13727 · `D5_ConsultasPorBus` | (a) | `xmin` | `actualizado_en`, `usuario_manual_id`, `dato_obtenido_en`, `reproceso_usuario_id` (reproceso pendiente; lo limpia el cierre, `ck_consultas_reproceso_usuario`); intentos en `intentos_consulta` | `(tenant_id, vehiculo_id)` → `vehiculos`, `(tenant_id, diagnostico_id)` → `diagnosticos`, `(tenant_id, reutilizada_de_id)` → `consultas`; todas `RESTRICT`; expone `uq_consultas_tenant_id` | A11 en `ix_cola`, cuyo dueño es el reconciliador desde ADR-0075 (ver excepciones). Desde #13727 (ADR-0075), columnas técnicas sin PII y sin índice propio: `trabajo_id` (uuid nulo, trabajo vigente del bus, sin FK) y `republicaciones` (smallint, defecto 0, `ck_consultas_republicaciones` 0..1) |
| `intentos_consulta` | #13723 · `D2_MotorConsultas`; #13737 · `D2_IntentosConsultaRegistro`; #13790 · `D3_PersonasVehiculo` | (b) | — | `usuario_id` (nulo si fue el procesador), `inicio`/`fin` | `(tenant_id, consulta_id)` → `consultas`, `(tenant_id, vehiculo_id)` → `vehiculos`, `(tenant_id, diagnostico_id)` → `diagnosticos`, `(tenant_id, persona_id)` → `personas_vehiculo` (nula en las fuentes por vehículo, `ix_intentos_consulta_persona`); todas `RESTRICT` | Ninguna |
| `personas_vehiculo` | #13790 · `D3_PersonasVehiculo` | (a) | `xmin` | `creado_en` (cierre de la celda RUNT); se escribe una sola vez | `(tenant_id, vehiculo_id)` → `vehiculos(tenant_id, id)`, `RESTRICT`; expone `uq_personas_vehiculo_tenant_id` | Ninguna. PII `@pii:high`: `doc_cifrado` (Data Protection, HU #13751); sin nombres. `ux_personas_vehiculo_rol_orden (tenant_id, vehiculo_id, rol, orden)`; CHECK de `rol`, `origen`, `orden >= 1` y `ck_personas_vehiculo_declarado_solo_locatario` |
| `evidencias` | #13846 · `D4_Evidencias`; #13850 · `D4_ColaZip` | (a) | `xmin` | `solicitado_por`, `creado_en`, `generado_en`; invalidar = `vigente=false`, sin borrado | `(tenant_id, diagnostico_id)` → `diagnosticos(tenant_id, id)`, `(tenant_id, vehiculo_id)` → `vehiculos(tenant_id, id)`; ambas `RESTRICT`; expone `uq_evidencias_tenant_id` | A11 en `ix_evidencias_cola` (ver excepciones). PII `@pii:low`: `solicitado_por` |
| `archivo_local` | #13846 · `D4_Evidencias`; `D4_ArchivoLocalSoloInsercion` | (b) | — | `creado_en`; solo inserción | Ninguna | Solo pruebas automáticas (`Diagnostico:Archivos:GuardarEnBase`). PII `@pii:medium`: `contenido`; `ck_archivo_local_tipo` |
| `organismos` | #13723 · `D2_MotorConsultas` | Catálogo global (sin `tenant_id`) | — | — | Ninguna | A3, A4, A5, A20 (ver excepciones) |
| `departamentos_impuesto` | #13723 · `D2_MotorConsultas` | Catálogo global (sin `tenant_id`) | — | `actualizado_en` | Ninguna | A3, A4, A5, A20 (ver excepciones) |
| `reglas_dictamen` | corte 4 · ADR-0077 | Catálogo global (sin `tenant_id`) | `xmin` | — | Ninguna | A3, A4, A5, A16, A20 (ver excepciones). A3: la PK es uuid v5 estable, no el código natural; la unicidad de negocio es `(catalogo_version, tipo_tramite_codigo, codigo)` |
| `definiciones_fuentes_obligatorias` | corte 8 · ADR-0078 | Catálogo global (sin `tenant_id`) | `xmin` | `actualizado_en`, `actualizado_por` (`@pii:low`) | Ninguna | A3, A4, A5, A6, A16, A20 (ADR-0078). PK uuid de la aplicación, `ValueGeneratedNever` |
| `fuentes_definicion_obligatoria` | corte 8 · ADR-0078 | Catálogo global (sin `tenant_id`) | — | — | `definicion_id` → cabecera, `ON DELETE CASCADE`, sin `ON UPDATE` | A3, A4, A5, A8, A20 (ADR-0078). PK `(definicion_id, fuente)` |
| `dictamenes` | corte 4 · ADR-0077; índice de cola en el corte 6; ajuste FLIT en R7 · ADR-0086; trámite del ajuste en #14563 · `R9_AjusteConTramite` | (a) | `xmin` | `creado_en`; override en `usuario_override_id` / `override_en` (nulos); ajuste FLIT en `ajuste_motivo` (`@pii:low`, 10..500) y `ajustado_desde_version` (= `version - 1`), con `ck_dictamenes_override`, `ck_dictamenes_ajuste`, `ck_dictamenes_ajuste_motivo`, `ck_dictamenes_manual` y `ck_dictamenes_version`; `redactado_por` admite `MANUAL` (R7 reemplaza `ck_dictamenes_redactado_por` y `ck_redaccion`); desde R9 (AC23, ADR-0084) `ajuste_con_tramite` (boolean, default false, sin PII: el vehículo ya tenía trámite al confirmar el ajuste) con `ck_dictamenes_ajuste_con_tramite` (solo en ajustes); su Down se bloquea si hay versiones marcadas | `(tenant_id, vehiculo_id)` → `vehiculos(tenant_id, id)`, `RESTRICT`, sin `ON UPDATE` emitido; expone `uq_dictamenes_tenant_id`; `ux_dictamen_version (tenant_id, vehiculo_id, version)`; índice único parcial `(tenant_id, vehiculo_id) WHERE vigente` (`ux_dictamen_vigente`) | A11 en `ix_redaccion_pendiente (redaccion_disponible_desde) WHERE estado_redaccion = 'PENDIENTE' AND vigente` (corte 6, ver excepciones). Sin PII en claro (`usuario_override_id` es uuid); `ajuste_motivo` es texto digitado de soporte (`@pii:low`), solo backoffice, nunca en DTO de compañía, eventos ni logs. Sin `HasData` |
| `notificaciones` | #14563 · `R8_Notificaciones` | (a) | `xmin` (`leida_en` mutable) | `usuario_id` (destinatario, `@pii:low`), `creada_en`, `leida_en` | `(tenant_id, diagnostico_id)` → `diagnosticos(tenant_id, id)`, `CASCADE` (hija de composición pura, inerte porque `diagnosticos` no se borra) | ADR-0086: purga física a 90 días; `referencia_id` polimórfica sin FK; `ix_notificaciones_retencion (creada_en)` sin `tenant_id` al frente; quinta escritura entre empresas (`TrabajadorPurgaNotificaciones`, lista blanca); `ck_notificaciones_datos` impide texto libre |
| `saneamientos` | HU de saneamiento · `S1_Saneamiento` (ADR-0087) | (a) | `xmin` | `solicitado_por/en`, `tomado_por/en`, `cerrado_por/en`, `anulado_por/en` (`@pii:low`), `anulado_por_flit`; transiciones en `saneamiento_historial` | `(tenant_id, diagnostico_id)` → `diagnosticos(tenant_id, id)` y `(tenant_id, vehiculo_id)` → `vehiculos(tenant_id, id)`, ambas `RESTRICT`; expone `uq_saneamientos_tenant_id` | ADR-0087 excepción 1: A11 en `ix_saneamientos_bandeja (estado, solicitado_en, id)` (bandeja entre compañías, solo `Modulos/Backoffice`). `ux_saneamiento_vigente (tenant_id, vehiculo_id) WHERE estado <> 'ANULADO'`; CHECK de estado y de coherencia (toma, cierre, anulación, motivos 10..500). Textos libres de FLIT (`motivo_*`, `observacion_flit`) `@pii:low`; nunca se borra (`ANULADO` es un estado) |
| `saneamiento_renglones` | HU de saneamiento · `S1_Saneamiento` (ADR-0087) | (a) | `xmin` | `creado_por/en`, `actualizado_por/en`, `evidencia_subida_por/en` (`@pii:low`) | `(tenant_id, saneamiento_id)` → `saneamientos(tenant_id, id)`, `RESTRICT` | ADR-0087 excepción 3: `Remove` físico del renglón en `EN_GESTION` (el rastro queda en `saneamiento_historial`); excepción 4: evidencias huérfanas en el almacén al reemplazar o quitar. `ux_saneamiento_renglones_fuente (tenant_id, saneamiento_id, fuente) WHERE fuente <> 'OTRO'`; `ck_saneamiento_renglones_evidencia` (todo o nada), sha256 hex y `tamano > 0`. `nota`, `descripcion` y `evidencia_nombre` `@pii:low`; `evidencia_referencia` nunca se expone |
| `accesos_reporte` | #14579 · `S2_AccesosReporte` (ADR-0088) | (b) | — | `usuario_id` (`@pii:low`), `fecha` (default `now()`); solo inserción (`AccesoReporte.ValidarSoloInsercion`) | Ninguna (`empresa_consultada` es otra empresa, sin FK) | Como `lecturas_backoffice`: `tenant_id` es la compañía **del lector**, también en el backoffice. Una fila por petición de reporte que entrega datos (pantalla o archivo), escrita antes de responder (fail-closed); no se escribe en 422 ni en 429. `filtros` en `jsonb` con claves de la lista blanca y valores de enum (la placa solo como `placa_filtrada: true`). CHECK de `alcance`, `formato`, `tipo_reporte`, `desde <= hasta`, `filas >= 0`, `empresas >= 0`, alcance ⇔ `empresa_consultada` y `ck_accesos_reporte_filtros` (criterio 7: objeto plano de hasta 1 024 bytes, claves `^[a-z_]{1,32}$`, `placa_filtrada` solo `true` y arrays de códigos `^[A-Z0-9_]{1,32}$`); `ix_accesos_reporte_tenant_fecha (tenant_id, fecha DESC)`. Retención: la de `lecturas_backoffice` (pendiente LT) |
| `saneamiento_historial` | HU de saneamiento · `S1_Saneamiento` (ADR-0087) | (b) | — | `usuario_id` (`@pii:low`), `es_flit`, `ocurrido_en`; solo inserción | `(tenant_id, saneamiento_id)` → `saneamientos(tenant_id, id)`, `RESTRICT` | ADR-0087 excepción 2: `renglon_id` sin FK (el renglón se puede quitar; la fuente se copia). Su `id` es la `referencia_id` de los avisos `SANEAMIENTO_*` de `notificaciones`. CHECK de evento y de eventos de renglón ⇔ `renglon_id`/`fuente`. `motivo` `@pii:low` |
| `preferencias_usuario` | #14812 · `S5_PreferenciasUsuario` (ADR-0096) | (a) | `xmin` | `usuario_id` (dueño, `@pii:low`), `actualizada_en` | Ninguna (`usuario_id` es el `sub` de otra base, sin FK) | Ninguna. `ux_preferencias_usuario (tenant_id, usuario_id, clave)`; `ck_preferencias_usuario_clave` (`EXCEL_COLUMNAS`) y `ck_preferencias_usuario_valor` (objeto ≤ 8 KB; con `EXCEL_COLUMNAS`, `excluidas` es arreglo). Escenario de fuga del `GET /preferencias/excel-columnas` |

### Excepciones por tabla

- **`configuracion_empresa`, A3 (PK `tenant_id`, no `id uuid`).** La relación con la empresa es 1:1 por definición (plan
  §5: «una fila por compañía»). La unicidad la da la propia clave, el filtro global coincide con la PK y la lectura es
  una búsqueda por clave. Un `id` sustituto no lo referencia nadie: `cambios_contrato` apunta a la empresa, no a la fila.
- **`configuracion_empresa`, A2 (singular).** Sigue el plan §5; el singular expresa que hay una fila por empresa.
- **`configuracion_empresa`, autoría por nivel.** Tiene dos dueños con permisos distintos (D-04): el contractual lo edita
  el backoffice FLIT y el operativo el admin de la compañía. La fila nace con los DEFAULT de la base, el primer cambio
  contractual queda en `cambios_contrato` y los operativos conservan solo el último autor y momento (plan §5). Si el LT
  exige historial operativo, la vía es ampliar `cambios_contrato` con una columna `nivel`, no un trigger genérico.
- **`cambios_contrato`, A4 (FK local, no a `identity.tenants`).** `identity.tenants` está en otra base; la FK local
  garantiza lo que sí puede: no se audita un cambio de una configuración que no existe.
- **`cambios_contrato`, A13 (`jsonb`).** Los campos auditados tienen tipos distintos (arreglo de fuentes, entero,
  booleano); `jsonb` guarda cada valor con su tipo. `valor_anterior` es nulo solo cuando no había valor.
- **`organismos` y `departamentos_impuesto`, catálogos globales (HU #13723).** Son datos de FLIT, iguales para todas las
  empresas: la réplica de organismos de tránsito con su departamento (patrón Comparendos HU13459) y la caché del rpc de
  capacidad de impuesto de core-consultas (R-9, R-23). No llevan `tenant_id` ni filtro global, y `EntidadesConTenantTests`
  las excluye por una **lista cerrada** (`CatalogosGlobales`): sumar otro catálogo exige ampliar esta excepción. A3: la
  clave es la natural del catálogo (código del organismo, código DIVIPOLA del departamento), que es la que usa quien busca.
  A5/A20: no tienen `created_*`, `is_active` ni `external_refs`; la réplica se reemplaza desde su origen y
  `departamentos_impuesto.actualizado_en` marca el último refresco. No se editan a mano.
- **`reglas_dictamen`, catálogo global (corte 4, [ADR-0077](ADR-0077-diagnostico-dictamen-por-reglas.md)).** `reglas_dictamen` es el catálogo global de reglas de dictamen de FLIT, igual para todas las empresas. No lleva `tenant_id` ni filtro de empresa. `EntidadesConTenantTests` la excluye ampliando la lista cerrada `CatalogosGlobales`. No se edita a mano, no lleva `deleted_*` ni actor, y la justificación de materializarla está en ADR-0077. El único update previsto es `vigente = false` al publicar otra versión del catálogo. A4, A5 y A20 siguen el patrón de `organismos` y `departamentos_impuesto`: sin FK a `identity.tenants`, sin `created_*`, `updated_*`, `deleted_*` ni `row_version`, y sin `is_active` ni `external_refs` (el estado es `vigente`). La concurrencia es `xmin` con `IsRowVersion()`. A3 de esta tabla: la PK es un uuid v5 estable de `catalogo_version`, `tipo_tramite_codigo` y `codigo` (`ValueGeneratedNever`, sin `DEFAULT uuidv7()`), y la unicidad de negocio es `(catalogo_version, tipo_tramite_codigo, codigo)`. En `organismos` y `departamentos_impuesto` la PK sí es el código natural; esa justificación no se aplica aquí.
- **`consultas`, A11 en `ix_cola` (HU #13723; enmendada por ADR-0075, HU #13727).** El índice parcial de la cola
  `(disponible_desde) WHERE estado IN ('PENDIENTE','EN_CURSO')` no empieza por `tenant_id`, y los demás índices de la
  tabla sí. Su dueño cambió con [ADR-0075](ADR-0075-diagnostico-consultas-por-rabbitmq.md):
  - **Antes (decisión (a) A2 del plan v2, reemplazada).** El procesador de Postgres tomaba celdas de todas las empresas
    en orden de disponibilidad, con lease y `FOR UPDATE SKIP LOCKED`.
  - **Ahora.** El dueño es el **reconciliador** (`ReconciliadorConsultas`, cada 60 s). Busca en todas las empresas las
    celdas huérfanas: PENDIENTE no diferidas o EN_CURSO, con `trabajo_id` y sin resultado pasado el margen, y las
    PENDIENTE no diferidas con `trabajo_id` nulo. Después fija la empresa de cada celda en su scope y solo entonces la
    re-publica o la cierra en ERROR (Tradeoff aceptado, «jobs sin usuario»). No toma ni bloquea filas: la ejecución va
    por el bus.
  - **Los consumidores del bus no leen entre empresas.** Fijan la empresa del sobre (`tenantId`) antes de tocar la celda.
  - **Se borran en la tanda B de ADR-0075:** `ColaConsultas.TomarAsync`, el procesador de Postgres y su lease. Hecho,
    salvo la columna `lease_hasta`: queda sin uso (solo se limpia a `NULL`) hasta una migración de limpieza aparte.
- **`consultas`, unicidad `(vehiculo_id, fuente)`.** Se materializa como `ux_consulta_vehiculo_fuente (tenant_id,
  vehiculo_id, fuente)`: como el vehículo fija la empresa, la unicidad es la misma, y el índice cubre la FK compuesta
  al vehículo (igual que `ux_vehiculo_por_lote`).
- **`evidencias`, A11 en `ix_evidencias_cola (estado, lease_hasta)` (HU #13850).** El índice parcial de la cola del ZIP
  `WHERE tipo = 'ZIP' AND estado IN ('PENDIENTE','GENERANDO')` no empieza por `tenant_id`: el trabajador del ZIP reclama
  filas de todas las empresas con `FOR UPDATE SKIP LOCKED`, y luego fija la empresa de la fila en su propio contexto
  (Tradeoff aceptado, «jobs sin usuario»). Es la segunda lectura entre empresas, junto con la del
  reconciliador de consultas (antes `ColaConsultas`, ver A11 de `consultas`). Los demás índices de la tabla empiezan por `tenant_id`.
- **`dictamenes`, A11 en `ix_redaccion_pendiente (redaccion_disponible_desde)` (corte 6, [ADR-0077](ADR-0077-diagnostico-dictamen-por-reglas.md)).**
  El índice parcial `WHERE estado_redaccion = 'PENDIENTE' AND vigente` no empieza por `tenant_id`: el trabajador de
  redacción reclama filas de todas las empresas con `FOR UPDATE SKIP LOCKED` y después fija la empresa de la fila en su
  contexto (Tradeoff aceptado, «jobs sin usuario»). Es la tercera lectura entre empresas, junto con el reconciliador de
  consultas y `ix_evidencias_cola`. `TomaEntreEmpresasSoloEnColaTests` permite el SQL crudo solo en `ColaConsultas.cs`,
  `ColaEvidencias.cs` y `ColaRedaccion.cs` (y, desde el Punto 4, `ColaDerivacion.cs`). Los demás índices de `dictamenes`
  empiezan por `tenant_id`.
- **`derivacion_operaciones` y `derivaciones`, clase (a) (Punto 4, ajustes del 2026-11-11, [ADR-0084](ADR-0084-diagnostico-crear-tramite-borrador-encolado-con-credito-por-compania.md)).**
  Cabecera e ítems de «Crear trámite» desde el diagnóstico. Llevan `tenant_id`, filtro global, `xmin` y FK compuestas
  `RESTRICT` (al lote, a la operación y al vehículo), sin borrado lógico. Todos sus índices empiezan por `tenant_id`:
  `ux_derivaciones_vehiculo_vivo` (parcial, un solo ítem PENDIENTE/ENVIADO/CREADO por vehículo), `ix_derivaciones_vehiculo` (sin
  filtro: cubre `fk_derivaciones_vehiculo`, que el parcial no cubre), `ix_derivaciones_pendientes`,
  `ix_derivaciones_en_vuelo`, `ix_derivaciones_operacion` e `ix_derivacion_operaciones_lote`. PII: solo
  `derivacion_operaciones.usuario_id` y `derivaciones.reintentado_por` (`@pii:low`, seudónimo uuid del claim `sub`). Los
  GET de progreso (`…/tramites/operaciones` y `…/tramites/operaciones/{opId}`) tienen escenario en `EscenariosDeFuga`,
  con la derivación encendida en esa prueba porque por defecto está apagada.
  Es la **cuarta** lectura entre empresas: `ColaDerivacion.SqlColgados` busca, para el reconciliador, ítems ENVIADO
  pasados del margen en todas las empresas. Devuelve solo id y empresa, y cada ítem se trabaja después con su empresa
  fijada (Tradeoff aceptado, «jobs sin usuario»). `TomaEntreEmpresasSoloEnColaTests` lo autoriza junto con las otras tres.
- **`vehiculos.version_tablero` y ajuste FLIT de `dictamenes` (HU #14563, migraciones `R1_VersionFilaTablero` y
  `R7_AjusteDictamen`, [ADR-0086](ADR-0086-diagnostico-ajuste-flit-dictamen-y-notificaciones.md)).** No abren excepción:
  `ix_vehiculos_tablero (tenant_id, diagnostico_id, version_tablero)` empieza por `tenant_id`, y el ajuste FLIT es una
  versión nueva de `dictamenes` (se apaga la vigente y se inserta N+1), sin edición en sitio ni borrado. Se registran
  aquí porque cambian el contenido de dos tablas de clase (a); el detalle de columnas y CHECK está en la tabla de
  aplicabilidad.
- **`notificaciones`, retención, FK y A11 (HU #14563, migración `R8_Notificaciones`,
  [ADR-0086](ADR-0086-diagnostico-ajuste-flit-dictamen-y-notificaciones.md) «Excepciones a ADR-0072»).** Acotadas a esta
  tabla; otra tabla que quiera lo mismo necesita su propio ADR.
  - **Purga física a los 90 días frente a R-18.** La hace `TrabajadorPurgaNotificaciones` (opciones
    `Diagnostico:Notificaciones:RetencionDias`, por defecto 90, e `IntervaloPurga`, por defecto 24 h). La fila no es
    historia de negocio y solo guarda el seudónimo `usuario_id`. R-18 sigue vigente para el resto del schema.
  - **`fk_notificaciones_diagnosticos` con `ON DELETE CASCADE`** hacia `diagnosticos(tenant_id, id)`: hija de composición
    pura sin valor de auditoría, admitida por (c). Es inerte porque `diagnosticos` no se borra.
  - **`referencia_id` sin FK.** Es polimórfica según `tipo` (evidencia, operación de derivación o transición del
    historial). La integridad la da la escritura en la transacción del hecho.
  - **A11 en `ix_notificaciones_retencion (creada_en)`**, sin `tenant_id` al frente: lo usa solo la purga, que recorre
    todas las empresas. Los índices de lectura (`ix_notificaciones_bandeja`, `ix_notificaciones_no_leidas`,
    `ix_notificaciones_diagnostico` y `ux_notificaciones_idempotencia`) empiezan por `tenant_id`.
  - Es la **quinta** lectura y escritura entre empresas: `TomaEntreEmpresasSoloEnColaTests` autoriza
    `Modulos/Notificaciones/TrabajadorPurgaNotificaciones.cs` junto con las cuatro colas. SQL constante y parametrizado,
    sin filas devueltas.
  - `ck_notificaciones_datos` impide texto libre en `datos` (solo contadores y códigos, máximo 512 bytes);
    `ck_notificaciones_tipo` cierra los cuatro tipos (sin tipo para el ajuste FLIT, D8) y `ck_notificaciones_leida` exige
    `leida_en >= creada_en`.

## Retención de datos personales

**Decisión del usuario del 2026-10-21, sigue en Propuesto.** Los documentos de propietario y locatario
(`vehiculos.propietario_doc_cifrado`, `vehiculos.locatario_doc_cifrado` y, desde HU #14582 · `S3_PropietarioDeclarado`, el
propietario actual declarado `vehiculos.propietario_declarado_doc_cifrado`, comentario `@pii:high`; el respaldo
`vehiculos.locatario_declarado_doc_cifrado` de HU #13730b se retiró en esa migración) y los demás datos del
diagnóstico se **conservan indefinidamente**. Es lo coherente con la Parte 2: sin borrado lógico, historiales de solo
inserción y FK con `RESTRICT`. Y es lo que dice R-18 del plan («No se borra nada»; plan §1, §5, §9.3 y §10): no hay
`retencion_dias`, `retencion_dias_max`, `ck_retencion` ni job de purga.

**Justificación.**

- **Trazabilidad del dictamen.** El veredicto, las reglas disparadas y un override se explican con los datos con los que
  se dictaminó, incluido a quién se consultó.
- **Consultas pagadas.** Cada consulta a un proveedor tiene costo y alimenta la volumetría y la conversión del
  backoffice. Borrar el documento rompería la conciliación de lo consumido.
- **Auditoría.** `historial_estado_diagnostico`, `lecturas_backoffice`, `cambios_contrato` y, en D2, `intentos_consulta`
  son de solo inserción. Un historial que apunta a filas purgadas deja de ser auditoría.
- **Reproducibilidad del PDF.** Un PDF de evidencia (D7) se tiene que poder regenerar igual, también cuando la redacción
  IA lo invalida y lo vuelve a generar (R-2b).

**Controles compensatorios** (plan §9.3).

- **Cifrado en aplicación** con ASP.NET DataProtection. El anillo de llaves vive en `diagnostico.data_protection_keys`
  (HU #13735) y se protege con un certificado que está **fuera de la base**: quien lea la base no lee los documentos.
- **Fuera de logs y eventos.** El documento nunca va en logs, eventos del outbox, DTO de listado ni prompt del LLM (R-2).
  El contenido de las filas de carga no se escribe en logs.
  - **Enmendado por [ADR-0075](ADR-0075-diagnostico-consultas-por-rabbitmq.md)** (Propuesto, Dec. 7, HU #13727; ver
    «Enmienda del control R-2 de ADR-0072» allí). Excepción única: los trabajos de consulta del diagnóstico
    (`consultas.diagnostico[-express].<fuente>`) y sus resultados (`consultas.resultado.diagnostico`) llevan el
    documento **en claro** en `diagnostico.outbox` y `consultas.outbox`, y en el broker. La outbox de esos dos servicios
    purga lo ya publicado a las 24 h (`Platform:Messaging:RetencionPublicados`). Logs, DTO de listado, prompt del LLM y
    cualquier otro evento de la outbox siguen bajo R-2 sin cambios.
- **Enmascarado en las respuestas** («****» y los 4 últimos), también en el detalle de celda (R-13).
- **Acceso por permiso y aislamiento por empresa.** Las lecturas pasan por el permiso de la ruta y por el filtro global
  de la Parte 1.
- **Lecturas del backoffice auditadas** en `lecturas_backoffice`, antes de leer (ADR-0073).

**Consecuencias y riesgos frente a la Ley 1581.**

- Choca con el **principio de finalidad y temporalidad**: el dato se conserva sin un plazo atado a la finalidad (plan
  §11.1, riesgo «Conservación indefinida de documentos cifrados»).
- El **derecho de supresión** del titular no tiene vía hoy. Ningún endpoint ni proceso suprime un documento, y las FK con
  `RESTRICT` y los historiales impiden borrar la fila del vehículo.
- **Requiere el aval del Líder Técnico y la revisión de Legal** antes de liberar a clientes. R-18 figura como «PO + Legal,
  pendiente de ratificar».
- **Si Legal exige supresión** (fuera del alcance de D0–D2, entraría como decisión nueva que modifique R-18): la vía
  compatible con esta regla es el **borrado criptográfico**. Cada documento se cifra con una llave propia, por titular o
  por empresa, y suprimir es destruir esa llave. La fila, los historiales y las FK quedan intactos y el documento queda
  ilegible. Hace falta un modelo de llaves por titular o empresa (hoy el anillo es único del servicio), un registro de
  solicitudes de supresión con su propia auditoría, y definir qué muestran el detalle y el PDF de un documento suprimido.
  La otra vía, un plazo fijo con job de purga, choca con los historiales de solo inserción y con las FK `RESTRICT`.

**Estado en el código (2026-10-21).** Las columnas y la tabla `data_protection_keys` existen (`D1_Vehiculos`,
`DataProtectionKeyConfig.cs`). Desde la HU #13751 (commit 7180d4dfa) Data Protection está conectado
(`Plataforma/ProteccionDocumentos.cs`): `PersistKeysToDbContext<DiagnosticoDb>()` guarda el anillo en la base y
`ProtectKeysWithCertificate` lo protege con un certificado `.pfx` montado como secreto, fuera de la base
(`Diagnostico:DataProtection:CertificadoRuta` y `CertificadoClave`). Es fail-closed: sin certificado válido el servicio no
arranca. El documento del locatario ya se cifra con un `IDataProtector`.

## Alternativas consideradas

### Para el aislamiento

- **B1, filtro manual (como Comparendos).** Es simple, pero basta un olvido para que haya una fuga. Se descarta.
- **B3, RLS con `FORCE ROW LEVEL SECURITY` y un rol de app que no sea dueño.** Defiende incluso ante SQL crudo. Pero exige
  otro usuario de base y `SET app.tenant` en cada conexión, choca con el pool y complica las migraciones. Queda como
  endurecimiento futuro de la plataforma.

### Para la forma de las tablas

- **C1, aplicar el checklist tal cual:** `id` sustituto en todas, `created_*`/`updated_*`/`deleted_*`/`row_version` con su
  trigger. Cumple la letra de A3, A5, A6 y A16, pero añade claves que nadie usa, un `updated_*` que mezcla hechos con
  dueños distintos, un borrado lógico sin flujo que lo dispare (R-18) y columnas de edición en tablas que no se editan.
  Se descarta.
- **C2, `ON UPDATE` explícito con SQL crudo en cada migración** (`ALTER TABLE … DROP CONSTRAINT` y volver a crearla con
  `ON UPDATE RESTRICT`). Cumple A8 a la letra, pero el modelo de EF y el `ModelSnapshot` dejan de describir la base: un
  cambio futuro de la FK generaría una migración que la vuelve a crear sin la cláusula. El beneficio es nulo porque las
  claves no cambian. Se descarta; si la plataforma lo exige, la vía es un `IMigrationsSqlGenerator` propio que emita la
  cláusula en todas las FK del servicio, no un parche por migración.
- **C3, excepciones tabla por tabla** (lo que hacía este ADR hasta #13736). Es explícito, pero cada tabla de D1/D2 repite
  la misma justificación y obliga a reabrir el ADR en cada migración. Se descarta en favor de C4.
- **C4, la opción elegida:** regla general por clase de tabla (a)/(b), FK según (c) y criterios (d), con excepciones
  solo para lo que se salga. Mantiene el modelo de EF como fuente de verdad del esquema y deja la integridad en CHECKs y
  FK con `RESTRICT`.

## Tradeoff aceptado

- El filtro **no cubre SQL crudo**. Por eso `FromSql`/`ExecuteSql` sobre tablas de negocio tienen que filtrar por `tenant_id`
  de forma explícita, y el code review lo revisa. Las FK compuestas de (c) cierran el hueco en la integridad entre tablas.
- Los **jobs sin usuario** (cola de D2, consumidores del bus) no tienen token. Deben fijar la empresa de forma explícita
  con su propio `IPlatformTenantAccessor` en el scope; si no lo hacen, no ven ni escriben nada.
- **Sin RLS (A10) y sin FK a `identity.tenants` (A4):** la empresa vive en otro servicio y en otra base. El aislamiento lo
  dan el filtro, la validación al guardar, las FK compuestas y la prueba de fuga.
- El `db-schema-validator` seguirá marcando A5, A6, A8 y A16 en este schema; una tabla que cumpla (d) se valida contra
  esta regla y no requiere excepción nueva.

## Pendientes (no decididos)

### Pendiente: «solo inserción» no está garantizado por la base

Las tablas de la clase (b) son de solo inserción por convención del código; nada en la base impide un `UPDATE` o un
`DELETE`, y la aplicación es dueña de las tablas (sin RLS). Esta parte **no se justifica**: para una tabla de auditoría la
garantía tiene que estar en la base. El cambio propuesto, con precedente en el repo (trigger de inmutabilidad de
`procedure_instance_field_values`), es un trigger `BEFORE UPDATE OR DELETE` que lance excepción en cada tabla de la clase
(b) (`tr_<tabla>_solo_insercion`: hoy `lecturas_backoffice`, `cambios_contrato` e `historial_estado_diagnostico`; en D2
`intentos_consulta`), creado por `migrationBuilder.Sql` en una migración nueva del `database-agent`, con prueba de
integración que intente ambos comandos. **Propuesta pendiente de decisión del usuario.** Si se acepta, pasa a ser el
criterio 4 bis de (d).

### Pendiente: vía de escritura del backoffice

El backoffice FLIT tiene permisos que escriben datos de otra empresa (`ConfiguracionContratoEditar`, `ConsultasLlenar`,
`DictamenOverride`), pero `ValidarEscritura` rechaza toda fila de otra empresa y el punto 3 solo abre la lectura. Falta
decidir la vía: por ejemplo, un ámbito explícito de escritura en `/backoffice/*` que fije la empresa de `?empresa=` y deje
rastro en la auditoría de la clase (b) correspondiente, frente a delegarla a un rpc de la propia empresa. No se decide
aquí; hasta entonces, ningún endpoint de backoffice escribe entre empresas.

## Consecuencias

- Una consulta nueva queda filtrada sin que nadie tenga que acordarse.
- Cada GET nuevo de D1/D2 tiene que registrar una línea en `EscenariosDeFuga.Todos`; si no, la suite falla.
- Cada migración nueva del schema se revisa contra los criterios (d) y se añade una fila a la tabla de aplicabilidad;
  solo lo que no cumpla abre una excepción por tabla.
- `database-agent`: al materializar `vehiculos`, `consultas`, `intentos_consulta`, `dictamenes` y `derivaciones`, expone
  `uq_<tabla>_tenant_id` en los padres y crea las FK compuestas.
- Comparendos podría migrar a este patrón, pero esa deuda queda fuera de este ADR.

## ADRs relacionados

- ADR-0069: lectura entre compañías, acotada y auditada.
- ADR-0070: gRPC entre servicios y REST hacia afuera.
- ADR-0075: consultas del diagnóstico por RabbitMQ. Enmienda la excepción A11 de `consultas` (el dueño de `ix_cola` pasa
  a ser el reconciliador) y el control R-2 de la retención (documento en claro en la outbox de diagnóstico y de
  consultas hasta 24 h tras publicarse; ver «Retención de datos personales»).
- ADR-0077: catálogo global `diagnostico.reglas_dictamen` (excepción de esta sección) y `diagnostico.dictamenes` como
  clase (a). El veredicto lo calcula el evaluador; el corte 4 solo materializa las tablas.
- [ADR-0086](ADR-0086-diagnostico-ajuste-flit-dictamen-y-notificaciones.md) (Propuesto): ajuste FLIT del dictamen como
  versión nueva, versión de fila en `vehiculos` y bandeja de notificaciones. Enmienda este ADR con las filas de R1, R7 y
  R8 en la tabla de aplicabilidad y las excepciones de `notificaciones` (purga a 90 días, `ON DELETE CASCADE`,
  `referencia_id` sin FK, A11 en `ix_notificaciones_retencion` y quinta lectura entre empresas).
