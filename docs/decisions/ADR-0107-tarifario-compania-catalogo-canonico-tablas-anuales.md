# ADR-0107: Tarifario de compañía cargable desde plantilla estándar, con catálogo canónico y tablas anuales independientes de Persona Natural

**Fecha**: 2026-12-29  
**Status**: Propuesto  
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana — regla FLIT 15), PO, arquitectura  
**Tags**: arquitectura, backend, base-de-datos, modulo-tramites, modulo-admin, cotizacion, tarifas  
**Épica**: #15203 · **Features**: #15280 F1, #15281 F2, #15282 F3  
**Supersedes**: ninguno. **No reutiliza** `admin.persona_natural_tariffs` ni `CotizadorPersonaNatural`.  
**Enmienda de diseño**: el humano aprobó el diseño de la épica el 2026-12-29 con el cambio de que el tarifario se cargue desde plantillas. Este ADR sustituye el grano `(año, ot, procedure_type, clase) → amount_cop` del borrador anterior del mismo archivo. El mismo día el humano cerró variantes, `SIN TIPO ACTIVO`, `TOTAL EN CERO`, reimportación y bloques del PDF. Sigue **Propuesto**.  
**Enmienda 2 (2026-12-29)**: dos formatos de Excel, edición manual de filas, cobros adicionales como aviso, control de concurrencia y parámetros de F3 (SOAT y servicio FLIT). Sigue **Propuesto**.  
**Esquema**: scripts DDL 229 (tablas), 230 (edición y cobros) y 231 (SOAT, servicio FLIT y máximos).  
**Numeración**: 0107, asignada al integrar `develop`, considerando `docs/decisions/` y `services/core-api/docs/adr/`. Si otra rama integra antes el mismo número, renumera la que llegue después. Se ubica en `docs/decisions/` por ser transversal (core-api, frontend Super Admin, catálogos).

## Contexto

La épica #15203 pide cotizar el trámite de **compañía**. Persona Natural tiene otro modelo y el PO prohibió reutilizarlo. El diseño inicial guardaba solo el total por tipo FLIT × clase. Las 8 plantillas reales (`docs/cotizacion-tramite/tarifas-por-ot/`, análisis `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md`) tienen 21 columnas, desglose, `CÓDIGO TRÁMITE` propio del OT, `VARIANTE`, `TIPO EN FLIT` (incluye `SIN TIPO ACTIVO` y `VARIANTE`) y CONTROL. Ese grano corto no puede cargar las plantillas sin perder filas.

Los mismos 8 organismos existen en dos formatos: **una hoja** (código y año en el título) y **varias hojas** (código, año y marca de impuesto en la hoja Organismo, más una hoja de cobros adicionales). Las 688 filas de tarifa son idénticas en ambos. La fórmula CONTROL del formato de varias hojas usa valores que el modelo inicial no admitía, como `REVISAR`, y el Super Admin necesita corregir filas sin volver a cargar el archivo.

Restricciones que se mantienen: año calendario America/Bogota; año nuevo vacío; mapeo RUNT → canónico y OT → canónico; SOAT por clase × tramo × año; no inventar precio; Super Admin carga; motor usa el **TOTAL** como rubro organismo.

## Decisión

El tarifario de organismo se persiste como **filas de plantilla**, no como celdas aplastadas:

