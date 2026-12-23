# Plan de revisión del reporte gerencial de Impuestos

> Generado: 2026-12-11. Base: dos auditorías de solo lectura sobre `feature/AB-14933-ajustes-flota` (`55e97d246`):
>
> - **Diseño** (ui-agent): `dashboard_impuestos_flota.html` comparado con `frontend-impuestos/components/gerencial/*`, dentro de `ui-kit-spect/FLIT-UI-KIT-SPEC.md`.
> - **Cálculo** (backend-agent): `analisis_impuestos_flota.md` y el JS del HTML comparados con `services/core-impuestos/.../Libro/*` y `.../Proyeccion/*`.
>
> Una diferencia que se explica por una decisión registrada en `decisiones-flota.md` se marca **«justificada (Dx)»** y no se corrige.

---

## 1. Respuesta corta

| Pregunta | Respuesta |
|---|---|
| ¿Se tuvo en cuenta la estructura del HTML? | **Parcialmente.** Están las 5 vistas en el mismo orden y los filtros de departamento y energía, pero **no hay ningún gráfico** (el HTML tiene 9). Faltan la narrativa de cada vista («¿Cómo vamos…?» y «Lectura clave»), la tabla por departamento, la línea mensual y el simulador con controles. En la Auditoría no se muestran las columnas «Liquidado inicial / Pagado real / Diferencia», aunque el backend ya las entrega. Veredicto de diseño: **no aprobado**. |
| ¿Se tuvo presente la lógica de cálculo de las tarjetas y proyecciones? | **Parcialmente.** Están bien la estructura del libro, la regla de null, el mayor `attempt`, D1 y D18. Hay **8 diferencias que cambian el número que ve el gerente**: liquidado neto en vez de pleno, descuento y mora que mezclan pagadas y abiertas, cobertura que cuenta placas sin liquidar, presupuesto que no se ajusta a los filtros, tarifas sin recargo departamental ni tope eléctrico, beneficio eco sin edad ni departamento y escenarios con otro significado. Ninguna prueba verifica valores de estos KPI. |

---

## 2. Diferencias de cálculo (backend)

### 2.1 Prioridad alta: cambian la cifra

| # | Qué | Hoy | Debe ser | Evidencia | Ejemplo |
|---|---|---|---|---|---|
| C1 | **Liquidado inicial** | `totalToPay` del primer snapshot (neto de descuento, con mora y `otherCharges`) | Guardar **dos** valores: el impuesto pleno (`tax`) para la cascada y el KPI, y `totalToPay` como valor a pagar. Ver decisión G-1 | `ConciliadorObligaciones.cs` l.73-90 | tax 3,2 M, descuento 0,32 M → hoy 2,88 M; md/HTML 3,2 M |
| C2 | **Descuento** | Σ `descuento_ultimo` de abiertas **y** pagadas | Separar **capturado** (pagadas con descuento) y **disponible hoy** (abiertas en ventana). Por D3=c no hay «perdido» | `CalculadoraLibro.cs` l.52-59 | 100 k pagado + 200 k abierto + 50 k tardío → hoy 350 k; spec 100 k capturado y 200 k disponible |
| C3 | **Sobrecosto por mora** | Sanción + intereses de abiertas y pagadas | Solo lo **pagado con mora** (fuga realizada). La mora acumulada en abiertas va como dato aparte («mora en curso») | `CalculadoraLibro.cs` l.35-39, 55 | Abierta con 60 k de mora → hoy 60 k; spec 0 realizada y 60 k en curso |
| C4 | **Cobertura de flota** | Activas sin obligación abierta / activas (cuenta como cubierta una placa nunca liquidada o con ejecución fallida) | (Pagadas + exentas verificadas + «sin deuda en la última ejecución exitosa») / activas. Una placa sin liquidar **no** está cubierta. El denominador usa el mismo departamento que el filtro | `GerencialEndpoints.cs` l.145-147, `ServicioGerencial.cs` l.69/88 | 2 pagadas, 1 pendiente, 7 sin liquidar → hoy 90 %; spec 20 % |
| C5 | **Ejecución presupuestal** | Numerador filtrado y presupuesto sin filtrar; en la vista global solo suman las compañías con presupuesto | Prorratear el presupuesto por placas del filtro (como el HTML) o mostrar el KPI solo sin filtros (G-2). En la vista global, sumar solo las compañías **con** presupuesto en numerador y denominador, e informar cuántas no lo tienen | `GerencialEndpoints.cs` l.152; `ServicioGerencial.cs` l.97-102 | Filtro Bogotá: hoy 20,7 %; HTML 93,8 % |
| C6 | **Tarifa de la proyección** | Una tabla nacional; límite superior exclusivo; un hueco entre tramos da impuesto 0 | Tramos **inclusivos**, validación de huecos y solapes al guardar el catálogo, +0,2 % en Bogotá y Cundinamarca, tope del 1 % para eléctricos y 0,5 % para público si entra (md §2.1) | `MotorProyeccion.cs` l.7, 64, 70-71; `ProyeccionEndpoints.cs` l.122-131 | Bogotá particular de 100 M: hoy 2,5 %; spec 2,7 % |
| C7 | **Depreciación y beneficio eco** | Una sola depreciación; el beneficio va por energía, sin edad ni departamento; el «acantilado» mide el cambio de rango de avalúo | Depreciación por edad (8,5 % hasta 3 años, 4,5 % después; parametrizable). Beneficio eco solo en departamentos que lo otorgan y hasta 5 años (usar `FechaMatricula`). El acantilado son los **vehículos eco que cumplen 5 años** (md §6.3) | `MotorProyeccion.cs` l.52-57, 62, 72 | Híbrido de 6 años en Bogotá: hoy 1,50 M; spec 2,70 M |
| C8 | **Escenarios** | Optimista, Base y Conservador = 3 IPC del catálogo | Mantener el IPC como variable y renombrar los escenarios (G-3), o definirlos como el md con el pronto pago que permita D3=c | `MotorProyeccion.cs` l.48-50 | — |

