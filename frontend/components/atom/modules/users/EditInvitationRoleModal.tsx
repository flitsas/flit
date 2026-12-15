"use client";

import { useMemo, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { buttonClass } from "@flit/ui/Button";
import { Modal } from "@/components/atom/Modal";
import { ApiError } from "@/lib/api/types";
import type { TenantRole } from "@/lib/api/security";

// HU #14956 (Feature #14944) — «Corregir rol» de una invitación pendiente. Modal normal (patrón de
// CancelInvitationDialog) con el mismo selector de rol que InviteUserModal (selección única) y la
// misma regla de roles asignables, que decide el padre y entrega en `roles`. El correo ya enviado
// sigue sirviendo: la invitación continúa Pendiente y el token no cambia.
export interface EditInvitationRoleTarget {
  /** El `id` de la fila "pending" — ya es el invitationId. */
  id: string;
  fullName: string;
  email: string;
  /** Rol actual de la fila (preseleccionado). */
  roleId: string | null;
}

export interface EditInvitationRoleModalProps {
  invitation: EditInvitationRoleTarget;
  /** Roles asignables (la misma regla que al invitar). */
  roles: TenantRole[];
  rolesLoading: boolean;
  /** Persiste el reemplazo completo de roles. */
  onSave: (invitationId: string, roleIds: string[]) => Promise<unknown>;
  onClose: () => void;
  /** Guardado correcto: el padre refresca el listado para que la fila muestre el nuevo rol. */
  onSaved: () => void;
  /** 404/409: la invitación ya no se puede corregir; el padre refresca el listado. */
  onStale: () => void;
}

export const NOT_PENDING_MESSAGE = "La invitación ya no está pendiente.";

const GENERIC_ERROR = "No se pudo actualizar el rol. El rol anterior se conserva.";

/** Traduce los códigos de error del backend (HU #14955) a un mensaje claro. */
export function roleCorrectionErrorMessage(err: unknown): string {
  if (!(err instanceof ApiError)) return GENERIC_ERROR;
  const body = err.body as { code?: string; error?: string } | undefined;
  const code = body?.code ?? (typeof body?.error === "string" ? body.error : undefined);
  if (err.status === 409 || code === "INVITATION_NOT_PENDING") return NOT_PENDING_MESSAGE;
  if (err.status === 404 || code === "INVITATION_NOT_FOUND") {
    return "Esta invitación ya no existe: alguien más la aceptó o canceló.";
  }
  switch (code) {
    case "NO_ROLES_SELECTED":
      return "Selecciona un rol.";
    case "SUPERADMIN_ROLE_NOT_ASSIGNABLE":
      return "El rol de Super Administrador no se puede asignar a una invitación.";
    case "ADMIN_ROLE_NOT_ASSIGNABLE":
      return "No tienes permiso para asignar un rol de administrador.";
    case "ROLE_TARGET_ENTITY_TYPE_MISMATCH":
    case "TARGET_NOT_TRANSIT_OFFICE":
      return "El rol elegido no aplica al destino de la invitación.";
    case "ROLE_NOT_FOUND":
      return "El rol elegido ya no existe. Elige otro.";
    case "ROLE_NOT_ALLOWED":
      return "No puedes asignar ese rol a esta invitación.";
    default:
      break;
  }
  if (err.status === 400) return "Revisa el rol seleccionado. El rol anterior se conserva.";
  if (err.status === 422) return "No puedes asignar ese rol. El rol anterior se conserva.";
  return GENERIC_ERROR;
}

export function EditInvitationRoleModal({
  invitation,
  roles,
  rolesLoading,
  onSave,
  onClose,
  onSaved,
  onStale,
}: EditInvitationRoleModalProps) {
  const [selectedRoleId, setSelectedRoleId] = useState<string | null>(invitation.roleId);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);

  const unchanged = useMemo(
    () => selectedRoleId === invitation.roleId,
    [selectedRoleId, invitation.roleId],
  );

  function handleClose() {
    if (busy) return;
    onClose();
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!selectedRoleId) {
      setError("Selecciona un rol.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await onSave(invitation.id, [selectedRoleId]);
      setDone(true);
      onSaved();
    } catch (err) {
      setError(roleCorrectionErrorMessage(err));
      if (err instanceof ApiError && (err.status === 404 || err.status === 409)) onStale();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open
      onClose={handleClose}
      busy={busy}
      icono="escudo"
      title="Corregir rol de la invitación"
      description={invitation.email}
    >
      {done ? (
        <div className="space-y-3.5">
          <p
            role="status"
            aria-live="polite"
            className="rounded-lg px-3 py-2 text-xs font-medium"
            style={{
              background: "color-mix(in srgb, var(--color-flit-tech) 8%, transparent)",
              color: "var(--color-flit-tech)",
            }}
          >
            Rol actualizado. {invitation.fullName} sigue pendiente.
          </p>
          <div className="flex justify-end pt-1">
            <button type="button" onClick={onClose} className={buttonClass({})}>
              Cerrar
            </button>
          </div>
        </div>
      ) : (
        <form onSubmit={handleSubmit} className="space-y-3.5">
          <div className="rounded-xl border px-3 py-2.5 text-xs" style={{ borderColor: "var(--border)" }}>
            <p className="text-[10px] font-semibold uppercase opacity-60">Persona invitada</p>
            <p className="mt-0.5 font-semibold">{invitation.fullName}</p>
            <p className="opacity-70">{invitation.email}</p>
          </div>

          {rolesLoading ? (
            <p className="text-xs opacity-60">Cargando roles…</p>
          ) : roles.length > 0 ? (
            <fieldset>
              <legend className="mb-1 block text-xs font-semibold">Rol *</legend>
              {/* Selección ÚNICA, igual que al invitar. */}
              <div className="grid grid-cols-1 gap-x-4 gap-y-1.5 rounded-xl border px-3 py-2.5 sm:grid-cols-2">
                {roles.map((r) => (
                  <label key={r.id} className="flex cursor-pointer items-center gap-2 text-xs">
                    <input
                      type="radio"
                      name="edit-invitation-role"
                      checked={selectedRoleId === r.id}
                      onChange={() => {
                        setSelectedRoleId(r.id);
                        setError(null);
                      }}
                      className="h-3.5 w-3.5 accent-flit-brand"
                    />
                    <span>{r.name}</span>
                  </label>
                ))}
              </div>
            </fieldset>
          ) : (
            <p
              role="alert"
              className="rounded-xl px-3 py-2 text-xs font-medium"
              style={{ background: "var(--badge-danger-bg)", color: "var(--destructive)" }}
            >
              No hay roles disponibles para esta invitación.
            </p>
          )}

          <p className="text-[11px] opacity-70">
            El rol que elijas define los permisos con los que entrará. El correo ya enviado sigue sirviendo.
          </p>

          {error && (
            <p
              role="alert"
              aria-live="assertive"
              className="rounded-lg px-3 py-2 text-[11px] font-medium"
              style={{ background: "var(--badge-danger-bg)", color: "var(--destructive)" }}
            >
              {error}
            </p>
          )}

          <div className="flex justify-end gap-2 pt-1">
            <button
              type="button"
              onClick={handleClose}
              disabled={busy}
              className="rounded-xl border px-4 py-2 text-xs font-semibold disabled:opacity-50"
            >
              {error ? "Cerrar" : "Volver"}
            </button>
            <button
              type="submit"
              disabled={busy || rolesLoading || !selectedRoleId || unchanged}
              className={buttonClass({})}
            >
              {busy && <Icono nombre="girador" className="mr-1.5 h-3.5 w-3.5 animate-spin" />}
              {busy ? "Guardando…" : "Guardar rol"}
            </button>
          </div>
        </form>
      )}
    </Modal>
  );
}
