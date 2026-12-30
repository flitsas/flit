// Servidor simulado de la cotización (HU #15307, #15308 y #15311): responde a `fetch` según contrato-f3-f4 §4 con sus
// enmiendas y contrato-f5-f7 §1 y §3. Valores ficticios; sin placas, documentos ni personas.
// Uso de ejemplo:
//   const servidor = crearServidorCotizacion();
//   servidor.estado.vigentes.set("inst-1", cotizacion());
//   vi.stubGlobal("fetch", servidor.fetch);
import { vi } from "vitest";
import type {
  QuoteDto,
  QuoteSimulationDto,
  ResultadoCotizacion,
  RubroCotizacion,
} from "@/lib/api/tramites-cotizacion";

export const RUTA_SIMULACION = "/api/v1/admin/plataforma/quote-simulations";
export const rutaCotizacion = (instanceId = "inst-1") => `/api/v1/tramites/instances/${instanceId}/quote`;

const RUBROS: Record<string, Pick<RubroCotizacion, "group" | "label" | "source">> = {
  organism: { group: "procedure_cost", label: "Organismo", source: "Tarifario del organismo" },
  retention: { group: "procedure_cost", label: "Retención", source: "Fasecolda y valor de venta" },
  flit_service: { group: "procedure_cost", label: "Servicio", source: "Servicio FLIT" },
  soat: { group: "enable_procedure", label: "SOAT", source: "Tabla SOAT" },
  fines: { group: "enable_procedure", label: "Multas", source: "Consulta de comparendos" },
};

export const rubro = (concept: string, over: Partial<RubroCotizacion> = {}): RubroCotizacion => ({
  ...(RUBROS[concept] ?? { group: "procedure_cost", label: concept, source: "Otra fuente" }),
  concept,
  status: "calculated",
  amountCop: 1_000,
  reasonCode: null,
  warning: null,
  ...over,
});

export const CLASES = [
  { id: "c1", code: "CARRO", name: "Carro" },
  { id: "c2", code: "MOTO", name: "Moto" },
];

const comun = (): Omit<ResultadoCotizacion, "quotedAt" | "simulatedAt" | "fines" | "reconciliation"> => ({
  tariffYear: 2026,
  // A propósito no es la suma de los rubros: la pantalla no lo recalcula.
  totalCop: 777_777,
  transitOffice: { id: "ot1", name: "Tránsito de Prueba" },
  runtClass: "AUTOMOVIL",
  canonicalClass: CLASES[0],
  saleCop: 30_000_000,
  appraisalCop: 28_000_000,
  saleBelowAppraisal: false,
  taxOrSemaforizacionNotice: false,
  hasFines: false,
  lines: [
    rubro("organism", { amountCop: 250_000 }),
    rubro("retention", { amountCop: 300_000 }),
    rubro("flit_service", { amountCop: 0 }),
    rubro("soat", { status: "not_applicable", amountCop: null, reasonCode: "soat_vigente" }),
    rubro("fines", { status: "not_applicable", amountCop: null, reasonCode: "sin_comparendos" }),
  ],
  organismBreakdown: [
    { concept: "Derechos del organismo", amountCop: 200_000 },
    { concept: "Derechos RUNT", amountCop: 50_000 },
    { concept: "Especie venal", amountCop: null },
  ],
  matrix: {
    classes: CLASES,
    rows: [
      {
        procedureTypeId: "t1",
        name: "Traspaso",
        cells: [
          { classId: "c1", totalCop: 250_000, used: true },
          { classId: "c2", totalCop: 120_000, used: false },
        ],
      },
      { procedureTypeId: "t2", name: "Matrícula inicial", cells: [{ classId: "c1", totalCop: 410_000, used: false }] },
    ],
  },
  additionalCharges: [],
  finesSources: [
    { kind: "vehicle", status: "answered", reasonCode: null, count: 0, amountCop: 0 },
    { kind: "buyer", status: "answered", reasonCode: null, count: 0, amountCop: 0 },
    { kind: "seller", status: "answered", reasonCode: null, count: 0, amountCop: 0 },
  ],
});

export const cotizacion = (over: Partial<QuoteDto> = {}): QuoteDto => ({
  ...comun(),
  id: "q1",
  procedureInstanceId: "inst-1",
  quotedAt: "2026-03-05T15:30:00Z",
  frozenAt: null,
  canRequote: true,
  fines: [],
  reconciliation: null,
  ...over,
});

