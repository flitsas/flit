import { redirect } from "next/navigation";

/** `/inicio` es solo el destino del botón Inicio mientras se está en una página de Inicio: lleva al dashboard. */
export default function Page() {
  redirect("/");
}
