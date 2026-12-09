# RabbitMQ: el bus de eventos de FLIT

[ADR-0064](../../docs/decisions/ADR-0064-datos-separados-eventos-y-reportes.md) y contrato de plataforma §7: un
contenedor por ambiente (hasta k3s), virtual host `flit`, un usuario por servicio. HU #13349.

| Pieza | Dónde |
|---|---|
| Contenedor `rabbitmq` (perfil `bus`), volumen `rabbitmq-datos` | `docker-compose.prod.yml` |
| Virtual host y exchanges de los productores (`flit.<productor>`, topic, durables) | `definitions.json`, se carga al arrancar |
| Colas que no pueden esperar a su consumidor y la política `dlq-7d` (ADR-0075) | `definitions.json` |
| Usuario por servicio con permisos mínimos | `usuario-de-servicio.sh` |
| Mensajes que viajan | `contracts/asyncapi/` |

## Encenderlo (una vez por ambiente)

1. En el `.env`: `RABBITMQ_ADMIN_USER` y `RABBITMQ_ADMIN_PASSWORD` (administrador del broker, solo para operar).
2. Sumar `bus` a `COMPOSE_PROFILES` y desplegar. La consola de administración queda en
   `127.0.0.1:${RABBITMQ_MGMT_PORT}` (por túnel SSH; no se publica).
