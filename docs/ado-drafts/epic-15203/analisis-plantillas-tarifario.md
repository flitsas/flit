# Análisis de plantillas de tarifario — épica #15203

**Fecha**: 2026-12-29  
**Fuente**: `docs/cotizacion-tramite/tarifas-por-ot/Tarifas_{Barbosa,Envigado,Funza,Guarne,La_Dorada,Medellin,Piedecuesta,Sabaneta}_2025.xlsx`  
**Lectura**: openpyxl, valores calculados (`data_only=True`). 8 archivos, 688 filas de datos.  
**Uso**: el humano aprobó el diseño de la épica con el cambio de que el tarifario se cargue desde estas plantillas. Este análisis alimenta ADR-0104 y el delta de `diseno-tecnico.md`.  
**Cierre humano 29 dic 2026**: variantes = solo fila base; `SIN TIPO ACTIVO` se ve en Super Admin y no se cotiza hasta existir el tipo FLIT; `TOTAL EN CERO` → No disponible, editable por Super Admin; reimportar retira filas ausentes y conserva historial de lote; «Bloque N del PDF» son artefactos, se cargan y no se cotizan.

---

## 1. Estructura común

Las 8 plantillas son isomorfas.

| Pieza | Valor verificado |
|---|---|
| Hojas | Una sola: `Tarifas` |
| Columnas | 21 (A–U) |
| Fila 1 | Título `Tarifas {OT} {año} (código {codigo_ot})` |
| Fila 2 | `Valores en pesos. NO APLICA suma cero.` |
| Fila 3 | Vacía |
| Fila 4 | Encabezados |
| Filas 5+ | Datos; se ignoran filas sin `CÓDIGO TRÁMITE` |

### 1.1 Encabezados (fila 4)

1. `CÓDIGO TRÁMITE *`
2. `TRÁMITE`
3. `VARIANTE`
4. `CLASE *`
5. `NOMBRE EN EL DOCUMENTO`
6. `TIPO EN FLIT`
7. `DERECHOS DEL ORGANISMO`
8. `DERECHOS MINISTERIO`
9. `DERECHOS RUNT`
10. `CUPL (MINISTERIO + RUNT EN UN COBRO)`
11. `LICENCIA, TARJETA O LÁMINA`
12. `ESPECIE VENAL PLACA`
13. `EXPEDICIÓN DE PLACA`
14. `PERMISO PROVISIONAL SIN PLACA`
15. `AUTOADHESIVOS (TAXI)`
16. `TARJETA DE OPERACIÓN`
17. `TOTAL *`
18. `SUMA DE CONCEPTOS`
19. `CONTROL`
20. `PÁGINA`
21. `OBSERVACIÓN`

Los conceptos 7–16 admiten entero en pesos o el literal `NO APLICA` (5 693 celdas con ese literal en el lote). La fila 2 fija la regla: `NO APLICA` suma **cero**, no es un precio.

`PÁGINA` no es siempre entero: Guarne trae el texto `fila 2`. El modelo guarda página como texto.

### 1.2 Identidad del organismo y del año

| Archivo | Título | Código OT | Filas | Códigos trámite | Clases |
|---|---|---:|---:|---:|---|
| Barbosa | Tarifas Barbosa 2025 (código 5079000) | 5079000 | 40 | 14 | CARRO, MOTO, MOTOCARRO |
| Envigado | Tarifas Envigado 2025 (código 5266000) | 5266000 | 122 | 29 | las 5 |
| Funza | Tarifas Funza 2025 (código 25286000) | 25286000 | 125 | 30 | las 5 |
| Guarne | Tarifas Guarne 2025 (código 5318000) | 5318000 | 39 | 12 | CARRO, MOTO, MOTOCARRO |
| La Dorada | Tarifas La Dorada 2025 (código 17380000) | 17380000 | 87 | 28 | las 5 |
| Medellín | Tarifas Medellín 2025 (código 5001000) | 5001000 | 116 | 29 | las 5 |
| Piedecuesta | Tarifas Piedecuesta 2025 (código 68547000) | 68547000 | 61 | 19 | las 5 |
| Sabaneta | Tarifas Sabaneta 2025 (código 5631000) | 5631000 | 98 | 25 | las 5 |

`catalogs.transit_offices.code` es `varchar(10)` UNIQUE. Los 8 códigos caben y existen en el seed RUNT (`27-HU10659-transit-offices-runt-catalog-seed.sql`), incluido Medellín `5001000`.

