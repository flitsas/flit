// Capa de datos de flota (HU #14960) sobre contracts/openapi/impuestos.v1.yaml 1.4.0, relativa a /api/v1/impuestos.
// Cada función pide la ruta del contrato y ADAPTA la respuesta a los tipos internos de lib/flota/tipos.ts, así las
// pantallas no dependen de la forma del cable. Los adaptadores aceptan también la forma interna (respuestas ya adaptadas o
// dobles de prueba), para no romper si el backend se adelanta a un renombre. Un monto null sigue siendo «Sin dato».
import { API_PREFIX, apiFetch, apiGetArchivo } from "@/lib/api";
import { conEmpresa } from "@/lib/empresaSeleccionada";
import type { Departamento, Recibo } from "@/lib/liquidaciones/tipos";
import type {
  Alerta,
  CoberturaContactos,
  ComposicionFlota,
  ContactoEntrada,
  ContactoLiquidacion,
  DescuentosGerencial,
  Ejecucion,
  FilaAuditoria,
  FiltrosGerencial,
  FiltrosPlacas,
  GrupoComposicion,
  Kpi,
  KpisGerencial,
  LiquidarAhoraRespuesta,
  OrigenPlaca,
  Pagina,
  PaginaEjecuciones,
  PagoEntrada,
  PagoHistorial,
  PlacaFlota,
  ProyeccionGerencial,
  ReprocesoRespuesta,
  RespuestaRunt,
  Senal,
  TrabajoCarga,
  VigenciaEjecucion,
  VistaPreviaPagos,
} from "./tipos";
import { PAGE_SIZE_MAXIMO } from "./textos";

const id = (v: string) => encodeURIComponent(v);

export const RUTAS_FLOTA = {
  trabajos: "/liquidaciones/masiva/trabajos",
  trabajo: (t: string) => `/liquidaciones/masiva/trabajos/${id(t)}`,
  reintentarTrabajo: (t: string) => `/liquidaciones/masiva/trabajos/${id(t)}/reintentar`,
  placas: "/liquidaciones/placas",
  ejecuciones: (placa: string) => `/liquidaciones/placas/${id(placa)}/ejecuciones`,
  liquidar: (placa: string) => `/liquidaciones/placas/${id(placa)}/liquidar`,
  reprocesos: "/liquidaciones/reprocesos",
  runt: (l: string, i: string) => `/liquidaciones/${id(l)}/items/${id(i)}/runt`,
  contactos: "/configuracion/contactos",
  contacto: (c: string) => `/configuracion/contactos/${id(c)}`,
  cobertura: "/configuracion/contactos/cobertura",
  pagosObligacion: (o: string) => `/gerencial/obligaciones/${id(o)}/pagos`,
  anularPago: (p: string) => `/gerencial/pagos/${id(p)}/anular`,
  plantillaPagos: "/gerencial/pagos/plantilla",
  analizarPagos: "/gerencial/pagos/importacion/analizar",
  importarPagos: "/gerencial/pagos/importacion",
  kpis: "/gerencial/kpis",
  presupuesto: (anio: number) => `/gerencial/presupuestos/${anio}`,
  descuentos: "/gerencial/descuentos",
  composicion: "/gerencial/composicion",
  auditoria: "/gerencial/auditoria",
  exportarVista: (vista: string, formato: "excel" | "pdf") => `/gerencial/${id(vista)}/${formato}`,
  proyeccion: "/gerencial/proyeccion",
  alertas: "/alertas",
  contadorAlertas: "/alertas/contador",
} as const;

interface Opciones {
  empresa?: string | null;
  signal?: AbortSignal;
}

/** Tope de placas por petición de reproceso (B5). */
export const TOPE_REPROCESO = 5000;

type Crudo = Record<string, unknown>;
const obj = (v: unknown): Crudo => (v && typeof v === "object" ? (v as Crudo) : {});
const num = (v: unknown): number | null => (typeof v === "number" && Number.isFinite(v) ? v : null);
const txt = (v: unknown): string | null => (typeof v === "string" && v !== "" ? v : null);
const lista = (v: unknown): unknown[] => (Array.isArray(v) ? v : []);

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

