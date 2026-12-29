# Épica #15203 — Análisis para el plan de implementación

Fuente: [work item 15203](https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15203/) en Azure DevOps, proyecto **FLIT - EVOLUTION**.  
Lectura: 28 dic 2026. Revisión del ítem: **7**. Sin comentarios en Discussion. Sin Features ni historias hijas.  
Rama local contrastada: `develop`.

Este archivo reúne la ficha ADO, el requerimiento completo, la demo adjunta, el estado actual del código y los huecos que hay que cerrar **antes** de redactar el plan de implementación. No descompone la épica, no crea work items y no cambia estados.

---

## 1. Veredicto de entrada

La épica pide cotizar el trámite de **compañía** en FLIT 2.0: un total único, armado sin digitación, a partir del tarifario del organismo, la retención del 1 % cuando aplique, el servicio de FLIT de la gestora y lo pendiente (SOAT vencido y comparendos). El impuesto o semaforización se informa y no se suma.

Hoy esa cotización **no existe en el wizard de compañía**. Sí existe una cotización distinta en el portal de **Persona Natural**, con otro modelo de tarifas (sin clase de vehículo, con vigencia versionada y con servicio FLIT que puede variar por organismo). La épica deja Persona Natural fuera de alcance y afirma que «hoy no hay cotización ni tarifario en FLIT 2.0»; esa frase es cierta para compañía e incompleta para el producto.

El ítem está en **Active** desde el 28 dic 2026, en el **Sprint 22** (sprint activo ese mismo día), sin tag `DOR`, sin Features hijas y sin diseño técnico. Por proceso FLIT todavía no hay HUs que activar ni código que implementar. El siguiente paso natural es refinar, partir en Features y diseñar, no implementar.

**Tamaño estimado del requerimiento:** transversal (admin de tarifas, catálogo de clases, consultas RUNT/SIMIT/avalúo/SOAT, persistencia en el trámite, wizard y detalle, permisos Super Admin). Cabe en `/refine-requirement` porque es ambiguo, caro de equivocar y, con alta probabilidad, supera 5 HUs.

---

## 2. Ficha ADO

| Campo | Valor |
|---|---|
| ID | 15203 |
| Tipo | Epic |
| Título | `[ trámites ] Cotizar el trámite: lo que cobra el organismo, la retención y el servicio de FLIT` |
| Estado | Active |
| Motivo | Implementation started |
| Prioridad | 2 |
| Área de valor | Business |
| Proyecto | FLIT - EVOLUTION |
| Área | FLIT - EVOLUTION |
| Iteración | FLIT - EVOLUTION \ Sprint 22 |
| Asignado a | Juan Felipe Montoya Garcia (juan.montoya@flitsas.com) |
| Creado por | Andrés Jimenez Guerra (andres.jimenez@flitsas.com) |
| Creado | 20 dic 2026, 16:43 (America/Bogota) |
| Activado | 28 dic 2026, 10:40 (America/Bogota), por Juan Felipe Montoya Garcia |
| Último cambio | 28 dic 2026, 17:21 (America/Bogota), por Juan Felipe Montoya Garcia |
| Tags | Ninguno |
| Story Points | No definidos |
| Acceptance Criteria (campo) | Vacío. Los criterios viven dentro de la descripción |
| Comentarios | 0 |
| Padre | Ninguno |
| Hijos | Ninguno |
| Enlace | https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/15203/ |

### Adjunto

| Nombre | Comentario | Tamaño | Fecha |
|---|---|---|---|
| `flit2-cotizar-tramite-demo.html` | Demo HTML cotizar el trámite | 19 401 bytes | 20 dic 2026, 16:43 (America/Bogota) |

La descripción dice que el enlace público del sitio de demos no está configurado. La única demo disponible es este HTML.

### Historial de revisiones

| Rev | Fecha (Bogotá) | Quién | Qué cambió |
|---|---|---|---|
| 1 | 20 dic 2026, 16:43 | Andrés Jimenez Guerra | Creación. Estado New. Iteración raíz del proyecto. Sin asignado |
| 2 | 20 dic 2026, 16:43 | Andrés Jimenez Guerra | Se adjunta la demo HTML |
| 3 | 21 dic 2026, 14:58 | Andrés Jimenez Guerra | Asignado a Willyn Londoño Calle. Iteración Sprint 21 |
| 4 | 23 dic 2026, 08:39 | Laura Yesenia Monsalve | Iteración Sprint 22 |
| 5 | 28 dic 2026, 10:40 | Juan Felipe Montoya Garcia | Reasignado a Juan Felipe Montoya Garcia |
| 6 | 28 dic 2026, 10:40 | Juan Felipe Montoya Garcia | Estado → Active |
| 7 | 28 dic 2026, 17:21 | Juan Felipe Montoya Garcia | Resaltado amarillo en reglas 6, 7 y 13 y en los criterios de total y reemplazo. El texto de negocio no cambió |

El resaltado de la rev 7 marca como recientes: servicio FLIT por tipo de trámite e independiente del organismo; suma de SOAT vencido y comparendos, con bloqueo si hay deuda SIMIT; total como estimación hasta la factura; total único con conceptos a la vista; recotización que reemplaza el total en el mismo radicado; valor de venta intacto en Datos comerciales.

### Hallazgos de proceso (para el plan, no para implementar ya)

1. **Sprint activo.** El 28 dic 2026 el sprint activo del equipo es Sprint 22 (28 dic 2026 – 7 ene 2027). La convención FLIT asigna trabajo al sprint **siguiente**. En ADO no existe todavía Sprint 23.
2. **Tag `DOR`.** La épica no lo tiene. Un Feature hijo tampoco debería pasar a Active sin ese tag.
3. **Tipo Epic sin descomposición.** No hay Features ni User Stories. `/decompose-feature` opera sobre un Feature, no sobre una Epic. Primero hay que partir la épica en Features.
4. **Activación prematura.** Está Active con motivo «Implementation started» y no hay implementación ni HUs. El gate de activar HU no aplica todavía porque no hay HU.
5. **Sin Discussion.** No hay checkpoint `[Orchestrator]` ni decisiones de refinamiento registradas.

---

## 3. Requerimiento transcrito

### 3.1 Contexto

Hoy no hay cotización del trámite ni tarifario en el flujo de compañía de FLIT 2.0. El valor que cobra el organismo de tránsito cambia por organismo, por tipo de trámite y por clase de vehículo. Cada organismo publica su tarifario en un formato distinto (filas, conceptos con total, o matriz). Ese valor no se escribe a mano.

