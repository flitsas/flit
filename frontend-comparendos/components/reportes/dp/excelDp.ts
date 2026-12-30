import { dia, porcentaje } from "@/components/reportes/gestion/excel";
import type { XlsxColumn, XlsxSheet } from "@/lib/xlsx";
import type { FilaDp, ReporteDp } from "./tipos";

const COLUMNAS_FILA = (primera: string): XlsxColumn[] => [
  { header: primera, width: 44 },
  { header: "Enviados", width: 12 },
  { header: "Favorables", width: 12 },
  { header: "Desfavorables", width: 14 },
  { header: "Sin respuesta", width: 14 },
  { header: "Tasa de éxito (%)", width: 16 },
  { header: "Días hasta la respuesta", width: 22 },
];
const fila = (f: FilaDp, nombre: string) => [nombre, f.enviados, f.favorables, f.desfavorables, f.sinRespuesta, porcentaje(f.tasaExito), f.diasPromedio];

/** Hojas de Derechos de petición: las mismas cifras de la pantalla (la tasa y el ahorro son los del Resumen). */
export function hojasDp(d: ReporteDp, termino?: Map<string, { respondidos: number; aTiempo: number }>): XlsxSheet[] {
  const hojas: XlsxSheet[] = [
    {
      name: "Indicadores",
      columns: [{ header: "Indicador", width: 44 }, { header: "Valor", width: 18 }],
      rows: [
        ["Tasa de éxito (%)", porcentaje(d.tasaExito)],
        ["Favorables (respondidos en el periodo)", d.favorables],
        ["Desfavorables (respondidos en el periodo)", d.desfavorables],
        ["Ahorro confirmado (valor al radicar, incluye intereses)", d.ahorro],
        ["Ahorro por confirmar", d.ahorroPorConfirmar ?? 0],
        ["Favorables por confirmar", d.dpPorConfirmar ?? 0],
        ["Enviados (radicados en el periodo)", d.enviados],
        ["Cartas en que salieron", d.cartas ?? null],
        ["Esperando respuesta a hoy", d.sinRespuesta],
        ["Vencidos sin respuesta a hoy", d.totalVencidos],
      ],
    },
    {
      name: "Enviados y respondidos",
      columns: [{ header: "Día", width: 14 }, { header: "Enviados (acumulado)", width: 20 }, { header: "Respondidos (acumulado)", width: 22 }],
      rows: d.acumulado.map((p) => [dia(p.dia), p.enviados, p.respondidos]),
    },
    {
      name: "Por organismo",
      // Epic #14971: respondidos en término y respondidos, unidos por la clave de la fila (si cargaron).
      columns: [...COLUMNAS_FILA("Organismo"), { header: "Cartas", width: 12 }, ...(termino ? [{ header: "Respondidos en término", width: 22 }, { header: "Respondidos", width: 14 }] : [])],
      rows: d.porOrganismo.map((f) => {
        const t = termino?.get(f.clave);
        return [...fila(f, f.nombre), f.cartas ?? null, ...(termino ? [t ? t.aTiempo : null, t ? t.respondidos : null] : [])];
      }),
    },
    {
      name: "Por infracción",
      columns: COLUMNAS_FILA("Infracción"),
      rows: d.porInfraccion.map((f) => fila(f, f.clave ? `${f.clave} ${f.nombre}` : f.nombre)),
    },
    {
      name: "Organismo e infracción",
      columns: [
        { header: "Organismo", width: 44 },
        { header: "Infracción", width: 12 },
        { header: "Enviados", width: 12 },
        { header: "Favorables", width: 12 },
        { header: "Desfavorables", width: 14 },
        { header: "Tasa de éxito (%)", width: 16 },
      ],
      rows: d.cruce.map((c) => [c.organismo, c.infraccion, c.enviados, c.favorables, c.desfavorables, porcentaje(c.tasaExito)]),
    },
    {
      name: "Favorables",
      columns: [
        { header: "Comparendo", width: 22 },
        { header: "Placa", width: 10 },
        { header: "Radicado", width: 20 },
        { header: "Organismo", width: 40 },
        { header: "Radicación", width: 12 },
        { header: "Respuesta", width: 12 },
        { header: "Valor al radicar", width: 18 },
      ],
      rows: d.positivos.map((p) => [p.numero, p.placa, p.radicado, p.organismo, dia(p.fechaRadicacion), dia(p.fechaRespuesta), p.valorAlRadicar]),
      notes: d.totalPositivos > d.positivos.length ? [`Se incluyen los ${d.positivos.length} más recientes de ${d.totalPositivos}.`] : undefined,
    },
    {
      name: "Vencidos sin respuesta",
      columns: [
        { header: "Comparendo", width: 22 },
        { header: "Placa", width: 10 },
        { header: "Radicado", width: 20 },
        { header: "Organismo", width: 40 },
        { header: "Radicación", width: 12 },
        { header: "Plazo", width: 12 },
        { header: "Días vencido", width: 12 },
      ],
      rows: d.vencidos.map((v) => [v.numero, v.placa, v.radicado, v.organismo, dia(v.fechaRadicacion), dia(v.fechaLimite), v.diasVencido]),
      notes: d.totalVencidos > d.vencidos.length ? [`Se incluyen los ${d.vencidos.length} más antiguos de ${d.totalVencidos}.`] : undefined,
    },
  ];
  if (d.consolidado)
    hojas.push({
      name: "Consolidado por empresa",
      columns: [
        { header: "Empresa", width: 36 },
        { header: "Organismo", width: 40 },
        { header: "Enviados", width: 12 },
        { header: "Favorables", width: 12 },
        { header: "Desfavorables", width: 14 },
        { header: "Sin respuesta", width: 14 },
        { header: "Tasa de éxito (%)", width: 16 },
        { header: "Cartas", width: 12 },
      ],
      rows: d.consolidado.map((c) => [c.empresa, c.organismo, c.enviados, c.favorables, c.desfavorables, c.sinRespuesta, porcentaje(c.tasaExito), c.cartas ?? null]),
    });
  return hojas;
}
