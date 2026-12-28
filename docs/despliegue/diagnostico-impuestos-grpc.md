# Dirección gRPC de Diagnóstico hacia Impuestos

HU #14959. La administración de contactos de impuesto de Diagnóstico no guarda los contactos en su propia base: el BFF
de `core-diagnostico` llama por gRPC a `flit.impuestos.v1.ImpuestosService` en `core-impuestos`.

La clave del contenedor es `Diagnostico__Impuestos__Address` (en configuración .NET, `Diagnostico:Impuestos:Address`).

## Qué hay que configurar

No hace falta una variable nueva en el `.env` ni un secreto nuevo.

En `docker-compose.prod.yml` la dirección va fija, con el mismo patrón que `Diagnostico__Tramites__Address`:

```yaml
Diagnostico__Impuestos__Address: http://core-impuestos:${CORE_IMPUESTOS_GRPC_PORT:-8089}
```

`CORE_IMPUESTOS_GRPC_PORT` ya existe (default `8089`) y es el mismo puerto en el que `core-impuestos` escucha gRPC
(`Servicio__GrpcPort`). No es el puerto REST (`CORE_IMPUESTOS_PORT`, default `4033`). El tráfico es h2c dentro de la
red; la URL es `http`, no `https`, y el puerto no se publica al host.

Si esa clave llega vacía, Diagnóstico no registra el cliente y la pantalla de contactos responde **503**
`IMPUESTOS_NO_DISPONIBLE`. Lo mismo ocurre si el host no resuelve o `core-impuestos` no está escuchando.

## Compose manual (VPS)

1. No agregar nada al `.env` para esta dirección. Solo cambiar `CORE_IMPUESTOS_GRPC_PORT` si el puerto gRPC de
   `core-impuestos` deja de ser `8089`; hay que cambiarlo en los dos servicios, porque los dos leen la misma variable.
2. El perfil `impuestos` tiene que estar encendido junto con `diagnostico` (`COMPOSE_PROFILES`). Sin ese perfil el
   contenedor `core-impuestos` no existe y el nombre no resuelve en la red de Compose.
3. Desplegar la imagen de `core-diagnostico` que ya trae esta línea y reiniciar ese contenedor.
4. El secreto `SVC_DIAGNOSTICO_CLIENT_SECRET` no cambia: es el que ya comparten core-api / core-identity y
   `core-diagnostico`. El token sale con el scope `platform.impuestos` (audiencia `impuestos`). Ese scope ya está en
   el registro de `svc-diagnostico` del código de `develop` (`services/core-api/src/Flit.Api/appsettings.json`).
   Hay que redesplegar `core-api` solo si la imagen que corre en el ambiente es anterior a ese registro.

Una empresa con Diagnóstico y sin el producto Impuestos puede administrar estos contactos. El proceso
`core-impuestos` sí tiene que estar arriba, porque los contactos viven ahí. No hace falta que esa empresa tenga
habilitado el producto Impuestos.

## GitOps (DEV, QA y PDN)

El cambio del compose no llega solo. DEV, QA y PDN despliegan por Argo CD desde `flit-gitops`; el compose es la
referencia. El CD avisa «Revisar config de &lt;ambiente&gt;» cuando cambia `docker-compose.prod.yml` y no copia la clave.

En `flit-gitops/services/flit2-<dev|qa|pdn>/configmaps.yaml`, en el contenedor de `core-diagnostico`:

```yaml
Diagnostico__Impuestos__Address: http://core-impuestos:8089
```

Ese host es el Service de `core-impuestos` dentro del namespace del ambiente, puerto gRPC `8089`. Si el Service de
ese ambiente tiene otro nombre o el puerto gRPC no es `8089`, usar esos valores. No usar el puerto REST
(`4033` / `5033` / `6033`).

Después hay que reiniciar el pod de `core-diagnostico` (`kubectl rollout restart` o el `flit/config-rev` del
ambiente). Un ConfigMap nuevo no reinicia el pod por sí solo.

`core-impuestos` tiene que estar desplegado y con réplicas en ese namespace. No hay ruta nueva en el gateway: el
frontend habla con la API de Diagnóstico y es el BFF el que llama a Impuestos.

No va en `sealed-secrets.yaml`. No hay cola ni base nueva para esta clave.

## Plazos, opcionales

No están en el compose. Los defaults alcanzan:

| Clave | Default | Rango |
|---|---|---|
| `Diagnostico__Impuestos__PlazoRpcSegundos` | 10 | 1–60 |
| `Diagnostico__Impuestos__PlazoResolucionSegundos` | 2 | 1–30 |

## Qué no es esta clave

- `DIAGNOSTICO_IMPUESTO_DISPONIBLE` (`Diagnostico__Fuentes__ImpuestoDisponible`) enciende la **fuente** de consulta del
  impuesto en el tablero. No administra contactos.
- `IMPUESTOS_SVC_*` configura el producto Impuestos contra el API externo de liquidación. No es la dirección entre
  Diagnóstico e Impuestos.

El catálogo de variables está en [variables-de-entorno.md](variables-de-entorno.md). El handoff de Diagnóstico está
en [handoff-vps-diagnostico.md](../suite/handoff-vps-diagnostico.md).
