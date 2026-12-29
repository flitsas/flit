import { textoEnCartas } from "@/lib/reportes";

/** Debajo de los DP enviados: en cuántas cartas salieron. */
export function EnCartas({ enviados, cartas }: { enviados: number; cartas: number | null | undefined }) {
  const texto = textoEnCartas(enviados, cartas);
  return texto && <span className="block whitespace-nowrap text-xs text-[color:var(--di-text-secondary)]">{texto}</span>;
}
