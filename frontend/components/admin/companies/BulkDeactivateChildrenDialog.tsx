"use client";

import { useState } from "react";
import { Modal } from "@/components/atom/Modal";
import { deactivateChildCompaniesBulk } from "@/lib/api/admin-companies";
import type { CompanyChildListItem, CompanyListItem } from "@/lib/api/types";

export interface BulkDeactivateChildrenDialogProps {
  headTenantId: string;
  selected: CompanyChildListItem[];
  onClose: () => void;
  onConfirmed: (updated: CompanyListItem[]) => void;
}

/** HU #14954 — confirmación para desactivar varias compañías hijas a la vez. */
export function BulkDeactivateChildrenDialog({
  headTenantId,
  selected,
  onClose,
  onConfirmed,
}: BulkDeactivateChildrenDialogProps) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function confirm() {
    setError(null);
    setBusy(true);
    try {
      const updated = await deactivateChildCompaniesBulk(
        headTenantId,
        selected.map((c) => c.id),
      );
      onConfirmed(updated);
    } catch {
      setError("No se pudo cambiar el estado del cliente.");
      setBusy(false);
    }
  }

  return (
    <Modal
      icono="asistente-apagado"
      open
      onClose={onClose}
      busy={busy}
      size="sm"
      zClassName="z-[90]"
      title={`¿Desactivar ${selected.length} compañías hijas?`}
      titleClassName="text-lg font-semibold text-flit-primary"
    >
      <p className="mt-2 text-sm opacity-80">
        Dejarán de operar hasta que las reactives. Compañías elegidas:
      </p>
      <ul className="mt-2 max-h-48 list-disc overflow-y-auto pl-5 text-sm">
        {selected.map((c) => (
          <li key={c.id}>
            <strong>{c.razonSocial}</strong>
          </li>
        ))}
      </ul>

      {error && (
        <p role="alert" className="mt-3 text-sm" style={{ color: "var(--destructive)" }}>
          {error}
        </p>
      )}

      <div className="mt-5 flex gap-3">
        <button type="button" onClick={onClose} disabled={busy} className="flex-1 rounded-xl border py-2.5 text-sm font-medium disabled:opacity-60">
          Cancelar
        </button>
        <button
          type="button"
          onClick={() => void confirm()}
          disabled={busy}
          className="flex-1 rounded-xl py-2.5 text-sm font-semibold text-white disabled:opacity-60"
          style={{ background: "var(--destructive)", color: "var(--destructive-foreground)" }}
        >
          {busy ? "Procesando…" : "Desactivar"}
        </button>
      </div>
    </Modal>
  );
}
