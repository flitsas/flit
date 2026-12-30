import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { DataTable } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { usePaginacion } from "@/components/atom/usePaginacion";
import type { CobroDelArchivo, OtTariffImport } from "@/lib/api/admin-ot-tarifario";
import { COLUMNAS_COBRO } from "./columnas-cobros";
import { cantidad, contar } from "./columnas-tarifario";

/** Cambio de la marca de impuesto que hará la carga; `null` si no la cambia. */
export function cambioDeMarca({ taxFlag }: OtTariffImport): string | null {
  if (!taxFlag?.willChange) return null;
  return taxFlag.fileValue === "SI"
    ? "Al confirmar, la marca de impuesto o semaforización pasa de No cobra a Sí cobra."
    : "Al confirmar, la marca de impuesto o semaforización pasa de Sí cobra a No cobra.";
}

function marcaSinCambio({ taxFlag }: OtTariffImport): string | null {
  if (!taxFlag || taxFlag.willChange || taxFlag.fileValue === "POR_CONFIRMAR") return null;
  return taxFlag.fileValue === null
    ? "El archivo no trae la marca de impuesto o semaforización. La actual se conserva."
    : "La marca de impuesto o semaforización del archivo coincide con la actual.";
}

/** Con 0 cobros habla el aviso `COBROS_SIN_HOJA`. */
function cobrosDelArchivo({ additionalChargeCount: n }: OtTariffImport): string | null {
  if (n === undefined || n === 0) return null;
  if (n === null) return "El archivo no trae cobros adicionales. Los vigentes se conservan.";
  return n === 1
    ? "El archivo trae 1 cobro adicional. Al confirmar reemplaza los vigentes. No se incluye en el TOTAL."
    : `El archivo trae ${cantidad(n)} cobros adicionales. Al confirmar reemplazan los vigentes. No se incluyen en el TOTAL.`;
}

const AVISOS = new Map<string, (n: number) => string>([
  [
    "CONCEPTO_VACIO",
    (n) => `${contar(n, "concepto vacío se cargará", "conceptos vacíos se cargarán")} como NO APLICA.`,
  ],
  [
    "OTROS_SERVICIOS_OMITIDOS",
    (n) =>
      n === 1
        ? "1 fila de la hoja Otros servicios no se carga: FLIT no la cotiza."
        : `${cantidad(n)} filas de la hoja Otros servicios no se cargan: FLIT no las cotiza.`,
  ],
  ["RETENCION_OMITIDA", () => "La retención en la fuente del archivo no se carga: la calcula la cotización."],
  ["COBROS_SIN_HOJA", () => "La hoja Cobros adicionales no trae datos. Los cobros vigentes se conservan."],
  [
    "COBRO_SIN_VALOR",
    (n) =>
      n === 1
        ? "1 cobro no trae importe. Se mostrará con «Valor por confirmar»."
        : `${cantidad(n)} cobros no traen importe. Se mostrarán con «Valor por confirmar».`,
  ],
  ["IMPUESTO_POR_CONFIRMAR", () => "El archivo dice que el impuesto está por confirmar. La marca actual no cambia."],
]);

const COLUMNAS_TABLA = COLUMNAS_COBRO.map((c) => ({
  key: c.id,
  header: c.encabezado,
  align: c.alineacion,
  render: (cobro: CobroDelArchivo) => c.celda?.(cobro) ?? c.texto(cobro),
  cellClassName: "max-lg:[overflow-wrap:anywhere] lg:[overflow-wrap:break-word]",
}));

function CobrosDelArchivo({ cobros }: { cobros: CobroDelArchivo[] }) {
  const pg = usePaginacion("ot.tarifario.cobros-archivo");
  return (
    <TarjetaPlegable titulo="Cobros que trae el archivo" nivelTitulo={4}>
      <DataTable
        columns={COLUMNAS_TABLA}
        rows={pg.paginar(cobros)}
        // Un cobro del archivo aún no tiene id; la lista no cambia mientras se ve.
        getRowKey={(c) => String(cobros.indexOf(c))}
        minWidth={1000}
        tarjeta={false}
        ariaLabel="Cobros que trae el archivo"
        pagination={{
          page: pg.page,
          pageSize: pg.pageSize,
          totalCount: cobros.length,
          onPageChange: pg.setPage,
          onPageSizeChange: pg.setPageSize,
        }}
      />
    </TarjetaPlegable>
  );
}

/** Lo que el Excel trae además de las filas (HU #15318 AC3). Sin nada que decir, no se monta. */
export function AvisosPreviewTarifario({ lote }: { lote: OtTariffImport }) {
  const cambio = cambioDeMarca(lote);
  const textos = [marcaSinCambio(lote), cobrosDelArchivo(lote)].filter((t) => t !== null);
  const avisos = (lote.warnings ?? []).flatMap(({ code, count }) => {
    const texto = AVISOS.get(code)?.(count);
    return texto ? [{ code, texto }] : [];
  });
  const cobros = lote.additionalCharges ?? [];
  if (!cambio && textos.length === 0 && avisos.length === 0 && cobros.length === 0) return null;
  return (
    <div className="flex flex-col gap-3 text-sm text-[color:var(--di-text-primary)]">
      <h4 className="text-sm font-semibold text-[color:var(--di-heading)]">Qué más trae el archivo</h4>
      {cambio && (
        <InlineAlert tone="warning" vivo={false}>
          {cambio}
        </InlineAlert>
      )}
      {textos.map((t) => (
        <p key={t}>{t}</p>
      ))}
      {avisos.length > 0 && (
        <InlineAlert tone="info" vivo={false}>
          <ul aria-label="Avisos del archivo" className="list-disc pl-5">
            {avisos.map(({ code, texto }) => (
              <li key={code}>{texto}</li>
            ))}
          </ul>
        </InlineAlert>
      )}
      {cobros.length > 0 && <CobrosDelArchivo cobros={cobros} />}
    </div>
  );
}
