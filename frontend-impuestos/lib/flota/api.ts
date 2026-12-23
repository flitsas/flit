// Capa de datos de flota (HU #14960) sobre contracts/openapi/impuestos.v1.yaml 1.6.0 (situación y resumen de placas), 1.5.0 (gerencial; resto 1.4.0), relativa a /api/v1/impuestos.
// Cada función pide la ruta del contrato y ADAPTA la respuesta a los tipos internos de lib/flota/tipos.ts, así las
// pantallas no dependen de la forma del cable. Los adaptadores aceptan también la forma interna (respuestas ya adaptadas o
// dobles de prueba), para no romper si el backend se adelanta a un renombre. Un monto null sigue siendo «Sin dato».
import { API_PREFIX, apiFetch, apiGetArchivo } from "@/lib/api";
import { conEmpresa } from "@/lib/empresaSeleccionada";
import type { Departamento, ProcesoFiscal, Recibo } from "@/lib/liquidaciones/tipos";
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
  ParametrosProyeccion,
  PlacaFlota,
  ProyeccionGerencial,
  ReprocesoRespuesta,
  ResumenPlacas,
  SituacionPlaca,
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
  resumenPlacas: "/liquidaciones/placas/resumen",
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
    situacion: f.situacion,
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
    // 1.6.0; un backend anterior no los manda: sin situación no se pinta chip.
    situacion: txt(r.situacion) as SituacionPlaca | null,
    situacionTotal: num(r.situacionTotal),
    ultimaFallida: r.ultimaFallida === true,
  };
}

export async function listarPlacas(f: FiltrosPlacas, o: Opciones = {}): Promise<Pagina<PlacaFlota>> {
  const p = await apiFetch<Crudo>(`${RUTAS_FLOTA.placas}${queryPlacas(f)}`, o);
  return { items: lista(p.items).map(adaptarPlaca), total: num(p.total) ?? 0, page: num(p.page) ?? f.page, pageSize: num(p.pageSize) ?? f.pageSize };
}

const conteo = (v: unknown) => num(obj(v).placas) ?? 0;

/** ResumenPlacas 1.6.0 → interna: un grupo ausente cuenta 0; el total de la deuda ausente es null («Sin dato»), nunca 0. */
export function adaptarResumenPlacas(v: unknown): ResumenPlacas {
  const r = obj(v);
  const deuda = obj(r.conDeuda);
  return {
    conDeuda: { placas: conteo(deuda), total: num(deuda.total), sinValor: num(deuda.sinValor) ?? 0 },
    coactivo: { placas: conteo(r.coactivo) },
    alDia: { placas: conteo(r.alDia) },
    sinObligacion: { placas: conteo(r.sinObligacion) },
    sinInformacion: { placas: conteo(r.sinInformacion) },
    noAplica: { placas: conteo(r.noAplica) },
    departamentos: lista(r.departamentos)
      .map((x) => ({ codigo: txt(obj(x).codigo) ?? "", nombre: txt(obj(x).nombre) ?? "", placas: conteo(x) }))
      .filter((d) => d.codigo !== ""),
  };
}

/** GET /liquidaciones/placas/resumen (1.6.0): indicadores de la grilla con el origen y el departamento vigentes. */
export async function resumenPlacas(f: Pick<FiltrosPlacas, "origen" | "departamento">, o: Opciones = {}): Promise<ResumenPlacas> {
  const q = query({ origen: f.origen === "express" ? "express" : undefined, departamento: f.departamento });
  return adaptarResumenPlacas(await apiFetch<unknown>(`${RUTAS_FLOTA.resumenPlacas}${q}`, o));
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

/** ProcesoFiscal 1.6.0: cada campo texto o null (un vacío o un no-texto es null). */
function adaptarProcesoFiscal(v: unknown): ProcesoFiscal {
  const p = obj(v);
  return { codigo: txt(p.codigo), descripcion: txt(p.descripcion), estado: txt(p.estado), resolucion: txt(p.resolucion) };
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
    motivoNoLiquidable: txt(g.motivoNoLiquidable)?.trim() || null,
    senales: lista(g.senales).map(adaptarSenal),
    procesosFiscales: lista(g.procesosFiscales).map(adaptarProcesoFiscal),
  };
}

/** TipoRecibo 1.8.0; un tipo que no está aquí sigue cayendo en VIGENCIA, como antes. */
const TIPOS_RECIBO_CONOCIDOS: ReadonlySet<string> = new Set(["VIGENCIA", "CONSOLIDADO", "PAZ_Y_SALVO", "HISTORIAL_PAGOS", "ESTADO_CUENTA", "NOTIFICACION", "CONSTANCIA_CONSULTA"]);

