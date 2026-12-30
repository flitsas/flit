// DP 2.0: el contrato con /membrete (services/core-comparendos/…/MembreteEndpoints.cs). Si un campo cambia allá, cambia aquí: lo comprueba
// ContratoPantallaDp2Tests. Fechas como aaaa-mm-dd; las enumeraciones, con su nombre de la API (etiquetas en lib/etiquetas.ts).
import { apiFetch, apiGetBlob } from "@/lib/api";

/** Cada imagen del membrete, con su nombre en la dirección: `encabezado`, `pie`, `fondo`, `encabezado-correo`, `pie-correo`. */
export interface ImagenMembrete {
  pieza: string;
  archivoId: string;
  /** Dentro de la aplicación (con sesión). */
  url: string;
}

export interface Membrete {
  id: string;
  numero: number;
  estado: string;
  imagenes: ImagenMembrete[];
  margenSuperiorMm: number | null;
  margenInferiorMm: number | null;
  textoPieDocumento: string | null;
  colorCorreo: string | null;
  textoPieCorreo: string | null;
  creadoEn: string;
  publicadoEn: string | null;
  publicadoPor: string | null;
  retiradoEn: string | null;
  /** Cambia cada vez que se guarda el borrador. Va de vuelta al publicar y al descartar. */
  revision: string;
}

/** Se publica lo que se vio. */
export interface PedidoPublicarMembrete {
  /** La del borrador que se leyó. Si otra persona lo cambió, responde 409. */
  revision: string;
}

export interface EstadoMembrete {
  /** Vacío = la empresa sale con el de FLIT. */
  publicado: Membrete | null;
  borrador: Membrete | null;
  historial: Membrete[];
  /** Renting conserva el suyo y no usa esta pantalla. */
  esRenting: boolean;
  puedeEditar: boolean;
}

export interface DatosMembrete {
  margenSuperiorMm: number | null;
  margenInferiorMm: number | null;
  textoPieDocumento: string | null;
  colorCorreo: string | null;
  textoPieCorreo: string | null;
}
/** Las imágenes que puede llevar un membrete. `fondo` (página completa) reemplaza a `encabezado` y `pie`. */
export type PiezaMembrete = "encabezado" | "pie" | "fondo" | "encabezado-correo" | "pie-correo";

const RUTA = "/membrete";

export const membrete = {
  estado: (empresa?: string, signal?: AbortSignal) => apiFetch<EstadoMembrete>(RUTA, { signal, query: { empresa } }),
  crearBorrador: () => apiFetch<Membrete>(`${RUTA}/borrador`, { method: "POST" }),
  guardarBorrador: (datos: DatosMembrete) => apiFetch<Membrete>(`${RUTA}/borrador`, { method: "PUT", body: datos }),
  /** `revision`: la del borrador que se leyó. Si alguien lo cambió o lo publicó, responde 409 y no borra nada. */
  descartarBorrador: (revision: string) => apiFetch<void>(`${RUTA}/borrador`, { method: "DELETE", query: { revision } }),
  subirImagen: (pieza: PiezaMembrete, archivo: File) => {
    const form = new FormData();
    form.append("archivo", archivo);
    return apiFetch<Membrete>(`${RUTA}/borrador/imagenes/${pieza}`, { method: "POST", body: form });
  },
  quitarImagen: (pieza: PiezaMembrete) => apiFetch<Membrete>(`${RUTA}/borrador/imagenes/${pieza}`, { method: "DELETE" }),
  publicar: (revision: string) => apiFetch<EstadoMembrete>(`${RUTA}/borrador/publicar`, { method: "POST", body: { revision } satisfies PedidoPublicarMembrete }),
  retirar: () => apiFetch<EstadoMembrete>(`${RUTA}/retirar`, { method: "POST" }),
  vistaPrevia: (id: string, signal?: AbortSignal) => apiGetBlob(`${RUTA}/${id}/vista-previa.pdf`, undefined, signal),
  vistaPreviaCorreo: (id: string, signal?: AbortSignal) => apiFetch<{ asunto: string; html: string }>(`${RUTA}/${id}/vista-previa-correo`, { signal }),
};
