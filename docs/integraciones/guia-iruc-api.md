# Guía de consulta de IRUC por API

Épica #14780 (IRUC). Esta guía describe cómo un sistema externo consulta un servicio de IRUC con un **cliente de API** de
una compañía que tiene IRUC habilitado. La misma información aparece en la pantalla **Integración API** (botón «Cómo
integrar») y, por servicio, en **Catálogo de servicios** (acción «Cómo consultarlo por API»).

> No usar `guia-integracion-clientes.md`: esa describe la integración de Trámites (`X-API-Key`), no esta.

## Datos que necesitas

| Dato | De dónde sale |
|---|---|
| Dirección de la API (`URL_API`) | La API externa de FLIT del ambiente (DEV, QA o producción). En el front es la variable `NEXT_PUBLIC_IRUC_API_EXTERNA_URL`. |
| `clientId` y `clientSecret` | Pantalla **Integración API**: crea el cliente de API. El secreto se muestra **una sola vez**. |
| Código del servicio (`SERVICIO`) | Pantalla **Catálogo de servicios**: el código del servicio que quieres consultar. |

## Paso 1: obtener el token de acceso

```
POST {URL_API}/api/v1/external/auth/token
Content-Type: application/json

{"clientId": "TU_IDENTIFICADOR", "clientSecret": "TU_SECRETO"}
```

Respuesta:

```json
{"accessToken": "...", "tokenType": "Bearer", "expiresIn": 1800, "scope": "external.iruc.consultas"}
```

- Los campos van en **camelCase**. Con snake_case el servidor responde 500.
- El token de acceso vence a los `expiresIn` segundos. Solicita uno nuevo cuando venza.

## Paso 2: consultar el servicio

```
POST {URL_API}/api/v1/external/iruc/consultas/{SERVICIO}
Authorization: Bearer {accessToken}
Content-Type: application/json

{"dato": "ABC123"}
```

- `dato` es el valor a consultar (por ejemplo, una placa).
- Cada consulta exitosa descuenta cupo de la compañía y queda en el historial de IRUC como **«Integración (API)»**.

Respuesta 200:

```json
{"mensaje": "...", "cupoRestante": 42, "datos": { }}
```

## Servicios habilitados: cómo consultar cada uno

Cada servicio que la compañía tiene habilitado (estado **Activa** o **Por agotarse**) se consulta con su propio código en la
ruta. La guía de cada servicio está en la pantalla **Integración API**, en la sección «Servicios habilitados para esta
compañía» (acción «Cómo consultarlo por API»), y en **Catálogo de servicios** (misma acción por servicio). Cada una muestra:

- **Qué envías:** la ruta con el código del servicio y el valor de `dato`, con el nombre del campo que pide ese servicio
  (p. ej. «Placa» o «Cédula del conductor»).
- **Qué recibes:** los campos de `datos` con los nombres que IRUC muestra para ese servicio. Si el servicio no define campos,
  `datos` trae la respuesta completa del proveedor.
- **Ejemplos** en curl y JavaScript con la configuración real del servicio.

En la respuesta, `datos` llega como **texto JSON**: conviértelo con `JSON.parse`.

Documentación de cada servicio del catálogo (ruta, qué va en `dato`, campos de respuesta y ejemplos):
[docs/integraciones/servicios/README.md](servicios/README.md). Se regenera con
`services/core-iruc/scripts/generar-docs-servicios.mjs` cuando cambia el catálogo.

Servicios sin habilitar o pausados no aparecen en esa sección y responden 404 o 409 si se consultan.

## Respuestas de error

| Código | Qué significa | Qué hacer |
|---|---|---|
| 400 | Falta `dato` o el cuerpo no es JSON válido. | Corrige la petición. |
| 401 | El token de acceso venció o no es válido. | Solicita uno nuevo. |
| 403 | El token de acceso no está asociado a una compañía. | Revisa el cliente de API. |
| 404 | El servicio no está habilitado para la compañía. | Pide que lo habiliten en IRUC. |
| 409 `sin_credencial` | El proveedor del servicio no tiene credencial configurada. | Avisa a IRUC. |
| 409 `cupo_agotado` | La compañía no tiene cupo para este servicio. | Recarga el cupo. |
| 502 | El proveedor falló. No se descuenta cupo. | Puedes reintentar. |

## Ejemplo con curl

```bash
# 1. Obtener el token de acceso
curl -X POST "{URL_API}/api/v1/external/auth/token" \
  -H "Content-Type: application/json" \
  -d '{"clientId": "TU_IDENTIFICADOR", "clientSecret": "TU_SECRETO"}'

# 2. Consultar con el accessToken del paso 1
curl -X POST "{URL_API}/api/v1/external/iruc/consultas/{SERVICIO}" \
  -H "Authorization: Bearer $ACCESS_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"dato": "ABC123"}'
```

## Notas para quien integra

- No llames a estas rutas a través del portal de IRUC: su proxy reemplaza el encabezado `Authorization` con la sesión
  del portal y responde 401. Llama directo a la API externa.
- Guarda el secreto en el sistema que consulta, nunca en el navegador ni en el repositorio. Si se filtra, genera uno
  nuevo desde **Integración API**; el anterior deja de funcionar.

## Estado

- Probado en local: la consulta por API está implementada en core-api y core-iruc. La validación de extremo a extremo
  (token de acceso, consulta 200, descuento de cupo e historial «Integración (API)») sigue pendiente.
