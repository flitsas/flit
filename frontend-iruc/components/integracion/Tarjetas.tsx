import type { ReactNode } from "react";

/** Paso numerado dentro de una tarjeta: la guía de integración (Épica #14780). */
export function TarjetaPaso({ n, titulo, className = "", children }: { n: number; titulo: string; className?: string; children: ReactNode }) {
  return (
    <div className={`flex min-w-0 flex-col gap-3 rounded-[12px] border border-[color:var(--di-border)] bg-[color:var(--di-surface-elevated)] p-4 ${className}`}>
      <div className="flex items-center gap-2">
        <span aria-hidden="true" className="flex h-6 w-6 items-center justify-center rounded-full bg-[color:var(--di-action)] text-xs font-semibold text-white">
          {n}
        </span>
        <h4 className="font-semibold text-[color:var(--di-text-primary)]">{titulo}</h4>
      </div>
      {children}
    </div>
  );
}

/** Bloque de código o JSON de la guía. `ajustar`: el texto se acomoda al ancho (sin scroll horizontal), para tarjetas angostas. */
export function Codigo({ children, ajustar = false }: { children: ReactNode; ajustar?: boolean }) {
  const ajuste = ajustar ? "whitespace-pre-wrap break-words" : "overflow-x-auto whitespace-pre";
  return (
    <pre className={`${ajuste} rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] p-3 font-mono text-xs leading-relaxed text-[color:var(--di-text-primary)]`}>
      {children}
    </pre>
  );
}
