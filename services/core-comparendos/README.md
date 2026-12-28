# core-comparendos — Gestión de Comparendos

API de **Comparendos** (GDC V2) en la FLIT Suite, producto `comparendos` del contrato de plataforma v1. Nació de la
plantilla de servicio (`services/core-plantilla`) y sigue [servicio-nuevo.md](../../docs/suite/servicio-nuevo.md).
Seguimiento en ADO: Epics #12878 a #12984 y #13029 (proyecto FLIT - GESTION COMPARENDOS).

| | Local / DEV | QA | PDN |
|---|---|---|---|
| REST (interno, detrás del gateway en `/api/v1/comparendos/*`) | 4028 | 5028 | 6028 |
| gRPC (interno) | 8086 | 8086 | 8086 |
| Su app web (`frontend-comparendos`) | 4023 | 5023 | 6023 |

## Estructura

| Proyecto | Qué tiene |
|---|---|
| `Flit.Comparendos.Domain` | Reglas puras, sin base ni red: festivos y días hábiles, motor de plazos y descuentos, normalización de NIT, placa y número de comparendo, enumeraciones del modelo. |
| `Flit.Comparendos.Api` | Endpoints, persistencia (esquema `comparendos`, EF con nombres en snake_case), módulos, trabajos programados e integraciones. |
| `Flit.Comparendos.Grpc.Contracts` | Contrato `flit.comparendos.v1` (`contracts/proto/flit/comparendos/v1`). |

## Cómo decide

La fuente de verdad funcional es la especificación GDC V2. Ante una contradicción entre documentos manda lo que
respondió producto en el Excel «Preguntas pendientes GDC»; si una pregunta quedó sin respuesta, su propuesta de
desarrollo. Las reglas en el código citan su origen (por ejemplo `[Excel C9]` o `RN-074`).

## Autenticación y permisos

- Usuarios: token del producto (`aud=comparendos`) que emite el hub. La empresa sale del claim `tenant_id`; nunca de
  una cabecera. Los permisos `comparendos.*` los registra el servicio al arrancar con su manifiesto (cliente de
  servicio `svc-comparendos`, scope `platform.manifest`).
- El SuperAdmin ve todas las empresas y configura lo global, pero no opera comparendos de una empresa [Excel S2].
- Las capacidades contratadas por empresa (DP, contraventor, OCR, reportes) se validan en cada endpoint [Excel S1].

## Correr en local

```bash
cd services/core-comparendos
ConnectionStrings__Servicio="Host=127.0.0.1;Port=5432;Database=flit_comparendos;Username=$USER" \
Platform__Auth__JwksUri=http://127.0.0.1:4003/.well-known/jwks.json \
Platform__Auth__Issuers__0=http://127.0.0.1:4022/ \
Platform__ServiceClient__TokenEndpoint=http://127.0.0.1:4003/connect/token \
Platform__ServiceClient__ClientSecret=<secreto de svc-comparendos> \
Platform__Messaging__ConnectionString=amqp://comparendos:<clave>@127.0.0.1:5672/flit \
Comparendos__Plataforma__GatewayUrl=http://127.0.0.1:4002 \
Servicio__GrpcPort=8086 ASPNETCORE_URLS=http://127.0.0.1:4028 \
dotnet run --project src/Flit.Comparendos.Api
```

core-api necesita `Suite__Hosts__Overrides__comparendos=http://127.0.0.1:4023` y el secreto
`Suite__Oidc__ServiceClients__svc-comparendos__Secret`. Sin file-manager (`FILE_MANAGER_BASE_URL` vacío) los archivos
quedan en la tabla `archivo_local`.

## Buzón de respuestas de los organismos (Épica #14915)

El trabajo `LecturaBuzonDp` lee cada 10 minutos el buzón al que responden los organismos, **solo lectura** (permiso de
aplicación `Mail.Read`, idealmente restringido a ese buzón): nunca borra, mueve ni marca correos. Las claves van por
variables de entorno; **en el repositorio quedan vacías** y nadie las copia en chats, tickets ni logs.