La carga identifica el OT **por el código del título**, no por el nombre del archivo ni por el nombre del OT. El año sale del mismo título. Si Super Admin sube desde el hub de un OT, el código del título debe coincidir con ese OT; si no, se rechaza el archivo.

---

## 2. Grano

Grano único por archivo: **(`CÓDIGO TRÁMITE`, `VARIANTE`, `CLASE`)**. En los 8 archivos: **0 duplicados**.

`VARIANTE` vacía y `VARIANTE` informada son filas distintas. Ejemplo Medellín `MATRICULA_INICIAL` + `CARRO`:

| VARIANTE | TIPO EN FLIT | TOTAL |
|---|---|---:|
| *(vacía)* | `MATRICULA_NUEVA` | 279 000 |
| Automóvil Publica | `VARIANTE` | 464 200 |
| Bus Microbús, Buseta | `VARIANTE` | 339 300 |
| Vehículo eléctrico | `VARIANTE` | 226 400 |

El modelo anterior `(año, ot, procedure_type, clase canónica) → amount_cop` no puede cargar esto: pierde código de plantilla, variante, desglose y filas sin tipo FLIT activo.

Llave de persistencia e importación idempotente:

`(tariff_year, transit_office_id, template_procedure_code, variant_normalized, vehicle_tariff_class_id)`

`variant_normalized` = trim; vacío se guarda como `''` (nunca NULL) para que el UNIQUE funcione.

---

## 3. Catálogos observados

### 3.1 Clases (canónicas de tarifario)

`CARRO`, `MOTO`, `MOTOCARRO`, `REMOLQUE`, `MAQUINARIA`.

El diseño previo sembraba `CAR` / `MOTORCYCLE` / `TRAILER`. Las plantillas mandan: el código canónico de tarifario es el de la columna `CLASE`. El mapeo RUNT sigue siendo F1 (`AUTOMOVIL` → `CARRO`, etc.).

### 3.2 Códigos de trámite de plantilla (34)

No son iguales a `tramites.procedure_types.code`.

`BLINDAJE`, `CAMBIO_CARROCERIA`, `CAMBIO_COLOR`, `CAMBIO_GPS`, `CAMBIO_MOTOR`, `CAMBIO_PLACAS`, `CAMBIO_SERVICIO`, `CANCELACION_MATRICULA`, `CERTIFICADO_PROPIEDAD`, `CERTIFICADO_TRADICION`, `CONVERSION_GAS`, `DESMONTE_BLINDAJE`, `DUPLICADO_LICENCIA_TRANSITO`, `DUPLICADO_PLACAS`, `INSCRIPCION_PRENDA`, `LEVANTAMIENTO_PRENDA`, `MATRICULA_CON_PRENDA`, `MATRICULA_IMPORTACION`, `MATRICULA_INICIAL`, `MODIFICACION_ACREEDOR`, `RADICACION_CUENTA`, `REGISTRO_RECUPERACION`, `REGRABACION_CHASIS`, `REGRABACION_GENERAL`, `REGRABACION_MOTOR`, `REGRABACION_VIN`, `REMATRICULA`, `RENOVACION_LICENCIA_TRANSITO`, `REPOTENCIACION`, `TRANSFORMACION`, `TRASLADO_CUENTA`, `TRASPASO`, `TRASPASO_ADJUDICACION`, `TRASPASO_INDETERMINADO`.

Ejemplos de divergencia: plantilla `MATRICULA_INICIAL` → FLIT `MATRICULA_NUEVA`; `TRASPASO` → `TRASPASO_STANDARD`; `INSCRIPCION_PRENDA` → `PRENDA_INSCRIPCION`; `DUPLICADO_PLACAS` → `DUPLICADO_PLACA`; `RADICACION_CUENTA` → `RADICADO_CUENTA`; `CONVERSION_GAS` → `CONVERSION_COMBUSTIBLE`.

### 3.3 `TIPO EN FLIT` (688 filas)

| Valor | Filas | ¿Es `procedure_types.code`? |
|---|---:|---|
| `SIN TIPO ACTIVO` | 271 | No. Marca de plantilla |
| `VARIANTE` | 72 | No. Marca de plantilla; coincide con las 72 filas con VARIANTE no vacía |
| `TRASPASO_STANDARD` | 36 | Sí |
| `MATRICULA_NUEVA` | 34 | Sí |
| `RADICADO_CUENTA` | 34 | Sí |
| `DUPLICADO_TARJETA` | 33 | Sí |
| `LEVANTAMIENTO_PRENDA` | 33 | Sí |
| `PRENDA_INSCRIPCION` | 33 | Sí |
| `CANCELACION_MATRICULA` | 32 | Sí |
| `DUPLICADO_PLACA` | 27 | Sí |
| `TRASLADO_CUENTA` | 27 | Sí |
| `CAMBIO_COLOR` | 23 | Sí |
| `CONVERSION_COMBUSTIBLE` | 12 | Sí |
| `CAMBIO_CARROCERIA` | 11 | Sí |
| `BLINDAJE` | 10 | Sí |

