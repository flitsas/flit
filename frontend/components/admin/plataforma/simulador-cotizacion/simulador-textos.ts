// HU #15311 — lectura del formulario del simulador y textos de sus errores (spec-ui-f6-simulador §4 y §8). Nunca se
// muestra el código ni el cuerpo del servidor.
// Uso de ejemplo: prepararSimulacion(VALORES_VACIOS, { tipo: false, gestora: false }).errores.placa
import { sinEjemplo } from "@/components/admin/montos-anuales/useMontosEditables";
import { interpretarPesos } from "@/components/admin/transit-offices/tarifario/interpretar-pesos";
import type { DocumentoSimulacion, SolicitudSimulacion } from "@/lib/api/admin-plataforma-simulador";
import { ApiError } from "@/lib/api/types";
import type { ProcedureFamily } from "@/lib/api/types/procedure-parametrization";

export const SIN_PERMISO_SIMULADOR = "No tienes permiso para usar el simulador de cotización.";
export const NOTA_SIMULACION = "Simulación. No crea trámite ni guarda la cotización.";
export const REQUIERE_PLACA = "La simulación requiere placa.";

export const TIPOS_DOCUMENTO = ["CC", "CE", "NIT", "PAS", "TI", "PPT"] as const;

export type EleccionVendedor = "natural" | "juridica" | "no_se";

export interface DocumentoEscrito {
  tipo: string;
  numero: string;
}

export interface ValoresSimulador {
  placa: string;
  tipoId: string;
  /** Familia del tipo elegido. Se conserva aunque el tipo salga de la lista. */
  familia: ProcedureFamily | null;
  gestoraId: string;
  venta: string;
  vendedor: EleccionVendedor;
  docVendedor: DocumentoEscrito;
  docPropietario: DocumentoEscrito;
}

const SIN_DOCUMENTO: DocumentoEscrito = { tipo: "", numero: "" };
/** Lo que se borra al entrar a Traspaso o salir de él: el comprador y el propietario son personas distintas. */
export const SIN_DATOS_DE_FAMILIA = {
  venta: "",
  vendedor: "no_se",
  docVendedor: SIN_DOCUMENTO,
  docPropietario: SIN_DOCUMENTO,
} as const;
export const VALORES_VACIOS: ValoresSimulador = {
  placa: "",
  tipoId: "",
  familia: null,
  gestoraId: "",
  ...SIN_DATOS_DE_FAMILIA,
};

/** En el orden del formulario: el foco va al primero con error. */
export const CAMPOS = [
  "placa",
  "tipo",
  "gestora",
  "venta",
  "vendedor",
  "docVendedorTipo",
  "docVendedorNumero",
  "docPropietarioTipo",
  "docPropietarioNumero",
] as const;
export type CampoSimulador = (typeof CAMPOS)[number];
export type ErroresSimulador = Partial<Record<CampoSimulador, string>>;

export interface ErrorSimulacion {
  mensaje: string;
  tono: "error" | "info";
  /** El mensaje va junto a este campo; sin él, en el aviso general. */
  campo?: CampoSimulador;
  /** Campo que recibe el foco cuando el mensaje va en el aviso. */
  foco?: CampoSimulador;
  /** Lista que quedó vieja. */
  recargar?: "tipos" | "gestoras";
  /** Segundos que el botón queda bloqueado (429). El texto que se ve cambia con {@link mensajeDeLimite}. */
  esperaSegundos?: number;
}

const PLACA_INVALIDA = "La placa no es válida. Usa entre 5 y 7 letras y números.";
const LARGO_VIN = 17;

/** Un número escrito fija el vendedor según su tipo de documento; sin él, vale la elección. */
export function vendedorEfectivo({ vendedor, docVendedor }: ValoresSimulador): { valor: EleccionVendedor; fijado: boolean } {
  if (!docVendedor.tipo || !docVendedor.numero.trim()) return { valor: vendedor, fijado: false };
  return { valor: docVendedor.tipo === "NIT" ? "juridica" : "natural", fijado: true };
}

function errorDePlaca(placa: string): string | undefined {
  if (!placa) return REQUIERE_PLACA;
  if (placa.length === LARGO_VIN) return `Eso parece un VIN. ${REQUIERE_PLACA}`;
  return /^[A-Z0-9]{5,7}$/.test(placa) ? undefined : PLACA_INVALIDA;
}