### 2.2 Prioridad media

| # | Qué | Corrección | Evidencia |
|---|---|---|---|
| C9 | Una importación de pagos repetida **suma doble** | Deduplicar por (obligación, referencia, fecha, monto) y avisar en el análisis de importación | `ServicioPagos.cs` l.123-202 |
| C10 | **Reabrir** una vigencia borra un pago MANUAL | Conservar el pago manual; reabrir solo afecta lo inferido | `ConciliadorObligaciones.cs` l.196-207 |
| C11 | **Costo promedio** cuenta los null en el denominador y no se desglosa | Excluir los null; agregar el desglose por energía y por antigüedad | `GerencialEndpoints.cs` l.148 |
| C12 | **Serie mensual** no acumulada; los pagos de otro año quedan fuera | Serie **acumulada** (liquidado inicial frente a pagado real), por mes de pago, que cuadre con el KPI | `GerencialEndpoints.cs` l.160-168 |
| C13 | **Riesgo inminente** mide el total a pagar, sin el número de vehículos | Total a pagar más el número de vehículos y el descuento por recibo, si llega | `GerencialEndpoints.cs` l.144, 157 |
| C14 | **Deuda sin cuantificar** (NO_LIQUIDABLE) ausente de las vistas | KPI o nota en Resumen: «N vigencias con deuda sin cuantificar» | `CalculadoraLibro.cs` l.24-25 |
| C15 | **Desviación** solo sobre las pagadas | Mostrarla como «desviación de lo pagado» o calcularla como el md (G-4) | `GerencialEndpoints.cs` l.143, 153 |
| C16 | La proyección incluye placas SIN_OBLIGACION, OFICIAL y con servicio null | Excluir las exentas verificadas; decidir OFICIAL y null (G-5) | `ProyeccionEndpoints.cs` l.112-113 |
| C17 | Rangos de antigüedad 0-5/6-10/11-20/21+ | Rangos del HTML: 0-2, 3, 4, 5+, que muestran el corte eco (G-6) | `AtributosVehiculo.cs` l.61-73 |

### 2.3 Prioridad baja

- C18: las «vigencias sin dato» por departamento son incoherentes con el KPI.
- C19: un grupo de composición con totales null da 0 en lugar de null.
- C20: el total de composición incluye INDETERMINADA y no cuadra con la cascada.
- C21: el año de prescripción se calcula en UTC en el borde del 31 de diciembre.
- C22: la ventana de la vista global queda fija en 15.
- C23: la proyección usa redondeo bancario; debe redondear a miles por vehículo.
- C24: falta la agrupación por clase.

---

## 3. Diferencias de diseño (frontend)

### 3.1 Alta

