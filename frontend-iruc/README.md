# frontend-iruc

IRUC en la FLIT Suite (épica #14780): Next.js 16 + React 19 + Tailwind 4, con `@flit/ui`, `@flit/shell`, `@flit/auth` y `@flit/brand`.
Esqueleto: shell del producto, login por el hub (cliente OIDC `iruc`), proxy `/api/v1/*` hacia el gateway, 403, 404, `/healthz` e inicio.

- Puerto local: 4040 (`.env.example` → `.env.local`; abrir siempre `http://127.0.0.1:4040`).
- `pnpm --filter @flit/frontend-iruc dev | build | lint | typecheck | test`

## Catálogo de servicios (HUs #14840 y #14841)

- `/catalogo`: listado con filtros por categoría y estado, paginación 10/20/30/50 y estado vacío. `/catalogo/nuevo`: wizard de 5 pasos (Datos, Proveedor, Endpoint, Mapeo, Revisión).
- Acceso a datos: `lib/catalogo/repositorio.ts` define la interfaz `CatalogoRepositorio`; hoy la implementa `lib/catalogo/muestra.ts` con **datos ficticios en memoria** (incluida la publicación).
  **Pendiente:** cuando core-iruc publique el endpoint real, se reemplaza `catalogo` en `muestra.ts` por un cliente HTTP sobre `/api/v1/...` que cumpla la misma interfaz; los componentes no cambian.
- `components/catalogo/wizard-field-styles.ts`: copia exacta de `WIZARD_INPUT` y `WIZARD_LABEL` de Trámites (`frontend/components/operacion/wizard-field-styles.ts`), porque frontend-iruc no puede importar de `frontend/`. Si cambian allá, se actualizan aquí.
- La tostada de éxito (`useToast`) vive en `frontend/components/admin/Toast` (no es de `@flit/ui`), así que no se usa; el éxito se confirma con el Modal.
- La credencial es un campo `password`; nunca se muestra ni se devuelve (la revisión solo indica «Configurada»).