| Variable | Valor | Notas |
|---|---|---|
| `Comparendos__Organismos__CorreosReales` | `true` **solo en PDN** | Vacío o `false` = las semillas no ponen los correos reales de las secretarías de tránsito; en DEV y QA el catálogo lleva el correo de quien prueba. |
| `Comparendos__Buzon__Buzon` | dirección del buzón | Vacío = no se conecta. En todos los ambientes: `tramitesvehiculos@flitsas.com`. |
| `Comparendos__Buzon__Produccion` | `true` solo en PDN | Lee el buzón sin restricción. |
| `Comparendos__Buzon__SoloRemitentes__0..n` | direcciones exactas de los probadores | **QA/DEV:** `samuel.cardenas@flitsas.com`. Solo se procesan sus correos; lo demás es ruido (no se guarda, no se baja, no se lee ni enseña nada). Valen como del organismo solo si son exactamente un buzón de destino del DP (en QA, el correo de radicación del organismo de prueba). PDN: vacío. |
| `Comparendos__Buzon__TenantId` | id del directorio | |
| `Comparendos__Buzon__ClientId` | id de la aplicación | La misma app que ya usa monitoringhub, o una propia. |
| `Comparendos__Buzon__ClientSecret` | secreto de la app | **O** certificado: |
| `Comparendos__Buzon__CertificadoBase64` / `Comparendos__Buzon__CertificadoClave` | PFX en base64 y su clave | Alternativa al secreto (preferida). |
| `Comparendos__Buzon__DiasIniciales` | `7` | Ventana de la primera lectura (sin cursor). |
| `Comparendos__Buzon__Asociacion__Rastreadores__0` | (opcional) | Rastreadores de clics extra, aceptados solo como salto intermedio de un enlace de PDF. Se suman a `awstrack.me`, que va por defecto. |
| `Comparendos__Ocr__ApiKey` | llave del lector | Sin llave: se asocia solo con asunto y cuerpo (en local, lectura simulada). |

Con `tramitesvehiculos@` y **ni** `Produccion=true` **ni** `SoloRemitentes`, el buzón queda «no conectado» con un aviso en el
log. En PDN `flitsas.com` sigue siendo ruido: una respuesta de prueba nunca entra.

**Qué se lee:** todas las carpetas del buzón (reglas o personas mueven correo fuera de la bandeja de entrada) menos
Enviados, Borradores, Elementos eliminados, Correo no deseado y Bandeja de salida, y sus subcarpetas; se identifican por su
nombre conocido en la API, no por el texto. Se listan las carpetas y se consultan por fecha de recibido SOLO las que se leen
(el correo no deseado, miles al mes, no se recorre), con una marca de tiempo como cursor (`buzon_estado.cursor`, JSON
`{"desde"}`) y un solape de `Comparendos__Buzon__SolapeMinutos` (60); lo repetido lo descarta el Message-ID. Ruido por defecto (no se guarda ni se lee): `flitsas.com`, los trámites de V1 y los
avisos de fotomulta a conductores de `tramitesvehiculos@rentingcolombia.com` (y sus plantillas de asunto).

Sin credenciales o sin dirección: en local (simulación) se leen las muestras anonimizadas de `Modulos/Buzon/Muestras`; en
DEV/QA/PDN el buzón queda «no conectado» y la pantalla lo dice.

### Ensayo contra el buzón real (no escribe nada)

Antes de encender el trabajo en un ambiente, se puede ver qué haría con los correos reales:

```bash
cd services/core-comparendos
ConnectionStrings__Servicio="Host=127.0.0.1;Port=5432;Database=<base con los DP>;Username=$USER" \
Comparendos__Buzon__Buzon=<buzón> Comparendos__Buzon__TenantId=<…> Comparendos__Buzon__ClientId=<…> Comparendos__Buzon__ClientSecret=<…> \
dotnet run --project src/Flit.Comparendos.Api -- ensayo-buzon --dias 7 --max 300 --salida ./ensayo-buzon
```

