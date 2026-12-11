import "server-only";
import { createApiProxy, createAuthRoutes } from "@flit/auth/server";

// Sesión de IRUC (@flit/auth): cliente OIDC público `iruc` con PKCE contra el hub, cookie `flit_session_iruc`.
// El token que recibe la API trae aud=iruc y la compañía.
export const IRUC_PRODUCT = "iruc";

export const authRoutes = createAuthRoutes({ productCode: IRUC_PRODUCT });
export const apiProxy = createApiProxy({ productCode: IRUC_PRODUCT });
