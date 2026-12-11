import { redirect } from "next/navigation";
import { destinoGerencialViejo } from "@/lib/flota/rutas";

/** D13: el módulo gerencial vive en Reportes › Gerencial; la ruta vieja redirige. */
export default async function PaginaGerencialVieja({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const recibidos = await searchParams;
  const params = new URLSearchParams();
  for (const [k, v] of Object.entries(recibidos)) if (typeof v === "string") params.set(k, v);
  redirect(destinoGerencialViejo(params));
}