Los 13 códigos reales coinciden con tipos del catálogo canónico (`40-catalogo-tipos-tramite-canonico.sql`). En este lote, cuando `TIPO EN FLIT` es un código real **y** `VARIANTE` está vacía, el par `(TIPO EN FLIT, CLASE)` no se repite dentro del mismo archivo: el lookup de cotización por tipo FLIT × clase es unívoco **en esas filas**.

### 3.4 Variantes (25 valores, 72 filas)

`Por acreedor` (10), `Por propietario` (10), `Servicio público` (6), `Adición o retiro de ejes` (5), `Bloque 1 del PDF` (5), `Bloque 2 del PDF` (5), `Segundo bloque del PDF` (5), `Vehículo oficial` (4), `Con cambio de color` (3), `Serie` (3), `Junto con la matrícula inicial` (2), y 14 valores con 1 fila (Taxi, eléctricos, ciclomotor, etc.).

Algunas variantes son de servicio/clase RUNT (Taxi, Bus, eléctrico). Otras son bloques del PDF de origen (`Bloque 1 del PDF`, `Bloque 2 del PDF`, `Segundo bloque del PDF`): el humano las cerró como **artefactos de extracción**. Todas las variantes se cargan y **no se cotizan**; el motor usa solo la fila base (`VARIANTE` vacía).

### 3.5 CONTROL

| CONTROL | Filas | Significado observado |
|---|---:|---|
| `OK` | 362 | Hay TOTAL; desglose presente; suma alineada (La Dorada admite 1 peso: total 242 200, suma 242 199, CONTROL OK) |
| `SIN DESGLOSE` | 324 | Hay TOTAL; conceptos vacíos o `NO APLICA`; `SUMA DE CONCEPTOS` = 0 |
| `TOTAL EN CERO` | 1 | Funza fila 10: `MATRICULA_INICIAL` / `Tricimoto o ciclomotor` / `MOTO` / `VARIANTE` / TOTAL 0 |
| `FALTA TOTAL` | 1 | Piedecuesta fila 44: `CANCELACION_MATRICULA` / sin variante / `MAQUINARIA` / TOTAL vacío |

Funza, Guarne, Piedecuesta y Sabaneta son mayormente `SIN DESGLOSE`. El motor de cotización usa **TOTAL**, no la suma. `SIN DESGLOSE` no impide cotizar si hay TOTAL.

---

## 4. Huecos

### 4.1 `SIN TIPO ACTIVO` (271 filas) — cerrado

Son trámites del tarifario del OT que hoy no tienen tipo FLIT activo (p. ej. `CAMBIO_SERVICIO`, `REMATRICULA`, `CERTIFICADO_TRADICION`). Se **cargan** y se **ven en Super Admin**. No se cotizan hasta que exista el tipo FLIT y la fila quede mapeada a ese código, con variante vacía y `total_cop > 0`.

### 4.2 `VARIANTE` (72 filas) — cerrado

Por ahora el motor usa **solo la fila base** (`VARIANTE` vacía). Las variantes se cargan y Super Admin las ve; no entran al lookup. Si para un tipo × clase no hay fila base cotizable, el rubro organismo queda **No disponible**. No se elige una variante al azar.

### 4.3 `SIN DESGLOSE` (324) — cerrado

Se carga. Rubro organismo = `TOTAL` si `total_cop > 0` y la fila es cotizable. El desglose queda vacío/`NO APLICA`. No se reconstruye la suma.

### 4.4 `FALTA TOTAL` (1) — cerrado para cotizar

Se carga la fila. Sin TOTAL no hay precio. Rubro organismo = **No disponible**. No se usa la suma como fallback. Super Admin puede completar el TOTAL por la interfaz; si entonces la fila es cotizable (`TIPO EN FLIT` real + variante vacía + total > 0), ya puede usarse al cotizar.

### 4.5 `TOTAL EN CERO` (1) — cerrado

