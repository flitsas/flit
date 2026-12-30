// Servidor simulado del tarifario del organismo (HU #15295): responde a `fetch` según el contrato de core-api.
import { vi } from "vitest";
import type { DatosFila, OpcionesTarifario, OtAdditionalCharge, OtTariffImport, OtTariffRow } from "@/lib/api/admin-ot-tarifario";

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
    updatedAt: null,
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

export function cobro(over: Partial<OtAdditionalCharge> = {}): OtAdditionalCharge {
  return {
    id: "c1",
    transitOfficeId: OT,
    year: 2026,
    concept: "Derechos municipales",
    applies: "SI",
    proceduresText: "Todos, menos matrícula inicial",
    vehicleTariffClassId: null,
    vehicleClassCode: "TODAS",
    valueType: "FIJO",
    amountCop: 58600,
    rate: null,
    observation: null,
    isNotice: true,
    origin: "import",
    updatedAt: "2026-12-29T15:00:00Z",
    rowVersion: 1,
    ...over,
  };
}

export const RUTA_CLASES = "/api/v1/admin/plataforma/vehicle-tariff-classes";
const CLASES = [
  { id: "k1", code: "CARRO", name: "Automóvil", isActive: true },
  { id: "k2", code: "MOTO", name: "Motocicleta", isActive: true },
  { id: "k3", code: "VIEJA", name: "Clase vieja", isActive: false },
];

export const RUTA_OPCIONES = "/api/v1/admin/plataforma/ot-tariff-options";
/** Catálogos del formulario de filas (HU #15319). */
export const OPCIONES: OpcionesTarifario = {
  procedureCodes: [
    { code: "TRASPASO", name: "Traspaso" },
    { code: "MATRICULA", name: "Matrícula inicial" },
  ],
  vehicleClasses: [
    { id: "c1", code: "CARRO", name: "Automóvil" },
    { id: "c2", code: "MOTO", name: "Motocicleta" },
  ],
  flitTypes: [
    { code: "TRASPASO_STANDARD", name: "Traspaso estándar" },
    { code: "MATRICULA_INICIAL", name: "Matrícula" },
    { code: "SIN TIPO ACTIVO", name: "SIN TIPO ACTIVO" },
    { code: "VARIANTE", name: "VARIANTE" },
  ],
};

const CONCEPTOS = [
  "organismRightsCop", "ministryRightsCop", "runtRightsCop", "cuplCop", "licenseOrPlateCop",
  "plateSpeciesCop", "plateIssueCop", "provisionalPermitCop", "taxiStickersCop", "operationCardCop",
] as const;

const SIN_TIPO = ["SIN TIPO ACTIVO", "VARIANTE"];
const esTipoActivo = (tipo: string) => !SIN_TIPO.includes(tipo) && OPCIONES.flitTypes.some((t) => t.code === tipo);

/** Sin variante, el tipo debe estar activo, ser SIN TIPO ACTIVO o ser el que la fila ya tenía (contrato §2.2). */
const tipoFlitInvalido = (datos: DatosFila, previa?: OtTariffRow) =>
  !datos.variant &&
  (datos.flitTypeRaw === "VARIANTE" ||
    (datos.flitTypeRaw !== "SIN TIPO ACTIVO" && !esTipoActivo(datos.flitTypeRaw) && datos.flitTypeRaw !== previa?.flitTypeRaw));