Además del cobro del organismo hay otros conceptos: retención en la fuente del 1 % en el traspaso cuando el vendedor es persona natural (Art. 398 ET, se gira a la DIAN); servicio de FLIT que configura cada compañía gestora; y requisitos para que el trámite proceda (SOAT vigente, sin comparendos, impuesto al día). Algunos organismos cobran impuesto o semaforización municipal, sin fuente nacional de consulta.

El cliente es la compañía que crea el trámite. La épica cubre solo el trámite de compañía. Persona Natural queda como está. Super Admin ya administra organismos y compañías; esas pantallas hoy no guardan montos de compañía.

### 3.2 Objetivo

Con la placa o el VIN, el trámite queda con una cotización en un solo total:

- lo que cobra el organismo, sacado del tarifario según trámite y clase de vehículo;
- más la retención del 1 % cuando aplique;
- más el servicio de FLIT de la gestora;
- más lo que haya que poner al día (SOAT vencido, comparendos).

Cuando el organismo cobra impuesto o semaforización, se informa que el total puede ser mayor según las vigencias pendientes y se recomienda estar al día. El número nunca se escribe a mano.

### 3.3 Cómo sabremos que funcionó

| Pieza | Texto de la épica |
|---|---|
| Indicador | De los trámites cotizados, cuántos quedan con un total armado a partir del tarifario (trámite × clase de vehículo) más los conceptos que apliquen, sin que nadie digite el valor |
| Hoy | No se mide: no existe la cotización de compañía. El gestor estima por fuera |
| Meta | Con placa o VIN, el trámite muestra organismo + retención si aplica + servicio FLIT + pendientes (SOAT, comparendos) en un total, y el aviso de impuesto cuando el organismo lo cobra. Una cotización nueva del mismo trámite reemplaza el total anterior. Sin tarifa del organismo para ese cruce, no hay cotización |
| Cómo se mide | Trámite de prueba, consulta de placa, total igual a la suma de conceptos. Al cambiar clase u organismo, el valor del organismo cambia según el tarifario. El total se concilia después contra la factura real del organismo |

### 3.4 Alcance incluido

- Consultar placa o VIN y traer, vía RUNT, clase de vehículo, organismo de matrícula, avalúo, vigencia del SOAT y comparendos.
- Cargar y mantener el tarifario de cada organismo (trámite × clase de vehículo → total que cobra el organismo).
- Cargar el servicio de FLIT de la gestora, por tipo de trámite.
- Armar el total: organismo + retención 1 % (traspaso con vendedor persona natural) + servicio FLIT + SOAT si está vencido + comparendos si hay.
- Informar impuesto o semaforización cuando el organismo lo cobra. Ese valor no se suma.
- Guardar el total en el trámite y reemplazarlo si se cotiza otra vez.
- Impedir la cotización si falta la tarifa del organismo para ese cruce.
- Dejar el valor de venta como está: no es la cotización.

### 3.5 Fuera de alcance

- Persona Natural.
- Cálculo de la deuda de impuesto o semaforización (no hay API nacional; solo se informa).
- SOAT como producto: solo vigencia y, si está vencido, valor de renovación.

### 3.6 Permisos

| Rol | Qué hace | Permiso nuevo |
|---|---|---|
| Super Admin | Carga el tarifario de cada organismo (trámite × clase) y el servicio de FLIT de la gestora por tipo de trámite. Es el rol que ya administra organismos y compañías | No |
| Quien ya consulta el trámite | Ve el total y sus conceptos | No |
| Quien solo consulta | No carga tarifarios ni servicio de FLIT | — |

### 3.7 Reglas de negocio

1. Lo que cobra el organismo sale del cruce organismo × tipo de trámite × clase de vehículo. No se escribe a mano.
2. El total del tarifario del organismo ya incluye derechos del trámite, facturación, RUNT y Ministerio. FLIT guarda ese total.
3. Clase y organismo de matrícula los trae el RUNT por placa o VIN. En traspaso, el organismo es el del vehículo y no se cambia.
4. La clase RUNT se mapea a la clase del tarifario (catálogo canónico), porque cada organismo la nombra distinto.
5. La retención es el 1 % del avalúo, solo en traspaso y solo si el vendedor es persona natural. Va a la DIAN. El valor de venta no puede ser menor al avalúo; si lo es, la base es el avalúo.
6. El servicio de FLIT lo configura la compañía gestora por tipo de trámite. No cambia con el organismo.
7. SOAT y comparendos se traen por la placa. Si el SOAT está vencido, se suma su valor de renovación. Si hay comparendos, se suma su valor y, con deuda en SIMIT, el trámite no procede.
8. Si el organismo cobra impuesto o semaforización, se informa que el total puede ser mayor. Ese valor no se suma.
9. El total es uno solo e incluye los conceptos que apliquen. No hay campo para escribir el número.
10. El total se guarda en el trámite. Recotizar el mismo trámite reemplaza el total anterior en el mismo radicado.
11. Sin tarifa para organismo × trámite × clase, no hay cotización hasta que exista.
12. El valor de venta del traspaso no es la cotización y no se reemplaza con ella.
13. El total es una estimación hasta la factura: se concilia después contra el comprobante real del organismo que FLITO ya valida.

### 3.8 Criterios funcionales

**Consulta por placa o VIN**

- Con placa o VIN se consulta el RUNT y se traen clase, organismo de matrícula, avalúo, vigencia del SOAT y comparendos.
- Si no hay vehículo, se avisa y no hay cotización.
- La clase RUNT se muestra junto con la clase equivalente del tarifario.

**Lo que cobra el organismo**

- Con organismo, trámite y clase, el sistema toma el total del tarifario de ese organismo.
- Si falta la tarifa: «No hay cotización: falta la tarifa de lo que cobra el organismo para este trámite y clase de vehículo». No se ofrece campo para escribir el número.

**Retención, servicio y requisitos**

- En traspaso con vendedor persona natural, se suma el 1 % del avalúo, identificado como concepto a la DIAN.
- Se suma el servicio de FLIT de la gestora para ese tipo de trámite.
- Si el SOAT está vencido, se suma su valor de renovación. Si hay comparendos, se suman y se advierte que bloquean el trámite.

**Impuesto / semaforización (informativo)**

