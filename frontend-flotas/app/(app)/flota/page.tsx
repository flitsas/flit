import { redirect } from "next/navigation";

/** /flota : compatibilidad hacia la matriz Flota 360° dentro de la consola de Monitores. */
export default function PaginaFlota() {
  redirect("/monitores?vista=flota360");
}
