# ADR-0107: Tarifario de compañía cargable desde plantilla estándar, con catálogo canónico y tablas anuales independientes de Persona Natural

**Fecha**: 2026-12-29  
**Status**: Propuesto  
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana — regla FLIT 15), PO, arquitectura  
**Tags**: arquitectura, backend, base-de-datos, modulo-tramites, modulo-admin, cotizacion, tarifas  
**Épica**: #15203 · **Features**: #15280 F1, #15281 F2, #15282 F3  
**Supersedes**: ninguno. **No reutiliza** `admin.persona_natural_tariffs` ni `CotizadorPersonaNatural`.  
**Enmienda de diseño**: el humano aprobó el diseño de la épica el 2026-12-29 con el cambio de que el tarifario se cargue desde plantillas. Este ADR sustituye el grano `(año, ot, procedure_type, clase) → amount_cop` del borrador anterior del mismo archivo. El mismo día el humano cerró variantes, `SIN TIPO ACTIVO`, `TOTAL EN CERO`, reimportación y bloques del PDF. Sigue **Propuesto**.  
**Numeración**: siguiente libre considerando `docs/decisions/` y `services/core-api/docs/adr/` (el máximo vigente es 0103). Se ubica en `docs/decisions/` por ser transversal (core-api, frontend Super Admin, catálogos).

## Contexto

La épica #15203 pide cotizar el trámite de **compañía**. Persona Natural tiene otro modelo y el PO prohibió reutilizarlo. El diseño inicial guardaba solo el total por tipo FLIT × clase. Las 8 plantillas reales (`docs/cotizacion-tramite/tarifas-por-ot/`, análisis `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md`) tienen 21 columnas, desglose, `CÓDIGO TRÁMITE` propio del OT, `VARIANTE`, `TIPO EN FLIT` (incluye `SIN TIPO ACTIVO` y `VARIANTE`) y CONTROL. Ese grano corto no puede cargar las plantillas sin perder filas.

Restricciones que se mantienen: año calendario America/Bogota; año nuevo vacío; mapeo RUNT → canónico y OT → canónico; SOAT por clase × tramo × año; no inventar precio; Super Admin carga; motor usa el **TOTAL** como rubro organismo.

## Decisión

El tarifario de organismo se persiste como **filas de plantilla**, no como celdas aplastadas:

1. Catálogo canónico de clases alineado a la plantilla: `CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA` + mapeo RUNT → canónico + mapeo OT → canónico.
2. Catálogo de códigos de trámite de plantilla (34 observados), distinto de `tramites.procedure_types`.
3. Cada fila conserva las 21 columnas, año, OT (código del título → `catalogs.transit_offices.code`), lote de importación y CONTROL.
4. Importación idempotente por `(año, ot, código trámite plantilla, variante, clase)`.
5. Lookup de cotización: tipo FLIT de la instancia × clase, **solo** si `TIPO EN FLIT` es un código real y `VARIANTE` está vacía; el rubro organismo es `TOTAL` si `total_cop > 0`. Si no hay fila cotizable → No disponible.
6. Filas `SIN TIPO ACTIVO` se cargan y se ven en Super Admin; no se cotizan hasta que exista el tipo FLIT.
7. Variantes, incluidos los artefactos «Bloque N del PDF», se cargan y **no** se usan al cotizar. Por ahora solo cuenta la fila base.
8. `TOTAL EN CERO` o `FALTA TOTAL`: rubro organismo No disponible. Super Admin puede corregir el TOTAL por la interfaz (incluido pasar de 0 a un valor). Si la fila queda con total > 0 y es cotizable (tipo FLIT real + variante vacía), ya puede usarse al cotizar.
9. Reimportar el mismo OT+año: upsert idempotente; se retiran las filas vigentes que ya no vienen en el archivo; se conserva el historial del lote anterior.
10. SOAT y servicio FLIT no cambian de grano (siguen anuales; SOAT usa las mismas clases canónicas de plantilla).
11. Flag impuesto/semaforización sigue fuera de la plantilla, en cabecera OT × año.
12. Parser `.xlsx` con `DocumentFormat.OpenXml` (dependencia ya presente). Sin ClosedXML/EPPlus.

## Alternativas consideradas

### Opción 1: Seguir con celda `(año, ot, tipo FLIT, clase) → total` y aplastar la plantilla al importar

**Pros:**
- Lookup de cotización trivial.
- Menos columnas.

**Cons:**
- Pierde código de trámite del OT, variante, desglose, CONTROL, página y observación.
- Las 271 filas `SIN TIPO ACTIVO` y las 72 `VARIANTE` no caben o se pisan entre sí.
- Reimportar no es auditable contra el Excel de origen.
- El humano pidió carga por plantilla; esta opción no la cumple.

**Esfuerzo:** S  
**Riesgos:** tarifario incompleto; precios de variante perdidos; imposible reconciliar con el documento del OT.

