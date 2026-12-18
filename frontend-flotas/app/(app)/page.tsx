import { redirect } from "next/navigation";

/** / : la consola gerencial de Monitores es la pantalla de inicio del producto. */
export default function PaginaInicio() {
  redirect("/monitores");
}