| # | Qué | Corrección | Evidencia |
|---|---|---|---|
| D-1 | **No hay gráficos** | Gráficos del HTML, accesibles (tabla «Ver datos»):<br>• puente financiero, línea acumulada, donut de estado<br>• barras por departamento<br>• barras con línea por energía, antigüedad y servicio<br>• escenarios y por tecnología<br>Primero hay que **subir un componente Chart a `packages/ui`** (hoy hay una copia local en `components/estadisticas/`) | `Vistas.tsx` |
| D-2 | **Auditoría sin «Liquidado inicial / Pagado real / Diferencia»** | Pintar `totalInicial`, `valorPagado` y la diferencia coloreada (ahorro, mora). El adaptador descarta hoy esos campos | `lib/flota/api.ts` l.486-505 |
| D-3 | **Auditoría vacía hasta buscar y sin paginación** | Listado completo al entrar, buscador instantáneo por placa, departamento o servicio, paginación del kit y «Mostrando X de N» | `Vistas.tsx` l.333, 345 |
| D-4 | **Línea mensual no pintada** | Adaptar `serieMensual` (ya llega) y graficarla acumulada | `lib/flota/api.ts` l.416-439 |
| D-5 | **Filtros de servicio y antigüedad** no se envían; Proyección ignora los filtros | Enviarlos (el contrato los admite), agregar «Estado de pago» y «Limpiar filtros», y que Proyección respete los filtros (o los oculte) | `lib/flota/api.ts` l.402-403, 522-523 |
| D-6 | **KPI sin semáforo ni barra** | «Pagado vs presupuesto» con badge En meta / Sobregiro, barra de progreso y holgura o exceso; «Cobertura» como «N de M» con barra; cifras con color semántico (kit §4.7) | `Vistas.tsx` l.191-199 |
| D-7 | **Falta la tabla «Resumen por departamento»** | Depto · Vehículos · Liquidado · Pagado · Descuento, ordenada por monto (necesita C-API-3) | — |
| D-8 | **Falta la narrativa** | Texto de introducción por vista con cifras dinámicas, recuadros «Lectura clave» y fecha de corte en la cabecera (patrón nuevo del kit, G-7) | — |
| D-9 | **Exportación de Auditoría incoherente** | Siempre visible y con los mismos filtros que la pantalla, incluida la placa buscada | `lib/flota/api.ts` l.513-514 |
| D-10 | **Proyección sin simulador** | Controles de IPC, vehículos nuevos y % de eléctricos (la «disciplina de pronto pago» no aplica por D3=c), «Restaurar escenario base», variación frente al cierre 2026 y gráficos (G-8) | `Vistas.tsx` l.433-462 |

### 3.2 Media y baja

- D-11, agenda de tesorería: badge con días restantes, color de urgencia, orden por urgencia y texto con la ventana real de la compañía (D5). La columna «Fecha límite» sin fecha se quita de la tabla por departamento.
- D-12, Composición:
  - promedio por vehículo por grupo, con barras y línea;
  - tabla «Costo promedio por segmento» de servicio por energía.
- D-13, estados vacíos: faltan en Resumen, en la tabla de descuentos y en Proyección.
- D-14, formato:
  - porcentajes con 1 decimal;
  - montos en millones en tarjetas y gráficos;
  - placa con el componente `Placa` y estado con `StatusBadge`.
- D-15, contador de vehículos y departamentos en la cabecera (`totalPlacas` ya llega).
- D-16, nombres de las vistas como en el HTML, salvo las justificadas: «Ahorro y Descuentos» pasa a «Descuento informado y vencimientos» (D6).

---

## 4. Datos que faltan en el contrato (`impuestos.v1.yaml` 1.4.0 → 1.5.0)

| # | Dato | Para qué |
|---|---|---|
| C-API-1 | `fechaCorte` (última observación incluida) en todas las respuestas gerenciales | Cabecera «Corte al …» |
| C-API-2 | Conteo de vehículos por estado o situación en `/kpis` | Donut y filtro de estado |
| C-API-3 | Pagado y descuento capturado por departamento | Tabla de la vista 1 y barras de descuentos |
| C-API-4 | En `ObligacionAuditoria`: avalúo, servicio, energía, edad y diferencia | Columnas de la Auditoría |
| C-API-5 | Composición con promedio por vehículo gravado y matriz servicio por energía (avalúo e impuesto promedio) | Vista 3 |
| C-API-6 | `descuentoInformado` y `dias` por recibo; número de vehículos en riesgo | Agenda de tesorería, C13 |
| C-API-7 | Parámetros de escenario en `/proyeccion` (IPC, vehículos nuevos, % eléctricos) o el desglose por placa para calcular en el cliente; cierre estimado del año en curso; proyección por energía | Simulador (D-10) |
| C-API-8 | `capturado`, `disponible` y `moraRealizada` / `moraEnCurso` separados | C2 y C3 |
| C-API-9 | `impuestoPleno` (`tax`) junto a `totalInicial` | C1 |

---

## 5. Lo que no se puede reproducir (y por qué)