const departamento = (v: unknown): Departamento | null => {
  const d = obj(v);
  return txt(d.codigo) || txt(d.nombre) ? { codigo: txt(d.codigo) ?? "", nombre: txt(d.nombre) ?? "" } : null;
};

// ── Carga asíncrona ──────────────────────────────────────────────────────────────────────────────────────────────────

/** POST /liquidaciones/masiva/trabajos (202): encola el archivo ya analizado y devuelve el trabajo con su liquidacionId. */
export const encolarCargaMasiva = (f: File, o: Opciones = {}) => apiFetch<TrabajoCarga>(RUTAS_FLOTA.trabajos, { ...o, method: "POST", body: archivo(f) });

export const obtenerTrabajoCarga = (t: string, o: Opciones = {}) => apiFetch<TrabajoCarga>(RUTAS_FLOTA.trabajo(t), o);

/** POST …/trabajos/{id}/reintentar (202): reanuda un trabajo en ERROR con `reintentable` (A2/A4). */
export const reintentarTrabajoCarga = (t: string, o: Opciones = {}) => apiFetch<TrabajoCarga>(RUTAS_FLOTA.reintentarTrabajo(t), { ...o, method: "POST" });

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
    pageSize: f.pageSize ? Math.min(f.pageSize, PAGE_SIZE_MAXIMO) : f.pageSize,
  });
}

/** PlacaFlota 1.4.0 → interna: `origenes` [EXPRESS, LOTE] → «Lote y express»; `resultado` → resultadoStatus; `ejecucionId` estable. */
export function adaptarPlaca(v: unknown): PlacaFlota {
  const r = obj(v);
  const origenes = lista(r.origenes).map(String);
  const origen: OrigenPlaca =
    (txt(r.origen) as OrigenPlaca | null) ?? (origenes.includes("EXPRESS") && origenes.includes("LOTE") ? "AMBOS" : origenes.includes("EXPRESS") ? "EXPRESS" : "LOTE");
  const senales = r.senalesActivas;
  return {
    ...(r as unknown as PlacaFlota),
    origen,
    resultadoStatus: (txt(r.resultadoStatus) ?? txt(r.resultado)) as PlacaFlota["resultadoStatus"],
    departamento: departamento(r.departamento),
    ejecucionId: txt(r.ejecucionId),
    senalesActivas: typeof senales === "boolean" ? (senales ? 1 : 0) : (num(senales) ?? 0),
  };
}

export async function listarPlacas(f: FiltrosPlacas, o: Opciones = {}): Promise<Pagina<PlacaFlota>> {
  const p = await apiFetch<Crudo>(`${RUTAS_FLOTA.placas}${queryPlacas(f)}`, o);
  return { items: lista(p.items).map(adaptarPlaca), total: num(p.total) ?? 0, page: num(p.page) ?? f.page, pageSize: num(p.pageSize) ?? f.pageSize };
}

function adaptarSenal(v: unknown): Senal {
  const s = obj(v);
  const texto = txt(s.texto);
  return {
    tipo: String(s.tipo) as Senal["tipo"],
    dias: num(s.dias),
    texto,
    origen: txt(s.origen) ?? (texto && /propietario anterior/i.test(texto) ? "receipt_other_holder" : null),
  };
}

function adaptarVigencia(v: unknown): VigenciaEjecucion {
  const g = obj(v);
  return {
    periodo: String(g.periodo ?? ""),
    avaluo: num(g.avaluo),
    impuesto: num(g.impuesto),
    sancion: num(g.sancion),
    intereses: num(g.intereses),
    descuentos: num(g.descuentos),
    pagosPrevios: num(g.pagosPrevios),
    totalAPagar: num(g.totalAPagar ?? g.total),
    otrosCargos: lista(g.otrosCargos).map((c) => ({ descripcion: txt(obj(c).descripcion ?? obj(c).concepto) ?? "", monto: num(obj(c).monto ?? obj(c).valor) })),
    vencimiento: txt(g.vencimiento ?? g.fechaLimite),
    referenciaPago: txt(g.referenciaPago ?? g.referencia),
    noLiquidable: g.noLiquidable === true,
    senales: lista(g.senales).map(adaptarSenal),
  };
}

