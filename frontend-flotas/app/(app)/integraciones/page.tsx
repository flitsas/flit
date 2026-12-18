import { redirect } from "next/navigation";

/** /integraciones : redirección compatible hacia Configuración -> Consultas externas. */
export default function PaginaIntegraciones() {
  redirect("/configuracion/consultas");
}
