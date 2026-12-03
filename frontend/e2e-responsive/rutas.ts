/**
 * Rutas de la app `frontend` que recorre la medición responsive (épica #14416).
 * Fuera de alcance: hub OT, comparendos y diagnóstico (son otras apps).
 * Para sumar una pantalla, agregar una entrada; el spec la mide en los tres anchos.
 */
export interface RutaResponsive {
  /** Producto o sección, solo para agrupar el reporte. */
  grupo: string;
  ruta: string;
}

export const RUTAS_RESPONSIVE: readonly RutaResponsive[] = [
  { grupo: 'tramites', ruta: '/tramites' },
  { grupo: 'tramites', ruta: '/tramites/nuevo' },
  { grupo: 'tramites', ruta: '/tramites/revocatorias' },
  // Reportes y validaciones son pestañas dentro de /tramites (sin ruta propia); se miden con la bandeja.
  // Cuando HU-3 defina una ruta o parámetro estable para ellas, agregarlas aquí.
  { grupo: 'usuarios', ruta: '/admin/rbac' },
  { grupo: 'administracion', ruta: '/admin/companies' },
  { grupo: 'administracion', ruta: '/admin/transit-offices' },
  { grupo: 'administracion', ruta: '/admin/banners' },
  { grupo: 'administracion', ruta: '/admin/causales-rechazo' },
  { grupo: 'administracion', ruta: '/admin/documents' },
  { grupo: 'administracion', ruta: '/admin/jobs' },
  { grupo: 'recuadros', ruta: '/profile' },
];

/** Ruta de la bandeja, usada por la prueba de zoom. */
export const RUTA_BANDEJA = '/tramites';
