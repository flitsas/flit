// Capa de datos de flota (HU #14960): rutas nuevas de core-impuestos 1.4.0, relativas a /api/v1/impuestos. Mientras el
// OpenAPI 1.4.0 no esté publicado, las rutas salen del plan (docs/impuestos/plan-correccion-flota-2026-12-10.md); si el
// contrato real las nombra distinto, se cambian aquí y en lib/flota/tipos.ts, y ninguna pantalla repite una ruta.
import { API_PREFIX, apiFetch, apiGetArchivo } from "@/lib/api";
import { conEmpresa } from "@/lib/empresaSeleccionada";
import type {
  Alerta,
  CoberturaContactos,
  ComposicionFlota,
  ConfiguracionFlota,
  ContactoEntrada,
  ContactoLiquidacion,
  DescuentosGerencial,
  FilaAuditoria,
  FiltrosGerencial,
  FiltrosPlacas,
  KpisGerencial,
  LiquidarAhoraRespuesta,
  Pagina,
  PaginaEjecuciones,
  PagoEntrada,
  PlacaFlota,
  ProyeccionGerencial,
  ReprocesoRespuesta,
  RespuestaRunt,
  TrabajoCarga,
  VistaPreviaPagos,
} from "./tipos";

const id = (v: string) => encodeURIComponent(v);

export const RUTAS_FLOTA = {
  trabajos: "/liquidaciones/masiva/trabajos",
  trabajo: (t: string) => `/liquidaciones/masiva/trabajos/${id(t)}`,
  placas: "/liquidaciones/placas",
  ejecuciones: (placa: string) => `/liquidaciones/placas/${id(placa)}/ejecuciones`,
  liquidar: (placa: string) => `/liquidaciones/placas/${id(placa)}/liquidar`,
  reprocesos: "/liquidaciones/reprocesos",
  runt: (l: string, i: string) => `/liquidaciones/${id(l)}/items/${id(i)}/runt`,
  configuracionFlota: "/configuracion/flota",
  contactos: "/configuracion/contactos",
  contacto: (c: string) => `/configuracion/contactos/${id(c)}`,
  cobertura: "/configuracion/contactos/cobertura",
  pagos: "/pagos",
  plantillaPagos: "/pagos/plantilla",
  importacionPagos: "/pagos/importaciones",
  confirmarImportacion: (i: string) => `/pagos/importaciones/${id(i)}/confirmar`,
  kpis: "/gerencial/kpis",
  presupuesto: (anio: number) => `/gerencial/presupuesto/${anio}`,
  descuentos: "/gerencial/descuentos",
  composicion: "/gerencial/composicion",
  auditoria: "/gerencial/auditoria",
  auditoriaExportar: (formato: "excel" | "pdf") => `/gerencial/auditoria/${formato}`,
  proyeccion: "/gerencial/proyeccion",
  alertas: "/alertas",
} as const;

interface Opciones {
  empresa?: string | null;
  signal?: AbortSignal;
}

/** Tope de placas por petición de reproceso (B5). */
export const TOPE_REPROCESO = 5000;

function archivo(f: File): FormData {
  const datos = new FormData();
  datos.append("archivo", f);
  return datos;
}

function query(valores: Record<string, string | number | null | undefined>): string {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(valores)) if (v !== null && v !== undefined && v !== "") p.set(k, String(v));
  const q = p.toString();
  return q ? `?${q}` : "";
}

// ── Carga asíncrona ──────────────────────────────────────────────────────────────────────────────────────────────────

/** POST /liquidaciones/masiva/trabajos (202): encola el archivo ya analizado y devuelve el trabajo con su liquidacionId. */
export const encolarCargaMasiva = (f: File, o: Opciones = {}) =>
  apiFetch<TrabajoCarga>(RUTAS_FLOTA.trabajos, { ...o, method: "POST", body: archivo(f) });

export const obtenerTrabajoCarga = (t: string, o: Opciones = {}) => apiFetch<TrabajoCarga>(RUTAS_FLOTA.trabajo(t), o);

// ── Placas y ejecuciones ─────────────────────────────────────────────────────────────────────────────────────────────

export function queryPlacas(f: Partial<FiltrosPlacas>): string {
  return query({
    origen: f.origen === "express" ? "express" : undefined,
    estado: f.estado,
    capa: f.capa,
    desde: f.desde,
    hasta: f.hasta,
    placa: f.placa,
    departamento: f.departamento,
    orden: f.orden,
    page: f.page,
    pageSize: f.pageSize,
  });
}

export const listarPlacas = (f: FiltrosPlacas, o: Opciones = {}) => apiFetch<Pagina<PlacaFlota>>(`${RUTAS_FLOTA.placas}${queryPlacas(f)}`, o);

export const listarEjecuciones = (placa: string, page: number, pageSize: number, o: Opciones = {}) =>
  apiFetch<PaginaEjecuciones>(`${RUTAS_FLOTA.ejecuciones(placa)}${query({ page, pageSize })}`, o);

/** «Liquidar ahora» / «Verificar pago» (B5, D10.1): abre una ejecución LIQUIDAR_AHORA sin regla del mismo día. */
export const liquidarAhora = (placa: string, o: Opciones = {}) =>
  apiFetch<LiquidarAhoraRespuesta>(RUTAS_FLOTA.liquidar(placa), { ...o, method: "POST" });

