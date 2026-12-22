# ADR-0104: Flit Brain es la fuente principal de las consultas externas de FLIT

**Fecha**: 2026-12-21
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana)
**Tags**: arquitectura, consultas, proveedores, brain
**Relacionados**: ADR-0029 (avalúos), HU #10478 (cadena Kyverum-first), HU #13348 (core-consultas)

## Contexto
FLIT consulta directamente a Verifik, Kyverum, Intempo, RUES y SmartCloud desde `Flit.Modules.Consultas` (core-consultas y core-api). FLITO y Flotas repiten esas integraciones por su cuenta. Cada producto guarda credenciales propias, reimplementa reintentos y respaldo entre fuentes, y no hay una bitácora común de costo ni de disponibilidad.

Flit Brain (`flitsas/flit-brain`) ya está desplegado en dev, qa y pdn (`https://brain.flitsas.com`). Expone `GET /api/v1/query/{servicio}` con `X-Api-Key`, contratos homologados y versionados por servicio, selección y respaldo entre proveedores, modo mock por token, caché y bitácora con `traceId`.

## Decisión
1. **Brain es la fuente principal** de las consultas externas de la suite. FLIT deja de integrar proveedores nuevos directamente: si falta una fuente, se agrega a Brain.
2. **Migración por bandera, servicio por servicio y por ambiente.** `BRAIN_PROVIDERS` lista las claves de proveedor de FLIT que pasan a resolverse vía Brain (p. ej. `verifik_simit`). El registro de proveedores (`ConsultationProviderRegistry`) resuelve esa clave con el `IBrainRoutedProvider` que la reemplaza. No cambian las plantillas ni las cadenas de proveedores, y desactivar es quitar la clave.
3. **Invariancia aguas abajo.** El proveedor vía Brain produce los mismos checks, semáforo y mensajes que el directo (las fábricas de checks se comparten) y conserva la clave del proveedor reemplazado en el resultado. La respuesta cruda va marcada `brain_*`, porque su forma es el contrato de Brain.
4. **Errores.** El cliente (`BrainQueryClient`) traduce el código de error de Brain a `FalloProveedor` (credenciales, límite, rechazo, caída, red, timeout) para el Diagnóstico. Brain responde 502 con `UPSTREAM_AUTH_ERROR` cuando la credencial del proveedor de fondo falla: la clase sale del código, no del estado HTTP.
5. **Primer servicio: SIMIT** (`verifik_simit` → `person_simit` / `vehicle_simit`). Brain agregó `fines.portfolioStatus` (estado de cartera, catálogo v3) para conservar la regla de FLIT: «Pendiente» o cartera «Pendiente de pago» cuentan como comparendo pendiente.
6. **Respaldo directo temporal.** Los proveedores directos se quedan mientras dura el piloto. Se retiran (con sus variables `VERIFIK_*`, `KYVERUM_*`, `INTEMPO_*`…) cuando cada servicio lleve un ciclo estable en pdn vía Brain.

## Orden de migración
SIMIT → RNMC, RUES y conductor (Verifik) → RUNT vehículo y conductor (Kyverum, Intempo) → comparendos persona jurídica y fuentes municipales → validación de identidad → impuestos e IRUC. Los servicios que Brain aún no tiene (comparendos ampliados, identidad, impuestos, asíncronos y por lote) se construyen primero en Brain.

## Configuración
| Variable | Uso |
|---|---|
| `BRAIN_BASE_URL` | `https://dev.brain.flitsas.online`, `https://qa.brain.flitsas.online` o `https://brain.flitsas.com` |
| `BRAIN_API_KEY` | Token del proyecto «Plataforma de Trámites» del cliente FLIT en Brain. Mock en dev, Real en qa y pdn. Sealed secret, nunca en el repo |
| `BRAIN_TIMEOUT_SECONDS` | 30 por defecto |
| `BRAIN_PROVIDERS` | Claves desviadas a Brain; vacía = nada cambia |

Sin `BRAIN_BASE_URL` o sin `BRAIN_API_KEY`, la bandera se ignora.

## Alternativas
- **Cambiar las plantillas a un proveedor `brain_*`**: exige migrar datos de plantillas por tenant y deshacerlo es otra migración. Descartado frente a la bandera.
- **Que Brain imite la respuesta de cada proveedor**: perpetúa los formatos propietarios y ata a Brain con FLIT. Descartado: FLIT se adapta al contrato homologado de Brain.

## Tradeoff
Se agrega un salto de red y una dependencia operativa: si Brain cae, caen las consultas desviadas. Lo mitiga el respaldo directo durante el piloto, el aviso no bloqueante (`warn`) que ya usan los proveedores y el monitoreo de Brain. Brain pasa a ser un componente crítico de pdn: necesita respaldos, alertas y alta disponibilidad (plan de Brain).
