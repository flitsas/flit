import path from "node:path";
import type { NextConfig } from "next";
import { cabecerasDeSeguridad } from "../packages/ui/src/cabeceras";

// Raíz del workspace pnpm. `outputFileTracingRoot` y `turbopack.root` DEBEN ser iguales (Next.js 16).
const monorepoRoot = path.resolve(__dirname, "..");

// Hub de la FLIT Suite (B-09). Una sola imagen para DEV, QA y PDN: nada de hosts ni URLs se hornea en el
// build. La configuración por ambiente se lee en el servidor al atender cada petición (lib/config.server.ts),
// y el navegador habla con la API por el proxy /api/v1/* de este mismo host (app/api/v1/[...path]).
const nextConfig: NextConfig = {
  transpilePackages: ["@flit/ui", "@flit/brand", "@flit/auth", "@flit/shell", "@flit/dr-flit"],
  outputFileTracingRoot: monorepoRoot,
  poweredByHeader: false,
  async headers() {
    return [{ source: "/:path*", headers: cabecerasDeSeguridad() }];
  },
  turbopack: {
    root: monorepoRoot,
  },
  // A-12 (HU #13003): mismo arreglo que Trámites para los enlaces de recuperación ya enviados.
  async redirects() {
    return [{ source: "/reset-password", destination: "/auth/reset-password", permanent: false }];
  },
};

export default nextConfig;
