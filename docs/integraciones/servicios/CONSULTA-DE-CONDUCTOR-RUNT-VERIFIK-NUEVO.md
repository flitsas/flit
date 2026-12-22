# Consulta de conductor RUNT Verifik (nuevo)

> Código: `CONSULTA-DE-CONDUCTOR-RUNT-VERIFIK-NUEVO` · Categoría: Consulta de conductor · Generado desde el catálogo de IRUC. No editar a mano:
> regenera con `services/core-iruc/scripts/generar-docs-servicios.mjs`.

Guía general de autenticación y errores: [guia-iruc-api.md](../guia-iruc-api.md).

## Qué envías

- **Ruta:** `POST {URL_API}/api/v1/external/iruc/consultas/CONSULTA-DE-CONDUCTOR-RUNT-VERIFIK-NUEVO`
- **Autorización:** `Authorization: Bearer {accessToken}` (el token se obtiene en `/api/v1/external/auth/token`).
- **Cuerpo:**

```json
{"dato": "VALOR_A_CONSULTAR"}
```

- **Qué va en `dato`:** Cédula del conductor.
- **Lo completa FLIT (no lo envías):** `documentType` = `CC`.

## Qué recibes

La respuesta 200 es `{"mensaje": "...", "cupoRestante": N, "datos": "..."}`. En `datos` viene **texto JSON**: conviértelo con `JSON.parse`.

Este servicio no define campos: `datos` trae la respuesta completa del proveedor.

## Ejemplo con curl

```bash
# 1. Obtener el token de acceso
curl -X POST "{URL_API}/api/v1/external/auth/token" \
  -H "Content-Type: application/json" \
  -d '{"clientId": "TU_IDENTIFICADOR", "clientSecret": "TU_SECRETO"}'

# 2. Consultar con el accessToken del paso 1
curl -X POST "{URL_API}/api/v1/external/iruc/consultas/CONSULTA-DE-CONDUCTOR-RUNT-VERIFIK-NUEVO" \
  -H "Authorization: Bearer $ACCESS_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"dato": "VALOR_A_CONSULTAR"}'
```

## Ejemplo con JavaScript

```js
const respuestaToken = await fetch("{URL_API}/api/v1/external/auth/token", {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ clientId: "TU_IDENTIFICADOR", clientSecret: "TU_SECRETO" }),
}).then((r) => r.json());

const r = await fetch("{URL_API}/api/v1/external/iruc/consultas/CONSULTA-DE-CONDUCTOR-RUNT-VERIFIK-NUEVO", {
  method: "POST",
  headers: { Authorization: `Bearer ${respuestaToken.accessToken}`, "Content-Type": "application/json" },
  body: JSON.stringify({ dato: "VALOR_A_CONSULTAR" }),
});
const { mensaje, cupoRestante, datos } = await r.json();
const detalle = JSON.parse(datos);
```

## Errores

| Código | Significado |
| --- | --- |
| 400 | Falta `dato` o el cuerpo no es JSON válido. |
| 401 | El token de acceso venció o no es válido. |
| 403 | El token de acceso no está asociado a una compañía. |
| 404 | El servicio no está habilitado para la compañía. |
| 409 `sin_credencial` | El proveedor del servicio no tiene credencial configurada. |
| 409 `cupo_agotado` | La compañía no tiene cupo para este servicio. |
| 502 | El proveedor falló. No se descuenta cupo. |
