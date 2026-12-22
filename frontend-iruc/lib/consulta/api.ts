import { ApiError, apiFetch, apiFetchBlob } from "../api";
import type { ConsultaRepositorio, Historial } from "./repositorio";
import type { Cupo, DetalleConsulta, FiltrosHistorial, RegistroHistorial, RespuestaConsulta, ResumenPdf, ServicioHabilitado } from "./tipos";

/** Forma que devuelve core-iruc para una habilitación del cliente (HabilitacionVista). */
interface HabilitacionApi {
  servicio: string;
  servicioNombre: string;
  cupoTotal: number;
  consumido: number;
  campoConsulta: string;
}

/** Servicio del catálogo (ServicioRespuesta) que usa el modo prueba. */
interface ServicioCatalogoApi {
  codigo: string;
  nombre: string;
  parametros: { origen: string; etiqueta: string }[];
}

const TAMANO_PAGINA = 100;
/** Tope de seguridad: 50 páginas = 5 000 consultas por reporte. */
const MAXIMO_PAGINAS = 50;

/** Fila del historial (ItemHistorial). Nunca trae el dato consultado. */
interface ItemHistorialApi {
  id: string;
  ocurridoEn: string;
  servicioCodigo: string;
  servicioNombre: string;
  usuario: string;
  nombreUsuario?: string | null;
  origen: string;
  resultado: string;
  tenantId?: string;
  cliente?: string | null;
  placa?: string | null;
  desde?: string | null;
  /** Ausente o null si quien pide no ve dinero. */
  precioCobrado?: number | null;
  motivo?: string | null;
  motivoTexto?: string | null;
}

/** Detalle de una consulta (ConsultaDetalle). El contenido es nulo si la consulta se hizo antes de guardarlo. */
interface DetalleConsultaApi extends ItemHistorialApi {
  precioCobrado: number;
  contenido?: { dato: string; respuesta?: string | null; datos?: string | null } | null;
}

/** El día (YYYY-MM-DD) se envía como instante en la zona de Colombia (UTC-5, sin horario de verano). */
function inicioDelDia(dia: string): string {
  return `${dia}T00:00:00-05:00`;
}
function finDelDia(dia: string): string {
  return `${dia}T23:59:59.999-05:00`;
}

/**
 * Consulta rápida e historial del cliente contra core-iruc. Mapeos:
 * - `campo` (ayuda del dato a consultar) NO existe en el backend: queda vacío.
 * - `cupo()` no tiene endpoint de cupo global: se suma el cupo de todas las habilitaciones del cliente.
 * - Resultados: 200 = exitosa; 409 `cupo_agotado` = cupo agotado; 502 = el proveedor falló (cupo devuelto).
 */
