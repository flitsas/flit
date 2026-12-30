"use client";

import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { MAX_DETALLES, type DetalleCelda } from "@/lib/api/admin-ot-tarifario";
import { COLUMNAS_TARIFARIO } from "./columnas-tarifario";

const MOTIVOS = new Map<string, string>([
  ["no_numerico", "No es un número."],
  ["con_centavos", "Tiene centavos. Escribe pesos enteros."],
  ["negativo", "Es un valor negativo."],
  ["fuera_de_rango", "El valor supera el máximo permitido."],
  ["error_excel", "La celda tiene un error de Excel."],
  ["formula_sin_valor", "La fórmula no tiene resultado. Abre el archivo en Excel, guárdalo y súbelo otra vez."],
  ["obligatorio", "Falta un dato obligatorio."],
  ["fuera_de_lista", "El valor no está en la lista permitida."],
  ["duplicado", "Está repetido."],
  ["desconocido", "FLIT no reconoce este valor."],
]);

type FilaDetalle = DetalleCelda & { clave: string };

/** La letra; en la hoja Tarifas, también el encabezado de la plantilla. */
function nombreColumna({ sheet, column }: DetalleCelda): string {
  if (!column) return "—";
  const encabezado =
    sheet?.trim().toLowerCase() === "tarifas" ? COLUMNAS_TARIFARIO.find((c) => c.letra === column)?.encabezado : undefined;
  return encabezado ? `${column} · ${encabezado}` : column;
}

const COLUMNAS: DataTableColumn<FilaDetalle>[] = [
  { key: "hoja", header: "Hoja", render: (d) => d.sheet || "—" },
  { key: "fila", header: "Fila", render: (d) => d.row ?? "—" },
  { key: "columna", header: "Columna", render: nombreColumna },
  { key: "motivo", header: "Motivo", render: (d) => MOTIVOS.get(d.reason ?? "") ?? "Revisa esta celda." },
];

/** Celdas del Excel que el servidor no pudo leer (HU #15295 §6.4). Sin detalle, no pinta nada. */
export function DetalleErroresArchivo({ detalles }: { detalles: DetalleCelda[] }) {
  const pg = usePaginacion("ot.tarifario.errores");
  if (detalles.length === 0) return null;
  const filas = detalles.map((d, i) => ({ ...d, clave: String(i) }));
  return (
    <div className="flex flex-col gap-2">
      <DataTable
        columns={COLUMNAS}
        rows={pg.paginar(filas)}
        getRowKey={(d) => d.clave}
        ariaLabel="Celdas con error"
        tarjeta={false}
        pagination={{
          page: pg.page,
          pageSize: pg.pageSize,
          totalCount: filas.length,
          onPageChange: pg.setPage,
          onPageSizeChange: pg.setPageSize,
        }}
      />
      {detalles.length >= MAX_DETALLES && (
        <p className={HINT_CLS}>Se muestran los primeros {MAX_DETALLES} errores. Puede haber más.</p>
      )}
    </div>
  );
}
