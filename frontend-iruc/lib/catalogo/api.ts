import { ApiError, apiFetch } from "../api";
import { codigoDesdeNombre } from "./codigo";
import { conexionDelBorrador, type ContratoServicio, type PruebaContrato } from "./contrato";
import type { CatalogoRepositorio, DetalleServicio } from "./repositorio";
import { PROVEEDOR_NUEVO, requiereLlave, type BorradorServicio, type EstadoServicio, type FiltrosCatalogo, type ParametroConsulta, type ServicioCatalogo, type TipoAutenticacion } from "./tipos";

/** Parámetro tal como lo devuelve core-iruc (ParametroServicio). */
interface ParametroApi {
  nombre: string;
  origen: "usuario" | "fijo";
  etiqueta: string;
  valorFijo: string;
  ubicacion: "url" | "cuerpo";
}

/** Forma que devuelve core-iruc (ServicioRespuesta): datos del servicio, de su proveedor y de su conexión. */
interface ServicioApi {
  id: string;
  codigo: string;
  nombre: string;
  categoria: string;
  estado: string;
  proveedor: { id: string; nombre: string; urlBase: string; tipoAutenticacion: string; tieneCredencial: boolean };
  url: string | null;
  metodo: "GET" | "POST";
  parametros: ParametroApi[];
  mapeo: { campoProveedor: string; campoIruc: string }[];
  contrato?: ContratoServicio;
}

function aFront(s: ServicioApi): ServicioCatalogo {
  return {
    id: s.id,
    codigo: s.codigo,
    nombre: s.nombre,
    categoria: s.categoria,
    proveedor: s.proveedor.nombre,
    estado: s.estado as ServicioCatalogo["estado"],
  };
}

function aBorrador(s: ServicioApi): BorradorServicio {
  return {
    nombre: s.nombre,
    categoria: s.categoria,
    proveedor: s.proveedor.nombre,
    url: s.url ?? "",
    metodo: s.metodo,
    parametros: s.parametros.map(
      (p): ParametroConsulta => ({
        nombre: p.nombre,
        origen: p.origen,
        etiqueta: p.etiqueta,
        valorFijo: p.valorFijo,
        ubicacion: p.ubicacion,
      }),
    ),
    mapeo: s.mapeo.map((c) => ({ campoProveedor: c.campoProveedor, campoIruc: c.campoIruc })),
  };
}

/** El id del proveedor sale de un servicio que ya lo usa (no hay endpoint de proveedores todavía). */
async function proveedorIdDe(nombre: string): Promise<string> {
  const servicios = await apiFetch<ServicioApi[]>("/catalogo/servicios");
  const id = servicios.find((s) => s.proveedor.nombre === nombre)?.proveedor.id;
  if (!id) throw new ApiError(400, "Ese proveedor no tiene servicios en el catálogo todavía. Elige otro.", "proveedor_no_encontrado");
  return id;
}

/** Proveedor nuevo del alta. La llave solo viaja si el tipo de autenticación la pide. */
function aProveedorNuevo(borrador: BorradorServicio) {
  const p = borrador.proveedorNuevo!;
  return {
    nombre: p.nombre.trim(),
    urlBase: p.urlBase.trim(),
    tipoAutenticacion: p.tipoAutenticacion,
    credencial: requiereLlave(p.tipoAutenticacion) ? p.credencial.trim() : undefined,
  };
}

/** Cuerpo común del alta y de la edición: todo lo que el backend guarda del servicio. */
function cuerpoServicio(borrador: BorradorServicio) {
  return {
    nombre: borrador.nombre.trim(),
    categoria: borrador.categoria.trim(),
    ...conexionDelBorrador(borrador),
  };
}

/**
 * Catálogo de IRUC contra core-iruc (GET /api/v1/iruc/catalogo/*). El estado «Prueba» del wizard no existe en el
 * backend (solo Activo e Inactivo): al filtrar por él la API responde 400 y la pantalla lo muestra como error.
 */