- Si el organismo cobra impuesto o semaforización, bajo el total: «Este organismo cobra impuesto / semaforización. Según las vigencias de impuesto pendientes, el total puede ser mayor. Se recomienda estar al día para garantizar la totalidad.»
- Ese valor no se suma al total.

**Total y reemplazo**

- El total es uno solo, con sus conceptos a la vista.
- Recotizar el mismo trámite reemplaza el total anterior en el mismo radicado.
- El valor de venta sigue en Datos comerciales y no cambia al cotizar.

### 3.9 Casos borde

- Mismo trámite y organismo, distinta clase: el valor del organismo cambia (moto ≠ carro).
- Mismo trámite y clase, distinto organismo: el valor cambia según el tarifario de cada uno.
- Traspaso con vendedor que no es persona natural: no se suma la retención.
- Organismo sin tarifa para ese trámite y clase: no hay cotización.
- Organismo que no cobra impuesto ni semaforización: no aparece el aviso.
- SOAT vigente y sin comparendos: no hay valores adicionales por esos conceptos.
- Comparendos en SIMIT: se suman y se advierte que el trámite no procede hasta pagarlos.
- Valor de venta menor al avalúo: la retención se calcula sobre el avalúo.

### 3.10 Datos e integraciones (según la épica)

- RUNT vía Kyverum: clase, organismo de matrícula, avalúo, vigencia del SOAT y comparendos. SIMIT directo como respaldo de comparendos.
- Tarifario por organismo, parametrizado por Super Admin. FLIT normaliza los formatos publicados a trámite × clase → total.
- Catálogo canónico de clases y mapeo con la clase RUNT y con la de cada organismo.
- Servicio de FLIT por compañía gestora y tipo de trámite.
- Retención 1 % sobre el avalúo (Art. 398 ET) en traspaso con vendedor persona natural.
- Impuesto y semaforización: se informa, no se suma. La épica dice que el impuesto se concilia por recibo/OCR como ya lo maneja FLITO.
- Conciliación posterior del total contra la factura real del organismo.
- Datos de demo ficticios con tarifarios 2025 reales: placas `FLT123`, `MOT45E`, `CAR789`; organismos Envigado, Medellín y Guarne; gestora Demo Andina.

### 3.11 Diseño UX (según la épica)

Pantalla única, de arriba abajo, en cuatro bloques. Franja de demo: «DEMO · Datos ficticios · tarifarios 2025 reales · consulta RUNT simulada».

1. **Vehículo y consultas.** Placa o VIN. Resultado RUNT (placa, VIN, clase, marca y línea, organismo, avalúo) y tres validaciones: impuesto/semaforización (informativo), SOAT, comparendos. Cada validación nombra su fuente.
2. **Trámite.** Tipo de trámite del organismo del vehículo. En traspaso, interruptor «El vendedor es persona natural».
3. **Cotización.** Grupo «Costo del trámite» (organismo, retención si aplica, servicio FLIT) y grupo «Para poder hacer el trámite» (SOAT vencido, comparendos). Total único. Aviso de impuesto si aplica.
4. **De dónde sale el valor del organismo.** Matriz trámite × clase con la celda usada resaltada.

Casos de demo: `FLT123` (Envigado, carro), `MOT45E` (Guarne, moto, con 1 % en traspaso), `CAR789` (Medellín, no cobra impuesto).

La épica no dice en qué pantalla real del wizard o del detalle de compañía se inserta este flujo. La demo es autónoma.

---

## 4. Lectura de la demo HTML

Archivo: `flit2-cotizar-tramite-demo.html`. Es un prototipo de una sola página, con datos en memoria y consultas simuladas. Sirve como contrato visual y de cálculo, no como especificación de persistencia ni de permisos.

### 4.1 Fórmula que implementa la demo

```
clase_tarifario = MAP_CLASE[clase_RUNT]  // Automóvil→Carro, Motocicleta→Moto, …
valor_organismo = TARIFARIO[organismo].tramites[tipo][clase_tarifario]
                  // null → no hay cotización

retencion = 1% del avalúo   si tipo contiene "traspaso" Y checkbox vendedor PN
          = 0               en cualquier otro caso
          // Math.round; la demo NO mira el valor de venta

servicio = GESTORA.servicio[tipo]  o  GESTORA.porDefecto (45 000)

subtotal_tramite = valor_organismo + retencion + servicio
subtotal_requisitos = (SOAT vencido ? valor_renovacion : 0) + deuda_SIMIT
total = subtotal_tramite + subtotal_requisitos

si organismo.cobraImpuestoInterno → aviso; el impuesto NO entra al total
```

Si falta la celda del tarifario, la demo muestra: «No hay cotización: el tarifario de {organismo} no tiene valor para «{trámite}» en «{clase}».» El copy de la épica es más largo y nombra el trámite y la clase.

### 4.2 Tarifarios de muestra 2025 (demo)

**Tránsito de Envigado** — cobra impuesto interno. Clases: Carro, Moto, Motocarro, Remolque.

| Trámite | Carro | Moto | Motocarro | Remolque |
|---|---:|---:|---:|---:|
| Traspaso de propiedad | 191 700 | 139 400 | 184 200 | 169 300 |
| Matrícula | 140 100 | 126 500 | 127 100 | 206 900 |
| Traslado de matrícula | 232 000 | 171 200 | 171 200 | 232 000 |
| Cancelación de matrícula | 234 500 | 170 200 | 234 500 | 234 500 |

**Secretaría de Movilidad de Medellín** — no cobra impuesto interno. Clases: Carro, Moto.

| Trámite | Carro | Moto |
|---|---:|---:|
| Cambio de placa | 203 300 | 173 400 |
| Cambio de servicio | 233 200 | — (sin tarifa) |
| Conversión a gas natural | 120 000 | 120 000 |

**Tránsito de Guarne** — cobra impuesto interno. Clases: Moto, Carro, Motocarro.

| Trámite | Moto | Carro | Motocarro |
|---|---:|---:|---:|
| Matrícula inicial | 177 196 | 189 437 | 177 196 |
| Traspaso de propiedad | 210 697 | 210 697 | 210 697 |
| Duplicado de placas | 117 945 | 117 945 | 117 945 |

Los nombres de trámite de la demo **no coinciden** con los códigos actuales de `tramites.procedure_types` (p. ej. `TRASPASO_STANDARD`). El plan tendrá que decidir el catálogo de tipos cotizables por organismo.

