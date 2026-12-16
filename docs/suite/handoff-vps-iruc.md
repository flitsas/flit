# Handoff de VPS: IRUC

Épica #14780. Mismo modelo que [handoff-vps-impuestos.md](handoff-vps-impuestos.md). Se aplica primero en DEV; QA y PDN después de que DEV esté estable.

**Qué llega.** Dos contenedores en el perfil `iruc`:

- `core-iruc` (.NET 10): API detrás del gateway (`/api/v1/iruc/*`).
- `frontend-iruc` (Next.js): app web en el host del ambiente.

El perfil no arranca hasta que el ambiente lo pida (`COMPOSE_PROFILES=…,iruc`). Fusionar construye las imágenes y no levanta nada mientras el perfil esté apagado.

| Ambiente | Rama | Web (`IRUC_PORT`) | API interna (`CORE_IRUC_PORT`) | gRPC (`CORE_IRUC_GRPC_PORT`) | Host |
|---|---|---|---|---|---|
| DEV | `develop` | 4035 | 4037 | 8090 | `dev.iruc.flitsas.online` |
| QA | `staging` | 5035 | 5037 | 8090 | `qa.iruc.flitsas.online` |
| PDN | `release` | 6035 | 6037 | 8090 | `iruc.flitsas.com` |

La API y el gRPC no se publican. Los puertos los exporta el CD por ambiente ([despliegue-y-puertos.md](../despliegue-y-puertos.md) §2.d).

**GitOps.** `deploy-gitops` de `cd.yml` lista `core-iruc` y `frontend-iruc`. Si la `kustomization.yaml` del ambiente todavía no declara esas imágenes, el CD las omite con un aviso. La configuración vive en `flit-gitops/services/flit2-<dev|qa|pdn>/`, no en el compose. Hay que replicar allí las variables de este documento, en configmaps o sealed-secrets según sean secretas, y declarar los Deployments, Services y las entradas de imagen.

Entradas de imagen (el digest lo escribe el CD cuando la imagen ya está listada):

```yaml
- name: ghcr.io/flitsas/flitdev/core-iruc
- name: ghcr.io/flitsas/flitdev/frontend-iruc
```

## 1. Base de datos

Un usuario y un esquema por ambiente:

```bash
CLAVE=$(openssl rand -base64 32 | tr -d '/+=')
psql "$ADMIN_URL" -v servicio=iruc -v conexiones=20 -v clave="$CLAVE" \
     -f deploy/postgres/servicio-con-esquema-propio.sql
```

`CONNECTION_STRING_IRUC=Host=<host>;Port=5432;Database=<base>;Username=flit_iruc;Password=<CLAVE>;Maximum Pool Size=20`

## 2. Broker

Con el broker del ambiente arriba, una vez por ambiente. El usuario deja los avisos de cupo en Notificaciones:

```bash
CLAVE="$(openssl rand -base64 32)"
deploy/rabbitmq/usuario-de-servicio.sh iruc "$CLAVE" notificaciones
```

`RABBITMQ_URL_IRUC=amqp://iruc:<CLAVE>@rabbitmq:5672/flit`

El exchange `flit.iruc` está en `deploy/rabbitmq/definitions.json`. Un broker que ya arrancó no recarga ese archivo solo: declarar el exchange en el ambiente si falta.

## 3. Variables por ambiente

Los valores de secreto se generan en el ambiente y no se escriben en el repo.

| Variable | DEV | QA | PDN |
|---|---|---|---|
| `IRUC_PORT` | 4035 | 5035 | 6035 |
| `CORE_IRUC_PORT` | 4037 | 5037 | 6037 |
| `CORE_IRUC_GRPC_PORT` | 8090 | 8090 | 8090 |
| `IRUC_API_EXTERNA_URL` | `https://api.dev.flitsas.online` | `https://api.qa.flitsas.online` | `https://api.flitsas.online` |
| `IRUC_IDENTIDAD_URL` | `https://dev.flitsas.online` | `https://qa.flitsas.online` | `https://app.flitsas.com` |
| `IRUC_BASE_URL` | `http://core-iruc:4037` | `http://core-iruc:5037` | `http://core-iruc:6037` |

Comunes a los tres, con valor propio en cada uno:

- `SVC_IRUC_CLIENT_SECRET` (el mismo en core-api, core-identity y core-iruc)
- `SVC_API_EXTERNA_CLIENT_SECRET` (core-api y core-identity)
- `IRUC_SESSION_SECRET` (mínimo 32 caracteres)
- `IRUC_CREDENCIALES_LLAVE_1` (base64 de 32 bytes)
- `CONNECTION_STRING_IRUC`
- `RABBITMQ_URL_IRUC`
- `CORE_IDENTITY_GRPC_PORT=8083` en core-identity
- `IRUC_IDENTIDAD_ADDRESS=http://core-identity:8083`
- `IRUC_CONSULTAS_ADDRESS=http://core-consultas:8084`
- En core-consultas, encendidas (el código ya nace así; hay que repetirlas en gitops para que el pod no las pise): `Consultas__Cupos__Habilitado=true` y `Consultas__ConsultaExterna__Habilitado=true`
- `CONSULTAS_CREDENCIALES_LLAVE_1` en core-consultas (base64 de 32 bytes, distinta de `IRUC_CREDENCIALES_LLAVE_1`). Sin ella el cupo se reserva y la llamada al proveedor no abre la credencial

## 4. DNS, certificado y nginx

Por ambiente, registro A del host hacia el mismo VPS que los demás productos de la suite, certificado del host y el `server{}` de [flit-suite-hosts.conf.example](../../deploy/edge/nginx/flit-suite-hosts.conf.example):

- DEV: `dev.iruc.flitsas.online` → `127.0.0.1:4035`
- QA: `qa.iruc.flitsas.online` → `127.0.0.1:5035`
- PDN: `iruc.flitsas.com` → `127.0.0.1:6035`

Hasta que el DNS exista, `dev.iruc.flitsas.online` no resuelve.

## 5. Encendido

1. Replicar variables y manifiestos en `flit-gitops` del ambiente.
2. Publicar las imágenes con el CD de la rama (`develop`, `staging`, `release`).
3. DNS, certificado y nginx.
4. Comprobar `https://<host>/healthz` y que el login del hub vuelve a IRUC.

Volver atrás: quitar el perfil o las réplicas de IRUC. El resto de la suite no depende de esos contenedores.
