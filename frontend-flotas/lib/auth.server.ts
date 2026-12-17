import "server-only";
import { createApiProxy, createAuthRoutes } from "@flit/auth/server";

// Sesión de Flotas (@flit/auth): cliente OIDC público `flotas` con PKCE contra el hub, cookie `flit_session_flotas`.
// El token que recibe la API trae aud=flotas y la compañía.
export const FLOTAS_PRODUCT = "flotas";

export const authRoutes = createAuthRoutes({ productCode: FLOTAS_PRODUCT });
export const apiProxy = createApiProxy({ productCode: FLOTAS_PRODUCT });