export const consulta: ConsultaRepositorio = {
  async servicios(): Promise<ServicioHabilitado[]> {
    const habilitaciones = await apiFetch<HabilitacionApi[]>("/servicios");
    // Una fila por habilitación: el mismo servicio puede estar habilitado a varios clientes. Para elegir servicio
    // (filtros de historial y reporte) basta una opción por servicio.
    const unicos = new Map<string, ServicioHabilitado>();
    for (const h of habilitaciones) {
      if (!unicos.has(h.servicio)) unicos.set(h.servicio, { id: h.servicio, nombre: h.servicioNombre, campo: h.campoConsulta || "Dato a consultar" });
    }
    return [...unicos.values()];
  },

  async serviciosDePrueba(): Promise<ServicioHabilitado[]> {
    const servicios = await apiFetch<ServicioCatalogoApi[]>("/catalogo/servicios?estado=Activo&tamano=100");
    return servicios.map((s) => {
      const pedido = s.parametros.find((p) => p.origen === "usuario");
      return { id: s.codigo, nombre: s.nombre, campo: pedido?.etiqueta || "Dato a consultar" };
    });
  },

  async cupo(): Promise<Cupo> {
    const habilitaciones = await apiFetch<HabilitacionApi[]>("/servicios");
    return {
      total: habilitaciones.reduce((suma, h) => suma + h.cupoTotal, 0),
      usado: habilitaciones.reduce((suma, h) => suma + h.consumido, 0),
    };
  },

  async consultar(servicioId: string, dato: string): Promise<RespuestaConsulta> {
    try {
      const respuesta = await apiFetch<{ mensaje: string; datos?: unknown }>(`/consultas/${encodeURIComponent(servicioId)}`, {
        method: "POST",
        // El backend acepta solo «web» o «api».
        body: { dato, origen: "web" },
      });
      // «datos» llega como objeto JSON; la vista trabaja con texto JSON.
      const datos = respuesta.datos == null ? null : typeof respuesta.datos === "string" ? respuesta.datos : JSON.stringify(respuesta.datos);
      return { estado: "ok", resumen: respuesta.mensaje, datos, cupo: await this.cupo() };
    } catch (error) {
      if (error instanceof ApiError && error.status === 409 && error.code === "cupo_agotado") {
        return { estado: "cupo-agotado", cupo: await this.cupo() };
      }
      if (error instanceof ApiError && error.status === 502) {
        return { estado: "fallo-proveedor", cupo: await this.cupo() };
      }
      throw error;
    }
  },

  resumenPdf(resumen: ResumenPdf): Promise<Blob> {
    return apiFetchBlob("/consultas/resumen-pdf", resumen);
  },

  async detalle(id: string): Promise<DetalleConsulta> {
    const f = await apiFetch<DetalleConsultaApi>(`/consultas/historial/${encodeURIComponent(id)}`);
    return {
      id: f.id,
      fecha: f.ocurridoEn,
      servicioId: f.servicioCodigo,
      servicio: f.servicioNombre,
      usuario: f.usuario,
      nombreUsuario: f.nombreUsuario ?? undefined,
      origen: f.origen,
      resultado: f.resultado as RegistroHistorial["resultado"],
      precioCobrado: f.precioCobrado,
      dato: f.contenido?.dato ?? null,
      datos: f.contenido?.datos ?? null,
      respuesta: f.contenido?.respuesta ?? null,
    };
  },

  async historial(filtros: FiltrosHistorial = {}): Promise<Historial> {
    const q = new URLSearchParams();
    if (filtros.desde) q.set("desde", inicioDelDia(filtros.desde));
    if (filtros.hasta) q.set("hasta", finDelDia(filtros.hasta));
    if (filtros.servicioId) q.set("servicio", filtros.servicioId);
    if (filtros.resultado) q.set("resultado", filtros.resultado);
    if (filtros.companiaId) q.set("tenantId", filtros.companiaId);
    q.set("tamano", String(TAMANO_PAGINA));
    // El servidor pagina de a 100: se piden todas las páginas para que «Todo el historial» no se corte.
    const filas: ItemHistorialApi[] = [];
    let recortado = false;
    for (let pagina = 1; pagina <= MAXIMO_PAGINAS; pagina++) {
      q.set("pagina", String(pagina));
      const lote = await apiFetch<ItemHistorialApi[]>(`/consultas/historial?${q.toString()}`);
      filas.push(...lote);
      if (lote.length < TAMANO_PAGINA) break;
      recortado = pagina === MAXIMO_PAGINAS;
    }
    // Si entra una consulta mientras se pagina, las páginas se corren y una fila llega dos veces.
    const unicas = [...new Map(filas.map((f) => [f.id, f])).values()];
    const registros: Historial = unicas.map((f) => ({
      id: f.id,
      fecha: f.ocurridoEn,
      servicioId: f.servicioCodigo,
      servicio: f.servicioNombre,
      usuario: f.usuario,
      nombreUsuario: f.nombreUsuario ?? undefined,
      companiaId: f.tenantId,
      compania: f.cliente ?? undefined,
      origen: f.origen,
      desde: f.desde ?? undefined,
      placa: f.placa ?? undefined,
      precioCobrado: f.precioCobrado ?? undefined,
      resultado: f.resultado as RegistroHistorial["resultado"],
      motivo: f.motivo ?? undefined,
      motivoTexto: f.motivoTexto ?? undefined,
    }));
    if (recortado) registros.recortado = true;
    return registros;
  },
};
