import { Icono, type NombreIcono } from "@flit/ui/Icono";
import { STEPS, progressText, statusOf, type StepId, type StepsState } from "@/lib/captura-manual/steps";

/**
 * Barra de 5 pasos de la captura manual con el aspecto de Kyverum y la marca FLIT (Épica #14777): un ícono del set
 * FLIT por paso. Activo = ícono dentro de un anillo azul claro y etiqueta en negrita de marca; completado = insignia
 * circular azul con ✓ sobre el ícono; pendiente = ícono atenuado. El progreso se anuncia con aria-live y cada paso
 * trae su etiqueta para lector de pantalla: «Paso N de 5: …, completado / actual / pendiente».
 */
const ICONO_PASO: Record<StepId, NombreIcono> = {
  datos: "persona",
  rostro: "biometria",
  anverso: "credencial",
  reverso: "documento",
  firma: "firma",
};

const ESTADO = { done: "hecho", active: "actual", pending: "pendiente" } as const;
const ESTADO_TEXTO = { done: "completado", active: "actual", pending: "pendiente" } as const;

export function StepBar({ state }: { state: StepsState }) {
  return (
    <nav aria-label="Progreso de la verificación" className="w-full">
      <p className="sr-only" role="status" aria-live="polite">
        {progressText(state)}
      </p>
      <ol className="kyv-pasos">
        {STEPS.map((step, i) => {
          const status = statusOf(state, i);
          return (
            <li
              key={step.id}
              className="kyv-paso"
              data-estado={ESTADO[status]}
              aria-current={status === "active" ? "step" : undefined}
            >
              <span className="sr-only">{`Paso ${i + 1} de ${STEPS.length}: ${step.label}, ${ESTADO_TEXTO[status]}`}</span>
              <span className="kyv-paso__icono" aria-hidden="true">
                <Icono nombre={ICONO_PASO[step.id]} />
                {status === "done" ? (
                  <span className="kyv-paso__insignia" data-testid="insignia-completado">
                    <Icono nombre="check" />
                  </span>
                ) : null}
              </span>
              <span className="kyv-paso__etiqueta" aria-hidden="true">
                {step.label}
              </span>
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
