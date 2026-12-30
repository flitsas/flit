import type { FuenteComparendos, OrigenComparendo, ResultadoCotizacion } from "@/lib/api/tramites-cotizacion";
import { formatCOP } from "@/lib/format/currency";
import { Desplegable } from "./piezas";

const ORIGEN: Record<OrigenComparendo, string> = { vehicle: "Vehículo", buyer: "Comprador", seller: "Vendedor" };

function resultadoFuente({ kind, status, count, amountCop }: FuenteComparendos, fines: ResultadoCotizacion["fines"]): string {
  if (status === "not_applicable") return "no aplica";
  if (status === "not_requested") return "no se indicó su documento";
  // Sin respuesta o sin cantidad no se puede afirmar que no hay comparendos.
  if (status !== "answered" || count === null) return "no se pudo consultar";
  if (count === 0) return "sin comparendos";
  const cantidad = count === 1 ? "1 comparendo" : `${count} comparendos`;
  const faltanValores = amountCop === null || fines?.some((f) => f.sourceKind === kind && f.amountCop === null);
  return faltanValores ? `${cantidad}; hay valores sin informar` : `${cantidad} por ${formatCOP(amountCop)}`;
}

/** Bajo el rubro de comparendos: qué respondió cada fuente y, solo al desplegar, los números. */
export function DetalleComparendos({
  resultado: { finesSources, fines, hasFines },
  sumados,
  clave,
}: {
  resultado: ResultadoCotizacion;
  /** El rubro entró en el total. */
  sumados: boolean;
  clave: string;
}) {
  return (
    <>
      <ul>
        {finesSources.map((fuente) => (
          <li key={fuente.kind}>{`${ORIGEN[fuente.kind] ?? "Otra fuente"}: ${resultadoFuente(fuente, fines)}`}</li>
        ))}
      </ul>
      {hasFines && !sumados && <p>Estos comparendos no se sumaron al total.</p>}
      {fines && fines.length > 0 && (
        <Desplegable clave={clave} ver="Ver números de comparendo" ocultar="Ocultar números de comparendo">
          <ul className="tabular-nums">
            {fines.map((f, i) => (
              <li key={i}>
                <span className="[overflow-wrap:anywhere]">{f.number || "Sin número"}</span>
                {` · ${f.amountCop === null ? "Valor sin informar" : formatCOP(f.amountCop)}`}
              </li>
            ))}
          </ul>
        </Desplegable>
      )}
    </>
  );
}
