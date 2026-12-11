import { createTRPCReact } from "@trpc/react-query";
import { httpLink } from "@trpc/client";
import type { inferRouterOutputs } from "@trpc/server";
import type { AppRouter } from "../../../server/routers";

export const trpc = createTRPCReact<AppRouter>();
/**
 * Empresa que una cuenta de la plataforma eligió ver; las cuentas de empresa siempre ven la suya. Cada pestaña guarda su
 * propia elección: cambiar de empresa en una no hace que las demás pidan datos de otra mientras su selector muestra la
 * anterior. Una pestaña nueva arranca con la última empresa elegida en cualquiera.
 */
export const empresaElegida = {
  get: (): string => {
    try {
      const propia = window.sessionStorage.getItem("empresa");
      if (propia !== null) return propia;
      const ultima = window.localStorage.getItem("empresa") ?? "";
      if (ultima) window.sessionStorage.setItem("empresa", ultima);
      return ultima;
    } catch { return ""; }
  },
  set: (id: number) => { try { window.sessionStorage.setItem("empresa", String(id)); window.localStorage.setItem("empresa", String(id)); } catch { /* sin almacenamiento, se usa la primera */ } },
  clear: () => { try { window.sessionStorage.removeItem("empresa"); window.localStorage.removeItem("empresa"); } catch { /* nada que borrar */ } },
};
export const trpcClient = trpc.createClient({
  links: [httpLink({ url: "/api/trpc", headers: () => { const id = empresaElegida.get(); return id ? { "x-empresa": id } : {}; } })],
});
/** Enlace de descarga que conserva la empresa elegida (las descargas no llevan cabeceras propias). */
export const descarga = (path: string) => { const id = empresaElegida.get(); return id ? `${path}?empresa=${encodeURIComponent(id)}` : path; };

const dateFormat = new Intl.DateTimeFormat("es-CO", { dateStyle: "medium", timeStyle: "short", timeZone: "America/Bogota" });
export const formatDate = (iso: string | null) => (iso ? dateFormat.format(new Date(iso)) : null);

const dayFormat = new Intl.DateTimeFormat("es-CO", { dateStyle: "medium", timeZone: "America/Bogota" });
export const formatDay = (iso: string | null) => (iso ? dayFormat.format(new Date(iso)) : null);
/** Fecha sin hora (AAAA-MM-DD) tal como está escrita, sin correrla de día por la zona horaria. */
export const formatPlainDay = (day: string | null) => (day ? dayFormat.format(new Date(`${day}T12:00:00-05:00`)) : null);
export const formatNumber = (value: number) => value.toLocaleString("es-CO");
/** El signo y la cifra van unidos por un espacio que no se parte: «$» nunca queda en un renglón y el valor en otro. */
const NB = "\u00a0";
export const formatMoney = (value: number | null) => (value === null ? null : `$${NB}${Math.round(value).toLocaleString("es-CO")}`);
/** Cifra de dinero abreviada para fichas: $ 1,2 M, $ 350 mil. */
export function formatMoneyShort(value: number): string {
  if (value >= 1_000_000_000) return `$${NB}${(value / 1_000_000_000).toLocaleString("es-CO", { maximumFractionDigits: 2 })}${NB}mil${NB}M`;
  if (value >= 1_000_000) return `$${NB}${(value / 1_000_000).toLocaleString("es-CO", { maximumFractionDigits: 1 })}${NB}M`;
  if (value >= 10_000) return `$${NB}${Math.round(value / 1000).toLocaleString("es-CO")}${NB}mil`;
  return `$${NB}${Math.round(value).toLocaleString("es-CO")}`;
}

export type Me = NonNullable<inferRouterOutputs<AppRouter>["auth"]["me"]>;

/** Si la cuenta puede hacer cambios (administra) o solo consulta. Mientras carga se asume que solo consulta. */
export function usePuedeGestionar(): boolean {
  const me = trpc.auth.me.useQuery(undefined, { staleTime: 60_000 });
  return me.data?.role === "admin" || me.data?.role === "superadmin";
}

/** «1 contrato», «3 contratos»: el número con la palabra en singular o plural. */
export const cuenta = (n: number, uno: string, varios: string) => `${formatNumber(n)} ${n === 1 ? uno : varios}`;
/** Cierra una frase con punto sin duplicarlo cuando ya termina en uno («S.A.», «a. m.»). */
export const conPunto = (texto: string) => (texto.trimEnd().endsWith(".") ? texto : `${texto}.`);
