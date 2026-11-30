import { StatusBadge, type StatusBadgeTone } from "@/components/atom/StatusBadge";

/** Tono del chip según el estado legal / de la fuente; lo que no se reconoce queda neutro. */
export function tonoDeEstado(estado: string): StatusBadgeTone {
  const e = estado
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .toLowerCase();
  if (/(pagad|cancelad|paz y salvo|exonerad|anulad|revocad)/.test(e)) return "success";
  if (/(coactiv|embargo|mandamiento)/.test(e)) return "danger";
  if (/(en firme|firme|mora|vencid|sancion)/.test(e)) return "danger";
  if (/(prescrit|caduc)/.test(e)) return "neutral";
  if (/(pendiente|por pagar|abierto|notificad|impugn|audiencia|acuerdo)/.test(e)) return "warning";
  return "neutral";
}

/** Estado como chip de color; una línea, texto completo en `title`. */
export function EstadoChip({ estado }: { estado: string | null | undefined }) {
  if (!estado || !estado.trim()) return <>—</>;
  return (
    <span className="inline-flex max-w-[12rem] overflow-hidden rounded-full align-middle">
      <StatusBadge label={<span className="truncate">{estado}</span>} ariaLabel={`Estado: ${estado}`} title={estado} tone={tonoDeEstado(estado)} />
    </span>
  );
}