1. Catálogo canónico de clases alineado a la plantilla: `CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA` + mapeo RUNT → canónico + mapeo OT → canónico.
2. Catálogo de códigos de trámite de plantilla (34 observados), distinto de `tramites.procedure_types`.
3. Cada fila conserva las 21 columnas, año, OT, lote de importación, **origen** (`import`, `manual`, `import_edited`) y **retiro lógico** (cuándo, quién y qué lote). Código y año salen del título **o** de la hoja Organismo; el código se resuelve contra `catalogs.transit_offices.code`. SUMA y CONTROL los calcula siempre el servidor: una diferencia mayor de 2 pesos entre suma y TOTAL da `REVISAR`.
4. Importación idempotente por `(año, ot, código trámite plantilla, variante, clase)`.
5. Lookup de cotización: tipo FLIT de la instancia × clase, **solo** si `TIPO EN FLIT` es un código real y `VARIANTE` está vacía; el rubro organismo es `TOTAL` si `total_cop > 0`. Si no hay fila cotizable → No disponible. Hay **un solo precio base** vigente por año, OT, tipo FLIT y clase, garantizado por un índice único parcial. Una fila `REVISAR` cotiza con su TOTAL y se señala.
6. Filas `SIN TIPO ACTIVO` se cargan y se ven en Super Admin; no se cotizan hasta que exista el tipo FLIT. Un `TIPO EN FLIT` no reconocido o inactivo tampoco rechaza el archivo: se guarda, no cotiza, y el preview lo cuenta y lo lista.
7. Variantes, incluidos los artefactos «Bloque N del PDF», se cargan y **no** se usan al cotizar. Por ahora solo cuenta la fila base.
8. `TOTAL EN CERO` o `FALTA TOTAL`: rubro organismo No disponible. Super Admin puede **crear, editar y retirar filas** por la interfaz (todos los campos menos SUMA y CONTROL), incluido pasar el TOTAL de 0 a un valor. El gestor del trámite nunca escribe el valor del organismo. Si la fila queda con total > 0 y es cotizable (tipo FLIT real + variante vacía), ya puede usarse al cotizar.
9. Reimportar el mismo OT+año: upsert idempotente; se retiran las filas vigentes que ya no vienen en el archivo; se conserva el historial del lote anterior. **Manda el archivo** también sobre filas creadas o editadas a mano, y el preview avisa cuáles cambian o se retiran. Un preview hecho sobre un tarifario que ya cambió no se confirma (409 `lote_obsoleto`). Una plantilla sin filas se rechaza.
10. SOAT y servicio FLIT siguen anuales, sin semilla de montos:
    - **Tramos de cilindraje globales** de plataforma, enteros en cm³ con ambos límites incluidos. Dos tramos activos no se pueden traslapar (restricción de exclusión en BD); se permiten huecos. Los límites de un tramo con tarifas no cambian: se inactiva y se crea otro.
    - **Prima SOAT** por año × clase canónica × tramo, mínimo 1 peso. Se retira con **borrado lógico** y autor.
    - **Servicio FLIT** por compañía × tipo de trámite × año, sin depender del OT. **0 es válido** y significa «sin costo»; la ausencia de fila es No disponible. Una compañía hija no hereda la tarifa de su padre. Persona Natural queda fuera.
11. La marca impuesto/semaforización vive en la cabecera OT × año. El archivo de varias hojas **puede** traerla: SI o NO la actualiza al confirmar, visible en el preview; POR CONFIRMAR no la toca.
12. Parser `.xlsx` con `DocumentFormat.OpenXml` (dependencia ya presente). Sin ClosedXML/EPPlus.
13. **Cobros adicionales** del OT en tabla propia (`admin.transit_office_additional_charges`), por OT y año. Se importan de su hoja o se registran a mano, con el mismo origen y retiro lógico de las filas. Son un **aviso**: no suman en la cotización. La retención en la fuente no se admite ahí, porque la calcula el motor. El Excel de una hoja no borra los cobros ni la marca de impuesto vigentes. La hoja «Otros servicios» no se importa; el preview dice cuántas filas omite.
14. **Clase del organismo:** el mapa del OT solo traduce etiquetas a la clase canónica. Si el OT no tiene fila para la clase, el resultado es No disponible.
15. **Escritura:** solo Super Admin con usuario identificable; sin él, 401 y no se escribe. Las escrituras del tarifario de un OT y año se serializan con un candado, y cada elemento editable lleva `rowVersion`. Montos de 0 a 999 999 999 999 pesos, en API y en BD (la prima SOAT, desde 1). Topes: 2 000 filas y 200 cobros vigentes por OT y año. Los errores no repiten celdas del archivo, salvo una lista acotada de tipos no reconocidos.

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

### Decisiones de la enmienda 2

| Tema | Elegida | Descartadas |
|---|---|---|
| Esquema de la edición | Script nuevo (230), esfuerzo S | Ampliar el 229: usa `CREATE TABLE IF NOT EXISTS` y una BD ya migrada quedaría sin columnas y sin error |
| Lote obsoleto | Huella de filas, cobros y marca vigentes, recalculada al confirmar | Solo `rowVersion`: no detecta filas nuevas. Contador en la cabecera: exige crearla siempre |
| Dos precios para el mismo tipo y clase | Índice único que lo impide | Tomar el primero: precio arbitrario. Responder No disponible: el error se descubre tarde |
| Archivo frente a filas manuales | Manda el archivo, con aviso previo | Conservar lo manual: el tarifario deja de coincidir con el documento del OT. Elegir fila por fila: esfuerzo L |
| Fila `REVISAR` | Cotiza con su TOTAL, señalada | No cotizar: deja trámites sin precio por un desglose incompleto. Rechazar el archivo: una fila bloquea la carga |
| Mapa parcial del OT | Solo traduce etiquetas | Exigir todos los mapas: uno a medias apaga clases con tarifa. Consultar el tarifario al resolver: esfuerzo M, mismo resultado |
| Tramos SOAT | Globales y sin traslape, esfuerzo S. Si dos clases usan cortes distintos, se carga la unión y se repite la prima | Tramos por clase: catálogo y pantalla más complejos (M). Validar solo en la API: dos altas simultáneas pueden traslaparse |
| Retiro de una prima SOAT | Borrado lógico | Borrado físico: la auditoría de BD guarda la fila pero no el autor |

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
- Reimportar pisa las correcciones manuales; el preview lo avisa, pero no las conserva.
- Los cobros adicionales no se filtran por trámite, porque la plantilla los describe en texto libre.
- La prima SOAT solo distingue clase y cilindraje (ver P-1).

