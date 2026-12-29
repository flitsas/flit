# Diseño técnico: Épica #15203 — Cotizar el trámite de compañía

**Fecha**: 2026-12-29  
**Estado**: aprobado por el humano, con carga por plantilla. Decisiones de plantilla cerradas el 29 dic 2026 (variantes = fila base; SIN TIPO ACTIVO no cotiza hasta existir el tipo; TOTAL EN CERO = No disponible editable; reimportar retira filas ausentes; bloques PDF no se cotizan). El resto del diseño aprobado se mantiene.  
**Autor**: architecture-agent  
**Épica**: #15203  
**Features**: #15280 F1 · #15281 F2 · #15282 F3 · #15283 F4a · #15284 F4b · #15285 F5 · #15286 F6 · #15287 F7  
**ADRs**: `docs/decisions/ADR-0104-tarifario-compania-catalogo-canonico-tablas-anuales.md` (Propuesto, enmendado por carga de plantilla) · `docs/decisions/ADR-0105-cotizacion-compania-snapshot-fuera-de-field-values.md` (Propuesto)  
**Análisis de plantillas**: `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md`  
**Publicación ADO Wiki**: no (pedido explícito de esta fase)

Este documento no implementa, no descompone HUs y no marca ADR como Aceptado. El DDL fino lo materializa `database-agent` después. Persona Natural queda fuera de alcance.

---

## 1. Contexto

El wizard de compañía no cotiza. El detalle comercial muestra `valor_venta` y rubros legacy, no un total de trámite. La épica pide un total único, sin digitación, armado con:

- lo que cobra el organismo (fila de plantilla del año × OT; lookup de cotización por tipo FLIT × clase cuando la fila es cotizable; el rubro usa **TOTAL**);
- retención 1 % en traspaso si el vendedor es persona natural;
- servicio FLIT de la gestora por tipo;
- SOAT de renovación si está vencido;
- comparendos (vehículo + comprador + vendedor).

Impuesto/semaforización se informa y **no se suma**. El total es estimación hasta conciliar contra la factura del organismo.

Fuentes de verdad de este diseño:

- `docs/ado-drafts/epic-15203/analisis-para-plan-implementacion.md` §8.1 (manda sobre lecturas ambiguas de §8)
- `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md` (plantillas 2025 de 8 OT)
- `docs/cotizacion-tramite/tarifas-por-ot/*.xlsx`
- `docs/ado-drafts/epic-15203/dictamen-fur-cotizacion.md` (NO_IMPACTA FUR; no pisar `valor_venta`; no inventar casillas)
- `.cursor/state/epic-15203-explore-brief.json`
- ADRs aceptados citados por archivo: `ADR-0022-estados-negocio-ciclo-vida-tramite.md`, `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md`, `ADR-0032-regeneracion-consolidado-tras-rechazo.md`

`.cursor/state/epic-15203-feature-v2.3.md` existe y el delta es corto: se usan §8.1 y los títulos/IDs de los Features ya creados.

### 1.1 Decisiones de producto que el diseño respeta

| Tema | Decisión |
|---|---|
| Recotizar | Solo en `borrador` (`ADR-0022-estados-negocio-ciclo-vida-tramite.md`) |
| Snapshot | Legible fuera de borrador; no persistir en `field_values` |
| Conciliar | Solo `aprobado`; historial; última vigente; aparte de Datos comerciales |
| Rubro incalculable | **No disponible**; total = suma de calculables |
| Base 1 % | `max(venta, avalúo sugerido Fasecolda)`; redondeo al peso; venta < avalúo solo indicador |
| Año | Calendario America/Bogota; año nuevo nace vacío |
| Mapeo clases | RUNT → canónico plataforma; si OT nombra distinto, OT → canónico por organismo. Canónicos de plantilla: `CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA` |
| Carga tarifario | Plantilla estándar de 21 columnas; OT por código del título; grano `(año, ot, código trámite, variante, clase)` |
| SOAT | Clase × tramo fijo cilindraje × año |
| Comparendos | Vehículo + comprador + vendedor; dedupe por número; sin número se suma igual; cotización solo advierte |
| Simulador | Super Admin; sin instancia; placa + insumos; OT del RUNT; sin VIN; matrícula sin placa no se simula |
| Matrícula en trámite | VIN; gestor elige OT |
| Persona Natural | Fuera de alcance |
| Gates | SOAT / SIMIT / impuesto no se apagan |
| FUR | No tocar overlay, casillas, firmas, observaciones ni mandato |

### 1.2 Hechos de código que condicionan el diseño

- Paso terminal del wizard: `WizardStep.key === 'fur'` (`TramiteWizard` / `FirmaFurStep`).
- Consultas de trámite: `POST /api/v1/tramites/instances/{id}/consultations/{templateCode}` — viven dentro de una instancia.
- Avalúo: `GET /instances/{id}/commercial/suggested-value` vía `IAvaluoSugeridor` (Fasecolda principal). El mapper RUNT **no** hidrata avalúo.
- RUNT hidrata `vehicle_class`, `transit_office_name`, `vehicle_engine_displacement`, vigencia SOAT. No hidrata prima SOAT.
- Comparendos: consultas aparte (SIMIT / kyverum_fines / flit_fines); `FinesCheckFactory` suma `totalPagar`.
- `trg_field_value_immutable`: fuera de `borrador` (y excepciones puntuales) no se escriben `field_values`.
- `PUT .../commercial` solo en borrador o subsanación; `valor_venta` alimenta compraventa/FUR comercial, no la cotización.
- OT traspaso: `ITransitOfficeResolver` por nombre RUNT; si no casa, no se inventa id (`ADR-0027-ot-traspaso-fijado-runt-sin-cambio-manual.md`).
- Tipos de documento de actor: `CC`, `CE`, `NIT`, `PAS`, `TI`, `PPT`. Persona natural ⇔ tipo ≠ `NIT`.
- Super Admin: `AdminAuthorization.SuperAdminPolicy`. Dock Plataforma ya es `superAdminOnly` en las entradas de núcleo.
- Consultas/avalúos: core-api pide a core-consultas (`IAvaluoSugeridor`); no se añaden proveedores nuevos.

---

## 2. Alternativas evaluadas (épica completa)

### Opción 1 — Extender tarifas y cotizador de Persona Natural

Reusar `admin.persona_natural_tariffs` y `CotizadorPersonaNatural`, añadiendo clase y conceptos.

**Pros:**
- Super Admin ya carga tarifas PN.
- El precedente “no inventar precio” existe.
- Menos DDL inicial.

**Contras:**
- PN no tiene clase de vehículo ni llave de año calendario.
- Servicio FLIT de PN puede variar por organismo; compañía lo pide por gestora e independiente del OT.
- El PO prohibió reutilizar el modelo PN (§8.12).
- No cubre SOAT, comparendos, retención ni snapshot de trámite de compañía.

**Esfuerzo:** M  
**Riesgos:** romper el portal PN; cotización de compañía incompleta; contradice decisión de producto.

### Opción 2 — Modelo de compañía propio + snapshot en tablas + motor único (recomendada)

Catálogo canónico, tarifarios anuales, `CotizadorCompania` puro, persistencia en `procedure_instance_quotes`, UI en Resumen/detalle, simulador sin instancia, conciliación aparte.