### 4.3 Vehículos de muestra

| Placa | VIN | Clase RUNT | Organismo | Avalúo | SOAT | SIMIT | Impuesto (simulado) |
|---|---|---|---|---:|---|---|---|
| MOT45E | LBPKE1409N0012345 | Motocicleta | Guarne | 8 500 000 | Vigente hasta 15/03/2027 | Sin deudas | Al día |
| FLT123 | 9BWZZZ377VT004251 | Automóvil | Envigado | 38 000 000 | Vencido, renovar 720 000 | Debe 468 900 (1) | Puede tener vigencias pendientes |
| CAR789 | KNAB2511AJT123456 | Automóvil | Medellín | 32 000 000 | Vencido, renovar 710 000 | Sin deudas | Al día (el organismo no cobra) |

La demo también resuelve por VIN. Si no hay vehículo: aviso y se cierran los pasos siguientes.

Servicio FLIT de Demo Andina (por tipo, no por organismo): Traspaso 60 000 · Matrícula 50 000 · Matrícula inicial 55 000 · Traslado 45 000 · Cancelación 40 000 · Cambio de placa 48 000 · Cambio de servicio 52 000 · Conversión a gas 70 000 · Duplicado 35 000 · por defecto 45 000.

### 4.4 Totales de ejemplo (cálculo de la demo, traspaso, vendedor PN marcado)

Estos números salen de ejecutar la fórmula de la demo. Sirven como oráculo de prueba cuando el plan defina fixtures.

**MOT45E · Guarne · Traspaso · Moto · vendedor PN**

- Organismo 210 697 + retención 85 000 (1 % de 8 500 000) + servicio 60 000 = subtotal trámite 355 697
- Requisitos 0
- Total **355 697**
- Aviso de impuesto: sí

**FLT123 · Envigado · Traspaso · Carro · vendedor PN**

- Organismo 191 700 + retención 380 000 (1 % de 38 000 000) + servicio 60 000 = subtotal trámite 631 700
- SOAT 720 000 + comparendos 468 900 = 1 188 900
- Total **1 820 600**
- Aviso de impuesto: sí
- Comparendos: la demo suma el valor y el copy de la épica además advierte que el trámite no procede

**CAR789 · Medellín ·** el tarifario de Medellín en la demo **no incluye traspaso**. El primer tipo es «Cambio de placa». Con ese tipo, carro, SOAT vencido:

- Organismo 203 300 + servicio 48 000 = 251 300
- SOAT 710 000
- Total **961 300**
- Aviso de impuesto: no
- Retención: no aplica (no es traspaso)

### 4.5 Diferencias demo ↔ descripción de la épica

| Tema | Descripción ADO | Demo HTML | Impacto en el plan |
|---|---|---|---|
| Franja | «consulta RUNT simulada» | «consultas RUNT / Impuestos / SOAT / SIMIT simuladas» | Menor |
| Impuesto | Solo aviso; sin fuente automática | El check de impuesto usa `alDia` simulado y puede decir «Puede tener vigencias pendientes» | Hay que decidir si el check informa un estado o solo si el organismo cobra |
| Valor de venta vs avalúo | Regla 5: si la venta es menor, la base de retención es el avalúo | La retención usa solo el avalúo; no hay campo de valor de venta | El plan debe fijar la base y si se valida la venta |
| Servicio FLIT ausente | No hay regla de valor por defecto | Usa 45 000 si el tipo no está configurado | ¿Falta de servicio bloquea la cotización, como la tarifa del organismo? |
| Tipos de trámite | «tipo de trámite del organismo» | Lista propia por organismo, distinta del catálogo FLIT | Hay que mapear tipos |
| Persistencia | Guardar y reemplazar en el radicado | No persiste | La demo no cubre recotización ni detalle |
| Super Admin | Carga tarifario y servicio | No hay pantallas de carga | El plan necesita UX de administración |
| Encaje en el producto | Habla de «el trámite» | Pantalla suelta | Hay que ubicar el bloque en wizard y/o detalle |
| Copy de tarifa faltante | Texto largo de la épica | Texto corto de la demo | Unificar copy |
| MOT45E | Caso de moto + 1 % | Etiqueta de ejemplo «al día» | Coherente en datos; el rótulo de la demo es de requisitos, no de retención |

La demo deja una función `impuestoDeuda` e `adicionales` del tarifario que hoy no tienen datos. No forman parte del alcance escrito.

---

## 5. Estado actual del producto (develop, 28 dic 2026)

Exploración de solo lectura sobre `services/core-api`, `frontend` y `docs`. El resumen `context/00-resumen-del-aplicativo.md` está fechado 2026-08-04 y quedó atrás en consultas y gates; las anclas de abajo se reverificaron contra código.

### 5.1 Cotización y tarifas

| Hecho | Evidencia |
|---|---|
| El wizard de compañía no cotiza el trámite | `frontend/app/tramites`: 0 coincidencias de cotización. El detalle comercial muestra valor de venta, causal, tasa, derechos y método de pago |
| Persona Natural sí cotiza | `CotizadorPersonaNatural.Calcular`; RPC de fachada; portal `frontend-personanatural`. Líneas típicas: derechos de tránsito + servicio FLIT (+ adicionales) |
| Tarifas PN | Tabla `admin.persona_natural_tariffs` (DDL `153-HU14071-tarifas-persona-natural.sql`). Conceptos: `DERECHOS_TRANSITO`, `SERVICIO_FLIT`, transformaciones, `ENVIO_DOCUMENTO`. Ámbito: tipo × organismo, con valor general. Versionado por vigencia. Sin dimensión de clase de vehículo |
| Precedencia PN | Organismo pisa el valor general. Sin tarifa vigente → `tarifa_no_vigente`; no se inventa precio |
| UI Super Admin PN | `/admin/plataforma/persona-natural` pestaña Tarifas. El OT ve precios en `/admin/transit-offices/[id]/portal-persona-natural` |
| Organismos y tipos de compañía | `catalogs.transit_offices` y `tramites.procedure_types` no tienen columnas de monto |
| Datos comerciales de compañía | `tramites.procedure_instance_commercial`: `valor_venta`, `causal`, `tasa_impuesto`, `derechos`, `metodo_pago`, más trazas de avalúo sugerido. `CommercialForm` captura avalúo + valor de venta. Causal, tasa, derechos y método ya no se capturan ahí; el PUT los reenvía si existían |