/** Lo que calcula el servidor al guardar una fila (contrato §2.2 y §3.4). */
function calcularFila(
  datos: DatosFila,
  resto: Pick<OtTariffRow, "id" | "year" | "rowVersion" | "origin">,
  previa?: OtTariffRow,
): OtTariffRow {
  const conceptos = CONCEPTOS.map((c) => datos[c]).filter((v) => v !== null);
  const suma = conceptos.reduce((a, b) => a + b, 0);
  const { totalCop } = datos;
  const variant = datos.variant ?? "";
  const flitTypeRaw = variant ? "VARIANTE" : datos.flitTypeRaw;
  const activo = esTipoActivo(flitTypeRaw);
  const procedureTypeId = activo ? "p1" : previa?.flitTypeRaw === flitTypeRaw ? previa.procedureTypeId : null;
  const controlStatus =
    totalCop === null ? "FALTA TOTAL"
    : totalCop === 0 ? "TOTAL EN CERO"
    : conceptos.length === 0 ? "SIN DESGLOSE"
    : Math.abs(suma - totalCop) <= 2 ? "OK" : "REVISAR";
  return fila({
    ...datos,
    ...resto,
    variant,
    flitTypeRaw,
    procedureTypeId,
    procedureName: datos.procedureName ?? OPCIONES.procedureCodes.find((c) => c.code === datos.templateProcedureCode)?.name ?? null,
    vehicleClassCode: OPCIONES.vehicleClasses.find((c) => c.id === datos.vehicleTariffClassId)?.code ?? "?",
    conceptsSumCop: suma,
    controlStatus,
    flitTypeRecognized: activo || SIN_TIPO.includes(flitTypeRaw),
    isQuotable: procedureTypeId !== null && (totalCop ?? 0) > 0,
    updatedAt: "2026-12-29T16:00:00Z",
  });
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
    cobros: {} as Record<number, OtAdditionalCharge[]>,
    clases: CLASES,
    opciones: OPCIONES,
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
        : json(200, { transitOfficeId: OT, transitOfficeName: "Funza", transitOfficeCode: "25286", year: anio, chargesTaxOrSemaforizacion: estado.cobra[anio] ?? false, items: estado.filas[anio] ?? [] });
    }
    if (metodo === "GET" && url.pathname === RUTA_CLASES) return json(200, estado.clases);
    const detalle = /\/tariffs\/(\d+)\/imports\/([^/]+)$/.exec(url.pathname);
    if (metodo === "GET" && detalle) {
      const encontrado = (estado.lotes[Number(detalle[1])] ?? []).find((l) => l.id === detalle[2]);
      return encontrado ? json(200, encontrado) : json(404, { error: "importacion_no_encontrada" });
    }
    const adicional = /\/tariffs\/(\d+)\/additional-charges(?:\/([^/]+))?$/.exec(url.pathname);
    if (adicional) {
      const anio = Number(adicional[1]);
      const lista = (estado.cobros[anio] ??= []);
      if (metodo === "GET") return json(200, { transitOfficeId: OT, transitOfficeName: "Funza", transitOfficeCode: "25286", year: anio, items: lista });
      const enviado = init.body ? (JSON.parse(String(init.body)) as Partial<OtAdditionalCharge>) : {};
      const guardar = (id: string, rowVersion: number, origin: OtAdditionalCharge["origin"]) =>
        cobro({
          ...enviado,
          id,
          rowVersion,
          origin,
          vehicleClassCode: estado.clases.find((c) => c.id === enviado.vehicleTariffClassId)?.code ?? "TODAS",
          isNotice: enviado.applies !== "NO_APLICA",
        });
      if (metodo === "POST") {
        const nuevo = guardar(`c${lista.length + 100}`, 1, "manual");
        lista.push(nuevo);
        return json(201, nuevo);
      }
      const i = lista.findIndex((c) => c.id === adicional[2]);
      if (i < 0) return json(404, { error: "cobro_no_encontrado" });
      const version = metodo === "DELETE" ? Number(url.searchParams.get("rowVersion")) : enviado.rowVersion;
      if (lista[i].rowVersion !== version) return json(409, { error: "conflicto_concurrencia" });
      if (metodo === "DELETE") {
        lista.splice(i, 1);
        return new Response(null, { status: 204 });
      }
      lista[i] = guardar(lista[i].id, version + 1, lista[i].origin === "import" ? "import_edited" : lista[i].origin);
      return json(200, lista[i]);
    }
    const marca = /\/tariffs\/(\d+)\/settings$/.exec(url.pathname);
    if (metodo === "PUT" && marca) {
      const anio = Number(marca[1]);
      const { chargesTaxOrSemaforizacion } = JSON.parse(String(init.body)) as { chargesTaxOrSemaforizacion: boolean };
      estado.cobra[anio] = chargesTaxOrSemaforizacion;
      return json(200, { id: "s1", transitOfficeId: OT, year: anio, chargesTaxOrSemaforizacion });
    }
    if (metodo === "GET" && url.pathname === RUTA_OPCIONES) return json(200, estado.opciones);
    const deFila = /\/tariffs\/(\d+)\/rows(?:\/([^/]+))?$/.exec(url.pathname);
    if (deFila) {
      const year = Number(deFila[1]);
      const filas = (estado.filas[year] ??= []);
      const enviada = init.body ? (JSON.parse(String(init.body)) as DatosFila & { rowVersion: number }) : null;
      const i = filas.findIndex((f) => f.id === deFila[2]);
      if (metodo !== "POST") {
        const version = metodo === "DELETE" ? Number(url.searchParams.get("rowVersion")) : enviada?.rowVersion;
        if (i < 0) return json(404, { error: "fila_no_encontrada" });
        if (filas[i].rowVersion !== version) return json(409, { error: "conflicto_concurrencia" });
      }
      if (metodo === "DELETE") {
        filas.splice(i, 1);
        return new Response(null, { status: 204 });
      }
      if (enviada) {
        const previa = metodo === "POST" ? undefined : filas[i];
        if (tipoFlitInvalido(enviada, previa)) return json(422, { error: "tipo_flit_invalido" });
        const guardada = calcularFila(
          enviada,
          metodo === "POST"
            ? { id: `n${filas.length + 100}`, year, rowVersion: 1, origin: "manual" }
            : { id: filas[i].id, year, rowVersion: enviada.rowVersion + 1, origin: filas[i].origin === "manual" ? "manual" : "import_edited" },
          previa,
        );
        const repetida = filas.some(
          (f) =>
            f.id !== guardada.id && f.templateProcedureCode === guardada.templateProcedureCode &&
            f.variant === guardada.variant && f.vehicleTariffClassId === guardada.vehicleTariffClassId,
        );
        if (repetida) return json(409, { error: "grano_duplicado" });
        // Solo compiten las filas base con un tipo del catálogo: de ellas sale el precio.
        const mismoTipo = filas.some(
          (f) =>
            f.id !== guardada.id && !f.variant && !guardada.variant && guardada.procedureTypeId !== null &&
            f.flitTypeRaw === guardada.flitTypeRaw && f.vehicleTariffClassId === guardada.vehicleTariffClassId,
        );
        if (mismoTipo) return json(409, { error: "tipo_flit_duplicado" });
        if (metodo === "POST") filas.push(guardada);
        else filas[i] = guardada;
        return json(metodo === "POST" ? 201 : 200, guardada);
      }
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
