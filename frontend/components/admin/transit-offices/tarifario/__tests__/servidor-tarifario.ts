// Servidor simulado del tarifario del organismo (HU #15295): responde a `fetch` según el contrato de core-api.
import { vi } from "vitest";
import type { OtTariffImport, OtTariffRow } from "@/lib/api/admin-ot-tarifario";

export const OT = "ot-1";
export const RUTA_ANIOS = "/api/v1/admin/plataforma/company-tariff-years";
export const rutaTarifas = (anio: number, resto = "") => `/api/v1/admin/transit-offices/${OT}/tariffs/${anio}${resto}`;

export function fila(over: Partial<OtTariffRow> = {}): OtTariffRow {
  return {
    id: "f1",
    transitOfficeId: OT,
    year: 2026,
    templateProcedureCode: "TRASPASO",
    procedureName: "Traspaso",
    variant: "",
    vehicleTariffClassId: "c1",
    vehicleClassCode: "CARRO",
    documentName: "Traspaso de propiedad",
    flitTypeRaw: "TRASPASO_STANDARD",
    procedureTypeId: "p1",
    organismRightsCop: 100000,
    ministryRightsCop: 20000,
    runtRightsCop: 30000,
    cuplCop: null,
    licenseOrPlateCop: 5000,
    plateSpeciesCop: null,
    plateIssueCop: null,
    provisionalPermitCop: null,
    taxiStickersCop: null,
    operationCardCop: null,
    totalCop: 155000,
    conceptsSumCop: 155000,
    controlStatus: "OK",
    sourcePage: "3",
    observation: null,
    rowVersion: 1,
    ...over,
  };
}

/** Lote con los campos de hoy más `controlNoOkCount`. */
export function lote(over: Partial<OtTariffImport> = {}): OtTariffImport {
  return {
    id: "l1",
    importId: "l1",
    transitOfficeId: OT,
    year: 2026,
    sourceFilename: "tarifas.xlsx",
    sourceTitle: "Tarifas Funza 2026 (código 25286)",
    sourceOfficeCode: "25286",
    status: "preview",
    rowCount: 40,
    insertedCount: 12,
    updatedCount: 21,
    retiredCount: 3,
    sinTipoActivoCount: 9,
    varianteCount: 7,
    controlNoOkCount: 38,
    createdAt: "2026-12-29T15:00:00Z",
    confirmedAt: null,
    ...over,
  };
}

export const json = (status: number, body?: unknown) =>
  new Response(body === undefined ? "" : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

export interface Llamada {
  metodo: string;
  ruta: string;
  cuerpo: BodyInit | null | undefined;
}

export function crearServidor() {
  const llamadas: Llamada[] = [];
  const estado = {
    anios: { timeZone: "America/Bogota", currentYear: 2026, items: [2025, 2026].map((year) => ({ id: `a${year}`, year, createdAt: "2026-01-01T00:00:00Z" })) },
    filas: { 2026: [fila()] } as Record<number, OtTariffRow[]>,
    lotes: {} as Record<number, OtTariffImport[]>,
    cobra: {} as Record<number, boolean>,
  };
  /** Respuesta fija por «MÉTODO ruta»; gana sobre el comportamiento normal. */
  const fijas = new Map<string, () => Response | Promise<Response>>();

  const fetchSimulado = vi.fn(async (entrada: RequestInfo | URL, init: RequestInit = {}) => {
    const url = new URL(String(entrada));
    const metodo = init.method ?? "GET";
    llamadas.push({ metodo, ruta: url.pathname, cuerpo: init.body });
    const fija = fijas.get(`${metodo} ${url.pathname}`);
    if (fija) return fija();
    if (metodo === "GET" && url.pathname === RUTA_ANIOS) return json(200, estado.anios);
    const m = /\/tariffs\/(\d+)(\/imports)?$/.exec(url.pathname);
    if (metodo === "GET" && m) {
      const anio = Number(m[1]);
      return m[2]
        ? json(200, { items: estado.lotes[anio] ?? [] })
        : json(200, { transitOfficeId: OT, year: anio, chargesTaxOrSemaforizacion: estado.cobra[anio] ?? false, items: estado.filas[anio] ?? [] });
    }
    const marca = /\/tariffs\/(\d+)\/settings$/.exec(url.pathname);
    if (metodo === "PUT" && marca) {
      const anio = Number(marca[1]);
      const { chargesTaxOrSemaforizacion } = JSON.parse(String(init.body)) as { chargesTaxOrSemaforizacion: boolean };
      estado.cobra[anio] = chargesTaxOrSemaforizacion;
      return json(200, { id: "s1", transitOfficeId: OT, year: anio, chargesTaxOrSemaforizacion });
    }
    const correccion = /\/tariffs\/(\d+)\/rows\/([^/]+)$/.exec(url.pathname);
    if (metodo === "PATCH" && correccion) {
      const filas = estado.filas[Number(correccion[1])] ?? [];
      const i = filas.findIndex((f) => f.id === correccion[2]);
      const { totalCop, rowVersion } = JSON.parse(String(init.body)) as { totalCop: number; rowVersion: number };
      if (i < 0) return json(404, { error: "fila_no_encontrada" });
      if (filas[i].rowVersion !== rowVersion) return json(409, { error: "conflicto_concurrencia" });
      const controlStatus = totalCop === 0 ? "TOTAL EN CERO" : "SIN DESGLOSE";
      filas[i] = { ...filas[i], totalCop, controlStatus, rowVersion: rowVersion + 1 };
      return json(200, filas[i]);
    }
    return json(404, { error: "sin_simular" });
  });

  return {
    llamadas,
    estado,
    fijas,
    fetch: fetchSimulado,
    contar: (metodo: string, ruta: string) => llamadas.filter((l) => l.metodo === metodo && l.ruta === ruta).length,
  };
}
