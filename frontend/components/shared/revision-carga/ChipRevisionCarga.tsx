import type { ChipRevision } from '@/lib/tramites/carga-documentos/revision';

/** Chip de estado de un archivo: texto siempre visible y tono por tokens `--badge-*` (sin `role=status`: son cientos). */
export function ChipRevisionCarga({ chip }: { chip: ChipRevision }) {
  return (
    <span
      data-tone={chip.tone}
      className="inline-flex shrink-0 items-center rounded-full border px-2 py-0.5 text-xs font-semibold leading-tight"
      style={{
        background: `var(--badge-${chip.tone}-bg)`,
        color: `var(--badge-${chip.tone}-fg)`,
        borderColor: `var(--badge-${chip.tone}-border)`,
      }}
    >
      {chip.label}
    </span>
  );
}
