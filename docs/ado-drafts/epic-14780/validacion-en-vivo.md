# Épica #14780 (IRUC): validación en vivo

Estado: **stack NO levantado todavía. Ningún AC está validado contra la app.** Este documento registra el estado real
y los bloqueos; no contiene resultados PASA sin ejecución.

Fecha de corte: 2026-12-03. Worktree: `C:/FLIT 2.0/wt-14780`, rama `feature/AB-14780-iruc`.

## Qué está hecho

| Paso | Estado | Evidencia |
|---|---|---|
| Base dedicada `flit_iruc_e2e` | Creada (vacía; core-api aún no migra) | `CREATE DATABASE` en Postgres 17 local, `flit_v2_local` no tocado |
| Compilación `core-iruc` (`Flit.Iruc.Api`) | OK (exit 0) | `dotnet build` |
| Compilación `core-consultas` (`Flit.Consultas.Api`) | OK (exit 0) | `dotnet build` |
| Identidad y gateway locales (scripts) | Escritos, NO ejecutados | `services/core-iruc/scripts/` (`dev-iruc-identidad.sql`, `levantar-identidad.ps1`, `.env.local.example`) |
| core-api en 4103 | No compilado ni arrancado | Sin `Flit.Api.dll` en el worktree |
| Gateway en 4102 | No compilado ni arrancado | Sin `Flit.Gateway.dll` |
| core-iruc (4037 REST, 8088 gRPC) | No arrancado | — |
| core-consultas con `Consultas:Cupos:Habilitado=true` | No arrancado | — |
| core-notificaciones | No arrancado (se usaría stub SMTP a consola) | — |
| frontend-iruc en 4040 | No arrancado ni conectado; sigue con `lib/*/muestra.ts` | — |
| Login OIDC, Super Admin y cliente de prueba | No probado | Bloqueado por lo anterior |

Puertos asignados (libres al momento de asignarlos): core-iruc REST 4037, gRPC 8088; core-api de este stack 4103 (gRPC 8182);
gateway 4102; frontend-iruc 4040. El core-api en 4003 y el Trámites en 3000 pertenecen a otra sesión (wt-14824) y no se tocan.

## Bloqueos reales (antes de validar cualquier AC)

1. **`iruc` no está en `ProductCodes.All`** (`services/core-api/src/Flit.Modules.Security.Application/Products/ProductCodes.cs`).
   `ProductAccessResolver` devuelve `Denied` para códigos fuera de la lista, así que un usuario que no sea Super Admin
   no puede iniciar sesión en IRUC, aunque se inserte en `platform.tenant_products`. `OidcClientSync` tampoco crea el
   cliente `iruc`. Es cambio de dominio de plataforma: no se toca sin decisión explícita.
2. **core-api no está compilado en este worktree** y no migra la base `flit_iruc_e2e` (la primera vez tarda unos 3 minutos).
   Sin él no hay JWKS, ni emisor de tokens, ni login.
3. **El SQL de identidad depende de core-api migrado** (tablas `identity.oidc_applications` y `platform.*`).
4. **`svc-iruc` no está en `Suite:Oidc:ServiceClients`**. Se registra por variable de entorno; los scopes
   `platform.manifest` y `platform.identidad.read` son una suposición a confirmar.
5. **No existe `contracts/openapi/iruc.v1.yaml`** (impuestos sí lo tiene). Sin contrato, el frontend no tiene una
   referencia verificable de rutas.
6. **Endpoints de pantalla sin exponer en core-iruc**: el backend expone `MapPost /servicios`, `MapGet /precios`,
   `MapGet /consultas/historial`, `MapGet /reportes`, `MapPost /consultas/{servicio}`, etc. No hay `GET` de listado de
   catálogo de servicios (`/catalogo`) ni de habilitaciones/avisos para la pantalla; el frontend no puede conectarlos
   hasta que se publiquen. No se han inventado.
