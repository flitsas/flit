# Épica #15203 — Descomposición de Features #15280–#15287 en Historias de Usuario

**Fecha:** 2026-12-29  
**Agente:** tech-lead-agent (modo C + modo B)  
**Proyecto:** 2.0 · FLIT - EVOLUTION  
**Sistemas externos:** ninguno  
**Estado:** borrador local. **No se creó, actualizó ni activó nada en Azure DevOps.**  
**Fuentes:** `.cursor/state/features-15280-15287.json` · `docs/ado-drafts/epic-15203/diseno-tecnico.md` · `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md` · ADR-0104 (Propuesto) · ADR-0105 (Propuesto) · DDL `226-Epica15203-cotizacion-compania.sql` + migración `20261229120000_Epica15203_CotizacionCompania`

Este documento no implementa código, no crea HUs en ADO, no activa Features y no acepta ADRs. El schema de la épica **ya está materializado** (Fase 2b). Ninguna HU rediseña tablas. Donde hace falta persistencia, la HU cablea EF Core y repositorios sobre ese DDL.

---

## 0. Decisiones vigentes (no se reinterpretan)

| Tema | Decisión |
|---|---|
| Recotizar | Solo en `borrador` |
| Conciliar | Solo en `aprobado`; historial; última vigente; aparte de Datos comerciales |
| Carga tarifario | Plantilla estándar de **21 columnas** |
| Lookup cotización | **Solo fila base** (`VARIANTE` vacía). Variantes y «Bloque N del PDF» se cargan y no se cotizan |
| `SIN TIPO ACTIVO` | Se carga y se ve en Super Admin; **no cotiza** hasta que exista el tipo FLIT |
| `TOTAL` 0 o vacío | Rubro organismo **No disponible**; Super Admin puede corregir el TOTAL; si queda `> 0` y la fila es cotizable, ya entra al lookup |
| FUR | No se toca overlay, casillas, firmas, observaciones ni mandato |
| Persona Natural | Fuera de alcance; no se reutilizan tarifas ni `CotizadorPersonaNatural` |
| Año | Calendario **America/Bogota**; año nuevo nace vacío |
| Iteración | Raíz `FLIT - EVOLUTION` por decisión humana. **No** se corrige al sprint activo ni al siguiente |
| AssignedTo | Humano asignado de la épica. El nombre no se publica en este borrador |
| Tag `DOR` | Se aplica **al crear** las HUs, no ahora |
| Schema | Ya materializado. Cablear EF/repositorios; no reescribir tablas |

Cadena de Features: **F1 → F2**; **F3** en paralelo (SOAT usa clases de F1); **F4a → F4b → F5**; **F6** tras F4a; **F7** tras F4b.

---

## 1. Modo C — DoR-Feature (`target_state`: Active)

Conjunto: DoR-Feature (10 criterios) según `flit-dor-dod-validator`.

Fuente de campos ADO: dump local `.cursor/state/features-15280-15287.json` (estado `New`, tag `DOR`, AssignedTo humano, área `FLIT - EVOLUTION`, iteración raíz). El dump trae `parent: null`; el encargo y el pie de cada Description confirman padre **Epic #15203**. No se consultó ADO en esta sesión.

**Excepción de proceso (criterio 5):** la convención pide sprint siguiente al activo. El humano decidió iteración raíz `FLIT - EVOLUTION` (§8.1 del análisis y encargo). El criterio 5 se marca **PASS con excepción documentada**. No se propone mover los Features.

Los 10 criterios, iguales para los ocho Features salvo evidencia de contenido:

| # | Criterio | Resultado común |
|---|---|---|
| 1 | Módulo en el título | PASS — `[TRÁMITES]` o `[PLATAFORMA]` |
| 2 | Objetivo claro | PASS — bloque `OBJETIVO` |
| 3 | Descripción extendida | PASS — bloque `DESCRIPTION` |
| 4 | ≥ 3 criterios funcionales | PASS — ver conteo por Feature |
| 5 | Sprint siguiente al activo | PASS con **excepción humana**: iteración raíz `FLIT - EVOLUTION` |
| 6 | Area FLIT | PASS — `FLIT - EVOLUTION` |
| 7 | Tag `DOR` | PASS |
| 8 | AssignedTo humano | PASS — asignado humano de la épica |
| 9 | Sin placeholders (`TODO`/`TBD`/`XXX`) | PASS — dump sin coincidencias |
| 10 | Sin datos sensibles | PASS — sin PII, credenciales ni documentos |

Diseño técnico aprobado y ADRs Propuesto existen para la épica; no son criterio DoR-Feature de los 10, pero habilitan el modo B.

### 1.1 Feature #15280 — F1 Catálogo canónico de clases y mapeo

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | Título `[TRÁMITES] - Catálogo canónico de clases y mapeo para el tarifario de compañía` |
| 2 | Objetivo | PASS | Catálogo canónico + cadena RUNT → canónico → OT |
| 3 | Descripción | PASS | Super Admin mantiene; sin permiso nuevo; independiente de PN; mapeo faltante → No disponible |
| 4 | ≥ 3 CF | PASS | 7 criterios funcionales |
| 5 | Iteración | PASS (excepción) | `FLIT - EVOLUTION` raíz |
| 6 | Area | PASS | `FLIT - EVOLUTION` |
| 7 | Tag `DOR` | PASS | `DOR` |
| 8 | AssignedTo | PASS | Humano |
| 9 | Placeholders | PASS | Ninguno |
| 10 | Datos sensibles | PASS | Ninguno |

**Veredicto DoR #15280: OK** (10/10, con excepción de iteración raíz). Recomendación de transición: `OK_TO_TRANSITION` cuando el humano lo decida. Este agente **no** activa el Feature.

### 1.2 Feature #15281 — F2 Tarifario organismo por año + impuesto + carga por plantilla

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | Título `[TRÁMITES] - Tarifario del organismo por año y marca de impuesto o semaforización` |
| 2 | Objetivo | PASS | Carga y mantenimiento por organismo y año; flag impuesto/semaforización |
| 3 | Descripción | PASS | Total persistido; America/Bogota; año vacío; gestor no escribe; sin PN |
| 4 | ≥ 3 CF | PASS | 9 criterios funcionales |
| 5 | Iteración | PASS (excepción) | `FLIT - EVOLUTION` raíz |
| 6–10 | Area, DOR, AssignedTo, placeholders, PII | PASS | Igual que §1.1 |

**Veredicto DoR #15281: OK**. La carga por plantilla de 21 columnas no está en el título ADO; sí está en el diseño aprobado, ADR-0104 y el encargo. No es hueco de DoR: el Feature pide cargar el tarifario; el diseño fija el medio.

### 1.3 Feature #15282 — F3 Servicio FLIT + tabla SOAT

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | `[TRÁMITES] - Servicio FLIT de la gestora y tabla de renovación SOAT` |
| 2 | Objetivo | PASS | Servicio por gestora/tipo/año + SOAT por clase, tramo y año |
| 3 | Descripción | PASS | Independiente del OT; tramos fijos; año vacío; sin PN |
| 4 | ≥ 3 CF | PASS | 10 criterios funcionales |
| 5 | Iteración | PASS (excepción) | Raíz |
| 6–10 | Resto | PASS | Igual que §1.1 |

**Veredicto DoR #15282: OK**. Nota de diseño (no bloquea DoR): `catalogs.soat_displacement_bands` nace **vacía**; Super Admin / LT fijan cortes antes de implementar F3. La HU de F3 no inventa tramos.

### 1.4 Feature #15283 — F4a Motor de cotización e insumos

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | `[TRÁMITES] - Motor de cotización e insumos del trámite de compañía` |
| 2 | Objetivo | PASS | Total sin digitación; rubro incalculable = No disponible |
| 3 | Descripción | PASS | No cotiza antes del trámite; VIN en matrícula; OT de traspaso; base 1 %; gates intactos |
| 4 | ≥ 3 CF | PASS | 19 criterios funcionales |
| 5 | Iteración | PASS (excepción) | Raíz |
| 6–10 | Resto | PASS | Igual que §1.1 |

**Veredicto DoR #15283: OK**.

