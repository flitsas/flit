# Comparendos

Plataforma de seguimiento de comparendos para FLIT.

Estado actual: acceso con cuenta y administración de usuarios. El tablero de seguimiento se construye sobre esta base.

## Qué hay

- Ingreso con correo y contraseña (scrypt), sesión en cookie `__Host-comparendos` de 12 horas, freno de intentos por
  dirección y por correo, y cierre de sesiones al cambiar contraseña, rol o estado.
- Roles: superusuario (administra todas las cuentas), administrador (administra cuentas de rol usuario) y usuario.
- Las cuentas las crea un administrador. La plataforma genera una contraseña temporal que se muestra una sola vez y
  la persona la cambia en su primer ingreso. No hay registro público.
- Cada ingreso y cada cambio sobre una cuenta queda en `audit_log`.

## Estructura

| Carpeta | Contenido |
|---|---|
| `client/` | Páginas (React + Vite) con los colores y el logo de FLIT |
| `server/` | API (Express + tRPC) y acceso a PostgreSQL |
| `shared/` | Roles y reglas que usan el servidor y las páginas |
| `migrations/` | SQL numerado; lo aplica `scripts/migrar.ts` |
| `scripts/` | Migraciones y alta del superusuario |

## Desarrollo

1. `pnpm install`
2. Crear las bases locales `comparendos_dev` y `comparendos_test` con `createdb`.
3. Copiar `.env.example` a `.env` y completar las dos variables.
4. `pnpm db:migrar`
5. Crear el superusuario local: `pnpm -s superusuario <correo> "<nombre>"`, con la contraseña por la entrada estándar.
6. `pnpm dev` y abrir http://localhost:4120
7. `pnpm check && pnpm test` (las pruebas usan la base `comparendos_test`).

## Dentro de este repositorio

Esta carpeta es una aplicación independiente: no forma parte del espacio de trabajo de pnpm de la raíz y trae su
propio `pnpm-lock.yaml`. Los comandos se ejecutan desde aquí con `pnpm --ignore-workspace <comando>`.
