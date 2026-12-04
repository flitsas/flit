// Fusión incremental de la grilla del lote (HU #13748, F04-C3). Cada sondeo trae solo los vehículos y las celdas con versión
// mayor que la que ya tiene el cliente; el estado global, las columnas y el avance vienen siempre. Fusiona por vehículo
// (`vehiculos[].id`) y, dentro de él, por fuente (`celdas[].fuente`); lo no recibido se conserva tal cual. Los datos de la fila
// (documento declarado y propietarios, HU #14087) son los de la última versión recibida de la fila.
import { reconsultaEnCurso } from "@/lib/saneamiento/estados";
import type { CeldaGrilla, FilaVehiculo, Grilla } from "@/lib/tablero/api";

const porOrden = (a: FilaVehiculo, b: FilaVehiculo) => a.orden - b.orden;

function fusionarVehiculo(actual: FilaVehiculo, recibido: FilaVehiculo): FilaVehiculo {
  const recibidas = new Map(recibido.celdas.map((c) => [c.fuente, c]));
  // Una celda con versión menor que la que ya se tiene es una respuesta atrasada: no pisa la vigente.
  const vigente = (anterior: CeldaGrilla): CeldaGrilla => {
    const nueva = recibidas.get(anterior.fuente);
    return nueva && nueva.version >= anterior.version ? nueva : anterior;
  };
  const conocidas = new Set(actual.celdas.map((c) => c.fuente));
  // HU #14562 AC30 (H1): con versión de fila, una fila atrasada no pisa los datos de fila (veredicto, derivación, marca).
  const atrasada = actual.version != null && recibido.version != null && recibido.version < actual.version;
  return {
    ...actual,
    ...(atrasada ? {} : recibido),
    celdas: [...actual.celdas.map(vigente), ...recibido.celdas.filter((c) => !conocidas.has(c.fuente))],
  };
}

/** Pone los cambios recibidos encima de la grilla vigente, sin mutarla. Sin grilla previa, los cambios son la grilla. */
export function fusionarCeldas(actual: Grilla | null, cambios: Grilla): Grilla {
  if (!actual) return { ...cambios, vehiculos: [...cambios.vehiculos].sort(porOrden) };

  const recibidos = new Map(cambios.vehiculos.map((v) => [v.id, v]));
  const conocidos = new Set(actual.vehiculos.map((v) => v.id));
  const vehiculos = [
    ...actual.vehiculos.map((v) => {
      const recibido = recibidos.get(v.id);
      return recibido ? fusionarVehiculo(v, recibido) : v;
    }),
    ...cambios.vehiculos.filter((v) => !conocidos.has(v.id)),
  ].sort(porOrden);

  // HU #14563 B1/B2: conteos y lote viajan en cada delta; un backend que no los manda conserva los que ya se tenían (AC31).
  const cabecera: Grilla = { ...cambios, conteos: cambios.conteos ?? actual.conteos, lote: cambios.lote ?? actual.lote };
  if (!cabecera.conteos) delete cabecera.conteos;
  if (!cabecera.lote) delete cabecera.lote;

  // Punto 3: la lista de pegadas viaja siempre y manda sobre el `pegada` de cada fila (las que se pegan solo por tiempo no se reenvían).
  if (cambios.vehiculos_pegados) {
    const pegados = new Set(cambios.vehiculos_pegados);
    return { ...cabecera, vehiculos: vehiculos.map((v) => ({ ...v, pegada: pegados.has(v.id) })) };
  }
  return { ...cabecera, vehiculos };
}

const SIN_TERMINAR: ReadonlySet<CeldaGrilla["estado"]> = new Set(["PENDIENTE", "EN_CURSO"]);

/** Queda alguna celda PENDIENTE o EN_CURSO (sin contar la reconsulta del saneamiento, que no es del lote). */
export function hayCeldasPendientes(grilla: Grilla | null): boolean {
  return !!grilla?.vehiculos.some((v) => v.celdas.some((c) => SIN_TERMINAR.has(c.estado)));
}

/**
 * Queda alguna celda PENDIENTE o EN_CURSO, o (HU #14811) alguna reconsulta del saneamiento EN_CURSO con `vence_en` posterior a
 * `ahora`: el sondeo sigue; si no, se detiene. Una reconsulta vencida ya no sondea (el reloj del FE la pinta no confirmada).
 */
export function hayPendientes(grilla: Grilla | null, ahora: Date = new Date()): boolean {
  return hayCeldasPendientes(grilla) || !!grilla?.vehiculos.some((v) => reconsultaEnCurso(v.saneamiento?.reconsulta, ahora));
}

/**
 * Reproceso optimista: la celda vuelve a PENDIENTE (gris), su vehículo deja de estar terminado y el lote pasa a EN_PROCESO,
 * como hace la API (HU #13746). El siguiente sondeo trae la versión del servidor y, si era un RUNT, las celdas que bloqueaba.
 */
export function marcarReprocesada(grilla: Grilla, celdaId: string): Grilla {
  return {
    ...grilla,
    estado: "EN_PROCESO",
    vehiculos: grilla.vehiculos.map((v) =>
      v.celdas.some((c) => c.id === celdaId)
        ? {
            ...v,
            terminado: false,
            celdas: v.celdas.map((c) =>
              c.id === celdaId ? { ...c, estado: "PENDIENTE", tipo_error: null, motivo_na: null, dato_obtenido_en: null, reutilizada: false } : c,
            ),
          }
        : v,
    ),
  };
}

/**
 * Reintento manual optimista (Punto 3): la placa (o todas, sin `vehiculoId`) deja de estar pegada y el contador del lote
 * baja, para que la acción desaparezca al instante; el refresco inmediato trae enseguida el estado del servidor.
 */
export function marcarReintentada(grilla: Grilla, vehiculoId?: string): Grilla {
  if (!vehiculoId) return { ...grilla, total_pegadas: 0, vehiculos: grilla.vehiculos.map((v) => (v.pegada ? { ...v, pegada: false } : v)) };
  const estaba = grilla.vehiculos.some((v) => v.id === vehiculoId && v.pegada);
  return {
    ...grilla,
    total_pegadas: estaba ? Math.max(0, (grilla.total_pegadas ?? 0) - 1) : grilla.total_pegadas,
    vehiculos: grilla.vehiculos.map((v) => (v.id === vehiculoId ? { ...v, pegada: false } : v)),
  };
}
