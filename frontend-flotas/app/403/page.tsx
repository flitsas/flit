import { PaginaExcepcion } from "@flit/ui/PaginaExcepcion";
import { flotasConfig } from "@/lib/config.server";

// Acceso negado: llega aquí desde @flit/auth (el hub negó el login, ?code=). Está fuera del middleware, así que se
// muestra sin volver al login. «Ir a mis productos» vuelve al hub. Un código desconocido nunca se muestra: cae en el
// texto general.
const MESSAGES: Record<string, string> = {
  PRODUCTO_NO_HABILITADO: "Flotas no está activo para tu compañía.",
  PRODUCT_NOT_ENABLED: "Flotas no está activo para tu compañía.",
  PRODUCTO_SUSPENDIDO: "Flotas está suspendido para tu empresa. Pídele ayuda a tu administrador.",
  PRODUCT_ROLE_REQUIRED: "No tienes un rol en Flotas. Pídele acceso a tu administrador.",
  SIN_EMPRESA: "Tu usuario no tiene una compañía asociada.",
  SESSION_INVALID: "Tu cuenta cambió o fue suspendida. Vuelve a iniciar sesión.",
};

export default async function Forbidden({ searchParams }: { searchParams: Promise<{ code?: string }> }) {
  const { code } = await searchParams;
  const { hubUrl } = flotasConfig();
  const mensaje = code && Object.prototype.hasOwnProperty.call(MESSAGES, code) ? MESSAGES[code] : "No tienes permiso para abrir esta página.";
  return (
    <main className="flex min-h-full flex-col items-center justify-center">
      <PaginaExcepcion codigo={403} titulo="No tienes acceso" mensaje={mensaje} accion={{ etiqueta: "Ir a mis productos", href: `${hubUrl}/?inicio=1` }} />
    </main>
  );
}
