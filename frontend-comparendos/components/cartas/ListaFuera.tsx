import { agruparFuera, textoComparendos } from "@/lib/armarCarta";
import type { Fuera } from "@/lib/cartasDp";

/** Los comparendos que no entran a ninguna carta, agrupados por motivo. */
export function ListaFuera({ titulo, fuera }: { titulo: string; fuera: Fuera[] }) {
  if (fuera.length === 0) return null;
  return (
    <section aria-label={titulo} className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold">{titulo}</h3>
      <ul className="flex flex-col divide-y divide-border rounded-[9px] border border-border">
        {agruparFuera(fuera).map((g) => (
          <li key={g.motivo}>
            <details className="group px-3 py-2">
              <summary className="cursor-pointer text-sm">
                <span className="font-semibold">{textoComparendos(g.items.length)}:</span> {g.motivo}
              </summary>
              <ul className="mt-2 grid max-h-48 grid-cols-1 gap-x-6 gap-y-1 overflow-y-auto text-xs text-muted-foreground sm:grid-cols-2">
                {g.items.map((f) => (
                  <li key={f.comparendoId} className="break-all">
                    <span className="font-mono text-foreground">{f.numero}</span>
                    {f.placa && ` · ${f.placa}`}
                  </li>
                ))}
              </ul>
            </details>
          </li>
        ))}
      </ul>
    </section>
  );
}
