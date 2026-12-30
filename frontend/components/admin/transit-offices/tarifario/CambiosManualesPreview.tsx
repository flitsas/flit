import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { usePaginacion } from "@/components/atom/usePaginacion";
import type { CambioManual, OtTariffImport } from "@/lib/api/admin-ot-tarifario";
import { formatCOP } from "@/lib/format/currency";
import { COLUMNAS_COBRO } from "./columnas-cobros";
import { cantidad, COLUMNAS_TARIFARIO, contar, ORIGEN } from "./columnas-tarifario";

const VACIO = "—";
const encabezados = (columnas: readonly { id: string; encabezado: string }[]): [string, string][] =>
  columnas.map((c) => [c.id, c.encabezado]);

/** Encabezado de cada campo que puede cambiar, incluidos los que la tabla resume en una sola columna. */
const CAMPOS: Record<CambioManual["kind"], Map<string, string>> = {
  row: new Map([
    ...encabezados(COLUMNAS_TARIFARIO),
    ["vehicleTariffClassId", "CLASE"],
    ["procedureTypeId", "TIPO EN FLIT"],
  ]),
  charge: new Map([...encabezados(COLUMNAS_COBRO), ["vehicleTariffClassId", "CLASE"], ["rate", "VALOR"]]),
};

/** Un campo sin encabezado conocido no se nombra: ningún código técnico llega a la pantalla. */
const camposQueCambian = ({ kind, changedFields }: CambioManual): string =>
  [...new Set(changedFields.flatMap((c) => CAMPOS[kind].get(c) ?? []))].join(", ") || VACIO;

const importe = (valor: number | null) => (valor === null ? VACIO : formatCOP(valor));

const COLUMNAS: DataTableColumn<CambioManual>[] = [
  { key: "registro", header: "Registro", render: (c) => (c.kind === "charge" ? `Cobro: ${c.label}` : c.label) },
  { key: "origen", header: "Origen", render: (c) => <StatusBadge {...ORIGEN[c.origin]} /> },
  {
    key: "accion",
    header: "Qué pasa",
    render: (c) =>
      c.action === "retire" ? <StatusBadge label="Se retira" tone="danger" /> : <StatusBadge label="Cambia" tone="warning" />,
  },
  { key: "campos", header: "Campos que cambian", render: camposQueCambian },
  { key: "actual", header: "Valor actual", align: "right", render: (c) => importe(c.currentTotalCop) },
  { key: "nuevo", header: "Valor del archivo", align: "right", render: (c) => importe(c.newTotalCop) },
];

const conteos = ({ manualUpdatedCount: cambian = 0, manualRetiredCount: seRetiran = 0 }: OtTariffImport) => ({
  cambian,
  seRetiran,
});

/** Recuento para el modal de confirmar; `null` si la carga no toca registros hechos a mano. */
export function resumenCambiosManuales(lote: OtTariffImport): string | null {
  const { cambian, seRetiran } = conteos(lote);
  if (cambian + seRetiran === 0) return null;
  return `Incluye ${contar(cambian, "cambio", "cambios")} y ${contar(seRetiran, "retiro", "retiros")} de registros hechos a mano.`;
}

/** Filas y cobros creados o editados a mano que la carga cambia o retira (D-5: manda el archivo). */
export function CambiosManualesPreview({ lote }: { lote: OtTariffImport }) {
  const pg = usePaginacion("ot.tarifario.cambios-manuales");
  const { cambian, seRetiran } = conteos(lote);
  if (cambian + seRetiran === 0) return null;
  const cambios = lote.manualChanges ?? [];
  return (
    <div className="flex flex-col gap-3">
      <InlineAlert tone="warning" vivo={false}>
        {`Este archivo cambia ${cantidad(cambian)} y retira ${cantidad(seRetiran)} registros creados o editados a mano. Si confirmas, manda el archivo.`}
      </InlineAlert>
      {cambios.length > 0 && (
        <TarjetaPlegable titulo="Cambios sobre registros manuales" nivelTitulo={4} abiertaInicial>
          <DataTable
            columns={COLUMNAS}
            rows={pg.paginar(cambios)}
            getRowKey={(c) => `${c.kind}-${c.id}`}
            minWidth={900}
            tarjeta={false}
            ariaLabel="Cambios sobre registros manuales"
            pagination={{
              page: pg.page,
              pageSize: pg.pageSize,
              totalCount: cambios.length,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
          {lote.manualChangesTruncated && (
            <p className="mt-2 text-sm text-[color:var(--di-text-primary)]">Se muestran los primeros 200 cambios.</p>
          )}
        </TarjetaPlegable>
      )}
    </div>
  );
}