**Pros:**
- Cubre los 8 Features con un solo modelo de datos.
- Independiente de PN.
- Snapshot legible fuera de borrador (ADR-0041 / ADR-0105).
- Recotizar y conciliar respetan ADR-0022.
- Reutiliza consultas, avalúo, resolver de OT y policies Super Admin.

**Contras:**
- Más tablas y pantallas Super Admin.
- Año vacío deja rubros No disponible hasta la carga.
- El simulador exige un camino de consulta sin instancia.

**Esfuerzo:** L  
**Riesgos:** OT no resuelto por nombre; mapeo de clase incompleto; proveedor caído (rubro No disponible, gates intactos).

### Opción 3 — Calcular al vuelo en cada GET, persistir solo el total en comercial

**Pros:**
- Siempre alineado con tarifas vigentes.
- Poca persistencia.

**Contras:**
- Cada lectura dispara consultas cobradas.
- El total cambiaría fuera de borrador si cambian tarifas; la conciliación perdería el rubro organismo.
- Mezclaría cotización con `valor_venta`.
- `field_values` / comercial no se escriben en `aprobado`.

**Esfuerzo:** M  
**Riesgos:** totales no reproducibles; violación del dictamen FUR y de ADR-0022.

### Recomendación

**Opción 2.** Es la única que cumple a la vez: modelo independiente de PN, clase canónica, año America/Bogota, snapshot legible, recotizar solo en borrador, conciliar solo en aprobado y no tocar FUR ni `valor_venta`. Queda documentada en ADR-0104 y ADR-0105, ambos **Propuesto**.

---

## 3. Arquitectura de la solución

```
Super Admin                    Gestor compañía                 Super Admin
  F1 clases/mapeos               Wizard paso fur                 F6 simulador
  F2 tarifario OT + impuesto     F5 UI cotización                (sin instancia)
  F3 servicio FLIT + SOAT        Detalle (lectura snapshot)
           \                       |  F4a motor + F4b persistencia
            \                      v
             +-------- CotizadorCompania (puro) --------+
             |  lee tarifas ADR-0104                    |
             |  lee insumos: RUNT, SIMIT, Fasecolda,    |
             |  commercial.valor_venta, actores         |
             +------------------------------------------+
                                   |
                    procedure_instance_quotes (F4b)
                                   |
                    F7 conciliación (solo aprobado)
```

Bounded contexts:

| Contexto | Schema | Dueño |
|---|---|---|
| Catálogo canónico y tramos SOAT | `catalogs` | Super Admin |
| Años, tarifario OT, SOAT, servicio FLIT | `admin` | Super Admin |
| Snapshot, líneas, conciliación | `tramites` | Trámite de compañía |
| Datos comerciales (`valor_venta`) | `tramites.procedure_instance_commercial` | Sin cambio de contrato |
| Consultas externas | core-consultas / módulo Consultas | Reúso, sin modelo nuevo de tarifa |

Motor: clase de dominio pura `CotizadorCompania` en `Flit.Tramites.Domain`. Recibe insumos ya resueltos. No llama proveedores. No usa `CotizadorPersonaNatural`.

Año de tarifa: `TimeZoneInfo` `America/Bogota` sobre `quoted_at`. Recotizar el 1 de enero usa el año nuevo (vacío hasta carga).

---

## 4. Diseño por Feature

### 4.1 F1 #15280 — Catálogo canónico de clases y mapeo

**Objetivo.** Toda clase RUNT cotizable resuelve a una clase canónica de plataforma. Si el organismo nombra distinto, hay un segundo mapa OT → canónico.

**Cadena (obligatoria):**

1. Normalizar texto RUNT (`Trim`, mayúsculas, sin tildes) → `catalogs.runt_vehicle_class_maps`.
2. Obtener `vehicle_tariff_class_id` canónico.
3. Si el OT tiene filas en `catalogs.transit_office_vehicle_class_maps`, validar que la clase canónica existe en el tarifario de ese OT; el mapa OT traduce **etiquetas del organismo** hacia el mismo canónico (carga de matriz y resaltado). El lookup de tarifa usa siempre el id canónico.

**No reutilizar** `tramites.vehicle_classification_fur` (otro propósito: plantilla FUR).

**UI Super Admin:** `/admin/plataforma/clases-tarifario` — clases, mapa RUNT, mapa por OT. Tablas con filtros por columna.

**Fallo de mapeo:** rubro organismo = No disponible (no se inventa clase). La UI muestra clase RUNT y, si hay, clase canónica.

**Canónicos de tarifario (plantilla):** `CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA`. No usar códigos `CAR` / `MOTORCYCLE` / `TRAILER`. El mapa RUNT traduce p. ej. `AUTOMOVIL` → `CARRO`, `MOTOCICLETA` → `MOTO`.

### 4.2 F2 #15281 — Tarifario organismo por año + impuesto/semaforización + carga por plantilla

**Objetivo.** Super Admin carga el tarifario de cada organismo y año **desde la plantilla estándar de 21 columnas**, conserva todas las filas (incluidas `SIN TIPO ACTIVO` y `VARIANTE`) y el flag `charges_tax_or_semaforizacion`. El detalle de estructura, grano y huecos está en `analisis-plantillas-tarifario.md`.

**Por qué cambió el modelo.** El grano aprobado `(año, ot, procedure_type, clase) → amount_cop` no puede cargar las plantillas: pierde código de trámite del OT, variante, desglose y filas sin tipo FLIT activo.

**Carga:**
- Plantilla: hoja `Tarifas`, filas 1–4 fijas, 21 encabezados. Año y código OT salen del título `Tarifas {OT} {año} (código {codigo_ot})`.
- OT = `catalogs.transit_offices.code`. Si la carga es desde el hub, el código del título debe coincidir con ese OT.
- Upsert idempotente por `(tariff_year, transit_office_id, template_procedure_code, variant, vehicle_tariff_class_id)`. `variant` vacía = `''`.
- Se conservan las 21 columnas + lote. `NO APLICA` en conceptos → NULL (suma cero solo para CONTROL). `PÁGINA` es texto.
- Preview y confirmación. Reimportar el mismo archivo no duplica.
- Reimportar el mismo OT+año: se retiran del tarifario vigente las filas que ya no vienen en el archivo; se conserva el historial del lote anterior.
- Parser: `DocumentFormat.OpenXml` (ya en el repo). Sin ClosedXML/EPPlus.
- Año nuevo sigue naciendo vacío hasta la primera carga.

**Lookup de cotización (motor):**
- Fila con `procedure_type_id` resuelto desde `TIPO EN FLIT` = tipo de la instancia, misma clase canónica, `variant = ''`, `total_cop` no nulo y `> 0`. `flit_type_raw` conserva el texto original (`SIN TIPO ACTIVO` / `VARIANTE` / código).
- Rubro organismo = **TOTAL** (la épica: el total ya incluye derechos/RUNT/Ministerio). El desglose se guarda y se puede mostrar; no se recotiza sumando conceptos.
- `SIN DESGLOSE` con TOTAL > 0 y fila base: cotiza con TOTAL.
- `FALTA TOTAL` o `TOTAL EN CERO`: se carga; rubro organismo **No disponible**. Super Admin puede corregir el TOTAL por la interfaz, incluido pasar de 0 o vacío a un valor. Si la fila queda con total > 0 y es cotizable (tipo FLIT real + variante vacía), ya puede usarse al cotizar.
- `SIN TIPO ACTIVO`: se carga y se ve en Super Admin; no se cotiza hasta que exista el tipo FLIT.
- `VARIANTE` (incluye «Bloque N del PDF», artefactos de extracción): se carga y **no** se usa al cotizar. Por ahora solo la fila base. Si no hay fila base cotizable → No disponible.