### Cambios operacionales
- Super Admin: descargar plantilla, subir, preview, confirmar, ver filas y CONTROL; crear, editar y retirar filas y cobros; mantener tramos y primas SOAT y el servicio FLIT de cada compañía.
- Reimportar OT+año retira filas ausentes y conserva el lote anterior.
- Semilla de 5 clases de plantilla y mapas RUNT; **sin** semilla de montos.
- Permiso: `SuperAdminPolicy`. Sin permiso nuevo.
- Año nuevo sigue vacío hasta la primera carga.

## Pendiente de decisión humana

Ninguno impide programar. Mientras falte un dato, el rubro sale No disponible.

| # | Quién | Falta |
|---|---|---|
| P-1 | PO | Cortes de cilindraje y primas SOAT. Confirmar que clase y tramo bastan; si la prima depende de antigüedad, servicio o pasajeros, este esquema no alcanza |
| P-2 | PO | Valor del servicio FLIT por compañía, tipo y año |
| P-3 | PO | Clase canónica de TRACTOCAMION, VOLQUETA, CUATRIMOTO, CUADRICICLO, CICLOMOTOR, MOTOTRICICLO y TRICIMOTO |

P-4, P-5 y DH-1 a DH-4 son del motor y del snapshot: están en ADR-0108.

## ADRs relacionados

- `ADR-0019-motor-parametrizacion-global-superadmin.md` — catálogos globales sin `tenant_id`.
- `ADR-0058-banners-tabla-global-sin-tenant-excepcion.md` — excepción A4/A10/A11.
- `ADR-0027-ot-traspaso-fijado-runt-sin-cambio-manual.md` — OT de traspaso desde RUNT.
- `ADR-0041-certificaciones-externas-modelo-canonico-persistido.md` — no usar JSON como almacén de negocio.
- `ADR-0077-invitacion-masiva-excel-sincrona-sin-persistir-lote.md` (core-api) — precedente OpenXml; **este** tarifario sí persiste lote porque el Excel es la fuente anual.
- ADR-0108 — snapshot de cotización que lee el TOTAL de la fila cotizable.

## Notas para agentes

- **Database Agent**: filas de plantilla + lotes; UNIQUE del grano; `variant` NOT NULL default `''`; página `varchar`; conceptos NULL si `NO APLICA`; `bigint` COP. Retiro siempre lógico. Tramos con `row_version` y auditoría. Las tablas globales no llevan RLS; el servicio FLIT sí, por `tenant_id`.
- **Backend Agent**: identificar OT por código del título o de la hoja Organismo; SUMA y CONTROL con un cálculo único; upsert idempotente; reimportar retira filas ausentes; lookup solo filas cotizables con total > 0; no inventar TOTAL; OpenXml, no librería nueva.
- **Frontend Agent**: upload + preview + tabla de filas con filtros por columna; mostrar CONTROL, origen, variante y tipo FLIT tal cual; edición de filas y cobros; aviso de cambios sobre filas manuales antes de confirmar.
- **QA Agent**: reimportar retira filas que ya no vienen y no duplica; código OT distinto → rechazo; SIN DESGLOSE con TOTAL cotiza; TOTAL 0 → No disponible; si Super Admin pone total > 0 en fila base con tipo FLIT, ya cotiza; variante y bloque PDF no entran al lookup. Ambos formatos del mismo OT dan las mismas filas; preview viejo → 409; tramos traslapados → 422; servicio FLIT en 0 suma 0 y sin fila es No disponible.
- **Security Agent**: solo Super Admin escribe, y ocultar la pantalla no es un control; el servicio FLIT se lee y escribe filtrando siempre por compañía; validar xlsx (tamaño, zip-bomb, fórmulas); sin PII en tarifario.
- **Infra Agent**: sin dependencia nueva; tope de tamaño de upload alineado a otras cargas xlsx.

## Referencias externas

- `docs/ado-drafts/epic-15203/analisis-plantillas-tarifario.md`
- `docs/ado-drafts/epic-15203/diseno-tecnico.md`
- `docs/cotizacion-tramite/tarifas-por-ot/`
- `docs/ado-drafts/epic-15203/analisis-para-plan-implementacion.md` §8.1