export const simulacion = (over: Partial<QuoteSimulationDto> = {}): QuoteSimulationDto => ({
  ...comun(),
  simulatedAt: "2026-03-05T15:30:00Z",
  procedureType: { id: "t1", name: "Traspaso" },
  company: { id: "g1", name: "Gestora de Prueba" },
  ...over,
});

export const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? "" : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

/** Para dejar una respuesta en espera: `servidor.fijas.set("POST …", () => espera.promesa)`. */
export function pendiente<T>() {
  let resolver!: (valor: T) => void;
  const promesa = new Promise<T>((r) => {
    resolver = r;
  });
  return { promesa, resolver };
}

/** Sesión con esos permisos; sin argumentos, cierra la sesión. */
export function entrarCon(...permissions: string[]) {
  document.cookie = permissions.length
    ? `flit_token=h.${btoa(JSON.stringify({ sub: "u1", roles: [], permissions }))}.s; path=/`
    : "flit_token=; path=/; Max-Age=0";
}

export function crearServidorCotizacion() {
  const llamadas: { metodo: string; ruta: string; tenant: string | null; cuerpo: unknown }[] = [];
  const estado = {
    /** Interruptor CG-1: apagado, el POST da 503 y el GET sigue respondiendo. */
    habilitada: true,
    /** Trámites que existen, con su estado. */
    tramites: new Map<string, string>([["inst-1", "borrador"]]),
    vigentes: new Map<string, QuoteDto>(),
    /** Lo que calcula la próxima cotización o simulación. */
    proxima: {} as Partial<QuoteDto>,
    proximaSimulacion: {} as Partial<QuoteSimulationDto>,
  };
  /** Respuestas forzadas por `MÉTODO ruta`. */
  const fijas = new Map<string, () => Response | Promise<Response>>();
  let siguiente = 2;

  function cotizar(id: string, cuerpo: { currentQuoteId?: string | null } | undefined): Response {
    if (!estado.habilitada) return json(503, { error: "cotizacion_no_habilitada" });
    if (estado.tramites.get(id) !== "borrador") return json(409, { error: "cotizacion_solo_borrador" });
    if ((cuerpo?.currentQuoteId ?? null) !== (estado.vigentes.get(id)?.id ?? null)) {
      return json(409, { error: "conflicto_concurrencia" });
    }
    const nueva = cotizacion({ id: `q${siguiente++}`, procedureInstanceId: id, ...estado.proxima });
    estado.vigentes.set(id, nueva);
    return json(200, nueva);
  }

  const simulado = vi.fn(async (entrada: RequestInfo | URL, init: RequestInit = {}) => {
    const { pathname: ruta } = new URL(String(entrada), "http://localhost");
    const metodo = init.method ?? "GET";
    const cuerpo: unknown = init.body ? JSON.parse(String(init.body)) : undefined;
    llamadas.push({ metodo, ruta, tenant: new Headers(init.headers).get("X-Tenant-Id"), cuerpo });
    const fija = fijas.get(`${metodo} ${ruta}`);
    if (fija) return fija();

    if (metodo === "POST" && ruta === RUTA_SIMULACION) {
      if (!estado.habilitada) return json(503, { error: "cotizacion_no_habilitada" });
      if (!(cuerpo as { plate?: string } | undefined)?.plate) return json(422, { error: "simulacion_requiere_placa" });
      return json(200, simulacion(estado.proximaSimulacion));
    }
    const id = /^\/api\/v1\/tramites\/instances\/([^/]+)\/quote$/.exec(ruta)?.[1];
    if (!id) return json(404, { error: "sin_simular" });
    if (!estado.tramites.has(id)) return json(404, { error: "tramite_no_encontrado" });
    if (metodo === "POST") return cotizar(id, cuerpo as { currentQuoteId?: string | null });
    const vigente = estado.vigentes.get(id);
    if (!vigente) return json(404, { error: "cotizacion_no_encontrada" });
    return json(200, { ...vigente, canRequote: estado.tramites.get(id) === "borrador" });
  });

  return {
    llamadas,
    estado,
    fijas,
    fetch: simulado,
    contar: (metodo: string, ruta: string) => llamadas.filter((l) => l.metodo === metodo && l.ruta === ruta).length,
  };
}
