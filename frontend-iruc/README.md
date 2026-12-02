# frontend-iruc

IRUC en la FLIT Suite (épica #14780): Next.js 16 + React 19 + Tailwind 4, con `@flit/ui`, `@flit/shell`, `@flit/auth` y `@flit/brand`.
Esqueleto: shell del producto, login por el hub (cliente OIDC `iruc`), proxy `/api/v1/*` hacia el gateway, 403, 404, `/healthz` e inicio.

- Puerto local: 4040 (`.env.example` → `.env.local`; abrir siempre `http://127.0.0.1:4040`).
- `pnpm --filter @flit/frontend-iruc dev | build | lint | typecheck | test`