### 1.5 Feature #15284 — F4b Persistencia y recotización

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | `[TRÁMITES] - Persistencia y recotización de la cotización del trámite` |
| 2 | Objetivo | PASS | Guardar y reemplazar solo en borrador; venta intacta |
| 3 | Descripción | PASS | Primera cotización en borrador; snapshot legible fuera; recotizar reconsulta |
| 4 | ≥ 3 CF | PASS | 6 criterios funcionales |
| 5 | Iteración | PASS (excepción) | Raíz |
| 6–10 | Resto | PASS | Igual que §1.1 |

**Veredicto DoR #15284: OK**.

### 1.6 Feature #15285 — F5 UI Resumen y detalle

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | `[TRÁMITES] - Cotización en el Resumen del wizard y en el detalle del trámite` |
| 2 | Objetivo | PASS | Mostrar cotización, conceptos, total, matriz, avisos e indicador |
| 3 | Descripción | PASS | Consulta ve total; No disponible; recotizar solo borrador; FUR no cambia |
| 4 | ≥ 3 CF | PASS | 16 criterios funcionales |
| 5 | Iteración | PASS (excepción) | Raíz |
| 6–10 | Resto | PASS | Igual que §1.1 |

**Veredicto DoR #15285: OK**.

### 1.7 Feature #15286 — F6 Simulador Super Admin

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | `[PLATAFORMA] - Simulador de cotización por placa para Super Admin` |
| 2 | Objetivo | PASS | Simular por placa sin crear trámite |
| 3 | Descripción | PASS | Plataforma; Super Admin; sin VIN; OT del RUNT; no persiste |
| 4 | ≥ 3 CF | PASS | 10 criterios funcionales |
| 5 | Iteración | PASS (excepción) | Raíz |
| 6–10 | Resto | PASS | Igual que §1.1 |

**Veredicto DoR #15286: OK**.

### 1.8 Feature #15287 — F7 Conciliación

| # | Criterio | Estado | Evidencia |
|---|---|---|---|
| 1 | Módulo | PASS | `[TRÁMITES] - Conciliación de la cotización contra la factura del organismo` |
| 2 | Objetivo | PASS | Super Admin registra factura y compara contra rubro organismo en aprobado |
| 3 | Descripción | PASS | Sin archivo; historial; aparte de comercial; no liquida impuesto |
| 4 | ≥ 3 CF | PASS | 11 criterios funcionales |
| 5 | Iteración | PASS (excepción) | Raíz |
| 6–10 | Resto | PASS | Igual que §1.1 |

**Veredicto DoR #15287: OK**.

### 1.9 Resumen DoR

| Feature | DoR | FAIL | Excepción |
|---|---|---|---|
| #15280 F1 | **OK** | 0 | Iteración raíz |
| #15281 F2 | **OK** | 0 | Iteración raíz |
| #15282 F3 | **OK** | 0 | Iteración raíz |
| #15283 F4a | **OK** | 0 | Iteración raíz |
| #15284 F4b | **OK** | 0 | Iteración raíz |
| #15285 F5 | **OK** | 0 | Iteración raíz |
| #15286 F6 | **OK** | 0 | Iteración raíz |
| #15287 F7 | **OK** | 0 | Iteración raíz |

Ningún Feature queda en `MISSING_N`. El modo B continúa.

---

## 2. Campos comunes de cada HU (al crear, no ahora)

| Campo | Valor propuesto |
|---|---|
| Type | User Story |
| Parent | Feature correspondiente |
| Iteration Path | `FLIT - EVOLUTION` (raíz; excepción humana) |
| Area Path | `FLIT - EVOLUTION` |
| AssignedTo | Humano de la épica (no se publica el nombre aquí) |
| Tags al crear | `DOR` (y `adopcion-ia` si el proceso de creación lo pide) |
| `Custom.Refinement` | `"True"` al crear |
| Story Points | Fibonacci 1, 2, 3, 5, 8 |
| Description | Solo Como / quiero / para |
| Acceptance Criteria | Gherkin en español, escenario positivo y negativo |

IDs de este borrador (`F1-HU1`, …) son locales. Los IDs ADO se asignan al crear, tras aprobación humana.

**HU de schema:** omitida. El DDL y la migración ya existen. Cada HU de backend que persiste incluye cablear entidades, `IEntityTypeConfiguration` y repositorios sobre esas tablas.

---

## 3. Modo B — HUs por Feature

### 3.1 Feature #15280 — F1 · 3 HUs · 13 SP

Dependencia de Feature: ninguna previa. F2, F3 (SOAT), F4a y F6 consumen esta cadena.

#### F1-HU1 · [BACKEND] – Cotización compañía – Mantener catálogo canónico y mapeos

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | Ninguna de HU. Schema F1 ya materializado |
| Agente | backend-agent |
| CF | F1-CF1, F1-CF3, F1-CF4, F1-CF5 |

**Como** Super Admin,  
**quiero** mantener el catálogo canónico de clases de tarifario y los mapeos RUNT y por organismo,  
**para** que la cotización de compañía use una clase de plataforma distinta de la clasificación FUR y de las tarifas de Persona Natural.

**AC1 — Escenario positivo: Super Admin mantiene catálogo y mapeos**
```gherkin
Dado un Super Admin autenticado
Y el catálogo canónico de plataforma distinto de tramites.vehicle_classification_fur
Cuando crea o actualiza una clase canónica, un mapeo RUNT a canónico o un mapeo de denominación de un organismo al canónico
Entonces el cambio queda persistido sobre catalogs.vehicle_tariff_classes, catalogs.runt_vehicle_class_maps y catalogs.transit_office_vehicle_class_maps
Y no se lee ni se escribe admin.persona_natural_tariffs
```

**AC2 — Escenario negativo: quien solo consulta no carga mapeos**
```gherkin
Dado un usuario que puede consultar el trámite y no es Super Admin
Cuando intenta crear o modificar el catálogo o un mapeo
Entonces la API responde 403
Y no se crea un permiso nuevo
```

**AC3 — Borde: clase canónica de plantilla**
```gherkin
Dado el catálogo canónico sembrado sin montos
Cuando se consulta el catálogo
Entonces existen las clases CARRO, MOTO, MOTOCARRO, REMOLQUE y MAQUINARIA
Y no se usan códigos CAR, MOTORCYCLE ni TRAILER como clase de tarifario
```

Notas: cablear EF/repositorios sobre el DDL existente. Endpoints de diseño §6.1. `SuperAdminPolicy`.

#### F1-HU2 · [BACKEND] – Cotización compañía – Resolver cadena de clase canónica

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 3 |
| Dependencias | F1-HU1 |
| Agente | backend-agent |
| CF | F1-CF2, F1-CF6, F1-CF7 |

**Como** motor de cotización de compañía,  
**quiero** resolver la clase RUNT al canónico de plataforma y, si el organismo nombra distinto, aplicar el mapeo del OT,  
**para** tarifar siempre con el canónico resultante y no inventar clase cuando falte un mapeo.

**AC1 — Escenario positivo: cadena RUNT y OT**
```gherkin
Dado un vehículo cuya clase RUNT tiene mapeo al canónico de plataforma
Y un organismo que nombra la clase distinto y tiene mapeo de esa denominación al mismo canónico
Cuando se resuelve la clase para el tarifario
Entonces primero se aplica RUNT a canónico
Y después el mapeo del organismo
Y la clase usada en el tarifario es el canónico resultante
```

**AC2 — Escenario negativo: falta mapeo**
```gherkin
Dado un vehículo cuya clase RUNT no tiene mapeo a canónico
O un organismo que nombra distinto y no tiene mapeo OT a canónico
Cuando se resuelve la clase para el tarifario
Entonces no hay clase canónica usable
Y el consumidor deja el rubro organismo en No disponible
Y no se inventa una clase
```

#### F1-HU3 · [FRONTEND] – Cotización compañía – Administrar clases y mapeos

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F1-HU1 |
| Agente | frontend-agent (+ ui-agent spec previa) |
| CF | F1-CF1, F1-CF3, F1-CF4 |

**Como** Super Admin,  
**quiero** una pantalla de Plataforma para ver y editar clases canónicas y mapeos,  
**para** mantener la cadena de tarifario sin dar esa carga a quien solo consulta el trámite.

**AC1 — Escenario positivo: Super Admin administra**
```gherkin
Dado un Super Admin en /admin/plataforma/clases-tarifario
Cuando consulta clases, mapeos RUNT y mapeos por organismo
Entonces ve tablas con filtros por columna
Y puede mantener catálogo y mapeos
Y la pantalla cubre estados vacío, carga, error y lleno
```

