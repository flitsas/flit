'use client';

import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { FAMILIA_OPCIONES } from '@/lib/api/types/familia-labels';
import { PESTANAS_LISTA_CLS, pestanaClass } from '@flit/ui/Pestanas';

/**
 * Pestañas de familia (Todos / Matrículas / Traspaso / Otros trámites) con subrayado alineado al
 * borde inferior. Las comparten el listado del gestor y, desde la Epic #12686, la bandeja del OT.
 *
 * Van en tipo oración (modificador local `kit-pestanas--oracion`, en `app/globals.css`; el kit no
 * se toca). Con `totales` pintan junto a la etiqueta una píldora con el total de esa familia y lo
 * dicen en el nombre accesible («Matrículas, 702 trámites»); sin la prop quedan sin números.
 */
const TABS: { value: '' | ProcedureFamily; label: string }[] = [
  { value: '', label: 'Todos' },
  ...FAMILIA_OPCIONES,
];

/** Totales por pestaña: `total` es el de «Todos»; una familia sin clave queda sin píldora. */
export interface TotalesFamilia {
  total: number;
  porFamilia: Partial<Record<ProcedureFamily, number>>;
}

/** es-CO con punto de miles en TODAS las cifras (Intl no agrupa los de 4 cifras en `es`). */
export function formatearTotalFamilia(n: number): string {
  return String(Math.trunc(n)).replace(/\B(?=(\d{3})+(?!\d))/g, ".");
}

interface Props {
  /** Familia seleccionada; cadena vacía = todas. */
  value: '' | ProcedureFamily;
  onChange: (v: '' | ProcedureFamily) => void;
  /** HU #13665 — familias visibles (permiso Ver); sin la prop, todas. «Todos» se oculta si no hay ninguna. */
  familias?: readonly ProcedureFamily[];
  /** Totales por pestaña (opcional). Sin ellos, o con `null`, las pestañas se pintan sin números. */
  totales?: TotalesFamilia | null;
  /**
   * La lista dibuja la línea continua (#a9c9fc, 2 px) bajo toda su fila y la pestaña activa la cruza con
   * 3 px azul. Sin ella (bandeja del OT) la línea la pone el contenedor.
   */
  lineaContinua?: boolean;
}

function totalDe(t: "" | ProcedureFamily, totales?: TotalesFamilia | null): number | undefined {
  if (!totales) return undefined;
  const n = t === "" ? totales.total : totales.porFamilia[t];
  return typeof n === "number" && Number.isFinite(n) ? n : undefined;
}

export function FamiliaTabs({ value, onChange, familias, totales, lineaContinua = false }: Props) {
  const tabs = familias
    ? TABS.filter((t) => (t.value === '' ? familias.length > 0 : familias.includes(t.value)))
    : TABS;
  return (
    <div
      className={`${PESTANAS_LISTA_CLS} kit-pestanas--oracion ${
        lineaContinua ? 'kit-pestanas--linea w-full' : ''
      } max-sm:flex-wrap max-sm:gap-x-5 max-sm:overflow-visible max-sm:whitespace-normal`}
      role="tablist"
      aria-label="Tipo de trámite"
    >
      {tabs.map((t) => {
        const active = value === t.value;
        const n = totalDe(t.value, totales);
        return (
          <button
            key={t.value || 'todos'}
            type="button"
            role="tab"
            aria-selected={active}
            aria-label={
              n === undefined
                ? undefined
                : `${t.label}, ${formatearTotalFamilia(n)} ${n === 1 ? "trámite" : "trámites"}`
            }
            onClick={() => onChange(t.value)}
            // UI Kit 2026: pestaña del kit (subrayado y color por clase, también en modo oscuro).
            className={pestanaClass(active, "max-lg:min-h-11!")}
            data-testid={`familia-tab-${t.value || "todos"}`}
          >
            {t.label}
            {n === undefined ? null : (
              <span
                className={`kit-pestana__total ml-1.5 rounded-full border bg-[var(--di-surface-elevated)] px-2 text-xs font-semibold ${
                  active
                    ? "border-[color:var(--kit-azul-texto)] text-[color:var(--kit-azul-texto)]"
                    : "border-[color:var(--kit-linea)] text-[color:var(--kit-gris)]"
                }`}
                data-testid={`familia-tab-total-${t.value || "todos"}`}
              >
                {formatearTotalFamilia(n)}
              </span>
            )}
          </button>
        );
      })}
    </div>
  );
}
