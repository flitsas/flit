import { Fragment } from "react";
import { formatearFechaHora } from "@/lib/formato";
import { TABLA, conEjemplos } from "@/lib/reportes/programacion";

/** «Así se verá»: el correo con valores de ejemplo, mientras se escribe. Solo texto, nunca HTML. */
export function ProgramarEnvioVistaPrevia({ consulta, asunto, cuerpo }: { consulta: string; asunto: string; cuerpo: string }) {
  const ejemplos = { consulta, fecha: formatearFechaHora(new Date().toISOString()).slice(0, 10), total: "[Total de filas]" };
  // Sin la variable de la tabla, el servidor la pone al final.
  const partes = (cuerpo.includes(TABLA) ? cuerpo : `${cuerpo}${cuerpo ? "\n\n" : ""}${TABLA}`).split(TABLA);

  return (
    <details open className="rounded-[9px] border border-[color:var(--di-border)] px-3.5 py-2">
      <summary className="min-h-9 cursor-pointer content-center text-sm font-semibold text-[color:var(--di-text-primary)]">Así se verá</summary>
      <div data-testid="vista-previa" className="flex flex-col gap-2 pb-2 text-sm text-[color:var(--di-text-secondary)] [overflow-wrap:anywhere]">
        <p className="font-semibold text-[color:var(--di-text-primary)]">Asunto: {conEjemplos(asunto, ejemplos) || "(sin asunto)"}</p>
        <div>
          {partes.map((parte, i) => (
            <Fragment key={i}>
              {i > 0 ? (
                <p className="my-1 rounded-[9px] border border-dashed border-[color:var(--di-border-control)] px-3 py-2 text-center">
                  [Tabla de resultados]
                </p>
              ) : null}
              <p className="whitespace-pre-wrap">{conEjemplos(parte, ejemplos)}</p>
            </Fragment>
          ))}
        </div>
      </div>
    </details>
  );
}