**AC2 — Escenario negativo: consulta sin carga**
```gherkin
Dado un usuario que solo consulta trámites
Cuando intenta abrir la pantalla de clases y mapeos o guardar un cambio
Entonces no puede cargar ni editar
Y no aparece un permiso nuevo
```

---

### 3.2 Feature #15281 — F2 · 5 HUs · 26 SP

Dependencia de Feature: **F1** (clase canónica). Schema F2 ya materializado.

#### F2-HU1 · [BACKEND] – Cotización compañía – Crear año tarifario vacío y marcar impuesto

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 3 |
| Dependencias | Ninguna de HU de F2. Año calendario America/Bogota |
| Agente | backend-agent |
| CF | F2-CF3, F2-CF4, F2-CF6, F2-CF7, F2-CF9 |

**Como** Super Admin,  
**quiero** abrir un año tarifario vacío y marcar si el organismo cobra impuesto o semaforización,  
**para** versionar el tarifario por año sin heredar montos y sin mezclar Persona Natural.

**AC1 — Escenario positivo: año nuevo vacío y flag**
```gherkin
Dado un Super Admin autenticado
Cuando crea el año tarifario 2027
Entonces se inserta la cabecera del año sin filas de tarifario
Y puede marcar por organismo y año si cobra impuesto o semaforización
Y el año calendario se interpreta en America/Bogota
```

**AC2 — Escenario negativo: consulta no configura el año**
```gherkin
Dado un usuario que solo consulta el trámite
Cuando intenta crear un año o cambiar el flag de impuesto
Entonces la API responde 403
Y no se leen ni escriben tarifas de Persona Natural
```

#### F2-HU2 · [BACKEND] – Cotización compañía – Importar plantilla de 21 columnas

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 8 |
| Dependencias | F1-HU1, F2-HU1 |
| Agente | backend-agent |
| CF | F2-CF1, F2-CF2, F2-CF5, F2-CF8 |

**Como** Super Admin,  
**quiero** descargar la plantilla, previsualizar y confirmar la carga del Excel de 21 columnas de un organismo y año,  
**para** persistir el tarifario fiel al archivo, incluido el TOTAL, sin transcribir la matriz a mano.

**AC1 — Escenario positivo: preview y confirmación idempotente**
```gherkin
Dado un archivo .xlsx con hoja Tarifas, 21 encabezados y título Tarifas {OT} {año} (código {codigo_ot})
Y el código del título coincide con catalogs.transit_offices.code
Cuando Super Admin previsualiza y confirma la carga
Entonces se hace upsert por año, organismo, código de trámite de plantilla, variante y clase
Y se conservan las 21 columnas, CONTROL y lote
Y el valor de cotización del organismo es el TOTAL, sin recotizar sumando derechos, facturación, RUNT ni Ministerio
Y reimportar el mismo archivo no duplica filas
Y las filas SIN TIPO ACTIVO y VARIANTE se cargan
```

**AC2 — Escenario negativo: código de OT distinto o archivo inválido**
```gherkin
Dado un archivo cuyo código de OT del título no coincide con el organismo del hub
O un archivo sin las 21 columnas o sin hoja Tarifas
Cuando Super Admin intenta previsualizar o confirmar
Entonces la carga se rechaza
Y no se persisten filas
```

**AC3 — Reimportar retira filas ausentes**
```gherkin
Dado un tarifario vigente de un organismo y año
Cuando Super Admin confirma una reimportación del mismo OT y año cuyo archivo ya no trae una fila vigente
Entonces esa fila deja de estar vigente
Y se conserva el historial del lote anterior
```

Notas: parser `DocumentFormat.OpenXml`. `NO APLICA` en conceptos → NULL. Página como texto. Tipo inactivo del catálogo global no se tarifa como tipo cotizable.

#### F2-HU3 · [BACKEND] – Cotización compañía – Consultar filas, editar TOTAL y lookup cotizable

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F2-HU2, F1-HU2 |
| Agente | backend-agent |
| CF | F2-CF1, F2-CF2, F2-CF3, F2-CF5, F2-CF8 |

**Como** motor de cotización y Super Admin,  
**quiero** consultar las filas cargadas, corregir un TOTAL y obtener solo la fila base cotizable,  
**para** usar el TOTAL del organismo cuando hay tarifa del año y dejar No disponible cuando no la hay.

**AC1 — Escenario positivo: lookup de fila base con TOTAL mayor que cero**
```gherkin
Dado un tarifario del año America/Bogota con fila base, TIPO EN FLIT igual al tipo activo de la instancia, misma clase canónica, variante vacía y total_cop mayor que 0
Cuando se consulta el rubro organismo
Entonces el valor es el TOTAL de esa fila
Y una fila SIN DESGLOSE con TOTAL mayor que 0 también cotiza
```

**AC2 — Escenario negativo: no hay fila cotizable**
```gherkin
Dado que no hay tarifario del año
O la única fila es SIN TIPO ACTIVO
O la única fila tiene VARIANTE
O el TOTAL es 0 o vacío
O el tipo de trámite está inactivo
Cuando se consulta el rubro organismo
Entonces no hay monto cotizable
Y el consumidor marca el rubro organismo No disponible
```

**AC3 — Super Admin corrige TOTAL 0**
```gherkin
Dado una fila base con tipo FLIT real y TOTAL 0 o vacío
Cuando Super Admin corrige el TOTAL a un valor mayor que 0
Entonces la fila queda cotizable
Y el gestor del trámite no puede escribir ese valor
```

#### F2-HU4 · [FRONTEND] – Cotización compañía – Cargar plantilla del tarifario del organismo

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F2-HU2 |
| Agente | frontend-agent |
| CF | F2-CF1, F2-CF6, F2-CF8 |

**Como** Super Admin,  
**quiero** descargar la plantilla, subir el Excel, ver el preview y confirmar,  
**para** cargar el tarifario del organismo sin que el gestor escriba el valor.

**AC1 — Escenario positivo: flujo de carga**
```gherkin
Dado Super Admin en la pestaña tarifario del organismo con un año seleccionado
Cuando descarga la plantilla de 21 columnas, sube un archivo válido, revisa el preview y confirma
Entonces ve altas, actualizaciones, CONTROL distinto de OK y conteos SIN TIPO ACTIVO y VARIANTE
Y tras confirmar ve las filas cargadas
Y la pantalla cubre vacío, carga, error y lleno
```

**AC2 — Escenario negativo: quien consulta no carga**
```gherkin
Dado un usuario que solo consulta el trámite
Cuando abre el hub del organismo o intenta subir un tarifario
Entonces no puede cargar ni confirmar
```

#### F2-HU5 · [FRONTEND] – Cotización compañía – Ver filas, editar TOTAL y marcar impuesto

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F2-HU1, F2-HU3, F2-HU4 |
| Agente | frontend-agent |
| CF | F2-CF2, F2-CF3, F2-CF4, F2-CF5, F2-CF8, F2-CF9 |

**Como** Super Admin,  
**quiero** ver las filas del año, el CONTROL, editar un TOTAL y marcar impuesto o semaforización,  
**para** corregir un total en cero y dejar visible lo que aún no se cotiza.

**AC1 — Escenario positivo: tabla, TOTAL e impuesto**
```gherkin
Dado un organismo con tarifario cargado
Cuando Super Admin abre el año
Entonces ve las 21 columnas más CONTROL, incluidas variantes, bloques PDF y SIN TIPO ACTIVO
Y puede filtrar por columna
Y puede corregir un TOTAL, incluido pasar de 0 a un valor
Y puede marcar si el organismo cobra impuesto o semaforización
Y un año nuevo se muestra vacío hasta la primera carga
```

**AC2 — Escenario negativo: gestor no edita el organismo**
```gherkin
Dado el gestor del trámite
Cuando consulta o edita Datos comerciales
Entonces no puede escribir el valor que cobra el organismo
```

---

### 3.3 Feature #15282 — F3 · 4 HUs · 18 SP

Dependencia de Feature: **paralelo** a F1/F2. La tabla SOAT usa clases canónicas de F1. Schema F3 ya materializado. Tramos SOAT: no inventar cortes; la tabla nace vacía.

