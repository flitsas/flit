// Servidor simulado de tramos y tarifas SOAT (HU #15300): responde a `fetch` según contrato-f3-f4 §2.2 y su enmienda 1.
// Los cortes y montos son ficticios; los reales están pendientes de confirmar (P-1).
import { vi } from "vitest";
import type { SoatBand, SoatTariff } from "@/lib/api/admin-plataforma-tarifas-soat";

export const RUTA_ANIOS = "/api/v1/admin/plataforma/company-tariff-years";
export const RUTA_TRAMOS = "/api/v1/admin/plataforma/soat-displacement-bands";
export const rutaTarifas = (anio = 2026) => `/api/v1/admin/plataforma/soat-renewal-tariffs/${anio}`;

type Tramo = Omit<SoatBand, "hasTariffs">;
export const tramo = (over: Partial<Tramo> = {}): Tramo => ({
  id: "b1",
  code: "BAJO",
  name: "Tramo bajo",
  minCc: 0,
  maxCc: 7,
  isActive: true,
  rowVersion: 1,
  updatedAt: "2026-01-01T00:00:00Z",
  ...over,
});
export const alto = (over: Partial<Tramo> = {}) => tramo({ id: "b2", code: "ALTO", name: "Tramo alto", minCc: 8, maxCc: null, ...over });
export const tarifa = (over: Partial<SoatTariff> = {}): SoatTariff => ({
  vehicleTariffClassId: "c1",
  soatDisplacementBandId: "b1",
  amountCop: 111,
  rowVersion: 1,
  updatedAt: "2026-02-01T00:00:00Z",
  ...over,
});

export const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? "" : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

export function pendiente<T>() {
  let resolver!: (valor: T) => void;
  const promesa = new Promise<T>((r) => {
    resolver = r;
  });
  return { promesa, resolver };
}

interface CambioTarifa {
  vehicleTariffClassId: string;
  soatDisplacementBandId: string;
  amountCop: number | null;
  rowVersion: number | null;
}