function adaptarRecibo(v: unknown): Recibo {
  const r = obj(v);
  const tipo = txt(r.tipo);
  return {
    id: String(r.id ?? ""),
    tipo: tipo === "PAZ_Y_SALVO" ? "PAZ_Y_SALVO" : tipo === "CONSOLIDADO" ? "CONSOLIDADO" : "VIGENCIA",
    periodos: lista(r.periodos).map(String),
    estado: (txt(r.estado) ?? "GUARDADO") as Recibo["estado"],
    motivo: (txt(r.motivo) as Recibo["motivo"]) ?? null,
  };
}

/**
 * Ejecucion 1.4.0 → interna. `id` es el `ejecucionId` estable del contrato (clave del acordeón y del drill-down de F10);
 * solo los ítems anteriores a 1.4.0 sin intento registrado lo traen null y caen a `{itemId}:{numero}`.
 */
export function adaptarEjecucion(v: unknown): Ejecucion {
  const e = obj(v);
  const contacto = obj(e.contacto);
  const senales = obj(e.senales);
  const liq = obj(e.liquidacion);
  const itemId = String(e.itemId ?? "");
  return {
    id: txt(e.ejecucionId) ?? txt(e.id) ?? `${itemId}:${String(e.numero ?? "")}`,
    numero: num(e.numero) ?? 1,
    disparo: (txt(e.disparo) ?? "CARGA") as Ejecucion["disparo"],
    liquidacion: { id: String(liq.id ?? ""), tipo: liq.tipo === "MASIVA" ? "MASIVA" : "INDIVIDUAL", nombreArchivo: txt(liq.nombreArchivo) },
    itemId,
    iniciadoEn: String(e.iniciadoEn ?? ""),
    terminadoEn: txt(e.terminadoEn),
    estado: String(e.estado) as Ejecucion["estado"],
    resultadoStatus: (txt(e.resultadoStatus) ?? txt(e.resultado)) as Ejecucion["resultadoStatus"],
    statusMotivo: txt(e.statusMotivo) ?? txt(e.resultadoMotivo),
    parcial: e.parcial === true,
    capa: (txt(e.capa) as Ejecucion["capa"]) ?? null,
    errorCodigo: txt(e.errorCodigo),
    errorClase: (txt(e.errorClase) as Ejecucion["errorClase"]) ?? null,
    campoFaltante: txt(e.campoFaltante),
    mensajeAmigable: txt(e.mensajeAmigable),
    errorMensaje: txt(e.errorMensaje),
    departamento: departamento(e.departamento),
    secretaria: (e.secretaria as Ejecucion["secretaria"]) ?? null,
    total: num(e.total),
    vigencias: lista(e.vigencias).map(adaptarVigencia),
    recibos: lista(e.recibos).map(adaptarRecibo),
    ultimoPago: e.ultimoPago ? { vigencia: num(obj(e.ultimoPago).vigencia), fecha: txt(obj(e.ultimoPago).fecha), monto: num(obj(e.ultimoPago).monto) } : null,
    origenDireccion: txt(e.origenDireccion) ?? txt(contacto.origenDireccion),
    origenCorreo: txt(e.origenCorreo) ?? txt(contacto.origenCorreo),
    origenTelefono: txt(e.origenTelefono) ?? txt(contacto.origenTelefono),
    contactoNombre: txt(e.contactoNombre) ?? txt(contacto.nombre),
    tieneRunt: e.tieneRunt === true,
    iniciadoPor: txt(e.iniciadoPor),
    cambioPropietario: e.cambioPropietario === true || senales.cambioPropietario === true,
  };
}

/** GET …/placas/{placa}/ejecuciones (PaginaEjecucionesPlaca): una página, pageSize hasta 100. */
export async function listarEjecuciones(placa: string, page: number, pageSize: number, o: Opciones = {}): Promise<PaginaEjecuciones> {
  const p = await apiFetch<Crudo>(`${RUTAS_FLOTA.ejecuciones(placa)}${query({ page, pageSize: Math.min(pageSize, PAGE_SIZE_MAXIMO) })}`, o);
  return {
    placa: txt(p.placa) ?? placa,
    departamento: departamento(p.departamento ?? obj(p.resumen).departamento),
    items: lista(p.items).map(adaptarEjecucion),
    total: num(p.total) ?? 0,
    page: num(p.page) ?? page,
    pageSize: num(p.pageSize) ?? pageSize,
  };
}