**Otras reglas que se mantienen:**
- Año = cabecera `admin.company_tariff_years`. Crear 2027 inserta el año **sin filas**.
- Fila cotizable ausente → rubro organismo No disponible. El copy de la épica se muestra en esa línea; el total sigue con los demás rubros calculables.
- Flag de impuesto vive en cabecera organismo × año (no viene en la plantilla). Si es true, aviso; el valor **no** entra al total.
- Tipos cotizables: cualquier `tramites.procedure_types` con `is_active = true`, siempre que exista fila de plantilla mapeada.

**UI:** pestaña Tarifario en `/admin/transit-offices/[id]/tarifario`. Selector de año. Descarga de plantilla. Upload + preview + confirmar. Tabla de filas (21 campos + CONTROL) con filtros por columna, incluidas variantes, bloques PDF y `SIN TIPO ACTIVO`. Flag de impuesto en la misma pestaña. Edición puntual Super Admin: puede corregir un TOTAL (incluido pasar de 0 a un valor); si la fila queda cotizable, el motor ya la usa. La plantilla sigue siendo la vía masiva.

### 4.3 F3 #15282 — Servicio FLIT + tabla SOAT

**Servicio FLIT:** `admin.company_flit_service_tariffs` por `(tariff_year, tenant_id gestora, procedure_type_id)`. Super Admin lo carga en la ficha de compañía. No depende del organismo. Ausente → rubro No disponible (no hay valor por defecto 45 000 de la demo).

**SOAT:** `admin.soat_renewal_tariffs` por `(tariff_year, vehicle_tariff_class_id, soat_displacement_band_id)`. Tramos fijos de plataforma. Cilindraje = `vehicle_engine_displacement` hidratado. Si SOAT vigente: rubro `not_applicable` (no suma). Si vencido y hay celda: se suma renovación. Si vencido y falta celda o cilindraje: No disponible. SOAT no es producto; solo vigencia + valor de renovación parametrizado.

**UI:** `/admin/plataforma/tarifas-soat` y sección Servicio FLIT en `/admin/companies/[tenantId]`.

### 4.4 F4a #15283 — Motor de cotización e insumos

**Entrada del motor (trámite):**

| Insumo | Fuente |
|---|---|
| Tipo | `procedure_instances.procedure_type_id` |
| OT | Traspaso: RUNT + `ITransitOfficeResolver`. Matrícula: OT elegido por el gestor. Otros: el de la instancia |
| Clase | RUNT `vehicle_class` → F1 |
| Cilindraje | `vehicle_engine_displacement` |
| SOAT vigencia | certificación canónica / `soat_estado` (ADR-0041); no se apaga `SoatGate` |
| Avalúo | sugerido Fasecolda (`GetSuggestedCommercialValueHandler` / `suggested_value` si ya persistido; al recotizar se reconsulta) |
| Venta | `procedure_instance_commercial.valor_venta` (solo lectura) |
| Vendedor PN | actor vendedor; `document_type != NIT` |
| Comparendos | vehículo (placa) + comprador + vendedor; detalle con número y valor |
| Año | America/Bogota de `quoted_at` |
| Gestora | `tenant_id` de la instancia |

**Fórmula:**

```
año = año_calendario(America/Bogota, quoted_at)
clase = mapear(RUNT → canónico [→ validar OT])

organismo     = TOTAL de fila plantilla cotizable(año, ot, tipo FLIT, clase, variante vacía)  o unavailable
retencion     = si traspaso Y vendedor PN:
                  round_peso(0.01 * max(venta, avaluo_fasecolda))
                si no aplica: not_applicable
                si falta base: unavailable
servicio      = tarifa FLIT(año, tenant, tipo)            o unavailable
soat          = si vencido: tabla SOAT(año, clase, tramo) o unavailable
                si vigente: not_applicable
comparendos   = suma dedupe(número) + suma(sin número)    o unavailable si consulta falló
                si cero: not_applicable (0, no suma)

total = suma(amount de líneas calculated)
aviso_impuesto = flag organismo×año
venta_menor_avaluo = venta < avaluo (solo indicador; no bloquea comercial)
```

Redondeo 1 %: `MidpointRounding.AwayFromZero` al peso entero.

Comparendos: un mismo número en vehículo, comprador y vendedor suma **una** vez. Sin número: se suma igual. La cotización **advierte**; no bloquea crear ni sustituye `ComparendosBloquean` al radicar.

Vehículo no encontrado: no hay cotización (error de consulta, no snapshot con total inventado).

**No bloquea** por falta de un rubro. Sí informa.

### 4.5 F4b #15284 — Persistencia y recotización

- `POST /instances/{id}/quote` crea o recotiza. Solo `borrador`. Recotizar reconsulta avalúo y consultas, relee venta, inserta nueva fila `is_current` y deja la anterior en historial.
- `GET /instances/{id}/quote` devuelve la vigente (y opcionalmente historial). Permitido fuera de borrador.
- Al salir de `borrador`, lifecycle fija `frozen_at`.
- No escribe `field_values` ni `valor_venta`.
- No baja flags de consolidado (ADR-0032): la cotización no es expediente FUR.
- Si el trámite vuelve a `borrador` (`rechazado → borrador`), se permite recotizar de nuevo; `frozen_at` se limpia en esa reapertura de cotización.

Estados en los que **no** se recotiza: `preparado`, `preasignacion`, `asignado`, `entregado`, `aprobado`, `rechazado` (aunque `subsanacion_activa`), `anulado`, `revocado`.

### 4.6 F5 #15285 — UI Resumen y detalle

**Wizard:** bloque de cotización en el paso `fur` (Resumen), **debajo** de la decisión documental y **separado** de Datos comerciales. No se inserta en overlay FUR.

Contenido (alineado a la demo, kit FLIT):
1. Vehículo: placa o VIN, clase RUNT + clase canónica, OT, avalúo.
2. Conceptos: Costo del trámite (organismo, retención si aplica, servicio FLIT) y Para poder hacer el trámite (SOAT, comparendos).
3. Total único. Rubro No disponible visible. Aviso de impuesto si aplica.
4. Indicador venta < avalúo si aplica.
5. Matriz tipo FLIT × clase con la fila base (variante vacía) resaltada. Las variantes cargadas no alteran el total.
6. Advertencia de comparendos (no sustituye gates).
7. Botón Cotizar / Recotizar solo en borrador.

Estados: vacío (aún no cotizado), carga, error de consulta, lleno.

**Detalle:** tarjeta nueva `TramiteDetalleCotizacion` hermana de `TramiteDetalleComercial`, no dentro de ella. Spec visual: skill `flit-detalle-tramite`. Matriz también en detalle (§8.1).

Copy tarifa faltante (unificado con la épica): «No hay cotización: falta la tarifa de lo que cobra el organismo para este trámite y clase de vehículo» — aplicado al **rubro** organismo; el resto del bloque sigue.

### 4.7 F6 #15286 — Simulador Super Admin

