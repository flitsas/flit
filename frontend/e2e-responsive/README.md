# Medición responsive de la suite (épica #14416)

Recorre las rutas de `rutas.ts` a 375, 768 y 1440 px y mide el desborde horizontal; además prueba el zoom del 200 % en la bandeja.

## Sesión de prueba (`E2E_STORAGE_STATE`)

La sesión es una cookie cifrada del servidor, así que hace falta una sesión real de una cuenta de prueba:

1. Inicia sesión una vez con Playwright (por ejemplo `npx playwright codegen --save-storage=<ruta>.json http://localhost:3000`).
2. Guarda el archivo **fuera del repo** y no lo subas a git (contiene la cookie de sesión).
3. Define la variable con la ruta: `E2E_STORAGE_STATE=<ruta>.json`.

Sin la variable, la medición falla con un mensaje que pide la sesión.

## Ejecución

Con la app corriendo (`E2E_BASE_URL`, por defecto `http://localhost:3000`):

```
pnpm --filter @flit/frontend test:responsive
```

El reporte indica ruta, ancho y los primeros elementos que se salen. Para medir otra pantalla, agrégala a `rutas.ts`.