#### F3-HU1 · [BACKEND] – Cotización compañía – Mantener servicio FLIT por gestora, tipo y año

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F2-HU1 (cabecera de año) |
| Agente | backend-agent |
| CF | F3-CF1, F3-CF2, F3-CF3, F3-CF6, F3-CF7, F3-CF8, F3-CF10 |

**Como** Super Admin,  
**quiero** cargar el servicio FLIT de cada compañía gestora por tipo de trámite y año,  
**para** cotizar ese rubro sin que varíe según el organismo y sin reutilizar tarifas de Persona Natural.

**AC1 — Escenario positivo: carga por gestora, tipo y año**
```gherkin
Dado un Super Admin y una compañía gestora
Cuando carga el servicio FLIT de un tipo activo (matrícula, traspaso u otro tipo activo del catálogo global) para un año
Entonces el valor queda por tenant, tipo y año
Y no depende del organismo de tránsito
Y un año nuevo de servicio nace vacío
```

**AC2 — Escenario negativo: falta servicio del año o usuario sin permiso**
```gherkin
Dado que no hay servicio FLIT del año America/Bogota para esa gestora y tipo
Cuando el motor consulta el rubro
Entonces informa ausencia y el consumidor marca el rubro No disponible
Y un usuario que solo consulta no puede cargar el servicio
Y no se reutilizan tarifas de Persona Natural
```

#### F3-HU2 · [BACKEND] – Cotización compañía – Mantener tabla SOAT y tramos de cilindraje

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F1-HU1, F2-HU1 |
| Agente | backend-agent |
| CF | F3-CF4, F3-CF5, F3-CF6, F3-CF7, F3-CF9, F3-CF10 |

**Como** Super Admin,  
**quiero** mantener los tramos fijos de cilindraje y la tabla de renovación SOAT por clase, tramo y año,  
**para** cotizar la renovación cuando el SOAT está vencido y no inventar prima.

**AC1 — Escenario positivo: Super Admin mantiene tramos y tarifas**
```gherkin
Dado un Super Admin
Cuando registra tramos fijos de plataforma y tarifas SOAT por clase canónica, tramo y año
Entonces quedan persistidos en catalogs.soat_displacement_bands y admin.soat_renewal_tariffs
Y un año nuevo de tabla SOAT nace vacío
Y no se siembran montos ni cortes de cilindraje no confirmados
```

**AC2 — Escenario negativo: falta cilindraje, tramo o tarifa del año**
```gherkin
Dado un vehículo sin cilindraje, o un cilindraje sin tramo, o un año sin tarifa SOAT para esa clase y tramo
Cuando se consulta la renovación
Entonces no hay monto
Y el consumidor marca el rubro SOAT No disponible
Y quien solo consulta no puede cargar la tabla
```

#### F3-HU3 · [FRONTEND] – Cotización compañía – Cargar servicio FLIT en ficha de compañía

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 3 |
| Dependencias | F3-HU1 |
| Agente | frontend-agent |
| CF | F3-CF1, F3-CF2, F3-CF6, F3-CF8 |

**Como** Super Admin,  
**quiero** cargar el servicio FLIT en la ficha de la compañía por tipo y año,  
**para** dejar el parámetro listo sin que quien consulta el trámite lo edite.

**AC1 — Escenario positivo**
```gherkin
Dado Super Admin en la ficha de una compañía
Cuando carga o actualiza el servicio FLIT por tipo activo y año
Entonces ve los valores de esa gestora
Y el organismo no forma parte de la clave
Y la sección cubre vacío, carga, error y lleno
```

**AC2 — Escenario negativo**
```gherkin
Dado un usuario que solo consulta trámites
Cuando intenta abrir o guardar el servicio FLIT de una compañía
Entonces no puede cargarlo
```

#### F3-HU4 · [FRONTEND] – Cotización compañía – Mantener tabla SOAT

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F3-HU2, F1-HU3 |
| Agente | frontend-agent |
| CF | F3-CF4, F3-CF5, F3-CF6, F3-CF10 |

**Como** Super Admin,  
**quiero** mantener en Plataforma la tabla SOAT por clase, tramo y año,  
**para** parametrizar la renovación sin sembrar montos.

**AC1 — Escenario positivo**
```gherkin
Dado Super Admin en /admin/plataforma/tarifas-soat
Cuando elige un año y mantiene tramos y tarifas por clase
Entonces ve la tabla con filtros por columna
Y un año nuevo se muestra vacío
Y cubre estados vacío, carga, error y lleno
```

**AC2 — Escenario negativo**
```gherkin
Dado un usuario que solo consulta el trámite
Cuando intenta abrir o guardar tarifas SOAT
Entonces no puede cargarlas
```

---

### 3.4 Feature #15283 — F4a · 3 HUs · 21 SP

Dependencias de Feature: **F1** (clase), **F2** (tarifario y OT), **F3** (servicio y SOAT). F4a no persiste snapshot (eso es F4b) y no pinta UI (F5).

#### F4a-HU1 · [BACKEND] – Cotización compañía – Resolver insumos del trámite

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 8 |
| Dependencias | F1-HU2 |
| Agente | backend-agent |
| CF | F4a-CF1, F4a-CF2, F4a-CF3, F4a-CF4, F4a-CF14 |

**Como** gestor de un trámite de compañía ya creado,  
**quiero** que el sistema obtenga clase, organismo, cilindraje, vigencia SOAT, comparendos, avalúo sugerido y actores,  
**para** cotizar solo cuando el trámite existe y hay vehículo consultable.

**AC1 — Escenario positivo: insumos con placa o VIN**
```gherkin
Dado un trámite de compañía existente con placa o, en matrícula sin placa, con VIN
Cuando se resuelven insumos de cotización
Entonces del RUNT salen clase, organismo cuando venga, cilindraje y vigencia SOAT
Y los comparendos se consultan por vehículo, comprador y vendedor
Y el avalúo del 1 por ciento es el sugerido Fasecolda
Y el valor de venta permanece en Datos comerciales
Y en matrícula el organismo es el que eligió el gestor
Y en traspaso el organismo es el del vehículo y no se cambia
```

**AC2 — Escenario negativo: no hay trámite o no hay vehículo**
```gherkin
Dado que no existe el trámite
Cuando se intenta cotizar
Entonces no hay cotización

Dado un trámite sin vehículo consultable, o una matrícula cuyo VIN no aparece en RUNT
Cuando se resuelven insumos
Entonces se avisa
Y no hay cotización
Y no se usa el motor de Persona Natural
```

#### F4a-HU2 · [BACKEND] – Cotización compañía – Calcular rubro organismo y retención

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F4a-HU1, F2-HU3, F1-HU2 |
| Agente | backend-agent |
| CF | F4a-CF5, F4a-CF7, F4a-CF8, F4a-CF16 |

**Como** motor CotizadorCompania,  
**quiero** calcular lo que cobra el organismo y la retención del 1 por ciento cuando aplique,  
**para** no inventar tarifa y usar la mayor entre venta y avalúo sugerido.

**AC1 — Escenario positivo: organismo y retención**
```gherkin
Dado un traspaso con mapeo, OT y fila cotizable del año America/Bogota
Y un actor vendedor persona natural según su tipo de documento
Cuando se calcula el organismo y la retención
Entonces el rubro organismo es el TOTAL de la fila base cotizable
Y la retención es el 1 por ciento de la mayor entre valor de venta y avalúo sugerido, redondeado al peso más cercano
Y si la venta es menor al avalúo hay indicador y no se impide guardar Datos comerciales
Y distinta clase u organismo cambian el valor del organismo si hay mapeo, OT y tarifa
```

**AC2 — Escenario negativo: sin tarifa, sin vendedor o Fasecolda caído**
```gherkin
Dado que falta tarifa, OT o mapeo
Cuando se calcula el organismo
Entonces el rubro organismo queda No disponible

Dado un traspaso sin actor vendedor
Cuando se calcula la retención
Entonces no hay retención

Dado que Fasecolda falla
Cuando se calcula la retención
Entonces la retención queda No disponible
```

#### F4a-HU3 · [BACKEND] – Cotización compañía – Calcular servicio, SOAT, comparendos y total

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 8 |
| Dependencias | F4a-HU1, F4a-HU2, F3-HU1, F3-HU2 |
| Agente | backend-agent |
| CF | F4a-CF6, F4a-CF9, F4a-CF10, F4a-CF11, F4a-CF12, F4a-CF13, F4a-CF15, F4a-CF17, F4a-CF18, F4a-CF19 |

