"use client";

import type { DrFlitHelpOptionId } from "./copy";
import { DrFlitHelpOptions } from "./DrFlitHelpOptions";
import { DrFlitSuggestions } from "./DrFlitSuggestions";
import type { DrFlitGestionCapability } from "./ports";

export function DrFlitSessionMenu({
  capabilities,
  normativa,
  hasManual = true,
  onSelectCapability,
  onSelectHelpOption,
  disabled,
}: {
  capabilities: readonly DrFlitGestionCapability[];
  normativa: { label: string; description: string } | null;
  hasManual?: boolean;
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
      <DrFlitHelpOptions normativa={normativa} hasManual={hasManual} onSelect={onSelectHelpOption} disabled={disabled} />
    </div>
  );
}