### Opción 2: Filas de plantilla completas + lookup por tipo FLIT × clase cuando la fila es cotizable (elegida)

**Pros:**
- Carga fiel de las 8 plantillas y de las que vengan con la misma estructura.
- Conserva desglose y TOTAL; el motor sigue usando TOTAL.
- Idempotencia por grano real del Excel.
- Filas no cotizables hoy no se tiran; Super Admin las consulta y puede corregir el TOTAL.
- Reutiliza OpenXml y el patrón de importación masiva ya existente.

**Cons:**
- Más columnas y un lote de importación.
- El lookup ignora variantes (decisión humana: solo fila base).
- Hay que mapear clase de plantilla (ya canónica) y tipo FLIT.

**Esfuerzo:** M  
**Riesgos:** un taxi podría cotizarse con la tarifa base particular; el humano aceptó ese alcance por ahora (solo fila base).

### Opción 3: Guardar el Excel como blob/JSON por OT y año, sin filas tipadas

**Pros:**
- Carga inmediata, cero pérdida del archivo.
- Poco DDL.

**Cons:**
- Lookup y matriz de Resumen quedan frágiles.
- No hay UNIQUE de grano ni CONTROL consultable.
- Repite el antipatrón que `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` rechazó para datos de negocio.

**Esfuerzo:** S  
**Riesgos:** drift, doble carga, cotización no auditable.

## Tradeoff aceptado

Se elige la **Opción 2**. Se acepta un modelo más ancho a cambio de cargar la plantilla sin pérdida y de cotizar solo con filas unívocas (tipo FLIT real + variante vacía + TOTAL > 0). La Opción 1 contradice el cambio aprobado. La Opción 3 no da lookup auditable. Las reglas de variantes, `SIN TIPO ACTIVO`, total en cero, reimportación y bloques del PDF quedaron cerradas por el humano el 29 dic 2026.

## Consecuencias

### Lo que se gana
- Super Admin carga el Excel del OT sin transcribir la matriz a mano.
- El tarifario conserva desglose, CONTROL y filas aún no cotizables.
- El motor sigue sin inventar precio: TOTAL o No disponible.

### Lo que se pierde
- Taxi/público/eléctrico y trámites sin tipo FLIT no alteran el rubro organismo mientras rija la fila base y no exista el tipo.
- Un TOTAL en 0 o vacío no cotiza hasta que Super Admin lo corrija.

### Cambios operacionales
- Super Admin: descargar plantilla, subir, preview, confirmar, ver filas y CONTROL, editar TOTAL.
- Reimportar OT+año retira filas ausentes y conserva el lote anterior.
- Semilla de 5 clases de plantilla y mapas RUNT; **sin** semilla de montos.
- Permiso: `SuperAdminPolicy`. Sin permiso nuevo.
- Año nuevo sigue vacío hasta la primera carga.

## ADRs relacionados

- `ADR-0019-motor-parametrizacion-global-superadmin.md` — catálogos globales sin `tenant_id`.
- `ADR-0058-banners-tabla-global-sin-tenant-excepcion.md` — excepción A4/A10/A11.
- `ADR-0027-ot-traspaso-fijado-runt-sin-cambio-manual.md` — OT de traspaso desde RUNT.
- `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` — no usar JSON como almacén de negocio.
- `ADR-0077-invitacion-masiva-excel-sincrona-sin-persistir-lote.md` (core-api) — precedente OpenXml; **este** tarifario sí persiste lote porque el Excel es la fuente anual.
- ADR-0108 — snapshot de cotización que lee el TOTAL de la fila cotizable.

## Notas para agentes

- **Database Agent**: filas de plantilla + lotes; UNIQUE del grano; `variant` NOT NULL default `''`; página `varchar`; conceptos NULL si `NO APLICA`; `bigint` COP.
- **Backend Agent**: identificar OT por código del título; upsert idempotente; reimportar retira filas ausentes; lookup solo filas cotizables con total > 0; no inventar TOTAL; OpenXml, no librería nueva.
- **Frontend Agent**: upload + preview + tabla de filas con filtros por columna; mostrar CONTROL, variante y tipo FLIT tal cual; edición puntual de TOTAL.
- **QA Agent**: reimportar retira filas que ya no vienen y no duplica; código OT distinto → rechazo; SIN DESGLOSE con TOTAL cotiza; TOTAL 0 → No disponible; si Super Admin pone total > 0 en fila base con tipo FLIT, ya cotiza; variante y bloque PDF no entran al lookup.
- **Security Agent**: solo Super Admin sube; validar xlsx (tamaño, zip-bomb, fórmulas); sin PII en tarifario.
- **Infra Agent**: sin dependencia nueva; tope de tamaño de upload alineado a otras cargas xlsx.

## Referencias externas

- `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md`
- `docs/ado-drafts/epic-15203/diseno-tecnico.md`
- `docs/cotizacion-tramite/tarifas-por-ot/`
- `docs/ado-drafts/epic-15203/analisis-para-plan-implementacion.md` §8.1