Consecuencia para el plan: reutilizar el cotizador PN tal cual **no** cubre clase de vehículo, retención, SOAT, comparendos ni servicio por gestora independiente del organismo. Hay que decidir si el tarifario de compañía es un modelo nuevo o una extensión, y cómo convive con las tarifas PN que la épica pide dejar quietas.

### 5.2 Consultas que la épica da por hechas

| Dato pedido | Qué hay hoy | Hueco |
|---|---|---|
| Consulta por placa o VIN | `POST /api/v1/tramites/instances/{id}/consultations/{templateCode}`. Templates `RUNT_VEHICLE`, `RUNT_ACTOR_NATURAL`, `SIMIT_ACTOR`. Cadena Kyverum-first con fallback Verifik | La consulta vive dentro de una instancia ya creada. La demo consulta antes de armar el trámite |
| Clase de vehículo | Hydrated `vehicle_class` = clase RUNT (`KyverumRuntVehicleResultMapper`, mapper `kyverum-v4`) | Falta el catálogo canónico de tarifario y el mapeo RUNT → clase de tarifa |
| Organismo de matrícula | Hydrated `transit_office_name`. En traspaso el preflight resuelve `transit_office_id` contra OT habilitados de la empresa (`ITransitOfficeResolver`, match por nombre) | Si el nombre RUNT no coincide con un OT habilitado, no se inventa el id. El tarifario necesita ese id |
| Avalúo | **No** viene del mapper RUNT. El avalúo comercial sugerido sale de Fasecolda, base gravable y Mercado Libre (`GET /instances/{id}/commercial/suggested-value`) | La épica dice «RUNT vía Kyverum: avalúo». Hay que fijar la fuente oficial de la base del 1 % |
| Vigencia SOAT | Hydrated `soat_estado`, `soat_vencimiento`, póliza, aseguradora, expedición. Gate `SoatGate` | El RUNT hidrata vigencia, no el **valor de renovación** |
| Comparendos | SIMIT/Kyverum Fines/Flit Fines. Check `multas` con cantidad y `totalPagar`. Detalle: número, fecha, valor, organismo, estado | En preflight las multas **advierten** (`warn`). En traspaso, `SimitCompradorGate` puede bloquear si `ComparendosBloquean` (default true). La épica pide sumar el valor **y** bloquear |
| Impuesto | Gate de traspaso `impuesto_pendiente` pide confirmar paz y salvo. OCR de paz y salvo existe. El adjunto externo FLITO marca `impuesto_departamental_pagado` y, según el handler de adjuntos, no corre OCR | La épica atribuye a FLITO conciliación por OCR. El código de adjuntos FLITO no OCR-ea. El producto Impuestos liquida por otro servicio |

### 5.3 Gates actuales que chocan o se solapan con la cotización

- **SOAT.** Check de preflight; política compañía+OT puede bajar fail a warn. En ruta de placa asignada, `SoatGate` exige vigente. Enviar al OT usa `validate_soat_with_runt`.
- **Comparendos.** Crear el trámite no se bloquea por multas. Radicar/continuar traspaso sí puede bloquearse. La cotización de la épica suma la deuda y advierte que el trámite no procede.
- **Impuesto.** En traspaso, si el preflight deja impuesto en unknown y no hay paz y salvo, el paso se bloquea hasta confirmar. La épica de cotización solo informa.
- **Valor de venta.** El formulario exige `valorVenta > 0`. No hay validación de «venta ≥ avalúo».
- **Vehículo inexistente.** El wizard ya bloquea si el RUNT no encuentra el vehículo. Encaja con «si no hay vehículo, no hay cotización».

### 5.4 Catálogos de clase y tipo

- `tramites.vehicle_classification_fur` mapea clasificación RUNT → plantilla FUR `AUTOMOTOR` \| `MAQUINARIA` \| `REMOLQUES`. No es un catálogo de clases de tarifario (`Carro`, `Moto`, `Motocarro`, `Remolque`).
- No existe `catalogs.vehicle_classes`.
- `PlateRangeRules.CarVehicleClasses` agrupa clases para formato de placa; no sirve como tarifario.
- Tipos de trámite: catálogo global. Lista blanca solo para portal PN. Grants compañía–OT en `admin.tenant_transit_office_grants`. `OtOperabilityGate` mira OT activo/perfil, no un cruce tipo × organismo × tarifa.

### 5.5 Superficies de UI relevantes

| Superficie | Ruta / componente | Relación con la épica |
|---|---|---|
| Alta de trámite compañía | `/tramites/nuevo/[procedureTypeCode]` → `TramiteWizard` | Candidata a mostrar la cotización |
| Wizard de instancia | `/tramites/[instanceId]` | Consultas, requisitos, datos comerciales |
| Datos comerciales | `CommercialForm` dentro de Requisitos | Valor de venta y avalúo; no debe mezclarse con el total cotizado |
| Detalle | `TramiteDetalleModal` + `TramiteDetalleComercial` | Quien consulta el trámite debería ver total y conceptos |
| Super Admin compañías | `/admin/companies` | Carga del servicio FLIT por gestora, según la épica |
| Super Admin organismos | `/admin/transit-offices` y hub `/admin/transit-offices/[id]/*` | Candidata a tarifario por organismo. Hoy el hub redirige a client-procedures; hay documents, rules, requirements, users, webhooks, portal PN |
| Tarifas PN | `/admin/plataforma/persona-natural` | Fuera de alcance; no mezclar sin decisión explícita |

### 5.6 Trabajo ADO relacionado (no hijo de 15203)

