"use client";

import type { RefObject } from "react";
import { DR_FLIT_ASSETS } from "./dr-flit-assets";

export function DrFlitFab({
  open,
  onClick,
  onIntent,
  buttonRef,
  controlsId,
}: {
  open: boolean;
  onClick: () => void;
  /** Intención de abrir (puntero encima, foco o toque): precarga el panel. */
  onIntent?: () => void;
  buttonRef: RefObject<HTMLButtonElement | null>;
  controlsId: string;
}) {
  return (
    <button
      ref={buttonRef}
      type="button"
      onClick={onClick}
      onPointerEnter={onIntent}
      onPointerDown={onIntent}
      onFocus={onIntent}
      aria-label={open ? "Cerrar DR. FLIT" : "Abrir DR. FLIT"}
      aria-expanded={open}
      aria-controls={controlsId}
      className={[
        "dr-flit fixed z-[45] h-16 w-16 overflow-visible rounded-full bg-transparent p-0",
        "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--dr-flit-focus)] focus-visible:ring-offset-2",
        // Siempre sobre el dock y el pie de la suite: `--suite-pie-alto` lo escribe el Shell cuando hay pie (vale 0 sin
        // él). Con `lg:bottom-6`/`xl:bottom-6` el botón pisaba el dock y el pie de Trámites (medido por S3, 70 casos).
        "bottom-[calc(6rem+env(safe-area-inset-bottom)+var(--suite-pie-alto,0px))] right-4 lg:right-6",
      ].join(" ")}
      style={{
        boxShadow: "var(--dr-flit-shadow-fab)",
        fontFamily: "var(--dr-flit-font)",
      }}
    >
      <span
        className="absolute -top-0.5 -right-0.5 z-10 h-3 w-3 rounded-full ring-2 ring-card"
        style={{ background: "var(--dr-flit-accent)" }}
        aria-hidden="true"
      />
      <span className="block h-full w-full overflow-hidden rounded-full bg-transparent">
        {/* eslint-disable-next-line @next/next/no-img-element */}
        <img
          src={DR_FLIT_ASSETS.fab}
          alt=""
          aria-hidden="true"
          width={64}
          height={64}
          decoding="async"
          className="h-full w-full object-contain"
          draggable={false}
        />
      </span>
    </button>
  );
}
