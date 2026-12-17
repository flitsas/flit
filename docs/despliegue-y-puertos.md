# Despliegue, conexión a BD y puertos de FLIT

Guía de **dónde se configura cada cosa** en los tres escenarios de ejecución:

| Escenario | Qué es | Archivo(s) de configuración |
|-----------|--------|------------------------------|
| **Local** | Cada servicio corre en tu máquina con hot-reload (`pnpm dev`), sin contenedores de app | `appsettings.json`, `package.json` (scripts `dev:*`), `launchSettings.json` |
| **Local con Docker** | Stack levantado con `docker compose` (BD incluida) | [docker-compose.yml](../docker-compose.yml) |
| **DEV (VPS)** | Despliegue real en el servidor vía CD | [docker-compose.prod.yml](../docker-compose.prod.yml) + `.env` (ver [.env.prod.example](../.env.prod.example)) |

> **Convención de puertos:** cada servicio usa **el mismo puerto expuesto e interno**
> (expuesto == interno) y el número **cambia por ambiente** en los despliegues:
>
> | Servicio | DEV | QA | PDN |
> |----------|-----|-----|-----|
> | frontend | 4001 | 5001 | 6001 |
> | gateway | 4002 | 5002 | 6002 |
> | core-api | 4003 | 5003 | 6003 |
> | python-ml | 4012 | 5012 | 6012 |
>
> Postgres siempre en `5432`. En el compose los puertos son variables
> (`FRONTEND_PORT`/`GATEWAY_PORT`/`CORE_API_PORT`/`PYTHON_ML_PORT`) con defaults DEV;
> el CD las inyecta según la rama (ver §6.3).

---

## 1. Conexión a la base de datos

La cadena de conexión la consume **core-api** (.NET / Npgsql). La clave de
configuración es `ConnectionStrings:Core` (o la variable de entorno equivalente
`ConnectionStrings__Core`, que **siempre tiene prioridad** sobre el JSON).

> `core-api` es el **único dueño** de la BD y de las migraciones (ADR-0014).
> Gateway y frontend **no** se conectan directo a Postgres.

### a) Local (sin Docker)

- **Archivo:** [services/core-api/src/Flit.Api/appsettings.json](../services/core-api/src/Flit.Api/appsettings.json)
- **Clave:** `ConnectionStrings.Core`
- **Valor por defecto:**
  ```
  Host=localhost;Port=5432;Database=flit_dev;Username=postgres;Password=postgres
  ```
- Para sobrescribir sin tocar el archivo versionado, crea
  `appsettings.Development.json` (hay plantilla `*.example`) o exporta la variable
  `ConnectionStrings__Core`.
- Necesitas un Postgres escuchando en `localhost:5432` (instalado en tu máquina o
  el contenedor `postgres` del compose, ver punto b).

### b) Local con Docker

- **Archivo:** [docker-compose.yml](../docker-compose.yml), servicio `backend`
- **Clave:** variable de entorno `ConnectionStrings__Core`
- **Valor:**
  ```
  Host=postgres;Port=5432;Database=flit_dev;Username=postgres;Password=postgres
  ```
- El host es **`postgres`** (el nombre del servicio en la red de Docker), **no**
  `localhost`. La BD es el servicio `postgres` definido en el mismo compose; sus
  credenciales se fijan en el bloque `environment` de ese servicio.

### c) DEV (VPS)

- **Archivos:** [docker-compose.prod.yml](../docker-compose.prod.yml) (servicio
  `core-api`) + el `.env` que vive junto al compose en el servidor.
- **En el compose:** `ConnectionStrings__Core: ${CONNECTION_STRING_CORE}` — solo
  referencia la variable.
- **El valor real** se define en `.env` (ver plantilla [.env.prod.example](../.env.prod.example)):
  ```
  CONNECTION_STRING_CORE=Host=host.docker.internal;Port=5432;Database=flit_dev;Username=flit;Password=...;SSL Mode=Disable
  ```
- Postgres **no** está en el compose: corre en el **HOST** del VPS. Por eso se usa
  `host.docker.internal` (habilitado con `extra_hosts: host.docker.internal:host-gateway`).
- El `.env` real **no se commitea**; el `.example` solo documenta las variables.

**Resumen del host de BD según escenario:**

| Escenario | Host en la cadena |
|-----------|-------------------|
| Local | `localhost` |
| Local Docker | `postgres` (nombre del servicio) |
| DEV (VPS) | `host.docker.internal` (Postgres en el host) |

---

## 2. Puertos de comunicación por servicio

### a) Local (sin Docker)

Los puertos los fijan los scripts `dev:*` de [package.json](../package.json) y los
`launchSettings.json` de cada proyecto .NET:

| Servicio | Puerto | Dónde se configura |
|----------|--------|--------------------|
| frontend | `3000` (default de Next) | `pnpm dev:frontend` → `next dev` |
| gateway  | `4002` | `dev:gateway` (`--urls http://localhost:4002`) y [Flit.Gateway/Properties/launchSettings.json](../services/core-api/src/Flit.Gateway/Properties/launchSettings.json) |
| core-api | `4003` | `dev:core-api` (`--urls http://localhost:4003`) y [Flit.Api/Properties/launchSettings.json](../services/core-api/src/Flit.Api/Properties/launchSettings.json) |
| python-ml| `4012` | `dev:python` (`uvicorn ... --port 4012`) |

Para arrancar todo: `pnpm dev` (front + gateway + core-api) o
`pnpm dev:with-python` (incluye python-ml).

> El frontend en local usa `3000`; en Docker/DEV usa `4001`. Si quieres unificarlo
> a `4001` también en local, exporta `PORT=4001` antes de `pnpm dev:frontend`.

### b) Local con Docker

- **Archivo:** [docker-compose.yml](../docker-compose.yml), bloque `ports` + variable
  de puerto interno de cada servicio.
- Mapeo (expuesto == interno): `backend` → `4003:4003` (`ASPNETCORE_URLS=http://+:4003`),
  `frontend` → `4001:4001` (`PORT=4001`), `postgres` → `5432:5432`.
