"use client";

import type { DrFlitHelpOptionId } from "./copy";
import { DrFlitHelpOptions } from "./DrFlitHelpOptions";
import { DrFlitSuggestions } from "./DrFlitSuggestions";
import type { DrFlitGestionCapability, DrFlitManualRuntime } from "./ports";

export function DrFlitSessionMenu({
  capabilities,
  normativa,
  onSelectCapability,
  onSelectHelpOption,
  disabled,
}: {
  capabilities: readonly DrFlitGestionCapability[];
  normativa: DrFlitManualRuntime["normativa"] | null;
  onSelectCapability: (id: string) => void;
  onSelectHelpOption: (id: DrFlitHelpOptionId) => void;
  disabled?: boolean;
}) {
  return (
    <div className="flex flex-col gap-5 pt-1" aria-label="Sesiones del chat">
      {/* Épica #14791 — Gestión son las capacidades del producto: sin ninguna, no se ofrece. */}
      {capabilities.length > 0 && (
        <DrFlitSuggestions capabilities={capabilities} onSelect={onSelectCapability} disabled={disabled} />
      )}
      <DrFlitHelpOptions normativa={normativa} onSelect={onSelectHelpOption} disabled={disabled} />
    </div>
  );
}