/**
 * Las primeras `cantidad` ejecuciones de la placa («Ver más» acumula de a 20). Hasta 100 es una sola página; por encima se
 * piden páginas de 100 y se unen en orden, porque el contrato rechaza un pageSize mayor (400).
 */
export async function listarEjecucionesHasta(placa: string, cantidad: number, o: Opciones = {}): Promise<PaginaEjecuciones> {
  if (cantidad <= PAGE_SIZE_MAXIMO) return listarEjecuciones(placa, 1, cantidad, o);
  const paginas = await Promise.all(Array.from({ length: Math.ceil(cantidad / PAGE_SIZE_MAXIMO) }, (_, i) => listarEjecuciones(placa, i + 1, PAGE_SIZE_MAXIMO, o)));
  const [primera] = paginas;
  return { ...primera, items: paginas.flatMap((p) => p.items).slice(0, cantidad), page: 1, pageSize: cantidad };
}

/** «Liquidar ahora» / «Verificar pago» (B5, D10.1): 202 con la ejecución LIQUIDAR_AHORA, sin regla del mismo día. */
export const liquidarAhora = (placa: string, o: Opciones = {}) => apiFetch<LiquidarAhoraRespuesta>(RUTAS_FLOTA.liquidar(placa), { ...o, method: "POST" });

/** ResultadoReproceso.rechazadas[].motivo: x-flit-etiquetas del contrato 1.4.0. */
export const MOTIVOS_RECHAZO: Readonly<Record<string, string>> = {
  EN_CURSO: "La placa tiene una liquidación en curso.",
  PLACA_NO_ENCONTRADA: "La placa no es de tu compañía.",
  PLACA_INVALIDA: "La placa no es válida.",
};

export function adaptarReproceso(v: unknown): ReprocesoRespuesta {
  const r = obj(v);
  return {
    aceptadas: num(r.aceptadas) ?? 0,
    rechazadas: lista(r.rechazadas).map((x) => ({ placa: String(obj(x).placa ?? ""), motivo: MOTIVOS_RECHAZO[String(obj(x).motivo)] ?? "No se pudo enviar." })),
  };
}

/** POST /liquidaciones/reprocesos `{placas}` (B5): 200 con aceptadas y rechazadas por placa; más de 5.000, 400 REPROCESO_TOPE. */
export const reprocesarPlacas = async (placas: string[], o: Opciones = {}) =>
  adaptarReproceso(await apiFetch<unknown>(RUTAS_FLOTA.reprocesos, { ...o, method: "POST", body: { placas } }));

export const obtenerRunt = (l: string, i: string, o: Opciones = {}) => apiFetch<RespuestaRunt>(RUTAS_FLOTA.runt(l, i), o);

// ── Contactos por departamento (D2). La ventana, el umbral y la reliquidación viajan en PUT /configuracion (operativa). ──

export async function listarContactos(empresa: string | null, signal?: AbortSignal): Promise<ContactoLiquidacion[]> {
  const r = await apiFetch<unknown>(RUTAS_FLOTA.contactos, { empresa, signal });
  return (Array.isArray(r) ? r : Array.isArray(obj(r).items) ? (obj(r).items as unknown[]) : null) as ContactoLiquidacion[];
}

/** CoberturaContactos 1.4.0 → interna: solo un contacto PROPIO ocupa el departamento («Usado por»); GENERAL no. */
export function adaptarCobertura(v: unknown): CoberturaContactos {
  const c = obj(v);
  if (typeof c.habilitados !== "number") return c as unknown as CoberturaContactos;
  return {
    totalDepartamentos: c.habilitados,
    conContacto: num(c.conContacto) ?? 0,
    usanGeneral: num(c.usanGeneral) ?? 0,
    departamentos: lista(c.departamentos).map((x) => {
      const d = obj(x);
      const dep = obj(d.departamento);
      const propio = d.fuente === "PROPIO" ? obj(d.contacto) : {};
      return { codigo: String(dep.codigo ?? ""), nombre: String(dep.nombre ?? ""), contactoId: txt(propio.id), contactoNombre: txt(propio.nombre) };
    }),
  };
}

