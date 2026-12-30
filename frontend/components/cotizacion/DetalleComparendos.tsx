import type { FuenteComparendos, OrigenComparendo, ResultadoCotizacion } from "@/lib/api/tramites-cotizacion";
import { formatCOP } from "@/lib/format/currency";
import { Desplegable } from "./piezas";

const ORIGEN: Record<OrigenComparendo, string> = { vehicle: "Vehículo", buyer: "Comprador", seller: "Vendedor" };
/** Fuera de Traspaso nadie compra: el documento `buyer` es el del propietario. */
export type RotuloComprador = "Comprador" | "Propietario";

function resultadoFuente({ status, reasonCode, count, amountCop }: FuenteComparendos): string {
  if (status === "not_applicable") return "no aplica";
  if (status === "not_requested") return "no se indicó su documento";
  if (reasonCode === "consulta_simulada") return "la consulta es de prueba y no se usa para cotizar";
  if (status !== "answered") return "no se pudo consultar";
  // La fuente avisa que hay comparendos, pero no entrega la lista.
  if (count === null) return "hay comparendos, sin cantidad ni valor informados";
  if (count === 0) return "sin comparendos";
  if (amountCop === null) return count === 1 ? "1 comparendo sin valor informado" : `${count} comparendos; hay valores sin informar`;
  return `${count === 1 ? "1 comparendo" : `${count} comparendos`} por ${formatCOP(amountCop)}`;
}

/**
 * Las fuentes cuentan sus comparendos antes de quitar los repetidos: pueden sumar más que el rubro. También se aclara si
 * a una le falta un valor, porque el rubro lo tomó de otra.
 */
const difierenDelRubro = (fuentes: FuenteComparendos[], sumadoCop: number): boolean =>
  fuentes.reduce((suma, f) => suma + (f.amountCop ?? 0), 0) > sumadoCop ||
  fuentes.some((f) => f.status === "answered" && f.count !== null && f.count > 0 && f.amountCop === null);

/** Bajo el rubro de comparendos: qué respondió cada fuente y, solo al desplegar, los números. */
export function DetalleComparendos({
  resultado: { finesSources, fines, hasFines },
  sumadoCop,
  clave,
  comprador = "Comprador",
}: {
  resultado: ResultadoCotizacion;
  /** Importe del rubro en el total; `null` si no entró. */
  sumadoCop: number | null;
  clave: string;
  comprador?: RotuloComprador;
}) {
  const origen = { ...ORIGEN, buyer: comprador };
  return (
    <>
      <ul>
        {finesSources.map((fuente) => (
          <li key={fuente.kind}>{`${origen[fuente.kind] ?? "Otra fuente"}: ${resultadoFuente(fuente)}`}</li>
        ))}
      </ul>
      {hasFines && sumadoCop === null && <p>Estos comparendos no se sumaron al total.</p>}
      {sumadoCop !== null && difierenDelRubro(finesSources, sumadoCop) && (
        <p>Un mismo comparendo puede aparecer en varias consultas. En el total se cuenta una sola vez.</p>
      )}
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
