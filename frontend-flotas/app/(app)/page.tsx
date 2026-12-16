import { redirect } from "next/navigation";

/** / : la flota es la pantalla de inicio del producto (por ahora su único módulo). */
export default function PaginaInicio() {
  redirect("/flota");
}