- Este compose **no incluye** `gateway` ni `python-ml` (es un stack mínimo de dev): el
  frontend pega directo al `backend` vía `NEXT_PUBLIC_API_URL=http://localhost:4003`.
  Si necesitas la topología completa con gateway/ML, usa la de DEV (punto c) o levanta
  esos servicios en local con `pnpm dev:with-python`.

### c) DEV / QA / PDN (VPS) — puerto expuesto == interno, parametrizado

- **Archivo:** [docker-compose.prod.yml](../docker-compose.prod.yml). Los puertos son
  **variables** (default DEV); el mismo número se usa en el mapeo `ports` y en el
  puerto interno. El número cambia por ambiente (40xx / 50xx / 60xx).

| Servicio | Variable | Mapeo (`ports`) | Puerto interno fijado por |
|----------|----------|-----------------|----------------------------|
| frontend | `FRONTEND_PORT` | `127.0.0.1:${FRONTEND_PORT}:${FRONTEND_PORT}` | `PORT` (Next.js) |
| gateway  | `GATEWAY_PORT` | `127.0.0.1:${GATEWAY_PORT}:${GATEWAY_PORT}` | `ASPNETCORE_URLS: http://+:${GATEWAY_PORT}` |
| core-api | `CORE_API_PORT` | `127.0.0.1:${CORE_API_PORT}:${CORE_API_PORT}` | `ASPNETCORE_URLS: http://+:${CORE_API_PORT}` |
| python-ml| `PYTHON_ML_PORT` | `127.0.0.1:${PYTHON_ML_PORT}:${PYTHON_ML_PORT}` | `command: uvicorn ... --port ${PYTHON_ML_PORT}` |

- Además el gateway apunta sus destinos YARP a `core-api:${CORE_API_PORT}` y
  `python-ml:${PYTHON_ML_PORT}`, y cada `healthcheck` usa el puerto de su servicio.
- **De dónde salen los valores:** el **CD los exporta** según la rama (§6.3). Para
  operación manual, fíjalos en el `.env` del VPS de ese ambiente.
- El prefijo `127.0.0.1:` publica el puerto **solo en loopback** del VPS: el
  reverse-proxy del host (Nginx/Caddy) termina TLS y enruta los dominios a esos
  puertos locales. Nunca quedan expuestos públicamente.
- **Importante:** "expuesto == interno" se mantiene porque la **misma variable** alimenta
  el mapeo `ports` y el puerto interno (`ASPNETCORE_URLS` / `PORT` / `--port`) y los
  destinos YARP. Cambiar el puerto de un ambiente = cambiar un solo número en el `setup`
  del CD (o en el `.env`).

### d) Puertos reservados para la FLIT Suite

Asignados en L-03 según el contrato de plataforma (`docs/suite/contrato-plataforma-v1.md`, §11).
Siguen el mismo esquema: local y DEV `40xx`, QA `50xx`, PDN `60xx`. Los números ya ocupados
(`x001` frontend, `x002` gateway, `x003` core-api, `x012` python-ml, `x020` core-ict, `x021` file-manager (repo aparte), `x030` migración, `x061` flit-taxes-scraping (repo aparte: DEV `4061`, QA `5061`))
no se reutilizan.

| Servicio | Local y DEV | QA | PDN |
|----------|-------------|----|-----|
| `frontend-hub` | `4022` | `5022` | `6022` |
| Comparendos (`frontend-comparendos`) | `4023` | `5023` | `6023` |
| API de Comparendos (`core-comparendos`, sin publicar) | `4028` | `5028` | `6028` |
| BFF del portal Persona Natural (`core-personanatural`, sin publicar; propuesto) | `4029` | `5029` | `6029` |
| Portal Persona Natural (`frontend-personanatural`, la app web; propuesto) | `4031` | `5031` | `6031` |
| Diagnóstico (`frontend-diagnostico`) | `4024` | `5024` | `6024` |
| API de Diagnóstico (`core-diagnostico`, sin publicar) | `4032` | `5032` | `6032` |
| Impuestos (`frontend-impuestos`; propuesto, gate G-4) | `4034` | `5034` | `6034` |
| API de Impuestos (`core-impuestos`, sin publicar; propuesto, gate G-4) | `4033` | `5033` | `6033` |
| IRUC (`frontend-iruc`) | `4035` | `5035` | `6035` |
| API de IRUC (`core-iruc`, sin publicar) | `4037` | `5037` | `6037` |
| Flotas (`frontend-flotas`; propuesto, por confirmar con el líder) | `4036` | `5036` | `6036` |
| API de Flotas (`core-flotas`, sin publicar; propuesto) | `4038` | `5038` | `6038` |
| `core-identity` | `4025` | `5025` | `6025` |

- Bloque `x022`–`x025` (2026-10-06): un puerto por producto, el de su app web, que es a donde apunta nginx. Si un
  producto tiene API propia, va por la red interna detrás del gateway, sin puerto publicado.
