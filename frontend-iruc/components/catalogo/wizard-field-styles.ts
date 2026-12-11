/**
 * Copia EXACTA de `WIZARD_INPUT` y `WIZARD_LABEL` de frontend/components/operacion/wizard-field-styles.ts (Trámites).
 * frontend-iruc no puede importar de `frontend/` (es otra app, fuera del workspace de paquetes), así que se copian
 * SOLO esas dos constantes con la misma definición. Si cambian allá, cambian aquí.
 */
export const WIZARD_INPUT =
  'min-h-11 w-full rounded-[9px] border border-[color:var(--di-border-control)] bg-[var(--di-surface-elevated)] px-3.5 py-2.5 text-base ' +
  'text-[color:var(--di-text-primary)] placeholder:text-[color:var(--kit-gris)] outline-none transition ' +
  'focus:border-[color:var(--di-action)] focus:shadow-[var(--kit-sombra)] ' +
  'aria-[invalid=true]:border-flit-alert ' +
  'disabled:cursor-not-allowed disabled:opacity-60';

export const WIZARD_LABEL = 'block text-[0.8125rem] font-semibold text-[color:var(--di-text-primary)]';
