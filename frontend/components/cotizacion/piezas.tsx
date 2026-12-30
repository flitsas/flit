import { useId, useState, type ReactNode, type Ref } from "react";
import { Button } from "@flit/ui/Button";

export type NivelTitulo = 3 | 4 | 5;

export const SECUNDARIO_CLS = "text-xs text-[color:var(--di-text-tertiary)]";
/** Textos libres del tarifario: en móvil parten en cualquier punto; en escritorio, solo si una palabra no cabe. */
export const TEXTO_LARGO_CLS = "max-lg:[overflow-wrap:anywhere] lg:[overflow-wrap:break-word]";

/** Bloque con título, que le da nombre a la región. */
export function Bloque({
  titulo,
  nivel,
  tituloRef,
  children,
}: {
  titulo: string;
  nivel: NivelTitulo;
  /** Con ella, el título puede recibir el foco. */
  tituloRef?: Ref<HTMLHeadingElement>;
  children: ReactNode;
}) {
  const id = useId();
  const Titulo = `h${nivel}` as const;
  return (
    <section
      aria-labelledby={id}
      className="flex min-w-0 flex-col gap-2 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 text-sm text-[color:var(--di-text-primary)]"
    >
      <Titulo
        id={id}
        ref={tituloRef}
        tabIndex={tituloRef ? -1 : undefined}
        className={`${nivel === 5 ? "text-sm" : "text-base"} font-semibold text-[color:var(--di-heading)] rounded-[4px] focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-[var(--di-action)] ${TEXTO_LARGO_CLS}`}
      >
        {titulo}
      </Titulo>
      {children}
    </section>
  );
}

/**
 * Botón que muestra y oculta su contenido; cerrado, el contenido no está en el DOM. `clave` identifica la cotización:
 * con otra, vuelve a estar cerrado.
 */
export function Desplegable({
  clave,
  ver,
  ocultar,
  children,
}: {
  clave: string;
  ver: string;
  ocultar: string;
  children: ReactNode;
}) {
  const id = useId();
  const [abiertoEn, setAbiertoEn] = useState<string | null>(null);
  const abierto = abiertoEn === clave;
  return (
    <div className="flex flex-col items-start gap-1">
      <Button
        variant="ghost"
        size="sm"
        className="-ml-3 max-lg:min-h-11"
        aria-expanded={abierto}
        aria-controls={abierto ? id : undefined}
        onClick={() => setAbiertoEn(abierto ? null : clave)}
      >
        {abierto ? ocultar : ver}
      </Button>
      {abierto && (
        <div id={id} className="w-full">
          {children}
        </div>
      )}
    </div>
  );
}

/** Nombre y valor en la misma línea; si no caben, el valor baja y queda a la derecha. */
export function ParValor({ nombre, children }: { nombre: ReactNode; children: ReactNode }) {
  return (
    <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
      <span className={`min-w-0 ${TEXTO_LARGO_CLS}`}>{nombre}</span>
      <span className="ml-auto text-right font-semibold tabular-nums">{children}</span>
    </div>
  );
}

/** Raya para la vista y texto para el lector de pantalla. */
export function SinValor({ texto }: { texto: string }) {
  return (
    <>
      <span aria-hidden="true">—</span>
      <span className="sr-only">{texto}</span>
    </>
  );
}