export const catalogo: CatalogoRepositorio = {
  async listar(filtros: FiltrosCatalogo = {}) {
    const q = new URLSearchParams();
    if (filtros.categoria) q.set("categoria", filtros.categoria);
    if (filtros.estado) q.set("estado", filtros.estado);
    const query = q.toString();
    const servicios = await apiFetch<ServicioApi[]>(`/catalogo/servicios${query ? `?${query}` : ""}`);
    return servicios.map(aFront);
  },

  async categorias() {
    return apiFetch<string[]>("/catalogo/categorias");
  },

  /** No hay endpoint de proveedores: se deriva de los servicios listados (solo aparecen los que tienen servicio). */
  async proveedores() {
    const servicios = await apiFetch<ServicioApi[]>("/catalogo/servicios");
    return [...new Set(servicios.map((s) => s.proveedor.nombre))].sort();
  },

  /** Datos completos del servicio para precargar la edición (GET /catalogo/servicios/{codigo}). */
  async obtener(codigo: string): Promise<DetalleServicio> {
    const s = await apiFetch<ServicioApi>(`/catalogo/servicios/${encodeURIComponent(codigo)}`);
    return {
      borrador: aBorrador(s),
      estado: s.estado as DetalleServicio["estado"],
      tipoAutenticacionProveedor: s.proveedor.tipoAutenticacion as TipoAutenticacion,
      contrato: s.contrato,
    };
  },

  /**
   * Alta en POST /catalogo/servicios (HU #14839): código, nombre, categoría, proveedor existente, endpoint, método,
   * parámetros y campos de la respuesta. La credencial de cada empresa se configura aparte, por empresa.
   */
  async publicar(borrador: BorradorServicio, pruebaContrato?: string): Promise<ServicioCatalogo> {
    // Proveedor existente por id; proveedor nuevo con su tipo de autenticación y, si lo pide, su llave (va a FLIT Consultas).
    const proveedor =
      borrador.proveedor === PROVEEDOR_NUEVO
        ? { proveedorNuevo: aProveedorNuevo(borrador) }
        : { proveedorId: await proveedorIdDe(borrador.proveedor) };
    try {
      const creado = await apiFetch<ServicioApi>("/catalogo/servicios", {
        method: "POST",
        body: { codigo: codigoDesdeNombre(borrador.nombre), ...cuerpoServicio(borrador), ...proveedor, pruebaContrato },
      });
      return aFront(creado);
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) {
        throw new ApiError(409, "Ya existe un servicio con ese nombre. Cambia el nombre y vuelve a publicar.", error.code);
      }
      throw error;
    }
  },

  /** Edición completa (PUT /catalogo/servicios/{codigo}): los mismos datos que el alta, más el estado. El código no cambia. */
  async actualizar(codigo: string, borrador: BorradorServicio, estado: EstadoServicio, pruebaContrato?: string): Promise<ServicioCatalogo> {
    // Proveedor nuevo, o el existente con su clave nueva si la cambian (vacía = se conserva la actual).
    const proveedor =
      borrador.proveedor === PROVEEDOR_NUEVO
        ? { proveedorNuevo: aProveedorNuevo(borrador) }
        : { proveedorId: await proveedorIdDe(borrador.proveedor), claveProveedor: borrador.claveProveedor?.trim() || undefined };
    const editado = await apiFetch<ServicioApi>(`/catalogo/servicios/${encodeURIComponent(codigo)}`, {
      method: "PUT",
      body: { estado, ...proveedor, ...cuerpoServicio(borrador), pruebaContrato },
    });
    return aFront(editado);
  },

  /**
   * Prueba con el proveedor, guardado o nuevo (POST /catalogo/servicios/probar-contrato). El dato de ejemplo lo pone el
   * servidor. No viaja el mapeo: la respuesta trae todos los datos y se eligen después.
   */
  async probarContrato(codigo: string, borrador: BorradorServicio): Promise<PruebaContrato> {
    const proveedor =
      borrador.proveedor === PROVEEDOR_NUEVO
        ? { proveedorNuevo: aProveedorNuevo(borrador) }
        : { proveedorId: await proveedorIdDe(borrador.proveedor) };
    const { url, metodo, parametros } = conexionDelBorrador(borrador);
    return apiFetch<PruebaContrato>("/catalogo/servicios/probar-contrato", {
      method: "POST",
      body: { codigo, ...proveedor, url, metodo, parametros },
    });
  },

  /**
   * Elimina el servicio (DELETE). Si tiene clientes habilitados la API responde 409: se muestra el motivo y se
   * recomienda inactivarlo.
   */
  async eliminar(codigo: string): Promise<void> {
    try {
      await apiFetch<void>(`/catalogo/servicios/${encodeURIComponent(codigo)}`, { method: "DELETE" });
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) {
        throw new ApiError(409, "Tiene clientes habilitados. Inactívalo para dejar de ofrecerlo.", error.code);
      }
      throw error;
    }
  },
};