**Como** motor CotizadorCompania,  
**quiero** sumar servicio FLIT, SOAT vencido y comparendos al total único,  
**para** estimar el trámite sin digitación, marcando No disponible lo incalculable y sin apagar gates.

**AC1 — Escenario positivo: total con grupos y comparendos**
```gherkin
Dado insumos resueltos de un tipo activo (matrícula, traspaso u otro activo)
Cuando se calcula la cotización
Entonces se incluye el servicio FLIT del año
Y si el SOAT está vencido se suma la renovación por clase, tramo y año
Y si el SOAT está vigente no hay adicional
Y se suman comparendos de vehículo, comprador y vendedor una vez por número
Y un comparendo sin número se suma igual
Y el total es uno solo, con grupos Costo del trámite y Para poder hacer el trámite
Y el total suma solo rubros calculables
Y nadie digita el total ni los rubros
Y el total es estimación hasta la conciliación
Y se cotizan matrícula, traspaso y tipos activos del catálogo global
```

**AC2 — Escenario negativo: rubros incalculables, impuesto y gates**
```gherkin
Dado que falta servicio FLIT, o no se puede determinar la vigencia SOAT, o no hay placa para comparendos de vehículo, o falló la consulta de comparendos
Cuando se calcula la cotización
Entonces el rubro afectado queda No disponible
Y si nada es calculable el total es cero
Y sin vendedor no se suman comparendos de vendedor
Y si hay comparendos se advierte y no se añade un bloqueo nuevo de radicación
Y impuesto o semaforización no se suma
Y el gate de paz y salvo no se apaga
Y cotizar no apaga los gates vigentes de SOAT, comparendos e impuesto
Y no se usa el motor ni las tarifas de Persona Natural
```

---

### 3.5 Feature #15284 — F4b · 3 HUs · 13 SP

Dependencia de Feature: **F4a**. Schema de quotes/lines/fines ya materializado. Recotizar solo borrador.

#### F4b-HU1 · [BACKEND] – Cotización compañía – Persistir snapshot de cotización

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F4a-HU3 |
| Agente | backend-agent |
| CF | F4b-CF1, F4b-CF6 |

**Como** gestor de un trámite en borrador,  
**quiero** guardar el total y los conceptos de la primera cotización en el trámite,  
**para** consultarlos después sin alterar el valor de venta ni el FUR.

**AC1 — Escenario positivo: primera cotización en borrador**
```gherkin
Dado un trámite en borrador con insumos del motor
Cuando se cotiza por primera vez
Entonces se guardan total y conceptos en tramites.procedure_instance_quotes y líneas
Y hay una cotización vigente por instancia
Y no se escribe procedure_instance_field_values ni valor_venta
Y no se toca overlay ni casillas del FUR
```

**AC2 — Escenario negativo: sin insumos o persistencia en comercial**
```gherkin
Dado un trámite en borrador cuyos insumos del motor aún no existen
Cuando se intenta la primera cotización
Entonces no se guarda un snapshot con total inventado

Dado una cotización persistida
Cuando se lee Datos comerciales
Entonces el valor de venta es el mismo de antes de cotizar
```

Notas: cablear EF/repositorios de quotes, lines y fines. RLS y tenant según DDL.

#### F4b-HU2 · [BACKEND] – Cotización compañía – Recotizar solo en borrador

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F4b-HU1, F4a-HU3 |
| Agente | backend-agent |
| CF | F4b-CF1, F4b-CF3, F4b-CF4, F4b-CF5 |

**Como** gestor de un trámite en borrador,  
**quiero** recotizar el mismo radicado reconsultando insumos y tarifas del año de esa fecha,  
**para** reemplazar el total sin cambiar el valor de venta.

**AC1 — Escenario positivo: recotizar en borrador**
```gherkin
Dado un trámite en borrador con cotización vigente
Cuando se recotiza
Entonces se reconsultan avalúo y consultas
Y se relee la venta actual
Y tarifario, servicio FLIT y SOAT usan el año de esa fecha en America/Bogota
Y la cotización anterior deja de ser vigente y se inserta una nueva
Y el total se reemplaza en el mismo radicado
Y el valor de venta no cambia
```

**AC2 — Escenario negativo: recotizar fuera de borrador**
```gherkin
Dado un trámite en preparado, preasignacion, asignado, entregado, aprobado, rechazado, anulado o revocado
Cuando se intenta recotizar
Entonces la API responde 409 cotizacion_solo_borrador
Y no hay recotización
```

#### F4b-HU3 · [BACKEND] – Cotización compañía – Leer snapshot fuera de borrador y congelar

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 3 |
| Dependencias | F4b-HU1 |
| Agente | backend-agent |
| CF | F4b-CF2 |

**Como** quien consulta el trámite,  
**quiero** leer la cotización vigente cuando el trámite ya no está en borrador,  
**para** ver el snapshot congelado sin recotizar.

**AC1 — Escenario positivo: GET fuera de borrador**
```gherkin
Dado un trámite que salió de borrador con cotización vigente
Cuando se consulta la cotización
Entonces se devuelve el snapshot vigente
Y frozen_at queda fijado al salir de borrador
Y cotizar o recotizar no baja consolidado_wizard_vigente ni consolidado_maestro_vigente
```

**AC2 — Escenario negativo: nunca se cotizó**
```gherkin
Dado un trámite consultable que nunca se cotizó
Cuando se consulta la cotización
Entonces la API responde 404
Y no se recalcula al vuelo un total nuevo
```

---

### 3.6 Feature #15285 — F5 · 3 HUs · 15 SP

Dependencia de Feature: **F4b** (y F4a). CF15 (conciliación vigente en detalle) se muestra en lectura; el registro lo hace F7.

#### F5-HU1 · [FRONTEND] – Cotización compañía – Mostrar cotización en Resumen del wizard

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 8 |
| Dependencias | F4b-HU2, F4b-HU3 |
| Agente | frontend-agent (+ ui-agent) |
| CF | F5-CF1, F5-CF3, F5-CF4, F5-CF5, F5-CF6, F5-CF7, F5-CF8, F5-CF11, F5-CF12, F5-CF13, F5-CF14, F5-CF16 |

**Como** gestor o quien consulta el trámite,  
**quiero** ver en el Resumen del wizard los conceptos, el total, la matriz y los avisos,  
**para** conocer la estimación sin digitar rubros y sin tocar el FUR.

**AC1 — Escenario positivo: bloque lleno en Resumen**
```gherkin
Dado un trámite de compañía en el paso Resumen del wizard con cotización vigente
Cuando se abre el Resumen
Entonces el bloque de cotización aparece debajo de la decisión documental y separado de Datos comerciales
Y se ven Costo del trámite, Para poder hacer el trámite y el total único
Y un rubro incalculable se etiqueta No disponible y el total suma solo lo calculable
Y se muestra clase RUNT y clase canónica
Y la matriz trámite por clase del año de la cotización resalta la celda usada
Y cada rubro nombra su fuente
Y el total se presenta como estimación hasta conciliar
Y si el organismo cobra impuesto o semaforización aparece el aviso de la épica y ese valor no se suma
Y si hay comparendos se advierte que el trámite no procede hasta pagarlos, sin bloqueo nuevo de radicación
Y Cotizar o Recotizar solo está disponible en borrador
Y cubre estados vacío, carga, error y lleno
Y no se modifica overlay ni casillas del FUR
```

**AC2 — Escenario negativo: gestor no escribe total ni organismo**
```gherkin
Dado el Resumen con cotización
Cuando el gestor intenta editar el total o el valor del organismo
Entonces no hay campos de digitación para esos montos
Y quien solo consulta ve total y conceptos y no carga tarifarios
Y si el organismo no cobra impuesto no hay aviso
```

#### F5-HU2 · [FRONTEND] – Cotización compañía – Mostrar cotización en detalle del trámite

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F4b-HU3, F5-HU1 |
| Agente | frontend-agent |
| CF | F5-CF2, F5-CF3, F5-CF4, F5-CF5, F5-CF6, F5-CF7, F5-CF8, F5-CF15, F5-CF16 |

**Como** quien consulta el trámite,  
**quiero** ver la cotización en el detalle, en una tarjeta propia,  
**para** leer el snapshot fuera del wizard junto a la conciliación vigente del rubro organismo.