- Ruta: `/admin/plataforma/simulador-cotizacion`, dock Plataforma, `superAdminOnly`.
- `POST /api/v1/admin/plataforma/quote-simulations`.
- Entrada: **placa** (obligatoria), tipo, `companyTenantId` (gestora), `valorVenta` y documentos de comprador/vendedor cuando el tipo lo requiera.
- **Sin VIN.** Matrícula sin placa **no** se simula (422 `simulacion_requiere_placa`).
- OT: el del RUNT de la placa (resolver contra catálogo; Super Admin no usa grants de una gestora para inventar OT).
- No crea instancia, no escribe snapshot de trámite, no hidrata `field_values`.
- Misma fórmula `CotizadorCompania`.
- Consultas: reutilizar proveedores/cadena actuales en modo lectura, sin persistir trámite. Medición de consumo: tenant de la gestora elegida + actor Super Admin.
- PII: documentos solo en el request; no persistir simulación; no loguear placa ni documentos.

### 4.8 F7 #15287 — Conciliación

- Solo Super Admin, solo `status = aprobado`.
- Super Admin registra `invoice_amount_cop` (valor de la factura del organismo). El sistema compara contra `organism_amount_cop` de la cotización vigente (snapshot congelado).
- `difference_cop = invoice - quoted`. No edita comercial ni `field_values`.
- Re-conciliar: nueva fila; la anterior `is_current = false`. Historial visible.
- UI: en detalle del trámite, sección Conciliación, visible Super Admin, separada de Datos comerciales y de la tarjeta de cotización (esta última de solo lectura).

---

## 5. Sequence diagrams

### 5.1 Cotizar (trámite en borrador, Resumen)

```mermaid
sequenceDiagram
    actor Gestor
    participant UI as Wizard paso fur
    participant API as core-api
    participant Cons as core-consultas
    participant Motor as CotizadorCompania
    participant DB as PostgreSQL

    Gestor->>UI: Abre Resumen / pulsa Cotizar
    UI->>API: POST /instances/{id}/quote
    API->>DB: Carga instancia, actores, commercial, field_values
    alt status != borrador
        API-->>UI: 409 cotizacion_solo_borrador
    else vehículo no consultable
        API->>Cons: RUNT placa o VIN
        Cons-->>API: not found / error
        API-->>UI: 422 vehiculo_no_encontrado
    else
        API->>Cons: RUNT + SIMIT actores + avalúo Fasecolda
        Cons-->>API: clase, OT, cilindraje, SOAT, comparendos, avalúo
        API->>DB: Lee mapeo clases, tarifario año, SOAT, servicio FLIT
        API->>Motor: Insumos resueltos
        Motor-->>API: Líneas + total (calculable)
        API->>DB: Inserta quote is_current + lines
        Note over API,DB: No escribe field_values ni valor_venta
        API-->>UI: 200 QuoteDto
        UI-->>Gestor: Conceptos, total, matriz, avisos
    end
```

### 5.2 Recotizar (solo borrador)

```mermaid
sequenceDiagram
    actor Gestor
    participant UI as Wizard o detalle
    participant API as core-api
    participant Cons as core-consultas
    participant Motor as CotizadorCompania
    participant DB as PostgreSQL

    Gestor->>UI: Recotizar
    UI->>API: POST /instances/{id}/quote
    API->>DB: Lee status
    alt status != borrador
        API-->>UI: 409 cotizacion_solo_borrador
    else
        API->>Cons: Reconsulta RUNT, SIMIT, avalúo
        API->>DB: Relee valor_venta y actores
        API->>Motor: Recalcula con año America/Bogota actual
        API->>DB: Marca quote anterior is_current=false
        API->>DB: Inserta nueva quote + lines
        Note over API,DB: Historial conservado; valor_venta intacto
        API-->>UI: 200 QuoteDto nuevo total
    end
```

### 5.3 Simular (Super Admin, sin instancia)

```mermaid
sequenceDiagram
    actor SA as Super Admin
    participant UI as Simulador Plataforma
    participant API as core-api
    participant Cons as core-consultas
    participant Motor as CotizadorCompania
    participant DB as PostgreSQL

    SA->>UI: Placa + tipo + gestora + insumos
    UI->>API: POST /admin/plataforma/quote-simulations
    alt sin placa o pide VIN / matrícula sin placa
        API-->>UI: 422 simulacion_requiere_placa
    else
        API->>Cons: RUNT por placa
        Cons-->>API: clase, OT RUNT, cilindraje, SOAT
        API->>Cons: SIMIT comprador/vendedor si hay documentos
        API->>Cons: Avalúo Fasecolda
        API->>DB: Tarifas año + servicio FLIT de la gestora
        API->>Motor: Misma fórmula
        Motor-->>API: Líneas + total
        Note over API: No crea procedure_instance ni quote persistida
        API-->>UI: 200 SimulationQuoteDto
    end
```

### 5.4 Conciliar (Super Admin, solo aprobado)

```mermaid
sequenceDiagram
    actor SA as Super Admin
    participant UI as Detalle trámite
    participant API as core-api
    participant DB as PostgreSQL

    SA->>UI: Registrar valor factura organismo
    UI->>API: POST /instances/{id}/quote/reconciliations
    API->>DB: Lee status y quote vigente
    alt no Super Admin
        API-->>UI: 403
    else status != aprobado
        API-->>UI: 409 conciliacion_solo_aprobado
    else sin cotización vigente
        API-->>UI: 422 cotizacion_ausente
    else
        API->>DB: is_current=false en conciliación previa
        API->>DB: Inserta reconciliation (factura vs rubro organismo)
        Note over API,DB: No toca commercial ni field_values
        API-->>UI: 200 ReconciliationDto + historial
    end
```

---

## 6. Contrato API (OpenAPI propuesto)

No se edita `contracts/openapi/core-api.v1.yaml` en esta fase. Paths a añadir cuando se implemente (tag nuevo `Trámites · Cotización` y `Admin · Plataforma · Cotización`):

### 6.1 Catálogo y tarifas (Super Admin, `SuperAdminPolicy`)

| Método | Path | Feature |
|---|---|---|
| GET/POST | `/api/v1/admin/plataforma/vehicle-tariff-classes` | F1 |
| PATCH | `/api/v1/admin/plataforma/vehicle-tariff-classes/{id}` | F1 |
| GET/PUT | `/api/v1/admin/plataforma/runt-vehicle-class-maps` | F1 |
| GET/PUT | `/api/v1/admin/transit-offices/{id}/vehicle-class-maps` | F1 |
| GET/POST | `/api/v1/admin/plataforma/company-tariff-years` | F2 (crear año vacío) |
| GET | `/api/v1/admin/plataforma/ot-tariff-template` | F2 descarga plantilla vacía 21 columnas |
| GET | `/api/v1/admin/transit-offices/{id}/tariffs/{year}` | F2 filas cargadas + flag impuesto |
| PUT | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/settings` | F2 flag impuesto/semaforización |
| PATCH | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/rows/{rowId}` | F2 edición puntual; Super Admin puede corregir TOTAL (0 → valor). Si queda cotizable, entra al lookup |
| POST | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/imports/preview` | F2 preview xlsx (multipart) |
| POST | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/imports/{importId}/confirm` | F2 upsert idempotente |
| GET | `/api/v1/admin/transit-offices/{id}/tariffs/{year}/imports` | F2 historial de lotes |
| GET/PUT | `/api/v1/admin/plataforma/soat-renewal-tariffs/{year}` | F3 |
| GET | `/api/v1/admin/plataforma/soat-displacement-bands` | F3 |
| GET/PUT | `/api/v1/admin/companies/{tenantId}/flit-service-tariffs/{year}` | F3 |