Funza marca CONTROL `TOTAL EN CERO` con TOTAL 0. El rubro organismo queda **No disponible** (0 no es precio de cotización). Super Admin puede cambiar o ajustar el valor por la interfaz, incluido pasar de 0 a un valor. Si la fila queda con `total_cop > 0` y es cotizable (tipo FLIT real + variante vacía), ya puede usarse al cotizar. El caso Funza observado es además una variante, así que seguiría fuera del lookup aunque se corrigiera el total, mientras la regla sea solo fila base.

### 4.6 Conceptos `NO APLICA`

Se persisten como NULL + marca `not_applicable`. No se convierten a 0 en columnas de concepto; la regla de suma cero es solo para el CONTROL de la plantilla.

### 4.7 Variantes «Bloque N del PDF» — cerrado

`Bloque 1 del PDF`, `Bloque 2 del PDF` y `Segundo bloque del PDF` son artefactos de extracción. Se cargan y no se cotizan, igual que el resto de variantes.

---

## 5. Modelo estándar de carga

### 5.1 Qué se conserva por fila

Año y OT (del título + código), código de trámite de plantilla, nombre `TRÁMITE`, variante, clase, nombre en el documento, tipo FLIT (texto original, incluidos `SIN TIPO ACTIVO` y `VARIANTE`), los 10 conceptos, TOTAL, suma, CONTROL, página, observación, lote de importación.

### 5.2 Flujo Super Admin

1. Descargar plantilla vacía estándar (mismas 21 columnas, filas 1–4).
2. Subir `.xlsx` en el tarifario del OT (o en Plataforma, eligiendo OT).
3. Validar: una hoja `Tarifas`, 21 encabezados exactos, título parseable, código OT existente, año = año seleccionado, clases conocidas, grano sin duplicados, códigos de trámite no vacíos.
4. Preview: altas, actualizaciones, filas con CONTROL ≠ OK, conteo `SIN TIPO ACTIVO` / `VARIANTE`.
5. Confirmar: upsert idempotente por la llave de §2. Reimportar el mismo archivo no duplica.
6. Reimportar el mismo OT+año: se **retiran** del tarifario vigente las filas que ya no vienen en el archivo; se **conserva** el historial del lote anterior.
7. Edición puntual Super Admin: puede corregir un TOTAL (incluido pasar de 0 o vacío a un valor). Si la fila queda con total > 0 y es cotizable (tipo FLIT real + variante vacía), el motor ya puede usarla.

Parser: `DocumentFormat.OpenXml` (ya está en el repo; no ClosedXML/EPPlus). Mismas defensas que invitaciones masivas: tamaño, zip-bomb, tope de filas, no evaluar fórmulas.

### 5.3 Lookup de cotización (motor)

```
organismo = fila donde
  año, ot, clase canónica,
  flit_procedure_type_code = procedure_types.code de la instancia,
  variant = '',
  total_cop IS NOT NULL,
  total_cop > 0   -- TOTAL EN CERO o FALTA TOTAL → No disponible hasta que Super Admin ajuste
→ amount = total_cop
si no hay fila → No disponible
```

No se usa `CÓDIGO TRÁMITE` de plantilla como tipo de la instancia. El puente es `TIPO EN FLIT`. Variantes (incluidos los bloques del PDF) no entran al lookup.

Flag impuesto/semaforización **no** viene en la plantilla: sigue en `admin.transit_office_year_settings`.

### 5.4 Qué no hace la carga

- No inventa TOTAL ni completa desglose.
- No crea tipos FLIT nuevos.
- No cotiza variantes, bloques del PDF ni `SIN TIPO ACTIVO` (este último hasta que exista el tipo FLIT).
- No toca Persona Natural ni `admin.persona_natural_tariffs`.
- No escribe FUR ni `valor_venta`.

---

## 6. Decisiones humanas (29 dic 2026)

1. **Variantes:** por ahora solo la fila base (`VARIANTE` vacía). Las variantes se cargan pero no se usan al cotizar.
2. **SIN TIPO ACTIVO:** se cargan y se ven en Super Admin; no se cotizan hasta que exista el tipo FLIT.
3. **TOTAL EN CERO:** el rubro organismo queda No disponible; Super Admin puede cambiar o ajustar el valor por la interfaz. Si queda total > 0 y la fila es cotizable, ya se usa al cotizar.
4. **Reimportar mismo OT+año:** se retiran las filas que ya no vienen en el archivo, conservando el historial del lote anterior.
5. **Variantes «Bloque N del PDF»:** artefactos de extracción; se cargan pero no se cotizan.