export function crearServidorSoat() {
  const llamadas: { metodo: string; ruta: string; cuerpo: unknown }[] = [];
  const estado = {
    anios: [2025, 2026],
    clases: [
      { id: "c1", code: "CARRO", name: "Carro", isActive: true },
      { id: "c2", code: "MOTO", name: "Moto", isActive: true },
    ],
    tramos: [tramo(), alto()],
    tarifas: { 2025: [], 2026: [tarifa()] } as Record<number, SoatTariff[]>,
  };
  const fijas = new Map<string, () => Response | Promise<Response>>();
  let siguiente = 1;

  const conTarifas = (id: string) =>
    Object.values(estado.tarifas).some((lista) => lista.some((t) => t.soatDisplacementBandId === id));
  const publicar = (t: Tramo): SoatBand => ({ ...t, hasTariffs: conTarifas(t.id) });
  const tramos = () => [...estado.tramos].sort((a, b) => a.minCc - b.minCc).map(publicar);
  const seCruza = (t: Pick<Tramo, "id" | "minCc" | "maxCc">) =>
    estado.tramos.some(
      (o) => o.id !== t.id && o.isActive && t.minCc <= (o.maxCc ?? Infinity) && (t.maxCc ?? Infinity) >= o.minCc,
    );

  function escribirTramo(metodo: string, id: string | undefined, cuerpo: Partial<Tramo>): Response {
    if (metodo === "POST") {
      const nuevo = tramo({ ...cuerpo, id: `n${siguiente++}` });
      if (estado.tramos.some((t) => t.code === nuevo.code)) return json(409, { error: "tramo_duplicado" });
      if (seCruza(nuevo)) return json(422, { error: "tramo_traslapado" });
      estado.tramos.push(nuevo);
      return json(201, publicar(nuevo));
    }
    const actual = estado.tramos.find((t) => t.id === id);
    if (!actual) return json(404, { error: "tramo_no_encontrado" });
    if (actual.rowVersion !== cuerpo.rowVersion) return json(409, { error: "conflicto_concurrencia" });
    const nuevo = { ...actual, ...cuerpo, rowVersion: actual.rowVersion + 1 };
    if (conTarifas(actual.id) && (nuevo.minCc !== actual.minCc || nuevo.maxCc !== actual.maxCc)) {
      return json(422, { error: "tramo_con_tarifas" });
    }
    if (nuevo.isActive && seCruza(nuevo)) return json(422, { error: "tramo_traslapado" });
    estado.tramos = estado.tramos.map((t) => (t.id === id ? nuevo : t));
    return json(200, publicar(nuevo));
  }

  function escribirTarifas(anio: number, items: CambioTarifa[]): Response | null {
    const actuales = estado.tarifas[anio] ?? [];
    const misma = (a: CambioTarifa | SoatTariff) => (b: SoatTariff) =>
      a.vehicleTariffClassId === b.vehicleTariffClassId && a.soatDisplacementBandId === b.soatDisplacementBandId;
    for (const [itemIndex, i] of items.entries()) {
      if ((actuales.find(misma(i))?.rowVersion ?? null) !== i.rowVersion) {
        return json(409, { error: "conflicto_concurrencia", itemIndex });
      }
      if (i.amountCop !== null && !estado.tramos.find((t) => t.id === i.soatDisplacementBandId)?.isActive) {
        return json(422, { error: "tramo_inactivo", itemIndex });
      }
      if (i.amountCop !== null && !estado.clases.find((c) => c.id === i.vehicleTariffClassId)?.isActive) {
        return json(422, { error: "clase_inactiva", itemIndex });
      }
    }
    estado.tarifas[anio] = [
      ...actuales.filter((t) => !items.some((i) => misma(i)(t))),
      ...items.flatMap((i) =>
        i.amountCop === null ? [] : [tarifa({ ...i, amountCop: i.amountCop, rowVersion: (i.rowVersion ?? 0) + 1 })],
      ),
    ];
    return null;
  }

  const simulado = vi.fn(async (entrada: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(entrada), "http://localhost");
    const metodo = init.method ?? "GET";
    const cuerpo: unknown = init.body ? JSON.parse(String(init.body)) : undefined;
    llamadas.push({ metodo, ruta: url.pathname, cuerpo });
    const fija = fijas.get(`${metodo} ${url.pathname}`);
    if (fija) return fija();
    if (url.pathname === RUTA_ANIOS) {
      return json(200, {
        timeZone: "America/Bogota",
        currentYear: 2026,
        items: estado.anios.map((year) => ({ id: `a${year}`, year, createdAt: "2026-01-01T00:00:00Z" })),
      });
    }
    if (url.pathname.startsWith(RUTA_TRAMOS)) {
      if (metodo === "GET") return json(200, { items: tramos() });
      return escribirTramo(metodo, url.pathname.slice(RUTA_TRAMOS.length + 1), cuerpo as Partial<Tramo>);
    }
    const m = /\/soat-renewal-tariffs\/(\d+)$/.exec(url.pathname);
    if (!m) return json(404, { error: "sin_simular" });
    const anio = Number(m[1]);
    if (metodo === "PUT") {
      const fallo = escribirTarifas(anio, (cuerpo as { items: CambioTarifa[] }).items);
      if (fallo) return fallo;
    }
    return json(200, { year: anio, classes: estado.clases, bands: tramos(), items: estado.tarifas[anio] ?? [] });
  });

  return {
    llamadas,
    estado,
    fijas,
    fetch: simulado,
    contar: (metodo: string, ruta: string) => llamadas.filter((l) => l.metodo === metodo && l.ruta === ruta).length,
    /** Cuerpos enviados con ese método a esa ruta (o a lo que cuelga de ella). */
    cuerpos: (metodo: string, ruta: string) =>
      llamadas.filter((l) => l.metodo === metodo && l.ruta.startsWith(ruta)).map((l) => l.cuerpo),
  };
}