### 6.2 Cotización de trámite (quien consulta el trámite; escritura en borrador)

| Método | Path | Notas |
|---|---|---|
| GET | `/api/v1/tramites/instances/{id}/quote` | Snapshot vigente; 404 si nunca se cotizó |
| GET | `/api/v1/tramites/instances/{id}/quote/history` | Historial de recotizaciones |
| POST | `/api/v1/tramites/instances/{id}/quote` | Cotizar o recotizar; 409 si no es `borrador` |

`QuoteDto` (campos mínimos): `id`, `quotedAt`, `tariffYear`, `totalCop`, `lines[]` (`concept`, `status` calculated\|unavailable\|not_applicable, `amountCop`, `label`, `warning`), `taxOrSemaforizacionNotice`, `saleBelowAppraisal`, `runtClass`, `canonicalClass`, `matrix` (tipo FLIT × clase, fila cotizable usada), `organismBreakdown` (conceptos de la fila, informativo), `frozenAt`.

Errores: `ProblemDetails` con `title` = código (`cotizacion_solo_borrador`, `vehiculo_no_encontrado`, `conflicto_concurrencia`).

### 6.3 Simulador

| Método | Path |
|---|---|
| POST | `/api/v1/admin/plataforma/quote-simulations` |

Body: `plate`, `procedureTypeId`, `companyTenantId`, `valorVenta?`, `buyerDocumentType?`, `buyerDocumentNumber?`, `sellerDocumentType?`, `sellerDocumentNumber?`. Prohibido `vin`.

### 6.4 Conciliación

| Método | Path |
|---|---|
| GET | `/api/v1/tramites/instances/{id}/quote/reconciliations` |
| POST | `/api/v1/tramites/instances/{id}/quote/reconciliations` |

Body POST: `invoiceAmountCop`, `note?`. 409 `conciliacion_solo_aprobado`. Super Admin.

Permisos: no se crea permiso nuevo. Lectura de quote = misma autorización que `GET .../commercial`. Escritura de tarifas, simulador y conciliación = `SuperAdminPolicy`. Quien solo consulta no carga tarifarios.

---

## 7. Modelo de datos conceptual

```
catalogs.vehicle_tariff_classes 1──* catalogs.runt_vehicle_class_maps
catalogs.vehicle_tariff_classes 1──* catalogs.transit_office_vehicle_class_maps *──1 catalogs.transit_offices
catalogs.ot_tariff_procedure_codes   -- códigos de plantilla (MATRICULA_INICIAL, TRASPASO, …)
catalogs.soat_displacement_bands

admin.company_tariff_years 1──* admin.transit_office_year_settings *──1 catalogs.transit_offices
admin.company_tariff_years 1──* admin.transit_office_tariff_imports *──1 catalogs.transit_offices
admin.transit_office_tariff_imports 1──* admin.transit_office_tariff_rows
        grano: (year, office, template_procedure_code, variant, canonical_class)
        conserva 21 columnas; lookup cotizable: tipo FLIT × clase × variante vacía → TOTAL
admin.company_tariff_years 1──* admin.soat_renewal_tariffs
        (year, canonical_class, band) → amount_cop
admin.company_tariff_years 1──* admin.company_flit_service_tariffs *──1 identity.tenants
        (year, tenant, procedure_type) → amount_cop

tramites.procedure_instances 1──* tramites.procedure_instance_quotes
tramites.procedure_instance_quotes 1──* tramites.procedure_instance_quote_lines
tramites.procedure_instances 1──* tramites.procedure_instance_quote_reconciliations
        (compara invoice vs quote.organism_amount_cop)
```

`procedure_instance_commercial.valor_venta` se lee; no se altera.

### 7.1 DDL de referencia (borrador para database-agent)

Alineado al checklist §A. Excepciones a documentar en el PR de schema: A4/A10/A11 en tablas globales; A14 (`bigint` COP, precedente PN); A6 sin soft-delete en historial de tarifas/cotizaciones/conciliaciones (se cierran o se marcan no vigentes, no se borran).

