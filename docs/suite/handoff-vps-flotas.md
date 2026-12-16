# Flotas — pasos de despliegue (ADR-0102)

Producto `flotas`: vehículos, vencimientos, activos y hoja de vida de la flota de una empresa. Plan por fases en
`docs/flotas/plan-implementacion-flotas.md`. En la fase F0 solo existe el esqueleto: sin pantallas de negocio, tras bandera
(`Suite:Hosts:ComingSoon` incluye `flotas`).

## Piezas

| Pieza | Valor |
|---|---|
| Servicio | `core-flotas` (esquema Postgres `flotas`, usuario `flit_flotas`, audiencia `flotas`, cliente `svc-flotas`) |
| App web | `frontend-flotas` (cliente OIDC público `flotas`, cookie `flit_session_flotas`) |
| Puertos (por confirmar con el líder) | web 4036/5036/6036 · API 4038/5038/6038 · gRPC 8091 |
| Perfil del compose | `flotas` (`COMPOSE_PROFILES=…,flotas`) |
| Ruta del gateway | `/api/v1/flotas/*` → `core-flotas-cluster` |
| Exchange RabbitMQ | `flit.flotas` |
| Hosts | `<amb>.flotas.flitsas.online` · `flotas.flitsas.com` (nginx: `deploy/edge/nginx/flit-suite-hosts.conf.example`) |

## Orden de encendido por ambiente

1. Base: `psql "$ADMIN" -v servicio=flotas -v conexiones=20 -v clave="$CLAVE" -f deploy/postgres/servicio-con-esquema-propio.sql`
   y `psql "$FLOTAS" -f deploy/postgres/verificar-aislamiento.sql`. Con eso se arma `CONNECTION_STRING_FLOTAS`.
2. Broker: `deploy/rabbitmq/usuario-de-servicio.sh flotas <clave>` → `RABBITMQ_URL_FLOTAS` (el exchange `flit.flotas` ya está
   en `deploy/rabbitmq/definitions.json`).
3. Secretos (uno por ambiente, `openssl rand -base64 32`): `SVC_FLOTAS_CLIENT_SECRET` (el mismo valor en core-api/core-identity y
   en core-flotas) y `FLOTAS_SESSION_SECRET` (≥ 32 caracteres, distinto del hub y de los demás productos).
4. Migración de core-api (`20261216120000_Flotas_AdminProducto`): crea el producto `flotas` y el rol `admin_flotas`.
5. Desplegar: el CD (`deploy-gitops`) escribe los digests en `flit-gitops`; la configuración del ambiente vive allá
   (repo aparte, `services/flit2-<amb>/`). Variables nuevas del compose no llegan solas.
6. nginx + certificado del host; activar el producto para la compañía en el panel de plataforma.

## Verificación

- `GET /healthz` de `frontend-flotas`, `GET /health/ready` de `core-flotas` y `grpc.health.v1`.
- Sin suscripción: 403 `PRODUCT_NOT_ENABLED`. Con `admin_flotas`/AdminCompany: entra al inicio.
- Sin la configuración, el contenedor de `core-flotas` no arranca y el log nombra las variables que faltan.
