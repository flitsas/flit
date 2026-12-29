/**
 * Rutas de la app `frontend` que recorre la medición responsive (épica #14416).
 * Lista completa de la auditoría de pantallas (51 rutas, sin login ni recuperación de contraseña, que no
 * requieren sesión). Fuera de alcance: hub OT, comparendos y diagnóstico (son otras apps).
 * Los identificadores (compañía, organismo de tránsito, trámite) son los de la base local de desarrollo.
 * Para sumar una pantalla, agregar una entrada; el spec la mide en los tres anchos.
 */
export interface RutaResponsive {
  /** Producto o sección, solo para agrupar el reporte. */
  grupo: string;
  ruta: string;
}

export const RUTAS_RESPONSIVE: readonly RutaResponsive[] = [
  { grupo: 'tramites', ruta: '/manual' },
  { grupo: 'perfil', ruta: '/profile/change-password' },
  { grupo: 'tramites', ruta: '/tramites' },
  { grupo: 'tramites', ruta: '/tramites/nuevo' },
  { grupo: 'tramites', ruta: '/tramites/revocatorias' },
  { grupo: 'tramites', ruta: '/tramites/1f9f335a-0b02-4b22-ba36-32c995890d09' },
  { grupo: 'administracion', ruta: '/admin/rbac' },
  { grupo: 'administracion', ruta: '/admin/companies' },
  { grupo: 'administracion', ruta: '/admin/companies/0ad1c0de-0000-4000-8000-000000000001' },
  { grupo: 'administracion', ruta: '/admin/companies/0ad1c0de-0000-4000-8000-000000000001/children' },
  { grupo: 'ot', ruta: '/admin/transit-offices' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/requirements' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/webhooks' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/reportes' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/client-procedures' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/imprint-validation' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/configuracion' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/tarifario' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/revocation-requests' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/documents' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/rules' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/usuarios' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/mandatos' },
  { grupo: 'ot', ruta: '/admin/transit-offices/011f2320-2ac5-4a07-8700-5da2b1e4fed9/portal-persona-natural' },
  { grupo: 'administracion', ruta: '/admin/banners' },
  { grupo: 'administracion', ruta: '/admin/causales-rechazo' },
  { grupo: 'administracion', ruta: '/admin/documents' },
  { grupo: 'administracion', ruta: '/admin/documents/procedures' },
  { grupo: 'operacion', ruta: '/admin/generacion-documental' },
  { grupo: 'operacion', ruta: '/admin/generacion-documental/historial' },
  { grupo: 'operacion', ruta: '/admin/generacion-documental/lotes' },
  { grupo: 'operacion', ruta: '/admin/generacion-documental/transferencia' },
  { grupo: 'operacion', ruta: '/admin/improntas' },
  { grupo: 'operacion', ruta: '/admin/improntas/historial' },
  { grupo: 'operacion', ruta: '/admin/jobs' },
  { grupo: 'operacion', ruta: '/admin/jobs/ict' },
  { grupo: 'operacion', ruta: '/admin/migracion' },
  { grupo: 'operacion', ruta: '/admin/quipux' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/configuracion-ia' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/descarga-masiva' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/fur' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/mandatos' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/mensajes-muertos' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/notificaciones' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/persona-natural' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/tipos-tramite' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/confirmacion-runt' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/confirmacion-runt/configuracion' },
  { grupo: 'plataforma', ruta: '/admin/plataforma/confirmacion-runt/historial' },
];

/** Ruta de la bandeja, usada por la prueba de zoom. */
export const RUTA_BANDEJA = '/tramites';