```sql
-- F1 catálogo canónico (global, A20)
CREATE TABLE catalogs.vehicle_tariff_classes (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_vehicle_tariff_classes PRIMARY KEY (id),
    code varchar(40) NOT NULL,
    name varchar(80) NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}',
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_vehicle_tariff_classes_code UNIQUE (code)
);

CREATE TABLE catalogs.runt_vehicle_class_maps (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_runt_vehicle_class_maps PRIMARY KEY (id),
    runt_class_normalized varchar(80) NOT NULL,
    vehicle_tariff_class_id uuid NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_runt_vehicle_class_maps_runt UNIQUE (runt_class_normalized),
    CONSTRAINT fk_runt_vehicle_class_maps_vehicle_tariff_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX ix_runt_vehicle_class_maps_class ON catalogs.runt_vehicle_class_maps (vehicle_tariff_class_id);

CREATE TABLE catalogs.transit_office_vehicle_class_maps (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_vehicle_class_maps PRIMARY KEY (id),
    transit_office_id uuid NOT NULL,
    ot_class_normalized varchar(80) NOT NULL,
    vehicle_tariff_class_id uuid NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_transit_office_vehicle_class_maps UNIQUE (transit_office_id, ot_class_normalized),
    CONSTRAINT fk_transit_office_vehicle_class_maps_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_vehicle_class_maps_vehicle_tariff_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX ix_transit_office_vehicle_class_maps_office
    ON catalogs.transit_office_vehicle_class_maps (transit_office_id);

CREATE TABLE catalogs.ot_tariff_procedure_codes (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_ot_tariff_procedure_codes PRIMARY KEY (id),
    code varchar(60) NOT NULL,
    name varchar(150) NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}',
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_ot_tariff_procedure_codes_code UNIQUE (code)
);

CREATE TABLE catalogs.soat_displacement_bands (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_soat_displacement_bands PRIMARY KEY (id),
    code varchar(40) NOT NULL,
    min_cc integer NOT NULL,
    max_cc integer, -- NULL = sin tope superior
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_soat_displacement_bands_code UNIQUE (code),
    CONSTRAINT ck_soat_displacement_bands_range CHECK (max_cc IS NULL OR max_cc >= min_cc)
);

-- Años (global). Crear año = INSERT cabecera, cero tarifas.
CREATE TABLE admin.company_tariff_years (
    year smallint NOT NULL,
    CONSTRAINT pk_company_tariff_years PRIMARY KEY (year),
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    CONSTRAINT ck_company_tariff_years_year CHECK (year BETWEEN 2020 AND 2100)
);

CREATE TABLE admin.transit_office_year_settings (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_year_settings PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    charges_tax_or_semaforizacion boolean NOT NULL DEFAULT false,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_transit_office_year_settings UNIQUE (tariff_year, transit_office_id),
    CONSTRAINT fk_transit_office_year_settings_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years(year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_year_settings_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX ix_transit_office_year_settings_office
    ON admin.transit_office_year_settings (transit_office_id);

-- Lote de carga de plantilla (historial). El xlsx no se guarda como blob obligatorio;
-- se persisten metadatos + filas. Si LT pide custodia del archivo, ADR/storage aparte.
CREATE TABLE admin.transit_office_tariff_imports (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_tariff_imports PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    source_filename varchar(200) NOT NULL,
    source_title varchar(200) NOT NULL,
    source_office_code varchar(10) NOT NULL,
    status varchar(20) NOT NULL, -- preview|confirmed|rejected
    row_count integer NOT NULL DEFAULT 0,
    inserted_count integer NOT NULL DEFAULT 0,
    updated_count integer NOT NULL DEFAULT 0,
    retired_count integer NOT NULL DEFAULT 0,
    confirmed_at timestamptz,
    confirmed_by uuid,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_transit_office_tariff_imports_status
        CHECK (status IN ('preview', 'confirmed', 'rejected')),
    CONSTRAINT fk_transit_office_tariff_imports_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years(year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_imports_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX ix_transit_office_tariff_imports_office_year
    ON admin.transit_office_tariff_imports (transit_office_id, tariff_year, created_at DESC);

-- Fila de plantilla. Sustituye admin.transit_office_procedure_tariffs.
-- Lookup cotizable: procedure_type_id NOT NULL AND variant = '' AND total_cop > 0.
CREATE TABLE admin.transit_office_tariff_rows (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_tariff_rows PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    import_id uuid,
    template_procedure_code varchar(60) NOT NULL,
    procedure_name varchar(150),
    variant varchar(120) NOT NULL DEFAULT '',
    vehicle_tariff_class_id uuid NOT NULL,
    document_name varchar(200),
    flit_type_raw varchar(60) NOT NULL, -- código real, SIN TIPO ACTIVO o VARIANTE
    procedure_type_id uuid, -- NULL si flit_type_raw no es un procedure_types.code
    organism_rights_cop bigint,
    ministry_rights_cop bigint,
    runt_rights_cop bigint,
    cupl_cop bigint,
    license_or_plate_cop bigint,
    plate_species_cop bigint,
    plate_issue_cop bigint,
    provisional_permit_cop bigint,
    taxi_stickers_cop bigint,
    operation_card_cop bigint,
    total_cop bigint, -- NULL si FALTA TOTAL
    concepts_sum_cop bigint,
    control_status varchar(30) NOT NULL, -- OK|SIN DESGLOSE|TOTAL EN CERO|FALTA TOTAL
    source_page varchar(40),
    observation varchar(500),
    is_current boolean NOT NULL DEFAULT true,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_transit_office_tariff_rows_grain
        UNIQUE (tariff_year, transit_office_id, template_procedure_code, variant, vehicle_tariff_class_id),
    CONSTRAINT ck_transit_office_tariff_rows_total
        CHECK (total_cop IS NULL OR total_cop >= 0),
    CONSTRAINT fk_transit_office_tariff_rows_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years(year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_imports
        FOREIGN KEY (import_id) REFERENCES admin.transit_office_tariff_imports(id)
        ON DELETE SET NULL ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_procedure_types
        FOREIGN KEY (procedure_type_id) REFERENCES tramites.procedure_types(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_template_codes
        FOREIGN KEY (template_procedure_code) REFERENCES catalogs.ot_tariff_procedure_codes(code)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX ix_transit_office_tariff_rows_office_year
    ON admin.transit_office_tariff_rows (transit_office_id, tariff_year);
CREATE INDEX ix_transit_office_tariff_rows_lookup
    ON admin.transit_office_tariff_rows (tariff_year, transit_office_id, procedure_type_id, vehicle_tariff_class_id)
    WHERE is_current AND variant = '' AND procedure_type_id IS NOT NULL;

CREATE TABLE admin.soat_renewal_tariffs (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_soat_renewal_tariffs PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    vehicle_tariff_class_id uuid NOT NULL,
    soat_displacement_band_id uuid NOT NULL,
    amount_cop bigint NOT NULL,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_soat_renewal_tariffs
        UNIQUE (tariff_year, vehicle_tariff_class_id, soat_displacement_band_id),
    CONSTRAINT ck_soat_renewal_tariffs_amount CHECK (amount_cop >= 0),
    CONSTRAINT fk_soat_renewal_tariffs_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years(year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_soat_renewal_tariffs_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_soat_renewal_tariffs_bands
        FOREIGN KEY (soat_displacement_band_id) REFERENCES catalogs.soat_displacement_bands(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE TABLE admin.company_flit_service_tariffs (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_company_flit_service_tariffs PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    tariff_year smallint NOT NULL,
    procedure_type_id uuid NOT NULL,
    amount_cop bigint NOT NULL,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT uq_company_flit_service_tariffs UNIQUE (tenant_id, tariff_year, procedure_type_id),
    CONSTRAINT ck_company_flit_service_tariffs_amount CHECK (amount_cop >= 0),
    CONSTRAINT fk_company_flit_service_tariffs_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants(id)
        ON DELETE RESTRICT ON UPDATE CASCADE,
    CONSTRAINT fk_company_flit_service_tariffs_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years(year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_company_flit_service_tariffs_procedure_types
        FOREIGN KEY (procedure_type_id) REFERENCES tramites.procedure_types(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX ix_company_flit_service_tariffs_tenant_year
    ON admin.company_flit_service_tariffs (tenant_id, tariff_year);
-- RLS tenant_isolation en company_flit_service_tariffs.

-- F4b snapshot (tenant)
CREATE TABLE tramites.procedure_instance_quotes (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quotes PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    procedure_instance_id uuid NOT NULL,
    tariff_year smallint NOT NULL,
    quoted_at timestamptz NOT NULL,
    quoted_by uuid,
    total_cop bigint NOT NULL,
    organism_amount_cop bigint, -- NULL si organismo unavailable
    is_current boolean NOT NULL DEFAULT true,
    frozen_at timestamptz,
    runt_class varchar(80),
    vehicle_tariff_class_id uuid,
    transit_office_id uuid,
    appraisal_cop bigint,
    sale_cop bigint,
    sale_below_appraisal boolean NOT NULL DEFAULT false,
    charges_tax_or_semaforizacion boolean NOT NULL DEFAULT false,
    inputs_fingerprint varchar(64),
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_procedure_instance_quotes_total CHECK (total_cop >= 0),
    CONSTRAINT fk_procedure_instance_quotes_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants(id)
        ON DELETE RESTRICT ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quotes_instances
        FOREIGN KEY (procedure_instance_id) REFERENCES tramites.procedure_instances(id)
        ON DELETE CASCADE ON UPDATE CASCADE
);
CREATE UNIQUE INDEX uq_procedure_instance_quotes_current
    ON tramites.procedure_instance_quotes (procedure_instance_id) WHERE is_current;
CREATE INDEX ix_procedure_instance_quotes_tenant_instance
    ON tramites.procedure_instance_quotes (tenant_id, procedure_instance_id, quoted_at DESC);

CREATE TABLE tramites.procedure_instance_quote_lines (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quote_lines PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    quote_id uuid NOT NULL,
    concept varchar(40) NOT NULL, -- organism|retention|flit_service|soat|fines
    status varchar(20) NOT NULL,  -- calculated|unavailable|not_applicable
    amount_cop bigint,
    label varchar(120) NOT NULL,
    warning varchar(300),
    source_ref varchar(80), -- id de celda tarifaria u origen
    sort_order smallint NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_procedure_instance_quote_lines_concept
        CHECK (concept IN ('organism','retention','flit_service','soat','fines')),
    CONSTRAINT ck_procedure_instance_quote_lines_status
        CHECK (status IN ('calculated','unavailable','not_applicable')),
    CONSTRAINT fk_procedure_instance_quote_lines_quotes
        FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes(id)
        ON DELETE CASCADE ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quote_lines_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants(id)
        ON DELETE RESTRICT ON UPDATE CASCADE
);
CREATE INDEX ix_procedure_instance_quote_lines_tenant_quote
    ON tramites.procedure_instance_quote_lines (tenant_id, quote_id);

-- Comparendos persistidos en el snapshot (PII: número de comparendo + origen actor)
CREATE TABLE tramites.procedure_instance_quote_fines (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quote_fines PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    quote_id uuid NOT NULL,
    fine_number varchar(40), -- NULL = sin número, se suma igual
    amount_cop bigint NOT NULL,
    source_kind varchar(20) NOT NULL, -- vehicle|buyer|seller
    document_type varchar(10),
    document_number varchar(20), -- @pii:high
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_procedure_instance_quote_fines_quotes
        FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes(id)
        ON DELETE CASCADE ON UPDATE CASCADE
);
CREATE INDEX ix_procedure_instance_quote_fines_tenant_quote
    ON tramites.procedure_instance_quote_fines (tenant_id, quote_id);

-- F7 conciliación
CREATE TABLE tramites.procedure_instance_quote_reconciliations (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quote_reconciliations PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    procedure_instance_id uuid NOT NULL,
    quote_id uuid NOT NULL,
    invoice_amount_cop bigint NOT NULL,
    quoted_organism_amount_cop bigint,
    difference_cop bigint,
    is_current boolean NOT NULL DEFAULT true,
    note varchar(500),
    reconciled_at timestamptz NOT NULL DEFAULT now(),
    reconciled_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    CONSTRAINT ck_procedure_instance_quote_reconciliations_invoice CHECK (invoice_amount_cop >= 0),
    CONSTRAINT fk_procedure_instance_quote_reconciliations_instances
        FOREIGN KEY (procedure_instance_id) REFERENCES tramites.procedure_instances(id)
        ON DELETE CASCADE ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quote_reconciliations_quotes
        FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_procedure_instance_quote_reconciliations_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants(id)
        ON DELETE RESTRICT ON UPDATE CASCADE
);
CREATE UNIQUE INDEX uq_procedure_instance_quote_reconciliations_current
    ON tramites.procedure_instance_quote_reconciliations (procedure_instance_id) WHERE is_current;
CREATE INDEX ix_procedure_instance_quote_reconciliations_tenant_instance
    ON tramites.procedure_instance_quote_reconciliations (tenant_id, procedure_instance_id, reconciled_at DESC);
```

