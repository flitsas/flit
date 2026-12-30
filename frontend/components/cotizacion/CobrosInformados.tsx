import { valorCobro } from "@/components/admin/transit-offices/tarifario/columnas-cobros";
import type { CobroInformado } from "@/lib/api/tramites-cotizacion";
import { Bloque, Desplegable, ParValor, SECUNDARIO_CLS, TEXTO_LARGO_CLS, type NivelTitulo } from "./piezas";

/** Valor del cobro con las reglas del tarifario. Los tres campos que se rellenan no intervienen en el texto. */
function valorInformado(cobro: CobroInformado): string {
  if (cobro.applies !== "NO_APLICA" && cobro.valueType === "SEGUN_LIQUIDACION") return "Según liquidación";
  return valorCobro({ ...cobro, vehicleClassCode: "", observation: null, isNotice: true });
}

function Cobro({ cobro }: { cobro: CobroInformado }) {
  const porConfirmar = cobro.applies === "POR_CONFIRMAR";
  const tieneValor = cobro.amountCop !== null || cobro.rate !== null || cobro.valueType === "SEGUN_LIQUIDACION";
  return (
    <li className="py-2">
      <ParValor nombre={cobro.concept}>
        {(tieneValor || !porConfirmar) && <span className="block">{valorInformado(cobro)}</span>}
        {porConfirmar && <span className="block font-normal">Por confirmar si aplica</span>}
      </ParValor>
      {cobro.proceduresText && <p className={`${SECUNDARIO_CLS} ${TEXTO_LARGO_CLS}`}>{cobro.proceduresText}</p>}
    </li>
  );
}

/** Cobros que el organismo informa aparte. Nunca suman en el total. */
export function CobrosInformados({ cobros, nivel, clave }: { cobros: CobroInformado[]; nivel: NivelTitulo; clave: string }) {
  if (cobros.length === 0) return null;
  return (
    <Bloque titulo="Otros cobros del organismo" nivel={nivel}>
      <p>Otros cobros informados por el organismo. No se suman al total.</p>
      <Desplegable clave={clave} ver={`Ver cobros (${cobros.length})`} ocultar="Ocultar cobros">
        <ul className="divide-y divide-[color:var(--di-divider)]">
          {cobros.map((cobro, i) => (
            <Cobro key={i} cobro={cobro} />
          ))}
        </ul>
      </Desplegable>
    </Bloque>
  );
}
