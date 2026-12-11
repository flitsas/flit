import type { ReactNode } from "react";
import type { HelpPaso, ManualCaptureClient } from "@/lib/captura-manual/types";
import { SolicitarAyuda } from "./SolicitarAyuda";

/**
 * Marco de la página pública: fondo de la suite (`--di-surface`, homologación HU #14511), tarjeta estrecha, cabecera
 * con el nombre del producto en negrita a la izquierda y el logo de FLIT a la derecha (sin la marca «Verify» de
 * Kyverum), y el enlace de ayuda al pie DENTRO de la tarjeta (Épica #14777).
 * Excepción documentada a la línea base FLIT: replica a Kyverum por decisión del PO (Épica #13202).
 */
export function CaptureCard({
  children,
  help,
  productName,
}: {
  productName?: string | null;
  children: ReactNode;
  /** Si viene, el pie de la tarjeta muestra «¿Problemas? Solicita ayuda». Los estados terminales llevan su propio enlace. */
  help?: { token: string; client: ManualCaptureClient; paso: HelpPaso | null };
}) {
  return (
    <main className="flex min-h-dvh justify-center bg-[color:var(--surface)] px-4 py-6">
      <div className="w-full max-w-[480px]">
        <div className="kyv-card p-4 sm:p-6">
          <header className="mb-4 flex items-center justify-between gap-3">
            <p data-testid="cabecera-producto" className="min-w-0 truncate text-base font-bold text-flit-primary">
              {productName?.trim() || ""}
            </p>
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img src="/assets/logo-flit-dark.svg" alt="FLIT" className="h-10 w-auto shrink-0 dark:hidden" />
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img src="/assets/logo-flit-white.svg" alt="FLIT" className="hidden h-10 w-auto shrink-0 dark:block" />
          </header>
          {children}
          {help ? (
            <footer className="mt-5 flex justify-center">
              <SolicitarAyuda token={help.token} client={help.client} paso={help.paso} />
            </footer>
          ) : null}
        </div>
      </div>
    </main>
  );
}