Semilla F1 (referencia, no montos): clases `CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA`; mapas RUNT `AUTOMOVIL`→`CARRO`, `MOTOCICLETA`→`MOTO`, etc. Semilla de los 34 códigos de trámite de plantilla observados. Tramos SOAT: los fija Super Admin / LT antes de implementar F3; el diseño solo exige tramos **fijos de plataforma**. Montos: solo por carga de plantilla, nunca semilla.

Triggers: `row_version` + `audit_log` en tablas de negocio. RLS en tablas con `tenant_id`.

---

## 8. Archivos a crear o modificar

Lista para implementación posterior. Esta fase **no** crea estos archivos de código.

### 8.1 Database / persistencia

**Crear**
- `services/core-api/src/Flit.Infrastructure/Persistence/Sql/Ddl/226-Epica15203-cotizacion-compania.sql` (número tentativo; database-agent toma el siguiente libre)
- Migración EF correspondiente (database-agent; architecture-agent no la escribe)
- `services/core-api/src/Flit.Tramites.Domain/Entities/ProcedureInstanceQuote.cs`
- `services/core-api/src/Flit.Tramites.Domain/Entities/ProcedureInstanceQuoteLine.cs`
- `services/core-api/src/Flit.Tramites.Domain/Entities/ProcedureInstanceQuoteFine.cs`
- `services/core-api/src/Flit.Tramites.Domain/Entities/ProcedureInstanceQuoteReconciliation.cs`
- Entidades admin/catalogs de tarifas compañía (`TransitOfficeTariffRow`, `TransitOfficeTariffImport`, `OtTariffProcedureCode`, …)
- `IEntityTypeConfiguration` por entidad nueva
- Repositorios + interfaces de tarifas, imports y quotes

**Modificar**
- `services/core-api/src/Flit.Infrastructure/Migrations/FlitDbContextModelSnapshot.cs` (vía migración)
- DbContext / DI de Infrastructure

### 8.2 Backend

**Crear**
- `services/core-api/src/Flit.Tramites.Domain/Tramites/Cotizacion/CotizadorCompania.cs`
- Handlers: quote, get quote, history, simulate, reconcile, CRUD tarifas/clases/años
- `services/core-api/src/Flit.Infrastructure/Documents/OtTariffs/OtTariffXlsxParser.cs` (OpenXml SAX, patrón invitaciones masivas)
- `services/core-api/src/Flit.Infrastructure/Documents/OtTariffs/OtTariffXlsxTemplate.cs` (plantilla vacía 21 columnas)
- Handlers de preview/confirm de importación de tarifario
- `services/core-api/src/Flit.Api/Endpoints/Tramites/QuoteEndpoints.cs`
- `services/core-api/src/Flit.Api/Endpoints/Admin/CompanyQuoteTariffEndpoints.cs`
- Tests xUnit del motor (casos §4.4 análisis + bordes §8.1) y del parser/upsert idempotente

**Modificar**
- `TramiteLifecycleService` — `frozen_at` al salir de borrador; limpiar al volver a borrador
- `ApiEndpoints.cs` — mapear endpoints nuevos
- `ConsultationEndpoints` / handlers de consulta — **no** cambiar gates; el motor **lee** resultados
- **No modificar** `CotizadorPersonaNatural.cs`, `AdminOtPortalTarifasEndpoints.cs`, overlay FUR, `FurCommand` casillas, `PutCommercialHandler` para pisar venta

### 8.3 Frontend

**Crear**
- `frontend/app/admin/plataforma/clases-tarifario/page.tsx`
- `frontend/app/admin/plataforma/tarifas-soat/page.tsx`
- `frontend/app/admin/plataforma/simulador-cotizacion/page.tsx`
- `frontend/app/admin/transit-offices/[id]/tarifario/page.tsx`
- `frontend/components/admin/transit-offices/tarifario/OtTarifarioSection.tsx` (upload, preview, tabla de filas, flag impuesto)
- `frontend/components/admin/transit-offices/tarifario/OtTarifarioImportPreview.tsx`
- Sección servicio FLIT en ficha de compañía
- `frontend/components/operacion/CotizacionTramitePanel.tsx`
- `frontend/components/operacion/detalle/TramiteDetalleCotizacion.tsx`
- `frontend/components/operacion/detalle/TramiteDetalleConciliacion.tsx`
- Cliente API quote/tarifas/simulación

