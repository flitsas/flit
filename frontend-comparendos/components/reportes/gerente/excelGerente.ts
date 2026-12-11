// Excel de la reportería para el gerente (Epic #14971, HU #14990): las hojas nuevas de Resumen, Gestión, Derechos de
// petición y Vehículos. Se arman con los datos YA cargados en la pantalla (sin pedir nada nuevo), así las cifras del
// archivo son las de la pantalla. Cada parte devuelve sus hojas y lo que la hoja «Notas» debe decir de ellas: si son «a
// hoy» o «del periodo», o que no se incluyeron porque no cargaron.
import { etiquetaMes } from "@/lib/reportes";
import type {
  CarteraGerente,
  ConductoresGerente,
  DpGerente,
  FichaPlaca,
  Hallazgo,
  MesInfraccion,
  OperacionGerente,
  VehiculosGerente,
} from "@/lib/gerente";
import { esMesEnCurso } from "@/lib/gerente";
import type { XlsxSheet } from "@/lib/xlsx";
import { dia, porcentaje } from "@/components/reportes/gestion/excel";

/** Una parte de la pantalla tal como está: sus datos si cargaron, o en qué quedó. */
export type Parte<T> = { estado: "ready"; datos: T } | { estado: "error" | "loading" | "sin-abrir" };

export interface HojasConNotas {
  hojas: XlsxSheet[];
  /** Líneas para «Notas»: la base de cada hoja nueva y lo que no se incluyó. */
  notas: string[];
}

/** Una parte cargada en la pantalla, o en qué quedó (para «Notas»). */
export function parte<T>(c: { estado: "loading" | "ready" | "error"; datos: T | null }, abierta = true): Parte<T> {
  if (!abierta) return { estado: "sin-abrir" };
  if (c.estado === "ready" && c.datos !== null) return { estado: "ready", datos: c.datos };
  return { estado: c.estado === "ready" ? "error" : c.estado };
}

/** «No se incluyó la hoja X: …», según en qué quedó la parte. */
function faltante(nombre: string, p: Parte<unknown>): string {
  if (p.estado === "sin-abrir") return `No se incluyó la hoja «${nombre}»: no se abrió en la pantalla.`;
  if (p.estado === "loading") return `No se incluyó la hoja «${nombre}»: todavía estaba cargando.`;
  return `No se incluyó la hoja «${nombre}»: no cargó en la pantalla.`;
}

const GRAVEDAD: Record<string, string> = { alerta: "Alerta", info: "Informativo" };
const TIPO_HALLAZGO: Record<string, string> = {
  cobroCoactivo: "Cobro coactivo",
  plazosProximoMes: "Plazos del próximo mes",
  autoridadPrincipal: "Autoridad principal",
  concentracion: "Concentración",
  evitables: "Evitables",
  tendencia: "Tendencia",
};

// ── Resumen ─────────────────────────────────────────────────────────────────────────────────────────────────────────

/** «Lo que hay que saber», «Cartera» y, si se abrió, «Serie por fecha de infracción». */
export function hojasResumenGerente(
  partes: { hallazgos: Parte<Hallazgo[]>; cartera: Parte<CarteraGerente>; serie: Parte<MesInfraccion[]> },
  hoy?: string,
): HojasConNotas {
  const hojas: XlsxSheet[] = [];
  const notas: string[] = [];
  const { hallazgos, cartera, serie } = partes;
  if (hallazgos.estado === "ready") {
    hojas.push({
      name: "Lo que hay que saber",
      columns: [
        { header: "Tipo", width: 22 },
        { header: "Gravedad", width: 12 },
        { header: "Cifra", width: 10 },
        { header: "Unidad", width: 12 },
        { header: "Título", width: 50 },
        { header: "Detalle", width: 70 },
        { header: "Valor", width: 18 },
      ],
      // En el orden de la API, el mismo de la pantalla: primero el riesgo, luego el valor.
      rows: hallazgos.datos.map((h) => [
        TIPO_HALLAZGO[h.tipo] ?? h.tipo,
        GRAVEDAD[h.gravedad] ?? h.gravedad,
        h.cifra,
        h.unidad === "porcentaje" ? "Porcentaje" : "Cantidad",
        h.titulo,
        h.detalle,
        h.valor,
      ]),
      notes: hallazgos.datos.length === 0 ? ["Sin hallazgos para este alcance."] : ["Lo pendiente es a hoy; la tendencia compara el último mes cerrado."],
    });
    notas.push("«Lo que hay que saber»: lo pendiente a hoy; la tendencia, el último mes cerrado del periodo.");
  } else notas.push(faltante("Lo que hay que saber", hallazgos));

  if (cartera.estado === "ready") {
    const c = cartera.datos;
    hojas.push({
      name: "Cartera",
      columns: [{ header: "Parte", width: 44 }, { header: "Comparendos", width: 14 }, { header: "Valor", width: 18 }, { header: "% de los pendientes", width: 20 }],
      rows: [
        ["Pendientes (base)", c.pendientes, null, null],
        ["Vehículos con pendientes", c.vehiculos, null, null],
        ["Detectados por cámara", c.camara.cantidad, c.camara.valor, porcentaje(c.camara.porcentaje)],
        ["Evitables (SOAT y técnico-mecánica)", c.evitables.cantidad, c.evitables.valor, porcentaje(c.evitables.porcentaje)],
        // El coactivo cuenta también lo pagado: no es una parte de los pendientes (sin porcentaje).
        ["En cobro coactivo", c.coactivo.cantidad, c.coactivo.valor, porcentaje(c.coactivo.porcentaje)],
        ["Deuda promedio por vehículo con pendientes", null, c.promedioPorVehiculo, null],
      ],
      notes: ["A hoy: no depende del periodo elegido.", "El cobro coactivo incluye lo ya pagado: por eso no tiene porcentaje de los pendientes."],
    });
    notas.push("«Cartera»: a hoy (no depende del periodo).");
  } else notas.push(faltante("Cartera", cartera));

  if (serie.estado === "ready") {
    hojas.push({
      name: "Serie por fecha de infracción",
      columns: [{ header: "Mes", width: 18 }, { header: "Infracciones", width: 14 }, { header: "Valor", width: 18 }],
      rows: serie.datos.map((m) => [esMesEnCurso(m.periodo, hoy) ? `${etiquetaMes(m.periodo)} (en curso)` : etiquetaMes(m.periodo), m.cantidad, m.valor]),
      notes: ["Por el mes en que ocurrió la infracción; cuenta también lo ya pagado o resuelto."],
    });
    notas.push("«Serie por fecha de infracción»: los 12 meses que terminan en la fecha final del periodo.");
  } else notas.push(faltante("Serie por fecha de infracción", serie));
  return { hojas, notas };
}

