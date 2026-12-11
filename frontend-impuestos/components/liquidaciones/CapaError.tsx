import { Marca } from "@/components/liquidaciones/ChipEstado";
import { SIN_ERROR, capaYError, type FuenteError } from "@/lib/flota/textos";

/**
 * C4: «Capa · Error» de una fila (grid de placas, tabla del lote y acordeón del detalle de la placa). Chip RUNT o
 * Impuestos y el texto amigable; sin falla, «Sin error». El `message` del portal nunca va aquí (C4, CONTRATO §6).
 */
export function CapaError({ fuente }: { fuente: FuenteError }) {
  const { capa, texto } = capaYError(fuente);
  if (!texto) return <span className="text-muted-foreground">{SIN_ERROR}</span>;
  return (
    <span className="flex flex-col items-start gap-1">
      {capa ? <Marca tono={capa === "RUNT" ? "purple" : "warning"}>{capa}</Marca> : null}
      <span>{texto}</span>
    </span>
  );
}
