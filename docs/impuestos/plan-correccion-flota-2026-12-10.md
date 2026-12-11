# Plan de corrección: ajustes de flota en Impuestos (cambios.pdf, puntos 1–4 y 7–11)

> Generado: 2026-12-10 · base auditada: `b9d1115c9` (rama `feature/AB-14933-ajustes-flota`, PR #1175 a `develop` y #1176 a `staging`, este último en borrador por D16)
> Revisado: 2026-12-10 con las 19 decisiones cerradas de `docs/impuestos/decisiones-flota.md` (incluye D9.1, D10.1, la precisión de D15 y la derivada D6) y con el contrato del scraper `docs/impuestos/reporte-gerencial/contrato-webhook-liquidaciones.md`. **Las decisiones mandan sobre este plan.**
> Entradas: `docs/impuestos/cambios.pdf`, `docs/impuestos/auditoria-cambios-2026-12-10.md`, `docs/impuestos/ajustes-flota-liquidacion.md`, `docs/impuestos/reporte-gerencial/analisis_impuestos_flota.md`, `dashboard_impuestos_flota.html` y `contrato-webhook-liquidaciones.md`, más el código del scraper en `D:/Cursor/FLIT/scraping-plan-specs-v1` (commit `ecad0c1`).
> Rutas abreviadas: **IMP** = `services/core-impuestos/src/Flit.Impuestos.Api` · **DOM** = `services/core-impuestos/src/Flit.Impuestos.Domain` · **FE** = `frontend-impuestos` · **DXFE** = `frontend-diagnostico` · **DX** = `services/core-diagnostico` · **SCR** = `D:/Cursor/FLIT/scraping-plan-specs-v1` · **CONTRATO** = `docs/impuestos/reporte-gerencial/contrato-webhook-liquidaciones.md`.
> Proyecto: `2.0`. Sistemas externos: ninguno. Este plan no creó work items ni tocó GitHub. Los work items de la sección H **no se publicaron**: se registran en FLIT - EVOLUTION como hijos del Feature #14933 (D19).

---

## A. Resumen ejecutivo

**Qué se corrige.** Los 28 requisitos de la auditoría que no cumplen (22) o no se implementaron (6), menos lo que las decisiones sacan del plan: la precedencia del contacto frente al RUNT en 4a pasa a «cumple por decisión» (D7=b) y el desglose 10 % / 20 % de 10c queda fuera por D3=c y D6=b (se entrega el descuento que informa el portal, rotulado). Se suman 9 salvedades de requisitos que sí cumplen (2a, 7a, 8a–8c, 10b, 11d), 12 defectos técnicos, las señales del detalle de la placa (D9 y D9.1), la verificación del pago el mismo día (D10 y D10.1) y las reglas de lectura del contrato del scraper (CONTRATO §6 y §9.2).

**Cómo.** 8 fases (F0, F1a, F1b, F1c, F2, F3, F4 y F5) en 7 oleadas de carriles. Primero va lo que bloquea la validación manual: la carga asíncrona desde la UI, el tope de filas, el detalle de la placa con sus ejecuciones, las pestañas y los errores por capa con el RUNT visible.

**Esfuerzo.** **69 HU + 2 tareas de ADR = 71 work items, 258 SP** en Fibonacci, ninguno de más de 8. Es el único conteo del documento: la tabla H.2 tiene exactamente 71 filas y sus sumas por fase dan estas cifras.

| Fase | Contenido | HU | Tareas | SP |
|---|---|---|---|---|
| F0 | Saneamiento técnico de la rama | 3 | 0 | 8 |
| F1a | Carga masiva asíncrona (punto 1) | 5 | 0 | 15 |
| F1b | Ejecuciones, detalle de la placa con señales y regla del mismo día (puntos 2 y 7, D9, D9.1, D10, D10.1) | 14 | 0 | 46 |
| F1c | Pestañas, errores por capa, contrato del scraper y RUNT completo (punto 3) | 8 | 1 | 29 |
| F2 | Contactos por departamento en Impuestos y Diagnóstico (punto 4, D7=b, D8=a) | 8 | 1 | 33 |
| F3 | Libro mayor tributario, pagos y reportes de flota (puntos 9 y 10) | 12 | 0 | 53 |
| F4 | Reportes gerenciales, MVP (punto 11) | 11 | 0 | 42 |
| F5 | Proyección 2027 y alertas accionables (11e fase 2 y mejoras de 8) | 8 | 0 | 32 |
| **Total** | | **69** | **2** | **258** |

El MVP que cierra lo pedido en el PDF es F0–F4: **61 HU + 2 tareas, 226 SP**. F5 es mejora y puede ir después de la validación del PO.

**Veredicto sobre la propuesta gerencial (detalle en D).** Sirve como base y se implementa casi completa, con tres matices:

1. **El «valor pagado real» no existe como dato.** Sale de tres maneras, cada una rotulada (D1): **inferido** (paso de deuda a paz y salvo entre ejecuciones), **informado por el portal** (`lastPayment`, que solo llenan 3 de los 14 adaptadores) o **registrado a mano** (captura o importación).
2. **No hay calendario de descuentos (D3=c).** El scraper no entrega porcentaje, tramos ni fecha de fin del descuento (CONTRATO §9.3). El ahorro es el `discounts` del día que informa el portal, rotulado «descuento informado por el portal» (D6=b). La alerta pasa a ser «recibo por vencer» sobre `dueDate` (fecha límite del recibo). Bogotá no trae `discounts` y Meta, Nariño, Quindío y Norte de Santander no traen `dueDate`: ahí no hay dato ni alerta.
3. **Maquinaria amarilla y servicio público no encajan tal como los plantea la propuesta.** No hay fuente para maquinaria, y FLIT ya decidió que servicio público es `NO_APLICA`.

---

## B. Por qué falló la implementación anterior y reglas para que no se repita

### B.1 Causas raíz (con evidencia)

| # | Causa | Evidencia |
|---|---|---|
| 1 | **Se contó como hecho un backend sin consumidor en la UI.** No se exigió que cada requisito se viera en pantalla. | `POST /liquidaciones/masiva/trabajos` y `GET /masiva/trabajos/{id}` existen (`IMP/Modulos/Carga/CargaEndpoints.cs:45-47`), pero el FE sigue llamando a la ruta síncrona (`FE/lib/liquidaciones/api.ts:76-78`). Lo mismo pasa con `GET …/items/{itemId}/runt` (`IMP/Modulos/Liquidaciones/FlotaEndpoints.cs:24`), que nadie llama. |
| 2 | **Se hicieron pantallas paralelas en vez de modificar las señaladas.** El PDF marca con letras A, B y C las pestañas de `GridLiquidaciones`. | `FE/components/liquidaciones/GridLiquidaciones.tsx:59` no cambió. Se crearon `/liquidaciones/placas`, `/gerencial` y `/alertas`. |
| 3 | **Se cambió el alcance sin decisión del usuario.** El punto 4 pide configurar por departamento. El plan de la rama decidió que «el departamento no se elige». | `docs/impuestos/ajustes-flota-liquidacion.md` §Decisiones; `FE/components/configuracion/PestanaContacto.tsx:12`. |
| 4 | **Se decidió no calcular el ahorro (10c)** sin registrar la decisión del usuario. Ahora está registrada: D3=c y D6=b. | `ajustes-flota-liquidacion.md:24` (en la rama). |
| 5 | **No se leyó la propuesta del punto 11.** | Auditoría 11e: la carpeta estaba vacía en ese momento. |
| 6 | **Faltaron pruebas de lo nuevo.** No hay tests de `FlotaEndpoints` ni de la carga asíncrona, y «la corrida contra base no se ejecutó». | Plan de la rama, §Pruebas. Árbol de tests en `b9d1115c9` sin `Flota*Tests`. |
| 7 | **El modelo de datos contradice el requisito.** Relanzar borra las vigencias y el resultado cifrado del ítem. | `IMP/Modulos/Liquidaciones/RelanzarItem.cs:105-107`; `IMP/Modulos/Resultados/AplicadorResultado.cs:203-204` borra y reinserta `liquidacion_periodos`. |
| 8 | **Los requisitos no se atomizaron en HU con AC.** Hubo 1 HU BE y 1 HU FE para 42 requisitos. | Plan de la rama: HU #14934 y #14935 en FLIT - EVOLUTION. |

### B.2 Reglas obligatorias para esta corrección

1. **Matriz de trazabilidad.** Cada requisito (id de la auditoría) va a su HU, a sus AC en Gherkin (Anexo I) y a sus pruebas. La evidencia es una captura o un E2E de la UI. La matriz vive en `docs/impuestos/matriz-cambios-flota.md` y se actualiza en cada PR. La tabla C.1 es su semilla.
2. **DoD de requisito: se verifica en la UI.** Un AC sin «Entonces veo…» en una pantalla no es aceptable, salvo los AC puramente técnicos (migración, idempotencia, reglas de dominio), que llevan la marca **(técnico)**.
3. **Ningún endpoint sin consumidor.** Si un endpoint nuevo no tiene su pantalla en la misma oleada, no se mergea; la otra opción es declararlo interno en el OpenAPI.
4. **Se modifican las pantallas que señala el PDF.** Se prohíbe crear una ruta nueva para algo que el PDF ubica en una pantalla existente. Las rutas nuevas de este plan están decididas: el detalle de la placa (D9) y las redirecciones de D4 y D13.
5. **No se cambia el alcance sin decisión registrada.** Toda desviación del PDF va a `docs/impuestos/decisiones-flota.md` con fecha y la respuesta literal del usuario. Mientras no esté, la HU no pasa a Active (regla 20 de CLAUDE.md).
6. **Demo del PO al cierre de cada oleada con entrega visible.** La auditoría se vuelve a correr sobre los requisitos de la oleada y su veredicto entra en el PR.
7. **Pruebas.** Siguen `.claude/rules/pruebas-locales.md`: `scripts/dev/t.sh`, lista cerrada y BD 5433. Para cada pantalla tocada hay un E2E en `FE/e2e/` (o `DXFE/e2e/`).
8. **OpenAPI en el mismo PR** que el endpoint. Se sube `contracts/openapi/impuestos.v1.yaml` de 1.3.0 a 1.4.0 en F0 y luego por minor en cada oleada que agregue rutas.
9. **Lectura del contrato del scraper (CONTRATO §9.2), en toda HU que lea resultados:**
   - **`null` no es cero.** Un concepto en `null` es «sin dato del portal»: no se suma como 0 en totales, promedios ni proyecciones; se cuenta aparte («N vigencias sin dato»).
   - **`otherCharges` ya está en `totalToPay`.** Se muestra como desglose; nunca se suma otra vez.
   - **Manda el mayor `attempt`.** Un aviso de la misma consulta con `attempt` menor que el ya aplicado se descarta.
   - **`failed` no cambia las obligaciones.** Solo `succeeded` y `partial` actualizan deuda y vigencias.
   - **`sin_obligacion` no es paz y salvo.** Es «no aplica en este departamento» y cierra como `SIN_OBLIGACION`, nunca como `PAGADA`.
   - **`period_not_liquidable`** es deuda que existe sin cuantificar: se reporta aparte y no se asume cero.

---

## C. Corrección por requisito

Formato de cada bloque: **Problema** (con evidencia) · **Solución** · **Pruebas** · **HU**. Los AC en Gherkin de cada HU están completos en el **Anexo I**; aquí solo se referencian. Los SP están en la HU (tabla H.2); un requisito que comparte HU con otro la referencia y no suma de nuevo.

### C.1 Matriz semilla requisito → HU

| Req. | Veredicto de la auditoría | Qué hace este plan | HU |
|---|---|---|---|
| 1a | No cumple | Corrige | A1 |
| 1b | No cumple | Corrige | A4, A5 |
| 1c | No cumple | Corrige | A2, A3 |
| 1d, 1e | Cumple | Sin cambio | — |
| 2a | Cumple con salvedad | Corrige la salvedad | S1 |
| 2b | No cumple | Corrige | B1, B2, B3, B6 |
| 2c | No cumple | Corrige en Impuestos y en Diagnóstico (D10, D10.1) | B4, B8, B9, B10 |
| 2d | No cumple | Corrige (D12) | B5, B7 |
| 2e | No cumple | Corrige | B3 |
| 2f | No cumple | Corrige en el detalle de la placa (D9) | B6 |
| 2g | Cumple | Sin cambio; se prueba aislamiento en cada HU nueva | — |
| D9 / D9.1 | Pedido nuevo del usuario | Señales del detalle de la placa | B11, B12, B13, B14 |
| 3a, 3c | No cumple | Corrige (D4) | C1, C2 |
| 3b | Cumple | Sin cambio | — |
| 3d | No cumple | Corrige | C3, C4 |
| 3e | No cumple | Corrige (D14) | C7, C8, T1 |
| 3f | No cumple | Corrige con CONTRATO §6 | C5, C6 |
| 4a | No cumple | **Por departamento:** corrige. **Precedencia contacto frente al RUNT:** cumple por decisión D7=b (el contacto solo completa lo que el RUNT no trae) y sale del plan | D1, D3 |
| 4b | No implementado | Corrige (D8=a) | D4, D5, T2 |
| 4c | No implementado | Corrige | D2, D6 |
| 4d | No implementado | Corrige; Diagnóstico también configura (D8=a) | D6, D7, D8 |
| 7a | Cumple con salvedad | Corrige la salvedad (D12) | B5 |
| 7b | Cumple | Sin cambio | — |
| 8a–8c | Cumple con salvedad | Corrige la salvedad | G4, G6, G8 |
| 9a–9f | No cumple / no implementado | Corrige en `/reportes` | E10–E14 |
| 10a | Cumple | Pasa al libro mayor | E1–E3 |
| 10b | Cumple con salvedad | Reporte paginado | E12 |
| 10c | No cumple | **Cumple por decisión D3=c y D6=b:** se entrega el descuento informado por el portal, rotulado; sin porcentaje ni tramo | E5, F4, F8 |
| 10d | No cumple | Corrige | E1, E2, E3 |
| 11a | Cumple | Se reubica en `/reportes` (D13) | F2 |
| 11b | No cumple | Corrige | F1, F2 |
| 11c | No implementado | Corrige (D11) | F1 |
| 11d | Cumple con salvedad | Correcto según D11 | — |
| 11e | No implementado | Corrige (D, F3–F11 y G1–G8) | F3–F11, G1–G8 |

### C.0 Modelo transversal: la ejecución como registro completo (base de 2b, 2e, 2f, D9.1, 9f, 10d y 11)

**Decisión de diseño.** Se reutiliza `impuestos.liquidacion_item_intentos`. Hoy guarda una foto mínima solo al cerrar el intento (`IMP/Persistence/Configuraciones/LiquidacionItemIntentoConfig.cs:19-67`: estado, error, total y `relanzado_por`). Pasa a ser **la ejecución**: una fila por intento, creada **al abrirlo**, que nunca se borra ni se sobrescribe después de cerrarse.

Se descartó crear un ítem nuevo por reproceso (el `relanzado_desde` de antes de R3). Rompía los contadores del lote y la correlación por `consulta_api_id`, y contradice la decisión R3 del 2026-11-26.

Migración `M2_EjecucionesCompletas` (core-impuestos):

```sql
ALTER TABLE impuestos.liquidacion_item_intentos
  ADD COLUMN disparo varchar(16) NOT NULL DEFAULT 'CARGA',           -- CARGA | EXPRESS | REPROCESO | LIQUIDAR_AHORA
  ADD COLUMN iniciado_en timestamptz NOT NULL DEFAULT now(),
  ADD COLUMN terminado_en timestamptz NULL,
  ADD COLUMN abierto boolean NOT NULL DEFAULT false,                 -- true solo para el intento en curso
  ADD COLUMN capa_fallo varchar(16) NULL,
  ADD COLUMN resultado_status varchar(16) NULL,                      -- con_deuda | paz_y_salvo | sin_obligacion | error
  ADD COLUMN status_motivo varchar(32) NULL,                         -- statusReason.code con sin_obligacion
  ADD COLUMN parcial boolean NOT NULL DEFAULT false,
  ADD COLUMN warnings jsonb NOT NULL DEFAULT '[]',                   -- [{code, field, period}] de result.warnings (sin message)
  ADD COLUMN consulta_api_id varchar(64) NULL,
  ADD COLUMN attempt_api int NULL,                                   -- consulta.attempt aplicado (manda el mayor)
  ADD COLUMN consulta_runt_id uuid NULL REFERENCES impuestos.consultas_runt(id) ON DELETE SET NULL,
  ADD COLUMN resultado_cifrado bytea NULL,                           -- @pii:high, igual que liquidacion_items
  ADD COLUMN propietario_cifrado bytea NULL,                         -- @pii:high: tipo y número de documento del propietario usado
  ADD COLUMN origen_direccion varchar(16) NULL, ADD COLUMN origen_correo varchar(16) NULL, ADD COLUMN origen_telefono varchar(16) NULL,
  ADD COLUMN contacto_id uuid NULL,                                  -- FK en M5
  ADD COLUMN ultimo_pago_vigencia int NULL, ADD COLUMN ultimo_pago_fecha date NULL, ADD COLUMN ultimo_pago_monto numeric(18,2) NULL,
  ADD COLUMN paz_y_salvo_archivo_id varchar(64) NULL,                -- clearance.fileId (clearance.number hoy siempre es null, CONTRATO §4.4)
  ADD COLUMN consultado_en timestamptz NULL,                         -- result.consultedAt
  ADD COLUMN iniciado_por varchar(200) NULL;                         -- ComentariosPii.NombreUsuarioInterno
CREATE UNIQUE INDEX ux_intentos_item_abierto ON impuestos.liquidacion_item_intentos(item_id) WHERE abierto;
CREATE INDEX ix_intentos_tenant_iniciado ON impuestos.liquidacion_item_intentos(tenant_id, iniciado_en DESC);
ALTER TABLE impuestos.liquidacion_periodos ADD COLUMN intento_numero int NOT NULL DEFAULT 1;
ALTER TABLE impuestos.recibos ADD COLUMN intento_numero int NOT NULL DEFAULT 1;
ALTER TABLE impuestos.liquidacion_items ADD COLUMN creado_en timestamptz NULL;
-- Backfill: creado_en = liquidaciones.creada_en; intento abierto = foto del ítem actual (numero = numero_intento, abierto = true,
-- copiando resultado, periodos.intento_numero = numero_intento); disparo = EXPRESS si liquidaciones.tipo = 'INDIVIDUAL'.
```

Reglas:

- `AplicadorResultado` escribe el resultado en el ítem, como hoy, y en el intento abierto. Aplica las reglas de B.2.9: descarta un aviso con `attempt` menor que `attempt_api`; con `failed` no toca las vigencias del intento.
- Al reemplazar vigencias, solo borra las de `intento_numero = item.numero_intento` (cambio en `AplicadorResultado.cs:203`).
- `RelanzamientoItem` cierra el intento abierto (`abierto=false`, `terminado_en`) y **ya no borra** `liquidacion_periodos` (se elimina la línea 107). Abre el intento `n+1`.
- Los recibos guardan su intento.
- `warnings` guarda el código, el campo y la vigencia de cada aviso, sin el `message` del portal. De ahí salen las señales de D9.1 (`period_not_liquidable` y `receipt_other_holder`).
- `propietario_cifrado` guarda el documento del propietario con que se liquidó. Solo se descifra en el servidor para comparar dos ejecuciones (señal «cambio de propietario», B11); nunca viaja a la UI.

Los datos del intento abierto que hoy salen del ítem siguen ahí. El ítem es la «ranura del lote»; el intento es el «registro de la ejecución».

### Punto 1: lotes grandes

#### 1a. Soportar más de 5 000 placas (p. ej. 35 000)

- **Problema.** `IMP/Modulos/Carga/AnalizadorCarga.cs:69` fija `MaximoFilasLeidas = 40_000`, mientras `MaximoPlacas = 100_001` (línea 61). Los topes son incoherentes y un archivo real de 35 000 placas con filas vacías o repetidas puede rechazarse con 415.
- **Solución.**
  - `MaximoPlacas = 100_000` (tope técnico antibomba, documentado) y `MaximoFilasLeidas = 150_000`, derivado con la misma regla de 1,5 filas de ruido por placa.
  - Se mide la memoria de `LectorXlsx` con 100 000 filas. Si pasa de 300 MB, el lector pasa a lectura por `OpenXmlReader` (SAX). *No verifiqué si `LectorXlsx` ya lee en streaming.*
  - El 415 por filas muestra el literal «El archivo pasa de 150.000 filas. Pártelo en varios archivos.».
  - El tope de negocio sigue siendo el de la compañía (vacío = sin límite), como ya funciona (`CrearLiquidacionMasiva.cs:57`).
- **Pruebas.** `AnalizadorCargaTests`: 35 000 + ruido, 100 000 exactas y 150 001 filas (el archivo se genera en memoria). `LectorXlsxTests` mide la memoria pico.
- **HU A1.**

#### 1b. Procesar el archivo de forma asíncrona (desde la UI)

- **Problema.** `FE/lib/liquidaciones/api.ts:76-78` llama a `POST /liquidaciones/masiva`, que es síncrono. El backend asíncrono y su estado (`CargaEndpoints.cs:45,47`) no se usan.
- **Solución.**
  - **BE (A4).** `GET /liquidaciones/masiva/trabajos/{id}` devuelve `{estado, procesadas, total, liquidacionId, mensajeAmigable}`. `mensajeAmigable` sale de un mapa de códigos, no de `ex.GetType().Name` (`ProcesadorCargaMasiva.cs:104`).
  - **BE (A4).** `POST /masiva` queda solo para clientes de API, marcado `deprecated` en el OpenAPI.
  - **FE (A5).** `CargaMasiva.tsx`: tras confirmar el análisis llama a `POST /masiva/trabajos` (202) y navega al detalle del lote. El detalle muestra «Cargando placas: 12.000 de 35.000» con sondeo cada 2 s (con backoff hasta 10 s) mientras el trabajo esté en `PENDIENTE` o `PROCESANDO`. Si queda en `ERROR`, muestra el mensaje y el botón «Reintentar carga».
- **Pruebas.** Vitest de `CargaMasiva.test.tsx` y `DetalleLote.test.tsx`; integración `CargaAsincronaTests` (202 → `LISTA` con `procesadas = total`); E2E `FE/e2e/flota-carga-masiva.spec.ts` con 2 000 placas contra el stub del scraper.
- **HU A4 + A5.** A5 depende de A4; el contrato se fija primero, así A2 no bloquea el inicio de A5.

#### 1c. Guardar las placas por tandas

- **Problema.** Lee en bloques de 1 000, pero hace **un solo `SaveChanges`** (`ProcesadorCargaMasiva.cs:86-98`), sin avance parcial ni reanudación. Si el proceso muere, el trabajo queda en `PROCESANDO` para siempre: `ColaCargaMasiva.ReclamarAsync` (líneas 20-31) solo toma los `PENDIENTE`.
- **Solución (A2).**
  - Una transacción por tanda de 1 000 placas: `placas_compania` con `ON CONFLICT DO NOTHING` (ver 2a), ítems e `UPDATE cargas_masivas SET procesadas, ultima_fila`. Al terminar cada tanda se llama a `DespachadorCredito.LiberarAsync`, así la liquidación empieza mientras se carga el resto.
  - Columnas nuevas en `cargas_masivas` (migración `M1_CargaMasivaTandas`): `ultima_fila int`, `reclamada_en timestamptz` e `intentos int`.
  - La cola también reclama los `PROCESANDO` con `reclamada_en < now() - 5 min` y retoma desde `ultima_fila`.
  - `ReglaMismoDia` se evalúa por tanda. Los contadores del lote se recalculan al final con `ContadoresLote.Recalcular`.
- **Pruebas.** `ProcesadorCargaMasivaTests` contra la BD 5433: tandas (N `SaveChanges` medidos por interceptor), reanudación tras `PROCESANDO` vencido e idempotencia con el índice único nuevo `ux_items_liquidacion_fila (liquidacion_id, fila)`.
- **HU A2** (depende de A3).

#### Defecto: el archivo de 20 MB en una columna

- **Solución (A3).** El archivo va al almacén de archivos que ya existe (`IMP/Infraestructura/Archivos/AlmacenArchivos.cs`): `cargas_masivas.referencia_archivo`, y `contenido` admite null (en M1). Se borra del almacén al quedar `LISTA`, y a los 7 días si queda en `ERROR`. Los trabajos `PENDIENTE` con contenido en la columna se migran en el primer arranque.
- **HU A3.**

### Punto 2: historial por placa y detalle de la placa

#### 2b. Historial con toda la información de cada liquidación y sin sobrescribir

- **Problema.** `FlotaEndpoints.cs:81-101` devuelve un resumen con tope de 100. Relanzar sobrescribe el ítem (`RelanzarItem.cs:102-107`) y el intento cerrado solo guarda estado, error y total.
- **Solución.**
  - Modelo de C.0 (B1) y cambios en Aplicador y Relanzar (B2), con las reglas de B.2.9.
  - Nuevo `GET /liquidaciones/placas/{placa}/ejecuciones?page&pageSize` (B3), paginado de a 20. Cada ejecución trae:
    - disparo y lote (id, tipo, nombre del archivo);
    - número de intento, `iniciado_en` y `terminado_en`, estado y resultado (`con_deuda`, `paz_y_salvo`, `sin_obligacion` con motivo, `error`);
    - capa, código, clase y mensaje amigable;
    - departamento y secretaría, total;
    - **vigencias** (periodo, avalúo, impuesto, sanción, intereses, descuentos, otros cargos como desglose, total, fecha límite del recibo, referencia, no liquidable); los conceptos sin dato del portal viajan como `null`;
    - **recibos** (tipo, periodos, estado, enlace de descarga) y el documento de paz y salvo cuando el portal lo entregó;
    - último pago informado por el portal;
    - origen de dirección, correo y teléfono, y nombre del contacto aplicado (F2);
    - `tieneRunt` (enlace al visor 3e);
    - usuario que la disparó;
    - señales de la ejecución (B11).
  - Sin PII en el listado. El documento y el nombre siguen en el detalle del ítem, con su regla actual.
- **Pruebas.** `RelanzarItemTests` (ya no borra vigencias), `AplicadorResultadoTests` (un resultado tardío solo reemplaza las vigencias del intento abierto; `attempt` menor se descarta; `failed` no toca vigencias), `EjecucionesPlacaTests` (orden, paginación y aislamiento por tenant) y el test de migración M2 (backfill).
- **HU B1 → B2 → B3; FE en 2f (B6).**

#### 2c. Si la placa se carga dos veces el mismo día, se liquida una vez

**En Impuestos (B4).**

- **Problema.** `ServicioHistorialPlaca.cs:88-104` solo omite si hubo **EXITOSO** con `ActualizadoEn` de hoy. Dos cargas seguidas antes de que termine la primera liquidan dos veces, y `ActualizadoEn` cambia con cualquier actualización.
- **Solución.** La carga automática omite la placa si hoy (`RangoDelDia`, America/Bogota, ya en la línea 17) existe para la compañía un intento con `iniciado_en` de hoy y estado **exitoso o en vuelo**: `PENDIENTE`, `CONSULTANDO_RUNT`, `REINTENTO_PROGRAMADO`, `ENVIANDO`, `ENVIADO`, `INCIERTO`.
  - Si la de hoy falló (`ERROR`, `DATOS_INCOMPLETOS`), la siguiente carga sí liquida, como hoy.
  - La consulta usa el índice `ix_intentos_tenant_iniciado`.
  - El mensaje de omisión distingue entre «ya liquidada hoy» y «en curso desde hoy».
  - La liquidación manual (B5: «Liquidar ahora» o «Verificar pago») nunca se omite. Así se cumple el requisito de D10 de verificar el mismo día un pago hecho ese día.
- **Pruebas.** `ReglaMismoDiaTests` (estados en vuelo y fallidos, corte de día a las 23:59 y 00:01 de Bogotá) y `ServicioHistorialPlacaTests` contra la BD.

**En Diagnóstico (B8, B9 y B10, por D10 y D10.1).**

- **Problema.** `DX/src/Flit.Diagnostico.Api/Modulos/Consultas/Bus/PublicadorCeldas.cs` (`ImpuestoExitosoHoyAsync`) usa `ToOffset(-5)` fijo y cuenta cualquier celda `COMPLETADO`. *No verifiqué que el worker de `PublicadorCeldas` tenga fijada la empresa en el filtro global de `CeldaConsulta`.*
- **Solución.**
  - **BE (B8).** Día calculado en America/Bogota con el helper de zona. La regla solo omite el reenvío automático si la **última** consulta de impuesto del día para la placa y la compañía quedó en **paz y salvo**, **sin obligación** o **en curso**. Si quedó **con deuda** o en error, el siguiente envío automático vuelve a consultar el portal (D10.1). Test de aislamiento: lo que liquida una compañía no omite la placa de otra.
  - **BE (B9).** Acción manual «Verificar pago» sobre la celda de impuesto del detalle de la consulta: publica una consulta nueva que **ignora la regla**. Cada consulta queda como un intento nuevo de la celda.
  - **FE (B10).** En el detalle de la celda de impuesto (`DXFE/components/tablero/DetalleCelda.tsx` y `vistasDetalle/LiquidacionesImpuesto.tsx`), botón «Verificar pago» y la lista de consultas de impuesto de la placa en acordeones, con marca de resultado y el rótulo «Pasó a paz y salvo» cuando una consulta con deuda es seguida por una en paz y salvo.
  - Costo aceptado por el usuario: más consumo de cupo del scraper en placas con deuda.
- **Pruebas.** `ReglaMismoDiaDiagnosticoTests` (tabla por resultado de la última consulta, corte de día y aislamiento), `VerificarPagoTests` y Vitest de `LiquidacionesImpuesto.test.tsx`.
- **Límite.** Las consultas de Diagnóstico pasan por core-consultas y no generan ejecuciones en core-impuestos: no entran al libro mayor de F3 (ver H.4, contradicción 2).

#### 2d. Liquidación manual de la placa todas las veces que quiera

- **Problema.** «Reprocesar selección» usa Relanzar, que rechaza `EXITOSO` y `OMITIDA` (`RelanzarItem.cs:133-140`, con 409 `NO_RELANZABLE`).
- **Solución (B5, D12).**
  - `POST /liquidaciones/placas/{placa}/liquidar`: crea una liquidación individual con disparo `LIQUIDAR_AHORA`, sin regla del mismo día ni importar el estado anterior. Reutiliza `CrearLiquidacionIndividual`. La ejecución anterior queda intacta.
  - `POST /liquidaciones/reprocesos` acepta `{placas: string[]}`. Por cada placa, si su última ejecución es relanzable, relanza (nuevo intento, disparo `REPROCESO`); si no, crea una ejecución `LIQUIDAR_AHORA`. Devuelve `{aceptadas, rechazadas[{placa, motivo}]}`.
  - Tope de 5 000 placas por petición. Por encima, 400 con literal.
- **FE (B7).** Botón «Liquidar ahora» en cada fila de TODAS y POR PLACA y en la cabecera del detalle de la placa. Si la última ejecución quedó con deuda, el botón del detalle se rotula «Verificar pago» (misma acción, D10.1). «Reprocesar selección» usa el endpoint unificado.
- **Pruebas.** `ReprocesoMasivoTests` (mezcla de estados y tope) y Vitest del botón.
- **HU B5 + B7.**

#### 2e. Orden descendente por fecha de ejecución

- **Problema.** Ordena por `ActualizadoEn` (`FlotaEndpoints.cs:82`).
- **Solución.** `ORDER BY iniciado_en DESC, numero DESC` en B3.
- **HU B3 (ya contada).**

#### 2f. Cada ejecución en un acordeón con marca de éxito o fallo, en el detalle de la placa (D9)

- **Problema.** El acordeón es por placa, con una lista plana de enlaces (`FE/app/(app)/liquidaciones/placas/page.tsx:104-121`). Las ejecuciones en curso salen como «Fallida».
- **Solución (B6).** **Detalle de la placa** en `/liquidaciones/placas/{placa}` (enlace directo; se abre al pulsar la placa en TODAS o POR PLACA). La fila de la grilla no lleva acordeón (D9). Componente nuevo `FE/components/liquidaciones/DetallePlaca.tsx` con:
  - cabecera: placa, departamento, última ejecución, botones de B7 y señales de la placa (B13);
  - una sección `<details>` por ejecución, con cabecera de fecha, chip de disparo (Carga, Express, Reproceso, Liquidar ahora), **marca** (verde «Exitosa», roja «Fallida», azul «En curso», gris «Omitida») y total;
  - el cuerpo muestra los datos de 2b. Chips con `ChipEstado` y los tokens del kit (`ui-kit-spect/FLIT-UI-KIT-SPEC.md`). Paginación con «Ver más».
- **Pruebas.** `DetallePlaca.test.tsx` (marcas, orden y expansión) y E2E `flota-detalle-placa.spec.ts`.
- **HU B6.**

#### 2h. Señales del detalle de la placa (D9, D9.1 y D5)

- **Qué pide el usuario.** En el detalle de la placa se señalizan los hechos relevantes entre ejecuciones: el **cambio de propietario** y **cinco alertas de deuda** marcadas en la vigencia afectada.
- **Solución.**
  - **BE (B11).** Regla de dominio pura `SenalesPlaca` (DOM), evaluada en `GET …/ejecuciones` y en la cabecera del detalle, con `hoy` en America/Bogota:

    | Señal | Regla | Fuente |
    |---|---|---|
    | **Vencida** | La vigencia sigue en la última ejecución exitosa con `dueDate < hoy` y no hay una ejecución posterior en paz y salvo | `liquidacion_periodos.vencimiento` (= `dueDate`, fecha límite del recibo, CONTRATO §4.2) |
    | **Recibo por vencer** | `0 ≤ dueDate − hoy ≤ ventana` de la compañía (D5: 15 días por defecto) | Ídem |
    | **Deuda que cambió** | El `totalToPay` de la vigencia difiere del de la ejecución exitosa anterior que la traía. Solo se compara si ambos valores no son `null` (B.2.9) | `liquidacion_periodos.total` |
    | **Indeterminada** | La vigencia estaba en la ejecución exitosa anterior, ya no está en la actual con deuda de otras vigencias, y `vigencia < año(consultedAt) − 5` (D18, «prescripción probable»). La misma regla la reutiliza el conciliador de F3 (`ReglaPrescripcion`) | Vigencias de dos ejecuciones consecutivas |
    | **Cobro coactivo o embargo** | Warning `period_not_liquidable` en la vigencia → «Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago». Warning `receipt_other_holder` (Valle) → «Cobro coactivo a nombre de un propietario anterior» | `intentos.warnings` (CONTRATO §7). **El contrato no trae un campo de coactivo:** la señal se deriva de esos dos warnings |
    | **Cambio de propietario** (de la ejecución) | El documento del propietario de la ejecución difiere del de la ejecución anterior (comparación en el servidor sobre `propietario_cifrado`), o la ejecución trae `receipt_other_holder` | `intentos.propietario_cifrado`, `intentos.warnings` |

    Donde el portal no trae `dueDate` (Meta, Nariño, Quindío, Norte de Santander), no hay señal de vencida ni de recibo por vencer: la vigencia muestra «El portal no informa fecha límite».
  - **BE (B12).** Ventana de «recibo por vencer» por compañía: columna `ventana_recibo_por_vencer_dias` en `configuracion_empresa` (migración `M3_VentanaReciboPorVencer`, por defecto 15, rango de 1 a 90 días), expuesta en la API de configuración operativa. La usan B11, E12, F4 y G5.
  - **FE (B13).** Chips por vigencia en cada acordeón y un resumen en la cabecera del detalle («2 vigencias vencidas · 1 recibo vence en 6 días · deuda sin cuantificar»). El cambio de propietario se muestra como una franja entre las dos ejecuciones, **sin datos del propietario**.
  - **FE (B14).** Campo «Días de aviso de recibo por vencer» en Configuración › Operativa.
- **Pruebas.** `SenalesPlacaTests` (tabla por señal, `dueDate` nulo, montos nulos, corte de día), `ConfiguracionVentanaTests`, `DetallePlaca.test.tsx` (chips y franja) y `PestanaOperativa.test.tsx`.
- **HU B11, B12, B13 y B14.**

### Punto 3: pestañas, capas de error, RUNT y contrato del scraper

#### 3a. TODAS: una fila por placa (express y lote)

- **Problema.** La pestaña TODAS de `GridLiquidaciones.tsx:59` lista liquidaciones. La vista por placa vive aparte, en `/liquidaciones/placas`, y hace el «último por placa» en memoria (`FlotaEndpoints.cs:46-50`).
- **Solución.**
  - **BE (C1).** `GET /liquidaciones/placas` se reescribe en SQL: `LATERAL` sobre el último intento por `placa_compania_id`, con índice `ix_items_placa_compania` más el de intentos.
    - Filtros: `origen=todas|express`, `estado`, `capa`, `desde`, `hasta` (fecha de la última ejecución), `placa` (prefijo), `departamento`, `page`, `pageSize` (máx. 100) y `orden=fecha|placa`.
    - Cada fila trae: placa, orígenes (express, lote o ambos), fecha de la última ejecución, estado, capa, mensaje amigable, total, número de ejecuciones, departamento, `liquidacionId` e `itemId` de la última y el indicador de señales activas (B11).
  - **FE (C2).** `GridLiquidaciones.tsx`: TODAS y POR PLACA pasan a tabla por placa, con columnas Placa, Origen, Última ejecución, Estado, Capa · Error, Total, Ejecuciones y Acciones (Ver detalle, Liquidar ahora, casilla para reproceso). Una fila por placa con su última ejecución; el historial está en el detalle de la placa (D9). MASIVAS no cambia. Los filtros se mantienen en la URL.
  - `/liquidaciones/placas` redirige a `/liquidaciones?tab=todas` (D4) y se borra `FE/app/(app)/liquidaciones/placas/page.tsx`. La ruta `/liquidaciones/placas/{placa}` (detalle, B6) se conserva.
- **Pruebas.** `ListadoPlacasTests` (SQL, filtros, 1 fila por placa y aislamiento), `GridLiquidaciones.test.tsx` y E2E `flota-pestanas.spec.ts`.
- **HU C1 + C2.**

#### 3c. POR PLACA: solo las placas express

- **Solución.** La misma tabla de 3a con `origen=express`: placas con al menos una ejecución de disparo `EXPRESS` o `LIQUIDAR_AHORA`. Una placa express que luego vino en un lote sigue en POR PLACA (D9: una fila por placa con su última ejecución).
- **HU C1 y C2 (ya contadas).**

#### 3d. Capa (RUNT o Impuestos) y error, en todas las vistas

- **Problema.** La capa se ve en el detalle del ítem (`DetalleItem.tsx:360`), pero no en el grid ni en la tabla de ítems del lote; en `/placas` aparece sin el error; el historial muestra el `errorMensaje` crudo; `AplicadorResultado.cs:191` marca IMPUESTO en cualquier no éxito, y el parcial exitoso queda con `CapaFallo = null` pero cuenta como fallo en el FE.
- **Solución.**
  - **BE (C3).** Regla única en `DOM/Liquidaciones/CapaFallo`: `RUNT` para `DATOS_INCOMPLETOS` de un campo del RUNT, RUNT no encontrado y RUNT transitorio agotado; `IMPUESTO` para errores del scraper y `DEPARTAMENTO_NO_HABILITADO`. El parcial (`consulta.status = partial`) es éxito con aviso, no fallo. Se agregan a los DTO de ítem, lote, placas y ejecuciones: `capa`, `errorCodigo` y `errorClase`.
  - **FE (C4).** Columna «Capa · Error» con un chip RUNT o Impuestos y el texto amigable de `FE/lib/liquidaciones/estados.ts`. El texto técnico (`detail`) nunca se muestra al cliente (CONTRATO §6); el `message` del portal se ve en «Ver detalle técnico».
- **Pruebas.** `CapaFalloTests`, `GridItems.test.tsx` y `estados.test.ts`.
- **HU C3 + C4.**

#### 3e. Guardar la respuesta RUNT completa y poder verla

- **Problema.** El backend la guarda cifrada (`DatosRuntGuardados.Cuerpo`, `IMP/Modulos/Ejecucion/RepositorioConsultasRunt.cs:21-35`) y expone `GET …/runt` (`FlotaEndpoints.cs:129-153`), pero la UI no lo llama. Si el formateo falla, `ClienteRunt.cs:144-154` guarda `null` sin rastro. **ADR-0098 (DA-7=b, línea 49) dice que esos datos «nunca se muestran … mientras una HU no lo defina».**
- **Solución.**
  - **Tarea T1 (`architecture-agent`).** Enmienda de ADR-0098 en estado **Propuesto**: C8 define la visualización (quién, qué y con qué auditoría) y E4 la proyección de atributos no personales del vehículo. Requiere aprobación del Líder Técnico humano.
  - **BE (C7).** Si el formateo falla, se registra el evento `runt_cuerpo_no_formateado` (sin datos) y se guarda el marcador `cuerpo_no_disponible`. Cada lectura de `GET …/runt` deja un registro (quién y cuándo) en `AuditoriaLecturaBackoffice`, o en uno nuevo para usuarios no SA. Permiso: el de ver al propietario, sin permiso nuevo (D14). La respuesta trae el JSON por secciones: información general, datos técnicos, SOAT, RTM, propietarios, gravámenes y limitaciones.
  - **FE (C8).** Botón «Ver respuesta RUNT completa» en `DetalleItem` y en cada acordeón del detalle de la placa. Modal con secciones colapsables, buscador de campo y el aviso Ley 1581 que ya existe en Reportes. **Sin descarga ni exportación** (D14).
- **Pruebas.** `RuntCompletoTests` (permiso, auditoría y null), `VisorRunt.test.tsx` y `SinSecretosEnRespuestasTests`.
- **HU C7 + C8 + tarea T1.** El paso a QA y PDN queda bloqueado por G-12 (riesgo R1).

#### 3f. Validar el contrato de errores del scraper y mostrar el error correcto

- **Problema.** `DOM/Liquidaciones/ClaseError.cs:35-50` no clasifica `department_unsupported` ni `debt_not_liquidable` (caen a `Depende` con texto genérico), y clasifica como `Reintentable` códigos que el contrato manda escalar a operación (`auth_failed`, `parse_error`). El FE no tiene texto para `solver_unavailable`. El resultado `sin_obligacion` (con `statusReason` `excluido` o `cancelado_o_trasladado`) no tiene tratamiento: el libro solo reconoce `paz_y_salvo` (`FlotaEndpoints.cs:225`).
- **Solución (C5).** Tabla alineada con CONTRATO §6. Se agregan dos clases a `ClaseError` (`GESTION_DIRECTA` y `OPERACION`, ambas de 16 caracteres o menos por la columna `error_clase varchar(16)`) y se amplían los CHECK `ck_liquidacion_items_error_clase` y `ck_liquidacion_item_intentos_error_clase` (migración `M4_ClasesErrorContrato`).

  | Código (CONTRATO §6) | ¿Reintenta solo el scraper? | Clase FLIT | Capa | Texto al usuario | Cambio frente a hoy |
  |---|:-:|---|---|---|---|
  | `owner_validation_failed` | No | `CORREGIR_DATOS` | Impuestos | «El documento o el nombre no coinciden con el propietario que registra el portal. Corrige el maestro.» | Sin cambio de clase |
  | `invalid_params` | No | `CORREGIR_DATOS` | Impuestos | «Un dato no sirve para el portal: {message}» | Sin cambio |
  | `vehicle_data_required` | No | `CORREGIR_DATOS` | Impuestos | «El portal pide datos del vehículo que no tenemos. Completa el maestro o gestiona a mano.» | Sin cambio |
  | `portal_rejected` | No | `DEPENDE` (relanzable si es «no inscrita») | Impuestos | `message` del portal | Sin cambio |
  | `debt_not_liquidable` | No | **`GESTION_DIRECTA`** | Impuestos | «El portal reconoce deuda pero no la liquida en línea. Gestiónala directamente con el departamento.» | **Nuevo** (hoy cae a `DEPENDE`) |
  | `department_unsupported` | No | **`GESTION_DIRECTA`** | Impuestos | «El proveedor no liquida este departamento.» | **Nuevo**. Llega como `422` al crear la consulta (CONTRATO §2; ya existe `ErroresApi.DepartmentUnsupported`) y también está en el catálogo del scraper |
  | `timeout`, `http_status`, `rate_limited`, `proxy_failed`, `captcha_blocked`, `unexpected` | Sí (hasta 3 corridas) | `REINTENTABLE` | Impuestos | Texto específico existente | Sin cambio |
  | `solver_unavailable` | Sí, hasta 24 h | `REINTENTABLE` | Impuestos | «El servicio de captcha no está disponible. Se reintentará; operación está avisada.» | Texto FE nuevo |
  | `auth_failed` | No | **`OPERACION`** | Impuestos | «No se pudo ingresar al portal. Lo resuelve operación.» | **Cambia** de `REINTENTABLE` a `OPERACION` |
  | `parse_error` | No | **`OPERACION`** | Impuestos | «El portal cambió y no se pudo leer. Lo resuelve operación.» | **Cambia** de `REINTENTABLE` a `OPERACION` |
  | `worker_lost` | No | `REINTENTABLE` | Impuestos | «La consulta se interrumpió. Puedes reprocesarla.» | Sin cambio |
  | `source_inactive`, `adapter_unavailable` | No | `REINTENTABLE` | Impuestos | «El departamento está apagado en el proveedor. Reprocesa cuando se reactive.» | Sin cambio |
  | `pdf_download_failed`, `s3_error` | No | Parcial (no es error) | — | «Faltó descargar un recibo» | Sin cambio |

  - **`job_not_retryable` no está en el contrato** (ni en §6 ni en §7). Existe en el catálogo del scraper (`SCR/internal/adapter/adapter.go:82`) como respuesta de los reintentos de admin, que core-impuestos no usa. **No existe en el código de FLIT** (ni en `ClaseError.cs` ni en `ErroresApi.cs`). Si llegara, cae a `DEPENDE` con el texto genérico y se registra el evento `codigo_scraper_fuera_de_contrato` (sin datos). No se le da clase propia.
  - `sin_obligacion` = éxito con resultado «Sin obligación» y el motivo (`excluido`: «Excluido del impuesto en este departamento»; `cancelado_o_trasladado`: «Matrícula cancelada o trasladada»). **No es paz y salvo** (B.2.9).
  - Test de contrato: copia versionada de los códigos de CONTRATO §6 y §7 en `tests/…/ApiLiquidacion/CodigosScraper.txt`. Falla si un código del contrato no tiene clase o texto. El README explica cómo actualizarla contra CONTRATO.
- **FE (C6).** Textos de los códigos nuevos o cambiados, de `solver_unavailable` y del resultado «Sin obligación» con sus dos motivos.
- **Pruebas.** `ClaseErrorTests` (tabla completa), `CodigosScraperContratoTests` y `estados.test.ts`.
- **HU C5 + C6.**

### Punto 4: contactos por compañía y departamento

**Modelo (D1, migración `M5_ContactosPorDepartamento`):**

```sql
CREATE TABLE impuestos.contactos_liquidacion (
  id uuid PRIMARY KEY, tenant_id uuid NOT NULL,
  nombre varchar(80) NOT NULL,                 -- etiqueta visible: «Sede Bogotá»
  aplica_todos boolean NOT NULL DEFAULT false, -- «todos los departamentos» (por defecto de la compañía)
  direccion_cifrada bytea NULL, municipio_codigo varchar(5) NULL, departamento_direccion varchar(2) NULL,
  correo_cifrado bytea NULL, telefono_cifrado bytea NULL,
  creado_en timestamptz NOT NULL, actualizado_en timestamptz NOT NULL, actualizado_por varchar(200) NULL,
  CONSTRAINT ck_contacto_algo CHECK (direccion_cifrada IS NOT NULL OR correo_cifrado IS NOT NULL OR telefono_cifrado IS NOT NULL));
CREATE UNIQUE INDEX ux_contacto_todos ON impuestos.contactos_liquidacion(tenant_id) WHERE aplica_todos;
CREATE TABLE impuestos.contactos_liquidacion_departamentos (
  contacto_id uuid NOT NULL REFERENCES impuestos.contactos_liquidacion(id) ON DELETE CASCADE,
  tenant_id uuid NOT NULL, departamento_codigo varchar(2) NOT NULL,
  PRIMARY KEY (contacto_id, departamento_codigo));
CREATE UNIQUE INDEX ux_contacto_departamento ON impuestos.contactos_liquidacion_departamentos(tenant_id, departamento_codigo);
-- Migración: los *Respaldo de configuracion_empresa (FlotaAjustes) pasan a un contacto «General» con aplica_todos = true;
-- las columnas *Respaldo se eliminan en la misma migración (no han llegado a develop).
```

Los datos de contacto se cifran como el resto de la PII (`@pii:high`). Hoy los `*Respaldo` no se cifran; *no verifiqué la clasificación de esas columnas*.

**Regla de aplicación (D7=b, se mantiene lo de la rama):** el contacto configurado **solo completa los campos que el RUNT no trae**; si el RUNT trae el campo, se usa el del RUNT. El contacto que completa es el del departamento del vehículo; si no hay, el `aplica_todos`; si no hay ninguno, el campo queda sin valor (`NINGUNO`). La precedencia contacto frente al RUNT **cumple por decisión** y sale del plan; lo que se corrige del punto 4 es la configuración por departamento, su aplicación desde Diagnóstico y la edición dinámica.

#### 4a. Dirección, correo y teléfono por compañía y por departamento

- **Problema.** Hay un solo juego `*Respaldo` en `ConfiguracionEmpresa` (`ServicioConfiguracion.cs:113-138`), sin departamentos.
- **Solución.** Modelo M5 (D1). **BE (D3):** `ConsumidorLiquidacion` y `ConstructorSolicitud` resuelven el contacto por `item.DepartamentoCodigo` y lo aplican con la regla D7=b. Guardan en la ejecución `contacto_id` y el origen de cada campo (`RUNT`, `CONFIGURACION` o `NINGUNO`).
- **Pruebas.** `ResolucionContactoTests` (departamento, general, ninguno) y `ConsumidorLiquidacionTests` (origen por campo, RUNT con el campo y sin él).
- **HU D1 + D3.**

#### 4b. Aplica también a los impuestos liquidados desde Diagnóstico

- **Problema.** Diagnóstico arma la solicitud en `PreparacionSolicitudImpuesto` y la publica a core-consultas por bus. Los campos de contacto del propietario salen del RUNT y core-consultas completa lo que falte con variables **globales** `IMPUESTO_CONTACTO_*` (`contracts/proto/flit/consultas/v1/consultas.proto:263-272`). Nadie lee la configuración de la compañía.
- **Solución.**
  - **Proto y servidor (D4).** En `contracts/proto/flit/impuestos/v1/impuestos.proto`: `rpc ResolverContactoLiquidacion(ResolverContactoLiquidacionRequest{departamento_codigo}) returns (ContactoLiquidacion{encontrado, contacto_id, nombre, direccion, municipio_codigo, departamento_codigo, correo, telefono})`. La empresa va en `x-flit-tenant-id` y el token de servicio lleva scope `platform.impuestos`. Funciona también para compañías que **solo tienen Diagnóstico** (D8=a: sus contactos viven en core-impuestos). Sin contacto: `encontrado=false`, nunca un error.
  - **Diagnóstico (D5).** En `PreparacionSolicitudImpuesto`, después de leer el RUNT, llama al rpc con un plazo de 2 s. Si hay contacto, completa con la regla D7=b los campos de contacto que el RUNT no trae. Si el rpc falla, sigue con el RUNT y lo deja registrado en el intento de la celda (`origen_contacto = NO_DISPONIBLE`). El origen se ve en el detalle de la celda de impuesto.
  - **Tarea T2 (`architecture-agent`).** Enmienda corta, en Propuesto, de la C3-bis de ADR-0075: PII en claro en dos rpc nuevos (resolución, de D4, y administración, de D8).
- **Pruebas.** `ImpuestosGrpcServiceTests` (aislamiento por tenant, `encontrado=false`, compañía solo con Diagnóstico), `PreparacionSolicitudImpuestoTests` (contacto, RUNT con el campo, fallo del rpc) y test de arquitectura de dependencias (Diagnóstico solo usa el contrato público).
- **HU D4 + D5 + tarea T2.**

#### 4c. Elegir a qué departamentos aplica; un departamento con una sola configuración

- **Problema.** `PestanaContacto.tsx:12` dice «El departamento no se elige». No hay unicidad.
- **Solución.**
  - **BE (D2).** `GET/POST/PUT/DELETE /configuracion/contactos` y `GET /configuracion/contactos/cobertura` (departamentos habilitados con su contacto o «sin configuración»). Unicidad en BD (`ux_contacto_departamento`, `ux_contacto_todos`); un 23505 se traduce a 409 `DEPARTAMENTO_YA_CONFIGURADO` con la lista de departamentos en conflicto. Ver con `ConfiguracionVer`, editar con `ConfiguracionEditar`. El SA usa `?empresa`.
  - **FE (D6).** Pestaña «Contactos»: una tarjeta por contacto, con nombre, campos y selector múltiple de departamentos; los departamentos usados por otro contacto aparecen deshabilitados con «Usado por: X»; interruptor «Todos los departamentos (por defecto)», con un solo contacto así por compañía. Texto de ayuda con la regla D7=b: «Estos datos se usan solo cuando el RUNT no los trae».
- **Pruebas.** `ContactosEndpointsTests` (CRUD, 409, concurrencia con dos transacciones, permisos y `?empresa`) y `PestanaContactos.test.tsx`.
- **HU D2 + D6.**

#### 4d. Agregar más direcciones dinámicamente (también desde Diagnóstico, D8=a)

- **Solución.**
  - En D6: botón «Agregar contacto» y la cobertura en la parte superior: «12 de 32 departamentos con contacto; 20 usan el contacto general».
  - **BE (D8).** rpc de administración en `impuestos.proto` (`ListarContactosLiquidacion`, `GuardarContactoLiquidacion`, `EliminarContactoLiquidacion`, `CoberturaContactosLiquidacion`), con la misma lógica y unicidad de D2, y el BFF de Diagnóstico que los expone con los permisos de configuración de Diagnóstico. Así Diagnóstico **escribe y lee** por gRPC (D8=a).
  - **FE (D7).** Contactos en la configuración de Diagnóstico, con el mismo comportamiento de D6.
- **Pruebas.** `ContactosGrpcTests` (CRUD, 409, aislamiento), `ConfiguracionContactosBffTests` en Diagnóstico y `ContactosDiagnostico.test.tsx`.
- **HU D6 (ya contada), D7 y D8.**

### Puntos 9 y 10: reportes de flota, deuda y descuento informado

Los reportes de flota se agregan al módulo **`/reportes`**, que ya existe, como pestañas nuevas del catálogo. Se reutilizan `CatalogoReportes`, `ConsultaReportes`, `FiltroEstadisticas` y `FuenteLiquidaciones` (`IMP/Modulos/Estadisticas/FiltroEstadisticas.cs:28-61`), que ya resuelven la vista global del SA con `empresa{id, nombre}`. También la exportación Excel/PDF (`ExcelReporte.cs` con OpenXML, `PdfReporte.cs`) y el aviso Ley 1581. El detalle de cada reporte está en la sección E.

| Req. | Problema actual | Solución | HU |
|---|---|---|---|
| 9a | Solo una columna «capa» en `/placas` | Reporte «Problemas RUNT» (E.1) | E10, E13 |
| 9b | Último estado y libro en `/gerencial`; nada en `/reportes` | Reporte «Liquidaciones de flota» (E.2) | E11, E13 |
| 9c | No existe | Reporte «Datos faltantes» (E.3) | E10, E13 |
| 9d | Origen solo dentro del historial (`FlotaEndpoints.cs:96-98`) | Reporte «Dirección aplicada» (E.4) | E11, E13 |
| 9e | PENDIENTE y PAZ_Y_SALVO con tope de 500; no existe PAGADA | Reporte «Estados de pago» sobre el libro mayor (E.5) | E12, E13; depende de E1–E3 |
| 9f | No distingue reprocesos; el reproceso sobrescribe | Reporte «Historial de reprocesos» sobre ejecuciones (E.6) | E12, E13; depende de B1 y B2 |

**Exportación (E14, D15).** Hoy `TopesExportacion` corta en 5 000 filas en Excel y 1 000 en PDF (`FE/lib/reportes/catalogo.ts`). Para flota:

- Excel en streaming (`OpenXmlWriter`) de **hasta 50 000 filas por archivo**.
- Si el resultado pasa de 50 000 filas, el sistema lo **parte solo** en N archivos («parte 1 de N», «parte 2 de N»…), todos con las mismas columnas y agrupados bajo un mismo **id de exportación**. Se descargan juntos en un `.zip` nombrado con ese id (supuesto de D15 a confirmar en la demo).
- PDF en 1 000 filas; por encima, el literal «El PDF admite hasta 1.000 filas. Usa Excel.».

#### 10c. Ahorro por pronto pago: descuento informado por el portal (D3=c, D6=b)

- **Problema.** No se calcula nada: se suman los `descuentos` del portal (`FlotaEndpoints.cs:188`) sin rótulo. El scraper **suma todos los descuentos en un solo valor** del día de la consulta (pronto pago, sanción, etc.) y **no** entrega porcentaje, tramos ni fecha de fin del descuento (CONTRATO §4.2 y §9.3).
- **Solución (E5).** Sin calendario propio (D3=c). Por obligación:
  - **Descuento informado por el portal** = `discounts` de la última observación con deuda de la vigencia, rotulado así en toda pantalla (D6=b). Para una vigencia ya pagada se muestra como «descuento informado en la última liquidación antes del pago»: no se afirma que se haya aplicado.
  - Bogotá no trae `discounts`: «Sin dato del portal», nunca $0, y no entra en sumas (se cuenta aparte).
  - **Sobrecosto por mora** = sanción + intereses de la última observación con deuda (con la misma regla de `null`).
  - **No se calcula:** porcentaje, tramo, ahorro perdido ni tasa de captura (requieren calendario). El desglose 10 % / 20 % de 10c **cumple por decisión** D3=c.
- **Pruebas.** `DescuentoInformadoTests` en tabla: con descuento, descuento 0, descuento `null` (Bogotá), mora, vigencia pagada.
- **HU E5.**

#### 10d. Cruce de vigencias: pendiente y luego paz y salvo = PAGADA

- **Problema** (`FlotaEndpoints.cs:210-243`):
  1. Etiqueta PAZ_Y_SALVO, no PAGADA, y borra el total (`Total = null`, línea 230).
  2. Una vigencia vieja que no aparece en una reliquidación **con deuda de otras vigencias** queda PENDIENTE para siempre, porque solo cierra si `ResultadoStatus == "paz_y_salvo"` (línea 225).
  3. Carga todo en memoria; con 35 000 placas no escala.
  4. No tiene pruebas.
  5. Ignora `sin_obligacion`.
- **Solución.** Tabla `obligaciones_fiscales` (D.2) y `ConciliadorObligaciones` de dominio puro (E2), que aplica las reglas de D.3 y de B.2.9 en la transacción de `AplicadorResultado` (E3). Incluye un backfill idempotente desde intentos y vigencias. Estados: ABIERTA, PAGADA, SIN_OBLIGACION, INDETERMINADA y NO_LIQUIDABLE. El total inicial y el último observado se conservan. Una «Verificar pago» o «Liquidar ahora» que pasa la placa a paz y salvo registra el pago según D1 (D10.1).
- **Pruebas.** `ConciliadorObligacionesTests` (en tabla, más de 15 casos, incluidas todas las reglas de B.2.9), `ProyectorObligacionesTests` (BD, idempotencia, backfill, `attempt` menor) y E2E `flota-estados-pago.spec.ts` sobre la secuencia del stub.
- **HU E1 → E2 → E3.**

### Punto 11

#### 11b. Solo administrador de la compañía y Super Admin

- **Problema.** Usa el permiso prestado `impuestos.configuracion.ver` (`FlotaEndpoints.cs:25-27`, `Permisos.cs:62`) y la ruta del FE no tiene guarda (`ImpuestosShell.tsx`, entrada `gerencial` con `PERMISOS.configuracionVer`).
- **Solución (F1, F2).**
  - En `Permisos.cs` se agrega el módulo `impuestos_gerencial` con `impuestos.gerencial.ver` («Ver los reportes gerenciales»), `impuestos.gerencial.presupuesto.editar` (D2) e `impuestos.gerencial.pagos.registrar` (D1).
  - Solo `admin_impuestos` los recibe en `RolesPorDefecto`. El SA pasa por `PoliticaBackoffice`.
  - Las rutas `/gerencial/*` de la API exigen `impuestos.gerencial.ver`. El FE oculta la pestaña y la página responde «No tienes permiso» con la guarda de sesión.
  - *No verifiqué si `RegistroManifiesto` agrega permisos nuevos a roles `admin_impuestos` ya sembrados.* Si no, F1 incluye el backfill.
- **Pruebas.** `PermisosTests`, `GerencialPermisosTests` (403) e `ImpuestosShell.test.tsx`.
- **HU F1 + F2.**

#### 11c. Información global por defecto (todas las compañías)

- **Problema.** `FlotaEndpoints.cs:177-181` abre una sola empresa, y la UI dice «Sin compañía, la tuya» (`FE/app/(app)/gerencial/page.tsx:59`).
- **Solución (F1).** `FiltroEstadisticas.ResolverAsync` con el recurso `gerencial`: el SA sin `?empresa` ve todas las compañías con Impuestos (auditadas) y con `?empresa` ve una. El admin de compañía ve **toda su compañía**, todos los lotes y placas sin importar quién los cargó (D11). Consultas sobre `obligaciones_fiscales` con `IQueryable` de `LecturaEntreEmpresas` y agregados en SQL.
- **HU F1 (ya contada).**

#### 11e. Implementar mejorada la propuesta de `docs/impuestos/reporte-gerencial`

La evaluación está en la sección D. El MVP son las HU F3–F11 y la fase 2 son G1–G8.

### C.x Salvedades de requisitos que cumplen y otros defectos

| Id | Problema (evidencia) | Solución | HU |
|---|---|---|---|
| 2a | Dos cargas simultáneas de la misma placa nueva: una falla con 23505 (`ServicioHistorialPlaca.cs:42-49`, sin `ON CONFLICT`) | `INSERT … ON CONFLICT (tenant_id, placa) DO NOTHING RETURNING` y luego `SELECT` de las existentes, en SQL por tanda | S1 |
| 7a | No admite EXITOSO | Endpoint unificado de B5 (D12) | B5 |
| 8a | Umbral fijo de 15 min, top 50, sin notificación (`FlotaEndpoints.cs:160-166`) | Umbral configurable por compañía (por defecto 15 min) y paginación | G4, G8 |
| 8b/8c | Sin ventana de tiempo: muestra fallas viejas ya resueltas (`FlotaEndpoints.cs:200-204`) | Ventana de 24 h configurable. Solo cuenta placas cuya **última** ejecución tiene el código. Se agrupa por código con conteo | G4, G8 |
| 8 (FE) | `/alertas` sin guarda propia | Guarda con `impuestos.alertas.ver` (nuevo, en `admin_impuestos`), chip de contador en `CampanaAvisos` y paginación | G6 |
| 10b | Libro truncado a 500 sin paginación (`FlotaEndpoints.cs:197`) | Lo reemplaza el reporte paginado 9e | E12 |
| 11d | Selector solo para el SA | Correcto según D11 | — |
| Def-1 | OpenAPI sin las rutas nuevas | `impuestos.v1.yaml` sube a 1.4.0 con todas las rutas que quedan; las retiradas (`/gerencial/vigencias`, `/gerencial/resumen`) se marcan `deprecated` y se borran en F4 | S2 |
| Def-2 | Sin tests de `FlotaEndpoints` ni de la carga asíncrona | Arnés `EntornoFlota` y tests por HU | S3 |
| Def-3 | `Program.cs:100-101`: `AddHostedService<ProcesadorCargaMasiva>` indentado bajo un `if` sin llaves | Llaves explícitas en el `if` y el hosted service en su propia línea | S2 |
| Def-4 | El plan de la rama dice «se quitó el techo de 5.000» sin mencionar el tope de 40 000 ni la UI síncrona | Reescribir `ajustes-flota-liquidacion.md` como índice de la matriz (B.2.1) | S2 |
| Def-5 | `Notificacion.LiquidacionId` es obligatorio con FK (`NotificacionConfig.cs`); las alertas no tienen lote | En M8, `liquidacion_id` admite null, más la columna `referencia jsonb` | G5 |
| Def-6 | `LibroAsync` carga todo en memoria | Se reemplaza por `obligaciones_fiscales` | E1–E3 |
| Def-7 | Los ítems de FlotaAjustes están en FLIT - EVOLUTION (#14932–#14935) | **Cerrado por D19:** todo se registra en FLIT - EVOLUTION como hijo de #14933 | — |

---

## D. Punto 11 y propuesta gerencial: evaluación, modelo final y fases

### D.1 Hechos verificados que condicionan la propuesta

**1. Lo que trae el scraper por consulta** (CONTRATO §3–§7; `SCR/internal/adapter/result.go:24-44`). La misma forma llega por webhook (`consulta.finalizada`) y por `GET /api/v1/consultas/{id}`.

- Dos niveles de estado: técnico (`consulta.status`: `succeeded`, `partial`, `failed`) y de negocio (`result.status`: `con_deuda`, `paz_y_salvo`, `sin_obligacion` con `statusReason`, `error`). Matriz en CONTRATO §5.
- `vehicle`: `brand`, `line`, `model`, `class`, `serviceType`, `fuelType` y `appraisal`, cada uno puede ser `null`.
- `pendingPeriods[]`: `period`, `appraisal`, `tax`, `penalty`, `interest`, `discounts` (**valor** de los descuentos del día, sumados; no es porcentaje), `previousPayments`, `otherCharges[]` (ya sumados en `totalToPay`), `totalToPay`, `dueDate` (**fecha límite del recibo** según el portal, que no siempre coincide con el fin del descuento), `paymentReference` y `fileId`.
- Una vigencia que el portal no deja liquidar (bloqueo, acuerdo de pago, cobro coactivo…) llega sin montos ni `fileId`, con el warning `period_not_liquidable`, y no suma en `totals`.
- `totals`: `tax`, `penalty`, `interest`, `discounts` y `totalToPay`; `null` si ninguna vigencia trae el concepto.
- **`lastPayment {period, date, amount}`**: lo llenan **solo 3 adaptadores** (Antioquia, Norte de Santander y Valle; grep de `LastPayment` en `SCR/internal/adapters`).
- `clearance {number, fileId}`: `number` hoy siempre es `null`; sin documento, warning `clearance_unavailable`.
- Cobertura (CONTRATO §4.3): **Bogotá no trae `discounts`**; **Meta, Nariño, Quindío y Norte de Santander no traen `dueDate`**.
- **No hay campo de cobro coactivo ni de embargo.** Las únicas señales son los warnings `period_not_liquidable` y `receipt_other_holder` (Valle, recibo a nombre de un propietario anterior).
- Entrega «al menos una vez»: deduplicar por `X-Flit-Delivery` y quedarse con el mayor `attempt` (CONTRATO §3.3).

**2. Lo que guarda hoy core-impuestos.**

- `LectorResultado` (`IMP/Modulos/Resultados/LectorResultado.cs:143-206`) extrae estado, attempt, error, departamento, `totals.totalToPay`, las vigencias completas y los warnings. **No extrae** `vehicle`, `lastPayment`, `clearance`, `statusReason` ni `totals.tax` o `totals.discounts`.
- El JSON completo queda cifrado en `liquidacion_items.resultado_cifrado` (`AplicadorResultado.cs:199`), y se pierde al relanzar.
- `liquidacion_periodos` (`IMP/Persistence/Configuraciones/LiquidacionPeriodoConfig.cs:8-42`) guarda avalúo, impuesto, sanción, intereses, descuentos, pagos previos, total, otros cargos, vencimiento, referencia y no liquidable. Se **borra y se reinserta** en cada resultado (`AplicadorResultado.cs:203-204`).
- `recibos` guarda un PDF por `fileId` (`ReciboConfig.cs`).
- **Conclusión:** casi todo lo necesario para el libro mayor ya se recibe. Falta conservarlo sin sobrescribir (C.0) y extraer `lastPayment`, `vehicle.*`, `statusReason` y `clearance.fileId`. Para las ejecuciones pasadas se pueden descifrar del `resultado_cifrado` vigente en un backfill (las sobrescritas no se recuperan).

**3. RUNT.**

- `impuestos.consultas_runt` guarda cifrado `DatosRuntGuardados`: propietario, contacto, modelo, marca, organismo, tipo de servicio y el **`Cuerpo`** completo (`RepositorioConsultasRunt.cs:21-35`).
- El cuerpo trae `InformacionGeneralIntempo` (`contracts/proto/flit/consultas/v1/runt_intempo.proto:104-141`): `clase_vehiculo`, `clasificacion`, `modelo`, `fecha_matricula`, `tipo_combustible`, `tipo_servicio`, `estado_del_vehiculo`, `prendas` y `tiene_gravamenes`.
- Restricción: la retención indefinida de `consultas_runt` está pendiente del gate **G-12** (ADR-0098:41-45, 104-111) y no pasa de DEV.

**4. Avalúo.** Por vigencia en `liquidacion_periodos.avaluo` cuando hay deuda; para placas en paz y salvo, en `vehicle.appraisal` donde el portal lo informa. El `Avaluo` multifuente de core-consultas (`contracts/proto/flit/consultas/v1/resultado.proto:96-105`) cuesta una consulta por placa y no entra en el MVP.

**5. Pago real.** No existe en FLIT un registro de pago (monto, fecha, referencia PSE o ERP). La única fuente automática es `lastPayment`, en 3 adaptadores.

**6. Patrones reutilizables.**

| Necesidad | Qué existe |
|---|---|
| Permisos | `IMP/Plataforma/Permisos.cs` (módulos, roles y `SoloSuperAdmin`) y `PoliticaBackoffice` |
| Alcance global del SA | `FiltroEstadisticas` y `FuenteLiquidaciones`, `LecturaEntreEmpresas` y `AuditoriaLecturaBackoffice` |
| Selector de compañía | `FE/lib/empresaSeleccionada.ts` (`useEmpresaSeleccionada`, `conEmpresa`) y `SelectorEmpresa.tsx` |
| Reportes | `CatalogoReportes`, `ConsultaReportes` y `ReportesEndpoints` (`IMP/Modulos/Reportes/*`); `FE/components/reportes/*` y `FE/lib/reportes/catalogo.ts` |
| Exportación | `ExcelReporte` (OpenXML), `PdfReporte` y `TopesExportacion` |
| Gráficas | Componentes SVG propios en `FE/components/estadisticas/*`. No hay librería de gráficas en `FE/package.json` y no se agrega ninguna |
| Trabajos en segundo plano | `ProcesadorCargaMasiva` + `ColaCargaMasiva` (`FOR UPDATE SKIP LOCKED`), `TrabajadorConciliacion` |
| Avisos | `impuestos.notificaciones` (campana) y la outbox a `flit.notificaciones` para correo (`AvisoLoteTerminado.cs`) |

### D.2 Modelo de datos final (reconciliado con lo existente)

| Entidad de la propuesta | Modelo FLIT | Decisión |
|---|---|---|
| VEHICULO | `impuestos.placas_compania` + columnas proyectadas (M6) | Sin tabla nueva. Columnas: `servicio`, `energia` (COMBUSTION, HIBRIDO, ELECTRICO, OTRO, normalizada desde `tipo_combustible`), `combustible_runt`, `clase`, `modelo_anio`, `fecha_matricula`, `departamento_matricula`, `avaluo_ultimo`, `avaluo_fuente` (PORTAL, VIGENCIA), `atributos_actualizados_en`, `centro_costo` (opcional, columna nueva de la plantilla) y `activa` (por defecto true; false a mano o con `sin_obligacion: cancelado_o_trasladado`). Datos del vehículo, no personales: `@pii:none`. Requiere la enmienda de ADR-0098 (T1) |
| SNAPSHOT_API | `liquidacion_item_intentos` enriquecido (C.0) + `liquidacion_periodos` con `intento_numero` | **No se duplica `liquidacion_periodos`**: con `intento_numero` y sin borrado al cerrar el intento, es el detalle inmutable del snapshot |
| OBLIGACION_FISCAL | Nueva `impuestos.obligaciones_fiscales` | Tabla materializada (abajo) |
| DEPARTAMENTO_CALENDARIO | **No se crea** | D3=c: sin calendario propio. Solo `discounts` y `dueDate` del portal |
| REGISTRO_PAGO | Nueva `impuestos.pagos_obligacion` | Origen PORTAL (`lastPayment`), MANUAL o IMPORTACION. Solo se agregan filas; una anulación es otra fila |
| (nuevo) Presupuesto | Nueva `impuestos.presupuestos_anuales` | Por compañía y año (D2) |
| (nuevo) Tarifas | Nueva `impuestos.tarifas_vigencia` | Solo para el simulador (F5), **sin tramos de descuento** |

```sql
CREATE TABLE impuestos.obligaciones_fiscales (
  id uuid PRIMARY KEY, tenant_id uuid NOT NULL,
  placa_compania_id uuid NOT NULL REFERENCES impuestos.placas_compania(id),
  vigencia int NOT NULL, departamento_codigo varchar(2) NULL,
  estado varchar(16) NOT NULL,          -- ABIERTA | PAGADA | SIN_OBLIGACION | INDETERMINADA | NO_LIQUIDABLE
  -- foto inicial (congelada en la primera ejecución que trae la vigencia con montos)
  primer_intento_id uuid NOT NULL, primera_observacion timestamptz NOT NULL,
  impuesto_inicial numeric(18,2) NULL, descuento_inicial numeric(18,2) NULL, total_inicial numeric(18,2) NULL,
  avaluo numeric(18,2) NULL,
  -- última observación con deuda (null = sin dato del portal, nunca cero)
  ultimo_intento_deuda_id uuid NOT NULL, ultima_observacion_deuda timestamptz NOT NULL,
  total_ultimo numeric(18,2) NULL, descuento_ultimo numeric(18,2) NULL,
  sancion_ultima numeric(18,2) NULL, intereses_ultimos numeric(18,2) NULL,
  vencimiento_recibo date NULL,         -- dueDate de la última observación con deuda
  -- cierre
  cierre_intento_id uuid NULL, cierre_detectado_en timestamptz NULL,
  cierre_regla varchar(24) NULL,        -- PAZ_Y_SALVO | DESAPARECE_CON_DEUDA | SIN_OBLIGACION | PRESCRIPCION_PROBABLE | TRASLADO
  valor_pagado numeric(18,2) NULL, fecha_pago date NULL,
  pago_fuente varchar(12) NULL,         -- INFERIDO | PORTAL | MANUAL | IMPORTACION
  actualizado_en timestamptz NOT NULL,
  CONSTRAINT ux_obligacion UNIQUE (tenant_id, placa_compania_id, vigencia));
CREATE INDEX ix_oblig_tenant_estado ON impuestos.obligaciones_fiscales(tenant_id, estado, vigencia);
CREATE INDEX ix_oblig_tenant_depto ON impuestos.obligaciones_fiscales(tenant_id, departamento_codigo, vigencia);
CREATE INDEX ix_oblig_tenant_vencimiento ON impuestos.obligaciones_fiscales(tenant_id, vencimiento_recibo) WHERE estado = 'ABIERTA';

CREATE TABLE impuestos.pagos_obligacion (
  id uuid PRIMARY KEY, tenant_id uuid NOT NULL, obligacion_id uuid NOT NULL REFERENCES impuestos.obligaciones_fiscales(id),
  fecha_pago date NOT NULL, monto numeric(18,2) NOT NULL CHECK (monto >= 0), referencia varchar(80) NULL,
  origen varchar(12) NOT NULL, anula_id uuid NULL, registrado_por varchar(200) NULL, registrado_en timestamptz NOT NULL);

CREATE TABLE impuestos.presupuestos_anuales (
  tenant_id uuid NOT NULL, anio int NOT NULL, monto numeric(18,2) NOT NULL CHECK (monto > 0),
  actualizado_por varchar(200) NOT NULL, actualizado_en timestamptz NOT NULL, PRIMARY KEY (tenant_id, anio));
```

La **situación temporal** no se guarda: se calcula en la consulta con `hoy` (America/Bogota), `vencimiento_recibo` y la ventana de la compañía (D5). Valores: VENCIDA, POR_VENCER, CON_RECIBO_VIGENTE y SIN_FECHA_LIMITE (el portal no informa `dueDate`). Así no hace falta un cron que mueva estados.

### D.3 Reglas de cálculo (con la regla del usuario, la corrección del defecto, D1, D3=c, D6=b, D18 y CONTRATO §9.2)

**Proyección.** La hace `ConciliadorObligaciones` en la transacción de `AplicadorResultado` para cada ejecución de la placa P con `consulta.status` `succeeded` o `partial` (un `failed` no toca obligaciones), con instante `t` = `result.consultedAt` o, si falta, `terminado_en`. Un aviso con `attempt` menor que el ya aplicado no proyecta.

1. **Por cada vigencia V de `pendingPeriods` con montos:**
   - Si no existe la obligación (P, V), se crea ABIERTA con la foto inicial congelada (`total_inicial = totalToPay`, que ya incluye `otherCharges`).
   - Si existe ABIERTA, se actualizan la última observación de deuda y los montos (`null` se guarda como `null`).
   - Si existe PAGADA (la vigencia reaparece), vuelve a ABIERTA con un rastro `reabierta` y se borra el cierre.
2. **Vigencia con `period_not_liquidable`** (sin montos): NO_LIQUIDABLE mientras siga así. No cuenta en deuda liquidable ni como cero; se reporta aparte como «deuda sin cuantificar».
3. **Por cada obligación ABIERTA o NO_LIQUIDABLE de P que no está en `pendingPeriods`, según `result.status`:**
   - `paz_y_salvo` → **PAGADA**, regla `PAZ_Y_SALVO` (la del usuario).
   - `con_deuda` → **PAGADA**, regla `DESAPARECE_CON_DEUDA`. **Corrige el defecto de la vigencia vieja que quedaba PENDIENTE para siempre.** Salvedades:
     - si `V < año(t) − 5`, queda **INDETERMINADA**, regla `PRESCRIPCION_PROBABLE` (D18): no cuenta como pagada ni como descuento; pasa a PAGADA si `lastPayment` informa esa vigencia o si se registra un pago manual;
     - si cambió el `department.code`, queda INDETERMINADA, regla `TRASLADO`.
   - `sin_obligacion` → **SIN_OBLIGACION**, con el motivo. **Nunca PAGADA** (no es paz y salvo).

**Valor pagado (V_pag) al cerrar como PAGADA (D1),** en orden de prioridad y siempre rotulado:

1. Pago MANUAL o IMPORTACION registrado para la obligación → rótulo **«Registrado a mano»**.
2. `lastPayment.period == V` en la ejecución de cierre o en una posterior → `valor_pagado = lastPayment.amount`, `fecha_pago = lastPayment.date`, rótulo **«Informado por el portal»**.
3. Si no, **inferido**: `V_pag = total_ultimo` (el último total con deuda, que ya tiene restado el descuento del día e incluye `otherCharges`), fecha «entre `t0` y `t1`» (última observación con deuda y detección del cierre), rótulo **«Inferido»**. Si `total_ultimo` es `null`, `V_pag` queda `null` («sin dato») y no suma.

**Métricas por obligación** (en `CalculadoraDescuento`, nunca guardadas si dependen de `hoy`):

- **Descuento informado por el portal** = `descuento_ultimo` (D6=b). `null` en Bogotá: «Sin dato del portal».
- **Sobrecosto por mora** = `sancion_ultima + intereses_ultimos`, con la regla de `null`.
- **Desviación liquidado frente a pagado** = `total_inicial − V_pag` (solo si ambos no son `null`).
- **No se calculan** (D3=c): porcentaje y tramo del descuento, ahorro perdido, tasa de captura ni proyección del descuento a otras fechas.
- Cada KPI muestra la mezcla de fuentes: «$X (62 % informado o registrado · 38 % inferido)» y «N vigencias sin dato».

### D.4 Evaluación de cada elemento de la propuesta

Leyenda: **V0** viable con los datos actuales (tras C.0) · **VN** viable con un dato nuevo · **NV** no viable (con el porqué).

**KPIs (propuesta §5)**

| KPI | Veredicto | Cómo y con qué precisión |
|---|---|---|
| Ejecución presupuestal | **VN** | Presupuesto anual por compañía (D2). Numerador: `Σ V_pag + Σ total_ultimo` de las ABIERTAS de la vigencia |
| Desviación liquidado vs pagado | **V0** | `Σ total_inicial − Σ V_pag` de las PAGADAS, con la mezcla de fuentes de D1 |
| Ahorro capturado ($ y %) | **V0 reducido** | **Descuento informado por el portal** (D6=b), sin porcentaje ni tramo (D3=c) |
| Tasa de captura de descuento | **NV por D3=c** | Requiere el descuento máximo posible, que solo daría un calendario |
| Fuga financiera | **V0 parcial** | Sanciones e intereses observados. El ahorro perdido es NV por D3=c |
| Cobertura de flota | **V0** | `(PAGADAS + SIN_OBLIGACION + placas sin deuda en su última ejecución + NO_APLICA) / placas activas` |
| Riesgo inminente | **V0** | Recibos por vencer: `vencimiento_recibo` dentro de la ventana de la compañía (D5). Sin dato en Meta, Nariño, Quindío y Norte de Santander |
| Costo tributario promedio por vehículo, por energía y antigüedad | **VN** | Energía y antigüedad desde el RUNT proyectado (E4). Depende de G-12 para QA y PDN |

**Vistas (propuesta §7 y demo HTML)**

| Vista | Veredicto | Notas |
|---|---|---|
| 1. Resumen y presupuesto: cascada Presupuesto → Liquidado → Descuento informado → Pagado → Pendiente | **VN** | Presupuesto (D2); descuento del portal (D6=b) |
| 1. Comparativo mensual liquidación vs pago | **V0** | Liquidación por mes de la primera observación; pago por `fecha_pago` o por `t1` si es inferido, con rótulo |
| 2. Descuento informado y recibos por vencer, por departamento; tabla priorizada de caja | **V0** | Placas, fecha límite del recibo, total a desembolsar. Sustituye «capturado vs perdido» (NV por D3=c) |
| 3. Composición por departamento | **V0** | `departamento_codigo` |
| 3. Composición por servicio | **V0 parcial** | `NO_APLICA` ya identifica servicio público (`DOM/Liquidaciones/EstadoItem.cs` → `NoAplica`). Requiere proyección (E4) |
| 3. Composición por energía y antigüedad | **VN** | Proyección del RUNT (E4) |
| 3. «Maquinaria amarilla exenta» | **NV** | No hay fuente. Se propone «Exento / Sin obligación» (`sin_obligacion` y `NO_APLICA`) |
| 3. Avalúo promedio | **V0 parcial** | Vigencias con deuda y `vehicle.appraisal` (E4); `null` no entra al promedio |
| 4. Auditoría placa a placa con buscador e historial | **V0** (tras C.0 y E3) | Drill-down al detalle de la placa (B6) |
| 5. Simulador 2027 | **VN** (F5) | Tarifas y beneficios por vigencia, IPC y depreciación como parámetros administrados. **Sin tramos de descuento** (D3=c). Resultado: estimación, nunca liquidación |
| Filtros Departamento, Servicio, Energía, Antigüedad y Estado | **V0 / VN** | Energía y antigüedad tras E4 |
| Modo oscuro / «Diseño 1 o 2» del demo | **Adaptar** | `@flit/ui` y `ui-kit-spect/FLIT-UI-KIT-SPEC.md`. El demo es referencia funcional, no visual |

**Marco normativo (propuesta §2).** Las tarifas y rangos de avalúo 2026 **no los verifiqué**, y la propuesta asigna 0,5 % a servicio público mientras FLIT lo trata como `NO_APLICA` (2026-11-26). Por eso ninguna cifra de la propuesta se codifica; las tarifas del simulador van a un catálogo administrable con campo `fuente`, y el área tributaria valida el catálogo antes de habilitar el simulador.

### D.5 Mejoras propias (además de la propuesta)

1. **Alertas accionables de recibos por vencer.** «12 placas con recibo que vence en 6 días en Antioquia · $14,2 M a desembolsar», con «Liquidar ahora» masivo (recibo vigente) y «Descargar recibos». Aviso en la campana y resumen semanal por correo (outbox `flit.notificaciones`) al admin de compañía. Usa la ventana de D5. HU G5 y G6.
2. **Reliquidación programada después del vencimiento** (D17: opt-in por compañía, desactivada por defecto; quien la activa elige la frecuencia). Reliquida las placas con obligaciones ABIERTAS cuya fecha límite del recibo ya pasó. Acorta el intervalo `t0..t1` del pago inferido. HU G7 y G8.
3. **Importación de pagos desde Excel** (placa, vigencia, fecha, monto, referencia), con plantilla y vista previa: convierte inferidos en «registrado a mano». HU E8 y E9.
4. **Indicador de fuente en cada KPI:** «62 % informado o registrado · 38 % inferido» y «N vigencias sin dato».
5. **Drill-down completo:** KPI → departamento → placa → obligación → ejecuciones → recibo PDF o RUNT completo.
6. **Conciliación con el historial de ejecuciones.** «Estados de pago» muestra la regla de cierre y las dos ejecuciones que la determinaron (`t0` y `t1`), con enlace.
7. **Centro de costo opcional** en la plantilla de carga masiva.
8. **Detección de traslados y bajas** (`sin_obligacion: cancelado_o_trasladado`): se propone marcar la placa como no activa; no cuenta en cobertura.
9. **Exportación de cualquier vista gerencial** a Excel (streaming con partición, D15) y a PDF ejecutivo de una página.

### D.6 Vista global, permisos y ubicación

- **Ubicación:** pestaña «Gerencial» **dentro de `/reportes`** (D13). Se retiran las entradas de menú de primer nivel «Gerencial» y «Alertas» (`ImpuestosShell.tsx:64-65`). `/gerencial` redirige a la pestaña.
- **Alcance:** SA sin `?empresa`: global, con todas las compañías auditadas. SA con `?empresa`: una compañía. Admin de compañía: toda su compañía (D11).
- **Permisos:** `impuestos.gerencial.ver`, `impuestos.gerencial.presupuesto.editar` (D2) e `impuestos.gerencial.pagos.registrar` (D1). Solo `admin_impuestos` y el SA. Las tarifas del simulador solo las edita el SA (`SoloSuperAdmin`).

### D.7 Alcance por fases

- **MVP gerencial (F3 y F4, 95 SP):** libro mayor, pagos y reportes de flota; las vistas 1 a 4 con 7 KPIs (la tasa de captura es NV por D3=c); el costo por energía y antigüedad habilitado en DEV y bloqueado en QA y PDN hasta G-12; exportación y drill-down.
- **Fase 2 (F5, 32 SP):** simulador 2027 con escenarios optimista, base y conservador sobre tarifas, IPC y depreciación (sin tramos de descuento); efecto acantilado entre rangos de avalúo; alertas accionables y reliquidación programada.

---

## E. Requisito 9: reportes de flota en `/reportes`

Hay un grupo de pestañas «Flota» en `FE/components/reportes/Reportes.tsx`, con entradas nuevas en `FE/lib/reportes/catalogo.ts` y en `IMP/Modulos/Reportes/CatalogoReportes.cs`.

Lo común a los seis: filtros por departamento, compañía (SA), rango de fechas y placa; vista global del SA; exportación Excel con partición (E14, D15) y PDF (tope de 1 000); aviso Ley 1581 solo donde hay PII; montos `null` como «Sin dato», nunca 0.

**Ningún reporte de flota trae documento ni nombre del propietario.**

| # | Reporte (código) | Pregunta que responde | Fuente | Columnas | Filtros propios |
|---|---|---|---|---|---|
| E.1 | Problemas RUNT (`flota-runt`) | ¿Qué placas no avanzan por el RUNT y por qué? | Último intento por placa con `capa_fallo = RUNT` | Compañía, Placa, Departamento, Problema (texto amigable), Dato faltante, Intentos RUNT, Última ejecución, Ejecuciones con este problema | Problema, campo faltante |
| E.2 | Liquidaciones de flota (`flota-liquidaciones`) | Estado actual de cada placa de la flota | Último intento por placa + obligaciones | Compañía, Placa, Origen, Departamento, Última ejecución, Resultado (Con deuda, Paz y salvo, Sin obligación, Error), Capa · Error, Vigencias abiertas, Total adeudado, Deuda sin cuantificar (sí/no), Próxima fecha límite del recibo, Ejecuciones | Resultado, capa, origen |
| E.3 | Datos faltantes (`flota-datos-faltantes`) | ¿Qué datos debo corregir y dónde? | Intentos `DATOS_INCOMPLETOS`, clase `CORREGIR_DATOS` y `campo_faltante`, más la cobertura de contactos | Bloque 1 por placa: Placa, Departamento, Dato faltante, Capa, Desde cuándo, Acción sugerida. Bloque 2 por departamento: Departamento, ¿Tiene contacto?, Placas afectadas | Dato faltante |
| E.4 | Dirección aplicada (`flota-contacto`) | ¿Con qué contacto se liquidó cada placa? | Intentos con `origen_*` y `contacto_id` | Compañía, Placa, Departamento, Fecha, Dirección (origen y nombre del contacto), Correo (origen), Teléfono (origen). Solo orígenes y nombres de contacto, nunca los valores | Origen (RUNT, Configuración, Ninguno), contacto |
| E.5 | Estados de pago (`flota-pagos`) | ¿Qué está pagado, pendiente o vencido, y cuánto? | `obligaciones_fiscales` | Compañía, Placa, Vigencia, Departamento, Estado (Pendiente, Pagada, Sin obligación, Indeterminada, Deuda sin cuantificar), Situación (Vencida, Recibo por vencer, Con recibo vigente, Sin fecha límite del portal), Liquidado inicial, Último total, Descuento informado por el portal, Pagado, Fuente del pago (Inferido, Informado por el portal, Registrado a mano), Fecha de pago (o intervalo), Regla de cierre | Estado, situación, vigencia, fuente del pago |
| E.6 | Historial de reprocesos (`flota-reprocesos`) | ¿Qué se reprocesó, quién lo hizo y con qué resultado? | Intentos con disparo `REPROCESO` o `LIQUIDAR_AHORA` | Compañía, Placa, Fecha, Disparo, Usuario, Estado anterior, Resultado, Capa · Error, Duración | Disparo, usuario, resultado |

HU: E10 (E.1 y E.3), E11 (E.2 y E.4), E12 (E.5 y E.6), E13 (FE de los seis) y E14 (exportación).

---

## F. Secuencia de ejecución

### F.1 Prioridad

1. **F0 y F1a:** lo que rompe la validación manual de carga (1a, 1b, 1c) y el saneamiento (S1, S2, S3).
2. **F1b:** ejecuciones inmutables, detalle de la placa con señales, regla del mismo día y «Verificar pago» (2b–2f, 2h, D10, D10.1).
3. **F1c:** pestañas (3a, 3c) y errores por capa con el RUNT visible (3d, 3e, 3f).
4. **F2:** contactos (4a–4d).
5. **F3:** libro mayor y reportes de flota (9, 10).
6. **F4:** gerencial MVP (11).
7. **F5:** simulador y alertas accionables.

### F.2 Migraciones de core-impuestos, en orden (después de `20261210190422_FlotaAjustes`)

| # | Migración | Oleada | HU | Contenido |
|---|---|---|---|---|
| M1 | `CargaMasivaTandas` | 1 | A2, A3 | `cargas_masivas` (`referencia_archivo`, `ultima_fila`, `reclamada_en`, `intentos`; `contenido` admite null); `ux_items_liquidacion_fila` |
| M2 | `EjecucionesCompletas` | 1 | B1 | C.0 con backfill |
| M3 | `VentanaReciboPorVencer` | 2 | B12 | `configuracion_empresa.ventana_recibo_por_vencer_dias` (por defecto 15, CHECK de 1 a 90) |
| M4 | `ClasesErrorContrato` | 3 | C5 | CHECK de `error_clase` con `GESTION_DIRECTA` y `OPERACION` en ítems e intentos |
| M5 | `ContactosPorDepartamento` | 4 | D1 | Tablas y paso de `*Respaldo` a contacto «General»; se borran las columnas `*Respaldo`; FK `intentos.contacto_id` |
| M6 | `AtributosFlota` | 5 | E4 | Columnas en `placas_compania` |
| M7 | `LibroMayor` | 5 | E1 | Obligaciones, pagos y presupuestos (sin calendario, D3=c) |
| M8 | `AlertasYReliquidacion` | 7 | G4 | `notificaciones.liquidacion_id` admite null, `referencia jsonb`; umbrales de alertas y configuración de reliquidación programada en `configuracion_empresa` |
| M9 | `CatalogoTarifas` | 7 | G1 | `tarifas_vigencia` y beneficios por vigencia, sin tramos de descuento |

- **core-diagnostico:** sin migración nueva (B8, B9 y D5 son lógica).
- **Backfills:** lotes de 5 000 filas por transacción, idempotentes. Los de M2 y M7 corren como `BackgroundService` de un solo uso con marca en la base, no dentro de la migración.
- **Pruebas:** M1–M7 sobre una base clonada con `pg-pruebas.ps1 nueva-bd`; antes se regenera `flit_ci_template` (`pg-pruebas.ps1 plantilla`).

### F.3 Oleadas y carriles (máximo 2 .NET y 2 FE: be1, be2, fe1, fe2)

Todas las ranuras salen del HEAD de la rama de la ola. Los contratos (OpenAPI y proto) se fijan al inicio de cada oleada para que los carriles FE trabajen contra mocks.

| Oleada | be1 | be2 | fe1 | fe2 | Secuencial dentro de la oleada |
|---|---|---|---|---|---|
| **1** (F0 + F1a + base de F1b) | A4 → A3 → A2 → A1 (M1) → S1 → S2 → S3 | B1 (M2) → B2 → B4 | A5 (con mock de A4) | — | A4 primero (contrato de A5). B1 antes que B2 |
| **2** (resto de F1b) | B3 → B5 → B11 | B12 (M3) → B8 → B9 | B6 → B7 → B13 | B14 → B10 | B3 antes que B6; B11 antes que B13 |
| Demo PO 1 | Puntos 1, 2 y 7; D9, D9.1, D10 y D10.1 | | | | |
| **3** (F1c) | C1 → C3 | C5 (M4) → C7 | C2 → C4 | C6 → C8 | T1 (ADR) en paralelo, sin carril. C1 antes que C2 |
| Demo PO 2 | Punto 3 | | | | |
| **4** (F2) | D1 (M5) → D2 → D3 | D4 → D8 → D5 | D6 | D7 | D1 antes que D2, D3, D4 y D8. T2 en paralelo |
| Demo PO 3 | Punto 4 | | | | |
| **5** (F3) | E1 (M7) → E2 → E3 → E5 → E8 | E4 (M6) → E10 → E11 → E12 → E14 | E13 | E9 | E1 → E2 → E3 → E12 (E.5). M6 y M7 en la misma oleada: se integra M6 primero |
| **6** (F4) | F1 → F3 → F6 | F4 → F5 | F2 → F7 → F8 | F9 → F10 → F11 | F1 antes que todo el FE (guarda) |
| Demo PO 4 | Puntos 9, 10 y 11 MVP | | | | |
| **7** (F5) | G1 (M9) → G2 → G7 | G4 (M8) → G5 | G3 | G6 → G8 | G1 antes que G2 y G3; M8 se integra antes que M9 |

Notas:
- **Estrictamente secuencial:** M1 → … → M9 en el historial de migraciones. Si dos carriles generan migración en la misma oleada (1, 5 y 7), se integra primero el de número menor y el otro regenera la suya sobre el HEAD integrado antes de su sub-PR.
- No se lanzan la suite completa BE y la FE a la vez (`.claude/rules/pruebas-locales.md` §4).

### F.4 Estrategia de PR (D16, cerrada)

**Hecho medido.** El diff de `b9d1115c9` contra `develop` es de 8 565 líneas: **6 536 son `*.Designer.cs` de EF** y 1 810 son código escrito a mano (más el snapshot y los md).

- La rama `feature/AB-14933-ajustes-flota` es la **rama de integración** de la ola.
- Cada HU entra por un **sub-PR de 800 líneas o menos** a esa rama (excluidos los Designer y el snapshot de EF), con code review y revisión de seguridad por sub-PR.
- El PR #1175 a `develop` lleva una **excepción explícita** al tope de 800 líneas: lista de sub-PR revisados y desglose generado frente a escrito.
- **El #1176 a `staging` ya está en borrador** y sigue así hasta terminar F1 (F1a, F1b y F1c).
- Las migraciones M1 y M2 no se fusionan con FlotaAjustes aunque no estén en `develop`. *No verifiqué si FlotaAjustes ya se aplicó en algún ambiente compartido.*

---

## G. Decisiones cerradas

Las 19 decisiones de este plan están **cerradas** y registradas, con fecha, opción y respuesta literal del usuario, en **`docs/impuestos/decisiones-flota.md`**. Ese archivo manda sobre este plan. Resumen del efecto de cada una:

| # | Opción | Efecto en el plan |
|---|---|---|
| D1 | b | Valor pagado inferido + `lastPayment` + registro manual, rotulado (D.3; E2, E8, E9) |
| D2 | a | Presupuesto por compañía y año con permiso nuevo (F6) |
| D3 | c | **Sin calendario:** se retiran E6 y E7 y la tabla `calendario_departamental`; alertas sobre `dueDate`; simulador sin tramos |
| D4 | a | `/liquidaciones/placas` se fusiona en TODAS y POR PLACA y redirige (C2) |
| D5 | a | Ventana de «recibo por vencer» por compañía, 15 días por defecto (B12, B14) |
| D6 | b (derivada de D3) | El ahorro es el `discounts` del portal, rotulado «descuento informado por el portal» (E5) |
| D7 | b | El contacto solo completa lo que el RUNT no trae; la precedencia de 4a cumple por decisión (D3, D5) |
| D8 | a | Diagnóstico configura contactos; viven en core-impuestos y se escriben y leen por gRPC (D4, D7, D8) |
| D9 | a, precisada | Una fila por placa; el acordeón de ejecuciones va en el **detalle de la placa**, con señales (B6, B11, B13) |
| D9.1 | b | Cinco señales por vigencia más el cambio de propietario; «descuento por vencer» pasa a «recibo por vencer» por D3 (B11, B13) |
| D10 | a | Regla del mismo día de Diagnóstico corregida, con verificación del pago el mismo día (B8) |
| D10.1 | b + manual | Solo omite si la última del día quedó en paz y salvo, sin obligación o en curso; «Verificar pago» manual siempre (B7, B8, B9, B10) |
| D11 | a | El admin de compañía ve toda su compañía (F1) |
| D12 | a | Reprocesar EXITOSO u OMITIDA abre una ejecución `LIQUIDAR_AHORA` (B5) |
| D13 | a | Gerencial como pestaña de `/reportes`; `/gerencial` redirige (F2) |
| D14 | a | RUNT completo para quien ve al propietario, auditado y sin exportación (C7, C8) |
| D15 | a + partición | Excel en streaming de 50 000 filas por archivo, partición automática agrupada bajo un id y descarga conjunta; PDF 1 000 (E14) |
| D16 | a | Rama de integración con sub-PR de 800 líneas o menos; #1176 en borrador (F.4) |
| D17 | a | Reliquidación programada opt-in con frecuencia elegida (G7, G8) |
| D18 | a | Vigencia de más de 5 años que desaparece: INDETERMINADA (E2, B11) |
| D19 | b, precisada | Todo en FLIT - EVOLUTION como hijos del Feature #14933 (H.2) |

---

## H. Riesgos, mitigaciones y work items

### H.1 Riesgos

| # | Riesgo | Impacto | Mitigación |
|---|---|---|---|
| R1 | **G-12 sin resolver** (ADR-0098): `consultas_runt` no pasa de DEV, y con ella 3e y la proyección de atributos E4 | 3e y la composición por energía y antigüedad bloqueadas en QA y PDN | Escalar G-12 al PO y a Security al inicio de la oleada 1. C8 y E4 llevan bandera de configuración para apagarse en QA y PDN |
| R2 | Exposición de PII al mostrar el RUNT completo y al comparar propietarios | Ley 1581 | T1, permiso (D14), auditoría de lectura, sin exportación; la comparación de propietarios (B11) se hace en el servidor y solo devuelve un booleano; revisión de `security-agent` |
| R3 | `lastPayment` solo en 3 de 14 adaptadores; `discounts` suma conceptos; sin `discounts` en Bogotá ni `dueDate` en 4 departamentos | Pago mayormente inferido; descuento y alertas sin dato en esos departamentos | Fuente rotulada en cada KPI y «Sin dato del portal» explícito; importación de pagos (E8) y reliquidación programada (G7). Pedir al equipo del scraper más cobertura (fuera de este repo) |
| R4 | Escala: 35 000 placas × N vigencias × N compañías en la vista global | Pantallas lentas | Obligaciones materializadas e indexadas, agregados en SQL, paginación de 100 como máximo, `LATERAL` para el último intento. Medición con 100 000 placas en DEV antes de la demo 4 |
| R5 | Backfill de M2 y M7 sobre tablas grandes | Despliegue largo o bloqueos | Backfill en segundo plano por lotes de 5 000, idempotente y con marca de avance |
| R6 | Auditoría de la vista global: una fila por compañía en cada petición | Crecimiento de `lecturas_backoffice` | Medirlo; si molesta, auditar una vez por sesión y recurso (cambio aparte, con decisión) |
| R7 | Cupo del scraper con «Liquidar ahora» masivo, «Verificar pago» (D10.1) y reliquidación programada | Colas largas y costo | Tope de 5 000 por petición, despachador por cupo existente, G7 opt-in. Costo de D10.1 aceptado por el usuario |
| R8 | Catálogo de tarifas del simulador incorrecto | Proyección errada | Campo de fuente obligatorio, validación del área tributaria y simulador rotulado como estimación |
| R9 | `RegistroManifiesto` podría no agregar los permisos nuevos a los roles ya sembrados | El admin de compañía no ve Gerencial | Verificarlo en F1; si hace falta, backfill de permisos |
| R10 | Aislamiento de la regla del mismo día en Diagnóstico (filtro de tenant en el worker no verificado) | Que una compañía omita la consulta de otra | Test de aislamiento en B8 antes de mergear |
| R11 | Trabajo en paralelo del usuario o de Cursor sobre la rama | Conflictos | Ranuras fijas, rama de la ola y oleadas cortas con integración diaria |
| R12 | Rechazo de la excepción al tope de 800 líneas en #1175 | Merge bloqueado | Sub-PR revisados y excepción documentada (D16) |
| R13 | Consultas que no generan aviso (CONTRATO §3.5: `solver_unavailable` reencolado, cierre manual en la base) | Ejecuciones «En curso» indefinidas en el detalle de la placa | Verificar que `TrabajadorConciliacion` consulta `GET /api/v1/consultas/{id}` al vencer un tiempo máximo; si no, se reporta como hallazgo aparte (no está en este plan) |
| R14 | Feature #14933 con 69 HU hijas (D19) frente a la regla FLIT de 8 HU por Feature | El tablero y el DoD-Feature quedan difíciles de seguir | Ver H.4, contradicción 1. Se agrupan con la etiqueta de grupo de H.2 |

### H.2 Work items listos para registrar (no creados)

**Dónde:** FLIT - EVOLUTION, todos como **hijos del Feature #14933** (Active), D19. **Sprint:** el siguiente al activo. **Responsable:** un humano. **Tag `DOR`:** solo al cumplir el DoR (incluye que su decisión esté en `decisiones-flota.md`). **AC:** Anexo I. **Título:** convención FLIT `[BACKEND] – Módulo – Verbo + sustantivo` o `[FRONTEND] – …`; las HU de esquema llevan `[BACKEND]` con `database-agent` como agente recomendado (FLIT no tiene el prefijo `[DATABASE]`: el DoR-US admite solo `[BACKEND]` y `[FRONTEND]`). Las tareas de ADR se registran como **Task** hija de #14933, a cargo de `architecture-agent`, y el ADR queda en Propuesto.

**Etiqueta de grupo** (para filtrar en el tablero, en lugar de Features por grupo): FA carga, FB ejecuciones, FC pestañas y errores, FD contactos, FE libro y reportes, FF gerencial, FG proyección y alertas, F0 saneamiento.

| ID | Título | Grupo | Fase | SP | Depende de | Agente |
|---|---|---|---|---|---|---|
| S1 | [BACKEND] – Impuestos – Dar de alta placas concurrentes sin error 23505 | F0 | F0 | 2 | — | backend-agent |
| S2 | [BACKEND] – Impuestos – Publicar OpenAPI 1.4.0, ordenar el registro del procesador y reescribir el plan de la rama | F0 | F0 | 3 | — | backend-agent |
| S3 | [BACKEND] – Impuestos – Crear el arnés de pruebas de flota | F0 | F0 | 3 | — | backend-agent |
| A1 | [BACKEND] – Impuestos – Fijar topes técnicos coherentes de filas y placas en la carga | FA | F1a | 2 | — | backend-agent |
| A2 | [BACKEND] – Impuestos – Guardar la carga masiva por tandas con avance y reanudación | FA | F1a | 5 | A3 | backend-agent |
| A3 | [BACKEND] – Impuestos – Guardar el archivo de carga masiva en el almacén de archivos | FA | F1a | 3 | — | database-agent |
| A4 | [BACKEND] – Impuestos – Exponer el estado del trabajo de carga para la UI | FA | F1a | 2 | — | backend-agent |
| A5 | [FRONTEND] – Impuestos – Cargar lotes de forma asíncrona con progreso en el detalle del lote | FA | F1a | 3 | A4 | frontend-agent |
| B1 | [BACKEND] – Impuestos – Registrar ejecuciones completas e inmutables (esquema y backfill) | FB | F1b | 5 | — | database-agent |
| B2 | [BACKEND] – Impuestos – Aplicar resultados y reprocesar sin sobrescribir ejecuciones | FB | F1b | 5 | B1 | backend-agent |
| B3 | [BACKEND] – Impuestos – Listar las ejecuciones de una placa por fecha de ejecución | FB | F1b | 3 | B1 | backend-agent |
| B4 | [BACKEND] – Impuestos – Aplicar la regla del mismo día por fecha de ejecución y ejecuciones en curso | FB | F1b | 3 | B1 | backend-agent |
| B5 | [BACKEND] – Impuestos – Liquidar ahora por placa y unificar el reproceso masivo | FB | F1b | 3 | B1, B2 | backend-agent |
| B6 | [FRONTEND] – Impuestos – Mostrar el detalle de la placa con ejecuciones en acordeones | FB | F1b | 5 | B3 | frontend-agent |
| B7 | [FRONTEND] – Impuestos – Agregar «Liquidar ahora» y «Verificar pago» en filas y detalle | FB | F1b | 2 | B5, B6 | frontend-agent |
| B8 | [BACKEND] – Diagnóstico – Corregir la regla del mismo día del impuesto (zona, resultado y aislamiento) | FB | F1b | 3 | — | backend-agent |
| B9 | [BACKEND] – Diagnóstico – Verificar el pago del impuesto a pedido, sin regla del mismo día | FB | F1b | 3 | B8 | backend-agent |
| B10 | [FRONTEND] – Diagnóstico – Agregar «Verificar pago» y consultas de impuesto en acordeones al detalle | FB | F1b | 3 | B9 | frontend-agent |
| B11 | [BACKEND] – Impuestos – Calcular las señales de la placa (cambio de propietario y alertas de deuda) | FB | F1b | 5 | B3, B12 | backend-agent |
| B12 | [BACKEND] – Impuestos – Configurar la ventana de recibo por vencer por compañía | FB | F1b | 2 | — | database-agent |
| B13 | [FRONTEND] – Impuestos – Señalizar alertas de deuda y cambio de propietario en el detalle de la placa | FB | F1b | 3 | B6, B11 | frontend-agent |
| B14 | [FRONTEND] – Impuestos – Editar los días de aviso de recibo por vencer en Configuración | FB | F1b | 1 | B12 | frontend-agent |
| C1 | [BACKEND] – Impuestos – Listar placas por última ejecución con filtros, en SQL | FC | F1c | 5 | B1, B11 | backend-agent |
| C2 | [FRONTEND] – Impuestos – Convertir TODAS y POR PLACA en vistas por placa y fusionar la vista de placas | FC | F1c | 5 | C1, B6 | frontend-agent |
| C3 | [BACKEND] – Impuestos – Calcular la capa del fallo y exponer el error por capa en todos los DTO | FC | F1c | 2 | B1 | backend-agent |
| C4 | [FRONTEND] – Impuestos – Mostrar capa y error amigable en grid, lote y detalle de la placa | FC | F1c | 3 | C1, C3 | frontend-agent |
| C5 | [BACKEND] – Impuestos – Alinear la clasificación de errores al contrato del scraper y tratar «sin obligación» | FC | F1c | 3 | C3 | backend-agent |
| C6 | [FRONTEND] – Impuestos – Agregar los textos de los códigos del contrato y de «Sin obligación» | FC | F1c | 2 | C5 (contrato fijado en este plan) | frontend-agent |
| C7 | [BACKEND] – Impuestos – Exponer la respuesta RUNT completa con rastro y auditoría de lectura | FC | F1c | 2 | — | backend-agent |
| C8 | [FRONTEND] – Impuestos – Ver la respuesta RUNT completa | FC | F1c | 5 | C7, B6, T1 | frontend-agent |
| T1 | Tarea – Arquitectura – Enmendar ADR-0098 (visualización del RUNT y atributos de flota), en Propuesto | FC | F1c | 2 | — | architecture-agent |
| D1 | [BACKEND] – Impuestos – Crear el esquema de contactos por departamento con unicidad | FD | F2 | 3 | — | database-agent |
| D2 | [BACKEND] – Impuestos – Exponer la API de contactos y su cobertura por departamento | FD | F2 | 5 | D1 | backend-agent |
| D3 | [BACKEND] – Impuestos – Completar con el contacto del departamento lo que el RUNT no trae | FD | F2 | 3 | D1, B1 | backend-agent |
| D4 | [BACKEND] – Impuestos – Resolver el contacto de liquidación por gRPC | FD | F2 | 3 | D1 | backend-agent |
| D5 | [BACKEND] – Diagnóstico – Completar el contacto del impuesto con la configuración de la compañía | FD | F2 | 5 | D4 | backend-agent |
| D6 | [FRONTEND] – Impuestos – Configurar contactos dinámicos por departamento | FD | F2 | 5 | D2 | frontend-agent |
| D7 | [FRONTEND] – Diagnóstico – Configurar contactos de impuesto desde Diagnóstico | FD | F2 | 3 | D8 | frontend-agent |
| D8 | [BACKEND] – Impuestos y Diagnóstico – Administrar contactos por gRPC y exponerlos en el BFF de Diagnóstico | FD | F2 | 5 | D1, D2 | backend-agent |
| T2 | Tarea – Arquitectura – Enmendar ADR-0075 C3-bis (PII en los rpc de contactos), en Propuesto | FD | F2 | 1 | — | architecture-agent |
| E1 | [BACKEND] – Impuestos – Crear el esquema del libro mayor (obligaciones, pagos y presupuesto) | FE | F3 | 3 | B1 | database-agent |
| E2 | [BACKEND] – Impuestos – Conciliar obligaciones por vigencia según el contrato del scraper | FE | F3 | 5 | E1, B11 | backend-agent |
| E3 | [BACKEND] – Impuestos – Proyectar obligaciones al aplicar resultados y hacer el backfill | FE | F3 | 5 | E2, B2 | backend-agent |
| E4 | [BACKEND] – Impuestos – Proyectar atributos de flota desde el RUNT y el resultado | FE | F3 | 5 | B1, T1 | backend-agent |
| E5 | [BACKEND] – Impuestos – Calcular el descuento informado por el portal y el sobrecosto por mora | FE | F3 | 2 | E3 | backend-agent |
| E8 | [BACKEND] – Impuestos – Registrar e importar pagos de obligaciones | FE | F3 | 5 | E3 | backend-agent |
| E9 | [FRONTEND] – Impuestos – Registrar e importar pagos | FE | F3 | 3 | E8 | frontend-agent |
| E10 | [BACKEND] – Impuestos – Generar los reportes «Problemas RUNT» y «Datos faltantes» | FE | F3 | 5 | C3, D2 | backend-agent |
| E11 | [BACKEND] – Impuestos – Generar los reportes «Liquidaciones de flota» y «Dirección aplicada» | FE | F3 | 5 | C1, D3, E3 | backend-agent |
| E12 | [BACKEND] – Impuestos – Generar los reportes «Estados de pago» e «Historial de reprocesos» | FE | F3 | 5 | E3, E5, B12 | backend-agent |
| E13 | [FRONTEND] – Impuestos – Agregar el grupo de pestañas «Flota» en Reportes | FE | F3 | 5 | E10, E11, E12 | frontend-agent |
| E14 | [BACKEND] – Impuestos – Exportar reportes de flota a Excel en streaming con partición automática | FE | F3 | 5 | E10 | backend-agent |
| F1 | [BACKEND] – Impuestos – Crear el permiso gerencial y la vista global multicompañía | FF | F4 | 3 | E3 | backend-agent |
| F2 | [FRONTEND] – Impuestos – Agregar la pestaña Gerencial en Reportes con guarda y selector | FF | F4 | 3 | F1 | frontend-agent |
| F3 | [BACKEND] – Impuestos – Calcular KPIs, cascada presupuestal y serie mensual | FF | F4 | 5 | F1, E5, F6 | backend-agent |
| F4 | [BACKEND] – Impuestos – Calcular descuento informado por departamento, recibos por vencer y composición de flota | FF | F4 | 5 | F1, E4, E5 | backend-agent |
| F5 | [BACKEND] – Impuestos – Auditar placa a placa y exportar las vistas gerenciales | FF | F4 | 5 | F1, E14 | backend-agent |
| F6 | [BACKEND] – Impuestos – Editar el presupuesto anual por compañía | FF | F4 | 2 | E1, F1 | backend-agent |
| F7 | [FRONTEND] – Impuestos – Mostrar la vista Resumen y presupuesto | FF | F4 | 5 | F2, F3 | frontend-agent |
| F8 | [FRONTEND] – Impuestos – Mostrar la vista Descuento informado y recibos por vencer | FF | F4 | 3 | F2, F4 | frontend-agent |
| F9 | [FRONTEND] – Impuestos – Mostrar la vista Composición de flota | FF | F4 | 3 | F2, F4 | frontend-agent |
| F10 | [FRONTEND] – Impuestos – Mostrar la vista Auditoría con drill-down al detalle de la placa | FF | F4 | 5 | F2, F5, B6 | frontend-agent |
| F11 | [FRONTEND] – Impuestos – Aplicar filtros globales y exportar las vistas gerenciales | FF | F4 | 3 | F7, F8, F9, F10 | frontend-agent |
| G1 | [BACKEND] – Impuestos – Administrar el catálogo de tarifas y beneficios por vigencia | FG | F5 | 3 | — | database-agent |
| G2 | [BACKEND] – Impuestos – Proyectar el impuesto del año siguiente con escenarios | FG | F5 | 5 | G1, E4 | backend-agent |
| G3 | [FRONTEND] – Impuestos – Simular el presupuesto del año siguiente | FG | F5 | 5 | G2, F2 | frontend-agent |
| G4 | [BACKEND] – Impuestos – Filtrar alertas por ventana de tiempo con umbral configurable y paginación | FG | F5 | 3 | B1 | backend-agent |
| G5 | [BACKEND] – Impuestos – Avisar recibos por vencer en la campana y por correo semanal | FG | F5 | 5 | G4, E3, B12 | backend-agent |
| G6 | [FRONTEND] – Impuestos – Mostrar alertas accionables con guarda propia | FG | F5 | 3 | G4, G5 | frontend-agent |
| G7 | [BACKEND] – Impuestos – Reliquidar automáticamente después del vencimiento (opt-in) | FG | F5 | 5 | E3, G4 | backend-agent |
| G8 | [FRONTEND] – Impuestos – Configurar alertas y reliquidación programada | FG | F5 | 3 | G4, G7 | frontend-agent |

**Conteo de la tabla:** 71 filas = 69 HU + 2 tareas. SP: F0 8 · F1a 15 · F1b 46 · F1c 29 · F2 33 · F3 53 · F4 42 · F5 32 · **total 258**. Ninguna HU pasa de 8 SP. Como etiquetas, los grupos no tienen tope; si se volvieran Features (H.4, contradicción 1), FB (14 HU, 46 SP), FE (12 HU, 53 SP) y FF (11 HU, 42 SP) pasarían el tope de 8 HU y 40 SP y habría que partirlos.

### H.3 Historias retiradas o cambiadas por las decisiones

| ID anterior | Qué pasa | Por qué |
|---|---|---|
| E6 [BACKEND] Calendario departamental de descuentos (3 SP) | **Retirada** | D3=c |
| E7 [FRONTEND] Administración del calendario (3 SP) | **Retirada** | D3=c |
| E5 Cálculo de ahorro capturado, perdido y mora (3 SP) | Pasa a «descuento informado y sobrecosto», 2 SP | D3=c, D6=b |
| G1 Catálogo de tarifas, tramos y beneficios (5 SP) | Sin tramos, 3 SP | D3=c |
| G5 Alertas de descuento por vencer (5 SP) | Pasa a recibos por vencer sobre `dueDate` | D3=c, D5=a |
| F8 Vista Ahorro por pronto pago y calendario (5 SP) | Pasa a descuento informado y recibos por vencer, 3 SP | D3=c, D6=b |
| D3 y D5 (precedencia «el contacto reemplaza al RUNT») | Se quita el cambio de precedencia; aplican la regla D7=b. No había una HU dedicada solo a la precedencia | D7=b |
| B6 (panel lateral del historial) | Pasa al detalle de la placa | D9 |
| B8 (2 SP) | 3 SP: agrega la regla por resultado de la última consulta | D10.1 |
| C6 (1 SP) | 2 SP: más textos por el contrato | CONTRATO §6 |
| E14 (3 SP) | 5 SP: partición automática y `.zip` | D15 |
| Tarea ADR-0098 (sin ID) | T1 | Trazabilidad |
| Enmienda ADR-0075 (sin HU) | T2 | D8=a agrega un rpc de escritura |
| Nuevas | B9, B10, B11, B12, B13, B14, D8, G8 | D9.1, D5, D10.1, D8; G8 cumple «ningún endpoint sin consumidor» para G4 y G7 |

### H.4 Contradicciones detectadas (no resueltas; las decide el usuario)

1. **D19 frente a la regla de 8 HU por Feature.** D19 pide registrar las 69 HU como hijas del Feature #14933. La regla innegociable del tech lead dice «nunca más de 8 HU hijas de un Feature; proponer partirlo». Este plan sigue D19 y agrupa con etiquetas; no crea Features.
2. **D10.1 «registra el pago según D1» en Diagnóstico.** El libro mayor (D1) vive en core-impuestos y lo alimentan las ejecuciones de Impuestos. Las consultas de Diagnóstico pasan por core-consultas y no llegan ahí. El plan muestra en Diagnóstico el rótulo «Pasó a paz y salvo» (B10), pero **no** registra ese pago en el libro mayor.
3. **Regla del mismo día distinta en Impuestos y en Diagnóstico.** D10.1 (Diagnóstico) solo omite si la última del día quedó en paz y salvo, sin obligación o en curso. En Impuestos (2c del PDF, B4) se omite también una placa ya liquidada **con deuda** ese día. El plan aplica D10.1 solo a Diagnóstico, como dice D10. En Impuestos la verificación del mismo día se hace con «Verificar pago» manual (B7).
4. **D9.1 en `decisiones-flota.md` aún dice «descuento por vencer»** y «cuando el portal lo informe» para el coactivo, mientras D3 la convierte en «recibo por vencer» y el contrato no trae campo de coactivo. El plan aplica la conversión de D3 y deriva el coactivo de los warnings.
5. **D15 «el mismo id del lote»:** los reportes de flota no son de un lote de carga. El plan agrupa las partes bajo un **id de exportación** y nombra el `.zip` con él. Si «lote» significaba el lote de carga, hace falta un filtro por lote en los reportes, que el plan no incluye.
6. **CONTRATO §9.3 recomienda un calendario por departamento** para alertas de descuento y proyección del ahorro; D3=c lo descarta con las consecuencias aceptadas. No es un conflicto entre decisiones, pero el contrato y la decisión dicen cosas distintas.

---

### Notas de verificación (lo que no pude comprobar)

- Si `LectorXlsx` lee en streaming (1a).
- La clasificación PII de las columnas `*Respaldo` de FlotaAjustes (4a).
- Si el worker de `PublicadorCeldas` en Diagnóstico tiene fijada la empresa en el filtro global (2c, R10).
- Si `RegistroManifiesto` propaga permisos nuevos a los roles ya sembrados (11b, R9).
- Si core-impuestos admite contactos de una compañía que solo tiene Diagnóstico (filtro de tenant y aprovisionamiento) (4b, D8).
- Si `TrabajadorConciliacion` cubre las consultas sin aviso de CONTRATO §3.5 (R13).
- Si `AplicadorResultado` ya descarta avisos con `attempt` menor (B.2.9).
- Si la migración FlotaAjustes se aplicó en algún ambiente compartido (F.4).
- Supuestos a confirmar en la demo: `.zip` nombrado con el id (D15) y el rango de 1 a 90 días de la ventana (D5 fija el valor por defecto, no el rango).

No compilé ni corrí pruebas; lo citado se leyó en `b9d1115c9`, en el commit `ecad0c1` del scraper y en CONTRATO.

---

## Anexo I. Criterios de aceptación por historia (Gherkin)

Convenciones: placas, compañías y contactos son ficticios. Fechas en America/Bogota. **(técnico)** marca los AC que no se verifican en pantalla. Cada HU trae al menos un escenario positivo y uno negativo.

### F0 · Saneamiento

**S1 · Alta concurrente de placas**
```gherkin
Escenario: dos cargas simultáneas con la misma placa nueva
  Dado una compañía sin la placa ABC123
  Cuando se procesan a la vez dos lotes que traen ABC123
  Entonces los dos lotes terminan sin error
  Y en el detalle de cada lote ABC123 aparece con su estado
  Y la compañía tiene una sola placa ABC123 (técnico)
Escenario: placa ya existente (técnico)
  Dado ABC123 ya registrada en la compañía
  Cuando un lote la trae de nuevo
  Entonces no se crea otra placa y el ítem queda enlazado a la existente
```

**S2 · OpenAPI, registro del procesador y plan de la rama**
```gherkin
Escenario: contrato publicado (técnico)
  Cuando se corre el test de contrato OpenAPI
  Entonces impuestos.v1.yaml es 1.4.0 e incluye /liquidaciones/placas, /reprocesos, /masiva/trabajos y …/runt
  Y /gerencial/vigencias y /gerencial/resumen están marcadas deprecated
Escenario: ruta sin documentar (técnico)
  Dado un endpoint mapeado que no está en el yaml
  Entonces el test de contrato falla con el nombre de la ruta
Escenario: plan de la rama (técnico)
  Entonces docs/impuestos/ajustes-flota-liquidacion.md enlaza la matriz de cambios y no afirma topes que el código no tiene
```

**S3 · Arnés de pruebas de flota**
```gherkin
Escenario: arnés disponible (técnico)
  Dado la BD de pruebas 5433
  Cuando un test usa EntornoFlota
  Entonces obtiene una compañía, un lote, ítems e intentos sembrados en un tenant propio
Escenario: aislamiento entre tests (técnico)
  Cuando dos tests con EntornoFlota corren en paralelo
  Entonces ninguno ve datos del tenant del otro
```

### F1a · Carga masiva asíncrona

**A1 · Topes técnicos**
```gherkin
Escenario: carga de 35.000 placas sin tope de compañía
  Dado una compañía con «Máximo de placas por lote» vacío
  Cuando cargo un .xlsx con 35.000 placas válidas y 2.000 filas vacías
  Entonces la vista previa muestra «35.000 placas válidas»
  Y puedo confirmar la carga
Escenario: archivo por encima del tope técnico
  Cuando cargo un .xlsx con 150.001 filas
  Entonces veo «El archivo pasa de 150.000 filas. Pártelo en varios archivos.»
```

**A2 · Carga por tandas**
```gherkin
Escenario: avance visible por tandas
  Dado una carga de 35.000 placas en proceso
  Cuando abro el detalle del lote
  Entonces el contador «Cargando placas» aumenta de a 1.000
  Y las primeras placas ya muestran «En cola» o «Consultando RUNT» antes de que termine la carga
Escenario: reanudación (técnico)
  Dado que el servicio se reinicia con la carga en 12.000
  Entonces la carga continúa desde la fila 12.001 sin duplicar ítems
Escenario: tanda repetida (técnico)
  Cuando la misma tanda se procesa dos veces
  Entonces el lote tiene un ítem por fila
```

**A3 · Archivo en el almacén**
```gherkin
Escenario: trabajo nuevo (técnico)
  Cuando confirmo una carga
  Entonces cargas_masivas.contenido queda null y el archivo está en el almacén
  Y al quedar LISTA el archivo se borra del almacén
Escenario: trabajo en error (técnico)
  Dado un trabajo que terminó en ERROR
  Entonces el archivo se conserva 7 días y luego se borra
```

**A4 · Estado del trabajo de carga**
```gherkin
Escenario: progreso del trabajo (técnico)
  Dado un trabajo PROCESANDO con 12.000 de 35.000
  Cuando consulto GET /liquidaciones/masiva/trabajos/{id}
  Entonces recibo estado PROCESANDO, procesadas 12000, total 35000 y el liquidacionId
Escenario: error con mensaje amigable (técnico)
  Dado un trabajo en ERROR por un archivo ilegible
  Entonces mensajeAmigable es un texto en español del mapa de códigos y no el nombre de una excepción
Escenario: trabajo de otra compañía (técnico)
  Cuando pido el estado de un trabajo de otra compañía
  Entonces recibo 404
```

**A5 · Carga asíncrona en la UI**
```gherkin
Escenario: la UI no espera el procesamiento
  Dado que confirmo una carga de 35.000 placas
  Cuando pulso «Liquidar»
  Entonces en menos de 3 segundos estoy en el detalle del lote
  Y veo una barra «Cargando placas» que avanza hasta 35.000
Escenario: error de procesamiento
  Dado que el trabajo terminó en ERROR
  Entonces veo el mensaje del error en español y el botón «Reintentar carga»
```

### F1b · Ejecuciones, detalle de la placa y regla del mismo día

**B1 · Ejecuciones completas (esquema y backfill)**
```gherkin
Escenario: backfill de la migración M2 (técnico)
  Dado ítems existentes con su resultado y sus vigencias
  Cuando se aplica M2 y corre el backfill
  Entonces cada ítem tiene un intento abierto con su resultado, sus vigencias con intento_numero y disparo EXPRESS si el lote es individual
Escenario: intento cerrado inmutable (técnico)
  Dado un intento cerrado
  Cuando el código intenta modificar su resultado o sus vigencias
  Entonces la operación se rechaza y el test de inmutabilidad lo detecta
```

**B2 · Aplicar y reprocesar sin sobrescribir**
```gherkin
Escenario: un reproceso no borra la ejecución anterior
  Dado la placa ABC123 con una ejecución exitosa con 2 vigencias
  Cuando la reproceso y la nueva ejecución termina en paz y salvo
  Entonces el detalle de ABC123 muestra 2 ejecuciones
  Y la anterior conserva sus 2 vigencias, sus recibos y su total
Escenario: manda el mayor attempt (técnico)
  Dado una ejecución con el aviso de attempt 2 ya aplicado
  Cuando llega tarde el aviso de attempt 1 de la misma consulta
  Entonces se descarta y la ejecución conserva el resultado del attempt 2
Escenario: un failed no cambia vigencias (técnico)
  Dado una ejecución abierta con vigencias de un resultado partial
  Cuando llega un aviso failed posterior de la misma consulta
  Entonces la ejecución queda en error y sus vigencias no cambian
Escenario: partial usa los montos (técnico)
  Cuando llega un aviso partial con con_deuda y un PDF fallido
  Entonces la ejecución guarda los montos de las vigencias y el aviso del PDF
```

**B3 · Ejecuciones de una placa**
```gherkin
Escenario: orden del historial (técnico)
  Dado ABC123 ejecutada el 01/12 y el 05/12, y la del 01/12 actualizada por un resultado tardío el 06/12
  Cuando consulto GET /liquidaciones/placas/ABC123/ejecuciones
  Entonces la ejecución del 05/12 viene primero
Escenario: paginación y nulos (técnico)
  Dado ABC123 con 25 ejecuciones
  Entonces la primera página trae 20 y la segunda 5
  Y un concepto sin dato del portal viaja como null, no como 0
Escenario: placa de otra compañía (técnico)
  Cuando consulto las ejecuciones de una placa de otra compañía
  Entonces recibo 404 y ningún dato
```

**B4 · Regla del mismo día en Impuestos**
```gherkin
Escenario: dos cargas seguidas el mismo día
  Dado que cargo un lote con ABC123 a las 09:00 y sigue «Consultando RUNT»
  Cuando cargo otro lote con ABC123 a las 09:05
  Entonces en el segundo lote ABC123 aparece «Omitida: ya hay una liquidación en curso de esta placa hoy»
Escenario: la de hoy falló
  Dado que la liquidación de ABC123 de las 09:00 terminó en error
  Cuando la cargo de nuevo a las 10:00
  Entonces ABC123 se liquida en el segundo lote
Escenario: cambio de día (técnico)
  Dado una ejecución exitosa de ABC123 a las 23:59 del 10/12
  Cuando la cargo a las 00:01 del 11/12
  Entonces se liquida
Escenario: la manual no se omite
  Cuando liquido ABC123 con «Liquidar ahora» a las 09:10
  Entonces se crea una ejecución nueva
```

**B5 · Liquidar ahora y reproceso unificado**
```gherkin
Escenario: liquidar de nuevo una placa exitosa
  Dado ABC123 con su última ejecución exitosa de hace 10 minutos
  Cuando pulso «Liquidar ahora» en su fila
  Entonces veo «Liquidación iniciada» y el detalle de ABC123 muestra una ejecución nueva «En curso»
  Y la ejecución anterior sigue intacta
Escenario: reproceso masivo con placas exitosas y fallidas
  Cuando selecciono 3 placas (1 exitosa, 2 con error) y pulso «Reprocesar selección»
  Entonces veo «3 placas enviadas a reproceso» y ninguna rechazada
Escenario: tope por petición
  Cuando envío a reproceso 5.001 placas
  Entonces veo «Puedes reprocesar hasta 5.000 placas por vez»
```

**B6 · Detalle de la placa con acordeones**
```gherkin
Escenario: marcas por resultado
  Dado ABC123 con una ejecución exitosa, una con error y una en curso
  Cuando pulso ABC123 en TODAS
  Entonces se abre el detalle de la placa con 3 acordeones marcados «Exitosa» (verde), «Fallida» (roja) y «En curso» (azul)
  Y solo el más reciente está expandido
Escenario: contenido completo
  Cuando expando una ejecución exitosa
  Entonces veo sus vigencias con montos, sus recibos descargables, el origen de la dirección y quién la ejecutó
  Y un concepto sin dato del portal se ve como «Sin dato», no como $0
Escenario: placa de otra compañía
  Cuando abro /liquidaciones/placas/ZZZ999 y la placa no es de mi compañía
  Entonces veo «No encontramos esta placa en tu compañía»
```

**B7 · Liquidar ahora y Verificar pago**
```gherkin
Escenario: verificar el pago el mismo día
  Dado ABC123 con su última ejecución de hoy con deuda
  Cuando abro su detalle
  Entonces veo el botón «Verificar pago»
  Y al pulsarlo aparece una ejecución nueva «En curso» en el acordeón
  Y cuando termina en paz y salvo su marca es «Exitosa» con el resultado «Paz y salvo»
Escenario: placa sin deuda
  Dado ABC123 con su última ejecución en paz y salvo
  Entonces el botón del detalle dice «Liquidar ahora»
Escenario: sin permiso de liquidar
  Dado un usuario sin permiso de liquidar
  Entonces no ve «Liquidar ahora» ni «Verificar pago»
```

**B8 · Diagnóstico: regla del mismo día**
```gherkin
Escenario: la última del día quedó con deuda
  Dado una consulta de impuesto de ABC123 hoy a las 08:00 que quedó con deuda
  Cuando un diagnóstico vuelve a pedir el impuesto de ABC123 a las 15:00
  Entonces se consulta el portal de nuevo y el detalle de la celda muestra la consulta de las 15:00
Escenario: la última del día quedó en paz y salvo
  Dado una consulta de ABC123 hoy que quedó en paz y salvo
  Cuando otro diagnóstico la pide hoy
  Entonces no se reenvía y la celda dice «Ya consultado hoy: paz y salvo»
Escenario: en curso o sin obligación (técnico)
  Dado una consulta de ABC123 de hoy en curso o con resultado sin obligación
  Entonces el envío automático se omite
Escenario: aislamiento entre compañías (técnico)
  Dado que la compañía A consultó ABC123 hoy en paz y salvo
  Cuando la compañía B pide ABC123
  Entonces la consulta de B se envía
Escenario: corte de día (técnico)
  Dado una consulta en paz y salvo a las 23:59 del 10/12
  Cuando se pide a las 00:01 del 11/12
  Entonces se envía
```

**B9 · Diagnóstico: verificar el pago a pedido**
```gherkin
Escenario: verificación manual que ignora la regla (técnico)
  Dado una consulta de ABC123 de hoy en paz y salvo
  Cuando se invoca «Verificar pago» de la celda de impuesto
  Entonces se publica una consulta nueva y queda como un intento nuevo de la celda
Escenario: sin permiso (técnico)
  Dado un usuario sin permiso de consultar en Diagnóstico
  Cuando invoca «Verificar pago»
  Entonces recibe 403
Escenario: celda de otra compañía (técnico)
  Cuando se invoca sobre una celda de otra compañía
  Entonces recibe 404
```

**B10 · Diagnóstico: Verificar pago en el detalle**
```gherkin
Escenario: verificar y ver el cambio
  Dado el detalle de la celda de impuesto de ABC123 con una consulta de hoy con deuda
  Cuando pulso «Verificar pago»
  Entonces aparece una consulta nueva «En curso» en la lista de consultas de impuesto
  Y cuando termina en paz y salvo veo el rótulo «Pasó a paz y salvo» entre las dos consultas
Escenario: cada consulta en su acordeón
  Dado ABC123 con 3 consultas de impuesto
  Entonces veo 3 acordeones con su fecha, su marca de resultado y su total
Escenario: sin permiso
  Dado un usuario sin permiso de consultar
  Entonces no ve «Verificar pago»
```

**B11 · Señales de la placa**
```gherkin
Escenario: vencida y recibo por vencer (técnico)
  Dado hoy 10/12/2026 y una ventana de 15 días
  Y una ejecución exitosa de ABC123 con 2025 (fecha límite 30/11/2026) y 2026 (fecha límite 20/12/2026)
  Cuando consulto sus ejecuciones
  Entonces 2025 trae la señal VENCIDA y 2026 la señal RECIBO_POR_VENCER con 10 días
Escenario: sin fecha límite del portal (técnico)
  Dado una ejecución de una placa del Meta sin dueDate
  Entonces sus vigencias no traen VENCIDA ni RECIBO_POR_VENCER y traen SIN_FECHA_LIMITE
Escenario: deuda que cambió y nulos (técnico)
  Dado 2026 con total 884.000 en la ejecución anterior y 910.000 en la actual
  Entonces 2026 trae DEUDA_CAMBIO
  Y si uno de los dos totales es null no trae DEUDA_CAMBIO
Escenario: indeterminada (técnico)
  Dado 2019 en la ejecución anterior con deuda y ausente en la actual de 2026, que trae deuda de 2026
  Entonces 2019 trae INDETERMINADA con «prescripción probable»
Escenario: cobro coactivo (técnico)
  Dado una ejecución con el warning period_not_liquidable en 2024
  Entonces 2024 trae COACTIVO_O_EMBARGO con «Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago»
  Y una ejecución de Valle con receipt_other_holder en 2023 trae COACTIVO_O_EMBARGO y CAMBIO_PROPIETARIO
Escenario: cambio de propietario sin PII (técnico)
  Dado dos ejecuciones consecutivas con propietarios distintos
  Entonces la más reciente trae CAMBIO_PROPIETARIO = true
  Y la respuesta no trae documento ni nombre de ningún propietario
```

**B12 · Ventana de recibo por vencer**
```gherkin
Escenario: valor por defecto (técnico)
  Dado una compañía sin configurar la ventana
  Cuando consulto su configuración operativa
  Entonces ventanaReciboPorVencerDias es 15
Escenario: valor fuera de rango (técnico)
  Cuando guardo 0 o 91
  Entonces recibo 400 «La ventana debe estar entre 1 y 90 días»
Escenario: aislamiento (técnico)
  Cuando la compañía A guarda 30
  Entonces la ventana de la compañía B sigue en 15
```

**B13 · Señales en el detalle de la placa**
```gherkin
Escenario: alertas por vigencia
  Dado ABC123 con 2025 vencida y 2026 con recibo que vence en 10 días
  Cuando abro su detalle
  Entonces la cabecera dice «1 vigencia vencida · 1 recibo vence en 10 días»
  Y en el acordeón, 2025 tiene el chip «Vencida» y 2026 el chip «Recibo por vencer · 10 días»
Escenario: cobro coactivo y cambio de propietario
  Dado una ejecución con deuda sin cuantificar en 2024 y cambio de propietario frente a la anterior
  Entonces 2024 muestra «Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago»
  Y entre las dos ejecuciones veo la franja «Cambió el propietario» sin nombre ni documento
Escenario: deuda que cambió e indeterminada
  Dado 2026 con un total distinto al de la ejecución anterior y 2019 en prescripción probable
  Entonces 2026 muestra el chip «La deuda cambió» y 2019 el chip «Indeterminada: prescripción probable»
Escenario: departamento sin fecha límite
  Dado una placa de Nariño con deuda
  Entonces sus vigencias muestran «El portal no informa fecha límite» y ningún chip de vencida ni por vencer
```

**B14 · Días de aviso en Configuración**
```gherkin
Escenario: editar la ventana
  Dado un admin de compañía en Configuración › Operativa
  Cuando cambio «Días de aviso de recibo por vencer» de 15 a 30 y guardo
  Entonces veo «Configuración guardada» y el campo muestra 30
Escenario: valor inválido
  Cuando escribo 0
  Entonces veo «La ventana debe estar entre 1 y 90 días» y no puedo guardar
```

### F1c · Pestañas, errores por capa, contrato y RUNT completo

**C1 · Listado de placas por última ejecución**
```gherkin
Escenario: una fila por placa (técnico)
  Dado un lote con 18 placas y 2 liquidaciones express de ABC123 y XYZ789
  Cuando consulto GET /liquidaciones/placas
  Entonces recibo 20 filas, una por placa, con su última ejecución
Escenario: origen express (técnico)
  Dado ABC123 solo en lotes y XYZ789 liquidada por express
  Cuando filtro origen=express
  Entonces recibo XYZ789 y no ABC123
Escenario: página demasiado grande (técnico)
  Cuando pido pageSize=500
  Entonces recibo 400 «pageSize admite hasta 100»
Escenario: aislamiento (técnico)
  Entonces no recibo placas de otra compañía
```

**C2 · Pestañas TODAS y POR PLACA**
```gherkin
Escenario: TODAS muestra placas, no lotes
  Dado un lote masivo con 18 placas y 2 liquidaciones express de ABC123 y XYZ789
  Cuando abro Liquidaciones › TODAS
  Entonces veo 20 filas, una por placa, con su última ejecución
  Y no veo ninguna fila «Masivo, 18 placas»
Escenario: una placa cargada por lote y por express
  Dado que ABC123 se cargó en un lote y luego por express
  Entonces aparece una sola fila ABC123 con origen «Lote y express» y «2 ejecuciones»
Escenario: POR PLACA excluye las placas solo de lote
  Dado ABC123 solo en lotes y XYZ789 liquidada por express
  Cuando abro Liquidaciones › POR PLACA
  Entonces veo XYZ789 y no veo ABC123
Escenario: la vista vieja redirige
  Cuando abro /liquidaciones/placas
  Entonces llego a Liquidaciones › TODAS
Escenario: MASIVAS no cambia
  Cuando abro Liquidaciones › MASIVAS
  Entonces veo los lotes como antes
```

**C3 · Capa del fallo**
```gherkin
Escenario: falla de RUNT (técnico)
  Dado un ítem en DATOS_INCOMPLETOS porque el RUNT no trae el documento del propietario
  Entonces su capa es RUNT y errorCodigo y errorClase viajan en el DTO
Escenario: parcial (técnico)
  Dado un resultado partial con pdf_download_failed
  Entonces la ejecución es exitosa con aviso y su capa es null
Escenario: error del scraper (técnico)
  Dado un error captcha_blocked
  Entonces su capa es IMPUESTO
```

**C4 · Capa y error en la UI**
```gherkin
Escenario: error de RUNT visible en el grid
  Dado ABC123 cuya última ejecución falló porque el RUNT no trae el documento del propietario
  Cuando abro TODAS
  Entonces su fila muestra «RUNT» y «Falta el documento del propietario en el RUNT»
Escenario: error del portal en la tabla del lote
  Dado un ítem del lote con error captcha_blocked
  Entonces la tabla de placas del lote muestra «Impuestos» y el texto de captcha_blocked
Escenario: un parcial no es fallo
  Dado una ejecución exitosa con pdf_download_failed
  Entonces su marca es «Exitosa» con el aviso «Faltó descargar un recibo»
Escenario: sin texto técnico en la fila
  Entonces el detalle técnico del scraper no aparece en la fila; el mensaje del portal solo se ve en «Ver detalle técnico»
```

**C5 · Clasificación según el contrato**
```gherkin
Escenario: tabla del contrato (técnico)
  Dado cada código de CONTRATO §6
  Entonces su clase es la de la tabla de 3f: debt_not_liquidable y department_unsupported → GESTION_DIRECTA; auth_failed y parse_error → OPERACION
Escenario: rechazo al crear la consulta (técnico)
  Dado que el scraper responde 422 department_unsupported al crear la consulta
  Entonces el ítem queda en ERROR con clase GESTION_DIRECTA y capa IMPUESTO
Escenario: sin obligación no es paz y salvo (técnico)
  Dado un resultado sin_obligacion con statusReason excluido
  Entonces la ejecución es exitosa con resultado SIN_OBLIGACION y motivo excluido, nunca PAZ_Y_SALVO
Escenario: código fuera de contrato (técnico)
  Dado un error job_not_retryable
  Entonces la clase es DEPENDE y se registra el evento codigo_scraper_fuera_de_contrato sin datos
Escenario: test de contrato (técnico)
  Dado un código nuevo en CodigosScraper.txt sin clase
  Entonces CodigosScraperContratoTests falla con el código
```

**C6 · Textos del contrato**
```gherkin
Escenario: deuda no liquidable en línea
  Dado una ejecución que termina con debt_not_liquidable
  Entonces veo «Impuestos» · «El portal reconoce deuda pero no la liquida en línea. Gestiónala directamente con el departamento.»
Escenario: departamento no soportado
  Dado una ejecución que termina con department_unsupported
  Entonces veo «Impuestos» · «El proveedor no liquida este departamento.» y no el texto genérico
Escenario: vehículo sin obligación
  Dado una ejecución con resultado sin_obligacion y motivo excluido
  Entonces su marca es «Exitosa» con el resultado «Sin obligación: excluido del impuesto en este departamento»
Escenario: operación
  Dado una ejecución con parse_error
  Entonces veo «El portal cambió y no se pudo leer. Lo resuelve operación.» y no se ofrece reprocesar
```

**C7 · RUNT completo en la API**
```gherkin
Escenario: lectura auditada (técnico)
  Dado un usuario que ve al propietario
  Cuando pide GET …/items/{itemId}/runt
  Entonces recibe las secciones del RUNT y queda un registro de lectura con quién y cuándo
Escenario: formateo fallido (técnico)
  Dado una consulta cuyo formateo falló
  Entonces se guardó el marcador cuerpo_no_disponible y el evento runt_cuerpo_no_formateado sin datos
Escenario: sin permiso (técnico)
  Dado un usuario sin permiso de ver al propietario
  Entonces recibe 403
```

**C8 · Visor del RUNT completo**
```gherkin
Escenario: ver el RUNT completo
  Dado una ejecución con consulta RUNT guardada
  Cuando pulso «Ver respuesta RUNT completa»
  Entonces veo secciones con clase, combustible, fecha de matrícula, SOAT, RTM y propietarios, y el aviso de la Ley 1581
  Y no hay botón de descarga ni de exportación
Escenario: sin cuerpo
  Dado una consulta cuyo formateo falló
  Entonces veo «La respuesta completa del RUNT no está disponible para esta ejecución»
Escenario: sin permiso
  Dado un usuario sin permiso de ver al propietario
  Entonces no veo el botón
Escenario: bandera apagada en QA y PDN (técnico)
  Dado que G-12 no está resuelto
  Entonces en QA y PDN el botón no aparece
```

**T1 · Enmienda de ADR-0098**
```gherkin
Escenario: ADR propuesto (técnico)
  Cuando se entrega la enmienda
  Entonces el ADR está en estado Propuesto y define quién ve el RUNT completo, qué se muestra, la auditoría y los atributos no personales de flota
Escenario: sin aprobación (técnico)
  Mientras el Líder Técnico humano no lo pase a Aceptado
  Entonces C8 y E4 no pasan de DEV
```

### F2 · Contactos por departamento

**D1 · Esquema de contactos**
```gherkin
Escenario: migración de los datos de respaldo (técnico)
  Dado una compañía con dirección, correo y teléfono de respaldo
  Cuando se aplica M5
  Entonces existe un contacto «General» con «Todos los departamentos» y esos datos cifrados
  Y las columnas *Respaldo ya no existen
Escenario: unicidad (técnico)
  Cuando se insertan dos contactos con Antioquia para la misma compañía
  Entonces la base rechaza el segundo
```

**D2 · API de contactos**
```gherkin
Escenario: cobertura (técnico)
  Dado los contactos «General» (todos) y «Sede Antioquia» (Antioquia)
  Cuando consulto GET /configuracion/contactos/cobertura
  Entonces Antioquia viene con «Sede Antioquia» y los demás departamentos con «General»
Escenario: departamento repetido (técnico)
  Cuando guardo «Sede Centro» con Antioquia
  Entonces recibo 409 DEPARTAMENTO_YA_CONFIGURADO con Antioquia en la lista
Escenario: sin permiso de editar (técnico)
  Dado un usuario solo con ConfiguracionVer
  Cuando intenta crear un contacto
  Entonces recibe 403
```

**D3 · Aplicación del contacto en Impuestos (D7=b)**
```gherkin
Escenario: el RUNT no trae el correo
  Dado el contacto «Sede Antioquia» para Antioquia con correo flota.antioquia@empresa.test
  Y una placa de Antioquia cuyo RUNT no trae correo
  Cuando la liquido
  Entonces en el detalle de la placa «Correo» dice «Configuración: Sede Antioquia»
Escenario: el RUNT trae el correo
  Dado el mismo contacto y una placa de Antioquia cuyo RUNT sí trae correo
  Cuando la liquido
  Entonces «Correo» dice «RUNT»
Escenario: departamento sin contacto propio
  Dado solo el contacto «General» con «Todos los departamentos»
  Cuando liquido una placa de Bolívar sin dirección en el RUNT
  Entonces la dirección aplicada dice «Configuración: General»
Escenario: sin contacto ni dato
  Dado una compañía sin contactos y una placa sin teléfono en el RUNT
  Entonces «Teléfono» dice «Ninguno»
```

**D4 · rpc de resolución**
```gherkin
Escenario: compañía solo con Diagnóstico (técnico)
  Dado una compañía sin Impuestos con un contacto «General»
  Cuando Diagnóstico llama ResolverContactoLiquidacion para Cundinamarca
  Entonces recibe encontrado=true y el contacto «General»
Escenario: sin contacto (técnico)
  Dado una compañía sin contactos
  Entonces recibe encontrado=false y ningún error
Escenario: aislamiento (técnico)
  Cuando llama con el tenant de la compañía A
  Entonces nunca recibe un contacto de la compañía B
```

**D5 · Diagnóstico aplica el contacto**
```gherkin
Escenario: Diagnóstico completa lo que el RUNT no trae
  Dado una compañía con el contacto «General» y una placa de Cundinamarca sin correo en el RUNT
  Cuando un diagnóstico consulta el impuesto
  Entonces el detalle de la celda de impuesto dice «Correo: configuración de la compañía (General)»
Escenario: el RUNT trae el dato
  Dado la misma compañía y una placa cuyo RUNT trae correo
  Entonces el detalle dice «Correo: RUNT»
Escenario: Impuestos no responde
  Dado que core-impuestos no responde en 2 s
  Entonces la consulta sigue con los datos del RUNT y el detalle dice «Contacto: RUNT (configuración no disponible)»
```

**D6 · Contactos en Configuración de Impuestos**
```gherkin
Escenario: un departamento no puede estar en dos contactos
  Dado el contacto «Sede Norte» con Antioquia
  Cuando creo «Sede Centro» e intento marcar Antioquia
  Entonces Antioquia está deshabilitado con «Usado por: Sede Norte»
Escenario: unicidad en el servidor
  Cuando dos usuarios guardan a la vez contactos con Antioquia
  Entonces uno ve «Antioquia ya tiene un contacto configurado»
Escenario: agregar un contacto para los departamentos que faltan
  Dado 2 contactos que cubren 5 departamentos
  Cuando pulso «Agregar contacto», lo nombro «Costa», marco Bolívar y Atlántico y guardo
  Entonces veo 3 tarjetas y la cobertura «7 de 32 departamentos con contacto»
Escenario: regla visible
  Entonces la pestaña dice «Estos datos se usan solo cuando el RUNT no los trae»
```

**D7 · Contactos desde Diagnóstico**
```gherkin
Escenario: configurar desde Diagnóstico
  Dado un admin de una compañía que solo tiene Diagnóstico
  Cuando abro Configuración › Contactos de impuesto, creo «General» con «Todos los departamentos» y guardo
  Entonces veo la tarjeta «General» y la cobertura «32 de 32 departamentos con contacto»
Escenario: departamento repetido
  Cuando intento marcar un departamento ya usado
  Entonces está deshabilitado con «Usado por: X»
Escenario: sin permiso
  Dado un usuario sin permiso de editar la configuración de Diagnóstico
  Entonces ve los contactos sin poder editarlos
```

**D8 · Administración por gRPC y BFF de Diagnóstico**
```gherkin
Escenario: guardar por gRPC (técnico)
  Cuando el BFF de Diagnóstico llama GuardarContactoLiquidacion con «Costa» y Bolívar
  Entonces el contacto queda en core-impuestos y CoberturaContactosLiquidacion lo devuelve
Escenario: conflicto (técnico)
  Cuando guarda un contacto con un departamento ya usado
  Entonces recibe ALREADY_EXISTS con la lista de departamentos y el BFF responde 409
Escenario: permisos (técnico)
  Dado un usuario de Diagnóstico sin permiso de editar configuración
  Cuando llama al BFF
  Entonces recibe 403 y no se llama al rpc
```

**T2 · Enmienda de ADR-0075**
```gherkin
Escenario: ADR propuesto (técnico)
  Cuando se entrega la enmienda de la C3-bis
  Entonces está en Propuesto y cubre la PII en claro de los rpc de resolución y administración de contactos
Escenario: sin aprobación (técnico)
  Mientras no esté Aceptado por el Líder Técnico humano
  Entonces D4, D5 y D8 no pasan de DEV
```

### F3 · Libro mayor y reportes de flota

**E1 · Esquema del libro mayor**
```gherkin
Escenario: tablas creadas (técnico)
  Cuando se aplica M7
  Entonces existen obligaciones_fiscales, pagos_obligacion y presupuestos_anuales con sus índices
  Y no existe ninguna tabla de calendario de descuentos
Escenario: obligación duplicada (técnico)
  Cuando se inserta dos veces la misma placa y vigencia para una compañía
  Entonces la base rechaza la segunda
```

**E2 · Conciliador de obligaciones**
```gherkin
Escenario: la vigencia vieja desaparece aunque haya deuda nueva (técnico)
  Dado ABC123 con 2025 abierta ($800.000) observada el 10/03
  Cuando una ejecución succeeded del 10/06 trae solo 2026 con deuda
  Entonces 2025 queda PAGADA, regla DESAPARECE_CON_DEUDA, valor pagado $800.000, fuente INFERIDO, fecha entre 10/03 y 10/06
  Y 2026 queda ABIERTA
Escenario: paz y salvo (técnico)
  Dado 2026 abierta
  Cuando llega paz_y_salvo
  Entonces 2026 queda PAGADA, regla PAZ_Y_SALVO, y conserva su total inicial
Escenario: sin obligación no es paz y salvo (técnico)
  Dado 2026 abierta
  Cuando llega sin_obligacion con motivo cancelado_o_trasladado
  Entonces 2026 queda SIN_OBLIGACION y nunca PAGADA
Escenario: failed no cambia nada (técnico)
  Dado 2026 abierta
  Cuando llega un resultado failed
  Entonces ninguna obligación de la placa cambia
Escenario: vigencia no liquidable (técnico)
  Dado un resultado con 2024 sin montos y el warning period_not_liquidable
  Entonces 2024 queda NO_LIQUIDABLE con montos null y no suma como 0 en la deuda
Escenario: otros cargos (técnico)
  Dado 2025 con totalToPay 1.014.000 que incluye 12.000 de otros cargos
  Entonces total_inicial es 1.014.000 y no 1.026.000
Escenario: prescripción probable (técnico)
  Dado 2019 abierta y una ejecución de 2026 con deuda que ya no la trae
  Entonces 2019 queda INDETERMINADA, regla PRESCRIPCION_PROBABLE, sin valor pagado
  Y pasa a PAGADA si después llega lastPayment de 2019 o un pago manual
Escenario: pago informado por el portal (técnico)
  Dado 2026 cerrada y la ejecución de cierre con lastPayment {2026, 2026-04-22, 5.610.000}
  Entonces valor pagado es 5.610.000, fecha 22/04/2026 y fuente PORTAL
Escenario: reaparición (técnico)
  Dado 2025 PAGADA
  Cuando una ejecución posterior la trae con deuda
  Entonces vuelve a ABIERTA con el rastro reabierta
```

**E3 · Proyección y backfill**
```gherkin
Escenario: el pago verificado entra al libro
  Dado ABC123 con 2026 pendiente en «Estados de pago»
  Cuando pulso «Verificar pago» en su detalle y la ejecución termina en paz y salvo
  Entonces en Reportes › Flota › Estados de pago 2026 aparece «Pagada» con fuente «Inferido»
Escenario: aviso con attempt menor (técnico)
  Dado una ejecución ya proyectada con attempt 2
  Cuando llega el attempt 1
  Entonces no se proyecta
Escenario: backfill idempotente (técnico)
  Cuando el backfill corre dos veces sobre las mismas ejecuciones
  Entonces el libro mayor queda igual
```

**E4 · Atributos de flota**
```gherkin
Escenario: proyección de atributos (técnico)
  Dado una ejecución con vehicle.fuelType híbrido y RUNT con fecha de matrícula
  Entonces la placa queda con energía HIBRIDO, modelo_anio y fecha_matricula
Escenario: dato ausente (técnico)
  Dado un resultado con vehicle.appraisal null
  Entonces avaluo_ultimo conserva el valor anterior o queda null, nunca 0
Escenario: bandera en QA y PDN (técnico)
  Dado que G-12 no está resuelto
  Entonces en QA y PDN la proyección desde el RUNT no corre
```

**E5 · Descuento informado y sobrecosto**
```gherkin
Escenario: descuento informado (técnico)
  Dado 2026 abierta con descuentos 88.400 en su última observación
  Entonces su descuento informado por el portal es 88.400
Escenario: Bogotá sin dato (técnico)
  Dado una obligación de Bogotá con descuentos null
  Entonces su descuento informado es null, no suma en los totales y cuenta en «vigencias sin dato»
Escenario: mora (técnico)
  Dado 2024 con sanción 50.000 e intereses 30.000
  Entonces su sobrecosto por mora es 80.000
Escenario: sin porcentaje (técnico)
  Entonces ninguna respuesta trae porcentaje, tramo, ahorro perdido ni tasa de captura
```

**E8 · Registro e importación de pagos (API)**
```gherkin
Escenario: pago manual (técnico)
  Dado un usuario con impuestos.gerencial.pagos.registrar
  Cuando registra un pago de 900.000 del 15/04/2026 para ABC123 vigencia 2026
  Entonces la obligación queda PAGADA con fuente MANUAL
Escenario: importación con filas inválidas (técnico)
  Cuando importa un Excel con 10 filas, 2 con placa inexistente
  Entonces la vista previa trae 8 válidas y 2 rechazadas con motivo
Escenario: anulación (técnico)
  Cuando anula un pago
  Entonces se agrega una fila de anulación y la obligación vuelve a su estado anterior
Escenario: sin permiso (técnico)
  Dado un usuario sin el permiso
  Entonces recibe 403
```

**E9 · Registro e importación de pagos (UI)**
```gherkin
Escenario: registrar un pago
  Dado ABC123 con 2026 «Pagada · Inferido» en Estados de pago
  Cuando pulso «Registrar pago», ingreso fecha y monto y guardo
  Entonces la fila muestra «Pagada · Registrado a mano»
Escenario: importar pagos
  Cuando descargo la plantilla, la lleno y la cargo
  Entonces veo la vista previa con filas válidas y rechazadas y puedo confirmar solo las válidas
Escenario: sin permiso
  Dado un usuario sin permiso de registrar pagos
  Entonces no ve «Registrar pago» ni «Importar pagos»
```

**E10 · Reportes Problemas RUNT y Datos faltantes (API)**
```gherkin
Escenario: problemas RUNT (técnico)
  Dado 3 placas cuya última ejecución falló en el RUNT
  Cuando pido el reporte flota-runt
  Entonces recibo 3 filas con problema, dato faltante e intentos
  Y no recibo las placas cuyo problema se resolvió en una ejecución posterior
Escenario: datos faltantes por departamento (técnico)
  Entonces el bloque 2 trae cada departamento con «¿Tiene contacto?» y las placas afectadas
Escenario: vista global (técnico)
  Dado un SA sin compañía elegida
  Entonces las filas traen la columna Compañía de todas las compañías
Escenario: sin permiso (técnico)
  Dado un usuario sin impuestos.reportes.ver
  Entonces recibe 403
```

**E11 · Reportes Liquidaciones de flota y Dirección aplicada (API)**
```gherkin
Escenario: liquidaciones de flota (técnico)
  Dado ABC123 con 2 vigencias abiertas y una no liquidable
  Entonces su fila trae «Vigencias abiertas 2», «Deuda sin cuantificar: sí» y la próxima fecha límite del recibo
Escenario: dirección aplicada sin valores (técnico)
  Entonces el reporte trae origen y nombre del contacto, nunca la dirección, el correo ni el teléfono
Escenario: aislamiento (técnico)
  Dado un admin de compañía
  Entonces no recibe filas de otra compañía
```

**E12 · Reportes Estados de pago e Historial de reprocesos (API)**
```gherkin
Escenario: situación por fecha límite (técnico)
  Dado hoy 10/12/2026, ventana 15 días y 2026 abierta con fecha límite 20/12/2026
  Entonces su situación es «Recibo por vencer»
  Y una obligación de Quindío sin fecha límite tiene situación «Sin fecha límite del portal»
Escenario: fuente del pago (técnico)
  Entonces cada obligación pagada trae su fuente: Inferido, Informado por el portal o Registrado a mano
Escenario: reprocesos (técnico)
  Dado 2 ejecuciones REPROCESO y 1 LIQUIDAR_AHORA de ABC123
  Entonces el historial de reprocesos trae 3 filas con usuario, estado anterior y resultado
Escenario: paginación (técnico)
  Cuando pido pageSize mayor a 100
  Entonces recibo 400
```

**E13 · Grupo Flota en Reportes**
```gherkin
Escenario: los reportes de flota están en Reportes
  Dado un usuario con impuestos.reportes.ver
  Cuando abro Reportes
  Entonces veo el grupo «Flota» con Problemas RUNT, Liquidaciones de flota, Datos faltantes, Dirección aplicada, Estados de pago e Historial de reprocesos
Escenario: vista global del Super Admin
  Dado que soy Super Admin sin compañía elegida
  Cuando abro «Problemas RUNT»
  Entonces veo filas de todas las compañías con la columna «Compañía»
Escenario: sin dato no es cero
  Dado una obligación de Bogotá en Estados de pago
  Entonces la columna «Descuento informado por el portal» dice «Sin dato», no $0
Escenario: sin permiso
  Dado un usuario sin impuestos.reportes.ver
  Entonces no ve el grupo «Flota»
```

**E14 · Exportación con partición**
```gherkin
Escenario: exportación de un archivo
  Dado 35.000 placas en «Liquidaciones de flota»
  Cuando pulso «Exportar Excel»
  Entonces descargo un .xlsx con 35.000 filas
Escenario: partición automática
  Dado 120.000 filas en «Estados de pago»
  Cuando pulso «Exportar Excel»
  Entonces descargo un .zip nombrado con el id de exportación con 3 archivos «parte 1 de 3», «parte 2 de 3» y «parte 3 de 3»
  Y los tres tienen las mismas columnas y suman 120.000 filas
Escenario: PDF por encima del tope
  Dado 1.500 filas
  Cuando pulso «Exportar PDF»
  Entonces veo «El PDF admite hasta 1.000 filas. Usa Excel.»
```

### F4 · Gerencial MVP

**F1 · Permiso gerencial y vista global**
```gherkin
Escenario: global del SA (técnico)
  Dado un SA sin ?empresa
  Cuando pide /gerencial/kpis
  Entonces recibe los agregados de todas las compañías con Impuestos y queda la auditoría de lectura
Escenario: admin de compañía (técnico)
  Dado un admin_impuestos
  Entonces recibe los datos de toda su compañía, incluidos los lotes cargados por otros usuarios
Escenario: gestor sin permiso (técnico)
  Dado un gestor_impuestos
  Entonces recibe 403
Escenario: roles ya sembrados (técnico)
  Dado una compañía existente con rol admin_impuestos
  Entonces después del despliegue el rol tiene impuestos.gerencial.ver
```

**F2 · Pestaña Gerencial**
```gherkin
Escenario: un gestor no ve el módulo gerencial
  Dado un usuario con rol gestor_impuestos
  Entonces no ve «Gerencial» en Reportes y /reportes/gerencial responde «No tienes permiso»
Escenario: un admin de compañía sí lo ve
  Dado un usuario con rol admin_impuestos
  Entonces ve «Gerencial» con los datos de su compañía y sin selector de compañía
Escenario: global por defecto
  Dado que soy Super Admin y no elegí compañía
  Cuando abro Reportes › Gerencial
  Entonces el encabezado dice «Todas las compañías»
  Y al elegir «Transportes X» en el selector todos los indicadores se recalculan solo con Transportes X
Escenario: ruta vieja
  Cuando abro /gerencial
  Entonces llego a Reportes › Gerencial
```

**F3 · KPIs, cascada y serie mensual**
```gherkin
Escenario: cascada (técnico)
  Dado presupuesto 2026 de $100 M, liquidado $80 M, descuento informado $5 M y pagado $60 M
  Entonces la cascada trae Presupuesto 100, Liquidado 80, Descuento informado 5, Pagado 60 y Pendiente 20
Escenario: mezcla de fuentes y nulos (técnico)
  Entonces cada KPI trae el porcentaje informado o registrado, el porcentaje inferido y el número de vigencias sin dato
Escenario: sin presupuesto (técnico)
  Dado una compañía sin presupuesto 2026
  Entonces la ejecución presupuestal no se calcula y la respuesta indica «Sin presupuesto para 2026»
```

**F4 · Descuento por departamento, recibos por vencer y composición**
```gherkin
Escenario: recibos por vencer (técnico)
  Dado ventana de 15 días y 12 placas de Antioquia con recibo que vence en 6 días por $14,2 M
  Entonces el riesgo inminente de Antioquia trae 12 placas y $14,2 M
Escenario: departamentos sin dato (técnico)
  Entonces Meta, Nariño, Quindío y Norte de Santander vienen como «sin fecha límite del portal» y Bogotá como «sin dato de descuento»
Escenario: composición (técnico)
  Entonces la composición trae departamento, servicio, energía y antigüedad, y la categoría «Exento / Sin obligación» en lugar de maquinaria amarilla
```

**F5 · Auditoría placa a placa y exportación**
```gherkin
Escenario: auditoría con buscador (técnico)
  Cuando busco ABC123
  Entonces recibo sus obligaciones con estado, fuente del pago y enlace a sus ejecuciones
Escenario: exportación grande (técnico)
  Dado 60.000 filas
  Cuando exporto a Excel
  Entonces recibo un .zip con 2 partes (D15)
Escenario: aislamiento (técnico)
  Dado un admin de compañía
  Entonces no recibe obligaciones de otra compañía
```

**F6 · Presupuesto anual**
```gherkin
Escenario: editar presupuesto (técnico)
  Dado un usuario con impuestos.gerencial.presupuesto.editar
  Cuando guarda $100.000.000 para 2026
  Entonces queda guardado con quién y cuándo
Escenario: monto inválido (técnico)
  Cuando guarda 0
  Entonces recibe 400 «El presupuesto debe ser mayor que cero»
Escenario: sin permiso (técnico)
  Dado un gestor
  Entonces recibe 403
```

**F7 · Vista Resumen y presupuesto**
```gherkin
Escenario: cascada visible
  Dado presupuesto 2026 de $100 M
  Cuando abro Gerencial › Resumen
  Entonces veo la cascada Presupuesto → Liquidado → Descuento informado por el portal → Pagado → Pendiente
  Y cada KPI muestra «X % informado o registrado · Y % inferido»
Escenario: editar presupuesto
  Dado un admin de compañía
  Cuando pulso «Editar presupuesto», ingreso $120 M y guardo
  Entonces la cascada se recalcula con $120 M
Escenario: sin presupuesto
  Dado una compañía sin presupuesto
  Entonces veo «Define el presupuesto 2026 para ver la ejecución» y la cascada empieza en Liquidado
```

**F8 · Vista Descuento informado y recibos por vencer**
```gherkin
Escenario: tabla de caja
  Cuando abro Gerencial › Descuento y vencimientos
  Entonces veo por departamento el descuento informado por el portal y la tabla de recibos por vencer con placas, fecha límite y total a desembolsar
Escenario: rótulo del descuento
  Entonces el título dice «Descuento informado por el portal» y no muestra porcentajes ni tramos
Escenario: departamento sin fecha límite
  Entonces Meta aparece con «El portal no informa fecha límite» y no entra en la tabla de recibos por vencer
```

**F9 · Vista Composición de flota**
```gherkin
Escenario: composición
  Cuando abro Gerencial › Composición
  Entonces veo la flota por departamento, servicio, energía y antigüedad, y la categoría «Exento / Sin obligación»
Escenario: atributos no disponibles
  Dado QA o PDN con G-12 sin resolver
  Entonces energía y antigüedad muestran «No disponible en este ambiente»
```

**F10 · Vista Auditoría con drill-down**
```gherkin
Escenario: drill-down al detalle
  Cuando busco ABC123 en Gerencial › Auditoría y pulso su vigencia 2025
  Entonces llego al detalle de la placa ABC123 con la ejecución que cerró 2025 expandida
Escenario: regla de cierre visible
  Entonces la fila de 2025 muestra la regla de cierre y las fechas de las dos ejecuciones que la determinaron
Escenario: sin resultados
  Cuando busco una placa que no es de mi compañía
  Entonces veo «Sin resultados»
```

**F11 · Filtros globales y exportación**
```gherkin
Escenario: filtros compartidos
  Cuando filtro por Antioquia y energía Eléctrico en Resumen
  Entonces Descuento y vencimientos, Composición y Auditoría muestran los mismos filtros aplicados
Escenario: exportar
  Cuando pulso «Exportar Excel» en Auditoría
  Entonces descargo el archivo, o el .zip con partes si pasa de 50.000 filas
Escenario: PDF grande
  Cuando pulso «Exportar PDF» con más de 1.000 filas
  Entonces veo «El PDF admite hasta 1.000 filas. Usa Excel.»
```

### F5 · Proyección 2027 y alertas accionables

**G1 · Catálogo de tarifas y beneficios**
```gherkin
Escenario: cargar tarifas (técnico)
  Dado un SA
  Cuando guarda las tarifas 2027 por rango de avalúo con su fuente
  Entonces quedan guardadas sin ningún campo de tramo de descuento
Escenario: sin fuente (técnico)
  Cuando guarda una tarifa sin fuente
  Entonces recibe 400 «La fuente es obligatoria»
Escenario: no SA (técnico)
  Dado un admin de compañía
  Entonces recibe 403
```

**G2 · Motor de proyección**
```gherkin
Escenario: escenarios (técnico)
  Dado el catálogo 2027 validado y la flota de la compañía
  Cuando pide la proyección 2027
  Entonces recibe los escenarios optimista, base y conservador rotulados como estimación y sin descuento por pronto pago
Escenario: efecto acantilado (técnico)
  Dado un vehículo cuyo avalúo proyectado cruza un rango de tarifa
  Entonces la proyección lo marca
Escenario: catálogo sin validar (técnico)
  Dado el catálogo 2027 sin validar
  Entonces recibe 409 «El catálogo 2027 no está validado»
```

**G3 · Simulador**
```gherkin
Escenario: simular
  Cuando abro Gerencial › Proyección 2027
  Entonces veo los tres escenarios con el rótulo «Estimación, no es una liquidación»
Escenario: catálogo sin validar
  Dado el catálogo sin validar
  Entonces veo «La proyección estará disponible cuando se valide el catálogo 2027»
Escenario: sin permiso
  Dado un usuario sin impuestos.gerencial.ver
  Entonces no ve la pestaña Proyección 2027
```

**G4 · Alertas con ventana y umbral**
```gherkin
Escenario: solo fallas recientes y vigentes (técnico)
  Dado 5 placas con captcha_blocked hace 30 h y 2 en las últimas 24 h cuya última ejecución sigue en ese error
  Entonces la alerta cuenta 2
Escenario: umbral de reproceso detenido (técnico)
  Dado un umbral de 30 min en la compañía
  Entonces un reproceso detenido hace 20 min no es alerta
Escenario: paginación (técnico)
  Entonces la lista se pagina y no corta en 50
```

**G5 · Avisos de recibos por vencer**
```gherkin
Escenario: aviso en la campana
  Dado ventana de 15 días y 12 placas con recibo que vence en 6 días
  Entonces el admin de compañía ve en la campana «12 placas con recibo por vencer · $14,2 M»
Escenario: correo semanal (técnico)
  Entonces el resumen semanal sale por la outbox de notificaciones al admin de compañía
Escenario: sin fecha límite (técnico)
  Entonces las placas sin dueDate no generan aviso
```

**G6 · Alertas accionables**
```gherkin
Escenario: actuar sobre la alerta
  Dado la alerta de 12 placas con recibo por vencer
  Cuando pulso «Liquidar ahora»
  Entonces veo «12 placas enviadas» y cada placa tiene una ejecución nueva en su detalle
Escenario: guarda propia
  Dado un usuario sin impuestos.alertas.ver
  Entonces no ve Alertas y la página responde «No tienes permiso»
Escenario: contador
  Entonces la campana muestra el número de alertas abiertas
```

**G7 · Reliquidación programada**
```gherkin
Escenario: activada (técnico)
  Dado una compañía con la reliquidación activada cada 7 días
  Y placas con obligaciones ABIERTAS cuya fecha límite del recibo ya pasó
  Entonces cada 7 días se crea una ejecución LIQUIDAR_AHORA para esas placas
Escenario: desactivada por defecto (técnico)
  Dado una compañía que no la activó
  Entonces no se reliquida nada
Escenario: sin fecha límite (técnico)
  Entonces las placas sin dueDate no entran
```

**G8 · Configuración de alertas y reliquidación**
```gherkin
Escenario: activar la reliquidación
  Dado un admin de compañía en Configuración › Alertas
  Cuando activo «Reliquidar después del vencimiento», elijo «Cada 7 días» y guardo
  Entonces veo «Configuración guardada» y el aviso «Consume cupo del proveedor»
Escenario: umbral inválido
  Cuando escribo 0 en «Minutos para considerar detenido un reproceso»
  Entonces veo un mensaje de valor inválido y no puedo guardar
Escenario: sin permiso
  Dado un usuario sin permiso de editar la configuración
  Entonces ve los valores sin poder editarlos
```