export const obtenerCobertura = async (empresa: string | null, signal?: AbortSignal) => adaptarCobertura(await apiFetch<unknown>(RUTAS_FLOTA.cobertura, { empresa, signal }));

export const crearContacto = (entrada: ContactoEntrada, empresa: string | null) =>
  apiFetch<ContactoLiquidacion>(RUTAS_FLOTA.contactos, { method: "POST", body: entrada, empresa });

export const actualizarContacto = (c: string, entrada: ContactoEntrada, empresa: string | null) =>
  apiFetch<ContactoLiquidacion>(RUTAS_FLOTA.contacto(c), { method: "PUT", body: entrada, empresa });

export const eliminarContacto = (c: string, empresa: string | null) => apiFetch<void>(RUTAS_FLOTA.contacto(c), { method: "DELETE", empresa });

// ── Pagos (E8) ───────────────────────────────────────────────────────────────────────────────────────────────────────

export const registrarPago = (obligacionId: string, entrada: PagoEntrada, empresa: string | null) =>
  apiFetch<unknown>(RUTAS_FLOTA.pagosObligacion(obligacionId), { method: "POST", body: entrada, empresa });

/**
 * x-flit-literales.errores de los pagos de una obligación (contrato 1.4.0): registrar (404 y 422), historial (404) y
 * anular (404 y 409).
 */
export const ERRORES_PAGOS: Readonly<Record<string, string>> = {
  OBLIGACION_NO_ENCONTRADA: "La vigencia no existe en el libro.",
  PAGO_MONTO_INVALIDO: "El monto del pago no es válido.",
  PAGO_FECHA_INVALIDA: "La fecha del pago no es válida.",
  PAGO_NO_ANULABLE: "Este pago no se puede anular.",
  PAGO_NO_ENCONTRADO: "El pago no existe.",
};

/**
 * PagoObligacion[] (D21) → una fila por pago, en el orden del servidor (más reciente primero). Las filas de origen
 * ANULACION no se pintan: marcan como anulado el pago que nombran en `anulaId`. También vale el `anulado` del servidor.
 */
export function adaptarHistorialPagos(v: unknown): PagoHistorial[] {
  const filas = lista(v).map(obj);
  const anulados = new Set(filas.filter((f) => f.origen === "ANULACION" && typeof f.anulaId === "string").map((f) => f.anulaId as string));
  return filas
    .filter((f) => f.origen !== "ANULACION")
    .map((f) => {
      const pagoId = String(f.id ?? "");
      return {
        id: pagoId,
        fecha: String(f.fecha ?? ""),
        monto: num(f.monto),
        referencia: txt(f.referencia),
        origen: String(f.origen ?? ""),
        registradoPor: txt(f.registradoPor),
        registradoEn: txt(f.registradoEn),
        anulado: f.anulado === true || anulados.has(pagoId),
      };
    });
}

/** GET /gerencial/obligaciones/{obligacionId}/pagos (D21): historial de pagos de la vigencia. */
export const listarPagosObligacion = async (obligacionId: string, empresa: string | null, signal?: AbortSignal) =>
  adaptarHistorialPagos(await apiFetch<unknown>(RUTAS_FLOTA.pagosObligacion(obligacionId), { empresa, signal }));

/** POST /gerencial/pagos/{pagoId}/anular, sin cuerpo (E8). 409 PAGO_NO_ANULABLE si es del portal o ya está anulado. */
export const anularPago = (pagoId: string, empresa: string | null) => apiFetch<unknown>(RUTAS_FLOTA.anularPago(pagoId), { method: "POST", empresa });

/** x-flit-etiquetas del motivo de una fila rechazada en la importación de pagos (contrato 1.4.0). */
export const MOTIVOS_FILA_PAGO: Readonly<Record<string, string>> = {
  PLACA_INEXISTENTE: "La placa no es de tu compañía.",
  VIGENCIA_SIN_OBLIGACION: "La placa no tiene esa vigencia en el libro.",
  FECHA_INVALIDA: "La fecha no es válida.",
  MONTO_INVALIDO: "El monto no es válido.",
  FILA_INCOMPLETA: "Faltan datos en la fila.",
};

