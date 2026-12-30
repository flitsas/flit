# E2E de la cotización del trámite (épica #15203)

Navegador, gateway, core-api y PostgreSQL reales. Cubre F1 (#15291), F2 (#15295, #15296, #15318, #15319), F3 (#15299, #15300)
F4b y F5, la cotización dentro del trámite (#15304 a #15309), F6, el simulador (#15310, #15311), y F7, la conciliación
(#15312, #15313). Todos los datos son inventados y nada sale del equipo: RUNT, Fasecolda y
comparendos los responde un doble local (`proveedores.mjs`); las notificaciones y el bus apuntan a un puerto cerrado.

## Preparar (una vez)

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File "D:\Cursor\FLIT\tools\pg-pruebas\pg-pruebas.ps1" nueva-bd -Nombre flit_e2e_15203
cd services/core-api
dotnet build src/Flit.Api/Flit.Api.csproj -c Debug -m:2 -nodeReuse:false
dotnet build src/Flit.Gateway/Flit.Gateway.csproj -c Debug -m:2 -nodeReuse:false
```

## Correr (desde `frontend/`)

```bash
node e2e-cotizacion/levantar.mjs            # la API aplica las migraciones pendientes y siembra el catálogo
pnpm test:e2e:cotizacion                    # suite completa, 1 worker
pnpm test:e2e:cotizacion hu15296 --headed   # un archivo, a la vista
node e2e-cotizacion/levantar.mjs apagar     # detiene solo lo que levantó el script; `apagar core-api` detiene solo la API
```

El frontend se compila (unos 5 minutos) y se sirve con `next start`. En `next dev` React monta dos veces cada efecto y el foco no
vuelve al cerrar un modal: la prueba de teclado falla sin que haya un defecto.

Después de cambiar código .NET: `apagar`, compilar y `levantar`. Después de cambiar el frontend: `apagar` y `levantar`.

| Variable | Por defecto |
|---|---|
| `E2E_API_PORT`, `E2E_GATEWAY_PORT`, `E2E_FRONT_PORT`, `E2E_GRPC_PORT` | 4603, 4602, 3610, 4682 |
| `E2E_PROVEEDORES_PORT` | 4690 (gRPC); el siguiente, 4691, entrega el token de servicio de prueba |
| `E2E_BASE_URL`, `E2E_API_URL` | `http://localhost:3610`, `http://127.0.0.1:4602`; cámbialas si cambias los puertos |
| `E2E_PG_DB` | `flit_e2e_15203`; siempre en 5433 y con prefijo `flit_e2e_` |
| `E2E_PG_PASSWORD` | la de la instancia local de pruebas |
| `E2E_PASSWORD` | al azar en cada corrida |
| `E2E_FRONT_COMPILAR=0` | reutiliza la última compilación del frontend |
| `E2E_FRONT_MODO=dev` | usa `next dev`, para escribir pruebas |
| `E2E_SALIDA` | `E:/flit/tmp/e2e-15203` (capturas, trazas, reporte HTML y logs) |

## Qué hay que saber

- `global-setup.ts` **borra los tarifarios, años y tramos SOAT de la base, y los trámites con `external_ref` que empieza por `E2E-`**. Crea
  los usuarios ficticios de `entorno.ts` y el rol `E2E_Consulta`, que solo puede ver.
- `levantar.mjs` enciende la cotización y el simulador y acepta consultas de prueba solo en esta pila; en el repo siguen apagadas. También sube el tope
  de cotizaciones por usuario y minuto; el de cada trámite por hora queda como en el repo.
- `escenarios.ts` dice qué responde cada proveedor para una placa o un documento (caído, lento, sin valor…) y qué consultas recibió.
- `tramites.ts` siembra las tarifas del año en curso y crea por SQL trámites con los pasos previos completos. El estado también se
  cambia por SQL: el congelado de la cotización es un trigger y no depende de la pantalla.
- **Entre dos corridas en la misma hora hay que reiniciar la API** (`apagar core-api` y `levantar`): el tope de 30 simulaciones por usuario y hora
  vive en su memoria. La prueba del 429 lo agota con `superC`, que no se usa para nada más.
- `simulador.ts` crea placas y documentos que no están en ningún trámite y llena el formulario.
- `axe()` no revisa el pie general de la página: sus fallos de contraste son previos y ajenos a la cotización.
- **Hueco conocido:** salir por el menú de cuenta con cambios sin guardar no se prueba; hoy cierra la sesión sin preguntar.
- Cada archivo usa su propio año. Los tramos SOAT son globales, por eso `visual.spec.ts` va al final.
- `levantar.mjs` sube los límites por IP del gateway: todas las sesiones salen del mismo equipo. Aquí no se prueba ese límite.
- Para reemplazar un importe se usa `escribir()`, no `fill()`.