Consumo de IA: el reporte y la consola dicen cuántas lecturas de IA hizo, cuántos correos llegaron a la lectura y cuánto
tardó; `--max-lecturas-ia` (50 por defecto) es un tope duro: al llegar, lo que falta se evalúa solo con el texto y el reporte
lo dice; `--sin-pdf` no llama al lector (ensayo barato: clasificación, ruido y pistas del texto). Sin enlaces por defecto (`--con-enlaces` los pide; cuentan como clic en el rastreador de quien envió). Si una carpeta falla a
mitad, el reporte lo dice con un diagnóstico sin datos (ruta saneada y código HTTP) y la marca no pasa de ella. Con
`--perfil-no-deseado` agrega el perfil del correo no deseado de la ventana (solo remitente y fecha: total, 20 dominios
más frecuentes, cuántos de `.gov.co` y cuántos de dominios de organismos conocidos; sin direcciones ni asuntos) para decidir
si esa carpeta se debe leer. La tabla de carpetas muestra, en las excluidas, el total de la carpeta.

Lee los últimos N días (solo GET), clasifica, filtra el ruido, verifica el remitente (DMARC), baja los adjuntos y los PDF
por enlace **a memoria**, los lee (si hay `Comparendos__Ocr__ApiKey`) y corre la cascada de asociación en modo «qué haría».
Todo dentro de una transacción de solo lectura que se revierte: no guarda correos, archivos, dominios ni el cursor, y la
lectura del adjunto no se anota en el consumo. Deja `ensayo-buzon-AAAAMMDD-HHMM.json` y `.md` con, por correo:
clasificación, ruido, DMARC, pistas que coincidieron, candidatos, decisión con motivo y sentido sugerido. Sin cuerpos
completos: extractos recortados, documentos y números largos enmascarados (4 últimos dígitos) y correos gratuitos con la
parte local oculta. Sin credenciales usa las muestras. Los candidatos salen de la base de `ConnectionStrings__Servicio`.
El reporte sigue siendo información de organismos y ciudadanos: no se sube a tickets ni chats.

Efectos hacia afuera (los únicos): las lecturas GET al buzón, los GET a los enlaces de descarga del cuerpo (un rastreador
lo cuenta como clic; `--sin-enlaces` los evita) y la lectura de los PDF con la llave configurada. Contra el buzón de
producción (`tramitesvehiculos@flitsas.com`) el comando se niega salvo que se agregue `--produccion` (todo el buzón) o
haya `Comparendos__Buzon__SoloRemitentes__0` (solo esos remitentes, el mismo filtro de QA/DEV).

### PDF por enlace y servidor de descarga aprendido

Si el correo no trae PDF y el cuerpo trae un enlace https, se baja solo si termina en un dominio del organismo o en un
**servidor de descarga aprendido** para él (`organismo_transito_dominio.origen = 'DESCARGA'`, host exacto). Un rastreador
de clics (`Rastreadores`) solo vale como salto intermedio. Si el enlace termina en un servidor desconocido no se pide: el
correo queda para el superadmin, y al **asignarlo a mano** ese servidor se aprende (con auditoría) y el PDF se baja ahí
mismo. Si el remitente no es del organismo del DP ni un *.gov.co verificado, hace falta la casilla «Confiar en este dominio»
(`aprenderDominio: true`); con DMARC fallido, rastreadores o servicios generales (Drive, Dropbox, acortadores…) nunca. Desasociar el correo lo olvida. Un servidor de descarga nunca cuenta como dominio de remitente.

## Pruebas

`dotnet test Flit.Comparendos.slnx`. Las de API usan el Postgres de `ConnectionStrings__Core` con una base efímera por
clase y tokens firmados con una llave propia; sin Postgres se omiten en local y fallan en CI.