La búsqueda por «cotiz» solo devolvió la propia épica 15203. La búsqueda por SOAT/tarifas devolvió historias ya resueltas de gates SOAT, certificados y certificaciones RUNT (p. ej. #10610, #10973, #11134, #11303). Esas piezas son **dependencias de datos**, no alcance de esta épica.

En FLIT - DIAGNOSTICO no hay ítems de cotización ni tarifario.

Las tarifas y la cotización de Persona Natural están ancladas en código a la épica #14021 y al Feature de precios OT #14297. Esas consultas por ID no devolvieron ficha en esta lectura; el plan debe tratarlas como precedente de producto, no como padre de 15203.

---

## 6. Huecos y contradicciones que el plan debe cerrar

Cada ítem es una decisión o un trabajo de diseño. Sin esto, las HUs nacerían ambiguas.

### 6.1 Producto y alcance

1. **Partir la épica.** Una Epic Active sin Features no es implementable. Propuesta de corte (borrador, no aprobado):  
   - F1 Catálogo canónico de clases y mapeo RUNT/organismo.  
   - F2 Tarifario de organismo (trámite × clase → total) + marca «cobra impuesto/semaforización».  
   - F3 Servicio FLIT por compañía gestora y tipo de trámite.  
   - F4 Motor de cotización, persistencia y recotización en el trámite de compañía.  
   - F5 Experiencia en wizard/detalle (consulta, conceptos, total, aviso, tarifario resaltado).  
   - F6 Conciliación posterior contra factura del organismo (si entra en esta épica).  
   Cada Feature, al descomponerse, respeta el máximo de 8 HUs.

2. **Encaje en el flujo real.** ¿La cotización es un paso nuevo, un bloque dentro de Requisitos, una tarjeta del detalle, o las tres? ¿Se cotiza al crear, al consultar el vehículo, al elegir tipo, o al radicar?

3. **Consulta sin instancia.** La demo consulta placa/VIN antes de elegir trámite. El API actual consulta dentro de una instancia. El plan debe decir si se reutiliza el preflight o si hace falta una consulta previa.

4. **Matrícula inicial.** A menudo no hay placa todavía. La épica admite VIN. Hay que confirmar qué organismos y tipos de matrícula entran, y de dónde sale el organismo si el RUNT aún no lo trae.

5. **Tipos cotizables.** La demo usa nombres de tarifario por organismo. FLIT usa `procedure_types` globales. Falta la tabla de equivalencia.

6. **Conciliación (regla 13).** ¿Es de esta épica o de un incremento posterior? Hoy no hay cotización de compañía que conciliar. El plan debe acotar si solo se guarda el total estimado o si también se cruza con el comprobante.

### 6.2 Datos que la épica atribuye al RUNT y el código no entrega así

7. **Fuente del avalúo.** RUNT/Kyverum no hidrata avalúo. El producto ya sugiere avalúo comercial por otras fuentes. El 1 % necesita una base única, auditable y estable al recotizar.

8. **Valor de renovación del SOAT.** El RUNT entrega vigencia, no prima. ¿Tarifa SOAT parametrizada, otra consulta, o se informa vencido sin sumar hasta tener fuente?

9. **Comparendos por placa vs por actor.** En traspaso el SIMIT actual se consulta por comprador y vendedor. La épica habla de comparendos del vehículo/placa. Hay que fijar de quién es la deuda que se suma.

10. **Resolución del organismo.** El tarifario se indexa por organismo FLIT. El RUNT entrega un nombre. Si el nombre no matchea un OT habilitado, hoy no hay `transit_office_id`. Sin id no hay cruce de tarifa.

### 6.3 Reglas incompletas o en tensión con el código

11. **Base de la retención.** Texto: 1 % del avalúo; si la venta es menor, la base es el avalúo. Eso equivale a `max(venta, avalúo)` solo si también se usa la venta cuando es mayor. La demo usa solo avalúo. El Art. 398 ET debe dictaminarse con cuidado: el PO no interpreta norma tributaria en solitario; si el plan toca retención, conviene una lectura fiscal explícita del humano.

12. **Validar venta ≥ avalúo.** La regla lo afirma. El formulario actual no lo exige. ¿La cotización bloquea, Datos comerciales bloquea, o ambos?

13. **Servicio FLIT faltante.** La épica bloquea solo si falta tarifa del organismo. ¿Falta de servicio de la gestora también impide cotizar?

14. **Comparendos: ¿sumar y bloquear, o solo informar en la cotización?** Hoy crear no se bloquea; radicar sí puede. El total que incluye comparendos puede confundirse con «hay que pagar esto a FLIT».

15. **SOAT vencido dentro del total.** ¿El cliente le paga a FLIT la renovación del SOAT, o el total es informativo de «lo que hay que poner al día»? La demo lo suma. El alcance dice que SOAT no es producto.

16. **Impuesto.** El gate actual de traspaso pide paz y salvo. La cotización solo avisa. El plan no debe apagar el gate existente sin decisión.

17. **Recotizar vs congelar.** PN congela la cotización al radicar. Esta épica reemplaza el total en el mismo radicado. Hay que decir hasta qué estado se permite recotizar (borrador, radicado, enviado al OT).

18. **Quién carga el servicio FLIT de la gestora.** Super Admin, según permisos. ¿También Admin Company? ¿Un valor por compañía o uno global de plataforma?

19. **Vigencia de tarifas de compañía.** PN versiona por fecha. La épica de compañía no habla de «rige desde». Sin vigencia, un cambio de tarifario altera recotizaciones y la conciliación.

20. **Redondeo y moneda.** Montos en COP enteros, como el resto del proyecto (`bigint` / pesos). La demo usa `Math.round` en el 1 %.

### 6.4 UX, permisos y calidad

21. **Estados de UI.** Vacío, carga, error y lleno en consulta, cotización, tarifario y pantallas Super Admin. La demo cubre vacío y error de vehículo/tarifa; no cubre carga ni fallo de proveedor.

22. **Accesibilidad.** WCAG 2.1 AA en el bloque nuevo y en las tablas de tarifario. Las tablas nuevas o tocadas llevan filtros por columna según la regla vigente del repo.

23. **Permisos reales.** «No se crea un permiso nuevo» obliga a reutilizar policies existentes de Super Admin y de consulta de trámite. Hay que nombrarlas en el diseño.

24. **Indicador de éxito.** «Cuántos trámites quedan con total armado sin digitación» hoy no tiene evento ni reporte. El plan debe decir si el indicador se instrumenta ahora o queda como criterio de aceptación manual.

25. **Datos de prueba.** Las placas de la demo son ficticias. En ambientes reales la consulta RUNT no devolverá esos vehículos. El plan necesita fixtures o mocks de Kyverum/SIMIT/avalúo.

---

## 7. Mapa de reutilización vs construcción

| Pieza | Reutilizar | Construir o extender |
|---|---|---|
| Consulta vehículo RUNT | Preflight, Kyverum/Verifik, hydrated `vehicle_class`, `transit_office_name`, SOAT | Exponer avalúo y valor SOAT si se confirman esas fuentes; consulta previa si el flujo lo pide |
| Comparendos | Mappers SIMIT / Kyverum Fines, `totalPagar` | Definir actor/placa y cómo entra el valor al total |
| Avalúo | `GetSuggestedCommercialValueHandler` y tarjeta de avalúo | Decidir si esa es la base del 1 % |
| Organismo | `ITransitOfficeResolver` | Garantizar id de OT para el cruce de tarifa |
| Tarifas | Ideas de PN: no inventar precio, Super Admin, copy de «falta tarifa» | Modelo compañía con clase de vehículo; no mezclar con `persona_natural_tariffs` sin ADR |
| Servicio FLIT | Concepto PN `SERVICIO_FLIT` | Ámbito por **compañía gestora**, no por organismo |
| Persistencia comercial | `procedure_instance_commercial.valor_venta` se deja intacto | Snapshot de cotización (líneas + total + versiones de tarifa + fecha) |
| Wizard / detalle | `TramiteWizard`, `TramiteDetalleModal` | Bloque de cotización y estados |
| Gates SOAT / SIMIT / impuesto | Gates actuales | Alinear mensajes de la cotización sin romper bloqueos vigentes |
| Clases | `vehicle_class` RUNT y, como referencia, clasificación FUR | Catálogo canónico de tarifario y mapeos |
| Impuesto | Aviso + paz y salvo / producto Impuestos | Flag por organismo «cobra impuesto/semaforización» |

---

## 8. Preguntas abiertas para el PO (bloquean el plan)

Responder estas preguntas antes de Features, diseño o HUs:

1. ¿La cotización vive en el wizard, en el detalle, o en ambos? ¿En qué paso?
R/ vive en el wizard en el último paso (5) el cual es el paso del resumen. También vive en el detalle del trámite
2. ¿Se puede cotizar antes de crear la instancia, solo con placa o VIN?
R/ No se puede cotizar antes del trámite, pero debe existir un una seccion para simular que debe ir el la seccion plataforma del menú. Esto no crea un registro para el trámite pero si permite simular cuanto debería pagar un vehículo segun la placa
3. ¿Qué tipos de trámite de compañía entran en el primer incremento (solo traspaso, también matrícula, todos)?
R/ Matrícula y traspaso. Si otros trámites está habilitado tambien entra
4. ¿Cuál es la fuente oficial del avalúo para el 1 %?
R/ es un parámetro que configura el super admin por cada OT y es opcional. Este parámetro se configura en la misma pestaña donde se van a cargar o configurar las tablas paramétricas con los valores por cada trámite
5. ¿Cuál es la fuente oficial del valor de renovación del SOAT?
R/ Es otra tabla paramétrica que tambien se calcula con la clase y cilindraje del vehpiculo
6. ¿La deuda de comparendos es del vehículo, del comprador, del vendedor, o de todos?
R/ todos
7. ¿El total incluye SOAT y comparendos como dinero a pagar a FLIT, o como informativo de requisitos?
R/ el total incluye todos los rubros debidamente identificados o separados como lo muestra el prototipo HTML. El servicio de FLIT es un concepto más
8. Si falta el servicio FLIT de la gestora, ¿hay cotización?
R/ Explicame mas esto, Si algo falla lo que se deberia mostrar es el rubro que no se pudo calcular como no disponible. 
9. ¿Hasta qué estado del trámite se permite recotizar y reemplazar el total?
R/ en cualquier estado se permite recotizar a excepcion de los siguiente estados: revocado y anulado no permiten recotizar
10. ¿Las tarifas de organismo y el servicio FLIT tienen vigencia por fecha, como Persona Natural?
R/ Si, las tarifas son por año; es decir, 2025 tiene unas tarifas y para el 2026 van a haber unas tarifas nuevas
11. ¿La conciliación contra la factura del organismo entra en esta épica?
R/ si y esta accion la ejecuta el super admin
12. ¿Se reutiliza alguna pieza de tarifas PN o el modelo de compañía es independiente?
R/ No se reutiliza, el modelo de compañía es independiente
13. ¿La regla «venta ≥ avalúo» se implementa en esta épica?
R/ si aplica y si la venta es menor al avalúo, la base es el avalúo. Agregar un indicador visual 
14. ¿El flag «este organismo cobra impuesto/semaforización» lo carga Super Admin en el tarifario?
R/ si
15. ¿Sprint objetivo? Hoy el ítem está en el sprint activo y no existe Sprint 23.
R/ crea en la raíz

### 8.1 Cierre posterior (29 dic 2026)

Estas precisiones cierran los huecos que quedaron al releer §8. Mandan sobre una lectura ambigua de la respuesta original.

| Tema | Decisión |
|---|---|
| Rubro que no se puede calcular | Se muestra como **no disponible**. El total se arma solo con los rubros que sí se pudieron calcular. |
| Base del 1 % | El avalúo es el **Avalúo sugerido (Fasecolda)** que el wizard ya calcula al registrar el vehículo. El **Valor de venta ($)** lo digita el usuario. Si la venta es menor al avalúo, la base es el avalúo, con indicador visual. |
| Parámetro opcional de avalúo por OT | La respuesta original de §8.4 queda subordinada a esta precisión: la fuente operativa del 1 % es el avalúo sugerido del wizard, no una tabla nueva de avalúos. |
| Sprint de los Features | Se crean en la **iteración raíz** del proyecto (`FLIT - EVOLUTION`), sin sprint. Sprint 22 sigue activo y Sprint 23 no existe. |
| Simulador de Plataforma | Solo **Super Admin**. Consulta por placa, no crea trámite. |
| Recotizar en aprobado | Decisión inicial. **Derogada** el 29 dic 2026: recotizar **solo en `borrador`**. |
| Base del 1 % si venta > avalúo | La **mayor** entre valor de venta y avalúo sugerido. |
| Año de tarifa al cotizar / recotizar | El **año calendario** de la fecha en que se cotiza o recotiza. |
| Conciliar | Super Admin **carga o registra el valor de la factura** del organismo y el sistema lo compara contra el rubro organismo cotizado. |
| Tipos que entran además de matrícula y traspaso | Cualquier tipo **activo** del catálogo global de trámites de compañía. |
| Recotizar (cierre panel, 29 dic) | **Solo en `borrador`**, para cumplir `ADR-0022-estados-negocio-ciclo-vida-tramite.md`. Sustituye la decisión previa de recotizar en cualquier estado salvo revocado y anulado. |
| Simulador | Placa **más** insumos de cotización: tipo, gestora, venta y vendedor cuando aplique. |
| Matrícula sin placa | Se cotiza con **VIN**. |
| Vendedor persona natural | Se toma de los **actores del trámite**. |
| Redondeo del 1 % | Al **peso entero** más cercano. |
| Comparendos repetidos | Se suman **una sola vez**, por número de comparendo. |
| Comparendos en la cotización | Solo **advierten**; se dejan los bloqueos que ya existen al radicar. |
| Tabla SOAT | También **por año**. |
| Mapeo de clases | Tabla **por organismo**. |
| Matriz trámite × clase | En el **Resumen y en el detalle**. |
| Al recotizar | Se **reconsultan** avalúo y consultas, y se relee la venta actual. |
| Re-conciliar | Se guarda **historial**; la última conciliación es la vigente. |
| Documentos en el simulador | Pide documento de **comprador y vendedor** cuando aplique. |
| Cadena de mapeo | Primero RUNT → canónico de plataforma; luego, si el OT nombra distinto, OT → canónico. |
| Cruce de cilindraje SOAT | Por **tramos fijos** de plataforma. |
| OT de matrícula | El **gestor elige** el OT, como hoy. |
| Simulador sin trámite | **Sí** se consulta sin crear trámite; el OT sale del **RUNT de la placa**. |
| Estado para conciliar | Solo en estado **`aprobado`**. Se guarda aparte de Datos comerciales. Confirmado el 29 dic 2026. |
| Venta < avalúo | **Solo indicador**; no impide guardar Datos comerciales. La base del 1 % es el avalúo. |
| Año tarifario nuevo | Nace **vacío**. |
| Comparendo sin número | Se **suma igual**; no se puede deduplicar. |
| Actor persona natural | Lo determina el **tipo de documento**. |
| Zona del año calendario | **America/Bogota**. |

---

## 9. Camino recomendado para generar el plan

Orden sugerido, alineado con los workflows de Cursor (`.cursor/commands/`):

1. **Cerrar las preguntas de §8** con el PO humano. Cerrado el 29 dic 2026 (§8 y §8.1).
2. **`/refine-requirement`** sobre la épica #15203: brief de hechos, crítica de arquitectura y tech lead, Feature(s) con criterios defendibles. Gate humano de aprobación.
3. **Diseño técnico** (`architecture-agent`): ADR en Propuesto para modelo de tarifas de compañía, snapshot de cotización, fuentes de avalúo/SOAT y convivencia con PN. Schema (`database-agent`) si hay tablas nuevas.
4. **Dictamen normativo** solo si el plan toca FUR, mandato o retención con impacto documental. La cotización en sí no es diligenciamiento FUR; el valor de venta sí alimenta el FUR y no debe mezclarse.
5. **`/decompose-feature`** por cada Feature aprobado: HUs `[BACKEND]` / `[FRONTEND]`, Gherkin, Fibonacci, máximo 8 por Feature. Schema antes que consumo.
6. **No implementar** hasta tener HU con DoR, confirmación explícita de activación y sprint siguiente.

Gates que el plan debe respetar:

- No activar HU sin «sí» humano.
- No asignar al sprint activo.
- Tag `DOR` antes de Active.
- AssignedTo humano.
- PRs a `develop`, ≤ 800 líneas salvo excepción de suite.
- Cerrar Feature: exclusivo del PO humano.

---

## 10. Esqueleto mínimo del plan (cuando las preguntas estén cerradas)

El plan de implementación, cuando se redacte, debería cubrir al menos:

1. Objetivo del incremento y Features hijas con IDs ADO.
2. Decisiones de §6 y §8, con dueño y fecha.
3. Diseño: modelo de datos, APIs, permisos, secuencia de cotizar/recotizar, fuentes externas.
4. Encaje UX: pantallas, estados vacío/carga/error/lleno, copy unificado, accesibilidad.
5. Orden de HUs y dependencias (catálogo → tarifas → motor → UI → conciliación).
6. Estrategia de pruebas: unitarias del motor (casos de §4.4 y bordes de §3.9), integración de consultas mock, E2E de las tres placas cuando existan fixtures.
7. Instrumentación del indicador de éxito, o declaración explícita de que se medirá a mano.
8. Riesgos: proveedor RUNT caído, OT no resuelto por nombre, tarifa incompleta, recotización tardía, mezcla accidental con tarifas PN, PII en consultas.
9. Fuera de alcance reiterado: Persona Natural, liquidación de impuesto, SOAT como producto.
10. Roles: UX/UI, frontend, backend, database, tests unitarios, QA, code review. Esta lectura no sustituye esas validaciones.

---

## 11. Roles en esta entrega

| Rol | Qué se hizo ahora | Qué falta para el plan |
|---|---|---|
| Orquestación | Lectura ADO, contraste con código, documento de análisis | Elegir workflow (`/refine-requirement`) cuando el usuario lo pida |
| UX/UI | Lectura de la demo y del encaje posible en wizard/detalle | Spec visual alineada al design system; la demo no usa el kit FLIT |
| Dev | Inventario de APIs, tablas, gates y huecos | Diseño e implementación, después de Features y HUs |
| Test | Oráculos de cálculo de la demo y casos borde de la épica | HUs con Gherkin y unitarios |
| QA | No se generaron TCs ni se ejecutó E2E | TCs cuando existan HUs |
| Norma / FUR | No aplica dictamen FUR en esta lectura | Revisar si la retención o el valor de venta tocan documentos |
| Validación formal | No hay PR | Code review cuando haya diff |

Avance autorizado solo como análisis: no hay Features, no hay HUs Active, no hay QA certificado y no hay code review.

---

## 12. Fuentes

- Work item ADO #15203, revisiones 1–7, adjunto `flit2-cotizar-tramite-demo.html`, 0 comentarios.
- Iteración actual del equipo FLIT - EVOLUTION Team: Sprint 22.
- Código: `CotizadorPersonaNatural`, `admin.persona_natural_tariffs`, `ProcedureInstanceCommercial`, `CommercialForm`, `KyverumRuntVehicleResultMapper`, `FinesCheckFactory`, `TraspasoGates`, `SoatGate`, `ITransitOfficeResolver`, `vehicle_classification_fur`.
- Documentos: `docs/design/PERSONA-NATURAL-arquitectura-y-contratos.md`; patrón de ficha `docs/ado-drafts/epic-14775/epica.md`.
