"use client";

import { useId, type ReactNode, type RefObject } from "react";
import { Button } from "@flit/ui/Button";
import { ListaDefinicion } from "@flit/ui/ListaDefinicion";
import { METRICAS_GRID_CLS, TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { InlineAlert } from "@/components/atom/InlineAlert";
import type { OtTariffImport } from "@/lib/api/admin-ot-tarifario";
import { formatFechaHora } from "@/lib/format/date";
import { AvisosPreviewTarifario } from "./AvisosPreviewTarifario";
import { CambiosManualesPreview } from "./CambiosManualesPreview";
import { cantidad, contar } from "./columnas-tarifario";

interface Metrica {
  etiqueta: string;
  valor: number | undefined;
  pie?: string;
  /** Resalta en naranja si el valor es mayor que 0. */
  atencion?: boolean;
}

const NO_COTIZAN = "Se cargan y no se cotizan";

function metricas(lote: OtTariffImport): Metrica[] {
  return [
    { etiqueta: "Filas", valor: lote.rowCount },
    { etiqueta: "Altas", valor: lote.insertedCount },
    { etiqueta: "Actualizaciones", valor: lote.updatedCount, pie: "Ya existen y se reemplazan" },
    { etiqueta: "Retiros", valor: lote.retiredCount, pie: "No vienen en el archivo", atencion: true },
    { etiqueta: "CONTROL distinto de OK", valor: lote.controlNoOkCount, pie: "Incluye SIN DESGLOSE, que es válido" },
    { etiqueta: "SIN TIPO ACTIVO", valor: lote.sinTipoActivoCount, pie: NO_COTIZAN },
    { etiqueta: "VARIANTE", valor: lote.varianteCount, pie: NO_COTIZAN },
    { etiqueta: "Tipo no reconocido", valor: lote.tipoNoReconocidoCount, pie: NO_COTIZAN, atencion: true },
  ];
}

const FORMATO = { single_sheet: "Excel de una hoja", workbook: "Excel de varias hojas" };

/** Panel con su título. Sigue montado mientras se lee el detalle de una carga retomada, para no perder el foco. */
export function MarcoVistaPrevia({
  tituloRef,
  children,
}: {
  tituloRef: RefObject<HTMLHeadingElement | null>;
  children: ReactNode;
}) {
  const idTitulo = useId();
  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-4">
      <h3
        id={idTitulo}
        ref={tituloRef}
        tabIndex={-1}
        className="text-base font-semibold text-[color:var(--di-heading)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
      >
        Vista previa
      </h3>
      {children}
    </section>
  );
}

/** Resultado de leer el Excel, sin publicar (HU #15295 §6.5). Un campo que el servidor no manda no se pinta. */
export function VistaPreviaTarifario({
  lote,
  bloqueo,
  ocupado,
  onDescartar,
  onConfirmar,
}: {
  lote: OtTariffImport;
  /** Motivo por el que ya no se puede confirmar. */
  bloqueo: ReactNode | null;
  /** Hay un guardado en curso: hay que esperar para confirmar. */
  ocupado: boolean;
  onDescartar: () => void;
  onConfirmar: () => void;
}) {
  const motivo = lote.rowCount === 0 ? "El archivo no trae filas de tarifas. No se puede confirmar." : bloqueo;
  const control = lote.controlCounts;
  return (
    <>
      <ListaDefinicion
        columnas={2}
        items={[
          { termino: "Archivo", valor: lote.sourceFilename },
          { termino: "Título", valor: lote.sourceTitle },
          { termino: "Leído el", valor: formatFechaHora(lote.createdAt) },
          ...(lote.sourceFormat ? [{ termino: "Formato", valor: FORMATO[lote.sourceFormat] }] : []),
        ]}
      />
      <div className={METRICAS_GRID_CLS}>
        {metricas(lote).map(({ etiqueta, valor, pie, atencion }) =>
          valor === undefined ? null : (
            <TarjetaMetrica
              key={etiqueta}
              etiqueta={etiqueta}
              cifra={cantidad(valor)}
              pie={pie}
              pendiente={Boolean(atencion) && valor > 0}
            />
          ),
        )}
      </div>
      {control && (
        <p className="text-sm text-[color:var(--di-text-primary)]">
          {`CONTROL: ${cantidad(control.ok)} OK · ${cantidad(control.sinDesglose)} SIN DESGLOSE · ` +
            `${cantidad(control.totalEnCero)} TOTAL EN CERO · ${cantidad(control.faltaTotal)} FALTA TOTAL · ` +
            `${cantidad(control.revisar)} REVISAR`}
        </p>
      )}
      {lote.unrecognizedTypes && lote.unrecognizedTypes.length > 0 && (
        <InlineAlert tone="warning" vivo={false}>
          FLIT no reconoce estos valores de TIPO EN FLIT. Las filas se cargan, pero no se cotizan:
          <ul className="mt-1 list-disc break-words pl-5">
            {lote.unrecognizedTypes.map((t) => (
              <li key={t.value}>{`${t.value} · ${contar(t.rowCount, "fila", "filas")}`}</li>
            ))}
          </ul>
          {lote.unrecognizedTypesTruncated && (
            <p className="mt-1">Se muestran los primeros 50 valores. Puede haber más.</p>
          )}
        </InlineAlert>
      )}
      <AvisosPreviewTarifario lote={lote} />
      <CambiosManualesPreview lote={lote} />
      {motivo && <InlineAlert tone="warning">{motivo}</InlineAlert>}
      <div className="flex flex-wrap justify-end gap-2">
        <Button variant="ghost" size="sm" onClick={onDescartar}>
          Descartar vista previa
        </Button>
        {!motivo && (
          <Button size="sm" onClick={onConfirmar} disabled={ocupado}>
            Confirmar carga
          </Button>
        )}
      </div>
    </>
  );
}
