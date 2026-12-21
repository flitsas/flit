// Cabeceras de seguridad comunes a las apps internas de la suite. Se aplican a todas las rutas desde next.config.ts.
// Sin dependencias de Next para poder probarlas con Vitest. El portal Persona Natural tiene las suyas, más estrictas.

/**
 * Solo este mismo origen puede poner la página en un marco: las vistas previas de documentos se muestran así. La
 * política no limita scripts ni conexiones, que dependen del ambiente y de la marca de cada red.
 */
const CSP = ["base-uri 'self'", "frame-ancestors 'self'"].join("; ");

export function cabecerasDeSeguridad(): { key: string; value: string }[] {
  return [
    { key: "Content-Security-Policy", value: CSP },
    { key: "X-Frame-Options", value: "SAMEORIGIN" },
    { key: "X-Content-Type-Options", value: "nosniff" },
    { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
    // La verificación de identidad y la captura manual usan la cámara desde el propio origen.
    { key: "Permissions-Policy", value: "camera=(self), microphone=(), geolocation=()" },
  ];
}
