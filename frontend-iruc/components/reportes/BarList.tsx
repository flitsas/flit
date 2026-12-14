"use client";

// Lista de barras horizontales: copia de `frontend/components/atom/modules/_reportes/BarList.tsx` (Trámites), sin el
// drill-down (`onSelect`), que IRUC no usa. Mismas clases y tokens; solo cambia el formateador de números.
import { formatearNumero } from "@/lib/formato";

export interface BarListItem {
  key: string;
  label: string;
  /** Valor que dimensiona la barra. */
  value: number;
  /** Texto del valor a la derecha (por defecto el número formateado). */
  valueLabel?: string;
  /** Nota secundaria bajo la etiqueta. */
  hint?: string;
}

export interface BarListProps {
  items: BarListItem[];
  color?: string;
  /** Máximo de la escala; por defecto el mayor valor de la lista. */
  max?: number;
  emptyMessage?: string;
  testId?: string;
}

export function BarList({ items, color = "var(--color-flit-brand)", max, emptyMessage, testId }: BarListProps) {
  if (items.length === 0) {
    return (
      <p className="text-xs opacity-60 py-2" data-testid={testId ? `${testId}-empty` : undefined}>
        {emptyMessage ?? "Sin datos en el periodo."}
      </p>
    );
  }
  const scale = Math.max(max ?? 0, ...items.map((i) => i.value), 1);

  return (
    <ul className="flex flex-col gap-3" data-testid={testId}>
      {items.map((item) => {
        // El mínimo del 2 % mantiene visible un valor pequeño pero real; el cero no lleva barra.
        const width = item.value > 0 ? `${Math.max(2, Math.round((item.value / scale) * 100))}%` : "0%";
        return (
          <li key={item.key}>
            <div className="px-1 py-0.5">
              <div className="flex items-center justify-between gap-3 text-sm">
                <span className="truncate font-medium text-[color:var(--di-text-primary)]">{item.label}</span>
                <span className="font-bold shrink-0 text-[color:var(--di-text-primary)]">{item.valueLabel ?? formatearNumero(item.value)}</span>
              </div>
              <div className="h-3 rounded-full bg-[color:var(--di-surface-sunken)] overflow-hidden mt-1">
                <div className="h-full rounded-full" style={{ width, background: color }} />
              </div>
              {item.hint && <p className="text-xs text-[color:var(--di-text-secondary)] mt-1">{item.hint}</p>}
            </div>
          </li>
        );
      })}
    </ul>
  );
}
