import path from "node:path";
import type { NextConfig } from "next";
import { cabecerasDeSeguridad } from "../packages/ui/src/cabeceras";

// Raíz del workspace pnpm. `outputFileTracingRoot` y `turbopack.root` DEBEN ser iguales (Next.js 16).
const monorepoRoot = path.resolve(__dirname, "..");

const nextConfig: NextConfig = {
  // Paquetes del workspace publicados como TypeScript (FLIT Suite, B-02 y B-09).
  transpilePackages: ["@flit/ui", "@flit/brand", "@flit/auth", "@flit/shell", "@flit/dr-flit"],
  outputFileTracingRoot: monorepoRoot,
  poweredByHeader: false,
  async headers() {
    return [{ source: "/:path*", headers: cabecerasDeSeguridad() }];
  },
  // Dev local: sin esto, el HMR (/_next/hmr) se bloquea cuando la página se abre desde 127.0.0.1 o localhost.
  allowedDevOrigins: ["127.0.0.1", "localhost"],
  turbopack: {
    root: monorepoRoot,
  },
  // El proxy de rewrites corta conexiones largas (~5s por defecto) → "socket hang up".
  // El pre-vuelo hace consultas RUNT/SIMIT reales (~8-10s); subimos el timeout del proxy.
  experimental: {
    proxyTimeout: 120_000,
  },
  // Proxy SuperAdmin API in dev — avoids browser CORS to :4003.
  // Requires: pnpm run dev:core-api + pnpm run dev:frontend (leave NEXT_PUBLIC_API_URL unset).
  // HU #13003 (A-12): los correos de recuperación enlazaban /reset-password, que no existe; la pantalla es
  // /auth/reset-password. Los enlaces ya enviados siguen sirviendo (conservan ?token=).
  async redirects() {
    return [{ source: "/reset-password", destination: "/auth/reset-password", permanent: false }];
  },
  async rewrites() {
    const apiOrigin = process.env.CORE_API_ORIGIN ?? 'http://localhost:4003';
    // core-ict es un servicio aparte (:4020). En Docker lo enruta el Gateway; en `pnpm run dev`
    // el browser pega a :3000 y este rewrite debe ir a core-ict. Si cae a core-api, Trazabilidad /
    // Log ICT responden 404 y la UI muestra “no se pudieron cargar los trámites”.
    const ictOrigin = process.env.CORE_ICT_ORIGIN ?? 'http://localhost:4020';
    return [
      {
        source: '/api/v1/ict/:path*',
        destination: `${ictOrigin}/api/v1/ict/:path*`,
      },
      {
        source: '/api/v1/:path*',
        destination: `${apiOrigin}/api/v1/:path*`,
      },
    ];
  },
};

export default nextConfig;
