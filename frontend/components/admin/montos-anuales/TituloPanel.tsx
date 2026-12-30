import type { ReactNode, RefObject } from "react";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { FOCO_VISIBLE_CLS } from "./foco";

/** Título del panel con su ayuda. Recibe el foco cuando desaparece el control que lo tenía. */
export function TituloPanel({
  id,
  tituloRef,
  ayuda,
  children,
}: {
  id: string;
  tituloRef: RefObject<HTMLHeadingElement | null>;
  ayuda: string;
  children: ReactNode;
}) {
  return (
    <div>
      <h2
        id={id}
        ref={tituloRef}
        tabIndex={-1}
        className={`w-fit text-lg font-semibold text-[color:var(--di-heading)] ${FOCO_VISIBLE_CLS}`}
      >
        {children}
      </h2>
      <p className={HINT_CLS}>{ayuda}</p>
    </div>
  );
}