**AC1 — Escenario positivo: tarjeta de detalle**
```gherkin
Dado un trámite consultable con cotización vigente
Cuando se abre el detalle
Entonces aparece la tarjeta de cotización hermana de Datos comerciales, no dentro de ella
Y se ven conceptos, total, No disponible, clases, matriz del año de la cotización y fuentes
Y el detalle muestra la conciliación vigente junto al rubro organismo cuando existe
Y el total se presenta como estimación hasta conciliar
Y la conciliación cubre el rubro organismo, no el total completo
Y Recotizar solo aparece si el estado es borrador
```

**AC2 — Escenario negativo: detalle sin cotización**
```gherkin
Dado un trámite que nunca se cotizó
Cuando se abre el detalle
Entonces la tarjeta muestra estado vacío
Y no se inventa un total
```

#### F5-HU3 · [FRONTEND] – Cotización compañía – Indicar venta menor al avalúo

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 2 |
| Dependencias | F4a-HU2 |
| Agente | frontend-agent |
| CF | F5-CF9, F5-CF10 |

**Como** gestor,  
**quiero** ver el indicador cuando la venta es menor al avalúo sugerido,  
**para** enterarme sin que eso impida guardar Datos comerciales ni cambie el valor de venta al cotizar.

**AC1 — Escenario positivo: indicador visible**
```gherkin
Dado un valor de venta menor al avalúo sugerido
Cuando se muestran Datos comerciales o la cotización
Entonces aparece el indicador El valor de venta es menor al avalúo sugerido
Y se puede guardar Datos comerciales
Y el valor de venta sigue en Datos comerciales
```

**AC2 — Escenario negativo: cotizar no cambia la venta**
```gherkin
Dado un valor de venta guardado
Cuando se cotiza o recotiza
Entonces el valor de venta no cambia
Y si la venta no es menor al avalúo no se muestra el indicador
```

---

### 3.7 Feature #15286 — F6 · 2 HUs · 13 SP

Dependencia de Feature: **F4a** (motor). Consume F1, F2 y F3. No crea trámite ni persiste snapshot.

#### F6-HU1 · [BACKEND] – Plataforma – Simular cotización por placa sin trámite

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 8 |
| Dependencias | F4a-HU3, F1-HU2, F2-HU3, F3-HU1, F3-HU2 |
| Agente | backend-agent |
| CF | F6-CF2, F6-CF3, F6-CF4, F6-CF5, F6-CF6, F6-CF7, F6-CF8, F6-CF9, F6-CF10 |

**Como** Super Admin,  
**quiero** simular la cotización de un vehículo por placa con tipo, gestora e insumos,  
**para** estimar el pago sin crear radicado ni escribir cotización en un trámite existente.

**AC1 — Escenario positivo: simulación con placa**
```gherkin
Dado un Super Admin
Cuando envía placa, tipo, gestora, valor de venta y, cuando aplique, vendedor persona natural y documentos de comprador y vendedor
Entonces se consulta el vehículo por placa
Y no se pide VIN
Y el OT sale del RUNT de la placa
Y se usan las reglas del motor con estas excepciones: no exige trámite existente; no usa VIN; el vendedor persona natural es el dato pedido; no persiste cotización
Y un rubro sin insumo queda No disponible
Y la retención usa venta, avalúo sugerido y el vendedor pedido
Y comparendos del vehículo se consultan por placa
Y comparendos de comprador y vendedor entran cuando se pidieron sus documentos
Y un número se suma una vez; sin número se suma igual
Y no se crea trámite ni radicado
Y no se escribe cotización en un trámite existente
```

**AC2 — Escenario negativo: sin placa, matrícula sin placa, OT no resuelto o sin permiso**
```gherkin
Dado un intento de simular matrícula sin placa, o sin placa, o enviando VIN
Cuando se solicita la simulación
Entonces la API responde 422 simulacion_requiere_placa
Y no se cotiza

Dado que el RUNT de la placa no resuelve organismo
Cuando se simula
Entonces el rubro organismo queda No disponible

Dado que no hay avalúo
Cuando se calcula la retención
Entonces queda No disponible

Dado un documento de comprador o vendedor no pedido
Cuando se simula
Entonces ese aporte de comparendos queda No disponible

Dado un usuario que no es Super Admin
Cuando llama al simulador
Entonces la API responde 403
```

#### F6-HU2 · [FRONTEND] – Plataforma – Simular cotización Super Admin

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F6-HU1 |
| Agente | frontend-agent |
| CF | F6-CF1, F6-CF2, F6-CF3, F6-CF4, F6-CF9 |

**Como** Super Admin,  
**quiero** una sección de simulación en Plataforma,  
**para** consultar por placa cuánto debería pagar un vehículo sin crear trámite.

**AC1 — Escenario positivo: sección usable**
```gherkin
Dado un Super Admin en /admin/plataforma/simulador-cotizacion
Cuando informa placa, tipo, gestora, venta y documentos cuando apliquen
Entonces ve conceptos, total y rubros No disponible
Y no se pide VIN
Y no se crea trámite
Y la pantalla cubre vacío, carga, error y lleno
```

**AC2 — Escenario negativo: acceso y matrícula sin placa**
```gherkin
Dado un usuario que no es Super Admin
Cuando intenta abrir el simulador
Entonces no accede

Dado Super Admin sin placa o intentando matrícula sin placa
Cuando envía el formulario
Entonces no hay cotización y se informa que la simulación requiere placa
```

---

### 3.8 Feature #15287 — F7 · 2 HUs · 10 SP

Dependencia de Feature: **F4b**. Conciliar solo aprobado. Schema de reconciliations ya materializado.

#### F7-HU1 · [BACKEND] – Cotización compañía – Conciliar factura del organismo

| Campo | Valor |
|---|---|
| Tipo | BACKEND |
| SP | 5 |
| Dependencias | F4b-HU3 |
| Agente | backend-agent |
| CF | F7-CF1, F7-CF2, F7-CF3, F7-CF4, F7-CF5, F7-CF6, F7-CF7, F7-CF8, F7-CF9, F7-CF10, F7-CF11 |

**Como** Super Admin,  
**quiero** registrar el valor numérico de la factura del organismo y compararlo con el rubro organismo cotizado,  
**para** conciliar un trámite aprobado sin tocar Datos comerciales ni liquidar impuesto.

**AC1 — Escenario positivo: conciliar en aprobado**
```gherkin
Dado un Super Admin y un trámite de compañía en aprobado con cotización y rubro organismo calculado
Cuando registra el valor numérico de la factura, sin exigir archivo
Entonces el sistema compara ese valor contra el rubro organismo cotizado, no contra el total completo
Y la conciliación queda en historial y la última es la vigente
Y se guarda aparte de Datos comerciales
Y no reemplaza ni altera el valor de venta
Y no liquida impuesto ni semaforización
Y antes de la primera conciliación el total es estimación
```

**AC2 — Escenario negativo: estado, permiso u organismo No disponible**
```gherkin
Dado un trámite que no está en aprobado
Cuando se intenta conciliar
Entonces la API responde 409 conciliacion_solo_aprobado

Dado un usuario que solo consulta el trámite
Cuando intenta conciliar
Entonces la API responde 403

Dado un rubro organismo No disponible
Cuando Super Admin intenta conciliar
Entonces no se completa la comparación y se informa

Dado un trámite que vuelve a borrador y se recotiza
Cuando se consulta el historial
Entonces el historial previo se conserva
Y deja de ser comparable hasta una nueva conciliación en aprobado
```

#### F7-HU2 · [FRONTEND] – Cotización compañía – Registrar conciliación en detalle

| Campo | Valor |
|---|---|
| Tipo | FRONTEND |
| SP | 5 |
| Dependencias | F7-HU1, F5-HU2 |
| Agente | frontend-agent |
| CF | F7-CF1, F7-CF2, F7-CF3, F7-CF5, F7-CF9, F7-CF10 |

**Como** Super Admin,  
**quiero** registrar la conciliación en el detalle del trámite aprobado,  
**para** ver historial y vigente sin mezclarla con Datos comerciales.

**AC1 — Escenario positivo: sección Super Admin en aprobado**
```gherkin
Dado Super Admin en el detalle de un trámite aprobado con cotización
Cuando registra el valor de la factura
Entonces ve la comparación contra el rubro organismo, el historial y la vigente
Y la sección está separada de Datos comerciales y de la tarjeta de cotización
Y cubre vacío, carga, error y lleno
```