// ── Gestión ─────────────────────────────────────────────────────────────────────────────────────────────────────────

const DIAS = ["Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo"];
const FRANJAS = [0, 3, 6, 9, 12, 15, 18, 21];

/** «Infracciones más costosas», «Sin fecha de notificación» y «Hora y día». `base`: «a hoy» o «del periodo». */
export function hojasGestionGerente(g: Parte<OperacionGerente>, conPeriodo: boolean): HojasConNotas {
  const base = conPeriodo ? "lo pendiente impuesto en el periodo" : "lo pendiente a hoy";
  if (g.estado !== "ready")
    return {
      hojas: [],
      notas: [faltante("Infracciones más costosas", g), faltante("Sin fecha de notificación", g), faltante("Hora y día", g)],
    };
  const d = g.datos;
  return {
    hojas: [
      {
        name: "Infracciones más costosas",
        columns: [{ header: "Código", width: 10 }, { header: "Infracción", width: 60 }, { header: "Pendientes", width: 12 }, { header: "Valor", width: 18 }],
        // Por valor, como llegan (el orden de la pantalla por defecto).
        rows: d.infraccionesCostosas.map((i) => [i.codigo, i.descripcion, i.cantidad, i.valor]),
        notes: [
          "Las diez que más deuda suman.",
          ...(d.concentracionValor === null ? [] : [`El 10 % de los vehículos suma el ${porcentaje(d.concentracionValor)} % de la deuda.`]),
        ],
      },
      {
        name: "Sin fecha de notificación",
        columns: [{ header: "Indicador", width: 40 }, { header: "Comparendos", width: 14 }, { header: "Valor", width: 18 }],
        rows: [["Pendientes sin fecha de notificación", d.sinNotificacion.cantidad, d.sinNotificacion.valor]],
        notes: ["Sin notificación no arrancan los plazos: no reciben derecho de petición automático."],
      },
      {
        name: "Hora y día",
        columns: [{ header: "Día", width: 12 }, ...FRANJAS.map((h) => ({ header: `${h} a ${h + 3} h`, width: 10 }))],
        rows: d.horaDia.celdas.map((fila, i) => [DIAS[i] ?? String(i), ...fila]),
        notes: [`${d.horaDia.sinHora} comparendos sin hora registrada no entran en la tabla.`],
      },
    ],
    notas: [`«Infracciones más costosas», «Sin fecha de notificación» y «Hora y día»: ${base}.`],
  };
}

// ── Derechos de petición ────────────────────────────────────────────────────────────────────────────────────────────