**Modificar**
- `frontend/components/operacion/TramiteWizard.tsx` — montar panel en paso `fur`
- `frontend/components/operacion/FirmaFurStep.tsx` — solo anclaje visual; no tocar overlay
- `frontend/components/operacion/TramiteDetalleModal.tsx` — tarjeta cotización + conciliación
- `frontend/components/atom/dock/tramitesNav.ts` — entradas Plataforma
- `frontend/components/admin/transit-offices/ot-nav.ts` — pestaña `tarifario` en `OtHubTabId` y `OT_HUB_TABS`
- `frontend/components/operacion/CommercialForm.tsx` — indicador venta < avalúo; **no** bloquear guardado
- `contracts/openapi/core-api.v1.yaml` — cuando se implemente

**No modificar** portal Persona Natural ni `valor_venta` como total de cotización.

### 8.4 Docs (esta entrega)

- `docs/ado-drafts/epic-15203/diseno-tecnico.md` (este archivo)
- `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md`
- `docs/decisions/ADR-0104-tarifario-compania-catalogo-canonico-tablas-anuales.md`
- `docs/decisions/ADR-0105-cotizacion-compania-snapshot-fuera-de-field-values.md`

---

## 9. Encaje FUR / mandato

Consumido el dictamen, sin reinterpretar:

- Cotización en Resumen (`fur`): no toca casillas, firmas ni overlay.
- No reemplazar `valor_venta`.
- No inventar casillas de montos.
- No escribir cotización, retención ni avalúo en observaciones FUR.
- No meter montos en el objeto del mandato.
- Retención 1 % es concepto de cotización; fuera de norma tributaria en este dictamen; no impacta FUR.

---

## 10. Notas operativas

### Database Agent
- Materializar DDL; número de archivo = siguiente libre.
- Checklist A1–A20; documentar excepciones de tablas globales y `bigint`.
- Semilla de clases de plantilla (`CARRO`…`MAQUINARIA`), mapas RUNT y códigos de trámite de plantilla; **no** sembrar montos.
- UNIQUE del grano de plantilla; `variant` NOT NULL default `''`; sustituir `transit_office_procedure_tariffs` por `transit_office_tariff_rows` + imports.
- RLS en quotes, lines, fines, reconciliations y servicio FLIT.
- Índices únicos parciales `is_current`.
- No crear migración en esta fase de diseño.

### Backend Agent
- Motor puro + handlers. Año America/Bogota.
- Recotizar solo `borrador`. GET quote en cualquier estado consultable.
- Reconsultar al recotizar. No inventar precios.
- Carga xlsx: OT por código del título; upsert idempotente; reimportar retira filas ausentes y conserva historial de lote.
- Lookup: tipo FLIT real + variante vacía + total > 0. Variantes y bloques PDF no se cotizan. SIN TIPO ACTIVO no se cotiza hasta existir el tipo.
- TOTAL 0 o vacío → No disponible. PATCH de Super Admin puede corregir TOTAL; si queda cotizable, el lookup ya lo usa.
- No reutilizar PN. No apagar gates. Comparendos: dedupe + advertir.
- Simulador: placa, sin VIN, sin instancia.
- Conciliar: Super Admin + `aprobado`.
- Logs sin placa/VIN/documentos.
- Congelar snapshot en lifecycle; no invalidar consolidado por cotizar.

### Frontend Agent
- 4 estados UI. WCAG 2.1 AA (el repo pide 2.2 AA en design-guardian: cumplir el más estricto vigente).
- Recotizar oculto fuera de borrador. Snapshot visible en detalle.
- Indicador venta < avalúo; comercial se sigue guardando.
- Tablas admin con `EncabezadoFiltrable`.
- Tarifario OT: descarga de plantilla, upload, preview, confirmación, tabla de 21 columnas + CONTROL, edición puntual de TOTAL.
- Verificar en navegador wizard, detalle, admin y simulador cuando se implemente.

### UI Agent
- Spec visual del bloque Resumen, detalle, Super Admin y simulador **antes** de implementar.
- Fidelidad a tokens FLIT y `flit-detalle-tramite`. La demo HTML es contrato de cálculo, no de estilos.
- Matriz trámite × clase con celda resaltada, accesible (no solo color).

### QA Agent
- TCs cuando existan HUs. Oráculos: demo §4.4 **ajustados** a §8.1 (base max(venta, avalúo), rubro No disponible, total parcial).
- Recotizar fuera de borrador → 409. Conciliar fuera de aprobado → 409.
- `valor_venta` intacto. Gates SOAT/SIMIT/impuesto siguen.
- Simulador: sin placa / con VIN → 422. Matrícula en trámite con VIN sí cotiza.
- Persona Natural: regresión de no impacto.
- Plantilla: reimportar retira filas ausentes, conserva lote anterior y no duplica; código OT distinto → rechazo; SIN DESGLOSE con TOTAL cotiza; TOTAL 0 → No disponible; si Super Admin pone total > 0 en fila base con tipo FLIT, ya cotiza; VARIANTE y bloque PDF no entran al lookup; SIN TIPO ACTIVO visible y no cotizable.

### Security Agent
- Super Admin en tarifas, simulador, conciliación.
- PII: documentos y comparendos en snapshot (`@pii`). Simulación no persistida.
- Ley 1581: finalidad de cotización/simulación; minimización en logs.
- Sin secretos nuevos. Consultas reutilizan proveedores actuales.

### Infra Agent
- Migración aditiva en pipeline. Sin servicio nuevo. Sin dependencia nueva.

---

## 11. Riesgos y puntos para el Líder Técnico

1. **Radicar sin cotización.** El PO no exigió gate nuevo. Recomendación: no bloquear radicación por falta de quote en este incremento; el Resumen muestra vacío y invita a cotizar. Si LT quiere gate, ADR nuevo.
2. **Subsanación.** Se pueden editar datos en `rechazado`+flag, pero no recotizar. El snapshot puede quedar desfasado hasta volver a `borrador`. Aceptado por cierre PO.
3. **Tramos SOAT.** Faltan los cortes oficiales de cilindraje. database-agent no debe inventarlos; LT/PO los confirman antes de F3.
4. **SLA de RUNT/SIMIT/Fasecolda.** No se decide aquí. Fallo → rubro No disponible.
5. **OT no resuelto.** Rubro organismo No disponible; no se inventa id (ADR-0027).
6. **Año nuevo vacío.** Operación debe cargar tarifas el 1 de enero America/Bogota.
7. **Indicador de éxito de la épica.** No se instrumenta evento en este diseño; queda medición manual hasta HU de analítica.
8. **Plantilla (cerrado 29 dic 2026).** Solo fila base; variantes y bloques PDF se cargan y no se cotizan; SIN TIPO ACTIVO visible hasta existir el tipo FLIT; TOTAL EN CERO = No disponible, editable por Super Admin; reimportar retira filas ausentes con historial de lote.

---

## 12. Qué no hace este diseño

- No implementa código ni migraciones.
- No descompone HUs.
- No publica Wiki ADO.
- No acepta ADRs.
- No reinterpreta FUR.
- No incluye Persona Natural.
- No liquida impuesto/semaforización.
- No vende SOAT como producto.

**Pendiente:** ADR-0104 y ADR-0105 siguen en **Propuesto** (aceptación exclusiva del Líder Técnico). Las reglas de plantilla quedaron cerradas por el humano el 29 dic 2026.