function adaptarAnalisisPagos(v: unknown): VistaPreviaPagos {
  const a = obj(v);
  return {
    validas: lista(a.validas).map((x) => {
      const f = obj(x);
      return { fila: num(f.fila) ?? 0, placa: String(f.placa ?? ""), vigencia: num(f.vigencia) ?? 0, fecha: String(f.fecha ?? f.fechaPago ?? ""), monto: num(f.monto) ?? 0 };
    }),
    rechazadas: lista(a.rechazadas).map((x) => {
      const f = obj(x);
      return { fila: num(f.fila) ?? 0, placa: String(f.placa ?? ""), motivo: MOTIVOS_FILA_PAGO[String(f.motivo)] ?? String(f.motivo ?? "Fila no válida") };
    }),
    registradas: num(a.registradas) ?? 0,
  };
}

/** Vista previa: POST /gerencial/pagos/importacion/analizar (no registra nada). */
export const analizarPagos = async (f: File, empresa: string | null) =>
  adaptarAnalisisPagos(await apiFetch<unknown>(RUTAS_FLOTA.analizarPagos, { method: "POST", body: archivo(f), empresa }));

/** Confirmar: POST /gerencial/pagos/importacion con el mismo archivo; registra solo las filas válidas. */
export const confirmarPagos = async (f: File, empresa: string | null) =>
  adaptarAnalisisPagos(await apiFetch<unknown>(RUTAS_FLOTA.importarPagos, { method: "POST", body: archivo(f), empresa }));

export const descargarPlantillaPagos = (empresa: string | null) => apiGetArchivo(RUTAS_FLOTA.plantillaPagos, "plantilla-pagos.xlsx", { empresa });

// ── Gerencial ────────────────────────────────────────────────────────────────────────────────────────────────────────

const qGerencial = (f: FiltrosGerencial, extra: Record<string, string | number | null | undefined> = {}) =>
  query({ anio: f.anio, departamento: f.departamento, energia: f.energia, ...extra });

/** x-flit-etiquetas de KpiGerencial.codigo (contrato 1.4.0). */
export const NOMBRES_KPI: Readonly<Record<string, string>> = {
  EJECUCION_PRESUPUESTAL: "Ejecución presupuestal",
  DESVIACION: "Desviación liquidado vs pagado",
  DESCUENTO_INFORMADO: "Descuento informado por el portal",
  SOBRECOSTO_MORA: "Sobrecosto por mora",
  COBERTURA_FLOTA: "Cobertura de flota",
  RIESGO_INMINENTE: "Recibos por vencer",
  COSTO_PROMEDIO_VEHICULO: "Costo tributario promedio por vehículo",
};

export function adaptarKpis(v: unknown, anio: number): KpisGerencial {
  const k = obj(v);
  const cascada = obj(k.cascada);
  const presupuesto = k.sinPresupuesto === true ? null : num(k.presupuesto ?? cascada.presupuesto);
  return {
    anio: num(k.anio) ?? anio,
    presupuesto,
    cascada: { liquidado: num(cascada.liquidado), descuentoInformado: num(cascada.descuentoInformado), pagado: num(cascada.pagado), pendiente: num(cascada.pendiente) },
    kpis: lista(k.kpis).map((x): Kpi => {
      const i = obj(x);
      const m = obj(i.mezcla);
      const clave = String(i.codigo ?? i.clave ?? "");
      return {
        clave,
        nombre: txt(i.nombre) ?? NOMBRES_KPI[clave] ?? "Indicador",
        unidad: i.unidad === "PORCENTAJE" ? "PORCENTAJE" : "PESOS",
        valor: num(i.valor),
        porcentajeInformado: num(i.porcentajeInformado ?? m.porcentajeInformadoORegistrado),
        porcentajeInferido: num(i.porcentajeInferido ?? m.porcentajeInferido),
        vigenciasSinDato: num(i.vigenciasSinDato ?? m.vigenciasSinDato) ?? 0,
      };
    }),
  };
}