/** «Tipologías alegadas» y «Edad al radicar». El término por organismo va como columna en «Por organismo». */
export function hojasDpGerente(g: Parte<DpGerente>): HojasConNotas {
  if (g.estado !== "ready")
    return { hojas: [], notas: [faltante("Tipologías alegadas", g), faltante("Edad al radicar", g), "La columna «En término» de «Por organismo» no se incluyó: no cargó en la pantalla."] };
  const d = g.datos;
  return {
    hojas: [
      {
        name: "Tipologías alegadas",
        columns: [
          { header: "Código", width: 10 },
          { header: "Tipología", width: 40 },
          { header: "Enviados", width: 12 },
          { header: "Valor", width: 18 },
          { header: "Favorables", width: 12 },
          { header: "Desfavorables", width: 14 },
          { header: "Tasa de éxito (%)", width: 16 },
        ],
        rows: d.tipologias.map((t) => [t.codigo, t.nombre, t.enviados, t.valor, t.favorables, t.desfavorables, porcentaje(t.tasaExito)]),
        notes: ["Cohorte: los derechos de petición radicados en el periodo, con sus respuestas."],
      },
      {
        name: "Edad al radicar",
        columns: [{ header: "Tramo", width: 30 }, { header: "Derechos de petición", width: 20 }],
        rows: [["Promedio (días desde la infracción)", d.edad.promedioDias === null ? null : Math.round(d.edad.promedioDias)], ...d.edad.tramos.map((t) => [t.tramo, t.cantidad])],
      },
    ],
    notas: [
      "«Tipologías alegadas» y «Edad al radicar»: del periodo (los radicados en él).",
      `Respondidos en término en el periodo: ${d.aTiempo} de ${d.respondidos}.`,
    ],
  };
}

// ── Vehículos ───────────────────────────────────────────────────────────────────────────────────────────────────────

/** «Placas» (la página cargada), «Conductores» (documento enmascarado) y, si hay una abierta, «Ficha <placa>». */
export function hojasVehiculos(
  partes: { placas: Parte<VehiculosGerente>; conductores: Parte<ConductoresGerente>; ficha: Parte<FichaPlaca> },
  conPeriodo: boolean,
): HojasConNotas {
  const hojas: XlsxSheet[] = [];
  const notas: string[] = [];
  const { placas, conductores, ficha } = partes;
  if (placas.estado === "ready") {
    const v = placas.datos;
    const conEmpresa = v.placas.some((p) => p.empresa);
    hojas.push({
      name: "Placas",
      columns: [
        { header: "Placa", width: 12 },
        ...(conEmpresa ? [{ header: "Empresa", width: 32 }] : []),
        { header: "Pendientes", width: 12 },
        { header: "Organismos", width: 12 },
        { header: "Valor", width: 18 },
      ],
      rows: v.placas.map((p) => [p.placa, ...(conEmpresa ? [p.empresa ?? null] : []), p.cantidad, p.organismos, p.valor]),
      notes: [`Página ${v.pagina} de ${Math.max(1, Math.ceil(v.total / 20))} (${v.total} placas en total), ordenadas por valor pendiente.`],
    });
    notas.push(`«Placas»: ${conPeriodo ? "lo pendiente impuesto en el periodo" : "lo pendiente a hoy"}; la página que se veía en la pantalla.`);
  } else notas.push(faltante("Placas", placas));

  if (conductores.estado === "ready") {
    const c = conductores.datos;
    hojas.push({
      name: "Conductores",
      columns: [{ header: "Documento", width: 18 }, { header: "Nombre", width: 24 }, { header: "Comparendos", width: 14 }, { header: "Valor", width: 18 }, { header: "Más frecuente", width: 14 }],
      // El documento SIEMPRE enmascarado, como en la pantalla: el completo solo está en el detalle del comparendo.
      rows: c.conductores.map((x) => [[x.tipoDocumento, x.documentoEnmascarado].filter(Boolean).join(" "), x.nombreCorto, x.cantidad, x.valor, x.codigoFrecuente]),
      notes: [`${c.sinConductor} comparendos sin conductor identificado no entran.`],
    });
    notas.push("«Conductores»: del periodo (los comparendos impuestos en él), con el documento enmascarado.");
  } else notas.push(faltante("Conductores", conductores));

  if (ficha.estado === "ready") {
    const f = ficha.datos;
    hojas.push({
      // Excel admite hasta 31 caracteres en el nombre de la hoja.
      name: `Ficha ${f.placa}`.slice(0, 31),
      columns: [
        { header: "Comparendo", width: 24 },
        { header: "Organismo", width: 32 },
        { header: "Infracción", width: 12 },
        { header: "Fecha de imposición", width: 18 },
        { header: "Estado", width: 16 },
        { header: "Con DP", width: 8 },
        { header: "Valor", width: 16 },
      ],
      rows: f.comparendos.map((x) => [x.numero, x.organismo, x.codigo, dia(x.fechaImposicion), x.estadoLegal, x.tieneDp ? "Sí" : "No", x.valor]),
      notes: [
        `Pendientes: ${f.pendientes.cantidad} por ${f.pendientes.valor}; resueltos: ${f.resueltos}; con DP: ${f.conDp} (${f.favorables} favorables); en cobro coactivo: ${f.coactivo.cantidad}.`,
        `Página ${f.pagina} de ${Math.max(1, Math.ceil(f.total / 20))} (${f.total} comparendos en total).`,
      ],
    });
    notas.push(`«Ficha ${f.placa}»: toda la historia de la placa, sin periodo; la página que se veía en la pantalla.`);
  } else if (ficha.estado !== "sin-abrir") notas.push(faltante("Ficha de la placa", ficha));
  return { hojas, notas };
}