- En local, cada app nueva se abre en `<código>.localhost:<puerto>` (contrato §11).
- `frontend-hub` y `core-identity` ya tienen variables y `setup` en el CD (`HUB_PORT`,
  `CORE_IDENTITY_PORT`); Comparendos ya los tiene (`COMPARENDOS_PORT`, `CORE_COMPARENDOS_PORT`;
  perfil `comparendos`, ver `docs/suite/handoff-vps-comparendos.md`); Diagnóstico también (`DIAGNOSTICO_PORT`,
  `CORE_DIAGNOSTICO_PORT`; perfil `diagnostico`, HU #13734, ver `docs/suite/handoff-vps-diagnostico.md`); Impuestos
  también (`IMPUESTOS_PORT`, `CORE_IMPUESTOS_PORT`; perfil `impuestos`, HU #14694, ver
  `docs/suite/handoff-vps-impuestos.md`); IRUC también (`IRUC_PORT`, `CORE_IRUC_PORT`; perfil `iruc`, Épica #14780,
  ver `docs/suite/handoff-vps-iruc.md`); Flotas también (`FLOTAS_PORT`, `CORE_FLOTAS_PORT`; perfil `flotas`, ADR-0102, ver
  `docs/suite/handoff-vps-flotas.md`). El producto `demo` se retiró (DDL 125).
- Impuestos (HU #14694): los números de API, web y gRPC los propuso el plan (`docs/impuestos/plan-implementacion.md`
  §8) y quedan **por confirmar con el líder técnico (gate G-4)**. El stub local del API de liquidación escucha en
  `127.0.0.1:8898`; es solo de local (fuera del repo, `scripts/dev/stub-impuestos/`) y no tiene puerto en ningún
  ambiente.
- Cómo se enciende la suite en la VPS: `docs/suite/handoff-vps-suite.md`.

#### Puertos gRPC internos (contrato v1.3 §11, Epic #13316)

Solo en la red de Docker: sin mapeo en `ports`, sin nginx y el mismo número en todos los ambientes (cada ambiente es
su propia red). Un servicio gRPC escucha HTTP/2 sin TLS (h2c) en un puerto aparte del REST.

| Servicio | Puerto | Variable | Estado |
|----------|--------|----------|--------|
| `core-api` (ICT) | `8082` | `CORE_API_GRPC_PORT` | En uso |
| `core-identity` (`flit.identidad.v1`) | `8083` (propuesto) | `CORE_IDENTITY_GRPC_PORT` | Por confirmar con el líder; vacío = apagado |
| `core-consultas` (`flit.consultas.v1`) | `8084` (propuesto) | `CORE_CONSULTAS_GRPC_PORT` | Por confirmar con el líder; REST interno `CORE_CONSULTAS_PORT` 4026 |
| `core-comparendos` (`flit.comparendos.v1`) | `8086` (propuesto) | `CORE_COMPARENDOS_GRPC_PORT` | Perfil `comparendos`; encendido en [handoff-vps-comparendos.md](suite/handoff-vps-comparendos.md) |
| `core-diagnostico` (`flit.diagnostico.v1`) | `8088` | `CORE_DIAGNOSTICO_GRPC_PORT` | Decidido (RD-4, 2026-10-21). Modificado el 2026-11-04 por decisión del usuario: Persona Natural conserva 4029/8087 al llegar de develop y Diagnóstico pasa a 4032/8088. Valor anterior de RD-4: API 4029/5029/6029, gRPC 8087. Perfil `diagnostico`; REST interno `CORE_DIAGNOSTICO_PORT` 4032; encendido en [handoff-vps-diagnostico.md](suite/handoff-vps-diagnostico.md) |
| `core-impuestos` (`flit.impuestos.v1`) | `8089` (propuesto) | `CORE_IMPUESTOS_GRPC_PORT` | Perfil `impuestos`; por confirmar con el líder (gate G-4); REST interno `CORE_IMPUESTOS_PORT` 4033; encendido en [handoff-vps-impuestos.md](suite/handoff-vps-impuestos.md) |
| `core-personanatural` (`flit.personanatural.v1`) | `8087` (propuesto) | `CORE_PERSONANATURAL_GRPC_PORT` | Perfil `personanatural`; por confirmar con el líder; REST interno `CORE_PERSONANATURAL_PORT` 4029 ([handoff-vps-personanatural.md](suite/handoff-vps-personanatural.md)) |
| `core-iruc` (`flit.iruc.v1`) | `8090` | `CORE_IRUC_GRPC_PORT` | Perfil `iruc`; REST interno `CORE_IRUC_PORT` 4037; encendido en [handoff-vps-iruc.md](suite/handoff-vps-iruc.md). El 8088 local del script de identidad choca con Diagnóstico y no se usa en los ambientes |
| `core-flotas` (`flit.flotas.v1`) | `8091` (propuesto) | `CORE_FLOTAS_GRPC_PORT` | Perfil `flotas`; por confirmar con el líder; REST interno `CORE_FLOTAS_PORT` 4038; encendido en [handoff-vps-flotas.md](suite/handoff-vps-flotas.md) |

---

## 3. Comunicación entre servicios

El flujo es el mismo en los tres escenarios; solo cambian los hostnames/puertos.

```
  Navegador
     │  HTTPS (DEV) / HTTP (local)
     ▼
  Frontend (Next.js)  4001 / 3000
     │  llama a la API pública
     ▼
  Gateway (YARP)  4002          ← único punto de entrada de la API
     ├── /api/**      ─────────►  core-api  4003   (REST)
     ├── /hubs/**     ─────────►  core-api  4003   (SignalR)
     └── /ml/**       ─────────►  python-ml 4012   (OCR/ML)
                                     │
  core-api  4003  ───────────────►  Postgres 5432
```

### Reglas clave

- **El Gateway es el único punto de entrada público de la API.** El frontend habla
  **solo** con el gateway (`/api`, `/hubs`, `/ml`); nunca con core-api o python-ml
  directamente.
- **El enrutamiento del gateway (YARP)** se define en
  [Flit.Gateway/appsettings.json](../services/core-api/src/Flit.Gateway/appsettings.json),
  sección `ReverseProxy`:
  - `core-api-cluster` → core-api
  - `python-ml-cluster` → python-ml
  - Rutas: `/api/**`, `/hubs/**`, `/api/v1/auth/**` (público), `/ml/**`.
- **Hostnames de los destinos** según escenario:

  | Origen → Destino | Local | Local Docker | DEV (VPS) |
  |------------------|-------|--------------|-----------|
  | Front → Gateway | `http://localhost:4002` | (gateway no está en el compose) | dominio público `https://api.<dominio>` |
  | Gateway → core-api | `http://localhost:4003` (appsettings) | n/a | `http://core-api:4003` (nombre de servicio) |
  | Gateway → python-ml | `http://localhost:4012` | n/a | `http://python-ml:4012` (nombre de servicio) |
  | core-api → Postgres | `localhost:5432` | `postgres:5432` | `host.docker.internal:5432` |

- **En DEV los destinos internos del YARP** se sobrescriben desde el compose
  (no se edita el `appsettings.json` baked en la imagen), vía variables:
  ```
  ReverseProxy__Clusters__core-api-cluster__Destinations__core-api-1__Address: http://core-api:4003/
  ReverseProxy__Clusters__python-ml-cluster__Destinations__python-ml-1__Address: http://python-ml:4012/
  ```
  Docker resuelve `core-api` y `python-ml` por DNS interno (nombres de servicio del
  compose), por eso no se usan IPs ni `localhost`.

- **El frontend** debe apuntar a la URL **pública del gateway** (no a core-api). La
  base de la API se inyecta como variable de build/entorno (`NEXT_PUBLIC_*` en Next).
  En el pipeline CD se pasa la URL pública del gateway como build-arg.

### CORS

- **core-api:** `Cors:AllowedOrigins` en su `appsettings.json` / variable
  `Cors__AllowedOrigins` (incluye `http://localhost:4001` para dev).
- **gateway:** `Cors__AllowedOrigins__0` en el compose (= `CORS_ORIGIN` del `.env`) y
  `Cors__AllowedOrigins__1` (= `CORS_ORIGIN_MARCA_BLANCA`, el dominio de marca blanca
  `marcablanca<env>.flitsas.online`, que es un vhost de nginx apuntando al mismo
  contenedor `frontend`). Si falta el segundo, el front de marca blanca carga pero
  todas sus llamadas a la API fallan por CORS.
- El origen permitido debe ser la URL desde la que sirve el **frontend**.

### Marca blanca: el vhost debe enrutar `/api/v1`, `/hubs` y `/ml` al Gateway (HU #12421)

En un **dominio de red** (marca blanca) el navegador **no** usa la base cross-origin
horneada en el build: `resolveApiBase()` devuelve `""` cuando `isFlitHost()` es `false`
(`frontend/lib/api/base-url.ts`), así que llama a **su propio origen**. Y los
`marcablanca{dev,qa,pdn}.flitsas.online` están negados a propósito en `NEXT_PUBLIC_FLIT_HOSTS`
(HU #12761), o sea que cuentan como dominio de red.

Por eso su vhost necesita, **además** del `location /` al frontend:

| location | Destino | Nota |
|---|---|---|
| `/api/v1/` | gateway (`4002`/`5002`/`6002`) | **`/api/v1/` exacto, nunca `/api/`**: el BFF propio de Next vive en `/api/migracion` (sin `/v1/`) y debe seguir cayendo en `location /` |
| `/hubs/` | gateway | SignalR: exige `Upgrade`/`Connection` y `proxy_read_timeout 3600s` |
| `/ml/` | gateway | OCR/ML detrás de YARP |

nginx elige por **prefijo más largo**, no por orden, así que `/api/v1/...` siempre gana
sobre `/`. Además hay que fijar `client_max_body_size` igual que en el vhost de la API de
ese ambiente (sin él rige el default de 1 MB y los adjuntos fallan con 413), y en QA
replicar el `location /api/v1/tramites/ocr/` con 600 s.

`X-Flit-Domain` **no se fija** en nginx: lo sella en exclusiva `DomainSealTransform` del
gateway con el host real de la conexión (HU #12417). Pero sí conviene **borrar** el que
mande el cliente (`proxy_set_header X-Flit-Domain "";` y lo mismo con `X-Internal-Key`):
detrás de nginx las conexiones llegan al gateway con la IP del bridge, que cae dentro de
`DomainSeal__InternalAllowedNetworks`, así que ese CIDR no discrimina y la única defensa
quedaría en la clave compartida. El SSR no se ve afectado: llama al gateway por la red
Docker, sin pasar por nginx.

> **Síntoma cuando falta este enrutado:** el front carga y el SSR hasta aplica la marca
> (título y colores correctos, porque eso va por la red interna), pero el **logo aparece
> roto** —`logoUrl` es relativo— y toda llamada a la API responde **500**, porque la pide
> al contenedor de Next en vez de al Gateway.
>
> Aplicado a mano en los tres vhosts de la 177 el **2026-09-24**. Recordar que **las
> configuraciones de nginx de ese host no están en git**: si se recrea un vhost, hay que
> volver a añadir estos tres `location`.

El enrutado es condición necesaria pero no suficiente: el dominio tiene que estar
**registrado y activo** en `admin.tenant_domains` de ese ambiente. Con el enrutado puesto
pero sin registro, `/api/v1/public/branding` responde 200 con la marca de **FLIT**
(comportamiento correcto de respaldo, AC5), no con la del cliente.

### Health checks (para verificar conectividad)

| Servicio | Endpoint |
|----------|----------|
| core-api | `/api/v1/health` |
| gateway  | `/health` (y `/ready`, que valida que core-api responda) |
| python-ml| `/health` |

---

## 4. Archivos `appsettings*.json` (configuración de los servicios .NET)

`core-api` (Flit.Api) y `gateway` (Flit.Gateway) son apps ASP.NET Core: su
configuración se arma por **capas que se sobreescriben en orden**. La última capa
que define una clave gana.

### Orden de precedencia (de menor a mayor prioridad)

1. **`appsettings.json`** — base, **siempre** se carga. Valores por defecto.
2. **`appsettings.{Environment}.json`** — se carga según `ASPNETCORE_ENVIRONMENT`
   (`Development`, `QA`, `Production`). Sobreescribe al base.
3. **Variables de entorno** — máxima prioridad. La notación con doble guion bajo
   mapea la jerarquía del JSON: `ConnectionStrings__Core`,
   `ReverseProxy__Clusters__core-api-cluster__Destinations__core-api-1__Address`,
   `Cors__AllowedOrigins__0`, etc.

> En **local** el entorno lo fija `launchSettings.json` (`ASPNETCORE_ENVIRONMENT=Development`).
> En **Docker/DEV** lo fija el `environment:` del compose. Las variables del compose
> son la capa 3 y por eso mandan sobre el JSON.

### Inventario por servicio

**core-api (`services/core-api/src/Flit.Api/`)**

| Archivo | Entorno | Qué define |
|---------|---------|------------|
| [appsettings.json](../services/core-api/src/Flit.Api/appsettings.json) | base | `ConnectionStrings.Core` (`localhost:5432`), `Cors`, `Smtp`, `Serilog`, feature flags |
| [appsettings.QA.json](../services/core-api/src/Flit.Api/appsettings.QA.json) | QA | BD `flit_qa`, CORS `qa.flitsas.com` |
| `appsettings.Development.json` *(no versionado, ver [.example](../services/core-api/src/Flit.Api/appsettings.Development.json.example))* | local | BD local, CORS `localhost:4001`, `Jwt.DevGenerate`, MinIO, SMTP de dev |

**gateway (`services/core-api/src/Flit.Gateway/`)**

| Archivo | Entorno | Qué define |
|---------|---------|------------|
| [appsettings.json](../services/core-api/src/Flit.Gateway/appsettings.json) | base | **Rutas y clusters YARP**, `Cors`, `Jwt`, `RateLimit`. Destinos por **nombre de servicio Docker**: `http://core-api:4003/`, `http://python-ml:4012/` |
| [appsettings.QA.json](../services/core-api/src/Flit.Gateway/appsettings.QA.json) | QA | CORS `localhost:5001`, destinos `localhost:5003` / `localhost:5012` (esquema 5xxx de QA) |
| `appsettings.Development.json` *(no versionado, ver [.example](../services/core-api/src/Flit.Gateway/appsettings.Development.json.example))* | local | CORS `localhost:4001`, destinos `localhost:4003` / `localhost:4012` |

### Detalles que importan

- **Los puertos de los destinos YARP dependen del entorno:**
  - **base (Docker)** → `core-api:4003`, `python-ml:4012` (DNS interno de Docker; solo
    resuelve dentro de la red del compose).
  - **local** → `localhost:4003`, `localhost:4012` (vía `appsettings.Development.json`).
  - **QA** → `localhost:5003`, `localhost:5012`.
- **Para correr el gateway en local DEBES** copiar el `.example` a
  `appsettings.Development.json`; si no, hereda los hostnames Docker del base
  (`core-api`/`python-ml`) que no resuelven fuera de contenedores.
- **En DEV/QA/PDN (VPS)** el compose corre con `ASPNETCORE_ENVIRONMENT=Development`,
  pero el archivo `appsettings.Development.json` **no se incluye en la imagen** (está
  gitignored). El gateway parte del **base** y las variables
  `ReverseProxy__...__Address` del compose **lo sobreescriben con el puerto del
  ambiente** (`core-api:${CORE_API_PORT}` / `python-ml:${PYTHON_ML_PORT}`). Por eso no
  hay que tocar el JSON al cambiar de ambiente: basta el número de puerto que inyecta el CD.

### Validaciones de trámite configurables por ambiente (HU #10970)

Dos reglas transversales del ciclo de vida del trámite se pueden **bloquear, degradar a
advertencia o apagar por ambiente**, para poder repetir pruebas con los mismos VIN y placas
sin relajar producción:

| Validación | Sección | Qué bloquea cuando está en `block` |
|------------|---------|------------------------------------|
| CF-01 duplicidad de trámite en curso | `TramiteValidations:DuplicateActiveProcedure:Mode` | `409 DUPLICATE_ACTIVE_PROCEDURE` (VIN en Matrícula Inicial, placa en Traspaso) |
| CF-03 precondición registral | `TramiteValidations:VehicleRegistrationState:Mode` | `422 VEHICLE_STATE_INVALID_FOR_TYPE` (vehículo ya matriculado, fuente RUNT o FLIT) |
| Mandatario requerido al radicar (HU #13143, ADR-0066) | `TramiteValidations:MandatarioRequerido:Mode` | `409 mandatario_no_configurado` / `409 mandatario_firma_invalida` (el trámite no tiene mandatario activo, vigente y con firma válida) |

| Modo | Efecto |
|------|--------|
| `block` | **Default.** Corta el flujo con el error correspondiente |
| `warn` | No corta: deja el hallazgo como check `warn` (semáforo amarillo) y el operador sigue |
| `off` | La validación no se evalúa: ni bloquea ni deja señal |

**Por qué no se resuelve con `appsettings.{Environment}.json`:** DEV, QA y PDN corren los tres con
`ASPNETCORE_ENVIRONMENT=Development` (ver el `environment:` de `docker-compose.prod.yml`), así que
ese archivo no distingue ambientes — de hecho `appsettings.QA.json` **nunca se carga** en el VPS de
QA. El canal real por ambiente es el **`.env` de cada VPS**, que alimenta las variables del compose:

```bash
# .env del VPS — valores de la matriz acordada
TRAMITE_VALIDATION_DUPLICATE_MODE=warn        # DEV: warn · QA: block · PDN: block
TRAMITE_VALIDATION_VEHICLE_STATE_MODE=warn    # DEV: warn · QA: warn  · PDN: block
```

Sin esas variables el compose inyecta `block` en ambas: **un ambiente nunca se relaja por olvido**.

**Excepción deliberada: mandatario al radicar (HU #13143).** Su variable es
`TRAMITE_VALIDATION_MANDATARIO_MODE` (en el compose, `TramiteValidations__MandatarioRequerido__Mode`) y el
compose la entrega en **`warn`** (`${TRAMITE_VALIDATION_MANDATARIO_MODE:-warn}`), igual que `appsettings.json`:
código nuevo con datos sin migrar (firma física, organismos sin mandatarios) detendría radicaciones en PDN. En
**código** sigue el fail-safe: ausente, vacío o no reconocido resuelve a `block`. Calendario: DEV y QA arrancan
en `warn`; PDN pasa a `block` solo con el reporte de firma física vacío, 14 días en `warn` sin avisos y la
confirmación escrita del Líder Técnico (ADR-0066). El paso a `block` es **cambiar esta variable en el `.env` del
VPS y reiniciar, sin despliegue de código**:

```bash
TRAMITE_VALIDATION_MANDATARIO_MODE=warn   # DEV: warn · QA: warn (ensayo: block) · PDN: warn hasta la confirmación
```
Un valor no reconocido (`false`, `desactivado`, …) también resuelve a `block` y deja un `warning` en
el log de arranque. El modo efectivo de cada validación se registra al arrancar con la categoría
`Flit.TramiteValidations`.

En **local**, como `appsettings.Development.json` está gitignored, cada desarrollador añade la
sección a su copia:

```jsonc
"TramiteValidations": {
  "DuplicateActiveProcedure": { "Mode": "off" },
  "VehicleRegistrationState": { "Mode": "off" },
  "MandatarioRequerido": { "Mode": "warn" }
}
```

---

## 5. Comunicación detallada Front → Gateway → Core

### 5.1 Front → Gateway

1. El **frontend (Next.js)** nunca habla con `core-api` ni `python-ml` directamente:
   construye todas sus llamadas contra la **URL pública del gateway**.
2. Esa URL base se inyecta como variable de entorno/build (`NEXT_PUBLIC_*`):
   - **local / local-docker:** `http://localhost:4002` (gateway local) — o
     `http://localhost:4003` en el stack mínimo de Docker, que no trae gateway.
   - **DEV (VPS):** el dominio público del gateway, p. ej. `https://api.<dominio>/api/v1`
     (se pasa como build-arg en el CD).
3. El navegador hace, por ejemplo, `GET https://api.<dominio>/api/v1/usuarios`.
   El reverse-proxy del VPS termina TLS y entrega a `127.0.0.1:4002` (gateway).
4. **CORS:** el origen del frontend debe estar permitido en el gateway
   (`Cors__AllowedOrigins__0` ← `CORS_ORIGIN`) y también en core-api
   (`Cors:AllowedOrigins`). Si no, el navegador bloquea la respuesta.
5. **Auth (cuando esté activo):** el front envía `Authorization: Bearer <jwt>`. El
   gateway valida la firma con su llave pública. *Hoy el login está deshabilitado*
   (`Jwt.DevGenerate=true` y sin llave), así que el gateway no exige token.

### 5.2 Gateway → Core (enrutamiento YARP)

El gateway es un **reverse-proxy YARP**. No tiene lógica de negocio: hace *match* por
ruta (definido en `appsettings.json → ReverseProxy.Routes`) y reenvía al cluster
correspondiente. Reglas actuales:

| Ruta entrante | Cluster destino | Transformación | Política |
|---------------|-----------------|----------------|----------|
| `/api/v1/auth/**` | core-api `:4003` | — | **pública** (sin auth) |
| `/api/public/idsecure/**` | core-api `:4003` | reescribe a `/public/idsecure/**` | pública |
| `/api/**` | core-api `:4003` | passthrough `/api/**` | `JwtRequired` |
| `/hubs/**` | core-api `:4003` | — (WebSocket/SignalR) | `JwtRequired` |
| `/ml/**` | python-ml `:4012` | quita el prefijo `/ml` → `/**` | `JwtRequired` |
| `/api/v1/migracion/**` | migracion-api `:4030` (`MIGRACION_API_PORT`: QA `:5030`, PDN `:6030`) | — | cabecera `X-Migration-Key` |

> Las rutas más específicas (`/api/v1/auth`, `/api/public/idsecure`) se evalúan antes
> que la genérica `/api/**`, por eso los endpoints públicos no caen bajo `JwtRequired`.

> **`migracion-cluster` tiene `ActivityTimeout: 00:30:00`, no los 30 s de
> `core-api-cluster`.** Esa es la razón de que sea un cluster aparte: una migración de
> instancia 3 (snapshot de PDFs de V1 + subidas de 9–12 MB) tarda más de 30 s, y bajo el
> timeout de core-api el gateway devolvería 504 sobre migraciones que **sí** se
> completaron. En YARP el `ActivityTimeout` es por cluster, así que esto no afecta al
> resto del tráfico. **No mover esa ruta a `core-api-cluster`.**

Flujo de una petición autenticada típica:

```
Front  ──GET /api/v1/usuarios──►  Gateway(:4002)
                                    │  match "/api/**" → core-api-cluster
                                    │  destino: http://core-api:4003/  (Docker)
                                    ▼
                                  core-api(:4003)
                                    │  ejecuta la lógica + EF Core
                                    ▼
                                  Postgres(:5432)
                                    │
   Front  ◄────── respuesta ◄────── Gateway ◄────── core-api
```

- El **hostname y puerto del destino** salen del cluster YARP y cambian por entorno
  (ver §4): `core-api:4003` en Docker, `localhost:4003` en local, `localhost:5003` en QA.
- El gateway aplica además **rate limiting** (`RateLimit` en su appsettings) y CORS
  antes de reenviar.
- `/ml/**` es el único que sale a **python-ml**; el resto va a **core-api**.
- El endpoint `/ready` del gateway hace un *health probe* contra
  `core-api:4003/health` para reportar si el backend está disponible.

---

## 6. Despliegue en el VPS (DEV): `.env`, compose y pasos

En el VPS, dentro del **deploy path** (`HOSTINGER_DEPLOY_PATH`) conviven dos archivos:

| Archivo | Cómo llega | Persistencia |
|---------|------------|--------------|
| `docker-compose.prod.yml` | Lo **copia el CD** en cada deploy (`scp`) | Se sobreescribe en cada deploy |
| `.env` | Se **crea a mano una vez** en el VPS (el CD **no** lo toca) | Permanece entre deploys |

> Clave: el CD nunca sube el `.env`. Si falta o tiene un valor malo, los contenedores
> arrancan con variables vacías y fallan (BD, CORS, Verifik). El `.env` es responsabilidad
> del operador del servidor.

### 6.1 Cómo configurar el `.env` (junto al compose)

Basado en la plantilla [.env.prod.example](../.env.prod.example). Variables a tener en cuenta:

| Variable | Obligatoria | Consideraciones |
|----------|:-----------:|-----------------|
| `CONNECTION_STRING_CORE` | ✅ | Formato **Npgsql .NET** (no la URL `postgres://`). Host = `host.docker.internal` (Postgres corre en el HOST, no en el compose). El `Username`/`Password`/`Database` deben existir en ese Postgres. `SSL Mode=Disable` si es conexión local sin TLS. |
| `CORS_ORIGIN` | ✅ | URL pública **exacta** del frontend (esquema + host, **sin** barra final), p. ej. `https://dev.flitsas.online`. Si no coincide con el origen real, el navegador bloquea las respuestas. |
| `VERIFIK_API_TOKEN` | ✅ | Token Verifik (RUNT). Secreto. |
| `VERIFIK_BASE_URL` | ⛔ opc. | Default `https://api.verifik.co`. |
| `VERIFIK_TIMEOUT_SECONDS` | ⛔ opc. | Default operativo `120` (HU #13762). Timeout HTTP a Verifik en core-consultas. |
| `KYVERUM_RUNT_TIMEOUT_SECONDS` | ⛔ opc. | Default operativo `120` (HU #13762). Timeout HTTP a Kyverum RUNT. |
| `KYVERUM_TIMEOUT_SECONDS` | ⛔ opc. | Default operativo `120` (HU #13762). Timeout HTTP a Kyverum Verify. |
| `KYVERUM_FINES_TIMEOUT_SECONDS` | ⛔ opc. | Default operativo `120` (HU #13762). Timeout HTTP a Kyverum comparendos. |
| `CONSULTAS_REMOTO_DEADLINE_SEGUNDOS` | ⛔ opc. | Default operativo `180` (HU #13762). Deadline gRPC core-api/ICT → core-consultas (`Consultas__Remoto__DeadlineSegundos` / `CoreConsultas__DeadlineSegundos`). |
| `FRONTEND_PORT` / `GATEWAY_PORT` / `CORE_API_PORT` / `PYTHON_ML_PORT` / `MIGRACION_API_PORT` | ⛔ opc.* | Puertos del ambiente (DEV 40xx / QA 50xx / PDN 60xx). *El **CD los inyecta** automáticamente; defínelos en el `.env` solo para operación manual. Defaults DEV. `MIGRACION_API_PORT` (4030/5030/6030) no se publica en el host, pero lo leen **dos** servicios (migracion-api y el destino del gateway): si falta o diverge, `/admin/migracion` responde 502 sin cuerpo. |
| `CORE_API_TAG` / `FRONTEND_TAG` / `PYTHON_ML_TAG` | ⛔ opc.* | Default `latest`. El **CD los inyecta**: tag móvil (`dev`/`qa`) en DEV/QA y `sha-<commit>` inmutable en PDN. **Para rollback manual**, fija el `sha-<commit>` deseado. |
| `COMPOSE_PROJECT_NAME` | ⛔ opc. | El compose ya fija `name: flitdev`. Solo defínela si necesitas aislar varias instancias en el mismo VPS (evita que `up --remove-orphans` borre contenedores de otro stack). |

Consideraciones del archivo en sí:
- Debe llamarse exactamente **`.env`** y estar en el **mismo directorio** que el compose
  (Docker Compose lo carga automáticamente desde ahí).
- Permisos restrictivos: `chmod 600 .env` (contiene secretos).
- **Nunca** se commitea. Solo se versiona el `.example`.

### 6.2 Consideraciones del `docker-compose.prod.yml` en el VPS

1. **Postgres vive en el HOST**, no en el compose. El host debe:
   - Aceptar conexiones desde la red de Docker (`listen_addresses` y una regla en
     `pg_hba.conf` para la subred del bridge de Docker).
   - Tener creados el usuario, password y base que usa `CONNECTION_STRING_CORE`.
   - El compose ya resuelve el host con `extra_hosts: host.docker.internal:host-gateway`.
2. **Puertos solo en loopback** (`127.0.0.1:4001/4002/4003/4012`). No son accesibles
   desde fuera: hace falta un **reverse-proxy en el HOST** (Nginx/Caddy) que termine TLS
   y enrute cada dominio → su puerto local:
   - `frontend` → `127.0.0.1:4001`
   - `api.<dominio>` (gateway) → `127.0.0.1:4002`
   - `core.<dominio>` (core-api, opcional/debug) → `127.0.0.1:4003`
3. **Firewall:** abre solo `80/443` al público. Los puertos `4001–4012` quedan internos.
4. **Registry / autenticación:** todas las imágenes se publican y se consumen desde
   **GHCR** (`ghcr.io/flitsas/flitdev/*`), con el mismo nombre en el CD y en el compose.
   El VPS hace `docker login ghcr.io` con `GHCR_PAT` antes de `pull` (lo hace el CD; para
   un `pull` manual debes loguearte tú). `GHCR_PAT` necesita scope `read:packages`
   (y `write:packages` para el push del CD).
5. **python-ml** ahora es parte del stack: su imagen debe estar publicada (job
   `build-python-ml` del CD) o `docker compose pull` fallará.
6. **Health check del deploy:** el CD valida que `127.0.0.1:4001/` y
   `127.0.0.1:4002/health` respondan. Si cambias puertos, actualiza también esa
   verificación en [cd.yml](../.github/workflows/cd.yml).

### 6.3 Ambientes por rama (CD multi-entorno)

El CD ([cd.yml](../.github/workflows/cd.yml)) despliega a **3 ambientes según la rama**.
Un job `setup` resuelve el mapeo y los jobs siguientes lo consumen:

| Rama | Ambiente (`env_name`) | Front | API (gateway) | Tag con el que **despliega** |
|------|:---------------------:|-------|---------------|------------------------------|
| `develop` | `dev` | `dev.flitsas.online` | `api.dev.flitsas.online` | `dev` (móvil) |
| `staging` | `qa` | `qa.flitsas.online` | `api.qa.flitsas.online` | `qa` (móvil) |
| `release` | `pdn` | `flitsas.online` | `api.flitsas.online` | `sha-<commit>` (**inmutable**) |

- **Tags publicados vs. tag de deploy:** cada build publica **3 tags** — `sha-<commit>`
  (inmutable, formato largo), el tag móvil del ambiente (`dev`/`qa`/`pdn`) y `latest`
  (solo `release`). Lo que el VPS **despliega** lo decide el output `deploy_tag` del CD:
  - **DEV / QA** → tag móvil (`dev`/`qa`): siempre lo último de la rama.
  - **PDN** → `sha-<commit>` **inmutable**: sabes exactamente qué corre y el rollback es
    determinista (re-desplegar un commit anterior por su SHA).
- El deploy exporta `CORE_API_TAG`/`FRONTEND_TAG`/`PYTHON_ML_TAG` con ese `deploy_tag`
  (override del `.env` del VPS), así no hace falta fijar el tag a mano.
- La **URL del API** se inyecta como build-arg del frontend según el ambiente
  (`https://api.<env>.flitsas.online/api/v1`).
- El `CORS_ORIGIN` del `.env` de cada VPS debe ser el dominio del front de **ese**
  ambiente (p. ej. `https://qa.flitsas.online` en el VPS de QA).

> **Puertos por ambiente:** cada ambiente usa su propio rango (DEV 40xx, QA 50xx,
> PDN 60xx), inyectados por el CD. Esto permite incluso convivir en un mismo VPS sin
> colisión de puertos (cada stack escucha en su rango y se aísla con
> `COMPOSE_PROJECT_NAME`).

### 6.4 Secrets de GitHub

El job `deploy-to-vps` usa **GitHub Environments** para seleccionar la carpeta destino
del VPS según la rama. Los nombres de los Environments coinciden con la rama (no con el
`env_name` interno dev/qa/pdn): el workflow mapea `rama → Environment` con el output
`gh_env`.

| Rama (push) | `env_name` (tags/display) | GitHub Environment (secrets) |
|-------------|---------------------------|------------------------------|
| `develop`   | `dev`                     | `develop`                    |
| `staging`   | `qa`                      | `staging`                    |
| `release`   | `pdn`                     | `production`                 |

**Secrets de Repositorio** (*Settings → Secrets and variables → Actions → Repository
secrets*) — compartidos por todos los ambientes (un solo VPS):

| Nombre | Para qué |
|--------|----------|
| `HOSTINGER_SSH_HOST` / `HOSTINGER_SSH_USER` / `HOSTINGER_SSH_KEY` | Acceso SSH al VPS |
| `GHCR_PAT` | Login a GHCR en el VPS para `pull` (scope `read:packages`) |
| `GHCR_USERNAME` | Usuario GitHub **dueño del PAT** usado en `docker login` en el VPS (no usar `github.actor` — rompe deploys si mergea otro usuario). Secret de repositorio o variable `GHCR_USERNAME`. |

**Secrets de Environment** (*Settings → Environments → {develop, staging, production}*)
— específicos por ambiente:

| Nombre | Para qué |
|--------|----------|
| `HOSTINGER_DEPLOY_PATH` | Carpeta del VPS donde viven compose + `.env` de ESE ambiente |

> Si algún día separas en varios VPS (uno por ambiente), mueve también
> `HOSTINGER_SSH_*` a secrets de Environment para que cada rama apunte a su host.

> La URL del entorno en GitHub se arma sola desde el dominio del front (`front_domain`),
> ya no se usa la variable `PUBLIC_DOMAIN`.

### 6.5 Pasos de despliegue

**A) Preparación de CADA VPS (una sola vez por ambiente dev/qa/pdn):**
1. Instalar Docker + Compose plugin.
2. Crear el deploy path (`HOSTINGER_DEPLOY_PATH`).
3. Configurar Postgres del host (usuario/BD, `listen_addresses`, `pg_hba.conf`).
4. Configurar el reverse-proxy del host (Nginx/Caddy) con TLS para los dominios de ese
   ambiente (`<env>.flitsas.online` y `api.<env>.flitsas.online`) → puertos loopback.
5. `docker login ghcr.io` con el `GHCR_PAT`.
6. Crear el `.env` (§6.1) con el `CORS_ORIGIN` del front de ese ambiente y `chmod 600 .env`.

**B) Configurar GitHub (una sola vez):** crear los Environments `develop`/`staging`/
`production` con su secret `HOSTINGER_DEPLOY_PATH`, y los Repository secrets compartidos
(§6.4).

**C) Deploy continuo (automático):** un `push` a `develop`/`staging`/`release` dispara el
CD, que:
1. `setup` resuelve el ambiente según la rama.
2. Construye y publica las 3 imágenes con el tag del ambiente.
3. Selecciona el Environment correcto (sus secrets de VPS).
4. Copia `docker-compose.prod.yml` al VPS y hace `pull` + `up -d --remove-orphans`
   con el tag del ambiente.
5. Verifica health en `4001` y `4002`.

**D) Deploy / operación manual (en el VPS):**
```bash
cd "$HOSTINGER_DEPLOY_PATH"
docker compose -f docker-compose.prod.yml pull
docker compose -f docker-compose.prod.yml up -d --remove-orphans
docker compose -f docker-compose.prod.yml ps      # estado
docker compose -f docker-compose.prod.yml logs -f # logs
```

**E) Rollback:**
- **PDN** ya despliega por `sha-<commit>` inmutable. Para volver a una versión anterior,
  re-lanza el CD sobre el commit deseado (`workflow_dispatch` desde ese commit), **o**
  manualmente en el VPS fija el SHA previo y re-aplica:
  ```bash
  export CORE_API_TAG=sha-<commit-anterior>
  export FRONTEND_TAG=sha-<commit-anterior>
  export PYTHON_ML_TAG=sha-<commit-anterior>
  docker compose -f docker-compose.prod.yml pull && docker compose -f docker-compose.prod.yml up -d
  ```
  > Nota: un rollback manual dura hasta el siguiente deploy del CD, que volverá a pinear
  > el SHA del último commit de `release`. Para fijarlo de forma permanente, revierte el commit.
- **DEV/QA** usan tag móvil; el rollback es re-desplegar el commit/rama anterior.

---

## Apéndice — checklist al cambiar un puerto en DEV

1. Cambiar el mapeo en `ports:` del servicio.
2. Cambiar el puerto **interno** (`ASPNETCORE_URLS` / `PORT` / `--port`).
3. Ajustar el `healthcheck` del servicio al nuevo puerto.
4. Si es core-api o python-ml, actualizar el destino del YARP en el `gateway`:
   el **base** [Flit.Gateway/appsettings.json](../services/core-api/src/Flit.Gateway/appsettings.json)
   (`core-api:NNNN` / `python-ml:NNNN`) y, según entorno, los overrides
   `appsettings.Development.json` (local) y/o las variables `ReverseProxy__...__Address`
   del compose.
5. Validar: `docker compose -f docker-compose.prod.yml config`.

> **Pipeline:** el CD [.github/workflows/cd.yml](../.github/workflows/cd.yml)
> construye y publica los tres servicios (`build-core-api`, `build-frontend`,
> `build-python-ml`) y `deploy-to-vps` depende de los tres. Los nombres de imagen
> están unificados a `flitsas/flitdev/*` (sin guion) en el CD y en el compose, así
> que el `pull` del VPS coincide con lo que publica el pipeline.
