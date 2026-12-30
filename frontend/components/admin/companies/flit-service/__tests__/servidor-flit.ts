// Servidor simulado del servicio FLIT por compañía (HU #15299): responde a `fetch` según contrato-f3-f4 §2.1.
import { vi } from "vitest";
import type { FlitServiceTariff } from "@/lib/api/admin-company-flit-service";

export const COMPANIA = "t1";
export const RUTA_ANIOS = "/api/v1/admin/plataforma/company-tariff-years";
export const ruta = (anio = 2026, compania = COMPANIA) =>
  `/api/v1/admin/companies/${compania}/flit-service-tariffs/${anio}`;

export function tipo(over: Partial<FlitServiceTariff> = {}): FlitServiceTariff {
  return {
    procedureTypeId: "p1",
    code: "MATRICULA",
    name: "Matrícula inicial",
    family: "MATRICULAS",
    isActive: true,
    amountCop: null,
    rowVersion: null,
    updatedAt: null,
    ...over,
  };
}
export const conValor = (amountCop: number, over: Partial<FlitServiceTariff> = {}) =>
  tipo({ amountCop, rowVersion: 1, updatedAt: "2026-03-01T15:00:00Z", ...over });

/** Tres tipos, uno por familia: con valor, sin costo y sin valor. */
export const tresTipos = () => [
  conValor(111),
  tipo({ procedureTypeId: "p2", code: "PRENDA", name: "Inscripción de prenda", family: "OTROS" }),
  conValor(0, { procedureTypeId: "p3", code: "TRASPASO", name: "Traspaso estándar", family: "TRASPASO" }),
];

export const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? "" : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

export interface Envio {
  procedureTypeId: string;
  amountCop: number | null;
  rowVersion: number | null;
}

/** Promesa que la prueba resuelve cuando quiere. */
export function pendiente<T>() {
  let resolver!: (valor: T) => void;
  const promesa = new Promise<T>((r) => {
    resolver = r;
  });
  return { promesa, resolver };
}

export function crearServidorFlit() {
  const llamadas: { metodo: string; ruta: string; cuerpo: unknown }[] = [];
  const estado = {
    anioEnCurso: 2026,
    anios: [2025, 2026],
    /** Por `compañía/año`. */
    tipos: { "t1/2026": tresTipos(), "t1/2025": [tipo()] } as Record<string, FlitServiceTariff[]>,
  };
  /** Respuesta fija por «MÉTODO ruta»; gana sobre el comportamiento normal. */
  const fijas = new Map<string, () => Response | Promise<Response>>();

  const simulado = vi.fn(async (entrada: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(entrada), "http://localhost");
    const metodo = init.method ?? "GET";
    const cuerpo: unknown = init.body ? JSON.parse(String(init.body)) : undefined;
    llamadas.push({ metodo, ruta: url.pathname, cuerpo });
    const fija = fijas.get(`${metodo} ${url.pathname}`);
    if (fija) return fija();
    if (metodo === "GET" && url.pathname === RUTA_ANIOS) {
      return json(200, {
        timeZone: "America/Bogota",
        currentYear: estado.anioEnCurso,
        items: estado.anios.map((year) => ({ id: `a${year}`, year, createdAt: "2026-01-01T00:00:00Z" })),
      });
    }
    const m = /\/companies\/([^/]+)\/flit-service-tariffs\/(\d+)$/.exec(url.pathname);
    if (!m) return json(404, { error: "sin_simular" });
    const clave = `${m[1]}/${m[2]}`;
    const tipos = estado.tipos[clave] ?? [];
    if (metodo === "PUT") {
      const { items } = cuerpo as { items: Envio[] };
      if (items.some((i) => (tipos.find((t) => t.procedureTypeId === i.procedureTypeId)?.rowVersion ?? null) !== i.rowVersion)) {
        return json(409, { error: "conflicto_concurrencia" });
      }
      estado.tipos[clave] = tipos
        .map((t) => {
          const i = items.find((x) => x.procedureTypeId === t.procedureTypeId);
          if (!i) return t;
          const vacio = i.amountCop === null;
          return {
            ...t,
            amountCop: i.amountCop,
            rowVersion: vacio ? null : (t.rowVersion ?? 0) + 1,
            updatedAt: vacio ? null : "2026-12-29T15:00:00Z",
          };
        })
        .filter((t) => t.isActive || t.amountCop !== null);
    }
    return json(200, { tenantId: m[1], companyName: "Gestora", year: Number(m[2]), items: estado.tipos[clave] ?? [] });
  });

  return {
    llamadas,
    estado,
    fijas,
    fetch: simulado,
    contar: (metodo: string, r: string) => llamadas.filter((l) => l.metodo === metodo && l.ruta === r).length,
    /** Lo enviado en cada PUT, en orden. */
    envios: () => llamadas.filter((l) => l.metodo === "PUT").map((l) => (l.cuerpo as { items: Envio[] }).items),
  };
}
