/**
 * HU #14910 — slug del permiso del «Cambio masivo a entregado». Espejo del backend: el frontend solo decide
 * qué OFRECE (claim `permissions` del JWT); la autoridad real es el 403 del API.
 */
export const ENVIO_OT_MASIVO_PERMISSION = 'tramites.enviar-al-ot.masivo';
export const ENVIO_OT_MASIVO_RUTA = '/tramites/cambio-masivo-entregado';
