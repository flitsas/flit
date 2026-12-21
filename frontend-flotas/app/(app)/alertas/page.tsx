import { redirect } from "next/navigation";

/** /alertas : redirección compatible hacia Configuración -> Alertas. */
export default function PaginaAlertas() {
  redirect("/configuracion/alertas");
}
