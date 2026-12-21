/**
 * Contrato de un servicio tal como lo ve quien lo consume (HU #15198/#15199). El servidor es la fuente: el contrato
 * guardado o probado llega en `contrato`. `contratoTeorico` solo sirve para la vista previa de lo que aún no se ha
 * guardado y replica a `GeneradorContrato.Teorico` de core-iruc (una prueba vigila que los errores no se separen).
 */
import type { CampoDetectado } from "./campos";
import { PROVEEDOR_NUEVO, type BorradorServicio, type CampoRespuesta, type ParametroConsulta } from "./tipos";

export type OrigenContrato = "teorico" | "probado";

export interface ErrorContrato {
  estado: number;
  codigo: string;
  mensaje: string;
  nota?: string;
}

export interface ContratoServicio {
  origen: OrigenContrato;
  /** Fecha ISO 8601; solo con origen «probado». */
  probadoEn: string | null;
  contenido: {
    solicitud: { metodo: string; ruta: string; cabeceras: Record<string, string>; cuerpo: Record<string, string> };
    respuestaCorrecta: { estado: number; cuerpo: unknown };
    errores: ErrorContrato[];
  };
}

/** Contrato probado más el comprobante que se reenvía al guardar para que quede como «probado» (vale 1 hora). */
export interface PruebaContrato {
  contrato: ContratoServicio;
  pruebaContrato: string;
  /** Datos que trae la respuesta, para elegirlos de una lista. */
  campos?: CampoDetectado[];
  /** Lo que devolvió el proveedor, sin enmascarar. Solo para quien prueba: no se guarda ni lo ve el cliente. */
  respuestaReal?: unknown;
}

export const ETIQUETA_ORIGEN: Record<OrigenContrato, string> = {
  teorico: "Ejemplo teórico",
  probado: "Probado con el proveedor",
};

const RUTA_CONSULTA = "/api/v1/external/iruc/consultas/";
const TEXTO_EJEMPLO = "texto";

/** Datos de la conexión tal como se envían al backend (alta, edición y prueba). */
export function conexionDelBorrador(borrador: BorradorServicio) {
  return {
    url: borrador.url.trim(),
    metodo: borrador.metodo,
    mapeo: (borrador.vistaDatos === "todo" ? [] : borrador.mapeo)
      .filter((c: CampoRespuesta) => c.campoProveedor.trim() && c.campoIruc.trim())
      .map((c) => ({ campoProveedor: c.campoProveedor.trim(), campoIruc: c.campoIruc.trim() })),
    parametros: borrador.parametros.map((p: ParametroConsulta) => ({
      nombre: p.nombre.trim(),
      origen: p.origen,
      etiqueta: p.origen === "usuario" ? p.etiqueta.trim() : "",
      valorFijo: p.origen === "fijo" ? p.valorFijo.trim() : "",
      ubicacion: p.ubicacion,
    })),
  };
}

/**
 * Huella local de lo que se prueba: proveedor, credencial nueva, URL, método y parámetros. Si cambia, un contrato guardado
 * o probado deja de corresponder. Los datos que se muestran no cuentan: elegirlos no exige volver a probar.
 */
export function claveConfiguracion(borrador: BorradorServicio): string {
  const { url, metodo, parametros } = conexionDelBorrador(borrador);
  // El nombre de un proveedor nuevo no cambia la consulta.
  const nuevo = borrador.proveedorNuevo;
  const credencial =
    borrador.proveedor === PROVEEDOR_NUEVO
      ? [nuevo?.urlBase.trim(), nuevo?.tipoAutenticacion, nuevo?.credencial.trim()]
      : (borrador.claveProveedor?.trim() ?? "");
  return JSON.stringify([borrador.proveedor, credencial, url, metodo, parametros]);
}

export function contratoTeorico(
  codigo: string,
  parametros: readonly Pick<ParametroConsulta, "nombre" | "origen" | "etiqueta">[],
  camposMostrados: readonly string[],
): ContratoServicio {
  const pedido = parametros.find((p) => p.origen === "usuario");
  const clave = pedido?.nombre.trim() || "dato";
  const etiqueta = pedido?.etiqueta.trim() || "dato a consultar";
  const datos = Object.fromEntries(camposMostrados.map((c) => c.trim()).filter(Boolean).map((c) => [c, TEXTO_EJEMPLO]));
  return {
    origen: "teorico",
    probadoEn: null,
    contenido: {
      solicitud: {
        metodo: "POST",
        ruta: `${RUTA_CONSULTA}${codigo.trim().toUpperCase()}`,
        cabeceras: { Authorization: "Bearer <accessToken>", "Content-Type": "application/json" },
        cuerpo: { [clave]: `<${etiqueta}>` },
      },
      respuestaCorrecta: { estado: 200, cuerpo: { mensaje: "Consulta realizada.", cupoRestante: 0, datos } },
      errores: [
        { estado: 400, codigo: "dato_requerido", mensaje: `Falta el dato a consultar: envíe el campo «${clave}».` },
        { estado: 401, codigo: "pase_vencido", mensaje: "El token de acceso venció o no es válido. Solicite uno nuevo y reintente." },
        { estado: 404, codigo: "no_habilitado", mensaje: "El servicio no está habilitado para su compañía." },
        { estado: 409, codigo: "cupo_agotado", mensaje: "El cupo de este servicio se agotó." },
        { estado: 502, codigo: "proveedor_no_responde", mensaje: "El proveedor no respondió.", nota: "No descuenta cupo ni se cobra." },
      ],
    },
  };
}
