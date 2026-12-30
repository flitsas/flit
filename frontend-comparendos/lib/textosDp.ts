// DP 2.0: el contrato con /textos-dp (services/core-comparendos/…/TextosDpEndpoints.cs). Si un campo cambia allá, cambia aquí: lo comprueba
// ContratoPantallaDp2Tests. Fechas como aaaa-mm-dd; las enumeraciones, con su nombre de la API (etiquetas en lib/etiquetas.ts).
import { apiFetch, apiGetBlob } from "@/lib/api";

/** Los argumentos, en el orden en que salen en la carta. */
export type Letra = "A" | "B" | "C" | "D" | "E" | "F" | "G" | "H" | "I" | "J";

export interface BloqueTexto {
  clave: string;
  grupo: string;
  nombre: string;
  ayuda: string | null;
  texto: string;
  /** El texto vigente de FLIT, para comparar y para restaurarlo. */
  textoFlit: string | null;
  /** Lo que se puede insertar en ese bloque (`{{empresa.nombre}}`). */
  variables: string[];
  /** Puede quedar vacío: ese párrafo no sale. */
  opcional: boolean;
  /** Cada renglón es un punto o un párrafo aparte. */
  porRenglon: boolean;
}

export interface ArgumentoTexto {
  letra: Letra;
  activo: boolean;
  corto: string;
  titulo: string;
  norma: string;
  /** Cuándo aplica: lo decide FLIT y no se edita. */
  condicion: string;
  fundamento: string[];
  peticion: string;
  pruebas: string[];
  igualAFlit: boolean;
}

export interface VersionTextoResumen {
  id: string;
  numero: number;
  estado: string;
  esDeFlit: boolean;
  nota: string | null;
  creadaEn: string;
  aprobadaEn: string | null;
  aprobadaPor: string | null;
  retiradaEn: string | null;
  /** Cambia cada vez que se guarda el borrador. Se devuelve al guardar y al aprobar: nadie pisa ni aprueba lo que no leyó. */
  revision: string;
}

export interface VersionTexto {
  version: VersionTextoResumen;
  argumentos: ArgumentoTexto[];
  bloques: BloqueTexto[];
  /** Lo que se puede insertar en el fundamento, la petición y las pruebas de un argumento. */
  variablesArgumento: string[];
}

export interface EstadoTextos {
  /** Con lo que salen hoy las cartas. Vacío = no sale ninguna. */
  vigente: VersionTextoResumen | null;
  borrador: VersionTextoResumen | null;
  /** La aprobada de FLIT, para comparar con ella o partir de ella. */
  flit: VersionTextoResumen | null;
  /** La empresa tiene versión propia y FLIT aprobó después una más nueva que la que le sirvió de base. */
  flitMejoro: boolean;
  historial: VersionTextoResumen[];
  puedeAprobar: boolean;
}

export interface PedidoBorradorTexto {
  /** De qué versión copiar. Vacío = de la vigente. */
  desdeId: string | null;
}

export interface DatosTexto {
  contenido: ContenidoTexto;
  nota: string | null;
  /** La del borrador que se leyó. Si otra persona lo cambió, responde 409. */
  revision: string;
}

export interface PedidoAprobarTexto {
  nota: string;
  /** La del borrador que se leyó. Si otra persona lo cambió, responde 409. */
  revision: string;
}
/** Lo que se guarda en un borrador: los argumentos sin su condición, que no se edita, y los bloques por clave. */
export interface ContenidoTexto {
  argumentos: Omit<ArgumentoTexto, "condicion" | "igualAFlit">[];
  bloques: Record<string, string>;
}

/** Un propietario de la empresa y si entrega sus vehículos a terceros. Es el valor con el que sale la carta. */
export interface FlotaPropietario {
  /** Solo dígitos y sin el de verificación: con él se guarda el cambio. */
  nit: string;
  nombre: string | null;
  /** Es el NIT de la propia empresa. */
  esLaEmpresa: boolean;
  /** Vacío = no se sabe, y la carta no dice quién tenía los vehículos. */
  tipoFlota: TipoFlota | null;
}

export interface CambioFlota {
  nit: string;
  tipoFlota: TipoFlota | null;
}

export type TipoFlota = "Arrendada" | "Propia";

/** `empresa`: la propia. `flit`: la de FLIT, solo para el SuperAdmin. */
export type AlcanceTexto = "empresa" | "flit";
export type FormatoTexto = "carta" | "insistencia";

const RUTA = "/textos-dp";
const alcance = (a: AlcanceTexto) => ({ alcance: a === "flit" ? "flit" : undefined });

export const textosDp = {
  /** `empresa`: la que mira el SuperAdmin. Quien es de una empresa siempre ve la suya. */
  estado: (a: AlcanceTexto, signal?: AbortSignal, empresa?: string) => apiFetch<EstadoTextos>(RUTA, { signal, query: { ...alcance(a), empresa } }),
  version: (id: string, signal?: AbortSignal) => apiFetch<VersionTexto>(`${RUTA}/versiones/${id}`, { signal }),
  crearBorrador: (a: AlcanceTexto, desdeId: string | null) => apiFetch<VersionTexto>(`${RUTA}/borrador`, { method: "POST", query: alcance(a), body: { desdeId } satisfies PedidoBorradorTexto }),
  guardarBorrador: (a: AlcanceTexto, datos: DatosTexto) => apiFetch<VersionTexto>(`${RUTA}/borrador`, { method: "PUT", query: alcance(a), body: datos }),
  /** `revision`: la del borrador que se leyó. Si alguien lo cambió o lo aprobó, responde 409 y no borra nada. */
  descartarBorrador: (a: AlcanceTexto, revision: string) => apiFetch<void>(`${RUTA}/borrador`, { method: "DELETE", query: { ...alcance(a), revision } }),
  aprobar: (a: AlcanceTexto, nota: string, revision: string) => apiFetch<EstadoTextos>(`${RUTA}/borrador/aprobar`, { method: "POST", query: alcance(a), body: { nota, revision } satisfies PedidoAprobarTexto }),
  usarFlit: () => apiFetch<EstadoTextos>(`${RUTA}/usar-flit`, { method: "POST" }),
  vistaPrevia: (id: string, formato: FormatoTexto, signal?: AbortSignal) => apiGetBlob(`${RUTA}/versiones/${id}/vista-previa.pdf`, { formato }, signal),
  vistaPreviaCorreo: (id: string, formato: FormatoTexto, signal?: AbortSignal) => apiFetch<{ asunto: string; html: string }>(`${RUTA}/versiones/${id}/vista-previa-correo`, { signal, query: { formato } }),
  flotas: (signal?: AbortSignal, empresa?: string) => apiFetch<FlotaPropietario[]>(`${RUTA}/tipo-flota`, { signal, query: { empresa } }),
  guardarFlota: (cambio: CambioFlota) => apiFetch<FlotaPropietario[]>(`${RUTA}/tipo-flota`, { method: "PUT", body: cambio }),
};
