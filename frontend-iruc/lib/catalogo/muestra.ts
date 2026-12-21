import { contratoTeorico } from "./contrato";
import type { CatalogoRepositorio } from "./repositorio";
import type { BorradorServicio, EstadoServicio, FiltrosCatalogo, ServicioCatalogo } from "./tipos";

/** Datos de muestra FICTICIOS: sin personas, credenciales ni proveedores reales. */
const CATEGORIAS = ["Consulta vehicular", "Validación de identidad", "Historial de pagos", "Notificaciones"];
const PROVEEDORES = ["Proveedor Alfa", "Proveedor Beta", "Proveedor Gamma"];

export function semillaDeMuestra(): ServicioCatalogo[] {
  return [
    { id: "srv-001", codigo: "CONSULTA-FICHA", nombre: "Consulta de ficha técnica", categoria: "Consulta vehicular", proveedor: "Proveedor Alfa", estado: "Activo" },
    { id: "srv-002", codigo: "CONSULTA-GRAVAMENES", nombre: "Consulta de gravámenes", categoria: "Consulta vehicular", proveedor: "Proveedor Beta", estado: "Prueba" },
    { id: "srv-003", codigo: "VALIDA-DOCUMENTO", nombre: "Validación de documento", categoria: "Validación de identidad", proveedor: "Proveedor Gamma", estado: "Activo" },
    { id: "srv-004", codigo: "VALIDA-BIOMETRICA", nombre: "Validación biométrica", categoria: "Validación de identidad", proveedor: "Proveedor Alfa", estado: "Inactivo" },
    { id: "srv-005", codigo: "ESTADO-CUENTA", nombre: "Estado de cuenta", categoria: "Historial de pagos", proveedor: "Proveedor Beta", estado: "Activo" },
    { id: "srv-006", codigo: "AVISO-CORREO", nombre: "Aviso por correo", categoria: "Notificaciones", proveedor: "Proveedor Gamma", estado: "Prueba" },
  ];
}

/** Implementación en memoria. `retardoMs` simula la red; en pruebas va en 0. */
export function crearCatalogoDeMuestra(inicial: ServicioCatalogo[] = semillaDeMuestra(), retardoMs = 150): CatalogoRepositorio {
  const servicios = [...inicial];
  const espera = () => new Promise<void>((r) => setTimeout(r, retardoMs));
  const borradorDe = (s: ServicioCatalogo): BorradorServicio => ({
    nombre: s.nombre,
    categoria: s.categoria,
    proveedor: s.proveedor,
    url: "https://api.ejemplo.test/consulta",
    metodo: "GET",
    parametros: [],
    mapeo: [],
  });
  return {
    async listar(filtros: FiltrosCatalogo = {}) {
      await espera();
      return servicios.filter(
        (s) => (!filtros.categoria || s.categoria === filtros.categoria) && (!filtros.estado || s.estado === filtros.estado),
      );
    },
    async categorias() {
      await espera();
      return CATEGORIAS;
    },
    async proveedores() {
      await espera();
      return PROVEEDORES;
    },
    async obtener(codigo: string) {
      await espera();
      const s = servicios.find((x) => x.codigo === codigo);
      if (!s) throw new Error("No existe el servicio.");
      return { borrador: borradorDe(s), estado: s.estado as EstadoServicio };
    },
    async publicar(b: BorradorServicio) {
      await espera();
      // La credencial no se guarda en la muestra: el backend real la cifra por empresa.
      const nuevo: ServicioCatalogo = {
        id: `srv-${String(servicios.length + 1).padStart(3, "0")}`,
        codigo: b.nombre.trim().toUpperCase().replace(/\s+/g, "-"),
        nombre: b.nombre.trim(),
        categoria: b.categoria,
        proveedor: b.proveedor,
        estado: "Prueba",
      };
      servicios.push(nuevo);
      return nuevo;
    },
    async actualizar(codigo: string, b: BorradorServicio, estado: EstadoServicio) {
      await espera();
      const i = servicios.findIndex((s) => s.codigo === codigo);
      if (i < 0) throw new Error("No existe el servicio.");
      servicios[i] = { ...servicios[i], nombre: b.nombre.trim(), categoria: b.categoria.trim(), proveedor: b.proveedor, estado };
      return servicios[i];
    },
    async probarContrato(codigo: string, b: BorradorServicio) {
      await espera();
      const teorico = contratoTeorico(codigo, b.parametros, b.mapeo.map((c) => c.campoIruc));
      return { contrato: { ...teorico, origen: "probado" as const, probadoEn: new Date().toISOString() }, pruebaContrato: "muestra" };
    },
    async eliminar(codigo: string) {
      await espera();
      const i = servicios.findIndex((s) => s.codigo === codigo);
      if (i < 0) throw new Error("No existe el servicio.");
      servicios.splice(i, 1);
    },
  };
}

/** Instancia única del módulo (vive mientras dure la pestaña). */
export const catalogo: CatalogoRepositorio = crearCatalogoDeMuestra();