export const reprocesarPlacas = (placas: string[], o: Opciones = {}) =>
  apiFetch<ReprocesoRespuesta>(RUTAS_FLOTA.reprocesos, { ...o, method: "POST", body: { placas } });

export const obtenerRunt = (l: string, i: string, o: Opciones = {}) => apiFetch<RespuestaRunt>(RUTAS_FLOTA.runt(l, i), o);

// ── Configuración de flota y contactos ───────────────────────────────────────────────────────────────────────────────

export const obtenerConfiguracionFlota = (empresa: string | null, signal?: AbortSignal) =>
  apiFetch<ConfiguracionFlota>(RUTAS_FLOTA.configuracionFlota, { empresa, signal });

export const guardarConfiguracionFlota = (entrada: ConfiguracionFlota, empresa: string | null) =>
  apiFetch<ConfiguracionFlota>(RUTAS_FLOTA.configuracionFlota, { method: "PUT", body: entrada, empresa });

export const listarContactos = (empresa: string | null, signal?: AbortSignal) =>
  apiFetch<ContactoLiquidacion[]>(RUTAS_FLOTA.contactos, { empresa, signal });

export const obtenerCobertura = (empresa: string | null, signal?: AbortSignal) =>
  apiFetch<CoberturaContactos>(RUTAS_FLOTA.cobertura, { empresa, signal });

export const crearContacto = (entrada: ContactoEntrada, empresa: string | null) =>
  apiFetch<ContactoLiquidacion>(RUTAS_FLOTA.contactos, { method: "POST", body: entrada, empresa });

export const actualizarContacto = (c: string, entrada: ContactoEntrada, empresa: string | null) =>
  apiFetch<ContactoLiquidacion>(RUTAS_FLOTA.contacto(c), { method: "PUT", body: entrada, empresa });

export const eliminarContacto = (c: string, empresa: string | null) => apiFetch<void>(RUTAS_FLOTA.contacto(c), { method: "DELETE", empresa });

// ── Pagos ────────────────────────────────────────────────────────────────────────────────────────────────────────────

export const registrarPago = (entrada: PagoEntrada, empresa: string | null) => apiFetch<unknown>(RUTAS_FLOTA.pagos, { method: "POST", body: entrada, empresa });

export const analizarPagos = (f: File, empresa: string | null) =>
  apiFetch<VistaPreviaPagos>(RUTAS_FLOTA.importacionPagos, { method: "POST", body: archivo(f), empresa });

export const confirmarPagos = (importacionId: string, empresa: string | null) =>
  apiFetch<{ registrados: number }>(RUTAS_FLOTA.confirmarImportacion(importacionId), { method: "POST", empresa });

export const descargarPlantillaPagos = (empresa: string | null) => apiGetArchivo(RUTAS_FLOTA.plantillaPagos, "plantilla-pagos.xlsx", { empresa });

// ── Gerencial ────────────────────────────────────────────────────────────────────────────────────────────────────────

const qGerencial = (f: FiltrosGerencial, extra: Record<string, string | number | null | undefined> = {}) =>
  query({ anio: f.anio, departamento: f.departamento, energia: f.energia, ...extra });

export const obtenerKpis = (f: FiltrosGerencial, o: Opciones = {}) => apiFetch<KpisGerencial>(`${RUTAS_FLOTA.kpis}${qGerencial(f)}`, o);

export const guardarPresupuesto = (anio: number, monto: number, empresa: string | null) =>
  apiFetch<unknown>(RUTAS_FLOTA.presupuesto(anio), { method: "PUT", body: { monto }, empresa });

export const obtenerDescuentos = (f: FiltrosGerencial, o: Opciones = {}) =>
  apiFetch<DescuentosGerencial>(`${RUTAS_FLOTA.descuentos}${qGerencial(f)}`, o);

export const obtenerComposicion = (f: FiltrosGerencial, o: Opciones = {}) =>
  apiFetch<ComposicionFlota>(`${RUTAS_FLOTA.composicion}${qGerencial(f)}`, o);

export const obtenerAuditoria = (f: FiltrosGerencial, placa: string, page: number, pageSize: number, o: Opciones = {}) =>
  apiFetch<Pagina<FilaAuditoria>>(`${RUTAS_FLOTA.auditoria}${qGerencial(f, { placa, page, pageSize })}`, o);

/** URL de la exportación de Auditoría por el BFF: Excel (o .zip con partes si pasa de 50.000 filas, D15) o PDF. */
export const urlExportarAuditoria = (formato: "excel" | "pdf", f: FiltrosGerencial, placa: string, empresa: string | null) =>
  `${API_PREFIX}${conEmpresa(`${RUTAS_FLOTA.auditoriaExportar(formato)}${qGerencial(f, { placa })}`, empresa)}`;

export const obtenerProyeccion = (anio: number, o: Opciones = {}) =>
  apiFetch<ProyeccionGerencial>(`${RUTAS_FLOTA.proyeccion}${query({ anio })}`, o);

// ── Alertas ──────────────────────────────────────────────────────────────────────────────────────────────────────────

export const listarAlertas = (page: number, pageSize: number, o: Opciones = {}) =>
  apiFetch<Pagina<Alerta>>(`${RUTAS_FLOTA.alertas}${query({ page, pageSize })}`, o);
