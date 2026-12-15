"use client";

import { useState } from "react";
import { Modal } from "@/components/atom/Modal";
import { setChildCompaniesStatusBulk } from "@/lib/api/admin-companies";
import type { CompanyChildListItem, CompanyListItem } from "@/lib/api/types";

export interface BulkDeactivateChildrenDialogProps {
  headTenantId: string;
  selected: CompanyChildListItem[];
  /** true reactiva; false (por defecto) desactiva. */
  activar?: boolean;
  onClose: () => void;
  onConfirmed: (updated: CompanyListItem[]) => void;
}

/** HU #14954 — confirmación para desactivar varias compañías hijas a la vez. */
export function BulkDeactivateChildrenDialog({
  headTenantId,
  selected,
  activar = false,
  onClose,
  onConfirmed,
}: BulkDeactivateChildrenDialogProps) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const verbo = activar ? "Activar" : "Desactivar";
  const cuantas = selected.length === 1 ? "compañía hija" : "compañías hijas";

  async function confirm() {
    setError(null);
    setBusy(true);
    try {
      const updated = await setChildCompaniesStatusBulk(
        headTenantId,
        selected.map((c) => c.id),
        activar,
      );
      onConfirmed(updated);
    } catch {
      setError("No se pudo cambiar el estado del cliente.");
      setBusy(false);
    }
  }

  return (
    <Modal
      icono={activar ? "encendido" : "asistente-apagado"}
      open
      onClose={onClose}
      busy={busy}
      size="sm"
      zClassName="z-[90]"
      title={`¿${verbo} ${selected.length} ${cuantas}?`}
      titleClassName="text-lg font-semibold text-flit-primary"
    >
      <p className="mt-2 text-sm opacity-80">
        {activar
          ? "Volverán a operar. Sus usuarios, roles y configuración se conservan. Compañías elegidas:"
          : "Dejarán de operar hasta que las reactives. Sus usuarios no podrán iniciar sesión. Compañías elegidas:"}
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
          style={
            activar
              ? { background: "var(--gradient-action)" }
              : { background: "var(--destructive)", color: "var(--destructive-foreground)" }
          }
        >
          {busy ? "Procesando…" : verbo}
        </button>
      </div>
    </Modal>
  );
}
