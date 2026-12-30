"use client";

import { useId } from "react";
import { iconoComo } from "@flit/ui/iconoComo";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { RowActions } from "@/components/atom/RowActions";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import type { OtTariffImport } from "@/lib/api/admin-ot-tarifario";
import { formatFechaHora } from "@/lib/format/date";
import { cantidad } from "./columnas-tarifario";

const IconoRetomar = iconoComo("reintento");

/**
 * Un lote sin confirmar cuya vista previa ya no vale. Manda `isStale` si el servidor lo informa; mientras no llegue, lo
 * está si otro lote del mismo año se confirmó después de crearlo. No detecta un TOTAL editado a mano.
 */
export function estaDesactualizado(lote: OtTariffImport, lotes: readonly OtTariffImport[]): boolean {
  if (lote.status !== "preview") return false;
  if (lote.isStale !== undefined) return lote.isStale;
  const creado = Date.parse(lote.createdAt);
  return lotes.some((l) => l.id !== lote.id && l.confirmedAt !== null && Date.parse(l.confirmedAt) > creado);
}

function estadoDe(lote: OtTariffImport, lotes: readonly OtTariffImport[]): { label: string; tone: StatusTone } {
  if (lote.status === "confirmed") return { label: "Confirmada", tone: "success" };
  if (lote.status === "rejected") return { label: "Rechazada", tone: "danger" };
  return estaDesactualizado(lote, lotes)
    ? { label: "Desactualizada", tone: "neutral" }
    : { label: "Sin confirmar", tone: "info" };
}

type CampoConteo =
  | "rowCount"
  | "insertedCount"
  | "updatedCount"
  | "retiredCount"
  | "controlNoOkCount"
  | "sinTipoActivoCount"
  | "varianteCount";

const CONTEOS: readonly [CampoConteo, string][] = [
  ["rowCount", "Filas"],
  ["insertedCount", "Altas"],
  ["updatedCount", "Actualizaciones"],
  ["retiredCount", "Retiros"],
  ["controlNoOkCount", "CONTROL distinto de OK"],
  ["sinTipoActivoCount", "SIN TIPO ACTIVO"],
  ["varianteCount", "VARIANTE"],
];

function conteo(lote: OtTariffImport, campo: CampoConteo): string | null {
  // En un rechazo no se leyó ninguna fila: los ceros del servidor no son un conteo.
  if (lote.status === "rejected") return "—";
  const valor = lote[campo];
  return valor === undefined ? null : cantidad(valor);
}

/** Últimas cargas del año, con la opción de retomar una vista previa sin confirmar (HU #15295 §8). */
export function OtTarifarioHistorial({
  anio,
  status,
  lotes,
  ocupado,
  onReintentar,
  onRetomar,
}: {
  anio: number;
  status: Exclude<UiStatus, "empty">;
  lotes: OtTariffImport[];
  ocupado: boolean;
  onReintentar: () => void;
  onRetomar: (lote: OtTariffImport) => void;
}) {
  const idTitulo = useId();
  const pg = usePaginacion("ot.tarifario.lotes");

  const columnas: DataTableColumn<OtTariffImport>[] = [
    { key: "fecha", header: "Fecha", render: (l) => formatFechaHora(l.createdAt) },
    {
      key: "archivo",
      header: "Archivo",
      render: (l) => (
        <div className="min-w-0 [overflow-wrap:anywhere]">
          <span className="block font-semibold">{l.sourceFilename}</span>
          {l.sourceTitle && <span className="block text-[color:var(--di-text-tertiary)]">{l.sourceTitle}</span>}
        </div>
      ),
    },
    { key: "estado", header: "Estado", render: (l) => <StatusBadge {...estadoDe(l, lotes)} /> },
    // Un conteo que el servidor todavía no informa en ningún lote no lleva columna.
    ...CONTEOS.filter(([campo]) => lotes.some((l) => l[campo] !== undefined)).map(
      ([campo, header]): DataTableColumn<OtTariffImport> => ({
        key: campo,
        header,
        align: "right",
        render: (l) => conteo(l, campo),
      }),
    ),
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (l) =>
        l.status === "preview" && !estaDesactualizado(l, lotes) ? (
          <RowActions
            actions={[
              {
                icon: IconoRetomar,
                label: `Retomar carga de ${l.sourceFilename}, ${formatFechaHora(l.createdAt)}`,
                onClick: () => onRetomar(l),
                disabled: ocupado,
              },
            ]}
          />
        ) : null,
    },
  ];

  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-3">
      <div>
        <h2 id={idTitulo} className="text-lg font-semibold text-[color:var(--di-heading)]">
          Historial de cargas
        </h2>
        <p className={HINT_CLS}>Se muestran las últimas 100 cargas de este año.</p>
      </div>
      <UiStateBoundary
        status={status === "ready" && lotes.length === 0 ? "empty" : status}
        emptyMessage="Aún no hay cargas para este año."
        errorMessage="No se pudo cargar el historial de cargas."
        onRetry={onReintentar}
      >
        <DataTable
          columns={columnas}
          rows={pg.paginar(lotes)}
          getRowKey={(l) => l.id}
          minWidth={1200}
          ariaLabel={`Historial de cargas ${anio}`}
          pagination={{
            page: pg.page,
            pageSize: pg.pageSize,
            totalCount: lotes.length,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      </UiStateBoundary>
    </section>
  );
}