export const AYUDA_NIT = "Sin puntos, guion ni dígito de verificación.";
export const ERROR_NIT = "Escribe el NIT sin puntos, guion ni dígito de verificación.";

/** Un NIT de 10 dígitos que empieza por 8 o 9 trae el dígito de verificación: se consultaría a otro. */
function errorDeNumero(tipo: string, leido: string): string | undefined {
  if (tipo === "NIT" && /^[89]\d{9}$/.test(leido)) return ERROR_NIT;
  if (/^[A-Z0-9]{3,20}$/.test(leido)) return undefined;
  if (/^[A-Z0-9.-]+$/.test(leido) && /[.-]/.test(leido) && /[A-Z0-9]/.test(leido)) {
    return tipo === "NIT" ? ERROR_NIT : "Escribe el número sin puntos ni guiones.";
  }
  return "El número no es válido. Usa entre 3 y 20 letras y números.";
}

const leerNumero = (numero: string): string => numero.replace(/\s/g, "").toUpperCase();

function erroresDocumento({ tipo, numero }: DocumentoEscrito): { tipo?: string; numero?: string } {
  const leido = leerNumero(numero);
  if (!leido) return tipo ? { numero: "Escribe el número de documento." } : {};
  return {
    tipo: tipo ? undefined : "Elige el tipo de documento.",
    numero: errorDeNumero(tipo, leido),
  };
}

const documento = ({ tipo, numero }: DocumentoEscrito): DocumentoSimulacion | null =>
  tipo ? { type: tipo, number: leerNumero(numero) } : null;

/** Lee el formulario completo. `hay`: lo elegido sigue en su lista. Con algún error no hay cuerpo que enviar. */
export function prepararSimulacion(
  valores: ValoresSimulador,
  hay: { tipo: boolean; gestora: boolean },
): { cuerpo: SolicitudSimulacion | null; errores: ErroresSimulador } {
  const placa = valores.placa.replace(/[\s-]/g, "").toUpperCase();
  const traspaso = valores.familia === "TRASPASO";
  const venta = interpretarPesos(valores.venta);
  const vendedor = traspaso ? erroresDocumento(valores.docVendedor) : {};
  const propietario = erroresDocumento(valores.docPropietario);

  const encontrados: ErroresSimulador = {
    placa: errorDePlaca(placa),
    tipo: hay.tipo ? undefined : "Elige un tipo de trámite.",
    gestora: hay.gestora ? undefined : "Elige una gestora.",
    venta: traspaso && venta.tipo === "error" ? sinEjemplo(venta.mensaje) : undefined,
    docVendedorTipo: vendedor.tipo,
    docVendedorNumero: vendedor.numero,
    docPropietarioTipo: propietario.tipo,
    docPropietarioNumero: propietario.numero,
  };
  const errores: ErroresSimulador = Object.fromEntries(Object.entries(encontrados).filter(([, texto]) => texto));
  if (Object.keys(errores).length > 0) return { cuerpo: null, errores };

  const { valor } = vendedorEfectivo(valores);
  return {
    errores,
    cuerpo: {
      plate: placa,
      procedureTypeId: valores.tipoId,
      companyTenantId: valores.gestoraId,
      buyerDocument: documento(valores.docPropietario),
      ...(traspaso && {
        saleCop: venta.tipo === "valido" ? venta.valor : null,
        sellerIsNaturalPerson: valor === "no_se" ? null : valor === "natural",
        sellerDocument: documento(valores.docVendedor),
      }),
    },
  };
}

