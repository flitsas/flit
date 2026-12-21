import type { ContratoServicio } from "../catalogo/contrato";

/** Habilitación de un servicio a un cliente (épica #14780). Estados calculados por el backend a partir del consumo. */
export type EstadoCalculado = "Activa" | "PorAgotarse" | "Agotada" | "Pausada" | "Vencida";

export const ESTADO_TEXTO: Record<EstadoCalculado, string> = {
  Activa: "Activa",
  PorAgotarse: "Por agotarse",
  Agotada: "Agotada",
  Pausada: "Pausada",
  Vencida: "Vencida",
};

/** Estados que el Super Admin puede elegir a mano. "Por agotarse" y "Agotada" se calculan, no se eligen. */
export type EstadoElegible = "Activa" | "Pausada";

export interface Habilitacion {
  id: string;
  tenantId: string;
  cliente: string;
  servicioCodigo: string;
  servicioNombre: string;
  precio: number;
  moneda: string;
  cupoTotal: number;
  consumido: number;
  restante: number;
  porcentaje: number;
  estado: EstadoCalculado;
  saldoAFavor: number;
  inicio: string;
  fin: string | null;
  campoConsulta: string;
  /** Nombre con el que el servicio recibe el dato (clave del JSON). */
  claveConsulta: string;
  /** Nombres de los campos que devuelve el servicio (los que muestra IRUC). */
  camposRespuesta: string[];
  /** Contrato del servicio (HU #15199): solo estructura y valores de ejemplo o enmascarados. */
  contrato?: ContratoServicio;
  /** Econtrato en PDF de la habilitación (HU #15180). Sin archivo, `tieneEcontrato` es falso. */
  tieneEcontrato?: boolean;
  econtratoNombre?: string | null;
  /** Mensaje del servidor al guardar («Econtrato cargado.», etc.). Los listados no lo traen. */
  mensaje?: string | null;
}

export interface ClienteOpcion {
  id: string;
  nombre: string;
}

/** Precios de un cliente para un servicio: el pactado (si ya existe) y el costo base del servicio. */
export interface PreciosCliente {
  pactado: number | null;
  costoBase: number | null;
}

export interface ServicioOpcion {
  codigo: string;
  nombre: string;
  /** Solo se pueden habilitar servicios activos del catálogo. */
  activo: boolean;
}

export interface NuevaHabilitacion {
  tenantId: string;
  nombreCliente: string;
  servicio: string;
  precio: number;
  cupo: number;
  inicio: string;
  fin: string | null;
  correoAvisos: string;
  /** PDF opcional; con archivo la habilitación viaja como multipart. */
  econtrato?: File | null;
}

/** Correo al que se puede avisar de una recarga (HU #15187); `marcado` = va en el envío. */
export interface DestinatarioAviso {
  correo: string;
  marcado: boolean;
}

export interface ResultadoRecarga {
  /** Compañía a la que se recargó. */
  cliente: string;
  /** Confirmación del aviso, la redacta el backend: «Se avisó la recarga de <cliente>». */
  mensaje: string;
  valorPagado: number;
  precioUnitario: number;
  cuposSumados: number;
  cupoTotal: number;
  saldoAFavor: number;
}
