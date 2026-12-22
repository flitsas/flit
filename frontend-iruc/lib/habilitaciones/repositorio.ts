import { apiFetch } from "../api";
import type { ContratoServicio } from "../catalogo/contrato";
import type { ClienteOpcion, DestinatarioAviso, EstadoElegible, Habilitacion, NuevaHabilitacion, PreciosCliente, ResultadoRecarga, ServicioOpcion } from "./tipos";

/** Acceso a datos de habilitaciones (solo Super Admin). Las pantallas dependen de esta interfaz. */
export interface HabilitacionesRepositorio {
  listar(): Promise<Habilitacion[]>;
  /** Habilitaciones de la compañía del usuario (GET /servicios): lo puede pedir el admin de IRUC, no solo el Super Admin. */
  listarPropias(): Promise<Habilitacion[]>;
  clientes(): Promise<ClienteOpcion[]>;
  servicios(): Promise<ServicioOpcion[]>;
  crear(nueva: NuevaHabilitacion): Promise<Habilitacion>;
  recargar(id: string, valor: number, destinatarios: string[]): Promise<ResultadoRecarga>;
  /** Correos sugeridos para avisar la recarga de esa habilitación. */
  destinatarios(id: string): Promise<DestinatarioAviso[]>;
  cambiarEstado(id: string, estado: EstadoElegible): Promise<void>;
  /** Precio pactado con el cliente (si existe) y costo base del servicio, para prellenar y advertir. */
  preciosDe(tenantId: string, servicio: string): Promise<PreciosCliente>;
}

/** Forma que devuelve core-iruc (HabilitacionVista / RecargaVista). Los nombres llegan en camelCase. */
interface HabilitacionApi {
  id: string;
  tenantId: string;
  cliente: string;
  servicio: string;
  servicioNombre: string;
  precio: number;
  moneda: string;
  cupoTotal: number;
  consumido: number;
  restante: number;
  porcentajeConsumido: number;
  estado: Habilitacion["estado"];
  saldoAFavor: number;
  inicio: string;
  fin: string | null;
  campoConsulta: string;
  claveConsulta?: string;
  camposRespuesta?: string[];
  contrato?: ContratoServicio;
}

function aHabilitacion(h: HabilitacionApi): Habilitacion {
  return {
    id: h.id,
    tenantId: h.tenantId,
    cliente: h.cliente,
    servicioCodigo: h.servicio,
    servicioNombre: h.servicioNombre,
    precio: h.precio,
    moneda: h.moneda,
    cupoTotal: h.cupoTotal,
    consumido: h.consumido,
    restante: h.restante,
    porcentaje: h.porcentajeConsumido,
    estado: h.estado,
    saldoAFavor: h.saldoAFavor,
    inicio: h.inicio,
    fin: h.fin,
    campoConsulta: h.campoConsulta,
    claveConsulta: h.claveConsulta ?? "dato",
    camposRespuesta: h.camposRespuesta ?? [],
    contrato: h.contrato,
  };
}

/** Forma de GET /api/v1/iruc/habilitaciones/companias (CompaniaIruc de core-iruc). */
interface CompaniaApi {
  id?: string;
  nombre?: string;
}

export const habilitaciones: HabilitacionesRepositorio = {
  async listar() {
    const filas = await apiFetch<HabilitacionApi[]>("/habilitaciones?tamano=100");
    return filas.map(aHabilitacion);
  },

  async listarPropias() {
    const filas = await apiFetch<HabilitacionApi[]>("/servicios");
    return filas.map(aHabilitacion);
  },

  async clientes() {
    // Compañías con IRUC encendido, de Identidad vía core-iruc (core-api no acepta el token de IRUC).
    const lista = await apiFetch<CompaniaApi[]>("/habilitaciones/companias");
    return lista
      .map((c) => ({ id: c.id ?? "", nombre: c.nombre ?? "" }))
      .filter((c) => c.id && c.nombre)
      .sort((a, b) => a.nombre.localeCompare(b.nombre, "es"));
  },

  async servicios() {
    const lista = await apiFetch<{ codigo: string; nombre: string; estado: string }[]>("/catalogo/servicios");
    return lista.map((s) => ({ codigo: s.codigo, nombre: s.nombre, activo: s.estado === "Activo" })).filter((s) => s.activo);
  },

  async crear(nueva) {
    const h = await apiFetch<HabilitacionApi>("/habilitaciones", { method: "POST", body: nueva });
    return aHabilitacion(h);
  },

  async recargar(id, valor, destinatarios) {
    return apiFetch<ResultadoRecarga>(`/habilitaciones/${encodeURIComponent(id)}/recargas`, { method: "POST", body: { valor, destinatarios } });
  },

  async destinatarios(id) {
    const r = await apiFetch<{ destinatarios: DestinatarioAviso[] }>(`/habilitaciones/${encodeURIComponent(id)}/recargas/destinatarios`);
    return r.destinatarios;
  },

  async preciosDe(tenantId, servicio) {
    const base = `/catalogo/servicios/${encodeURIComponent(servicio)}`;
    const [resuelto, precios] = await Promise.all([
      apiFetch<{ valor: number; origen: number | string }>(`${base}/clientes/${encodeURIComponent(tenantId)}/precio`).catch(() => null),
      apiFetch<{ base?: { valor?: number | null } | null }>(`${base}/precios`).catch(() => null),
    ]);
    // El origen llega como número (0 = pactado) o como texto, según el serializador.
    const esPactado = resuelto !== null && (resuelto.origen === 0 || resuelto.origen === "Pactado");
    return { pactado: esPactado && resuelto ? resuelto.valor : null, costoBase: precios?.base?.valor ?? null };
  },

  async cambiarEstado(id, estado) {
    await apiFetch<void>(`/habilitaciones/${encodeURIComponent(id)}/estado`, { method: "PATCH", body: { estado } });
  },
};