**AC2 — Escenario negativo: consulta o estado distinto de aprobado**
```gherkin
Dado quien solo consulta el trámite
Cuando abre el detalle
Entonces no puede ejecutar la conciliación

Dado un trámite que no está aprobado
Cuando Super Admin abre el detalle
Entonces no se ofrece registrar conciliación
```

---

## 4. Listado compacto, totales y partición

| Feature | HU | Título | Tipo | SP | Dependencias |
|---|---|---|---|---|---|
| #15280 | F1-HU1 | Mantener catálogo canónico y mapeos | BACKEND | 5 | — |
| #15280 | F1-HU2 | Resolver cadena de clase canónica | BACKEND | 3 | F1-HU1 |
| #15280 | F1-HU3 | Administrar clases y mapeos | FRONTEND | 5 | F1-HU1 |
| #15281 | F2-HU1 | Crear año tarifario vacío y marcar impuesto | BACKEND | 3 | — (usa año) |
| #15281 | F2-HU2 | Importar plantilla de 21 columnas | BACKEND | 8 | F1-HU1, F2-HU1 |
| #15281 | F2-HU3 | Consultar filas, editar TOTAL y lookup cotizable | BACKEND | 5 | F2-HU2, F1-HU2 |
| #15281 | F2-HU4 | Cargar plantilla del tarifario del organismo | FRONTEND | 5 | F2-HU2 |
| #15281 | F2-HU5 | Ver filas, editar TOTAL y marcar impuesto | FRONTEND | 5 | F2-HU1, F2-HU3, F2-HU4 |
| #15282 | F3-HU1 | Mantener servicio FLIT por gestora, tipo y año | BACKEND | 5 | F2-HU1 |
| #15282 | F3-HU2 | Mantener tabla SOAT y tramos de cilindraje | BACKEND | 5 | F1-HU1, F2-HU1 |
| #15282 | F3-HU3 | Cargar servicio FLIT en ficha de compañía | FRONTEND | 3 | F3-HU1 |
| #15282 | F3-HU4 | Mantener tabla SOAT | FRONTEND | 5 | F3-HU2, F1-HU3 |
| #15283 | F4a-HU1 | Resolver insumos del trámite | BACKEND | 8 | F1-HU2 |
| #15283 | F4a-HU2 | Calcular rubro organismo y retención | BACKEND | 5 | F4a-HU1, F2-HU3, F1-HU2 |
| #15283 | F4a-HU3 | Calcular servicio, SOAT, comparendos y total | BACKEND | 8 | F4a-HU1, F4a-HU2, F3-HU1, F3-HU2 |
| #15284 | F4b-HU1 | Persistir snapshot de cotización | BACKEND | 5 | F4a-HU3 |
| #15284 | F4b-HU2 | Recotizar solo en borrador | BACKEND | 5 | F4b-HU1, F4a-HU3 |
| #15284 | F4b-HU3 | Leer snapshot fuera de borrador y congelar | BACKEND | 3 | F4b-HU1 |
| #15285 | F5-HU1 | Mostrar cotización en Resumen del wizard | FRONTEND | 8 | F4b-HU2, F4b-HU3 |
| #15285 | F5-HU2 | Mostrar cotización en detalle del trámite | FRONTEND | 5 | F4b-HU3, F5-HU1 |
| #15285 | F5-HU3 | Indicar venta menor al avalúo | FRONTEND | 2 | F4a-HU2 |
| #15286 | F6-HU1 | Simular cotización por placa sin trámite | BACKEND | 8 | F4a-HU3, F1-HU2, F2-HU3, F3-HU1, F3-HU2 |
| #15286 | F6-HU2 | Simular cotización Super Admin | FRONTEND | 5 | F6-HU1 |
| #15287 | F7-HU1 | Conciliar factura del organismo | BACKEND | 5 | F4b-HU3 |
| #15287 | F7-HU2 | Registrar conciliación en detalle | FRONTEND | 5 | F7-HU1, F5-HU2 |

| Feature | HUs | SP | ¿Partir? |
|---|---|---|---|
| #15280 F1 | 3 | 13 | No |
| #15281 F2 | 5 | 26 | No |
| #15282 F3 | 4 | 18 | No |
| #15283 F4a | 3 | 21 | No |
| #15284 F4b | 3 | 13 | No |
| #15285 F5 | 3 | 15 | No |
| #15286 F6 | 2 | 13 | No |
| #15287 F7 | 2 | 10 | No |
| **Total épica** | **25** | **129** | Ningún Feature supera 8 HUs ni 40 SP |

---

## 5. Matriz de cobertura CF → HU

Cada criterio funcional del Feature queda cubierto por al menos una HU. Donde el CF describe un efecto de cotización que otro Feature consume, se anota la HU dueña y la consumidora.

### 5.1 F1 #15280

| CF | Criterio (resumen) | HU |
|---|---|---|
| F1-CF1 | Catálogo canónico distinto de clasificación FUR | F1-HU1, F1-HU3 |
| F1-CF2 | Clase RUNT se mapea primero al canónico | F1-HU2 |
| F1-CF3 | Super Admin mantiene mapeo OT → canónico por organismo | F1-HU1, F1-HU3 |
| F1-CF4 | Super Admin mantiene; consulta no carga; sin permiso nuevo | F1-HU1, F1-HU3 |
| F1-CF5 | Independiente de tarifas PN | F1-HU1 |
| F1-CF6 | Sin mapeo RUNT u OT → rubro organismo No disponible | F1-HU2 (señal); F4a-HU2 (rubro) |
| F1-CF7 | Clase del tarifario = canónico de la cadena | F1-HU2 |

### 5.2 F2 #15281

| CF | Criterio (resumen) | HU |
|---|---|---|
| F2-CF1 | Super Admin carga tarifario OT: tipo × clase, total | F2-HU2, F2-HU3, F2-HU4 |
| F2-CF2 | Se persiste el total; no se desglosan derechos para cotizar | F2-HU2, F2-HU3, F2-HU5 |
| F2-CF3 | Versionado por año America/Bogota; sin tarifario → No disponible | F2-HU1, F2-HU3, F2-HU5 |
| F2-CF4 | Super Admin marca impuesto o semaforización | F2-HU1, F2-HU5 |
| F2-CF5 | Cubre matrícula, traspaso y tipos activos; inactivo no se tarifa | F2-HU2, F2-HU3, F2-HU5 |
| F2-CF6 | Consulta no carga tarifarios; sin permiso nuevo | F2-HU1, F2-HU4 |
| F2-CF7 | No lee ni escribe tarifas PN | F2-HU1 |
| F2-CF8 | Gestor no escribe valor organismo; Super Admin sí | F2-HU2, F2-HU3, F2-HU4, F2-HU5 |
| F2-CF9 | Año tarifario nuevo nace vacío | F2-HU1, F2-HU5 |

Carga por plantilla 21 columnas, solo fila base, `SIN TIPO ACTIVO` y TOTAL 0 editable: F2-HU2, F2-HU3, F2-HU5 (diseño aprobado; no son CF literales del dump, sí decisiones vigentes).

### 5.3 F3 #15282

| CF | Criterio (resumen) | HU |
|---|---|---|
| F3-CF1 | Super Admin carga servicio FLIT por gestora, tipo y año | F3-HU1, F3-HU3 |
| F3-CF2 | Servicio FLIT no varía según OT | F3-HU1, F3-HU3 |
| F3-CF3 | Versionado por año; falta servicio → No disponible | F3-HU1 |
| F3-CF4 | Tabla SOAT por clase, tramo fijo y año | F3-HU2, F3-HU4 |
| F3-CF5 | Super Admin mantiene tabla SOAT | F3-HU2, F3-HU4 |
| F3-CF6 | Consulta no carga servicio ni SOAT; sin permiso nuevo | F3-HU1, F3-HU2, F3-HU3, F3-HU4 |
| F3-CF7 | No reutiliza ni modifica tarifas PN | F3-HU1, F3-HU2 |
| F3-CF8 | Servicio cubre matrícula, traspaso y tipos activos | F3-HU1, F3-HU3 |
| F3-CF9 | Falta cilindraje, tramo o tarifa → SOAT No disponible | F3-HU2 |
| F3-CF10 | Año nuevo de servicio o SOAT nace vacío | F3-HU1, F3-HU2, F3-HU4 |