export const obtenerKpis = async (f: FiltrosGerencial, o: Opciones = {}) => adaptarKpis(await apiFetch<unknown>(`${RUTAS_FLOTA.kpis}${qGerencial(f)}`, o), f.anio);

export const guardarPresupuesto = (anio: number, monto: number, empresa: string | null) =>
  apiFetch<unknown>(RUTAS_FLOTA.presupuesto(anio), { method: "PUT", body: { monto }, empresa });

/** DescuentosGerenciales 1.4.0 → interna; los recibos por vencer (uno por placa) se agrupan por departamento y fecha límite. */
export function adaptarDescuentos(v: unknown): DescuentosGerencial {
  const d = obj(v);
  const porDepartamento = lista(d.porDepartamento).map((x) => {
    const r = obj(x);
    const dep = departamento(r.departamento) ?? { codigo: String(r.codigo ?? ""), nombre: String(r.nombre ?? "") };
    return { codigo: dep.codigo, nombre: dep.nombre, descuentoInformado: num(r.descuentoInformado), sinDatoDescuento: r.sinDatoDescuento === true, sinFechaLimite: r.sinFechaLimite === true };
  });
  const grupos = new Map<string, { departamento: string; placas: number; fechaLimite: string; totalADesembolsar: number | null }>();
  for (const x of lista(d.recibosPorVencer)) {
    const r = obj(x);
    const nombre = typeof r.departamento === "string" ? r.departamento : (departamento(r.departamento)?.nombre ?? "");
    const fecha = String(r.fechaLimite ?? "");
    const clave = `${nombre}|${fecha}`;
    const actual = grupos.get(clave) ?? { departamento: nombre, placas: 0, fechaLimite: fecha, totalADesembolsar: null };
    actual.placas += num(r.placas) ?? 1;
    const monto = num(r.totalADesembolsar ?? r.total);
    if (monto !== null) actual.totalADesembolsar = (actual.totalADesembolsar ?? 0) + monto;
    grupos.set(clave, actual);
  }
  return { porDepartamento, recibosPorVencer: [...grupos.values()] };
}

export const obtenerDescuentos = async (f: FiltrosGerencial, o: Opciones = {}) => adaptarDescuentos(await apiFetch<unknown>(`${RUTAS_FLOTA.descuentos}${qGerencial(f)}`, o));

export function adaptarComposicion(v: unknown): ComposicionFlota {
  const c = obj(v);
  const grupos = (x: unknown): GrupoComposicion[] => lista(x).map((g) => ({ etiqueta: String(obj(g).etiqueta ?? ""), placas: num(obj(g).placas) ?? 0, total: num(obj(g).total) }));
  const disponibles = c.atributosDisponibles !== false;
  return {
    porDepartamento: grupos(c.porDepartamento),
    porServicio: grupos(c.porServicio),
    porEnergia: disponibles && Array.isArray(c.porEnergia) ? grupos(c.porEnergia) : null,
    porAntiguedad: disponibles && Array.isArray(c.porAntiguedad) ? grupos(c.porAntiguedad) : null,
  };
}

export const obtenerComposicion = async (f: FiltrosGerencial, o: Opciones = {}) => adaptarComposicion(await apiFetch<unknown>(`${RUTAS_FLOTA.composicion}${qGerencial(f)}`, o));

/** ObligacionAuditoria 1.4.0 → fila interna: apertura y cierre son las dos ejecuciones que determinaron el cierre. */
export function adaptarAuditoria(v: unknown): FilaAuditoria {
  const a = obj(v);
  if (typeof a.obligacionId === "string") return a as unknown as FilaAuditoria;
  const ejecuciones = [
    { id: txt(a.aperturaItemId), fecha: txt(a.aperturaEn) },
    { id: txt(a.cierreItemId), fecha: txt(a.cierreEn) },
  ].filter((e): e is { id: string; fecha: string } => Boolean(e.id && e.fecha));
  return {
    obligacionId: String(a.id ?? ""),
    placa: String(a.placa ?? ""),
    vigencia: num(a.vigencia) ?? 0,
    departamento: departamento(a.departamento)?.nombre ?? null,
    estado: String(a.estado ?? ""),
    fuentePago: (txt(a.fuentePago) as FilaAuditoria["fuentePago"]) ?? null,
    reglaCierre: txt(a.reglaCierre),
    ejecucionesCierre: ejecuciones,
    ejecucionCierreId: txt(a.cierreItemId),
    total: num(a.totalUltimo ?? a.total),
  };
}