3. Un usuario por servicio que use el bus, con su clave en el `.env`:

   ```bash
   CLAVE="$(openssl rand -base64 32)"
   deploy/rabbitmq/usuario-de-servicio.sh consultas "$CLAVE"
   # RABBITMQ_URL_CONSULTAS=amqp://consultas:$CLAVE@rabbitmq:5672/flit
   ```

   Servicios y su exchange: `tramites` (core-api, `flit.tramites`), `plataforma` (core-identity, `flit.plataforma`),
   `consultas` (core-consultas), `notificaciones` (core-notificaciones), `diagnostico` (core-diagnostico, HU #13734), `iruc` (core-iruc, Épica #14780; destino `notificaciones` para los avisos de cupo).
   El script rechaza los nombres reservados `flit` (su patrón propio abarcaría todos los `flit.*`) y `guest` (usuario
   por defecto del broker), como servicio y como destino de trabajos.

## Permisos

Cada usuario escribe y declara solo en `flit.<servicio>` y en lo suyo (`<servicio>.*`: sus colas, sus colas de
reintento y su exchange `<cola>.reintentos`), y lee cualquier `flit.*` (para atar sus colas a los eventos que consume)
y solo sus colas. Publicar en el exchange de otro servicio o leer sus colas lo rechaza el broker (`ACCESS_REFUSED`).
Ningún servicio necesita escribir en el exchange por defecto: los reintentos van por `<cola>.reintentos`.

**Trabajos (HU #13354).** Un servicio que le deja trabajos a otro (p. ej. correos a Notificaciones) necesita escribir
en el exchange de ese otro. Se le da con un tercer argumento, sin tocar configure ni read:
`deploy/rabbitmq/usuario-de-servicio.sh tramites "$CLAVE" notificaciones`. Hoy lo necesitan `tramites` (core-api) y
`plataforma` (core-identity), con destino `notificaciones`, y `diagnostico` (core-diagnostico), con destino `consultas`
(trabajos de consulta, ADR-0075). `consultas` no necesita destino: devuelve los resultados en su propio exchange.

## Un exchange nuevo

Un productor nuevo se agrega a `definitions.json` (los consumidores no pueden crear el exchange de otro) y se recarga:
`docker compose -f docker-compose.prod.yml exec rabbitmq rabbitmqctl import_definitions /etc/rabbitmq/definitions.json`.

## Colas declaradas por adelantado (ADR-0075)

Una cola la crea el SDK cuando arranca su consumidor, y un mensaje publicado en un exchange topic sin cola atada se
descarta. Cuando el productor puede publicar antes de que el consumidor haya arrancado alguna vez, la cola y su binding
van en `definitions.json` con los **mismos argumentos** que declara el SDK: ninguno en la cola principal ni en la
`.dlq`. Si no coinciden, el consumidor falla al arrancar con `PRECONDITION_FAILED`. Las `.retry.<n>` y el exchange
`<cola>.reintentos` los sigue declarando el consumidor, porque sus esperas son configuración del servicio.
`diagnostico.consultas-resultados` usa `.espera.<n>` en lugar de `.retry.<n>` (HU #14752): todas con un TTL fijo de 15 s y tantas como pida su backoff (24 por defecto).

| Cola | Dueño | Atada a `flit.consultas` con |
|---|---|---|
| `consultas.diagnostico` | core-consultas | `consultas.diagnostico.*` |
| `consultas.diagnostico-express` | core-consultas | `consultas.diagnostico-express.*` |
| `consultas.diagnostico-impuesto` | core-consultas | `consultas.diagnostico-impuesto.*` |
| `consultas.diagnostico-impuesto-express` | core-consultas | `consultas.diagnostico-impuesto-express.*` |
| `consultas.diagnostico-runt` | core-consultas | `consultas.diagnostico-runt.*` |
| `diagnostico.consultas-resultados` | core-diagnostico | `consultas.resultado.diagnostico` |

**RUNT de los lotes (enmienda Q-RUNT de ADR-0075).** `consultas.diagnostico-runt` recibe el RUNT de vehículo de los
lotes (`consultas.diagnostico-runt.runt`), para que la espera del limitador de Intempo no ocupe los espacios de
`consultas.diagnostico`. Lleva placa o VIN, igual que antes en la cola del lote: su política `ttl-consultas-diagnostico-runt`
pone 24 h con DLX a su `.dlq`, y esa `.dlq` entra en `dlq-7d`. **Antes de desplegar** core-diagnostico con este cambio,
recargar las definiciones en cada ambiente (el broker solo las lee al arrancar):
`docker compose -f docker-compose.prod.yml exec rabbitmq rabbitmqctl import_definitions /etc/rabbitmq/definitions.json`.
Orden: definiciones, core-diagnostico, core-consultas. Con la cola ya declarada, los RUNT esperan en ella hasta que
core-consultas ponga su consumidor; Diagnóstico va antes que core-consultas porque tiene que conocer los códigos nuevos
del impuesto. Si Diagnóstico publica antes de que exista la cola, el broker descarta el trabajo y la celda solo cierra
al vencer el TTL del reconciliador (24 h). Verificación por ambiente:
`rabbitmqctl list_queues -p flit name policy | grep diagnostico-runt` debe mostrar `ttl-consultas-diagnostico-runt`.

**Retención (U1 de ADR-0075, Ley 1581).** La política `dlq-7d` (prioridad 10) pone `message-ttl` de 7 días
(604800000 ms) en las `.dlq` de las colas de la tabla anterior, que llevan placa, VIN y documentos en claro. RabbitMQ aplica **una
sola** política por cola, la de mayor prioridad: una política nueva cuyo patrón alcance estas `.dlq` tiene que repetir
el `message-ttl` o tener menor prioridad. Comprobar:
`rabbitmqctl list_queues -p flit name policy effective_policy_definition | grep dlq`.

## Alerta de mensajes muertos (HU #13352)

Un evento que falla en sus tres reintentos (10 s, 1 min, 10 min) termina en `<cola>.dlq` y suma a la métrica
`flit.messaging.dead_lettered`. Además, `alerta-dlq.sh` revisa las colas `.dlq` cada 5 minutos y avisa al webhook de
operaciones (el mismo `OPS_ALERT_WEBHOOK_URL` de la alerta de certificados) con la cola y la cantidad cuando llegan
mensajes nuevos. Instalación en el VPS:

```bash
sudo mkdir -p /etc/flit-rabbitmq
printf 'OPS_ALERT_WEBHOOK_URL=%s\nFLIT_AMBIENTE=%s\n' "<webhook>" "DEV" | sudo tee /etc/flit-rabbitmq/env >/dev/null
sudo cp deploy/rabbitmq/systemd/flit-rabbitmq-dlq.service.example /etc/systemd/system/flit-rabbitmq-dlq.service
sudo cp deploy/rabbitmq/systemd/flit-rabbitmq-dlq.timer.example /etc/systemd/system/flit-rabbitmq-dlq.timer
sudo systemctl daemon-reload && sudo systemctl enable --now flit-rabbitmq-dlq.timer
```

Ajustar `WorkingDirectory` del servicio a la carpeta del repo en el VPS. Después de revisar y reprocesar (o descartar)
los mensajes de una `.dlq`, la siguiente llegada vuelve a avisar.
