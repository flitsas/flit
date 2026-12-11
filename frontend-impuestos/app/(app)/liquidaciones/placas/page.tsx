import { redirect } from "next/navigation";
import { destinoPlacasVieja } from "@/lib/flota/rutas";

/** D4: la vista paralela de placas se fusionó en Liquidaciones › TODAS y POR PLACA; la ruta vieja redirige. */
export default async function PaginaPlacasVieja({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const recibidos = await searchParams;
  const params = new URLSearchParams();
  for (const [k, v] of Object.entries(recibidos)) if (typeof v === "string") params.set(k, v);
  redirect(destinoPlacasVieja(params));
}
