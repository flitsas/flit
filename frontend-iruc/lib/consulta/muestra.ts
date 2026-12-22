import { diaDeBogota } from "../formato";
import type { ConsultaRepositorio } from "./repositorio";
import type { Cupo, FiltrosHistorial, RegistroHistorial, ServicioHabilitado } from "./tipos";

/** Datos de muestra FICTICIOS: sin personas ni datos reales. */
export const FALLO_DE_MUESTRA = "000000";

export function serviciosDeMuestra(): ServicioHabilitado[] {
  return [
    { id: "srv-001", nombre: "Consulta de ficha técnica", campo: "Placa" },
    { id: "srv-003", nombre: "Validación de documento", campo: "Número de documento" },
    { id: "srv-005", nombre: "Estado de cuenta", campo: "Número de cuenta" },
  ];
}

export function historialDeMuestra(): RegistroHistorial[] {
  const filas: [string, string, string, "Exitosa" | "Fallida"][] = [
    ["2026-11-28T14:05:00-05:00", "srv-001", "Portal web", "Exitosa"],
    ["2026-11-28T15:20:00-05:00", "srv-003", "Integración API", "Fallida"],
    ["2026-11-29T09:41:00-05:00", "srv-001", "Portal web", "Exitosa"],
    ["2026-11-30T08:12:00-05:00", "srv-005", "Portal web", "Exitosa"],
    ["2026-11-30T16:30:00-05:00", "srv-003", "Integración API", "Exitosa"],
    ["2026-12-01T10:02:00-05:00", "srv-001", "Portal web", "Fallida"],
  ];
  const nombres = Object.fromEntries(serviciosDeMuestra().map((s) => [s.id, s.nombre]));
  return filas.map(([fecha, servicioId, origen, resultado], i) => ({
    id: `con-${String(i + 1).padStart(3, "0")}`,
    fecha,
    servicioId,
    servicio: nombres[servicioId],
    usuario: i % 2 === 0 ? "usuario.uno@ejemplo.com" : "usuario.dos@ejemplo.com",
    nombreUsuario: i % 2 === 0 ? "María López" : "Andrés Ruiz",
    origen,
    resultado,
  }));
}

export interface OpcionesConsultaMuestra {
  cupo?: Cupo;
  historial?: RegistroHistorial[];
  retardoMs?: number;
}

/**
 * Implementación en memoria. `retardoMs` simula la red; en pruebas va en 0. Una consulta con el dato `000000` simula
 * la caída del proveedor (el cupo reservado se devuelve). El dato consultado NO se guarda en ninguna parte.
 */
export function crearConsultaDeMuestra({ cupo = { total: 100, usado: 20 }, historial = historialDeMuestra(), retardoMs = 150 }: OpcionesConsultaMuestra = {}): ConsultaRepositorio {
  let estadoCupo = { ...cupo };
  const registros = [...historial];
  const espera = () => new Promise<void>((r) => setTimeout(r, retardoMs));
  return {
    async servicios() {
      await espera();
      return serviciosDeMuestra();
    },
    async serviciosDePrueba() {
      await espera();
      return serviciosDeMuestra();
    },
    async cupo() {
      await espera();
      return { ...estadoCupo };
    },
    async consultar(servicioId, dato) {
      await espera();
      if (estadoCupo.usado >= estadoCupo.total) return { estado: "cupo-agotado", cupo: { ...estadoCupo } };
      const servicio = serviciosDeMuestra().find((s) => s.id === servicioId);
      const base = { id: `con-${String(registros.length + 1).padStart(3, "0")}`, fecha: new Date().toISOString(), servicioId, servicio: servicio?.nombre ?? servicioId, usuario: "usuario.uno@ejemplo.com", nombreUsuario: "María López", origen: "Portal web" };
      if (dato.trim() === FALLO_DE_MUESTRA) {
        registros.push({ ...base, resultado: "Fallida" });
        return { estado: "fallo-proveedor", cupo: { ...estadoCupo } };
      }
      estadoCupo = { ...estadoCupo, usado: estadoCupo.usado + 1 };
      registros.push({ ...base, resultado: "Exitosa" });
      return {
        estado: "ok",
        resumen: "Consulta realizada.",
        datos: JSON.stringify({ estado_licencia: "Activa", vencimiento: "2027-03-15", puntos: 0, bloqueado: false, nombre: "Dato de muestra" }),
        cupo: { ...estadoCupo },
      };
    },
    async resumenPdf() {
      await espera();
      return new Blob(["%PDF-1.4 muestra"], { type: "application/pdf" });
    },
    async detalle(id) {
      await espera();
      const r = registros.find((x) => x.id === id);
      if (!r) throw new Error("No existe la consulta de muestra.");
      const exitosa = r.resultado === "Exitosa";
      return {
        ...r,
        precioCobrado: exitosa ? 900 : 0,
        dato: "DATO-DE-MUESTRA",
        datos: exitosa ? JSON.stringify({ estado_licencia: "Activa", vencimiento: "2027-03-15", puntos: 0, bloqueado: false, nombre: "Dato de muestra" }) : null,
        respuesta: exitosa ? JSON.stringify({ estado: "Activa", vencimiento: "2027-03-15", puntos: 0, bloqueado: false, nombre: "Dato de muestra", fuente: "muestra" }) : null,
      };
    },
    async historial(filtros: FiltrosHistorial = {}) {
      await espera();
      return registros
        .filter((r) => {
          const dia = diaDeBogota(r.fecha);
          return (
            (!filtros.desde || dia >= filtros.desde) &&
            (!filtros.hasta || dia <= filtros.hasta) &&
            (!filtros.servicioId || r.servicioId === filtros.servicioId) &&
            (!filtros.resultado || r.resultado === filtros.resultado)
          );
        })
        .sort((a, b) => Date.parse(b.fecha) - Date.parse(a.fecha));
    },
  };
}

/** Instancia única del módulo (vive mientras dure la pestaña). */
export const consulta: ConsultaRepositorio = crearConsultaDeMuestra();