### 5.4 F4a #15283

| CF | Criterio (resumen) | HU |
|---|---|---|
| F4a-CF1 | No se cotiza antes de existir el trámite | F4a-HU1 |
| F4a-CF2 | Placa/VIN: RUNT, comparendos, avalúo Fasecolda, prima SOAT paramétrica | F4a-HU1 |
| F4a-CF3 | Sin vehículo o VIN ausente: aviso y no hay cotización; matrícula elige OT | F4a-HU1 |
| F4a-CF4 | Traspaso: OT del vehículo, no se cambia | F4a-HU1 |
| F4a-CF5 | Organismo del tarifario del año; sin tarifa/OT/mapeo → No disponible | F4a-HU2 |
| F4a-CF6 | Rubro incalculable No disponible; total solo calculable; nadie digita | F4a-HU3 |
| F4a-CF7 | Traspaso + vendedor PN → retención 1 %; sin vendedor no hay retención | F4a-HU2 |
| F4a-CF8 | Base max(venta, avalúo); indicador; Fasecolda falla → retención No disponible | F4a-HU2 |
| F4a-CF9 | Servicio FLIT del año; si falta, No disponible | F4a-HU3 |
| F4a-CF10 | SOAT vencido suma renovación; vigente no; indeterminado No disponible | F4a-HU3 |
| F4a-CF11 | Comparendos vehículo/comprador/vendedor; dedupe; avisos; sin bloqueo nuevo | F4a-HU3 |
| F4a-CF12 | Total único con dos grupos; nada calculable → total cero | F4a-HU3 |
| F4a-CF13 | Impuesto no se suma; gate paz y salvo no se apaga | F4a-HU3 |
| F4a-CF14 | Valor de venta permanece en Datos comerciales | F4a-HU1 |
| F4a-CF15 | Total es estimación hasta conciliación | F4a-HU3 |
| F4a-CF16 | Distinta clase u OT cambian valor organismo si hay mapeo, OT y tarifa | F4a-HU2 |
| F4a-CF17 | No se usa motor ni tarifas PN | F4a-HU3 |
| F4a-CF18 | Se cotizan matrícula, traspaso y tipos activos | F4a-HU3 |
| F4a-CF19 | Cotizar no apaga gates SOAT, comparendos e impuesto | F4a-HU3 |

### 5.5 F4b #15284

| CF | Criterio (resumen) | HU |
|---|---|---|
| F4b-CF1 | Guardar total y conceptos; recotizar en borrador reemplaza | F4b-HU1, F4b-HU2 |
| F4b-CF2 | Snapshot legible fuera de borrador | F4b-HU3 |
| F4b-CF3 | Recotizar solo en borrador | F4b-HU2 |
| F4b-CF4 | Recotizar reconsulta, relee venta, tarifas del año de esa fecha | F4b-HU2 |
| F4b-CF5 | Recotizar no cambia valor de venta | F4b-HU2 |
| F4b-CF6 | Primera cotización en borrador con insumos del motor | F4b-HU1 |

### 5.6 F5 #15285

| CF | Criterio (resumen) | HU |
|---|---|---|
| F5-CF1 | Cotización en paso Resumen | F5-HU1 |
| F5-CF2 | Cotización en detalle | F5-HU2 |
| F5-CF3 | Consulta ve total y conceptos; no carga tarifarios | F5-HU1, F5-HU2 |
| F5-CF4 | Conceptos en dos grupos + total único | F5-HU1, F5-HU2 |
| F5-CF5 | No disponible; total solo calculable | F5-HU1, F5-HU2 |
| F5-CF6 | Aviso impuesto si aplica; no se suma | F5-HU1, F5-HU2 |
| F5-CF7 | Clase RUNT junto con canónica | F5-HU1, F5-HU2 |
| F5-CF8 | Matriz trámite × clase, celda usada, año de cotización | F5-HU1, F5-HU2 |
| F5-CF9 | Indicador venta menor al avalúo; no impide guardar comercial | F5-HU3 |
| F5-CF10 | Valor de venta sigue en comercial y no cambia al cotizar | F5-HU3 |
| F5-CF11 | Recotizar solo en borrador | F5-HU1 |
| F5-CF12 | Comparendos: advertir; sin bloqueo nuevo | F5-HU1 |
| F5-CF13 | Gestor no escribe total ni valor organismo | F5-HU1 |
| F5-CF14 | Cada rubro nombra su fuente | F5-HU1 |
| F5-CF15 | Detalle muestra conciliación vigente junto al rubro organismo | F5-HU2 (lectura); F7-HU2 (registro) |
| F5-CF16 | Total estimación hasta conciliar; conciliación cubre rubro organismo | F5-HU1, F5-HU2 |

### 5.7 F6 #15286

| CF | Criterio (resumen) | HU |
|---|---|---|
| F6-CF1 | Sección de simulación en Plataforma | F6-HU2 |
| F6-CF2 | Solo Super Admin | F6-HU1, F6-HU2 |
| F6-CF3 | Consulta por placa; pide tipo, gestora, venta y documentos; sin VIN; OT del RUNT | F6-HU1, F6-HU2 |
| F6-CF4 | Simular no crea trámite ni radicado | F6-HU1, F6-HU2 |
| F6-CF5 | Motor con excepciones de simulador | F6-HU1 |
| F6-CF6 | No escribe cotización en trámite existente | F6-HU1 |
| F6-CF7 | Retención con venta, avalúo y vendedor pedido; sin avalúo No disponible | F6-HU1 |
| F6-CF8 | Comparendos placa y documentos; sin documento No disponible; dedupe | F6-HU1 |
| F6-CF9 | Matrícula sin placa no se cotiza en simulador | F6-HU1, F6-HU2 |
| F6-CF10 | RUNT sin organismo → rubro organismo No disponible | F6-HU1 |

### 5.8 F7 #15287

| CF | Criterio (resumen) | HU |
|---|---|---|
| F7-CF1 | Super Admin registra conciliación si hay cotización | F7-HU1, F7-HU2 |
| F7-CF2 | Solo Super Admin; consulta no ejecuta | F7-HU1, F7-HU2 |
| F7-CF3 | Valor numérico; no se exige archivo | F7-HU1, F7-HU2 |
| F7-CF4 | Compara contra rubro organismo, no contra el total | F7-HU1 |
| F7-CF5 | Historial; última vigente; antes el total es estimación | F7-HU1, F7-HU2 |
| F7-CF6 | No altera valor de venta | F7-HU1 |
| F7-CF7 | Organismo No disponible: no se completa y se informa | F7-HU1 |
| F7-CF8 | No liquida impuesto ni semaforización | F7-HU1 |
| F7-CF9 | Se guarda aparte de Datos comerciales | F7-HU1, F7-HU2 |
| F7-CF10 | Solo en aprobado | F7-HU1, F7-HU2 |
| F7-CF11 | Vuelta a borrador y recotiza: historial se conserva, deja de ser comparable | F7-HU1 |

**Cobertura:** 7+9+10+19+6+16+10+11 = **88 criterios funcionales**, todos mapeados. Ningún CF queda huérfano.

---

## 6. Orden de implementación sugerido (tras aprobación y creación)

1. F1 (catálogo y cadena)  
2. F2 (tarifario) y F3 (servicio + SOAT) en paralelo; F3-HU2 espera clases de F1  
3. F4a (motor)  
4. F4b (persistencia)  
5. F5 (UI) y F6 (simulador; F6 solo exige F4a, conviene F2/F3 cargados)  
6. F7 (conciliación; exige F4b; la lectura en detalle de F5-CF15 se completa con F7)

Gates que este borrador **no** ejecuta: crear HUs, tag DOR, Refinement, activar Feature o HU, publicar Discussion.

---

## 7. Confirmación de sistemas externos

- No se invocó Azure DevOps (MCP ni REST).  
- No se crearon Historias de Usuario.  
- No se activó ningún Feature.  
- No se cambió iteración, AssignedTo ni tags.  
- No se escribió código de producto.  
- No se leyeron `.env*` ni `context/muestras/`.

**Siguiente paso humano:** aprobar o ajustar este borrador. Solo entonces, y con `sistemas-externos` habilitado, se crean las HUs con `flit-crear-hu`.
