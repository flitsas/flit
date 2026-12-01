import type { ReactNode } from "react";
import type { HelpPaso, ManualCaptureClient } from "@/lib/captura-manual/types";
import { SolicitarAyuda } from "./SolicitarAyuda";

/**
 * Marco de la página pública: fondo de la suite (`--di-surface`, homologación HU #14511), tarjeta estrecha, cabecera
 * solo el logo de FLIT (sin texto) a la izquierda, y pie de ayuda.
 * Excepción documentada a la línea base FLIT: replica a Kyverum por decisión del PO (Épica #13202).
 */
export function CaptureCard({
  children,
  help,
}: {
  productName?: string | null;
  children: ReactNode;
  /** Si viene, el pie muestra «Solicitar ayuda» (siempre visible). Los estados terminales llevan su propio botón. */
  help?: { token: string; client: ManualCaptureClient; paso: HelpPaso | null };
}) {
  return (
    <main className="flex min-h-dvh justify-center bg-[color:var(--surface)] px-4 py-6">
      <div className="w-full max-w-[480px]">
        <div className="kyv-card p-4 sm:p-6">
          <header className="mb-4 flex items-center">
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img src="/assets/logo-flit-dark.svg" alt="FLIT" className="h-10 w-auto dark:hidden" />
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img src="/assets/logo-flit-white.svg" alt="FLIT" className="hidden h-10 w-auto dark:block" />
          </header>
          {children}
        </div>
        {help ? (
          <div className="mt-4 flex justify-center">
            <SolicitarAyuda token={help.token} client={help.client} paso={help.paso} />
          </div>
        ) : null}
      </div>
    </main>
  );
}
