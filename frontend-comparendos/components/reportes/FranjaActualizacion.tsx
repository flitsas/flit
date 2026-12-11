import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { textoActualizacion } from "@/lib/reportes";

/**
 * Epic #14971: «Actualizado a las 9:42 a. m.», la misma franja en el Inicio y en Reportes. Sale de la última consulta
 * exitosa a las fuentes de la empresa; si tiene más de 7 días se pinta como aviso. Sin dato no se muestra nada.
 */
export function FranjaActualizacion({ datosAl, extra }: { datosAl: string | null | undefined; extra?: string | null }) {
  const t = textoActualizacion(datosAl);
  if (!t) return null;
  return (
    <p className="m-0 flex flex-wrap items-center gap-x-3 gap-y-1 text-[0.8125rem] text-[color:var(--di-text-tertiary)]" data-testid="franja-actualizacion">
      <span {...etiquetaKit(t.viejo ? "warning" : "success")}>
        <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
        {t.texto}
      </span>
      {t.nota && <span>{t.nota}</span>}
      {extra && <span>{extra}</span>}
    </p>
  );
}