7. **Gateway**: falta la ruta `/api/v1/iruc/*`. Los scripts la dan por variables de entorno; la versión permanente
   va en `appsettings.json` con `CORE_IRUC_PORT` en compose, fuera de este alcance.

## Resultados por HU (AC de ADO, FLIT - EVOLUTION)

Leídos desde ADO con `GET workitems/{id}?$expand=all`. Ningún AC se ha ejecutado aún.

| HU | Título resumido | Resultado | Evidencia | Bloqueo |
|---|---|---|---|---|
| 14838 (1.1) | Modelo ServicioCatalogo y Proveedor con migración | NO VERIFICABLE | Ninguna | Stack no levantado (1,2) |
| 14839 (1.2) | Alta de servicio por formulario (API) | NO VERIFICABLE | Ninguna | Stack no levantado; `iruc` sin acceso de usuario (1) |
| 14840 (1.3) | Listado y filtros del catálogo | NO VERIFICABLE | Ninguna | Front con datos de muestra; sin GET de catálogo (6) |
| 14841 (1.4) | Wizard de alta en 5 pasos | NO VERIFICABLE | Ninguna | Front con datos de muestra; sin conexión a API (6) |
| 14842 (1.5) | Probar conexión sin guardar credencial | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14844 (2.1) | Precio base, planes e historial con auditoría | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14845 (2.2) | Precio pactado por cliente | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14847 (3.1) | Habilitar cliente con servicio, precio, cupo y periodo | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14848 (3.2) | Contador atómico de cupo en core-consultas | NO VERIFICABLE | Build de core-consultas OK | Falta arrancar core-consultas con la bandera encendida y probar dos reservas simultáneas |
| 14849 (3.3) | Recarga con saldo a favor | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14850 (3.4) | Estado calculado (por agotarse, agotada) | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14852 (4.1) | Plantilla de avisos con variables y vista previa | NO VERIFICABLE | Ninguna | Front con datos de muestra (6) |
| 14853 (4.2) | Avisos al 80% y 100% una vez por ciclo | NO VERIFICABLE | Ninguna | Stack no levantado; sin envío real a SMTP consola (2) |
| 14854 (4.3) | Envío por outbox con reintento | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14856 (5.1) | Consulta rápida: habilitados y sin descuento en fallo | NO VERIFICABLE | Ninguna | Stack no levantado (2); sin proveedor mock conectado |
| 14857 (5.2) | Registro de consumo sin dato consultado | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14858 (5.3) | Consulta rápida e historial del cliente | NO VERIFICABLE | Ninguna | Front con datos de muestra; sin GET de historial conectado (6) |
| 14860 (6.1) | Reportes Super Admin de todas las compañías | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14861 (6.2) | Reportes cliente con aislamiento | NO VERIFICABLE | Ninguna | Stack no levantado (2) |
| 14862 (6.3) | Reporte en vivo con pausa | NO VERIFICABLE | Ninguna | Front con datos de muestra (6) |
| 14864 (7.1) | Credenciales cifradas y fuera de logs | NO VERIFICABLE | Ninguna | Stack no levantado (2); requiere llave de cifrado local |
| 14865 (7.2) | Auth por cliente en la consulta a proveedor | NO VERIFICABLE | Ninguna | Stack no levantado (2) |

## Siguiente paso

1. Compilar y arrancar core-api en 4103 (`levantar-identidad.ps1 -Compilar`) y esperar a la migración.
2. Aplicar `dev-iruc-identidad.sql` sobre `flit_iruc_e2e`, con el tenant de prueba.
3. Arrancar gateway (4102), core-consultas con `Consultas:Cupos:Habilitado=true` y core-iruc (4037).
4. Decidir si `iruc` entra en `ProductCodes.All`. Sin eso, solo el Super Admin puede entrar. Es una decisión de plataforma.
5. Conectar `frontend-iruc` (`lib/*/api.ts` con el patrón de `frontend-impuestos`) a los endpoints que existen, y anotar
   los que faltan.
6. Ejecutar la validación de cada AC (HTTP y Playwright) y actualizar esta tabla con evidencia real.