const ERRORES = new Map<string, Omit<ErrorSimulacion, "tono"> & { tono?: "info" }>([
  ["simulacion_requiere_placa", { mensaje: REQUIERE_PLACA, campo: "placa" }],
  ["placa_invalida", { mensaje: PLACA_INVALIDA, campo: "placa" }],
  ["tipo_no_encontrado", { mensaje: "Ese tipo de trámite ya no existe. Elige otro.", campo: "tipo", recargar: "tipos" }],
  ["tipo_inactivo", { mensaje: "Ese tipo de trámite está inactivo. Elige otro.", campo: "tipo", recargar: "tipos" }],
  ["compania_no_encontrada", { mensaje: "Esa gestora ya no existe. Elige otra.", campo: "gestora", recargar: "gestoras" }],
  ["compania_no_aplica", { mensaje: "Esa empresa no admite cotizaciones de trámites. Elige otra.", campo: "gestora" }],
  ["vendedor_no_aplica", { mensaje: "Este trámite no usa datos del vendedor. Quítalos e inténtalo de nuevo." }],
  ["vendedor_inconsistente", { mensaje: "El tipo de vendedor no coincide con su documento.", campo: "vendedor" }],
  ["monto_invalido", { mensaje: "Revisa el valor de venta. El máximo es 999.999.999.999.", campo: "venta" }],
  ["cotizacion_en_curso", { mensaje: "Ya tienes una simulación en curso para esta placa. Espera a que termine." }],
  ["vehiculo_no_encontrado", { mensaje: "El vehículo no aparece en el RUNT. No se puede simular." }],
  ["total_fuera_de_rango", { mensaje: "El total supera el máximo permitido. Revisa el valor de venta." }],
  ["cotizacion_no_habilitada", { mensaje: "La cotización aún no está habilitada.", tono: "info" }],
  ["runt_no_disponible", { mensaje: "El RUNT no respondió. Intenta de nuevo en unos minutos." }],
]);

const plural = (n: number, unidad: string): string => `${n} ${unidad}${n === 1 ? "" : "s"}`;

export function mensajeDeLimite(segundos: number): string {
  const tiempo = segundos < 60 ? plural(segundos, "segundo") : plural(Math.ceil(segundos / 60), "minuto");
  return `Llegaste al límite de simulaciones. Inténtalo de nuevo en ${tiempo}.`;
}

function errorDeLimite(espera: unknown): Omit<ErrorSimulacion, "tono"> {
  if (typeof espera !== "number" || !Number.isFinite(espera) || espera < 0) {
    return { mensaje: "Llegaste al límite de simulaciones. Inténtalo más tarde." };
  }
  const esperaSegundos = Math.max(1, Math.ceil(espera));
  return { mensaje: mensajeDeLimite(esperaSegundos), esperaSegundos };
}

/** El RUNT exige el documento del propietario: el vendedor en Traspaso, el propietario en los demás trámites. */
function errorDePropietario({ familia, docVendedor, docPropietario }: ValoresSimulador): Omit<ErrorSimulacion, "tono"> {
  if (familia === "TRASPASO") {
    return {
      mensaje: "El RUNT pide el documento del vendedor, que es el propietario. Escríbelo e inténtalo de nuevo.",
      campo: docVendedor.tipo ? "docVendedorNumero" : "docVendedorTipo",
    };
  }
  return {
    mensaje: "El RUNT pide el documento del propietario. Escríbelo e inténtalo de nuevo.",
    campo: docPropietario.tipo ? "docPropietarioNumero" : "docPropietarioTipo",
  };
}

function errorDeDocumento(campo: unknown, { docVendedor }: ValoresSimulador): Omit<ErrorSimulacion, "tono"> {
  const esVendedor = campo === "sellerDocument" || (campo !== "buyerDocument" && docVendedor.numero.trim() !== "");
  return {
    mensaje: "Revisa el tipo y el número de los documentos.",
    foco: esVendedor ? "docVendedorNumero" : "docPropietarioNumero",
  };
}

/** Error del POST de simular; el 403 lo trata la página. `valores`: lo que se envió. */
export function errorAlSimular(err: unknown, valores: ValoresSimulador): ErrorSimulacion {
  const status = err instanceof ApiError ? err.status : 0;
  const cuerpo = (err instanceof ApiError && err.body && typeof err.body === "object" ? err.body : {}) as Record<string, unknown>;
  const codigo = typeof cuerpo.error === "string" ? cuerpo.error : "";
  const resolver = (): Omit<ErrorSimulacion, "tono"> & { tono?: "info" } => {
    if (codigo === "actor_requerido") {
      return { mensaje: "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo." };
    }
    if (status === 401) return { mensaje: "Tu sesión expiró. Vuelve a iniciar sesión." };
    if (status === 429) return errorDeLimite(cuerpo.retryAfterSeconds);
    if (codigo === "documento_invalido") return errorDeDocumento(cuerpo.field, valores);
    if (codigo === "documento_propietario_requerido") return errorDePropietario(valores);
    const conocido = ERRORES.get(codigo);
    if (conocido) return conocido;
    if ([0, 502, 504].includes(status)) return { mensaje: "No recibimos la respuesta. Inténtalo de nuevo en unos minutos." };
    return { mensaje: "No pudimos simular la cotización. Inténtalo de nuevo." };
  };
  return { tono: "error", ...resolver() };
}