- **% de descuento por departamento, potencial, tasa de captura, ahorro rescatable y ahorro perdido.** Por **D3=c**, sin calendario no hay porcentaje ni fecha de fin del descuento. Se muestra el **descuento informado por el portal** (D6=b).
- **Maquinaria amarilla.** No hay fuente de datos.
- **Servicio público con tarifa del 0,5 %.** La regla de producto lo deja como NO_APLICA.
- **«Disciplina de pronto pago» del simulador.** Depende del calendario (D3=c).

---

## 6. Decisiones abiertas (se preguntan una por una)

| # | Pregunta | Recomendación |
|---|---|---|
| G-1 | «Liquidado inicial» ¿pleno (`tax`) o total a pagar (`totalToPay`)? | **Guardar los dos.** La cascada y los KPI usan el **pleno** (md/HTML) y la auditoría muestra los dos |
| G-2 | ¿Cómo se comporta la ejecución presupuestal con filtros? | **Prorratear el presupuesto por placas del filtro**, como el HTML, con la nota «presupuesto prorrateado» |
| G-3 | ¿Qué significan los escenarios Optimista, Base y Conservador? | **IPC bajo, medio y alto**, con nombres explícitos («IPC 3 %», etc.), porque sin calendario no hay pronto pago (D3=c) |
| G-4 | ¿La desviación es la del md (toda la flota) o solo sobre lo pagado? | **La del md**, con el pendiente separado |
| G-5 | ¿Entran en la proyección OFICIAL y servicio null? | **OFICIAL no (exento); null sí, marcado como «sin dato»** |
| G-6 | ¿Rangos de antigüedad del HTML (0-2/3/4/5+) o los actuales? | **Los del HTML**, porque muestran el corte eco de 5 años |
| G-7 | ¿Narrativa y «Lectura clave» como patrón nuevo del kit? | **Sí**, como componente compartido (ui-agent, modo D) |
| G-8 | ¿El simulador calcula en el servidor (parámetros) o en el cliente (desglose por placa)? | **En el servidor con parámetros**, para que la proyección no exponga datos por placa y siga una sola fórmula |

---

## 7. Plan de trabajo

Misma HU #14959/#14960 o una HU nueva bajo el Feature #14933 (lo decide el usuario). Carriles: be1 (core-impuestos) y fe1 (frontend-impuestos); ui-agent primero para el componente Chart y el patrón de narrativa.

| Fase | Contenido | Agente | SP est. |
|---|---|---|---|
| R0 | Decisiones G-1 a G-8 | Usuario | — |
| R1 | **Componente Chart** en `packages/ui` (barras, barras apiladas, línea, barras con línea de doble eje, donut, con «Ver datos» accesible), **Story/Insight** y variante de `TarjetaMetrica` con barra y badge. Spec visual de las 5 vistas | ui-agent → frontend-agent | 8 |
| R2 | Cálculo alto: C1 a C5 y C-API-1, 2, 3, 8 y 9, con migración si hace falta (`impuesto_pleno` y el reparto capturado/disponible) | backend-agent (+ database-agent) | 8 |
| R3 | Proyección: C6 a C8, C16, C23, C-API-7 y validación de huecos y solapes del catálogo de tarifas | backend-agent | 8 |
| R4 | Cálculo medio y bajo: C9 a C15, C17 a C22, C24 y C-API-4, 5 y 6 | backend-agent | 5 |
| R5 | Frontend Resumen y Descuentos: D-1 (puente, línea, donut, barras), D-4, D-6, D-7, D-8, D-11 y D-13 a D-16 | frontend-agent | 8 |
| R6 | Frontend Composición y Auditoría: D-1 (barras y línea), D-2, D-3, D-9 y D-12 | frontend-agent | 5 |
| R7 | Frontend Proyección y filtros: D-5 y D-10 | frontend-agent | 5 |
| R8 | **Pruebas numéricas.** Un caso por KPI con el ejemplo de esta tabla (insumo → cifra esperada), proyección con los ejemplos de C6 y C7, y E2E de las 5 vistas | qa-agent / backend / frontend | 5 |
| R9 | Auditoría de fidelidad final (ui-agent, con veredicto) y demo con el usuario contra el HTML | ui-agent, usuario | — |

**Total estimado: unos 52 SP.** Orden: R0 → R1 en paralelo con R2 y R3 → R4 → R5, R6 y R7 (2 carriles FE) → R8 → R9.

### Criterios de aceptación transversales

1. Cada tarjeta y cada gráfico tiene su prueba numérica con el insumo y la cifra esperada de este documento.
2. Cada cifra muestra cómo se calculó (tooltip o nota) y de dónde salió el dato (portal, inferido o manual; D1).
3. Las cifras con `null` se muestran como «Sin dato», nunca como $0.
4. La auditoría de fidelidad del ui-agent queda en **aprobado**, sin diferencias altas sin justificar.
