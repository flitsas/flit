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
   `consultas` (core-consultas), `notificaciones` (core-notificaciones), `diagnostico` (core-diagnostico, HU #13734),
   `impuestos` (core-impuestos, HU #14694), `iruc` (core-iruc, Épica #14780; destino `notificaciones` para los avisos de cupo).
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

**Impuestos (HU #14694, gate G-8).** `deploy/rabbitmq/usuario-de-servicio.sh impuestos "$CLAVE" notificaciones` (correo
«Lote terminado»). Su patrón propio `^(flit\.impuestos|impuestos\..*)$` ya cubre configurar, escribir y leer sus colas
(`impuestos.plataforma`, `impuestos.credenciales`, `impuestos.liquidaciones`, `impuestos.recibos`), sus `.retry.<n>`, sus
`.dlq` y sus exchanges `<cola>.reintentos`. Además, core-api y core-identity le dejan trabajos en `flit.impuestos`: a
`tramites` y `plataforma` se les suma `impuestos` como destino (`... tramites "$CLAVE" notificaciones,impuestos` y
`... plataforma "$CLAVE" notificaciones,impuestos`). Correr el script otra vez **cambia la clave**: hacerlo con la
clave nueva en el `.env` del ambiente, o sumar `|flit\.impuestos` a mano con `set_permissions` leyendo antes
`list_user_permissions` (runbook siguiente).

### Runbook MEN-10: sumar `flit.impuestos` a `tramites` y `plataforma` sin cambiar la clave

Es el paso de broker del gate **G-8** y va **antes** de desplegar core-api y core-identity con Impuestos: sin él, encender
o reintentar Impuestos falla al publicar en `flit.impuestos` (`ACCESS_REFUSED`) y el trabajo queda pendiente en la outbox
del host. Solo cambia el permiso de **escritura**; configurar y leer quedan como estaban.

1. Leer los permisos actuales y anotar `configure`, `write` y `read` de cada usuario:

   ```bash
   C="docker compose -f docker-compose.prod.yml exec -T rabbitmq rabbitmqctl"
   $C list_user_permissions tramites
   $C list_user_permissions plataforma
   ```

   Creados con el script de este directorio, `write` vale `^(flit\.tramites|flit\.notificaciones|tramites\..*)$` y
   `^(flit\.plataforma|flit\.notificaciones|plataforma\..*)$`.

2. Sumar `|flit\.impuestos` a los exchanges de `write`, repitiendo `configure` y `read` tal cual salieron en el paso 1
   (`set_permissions` reemplaza los tres). Con los valores del script:

   ```bash
   $C set_permissions -p flit tramites \
     '^(flit\.tramites|tramites\..*)$' \
     '^(flit\.tramites|flit\.notificaciones|flit\.impuestos|tramites\..*)$' \
     '^(flit\..*|tramites\..*)$'
   $C set_permissions -p flit plataforma \
     '^(flit\.plataforma|plataforma\..*)$' \
     '^(flit\.plataforma|flit\.notificaciones|flit\.impuestos|plataforma\..*)$' \
     '^(flit\..*|plataforma\..*)$'
   ```

   Si el paso 1 mostró otros valores (otro destino de trabajos ya sumado), se conservan y solo se agrega
   `|flit\.impuestos`.

3. Verificar los permisos: `$C list_user_permissions tramites` y `$C list_user_permissions plataforma`;
   el `write` de los dos incluye `flit\.impuestos`.

4. Publicación de prueba con cada usuario. Los usuarios de servicio no tienen etiqueta de administración, así que se le
   pone `management` solo mientras dura la prueba y al final se le dejan **las etiquetas que tenía**. `set_user_tags`
   reemplaza la lista entera (sin argumentos las borra todas), así que primero se anotan las actuales. La clave es la de
   `RABBITMQ_URL_TRAMITES` / `RABBITMQ_URL_PLATAFORMA` del `.env` del ambiente; `curl -u tramites` la pide por teclado y
   no queda en el historial de la shell. La llave `impuestos.prueba.permiso` no está atada a ninguna cola, así que el
   mensaje se descarta y no lo consume nadie.

   ```bash
   $C list_users
   # Anotar la columna tags de tramites, p. ej. [] o [monitoring]: son las <etiquetas previas> de abajo.
   $C set_user_tags tramites <etiquetas previas> management
   curl -s -u tramites -H 'content-type: application/json'      -d '{"properties":{},"routing_key":"impuestos.prueba.permiso","payload":"prueba MEN-10","payload_encoding":"string"}'      "http://127.0.0.1:${RABBITMQ_MGMT_PORT}/api/exchanges/flit/flit.impuestos/publish"
   # curl pide la clave (Enter host password for user 'tramites').
   # Esperado: {"routed":false}. Un 401 o ACCESS_REFUSED indica que falta el permiso.
   $C set_user_tags tramites <etiquetas previas>
   # Si tramites no tenía etiquetas ([]), este último comando va sin argumentos: así vuelve a su estado original.
   ```

   Para una corrida sin teclado (un script), la clave va en un archivo `netrc` con permisos `600` fuera del repo y se
   usa `curl --netrc-file <ruta>` en vez de `-u`; el archivo se borra al terminar.

   Repetir con `plataforma`. Al terminar, `$C list_users` debe mostrar en los dos las mismas etiquetas que al principio
   (sin `management` si no la tenían).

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

Impuestos (HU #14694): `flit.impuestos` va en los exchanges porque core-api y core-identity lo comprueban en modo
pasivo al publicar y core-impuestos puede no haber arrancado nunca (perfil apagado). Sus colas van por adelantado,
sin argumentos, para que no se pierda un mensaje publicado antes del primer arranque del consumidor. Los mensajes solo
llevan identificadores (sin PII), así que no entran en `dlq-7d` ni tienen política de TTL.

| Cola | Dueño | Atada a `flit.impuestos` con |
|---|---|---|
| `impuestos.plataforma` | core-impuestos | `impuestos.producto.cambiado`, `impuestos.aprovisionamiento.reintentar` |
| `impuestos.credenciales` | core-impuestos | `impuestos.credencial.propagar`, `impuestos.secreto.refrescar` |
| `impuestos.liquidaciones` | core-impuestos | `impuestos.liquidacion.solicitada` |
| `impuestos.recibos` | core-impuestos | `impuestos.recibos.descargar` |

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
