# Flotas: monitores integrales, exportes y alertas omnicanal

Fecha: 2026-12-17 · Origen: `evaluacion_flotas_integral_omnicanal.md` (propuesta de producto) contrastada con el código de `develop` (PRs #1263, #1266, #1267).
Estado: **PLAN, sin implementar**. Las decisiones marcadas «D» necesitan respuesta antes de empezar la fase que las usa.

## 1. Qué ya existe y qué falta (verificado en el código)

| Pilar | Hoy en `develop` | Falta para la propuesta |
|---|---|---|
| SOAT / RTM | Verificación manual (50 placas) y nocturna contra `core-consultas`; tabla en `/flota`, alertas por correo. | Columnas «Días», «Última verificación» (hay `documentosAt`), distribución por mes/semana, TTL. |
| Comparendos | gRPC `ComparendosPlacasService.ListarComparendosPorPlacas` (500 placas): número, fecha, infracción, estado jurídico (p. ej. «Cobro coactivo»), valor, `pendiente`. **Solo lee lo que la empresa ya tiene en Comparendos.** | Sin secretaría/organismo en el contrato (hace falta para el «Top 12 secretarías»); sin fecha de última consulta; sin forma de **disparar** consulta si el cliente no tiene Comparendos. |
| Impuestos | gRPC `ImpuestosPlacasService.ListarSituacionPorPlacas`: situación (CON_DEUDA, COACTIVO, AL_DIA, SIN_COBERTURA…), `con_deuda`, `total_a_pagar`. **Solo placas que la empresa ya tiene en Impuestos.** | Sin vigencias pendientes, departamento/ente ni fecha de última ejecución; no dispara consulta. |
| `/flota` | Solo SOAT y RTM; los otros dos pilares solo aparecen como texto de riesgo en `/activos`. | Tabla integral y KPIs de los 4 pilares. |
| Exportes | Ninguno; la carga acepta `.csv`/`.txt`. | `.xlsx` de entrada y salida; constancias PDF. |
| Alertas | Un correo diario de SOAT/RTM (≤5 destinatarios). `core-notificaciones` solo tiene canales **correo** (`CANAL_FLIT_SMTP`, `CANAL_EMPRESA_API`). | Suscripciones por frente, bandeja web, WhatsApp/SMS, webhooks. |

Precedente para la regla «Solo Flotas»: `core-diagnostico` ya consulta SIMIT por vehículo e impuesto vehicular **directamente a `core-consultas`** (`ConsultarMultas`, `ConsultarImpuestoVehicular`) sin tener los productos Comparendos/Impuestos. Flotas puede seguir el mismo camino.

## 2. Decisiones que necesito de negocio / líder (D)

- **D1 — Costo de consultar.** ¿Las consultas de monitoreo (SIMIT, impuesto por placa/departamento) de un cliente «Solo Flotas» consumen cupo de `core-consultas` (`cupos.proto`) y se le cobran? ¿Qué TTL por frente (propuesta: SOAT/RTM 24 h, comparendos 24 h, impuestos 7 días)?
- **D2 — Contratos de otros servicios.** Ampliar `comparendos.proto` (organismo/secretaría, fecha de última consulta) e `impuestos.proto` (vigencias pendientes, departamento/ente, fecha de ejecución) es **cambio de contrato de plataforma**: rama y PR propios, revisión del líder, `buf breaking` limpio (campos nuevos solo aditivos).
- **D3 — Impuestos sin producto.** El impuesto vehicular exige departamento y datos del propietario (RUNT) y, según el departamento, credenciales de portal. ¿Se acepta que un cliente «Solo Flotas» tenga **cobertura parcial** (se marca «Sin cobertura»), como hace Impuestos?
- **D4 — WhatsApp/SMS.** No existe canal en `core-notificaciones`. ¿Proveedor, plantillas aprobadas, consentimiento (Ley 1581)? Sin esa respuesta, la fase 5 se limita a correo, bandeja web y webhooks.
- **D5 — Webhooks.** ¿Webhooks firmados por empresa o solo eventos en el exchange `flit.flotas` de RabbitMQ?
- **D6 — Límite de la operación.** Confirmar que en Flotas solo se **mide**; radicar derechos de petición o liquidar/pagar sigue en Comparendos/Impuestos (enlace profundo a la ficha de la placa).

## 3. Fases

### Fase 1 — Tabla integral en `/flota` y ficha 360° (sin tocar otros servicios)
- `GET /api/v1/flotas/flota/vehiculos` pasa a devolver, por placa, comparendos (`#` y `$` pendientes, coactivo) e impuesto (situación, total), usando las dos fuentes gRPC ya existentes en lotes de 500 y una caché corta en memoria (por empresa y lote).
- `/flota` gana las columnas Comparendos (# y $), Impuestos y Riesgo, y KPIs de exposición financiera. Fila clicable → ficha `/activos/vehiculo/[placa]`.
- Degradación explícita: si la fuente no tiene la placa → «Sin dato» (no «0»). Pruebas de fuga entre tenants por endpoint.
- Es el único bloque que da valor visible rápido y no depende de D1–D4.

### Fase 2 — Los 5 monitores (frontend + endpoints de agregación)
- Rutas `/flota` (360°), `/flota/soat`, `/flota/rtm`, `/flota/comparendos`, `/flota/impuestos`, con la misma base y pestañas; permisos actuales (`flotas.flota.ver`), sin roles nuevos.
- Agregados en el servidor: distribución de vencimientos por semana/mes; vencimiento ≤7 y ≤30 días.
- «Top 12 secretarías» y «Top departamentos» **quedan detrás de D2** (hoy el contrato no trae organismo ni ente); mientras tanto se muestran los demás KPIs.

### Fase 3 — Reportería (portar de Kyverum)
- Lectura `.xlsx` en alta de placas y carga de vencimientos (en el navegador, librería de hojas de cálculo; el servidor sigue recibiendo JSON).
- Exportar `.xlsx` de la vista activa respetando búsqueda y filtros (sábana 360° o monitor).
- Constancia de flota y constancia por placa en PDF, generadas en el servidor con corte de fecha y hora de Colombia, y marca de qué fuente/fecha respalda cada dato.
- Verificar licencias de las librerías antes de añadirlas.

### Fase 4 — Motor de adquisición cache-first (regla «Solo Flotas»), depende de D1–D3
- Tabla `flotas.estado_pilar` (placa, pilar, resultado, `consultado_at`, origen: `plataforma|propio`).
- Orden: (1) si la empresa tiene el producto base y el dato es más fresco que el TTL → reutilizar vía gRPC; (2) si no, consultar a `core-consultas` y guardar. Un solo lugar decide, con TTL por frente en configuración (ADR-0059: config en BD).
- Se integra en la verificación manual y en `TrabajadorVerificacionNocturna` (lotes, pausas, reintentos, tope de consumo por empresa).
- Requiere D2 para conocer la frescura del dato de Comparendos/Impuestos.

### Fase 5 — Alertas omnicanal por frente, parcialmente dependiente de D4/D5
- `/alertas` con suscripciones por frente (SOAT, RTM, Comparendos, Impuestos, Resumen 360°) y frecuencia diaria/semanal; destinatarios por frente.
- Bandeja in-app por monitor (pendiente/atendida) con tabla propia.
- Correos con enlace profundo al monitor y filtro.
- WhatsApp/SMS: solo tras D4. Webhooks/eventos en `flit.flotas`: tras D5 (hoy hay exchange, sin consumidores).

## 4. Riesgos

- **Carga y costo**: consultar 4 pilares por placa a escala de miles multiplica el consumo del RUNT/SIMIT; hace falta tope, TTL y priorización antes de encender el nocturno para todos.
- **Datos personales**: la propuesta de «alerta de propietario» implica manejar propietario del RUNT; mantener la regla actual (sin nombres ni documentos en Flotas, solo códigos internos) o decidirlo expresamente.
- **Contratos compartidos**: D2 afecta a Comparendos e Impuestos; desplegar en orden (servidor primero, Flotas después) y con la bandera apagada.
- **Rendimiento de `/flota`**: dos llamadas gRPC por página (50 placas) deben tener timeout corto y no bloquear la tabla.

## 5. Orden propuesto y verificación

Fase 1 → 3 → 2 → (D1–D3) → 4 → (D4/D5) → 5. Cada fase es un PR hacia `develop`, detrás de bandera, con: `dotnet test` de `core-flotas`, `buf lint/breaking` si hay contrato, `pnpm --filter frontend-flotas test lint build` y prueba en DEV con el usuario de pruebas.