export async function obtenerAuditoria(f: FiltrosGerencial, placa: string, page: number, pageSize: number, o: Opciones = {}): Promise<Pagina<FilaAuditoria>> {
  const p = await apiFetch<Crudo>(`${RUTAS_FLOTA.auditoria}${qGerencial(f, { placa, page, pageSize })}`, o);
  return { items: lista(p.items).map(adaptarAuditoria), total: num(p.total) ?? 0, page: num(p.page) ?? page, pageSize: num(p.pageSize) ?? pageSize };
}

/** URL de la exportación de Auditoría por el BFF: Excel (o .zip con partes si pasa de 50.000 filas, D15) o PDF. */
export const urlExportarAuditoria = (formato: "excel" | "pdf", f: FiltrosGerencial, empresa: string | null) =>
  `${API_PREFIX}${conEmpresa(`${RUTAS_FLOTA.exportarVista("auditoria", formato)}${qGerencial(f)}`, empresa)}`;

const ESCENARIOS: Readonly<Record<string, ["optimista" | "base" | "conservador", string]>> = {
  OPTIMISTA: ["optimista", "Optimista"],
  BASE: ["base", "Base"],
  CONSERVADOR: ["conservador", "Conservador"],
};

export async function obtenerProyeccion(anio: number, o: Opciones = {}): Promise<ProyeccionGerencial> {
  const p = obj(await apiFetch<unknown>(`${RUTAS_FLOTA.proyeccion}${query({ anio })}`, o));
  return {
    anio: num(p.anio) ?? anio,
    escenarios: lista(p.escenarios).map((x) => {
      const e = obj(x);
      const [clave, nombre] = ESCENARIOS[String(e.escenario ?? "").toUpperCase()] ?? [String(e.clave ?? "base") as "base", String(e.nombre ?? "Escenario")];
      return { clave, nombre: txt(e.nombre) ?? nombre, total: num(e.total) };
    }),
    vehiculosAcantilado: Array.isArray(p.vehiculosAcantilado) ? p.vehiculosAcantilado.length : (num(p.vehiculosAcantilado) ?? 0),
  };
}

// ── Alertas (G4/G6) ──────────────────────────────────────────────────────────────────────────────────────────────────

export function adaptarAlerta(v: unknown, i: number): Alerta {
  const a = obj(v);
  if (typeof a.titulo === "string") return a as unknown as Alerta;
  const placas = lista(a.placas).map(String);
  const dep = departamento(a.departamento)?.nombre;
  const detalle = [dep, num(a.diasMinimos) !== null ? `vence en ${num(a.diasMinimos)} días o menos` : null].filter(Boolean).join(" · ");
  return {
    id: `${String(a.tipo)}-${String(a.codigo ?? "")}-${i}`,
    tipo: String(a.tipo ?? ""),
    titulo: txt(a.texto) ?? "Alerta",
    detalle: detalle || null,
    placas,
    total: num(a.monto),
    accionable: placas.length > 0,
  };
}

export async function listarAlertas(page: number, pageSize: number, o: Opciones = {}): Promise<Pagina<Alerta>> {
  const p = await apiFetch<Crudo>(`${RUTAS_FLOTA.alertas}${query({ page, pageSize })}`, o);
  return { items: lista(p.items).map(adaptarAlerta), total: num(p.total) ?? 0, page: num(p.page) ?? page, pageSize: num(p.pageSize) ?? pageSize };
}

/** GET /alertas/contador: alertas abiertas para la campana (G6). */
export async function contarAlertas(o: Opciones = {}): Promise<number> {
  const r = obj(await apiFetch<unknown>(RUTAS_FLOTA.contadorAlertas, o));
  return num(r.abiertas) ?? 0;
}
