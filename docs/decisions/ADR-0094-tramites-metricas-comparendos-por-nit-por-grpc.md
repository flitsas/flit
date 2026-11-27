# ADR-0094: Trámites obtiene las métricas de comparendos por NIT de core-comparendos por gRPC

**Fecha**: 2026-11-27
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (la aceptación es exclusiva de un humano, regla FLIT 15), PO
**Tags**: arquitectura, backend, comparendos, dashboard, grpc, core-api, core-comparendos
**Base de código**: `develop@31c5b58ff`
**Relación**: aplica `ADR-0064-datos-separados-eventos-y-reportes.md` y `ADR-0070-grpc-entre-servicios-rest-hacia-afuera.md` (contrato de plataforma v1.3 §6.1). No contradice ningún ADR Aceptado.
**Contexto de negocio**: Épica #12553, Feature #14760, HUs #14761 (core-comparendos) y #14762 (core-api).

## Contexto

El dashboard de Trámites debe mostrar, solo si la empresa tiene Gestión de Comparendos activo, tarjetas por NIT con el valor y la cantidad de comparendos y de resoluciones (paridad con FLIT 1). Los comparendos viven en el esquema propio de `core-comparendos` (ADR-0064); `core-api` no puede leerlo por SQL.

Hoy:

- `contracts/proto/flit/comparendos/v1/comparendos.proto` declara solo `ObtenerResumenEmpresa` y **ningún servidor lo atiende** (`core-comparendos` no mapea servicios gRPC de dominio, solo salud y reflection).
- `core-comparendos` ya calcula totales por NIT para su propio dashboard (`ServicioReportes.TotalesPorNitAsync`, REST `/api/v1/comparendos/reportes/nits`), pero con la regla de «deuda activa» y no con la de FLIT 1 (suma de todos los comparendos del NIT salvo los «no encontrados»).
- El contrato de plataforma §6.1 fija que las llamadas síncronas entre servicios van por gRPC con token de servicio y scope, la empresa en la metadata `x-flit-tenant-id`, y que no se crean REST nuevos para llamadas entre servicios.
- El modelo de resoluciones aún no existe (HU #14757, otra rama).

## Decisión

`core-api` (Trámites) pide las métricas por NIT a `core-comparendos` con un **RPC nuevo y aditivo** del servicio `flit.comparendos.v1.ComparendosService`:

- `ListarMetricasPorNit(ListarMetricasPorNitRequest) returns (ListarMetricasPorNitResponse)`; una fila por NIT activo de la empresa, con tipo de documento, NIT, razón social (`NombreTitular`), valor y cantidad de comparendos y valor y cantidad de resoluciones. Los valores van como decimal en texto, igual que `deuda_activa`.
- `core-comparendos` registra por primera vez su servidor gRPC (`MapGrpcService` en el puerto interno) exigiendo token de servicio con audiencia `comparendos` y scope nuevo `platform.comparendos.metricas` (se suma a `OidcDefaults.ServiceScopeAudiences` y a los scopes de `svc-tramites`).
- `core-api` expone al front un endpoint propio bajo `/api/v1/analytics/` que valida el flag `comparendosModuleEnabled` (`GetActiveModulesHandler`), llama al RPC con la empresa en `x-flit-tenant-id` y entrega el resultado. Un fallo de Comparendos devuelve un error controlado (503) que no afecta al resto del dashboard.
- Todo apagado por defecto en `core-api`: sin `Comparendos:Remoto:Address` el cliente no está configurado y el endpoint responde el mismo error controlado; ningún flujo existente cambia.
- Resoluciones: el contrato ya trae `valor_resoluciones` y `cantidad_resoluciones`, hoy en 0, detrás de un punto de extensión (`IFuenteResolucionesPorNit`) que la HU #14757 enchufa sin tocar el contrato.

## Alternativas consideradas

### Opción 1: gRPC `core-api` → `core-comparendos` — **elegida**

**Pros:**
- Es el mecanismo que fija el contrato de plataforma §6.1 y ADR-0070; reutiliza el SDK (`AddFlitGrpcClient`, `RequireServiceToken`) y la traza por `x-flit-tenant-id`.
- Cambio aditivo del proto (`buf breaking` no se rompe); el REST interno de Comparendos no se expone a Trámites.
- Un único cálculo, en el servicio dueño de los datos, con la regla de FLIT 1 en un solo lugar.
- `core-api` decide el acceso (flag del producto) y puede degradar con un error controlado.

**Cons:**
- Primer servidor gRPC de dominio en `core-comparendos`: scope, audiencia y secreto de `svc-tramites` nuevos que hay que desplegar en cada ambiente.
- Un salto de red más en la carga del dashboard; se acota con deadline corto y degradación.

**Esfuerzo:** M
**Riesgos:** despliegue desalineado (scope sin configurar → `PermissionDenied`, visible como error controlado, no como caída del dashboard).

### Opción 2: el front llama directo al REST `/api/v1/comparendos/reportes/nits`

**Pros:**
- Cero código en `core-api`.

**Cons:**
- Es otro producto con otra audiencia de token: el front de Trámites tendría que obtener y renovar un token de Comparendos y conocer su URL por ambiente.
- Los permisos son los del usuario en Comparendos (`reportes.ver`), no el flag de la empresa en Trámites; un Gestor con producto activo pero sin ese permiso vería tarjetas vacías o un 403.
- Esa ruta calcula la deuda activa, no la regla de FLIT 1; habría que cambiarla y se rompería el reporte propio de Comparendos.
- Va contra §6.1 (el REST no es para llamadas entre servicios) y acopla el front a un servicio interno.

**Esfuerzo:** S
**Riesgos:** inconsistencia de cifras entre pantallas; seguridad (token cruzado entre productos).

### Opción 3: replicar los datos por eventos a `core-api` y calcular allá

**Pros:**
- El dashboard no depende de la disponibilidad de Comparendos.

**Cons:**
- Duplica comparendos (o sus agregados) en el esquema de Trámites, contra ADR-0064 (datos separados; los reportes se piden, no se replican).
- Exige eventos de cada cambio de valor, pago, prescripción y NIT, con idempotencia y reproceso; mucho más que un total.
- Dos fuentes de verdad para el mismo número.

**Esfuerzo:** L
**Riesgos:** deriva entre las dos copias; costo de operación desproporcionado para dos tarjetas.

## Tradeoff aceptado

Se acepta una **dependencia síncrona del dashboard con Comparendos** (mitigada con deadline corto y error controlado) a cambio de **una sola fuente de verdad y de un solo cálculo** en el dueño de los datos, sin exponer su REST ni duplicar datos.

## Consecuencias

### Lo que se gana

- Cifras idénticas a las de Comparendos, con la regla de FLIT 1 centralizada.
- Contrato listo para resoluciones sin un segundo cambio de proto.
- El resto del dashboard sigue funcionando si Comparendos no responde.

### Lo que se pierde

- El dashboard (esas tarjetas) depende de que `core-comparendos` esté arriba y alcanzable por su puerto gRPC.

### Cambios operacionales

- Variable de `core-api` por ambiente: `Comparendos__Remoto__Address` (p. ej. `http://core-comparendos:8086`, el puerto gRPC interno) y opcional `Comparendos__Remoto__DeadlineSegundos` (por defecto 5). Vacía = apagado.
- El cliente `svc-tramites` suma el scope `platform.comparendos.metricas` (`Suite:Oidc:ServiceClients` de Identidad).
- `contratos-atlas.yml`: la versión del contrato `comparendos` pasa de 1.0.0 a 1.1.0 (cambio aditivo).
- Regla «No encontrado en SIMIT»: en `core-comparendos` se representa como comparendo inactivo por `MotivoInactivacion = DesaparecidoFuente` (etiqueta «No encontrado en fuente»); es lo que se excluye de la suma.

### Riesgos y consideraciones (revisión de integración)

- **Unicidad de resolución por (empresa, número).** Si dos NITs de la misma empresa comparten un número de resolución, la última ingesta reasigna la resolución al NIT que la trajo (se cuenta por `NitConsultado`, número base sin DV). Es un caso raro y aceptado; la tarjeta y el listado cuentan lo mismo porque ambos usan ese criterio.
- **Habeas Data.** Las tarjetas y los listados muestran razón social y NIT solo de identificaciones de tipo NIT monitoreadas por la empresa titular, bajo permisos (bandeja, SuperAdmin o roles de compañía; los organismos de tránsito reciben 403). Un NIT de persona natural (RUT) puede traer el nombre de una persona: la base legal es la relación contractual con la empresa cliente que lo monitorea, y el dato ya existía en Monitoreo. No se agregan logs con PII (los errores registran solo el estado de la llamada).
- **Transporte gRPC.** La llamada interna `core-api` a `core-comparendos` por `http://` es aceptable dentro de la red interna; en PDN debe usarse HTTPS/mTLS.
- **Orden de despliegue.** Primero `core-comparendos` (migraciones y gRPC), después `core-api`. En gitops: variable `Comparendos__Remoto__Address` y scope `platform.comparendos.metricas` del cliente `svc-tramites`. Hasta entonces el cliente queda apagado y el dashboard responde 503 controlado solo en esas tarjetas.
