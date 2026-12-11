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

## Avisos, consulta/historial y reportes (HUs #14852, #14858, #14862; las demás de 4.x, 5.x y 6.x son de backend)

- `/avisos` (#14852): plantilla con destinatarios, CC, asunto, cuerpo y variables `{{...}}`; vista previa con datos de muestra y bloqueo al guardar si hay variables desconocidas. Lógica en `lib/avisos/`.
- `/consulta` y `/historial` (#14858): consulta rápida (cupo agotado deshabilita el botón; fallo del proveedor no descuenta) e historial con filtros por fecha, servicio y resultado, paginación 10/20/30/50. El historial no tiene campo ni columna del dato consultado. Lógica en `lib/consulta/`.
- `/reportes` (#14860-#14862): pestañas Resumen / Por compañía / En vivo. El `SelectorSegmentado` de alcance es **solo para pruebas**; la restricción real (Super Admin todas, cliente solo la suya, sin margen) la hará el backend. «En vivo» se refresca cada 10 s, se pausa con la pestaña oculta y dice «hace N segundos». Lógica en `lib/reportes/`.
- Mismo patrón de repositorio que el catálogo: cada módulo define una interfaz (`repositorio.ts`) y hoy la implementa `muestra.ts` con datos ficticios en memoria. **Pendiente:** reemplazar por clientes de `/api/v1/...` cuando core-iruc los publique. En la consulta de muestra, el dato `000000` simula la caída del proveedor.
- Copias desde Trámites (no se puede importar de `frontend/`): `components/reportes/ReportesTabBar.tsx` y `components/reportes/BarList.tsx` (de `frontend/components/atom/modules/_reportes/`, mismas clases y tokens; BarList sin `onSelect`). `WIZARD_INPUT`/`WIZARD_LABEL` se reutilizan de `components/catalogo/wizard-field-styles.ts`. Si cambian allá, se actualizan aquí.
- No están en el dock (`NAV` sigue vacío, como el catálogo); se llega por los enlaces del inicio.