function adaptarRecibo(v: unknown): Recibo {
  const r = obj(v);
  const tipo = txt(r.tipo);
  return {
    id: String(r.id ?? ""),
    tipo: tipo && TIPOS_RECIBO_CONOCIDOS.has(tipo) ? (tipo as Recibo["tipo"]) : "VIGENCIA",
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
    errorHttpStatus: num(e.errorHttpStatus),
    errorDetalle: txt(e.errorDetalle),
    errorClase: (txt(e.errorClase) as Ejecucion["errorClase"]) ?? null,
    campoFaltante: txt(e.campoFaltante),
    mensajeAmigable: txt(e.mensajeAmigable),
    errorMensaje: txt(e.errorDetalle) ?? txt(e.errorMensaje),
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

/** x-flit-etiquetas del motivo de una fila rechazada en la importación de pagos (contrato impuestos.v1, enum `motivo` de la fila). */
export const MOTIVOS_FILA_PAGO: Readonly<Record<string, string>> = {
  PLACA_INEXISTENTE: "La placa no es de tu compañía.",
  VIGENCIA_SIN_OBLIGACION: "La placa no tiene esa vigencia en el libro.",
  FECHA_INVALIDA: "La fecha no es válida.",
  MONTO_INVALIDO: "El monto no es válido.",
  FILA_INCOMPLETA: "Faltan datos en la fila.",
  PAGO_DUPLICADO: "El pago ya está registrado (misma vigencia, referencia, fecha y monto).",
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

/**
 * Filtros compartidos (F11, contrato 1.5.0): departamento, servicio, energía y antigüedad van a todas las vistas
 * gerenciales; el estado (EstadoObligacion) solo existe en la auditoría y su exportación.
 */
const filtrosQuery = (f: Omit<FiltrosGerencial, "anio">) => ({
  departamento: f.departamento,
  servicio: f.servicio,
  energia: f.energia,
  antiguedad: f.antiguedad,
});

const qGerencial = (f: FiltrosGerencial, extra: Record<string, string | number | null | undefined> = {}) => query({ anio: f.anio, ...filtrosQuery(f), ...extra });
const qAuditoria = (f: FiltrosGerencial, extra: Record<string, string | number | null | undefined>) => qGerencial(f, { estado: f.estado, ...extra });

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

const nombreDepartamento = (v: unknown): string => (typeof v === "string" ? v : (departamento(v)?.nombre ?? ""));

/** Objeto anidado opcional: null si no llegó (un campo 1.5.0 ausente es «Sin dato», no un objeto de ceros). */
function anidado<T>(v: unknown, adaptar: (o: Crudo) => T): T | null {
  return v && typeof v === "object" && !Array.isArray(v) ? adaptar(v as Crudo) : null;
}

const costoPromedio = (v: unknown) => lista(v).map((x) => ({ grupo: String(obj(x).grupo ?? ""), placas: num(obj(x).placas), promedio: num(obj(x).promedio) }));

export function adaptarKpis(v: unknown, anio: number): KpisGerencial {
  const k = obj(v);
  const cascada = obj(k.cascada);
  const en = (campo: string) => num(cascada[campo] ?? k[campo]);
  const presupuesto = k.sinPresupuesto === true ? null : num(k.presupuesto ?? cascada.presupuesto);
  const costo = lista(k.kpis).map(obj).find((i) => i.codigo === "COSTO_PROMEDIO_VEHICULO");
  return {
    anio: num(k.anio) ?? anio,
    fechaCorte: txt(k.fechaCorte),
    totalPlacas: num(k.totalPlacas),
    presupuesto,
    cascada: {
      liquidadoPleno: en("liquidadoPleno"),
      liquidado: en("liquidado"),
      descuentoInformado: en("descuentoInformado"),
      descuentoCapturado: en("descuentoCapturado"),
      descuentoDisponible: en("descuentoDisponible"),
      pagado: en("pagado"),
      pendiente: en("pendiente"),
      moraRealizada: en("moraRealizada"),
      moraEnCurso: en("moraEnCurso"),
      presupuestoProrrateado: (cascada.presupuestoProrrateado ?? k.presupuestoProrrateado) === true,
      companiasSinPresupuesto: en("companiasSinPresupuesto"),
    },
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
    conteoPorEstado: lista(k.conteoPorEstado).map((x) => ({ estado: String(obj(x).estado ?? ""), placas: num(obj(x).placas) ?? 0 })),
    deudaSinCuantificar: anidado(k.deudaSinCuantificar, (d) => ({ vigencias: num(d.vigencias), placas: num(d.placas) })),
    porDepartamento: lista(k.porDepartamento).map((x) => {
      const r = obj(x);
      const dep = departamento(r.departamento) ?? { codigo: String(r.codigo ?? ""), nombre: String(r.nombre ?? "") };
      return {
        codigo: dep.codigo,
        nombre: dep.nombre,
        placas: num(r.placas),
        liquidadoPleno: num(r.liquidadoPleno),
        liquidado: num(r.liquidado),
        pagado: num(r.pagado),
        descuentoCapturado: num(r.descuentoCapturado),
        pendiente: num(r.pendiente),
      };
    }),
    // 1.4.0 traía la serie sin acumular (liquidado, pagado): sin los campos acumulados la serie queda «Sin dato».
    serieMensual: lista(k.serieMensual).map((x) => {
      const r = obj(x);
      return {
        mes: String(r.mes ?? ""),
        liquidadoPlenoAcum: num(r.liquidadoPlenoAcum),
        pagadoAcum: num(r.pagadoAcum),
        pagadoInformadoAcum: num(r.pagadoInformadoAcum),
        pagadoInferidoAcum: num(r.pagadoInferidoAcum),
      };
    }),
    riesgoInminente: anidado(k.riesgoInminente, (r) => ({ placas: num(r.placas), total: num(r.total), descuento: num(r.descuento) })),
    cobertura: anidado(k.cobertura, (c) => ({ cubiertas: num(c.cubiertas), activas: num(c.activas), porcentaje: num(c.porcentaje) })),
    ejecucion: anidado(k.ejecucion, (e) => ({ presupuesto: num(e.presupuesto), comprometido: num(e.comprometido), porcentaje: num(e.porcentaje), holgura: num(e.holgura) })),
    costoPromedio: num(k.costoPromedio ?? costo?.valor),
    costoPromedioPorEnergia: costoPromedio(k.costoPromedioPorEnergia),
    costoPromedioPorAntiguedad: costoPromedio(k.costoPromedioPorAntiguedad),
  };
}

export const obtenerKpis = async (f: FiltrosGerencial, o: Opciones = {}) => adaptarKpis(await apiFetch<unknown>(`${RUTAS_FLOTA.kpis}${qGerencial(f)}`, o), f.anio);

export const guardarPresupuesto = (anio: number, monto: number, empresa: string | null) =>
  apiFetch<unknown>(RUTAS_FLOTA.presupuesto(anio), { method: "PUT", body: { monto }, empresa });

const sumar = (a: number | null, b: number | null) => (b === null ? a : (a ?? 0) + b);

/**
 * DescuentosGerenciales 1.5.0 → interna: los recibos por vencer (uno por placa) se agrupan por departamento y fecha límite,
 * suman el total y el descuento informado (D6=b) y se ordenan por días restantes (agenda de tesorería, D-11).
 */
export function adaptarDescuentos(v: unknown): DescuentosGerencial {
  const d = obj(v);
  const porDepartamento = lista(d.porDepartamento).map((x) => {
    const r = obj(x);
    const dep = departamento(r.departamento) ?? { codigo: String(r.codigo ?? ""), nombre: String(r.nombre ?? "") };
    return { codigo: dep.codigo, nombre: dep.nombre, descuentoInformado: num(r.descuentoInformado), sinDatoDescuento: r.sinDatoDescuento === true, sinFechaLimite: r.sinFechaLimite === true };
  });
  const grupos = new Map<string, DescuentosGerencial["recibosPorVencer"][number]>();
  for (const x of lista(d.recibosPorVencer)) {
    const r = obj(x);
    const nombre = nombreDepartamento(r.departamento);
    const fecha = String(r.fechaLimite ?? "");
    const clave = `${nombre}|${fecha}`;
    const actual = grupos.get(clave) ?? { departamento: nombre, placas: 0, fechaLimite: fecha, dias: num(r.dias), totalADesembolsar: null, descuentoInformado: null };
    actual.placas += num(r.placas) ?? 1;
    actual.totalADesembolsar = sumar(actual.totalADesembolsar, num(r.totalADesembolsar ?? r.total));
    actual.descuentoInformado = sumar(actual.descuentoInformado, num(r.descuentoInformado));
    grupos.set(clave, actual);
  }
  const recibosPorVencer = [...grupos.values()].sort((a, b) => (a.dias ?? Number.MAX_SAFE_INTEGER) - (b.dias ?? Number.MAX_SAFE_INTEGER) || a.fechaLimite.localeCompare(b.fechaLimite));
  return { fechaCorte: txt(d.fechaCorte), totalPlacas: num(d.totalPlacas), ventanaDias: num(d.ventanaDias), porDepartamento, recibosPorVencer };
}

export const obtenerDescuentos = async (f: FiltrosGerencial, o: Opciones = {}) => adaptarDescuentos(await apiFetch<unknown>(`${RUTAS_FLOTA.descuentos}${qGerencial(f)}`, o));

export function adaptarComposicion(v: unknown): ComposicionFlota {
  const c = obj(v);
  const grupos = (x: unknown): GrupoComposicion[] =>
    lista(x).map((g) => {
      const r = obj(g);
      return { clave: txt(r.clave), etiqueta: String(r.etiqueta ?? ""), placas: num(r.placas) ?? 0, total: num(r.total), placasGravadas: num(r.placasGravadas), promedioPorVehiculo: num(r.promedioPorVehiculo) };
    });
  const disponibles = c.atributosDisponibles !== false;
  return {
    fechaCorte: txt(c.fechaCorte),
    totalPlacas: num(c.totalPlacas),
    porDepartamento: grupos(c.porDepartamento),
    porServicio: grupos(c.porServicio),
    porEnergia: disponibles && Array.isArray(c.porEnergia) ? grupos(c.porEnergia) : null,
    porAntiguedad: disponibles && Array.isArray(c.porAntiguedad) ? grupos(c.porAntiguedad) : null,
    matrizServicioEnergia:
      disponibles && Array.isArray(c.matrizServicioEnergia)
        ? c.matrizServicioEnergia.map((x) => {
            const r = obj(x);
            return {
              servicio: String(r.servicio ?? ""),
              energia: String(r.energia ?? ""),
              placas: num(r.placas),
              avaluoPromedio: num(r.avaluoPromedio),
              impuestoPromedio: num(r.impuestoPromedio),
              total: num(r.total),
            };
          })
        : null,
  };
}

export const obtenerComposicion = async (f: FiltrosGerencial, o: Opciones = {}) => adaptarComposicion(await apiFetch<unknown>(`${RUTAS_FLOTA.composicion}${qGerencial(f)}`, o));

/** ObligacionAuditoria 1.5.0 → fila interna: apertura y cierre son las dos ejecuciones que determinaron el cierre. */
export function adaptarAuditoria(v: unknown): FilaAuditoria {
  const a = obj(v);
  if (typeof a.obligacionId === "string") return a as unknown as FilaAuditoria;
  const ejecuciones = [
    { id: txt(a.aperturaItemId), fecha: txt(a.aperturaEn) },
    { id: txt(a.cierreItemId), fecha: txt(a.cierreEn) },
  ].filter((e): e is { id: string; fecha: string } => Boolean(e.id && e.fecha));
  const tipo = a.tipoDiferencia === "AHORRO" || a.tipoDiferencia === "MORA" ? a.tipoDiferencia : null;
  return {
    obligacionId: String(a.id ?? ""),
    placa: String(a.placa ?? ""),
    vigencia: num(a.vigencia) ?? 0,
    departamento: nombreDepartamento(a.departamento) || null,
    estado: String(a.estado ?? ""),
    fuentePago: (txt(a.fuentePago) as FilaAuditoria["fuentePago"]) ?? null,
    reglaCierre: txt(a.reglaCierre),
    ejecucionesCierre: ejecuciones,
    ejecucionCierreId: txt(a.cierreItemId),
    total: num(a.totalUltimo ?? a.total),
    impuestoPleno: num(a.impuestoPleno),
    totalInicial: num(a.totalInicial),
    valorPagado: num(a.valorPagado),
    avaluo: num(a.avaluo),
    servicio: txt(a.servicio),
    energia: txt(a.energia),
    antiguedad: txt(a.antiguedad),
    diferencia: num(a.diferencia),
    tipoDiferencia: tipo,
  };
}

/** Listado completo de la auditoría (D-3): sin placa, con búsqueda `q` (placa, departamento o servicio) y paginación. */
export async function obtenerAuditoria(f: FiltrosGerencial, q: string, page: number, pageSize: number, o: Opciones = {}): Promise<Pagina<FilaAuditoria> & { fechaCorte: string | null }> {
  const p = await apiFetch<Crudo>(`${RUTAS_FLOTA.auditoria}${qAuditoria(f, { q: q.trim(), page, pageSize })}`, o);
  return { items: lista(p.items).map(adaptarAuditoria), total: num(p.total) ?? 0, page: num(p.page) ?? page, pageSize: num(p.pageSize) ?? pageSize, fechaCorte: txt(p.fechaCorte) };
}

/** URL de la exportación de Auditoría por el BFF con los mismos filtros y búsqueda de la pantalla (D-9): Excel (o .zip, D15) o PDF. */
export const urlExportarAuditoria = (formato: "excel" | "pdf", f: FiltrosGerencial, q: string, empresa: string | null) =>
  `${API_PREFIX}${conEmpresa(`${RUTAS_FLOTA.exportarVista("auditoria", formato)}${qAuditoria(f, { q: q.trim() })}`, empresa)}`;

const ESCENARIOS: Readonly<Record<string, [ProyeccionGerencial["escenarios"][number]["clave"], string]>> = {
  OPTIMISTA: ["optimista", "Optimista"],
  BASE: ["base", "Base"],
  CONSERVADOR: ["conservador", "Conservador"],
  SIMULADO: ["simulado", "Tu simulación"],
};

/** Parámetros base del simulador (los del diseño; la «disciplina de pronto pago» no aplica por D3=c). */
export const PARAMETROS_BASE_PROYECCION: ParametrosProyeccion = { ipc: 4.5, vehiculosNuevos: 25, porcentajeElectricos: 40 };

export function adaptarProyeccion(v: unknown, anio: number): ProyeccionGerencial {
  const p = obj(v);
  const escenarios = lista(p.escenarios).map((x) => {
    const e = obj(x);
    const [clave, nombre] = ESCENARIOS[String(e.escenario ?? "").toUpperCase()] ?? [String(e.clave ?? "base") as "base", String(e.nombre ?? "Escenario")];
    return { clave, nombre: txt(e.nombre) ?? nombre, ipc: num(e.ipc), total: num(e.total), variacionVsCierre: num(e.variacionVsCierre), porEnergia: e.porEnergia };
  });
  // porEnergia viene en la raíz; si el backend la deja por escenario, se toma la del escenario base.
  const porEnergiaCruda = Array.isArray(p.porEnergia) ? p.porEnergia : (escenarios.find((e) => e.clave === "base")?.porEnergia ?? []);
  return {
    anio: num(p.anio) ?? anio,
    fechaCorte: txt(p.fechaCorte),
    totalPlacas: num(p.totalPlacas),
    cierreActual: num(p.cierreActual),
    escenarios: escenarios.map(({ clave, nombre, ipc, total, variacionVsCierre }) => ({ clave, nombre, ipc, total, variacionVsCierre })),
    porEnergia: lista(porEnergiaCruda).map((x) => ({ energia: String(obj(x).energia ?? ""), actual: num(obj(x).actual), proyectado: num(obj(x).proyectado) })),
    vehiculosAcantiladoEco: lista(p.vehiculosAcantiladoEco).map((x) => {
      const r = obj(x);
      return { placa: String(r.placa ?? ""), energia: txt(r.energia), departamento: nombreDepartamento(r.departamento) || null, edad: num(r.edad) };
    }),
    ahorroBeneficios: num(p.ahorroBeneficios),
    placasSinDatoServicio: num(p.placasSinDatoServicio),
    vehiculosAcantilado: Array.isArray(p.vehiculosAcantilado) ? p.vehiculosAcantilado.length : (num(p.vehiculosAcantilado) ?? 0),
  };
}

/** GET /gerencial/proyeccion con los parámetros del simulador y los filtros de la pantalla (D-5, G-8). */
export async function obtenerProyeccion(anio: number, f: Omit<FiltrosGerencial, "anio"> & { anio?: number }, parametros: ParametrosProyeccion, o: Opciones = {}): Promise<ProyeccionGerencial> {
  const q = query({ anio, ipc: parametros.ipc, vehiculosNuevos: parametros.vehiculosNuevos, porcentajeElectricos: parametros.porcentajeElectricos, ...filtrosQuery(f) });
  return adaptarProyeccion(await apiFetch<unknown>(`${RUTAS_FLOTA.proyeccion}${q}`, o), anio);
}

// ── Alertas (G4/G6) ──────────────────────────────────────────────────────────────────────────────────────────────────

export function adaptarAlerta(v: unknown, i: number): Alerta {
  const a = obj(v);
  if (typeof a.titulo === "string") return a as unknown as Alerta;
  const placas = lista(a.placas).map(String);
  const dep = departamento(a.departamento)?.nombre;
  const frase = txt(a.frase);
  const detalle = frase || [dep, num(a.diasMinimos) !== null ? `vence en ${num(a.diasMinimos)} días o menos` : null].filter(Boolean).join(" · ");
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
