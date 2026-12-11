"use client";

import { buttonClass } from "@flit/ui/Button";
import { DIALOGO_PANEL_CLS, DIALOGO_TITULO_CLS, DIALOGO_VELO_CLS, FranjaDialogo } from "@/components/admin/dialogo-propio";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import {
  fetchOtUsers,
  inviteOtUser,
  suspendOtUser,
  unsuspendOtUser,
  updateOtUser,
  deleteOtUser,
  resendOtInvitation,
  cancelOtInvitation,
  reactivateOtInvitation,
  updateOtInvitationRoles,
  type OtClientScopeInput,
  type OtUserItem,
} from "@/lib/api/admin-ot-security";
import {
  CLIENT_SCOPE_DEFAULT,
  ClientScopeFields,
  OtEditUserModal,
  clientScopeErrorMessage,
  CLIENT_SCOPE_SAVED_MESSAGE,
  clientScopeLabel,
  isClientScopeValid,
  toClientScopeInput,
  type ClientScopeValue,
} from "./OtClientScope";
// HU #10624 — restaurar (POST /api/v1/superadmin/users/{userId}/restore) es un endpoint
// genérico SOLO SuperAdmin, sin scope OT: se reutiliza el mismo cliente que Usuarios.tsx.
import { restoreUser } from "@/lib/api/security";
import { ApiError } from "@/lib/api/types";
import {
  EMAIL_ALREADY_ASSOCIATED_MESSAGE,
  emailConflictErrorCode,
  isEmailConflictCode,
  normalizeEmail,
} from "@/lib/users/emailConflict";
import { usePermissions } from "@/hooks/usePermissions";
import { createOtBulkInvitationsClient } from "@/lib/api/bulk-invitations-client";
import { BulkInviteModal } from "@/components/atom/modules/users/BulkInviteModal";
import { DeleteUserDialog } from "@/components/atom/modules/users/DeleteUserDialog";
import { RestoreUserDialog } from "@/components/atom/modules/users/RestoreUserDialog";
import { ResendInvitationButton } from "@/components/atom/modules/users/ResendInvitationButton";
import { ReactivateInvitationButton } from "@/components/atom/modules/users/ReactivateInvitationButton";
import { CancelInvitationDialog } from "@/components/atom/modules/users/CancelInvitationDialog";
import { EditInvitationRoleModal } from "@/components/atom/modules/users/EditInvitationRoleModal";
import { UsersTable, toUserRow } from "@/components/atom/modules/users/UsersTable";
import { isInvitationRow } from "@/lib/users/invitationRow";
import { UserAuditHistoryDrawer } from "@/components/atom/modules/users/UserAuditHistoryDrawer";
import { UserPermissionsModal } from "@/components/atom/modules/users/UserPermissionsModal";
import { PermissionAuditView } from "@/components/shared/permissions/PermissionAuditView";
import { SectionTabs } from "@/components/atom/SectionTabs";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { RowActions, type RowAction } from "@/components/atom/RowActions";
import { assignRole, getRoles, type TenantRole } from "@/lib/api/security";
import { isAdministratorRoleCode, isOtModuleCode } from "@/lib/permissions/modulePermissions";
import { superadminClient } from "@/lib/api/superadmin-client";
import { isSuperAdminRole } from "@/lib/users/profiles";
import { formatOtDate } from "./ot-utils";
import {
  SuspendOrDeactivateModal,
  type SuspendMode,
} from "@/components/atom/modules/users/SuspendOrDeactivateModal";

const ICONO_CANDADO_ABIERTO = iconoComo("candado-abierto");

export interface OtUsersSectionProps {
  transitOfficeId: string;
}

/**
 * Pestaña "Usuarios" del hub OT. Self-service: listar, invitar eligiendo rol del catálogo
 * TRANSIT_OFFICE, editar (incluido el rol) y suspender/reactivar. Usa la misma UsersTable que
 * el módulo Usuarios y la ficha de compañía, para que las tres pantallas se vean y se
 * comporten igual; el listado de eliminados conserva su propia tabla y UiStateBoundary.
 */
export function OtUsersSection({ transitOfficeId }: OtUsersSectionProps) {
  const { show } = useToast();
  const { isSuperAdmin, isOtAdmin, userId: currentUserId } = usePermissions();
  // HU #13655/#13658: el Admin OT configura los permisos de los usuarios de su organismo (modo `admin`: tope y
  // ámbito de su sesión) y consulta su auditoría. El Super Admin lo hace desde el Panel SA.
  const canConfigurePermissions = isOtAdmin && !isSuperAdmin;
  // HU #13655: un Gestor OT con Usuarios delegado lista, invita y edita a otros usuarios no administradores; cambiar
  // roles, invitar o editar administradores sigue siendo del Admin OT y del Super Admin.
  const isUserAdmin = isOtAdmin || isSuperAdmin;
  const [status, setStatus] = useState<UiStatus>("loading");
  const [users, setUsers] = useState<OtUserItem[]>([]);
  const [inviteOpen, setInviteOpen] = useState(false);
  // HU #14428 (Feature #14420) — invitación masiva por Excel con el destino fijo en este organismo.
  const [bulkOpen, setBulkOpen] = useState(false);
  const bulkClient = useMemo(() => createOtBulkInvitationsClient({ transitOfficeId }), [transitOfficeId]);
  const [suspendTarget, setSuspendTarget] = useState<{ user: OtUserItem; mode: SuspendMode } | null>(null);
  const [editTarget, setEditTarget] = useState<OtUserItem | null>(null);
  const editDataChanged = useRef(false);
  const [deleteTarget, setDeleteTarget] = useState<OtUserItem | null>(null);
  // HU #10623 (AC3/AC4): "Ver eliminados" es exclusivo de SuperAdmin — este hub no tiene tabs
  // (a diferencia de Usuarios.tsx), así que se ofrece como toggle en el header.
  const [showDeleted, setShowDeleted] = useState(false);
  // HU #10624 (AC3) — listado real de eliminados del tenant OT resuelto.
  const [deletedStatus, setDeletedStatus] = useState<UiStatus>("loading");
  const [deletedUsers, setDeletedUsers] = useState<OtUserItem[]>([]);
  const [restoreTarget, setRestoreTarget] = useState<OtUserItem | null>(null);
  // HU #10628 — objetivo del diálogo de confirmación "Cancelar invitación" (filas "Pendiente").
  const [cancelTarget, setCancelTarget] = useState<OtUserItem | null>(null);
  // HU #14956 — objetivo del modal «Corregir rol» (filas "Pendiente").
  const [roleFixTarget, setRoleFixTarget] = useState<OtUserItem | null>(null);
  const [auditTarget, setAuditTarget] = useState<OtUserItem | null>(null);
  const [permissionsTarget, setPermissionsTarget] = useState<OtUserItem | null>(null);
  // HU #13655: sub-pestañas «Usuarios | Auditoría de permisos» (mismo componente que Mandatos), solo para el Admin OT.
  const [subTab, setSubTab] = useState<"usuarios" | "auditoria">("usuarios");
  const showingUsers = !canConfigurePermissions || subTab === "usuarios";
  // Roles asignables al editar: catálogo TRANSIT_OFFICE (SuperAdmin) o los del propio tenant.
  const [editRoles, setEditRoles] = useState<TenantRole[]>([]);
  const [editRolesLoading, setEditRolesLoading] = useState(false);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const result = await fetchOtUsers({ transitOfficeId }, signal);
        if (signal?.aborted) {
          return;
        }
        setUsers(result.data);
        setStatus(result.data.length === 0 ? "empty" : "ready");
      } catch {
        if (!signal?.aborted) {
          setStatus("error");
        }
      }
    },
    [transitOfficeId],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial con AbortController
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  // HU #10624 (AC3) — GET /api/v1/admin/ot/users?onlyDeleted=true, EXCLUSIVO de SuperAdmin.
  const loadDeleted = useCallback(
    async (signal?: AbortSignal) => {
      setDeletedStatus("loading");
      try {
        const result = await fetchOtUsers({ transitOfficeId }, signal, true);
        if (signal?.aborted) {
          return;
        }
        setDeletedUsers(result.data);
        setDeletedStatus(result.data.length === 0 ? "empty" : "ready");
      } catch {
        if (!signal?.aborted) {
          setDeletedStatus("error");
        }
      }
    },
    [transitOfficeId],
  );

  useEffect(() => {
    if (!showDeleted || !isSuperAdmin) return;
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga al activar el toggle
    void loadDeleted(controller.signal);
    return () => controller.abort();
  }, [showDeleted, isSuperAdmin, loadDeleted]);

  useEffect(() => {
    // HU #14956: el modal «Corregir rol» (invitación pendiente) reutiliza el mismo catálogo de roles.
    const rolesTarget = roleFixTarget ?? editTarget;
    if (!rolesTarget || (rolesTarget === editTarget && isInvitationRow(rolesTarget))) {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setEditRoles([]);
      return;
    }
    let cancelled = false;
    setEditRolesLoading(true);
    const load = isSuperAdmin
      ? superadminClient.listRoles("TRANSIT_OFFICE").then((list) =>
          list
            .filter((r) => r.isActive && !(roleFixTarget && isSuperAdminRole(r.code)))
            .map((r) => ({
              id: r.id,
              code: r.code,
              name: r.name,
              description: r.description,
              isSystem: r.isSystem,
              permissionCount: r.permissionCount,
              createdAt: r.createdAt,
              productCode: r.productCode,
            })),
        )
      : getRoles();

    void load
      .then((list) => {
        // Misma regla que al invitar: quien no administra no ofrece roles de administrador.
        const assignable = roleFixTarget && !isUserAdmin ? list.filter((r) => !isAdministratorRoleCode(r.code)) : list;
        if (!cancelled) setEditRoles(assignable);
      })
      .catch(() => {
        if (!cancelled) setEditRoles([]);
      })
      .finally(() => {
        if (!cancelled) setEditRolesLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [editTarget, roleFixTarget, isSuperAdmin, isUserAdmin]);

  // Acciones de la fila como datos: UsersTable las muestra en un solo botón «Acciones» con menú
  // (RowActionsMenu), con las destructivas al final.
  function actionsForUser(userId: string): RowAction[] {
    const u = users.find((x) => x.id === userId);
    if (!u) return [];

    const actions: RowAction[] = [];

    if (!isInvitationRow(u) && isSuperAdmin) {
      actions.push({
        icon: iconoComo("reloj"),
        label: `Ver historial de ${u.fullName}`,
        tone: "primary",
        onClick: () => setAuditTarget(u),
      });
    }

    // HU #13655: permisos individuales por módulo del Admin OT. Las invitaciones pendientes la abren para ver el
    // aviso deshabilitado; las canceladas no tienen cuenta ni invitación vigente.
    if (canConfigurePermissions && u.status !== "cancelled") {
      actions.push({
        icon: iconoComo("escudo"),
        label: `Permisos por módulo de ${u.fullName}`,
        tone: "primary",
        onClick: () => setPermissionsTarget(u),
      });
    }

    // AC4 (HU #10622): sin "Editar" para pendientes ni canceladas (HU #11552 / ADR-0048) — no
    // hay cuenta real que editar. HU #13655: quien no es administrador no edita a un administrador.
    if (!isInvitationRow(u) && (isUserAdmin || !isAdministratorRoleCode(u.roleCode))) {
      actions.push({
        icon: iconoComo("lapiz"),
        label: `Editar usuario ${u.fullName}`,
        tone: "primary",
        onClick: () => setEditTarget(u),
      });
    }

    // Bloquear/desactivar/reactivar es EXCLUSIVO de SuperAdmin.
    if (!isInvitationRow(u) && isSuperAdmin) {
      if (u.isSuspended) {
        actions.push({
          icon: ICONO_CANDADO_ABIERTO,
          label: `Reactivar usuario ${u.fullName}`,
          onClick: () => void handleUnsuspend(u.id),
        });
      } else {
        actions.push({
          icon: iconoComo("reloj"),
          label: `Suspender temporalmente a ${u.fullName}`,
          tone: "danger",
          onClick: () => setSuspendTarget({ user: u, mode: "temporary" }),
        });
        actions.push({
          icon: iconoComo("distinto"),
          label: `Desactivar indefinidamente a ${u.fullName}`,
          tone: "danger",
          onClick: () => setSuspendTarget({ user: u, mode: "indefinite" }),
        });
      }
    }

    // AC2 (HU #10623): eliminar es exclusivo de SuperAdmin y nunca sobre la propia fila.
    if (!isInvitationRow(u) && isSuperAdmin && u.id !== currentUserId) {
      actions.push({
        icon: iconoComo("papelera"),
        label: `Eliminar usuario ${u.fullName}`,
        tone: "danger",
        onClick: () => setDeleteTarget(u),
      });
    }

    // HU #14956: «Corregir rol» SOLO en filas pendientes, junto a Reenviar y Cancelar invitación.
    if (u.status === "pending" && (isUserAdmin || !isAdministratorRoleCode(u.roleCode))) {
      actions.push({
        icon: iconoComo("lapiz"),
        label: `Corregir rol de ${u.fullName}`,
        tone: "primary",
        onClick: () => setRoleFixTarget(u),
      });
    }

    // AC2 (HU #10628): "Cancelar invitación" SOLO en filas pendientes.
    if (u.status === "pending") {
      actions.push({
        icon: iconoComo("correo"),
        label: `Cancelar invitación a ${u.fullName}`,
        tone: "danger",
        onClick: () => setCancelTarget(u),
      });
    }

    return actions;
  }

  async function handleInvite(
    email: string,
    fullName: string,
    roleIds: string[],
    clientScope?: OtClientScopeInput,
  ) {
    try {
      await inviteOtUser(
        { email, fullName: fullName || undefined, roleIds, ...(clientScope ? { clientScope } : {}) },
        { transitOfficeId },
      );
      show(`Invitación enviada a ${email}.`, "success");
      setInviteOpen(false);
      void load();
    } catch (err) {
      if (err instanceof ApiError && err.status === 400 && errorCodeOf(err.body) === "ROLE_REQUIRED") {
        show(ROLE_REQUIRED_MESSAGE, "error");
      } else if (err instanceof ApiError && errorCodeOf(err.body)?.startsWith("CLIENT_SCOPE_")) {
        show(clientScopeErrorMessage(err), "error");
      } else if (err instanceof ApiError && isEmailConflictCode(emailConflictErrorCode(err.body))) {
        // Mensaje unificado (HU #11550) — mismo texto que la ruta Security/AdminCompany
        // (InviteUserModal) para el único código EMAIL_ALREADY_IN_USE (HU #11580).
        show(EMAIL_ALREADY_ASSOCIATED_MESSAGE, "error");
      } else if (err instanceof ApiError && err.status === 409) {
        // Otro conflicto (no de correo) — no reutilizar el mensaje unificado de arriba.
        show("No se pudo completar la invitación por un conflicto. Inténtalo de nuevo.", "error");
      } else {
        show("No se pudo enviar la invitación.", "error");
      }
    }
  }

  // Nota (HU #10620/AC3): a diferencia de `handleInvite`/`handleUnsuspend`, aquí NO se
  // atrapa el error con un toast genérico — se deja propagar para que
  // `SuspendOrDeactivateModal` lo mapee (p. ej. "último administrador activo") y lo
  // muestre inline, igual que en el módulo de Compañía (paridad AC4).
  async function handleSuspend(userId: string, reason: string, endsAt: string | null) {
    await suspendOtUser(userId, { reason, endsAt }, { transitOfficeId });
    show(endsAt === null ? "Usuario desactivado correctamente." : "Usuario suspendido correctamente.", "success");
    setSuspendTarget(null);
    void load();
  }

  async function handleUnsuspend(userId: string) {
    try {
      await unsuspendOtUser(userId, { transitOfficeId });
      show("Usuario reactivado correctamente.", "success");
      void load();
    } catch {
      show("No se pudo reactivar al usuario.", "error");
    }
  }

  // Inyectado a EditUserModal — liga el scope OT (transitOfficeId) a updateOtUser. Los
  // errores 409/404 los mapea el propio modal (no se atrapan aquí para no perder el
  // mensaje específico ni el texto escrito en el formulario, AC2/AC3).
  function handleUpdateUser(
    userId: string,
    payload: { displayName?: string; email?: string; rowVersion: number },
  ) {
    // Para elegir un único toast: ¿se editaron datos del usuario (no solo el alcance)?
    editDataChanged.current =
      payload.displayName !== undefined && payload.displayName !== editTarget?.fullName;
    return updateOtUser(userId, payload, { transitOfficeId });
  }

  // HU #10623 — Inyectado a DeleteUserDialog, mismo patrón que handleUpdateUser: liga el
  // scope OT a deleteOtUser. El diálogo mapea los errores 400/409 (AC1 defensa en profundidad).
  function handleDeleteUser(userId: string, rowVersion: number) {
    return deleteOtUser(userId, { rowVersion }, { transitOfficeId });
  }

  // HU #10624 (AC3) — inyectado a RestoreUserDialog; la confirmación vive en el diálogo.
  function handleRestoreUser(userId: string) {
    return restoreUser(userId);
  }

  // HU #10626 — Inyectado a ResendInvitationButton: liga el scope OT a resendOtInvitation. El
  // propio botón mapea 409/429 (AC2) y aplica el cooldown visual (AC1); aquí solo se persiste.
  function handleResendInvitation(invitationId: string) {
    return resendOtInvitation(invitationId, { transitOfficeId });
  }

  // HU #10628 — Inyectado a CancelInvitationDialog: liga el scope OT a cancelOtInvitation. La
  // confirmación (distinta de "Eliminar usuario", AC2) y el mapeo de errores 404/409 (AC3)
  // viven en el propio diálogo; aquí solo se persiste.
  function handleCancelInvitation(invitationId: string) {
    return cancelOtInvitation(invitationId, { transitOfficeId });
  }

  // HU #14956 — Inyectado a EditInvitationRoleModal: liga el scope OT a updateOtInvitationRoles.
  function handleUpdateInvitationRoles(invitationId: string, roleIds: string[]) {
    return updateOtInvitationRoles(invitationId, roleIds, { transitOfficeId });
  }

  // HU #11552 / ADR-0048 — Inyectado a ReactivateInvitationButton: liga el scope OT a
  // reactivateOtInvitation. El propio botón mapea 409/429 y aplica el cooldown visual; aquí
  // solo se persiste.
  function handleReactivateInvitation(invitationId: string) {
    return reactivateOtInvitation(invitationId, { transitOfficeId });
  }

  // Misma tabla, mismos filtros y mismas acciones que el módulo Usuarios y que la ficha
  // de compañía: antes esta sección tenía su propia <table>, sin filtros y con chips de
  // estado distintos, y por eso "no se parecía a las otras".
  const usersTable = (
      <UsersTable
        rows={users.map((u) => ({
          ...toUserRow(u, { profile: "OT", tenantType: "TRANSIT_OFFICE" }),
          clientScopeLabel: clientScopeLabel(u.clientScope),
        }))}
        loading={status === "loading"}
        error={status === "error" ? "No se pudo cargar el listado de usuarios." : null}
        onRetry={() => void load()}
        emptyMessage="No hay usuarios en este organismo de tránsito todavía."
        actionsFor={(row) => actionsForUser(row.id)}
        extraActionsFor={(row) => {
          // AC3 (HU #10626): SOLO en filas "Pendiente" — el id de la fila ya es el invitationId.
          if (row.status === "pending") {
            return (
              <ResendInvitationButton
                invitationId={row.id}
                fullName={row.fullName}
                resend={handleResendInvitation}
                onResent={(outcome) =>
                  show(
                    outcome.emailSent
                      ? `Invitación reenviada a ${outcome.email}.`
                      : "Invitación reenviada, pero el correo no pudo entregarse.",
                    "success",
                  )
                }
              />
            );
          }
          // HU #11552 / ADR-0048: SOLO en filas "Cancelada" — el id de la fila ya es el
          // invitationId. Tras reactivar, la fila vuelve a verse como "Pendiente" recargando
          // el listado, sin recargar la página.
          if (row.status === "cancelled") {
            return (
              <ReactivateInvitationButton
                invitationId={row.id}
                fullName={row.fullName}
                reactivate={handleReactivateInvitation}
                onReactivated={(outcome) => {
                  show(
                    outcome.emailSent
                      ? `Invitación reactivada y reenviada a ${outcome.email}.`
                      : "Invitación reactivada, pero el correo no pudo entregarse.",
                    "success",
                  );
                  void load();
                }}
              />
            );
          }
          return null;
        }}
      />
  );

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 flex-1 basis-56">
          <h2 className="text-sm font-bold text-foreground">
            Usuarios
          </h2>
          <p className="text-xs mt-0.5" style={{ color: "var(--color-flit-brand)" }}>
            Invita colaboradores a este organismo de tránsito y gestiona su acceso.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {/* AC4 (HU #10623): "Ver eliminados" es exclusivo de SuperAdmin — ot_admin nunca lo ve. */}
          {isSuperAdmin && showingUsers && (
            <button
              type="button"
              onClick={() => setShowDeleted((v) => !v)}
              aria-pressed={showDeleted}
              className="flex items-center gap-1.5 px-4 py-2 rounded-lg text-xs font-semibold border transition hover:bg-secondary"
              style={{ color: "var(--color-flit-brand)" }}
            >
              <Icono nombre="papelera" className="h-3.5 w-3.5" />
              {showDeleted ? "Ver usuarios activos" : "Ver eliminados"}
            </button>
          )}
          {/* «Invitar usuario» solo en la pestaña Usuarios. */}
          {/* HU #14428: «Importar Excel» comparte el gate de «Invitar usuario»; el destino es este organismo. */}
          {showingUsers && (
            <button
              type="button"
              onClick={() => setBulkOpen(true)}
              className="flex items-center gap-1.5 px-4 py-2 rounded-lg text-xs font-semibold border transition hover:bg-blue-50"
              style={{ color: "var(--color-flit-brand)" }}
            >
              <Icono nombre="reporte-detallado" className="h-3.5 w-3.5" />
              Importar Excel
            </button>
          )}
          {showingUsers && (
            <button
              type="button"
              onClick={() => setInviteOpen(true)}
              className={buttonClass({ size: "sm" })}
            >
              Invitar usuario
            </button>
          )}
        </div>
      </div>

      {canConfigurePermissions ? (
        <SectionTabs
          ariaLabel="Secciones de usuarios del organismo"
          active={subTab}
          onChange={setSubTab}
          tabs={[
            { id: "usuarios", label: "Usuarios", content: usersTable },
            {
              id: "auditoria",
              label: "Auditoría de permisos",
              // Se monta al abrir la pestaña: no consulta la auditoría mientras no se mira.
              content: subTab === "auditoria" ? <PermissionAuditView mode="admin" users={users} /> : null,
            },
          ]}
        />
      ) : showDeleted && isSuperAdmin ? (
        <DeletedUsersTable
          status={deletedStatus}
          users={deletedUsers}
          onRetry={() => void loadDeleted()}
          onRestore={setRestoreTarget}
        />
      ) : (
        usersTable
      )}

      {bulkOpen && (
        <BulkInviteModal
          client={bulkClient}
          contextKey={transitOfficeId}
          contextSummary="Organismo de Tránsito · este organismo"
          onClose={() => setBulkOpen(false)}
          onCompleted={() => void load()}
        />
      )}
      {inviteOpen && (
        <OtInviteUserDialog
          onConfirm={handleInvite}
          onClose={() => setInviteOpen(false)}
          isSuperAdmin={isSuperAdmin}
          canInviteAdmins={isUserAdmin}
          transitOfficeId={transitOfficeId}
          canSetClientScope={isUserAdmin}
          // Sin llamar endpoints: la fila propia del listado trae el alcance del Gestor.
          inheritsRestrictedScope={
            !isUserAdmin &&
            (users.find((u) => u.id === currentUserId)?.clientScope?.mode === "especificos" ||
              users.find((u) => u.id === currentUserId)?.clientScope?.mode === "excepto_reservados")
          }
        />
      )}
      {suspendTarget && (
        <SuspendOrDeactivateModal
          user={suspendTarget.user}
          mode={suspendTarget.mode}
          onConfirm={(reason, endsAt) => handleSuspend(suspendTarget.user.id, reason, endsAt)}
          onClose={() => setSuspendTarget(null)}
        />
      )}
      {editTarget && (
        <OtEditUserModal
          transitOfficeId={transitOfficeId}
          // Solo Admin OT y Super Admin; nadie edita su propio alcance.
          canEditClientScope={isUserAdmin}
          isSelf={editTarget.id === currentUserId}
          user={{
            id: editTarget.id,
            fullName: editTarget.fullName,
            email: editTarget.email,
            rowVersion: editTarget.rowVersion,
          }}
          onClose={() => setEditTarget(null)}
          onSaved={({ scopeSaved }) => {
            setEditTarget(null);
            // Un único toast: solo cambió el alcance → mensaje de asignación; si también hubo datos, el de la edición.
            show(
              scopeSaved && !editDataChanged.current
                ? CLIENT_SCOPE_SAVED_MESSAGE
                : "Usuario actualizado correctamente.",
              "success",
            );
            void load();
          }}
          onUpdate={handleUpdateUser}
          // Toda esta sección vive dentro de un organismo: el perfil no depende de la fila.
          profile="OT"
          // HU #13655: cambiar el rol (p. ej. de Gestor OT a Administrador OT) es del Admin OT y del Super Admin.
          roleSection={
            isUserAdmin
              ? {
                  currentRoleName: editTarget.role,
                  currentRoleId: editTarget.roleId,
                  roles: editRoles,
                  rolesLoading: editRolesLoading,
                  onAssignRole: async (roleId) => {
                    await assignRole(editTarget.id, roleId);
                    show("Rol actualizado correctamente.", "success");
                    await load();
                  },
                }
              : undefined
          }
        />
      )}
      {permissionsTarget && canConfigurePermissions && (
        <UserPermissionsModal
          user={{
            id: permissionsTarget.id,
            fullName: permissionsTarget.fullName,
            email: permissionsTarget.email,
          }}
          mode="admin"
          // El listado puede traer una fila por rol: los roles del usuario son todas las filas con su id.
          roleIds={users.filter((x) => x.id === permissionsTarget.id && x.roleId).map((x) => x.roleId as string)}
          invitationPending={isInvitationRow(permissionsTarget)}
          // HU #13656: otro administrador o la propia ficha se ven en solo lectura.
          targetRoleCodes={users.filter((x) => x.id === permissionsTarget.id).map((x) => x.roleCode)}
          // HU #13655: solo los módulos del organismo; los de compañía y Ver/Crear por familia no aplican al OT.
          moduleFilter={isOtModuleCode}
          isSelf={permissionsTarget.id === currentUserId}
          onClose={() => setPermissionsTarget(null)}
        />
      )}
      {auditTarget && isSuperAdmin && (
        <UserAuditHistoryDrawer
          userId={auditTarget.id}
          userLabel={auditTarget.fullName}
          onClose={() => setAuditTarget(null)}
        />
      )}
      {deleteTarget && (
        <DeleteUserDialog
          user={{
            id: deleteTarget.id,
            fullName: deleteTarget.fullName,
            email: deleteTarget.email,
            rowVersion: deleteTarget.rowVersion,
          }}
          onClose={() => setDeleteTarget(null)}
          onDeleted={() => {
            setDeleteTarget(null);
            show("Usuario eliminado correctamente.", "success");
            void load();
          }}
          onDelete={handleDeleteUser}
        />
      )}
      {cancelTarget && (
        <CancelInvitationDialog
          invitation={{
            id: cancelTarget.id,
            fullName: cancelTarget.fullName,
            email: cancelTarget.email,
          }}
          onClose={() => setCancelTarget(null)}
          onCancelled={() => {
            setCancelTarget(null);
            show("Invitación cancelada correctamente.", "success");
            void load();
          }}
          onStale={() => void load()}
          onCancel={handleCancelInvitation}
        />
      )}
      {roleFixTarget && (
        <EditInvitationRoleModal
          invitation={{
            id: roleFixTarget.id,
            fullName: roleFixTarget.fullName,
            email: roleFixTarget.email,
            roleId: roleFixTarget.roleId,
          }}
          roles={editRoles}
          rolesLoading={editRolesLoading}
          onSave={handleUpdateInvitationRoles}
          onClose={() => setRoleFixTarget(null)}
          onSaved={() => {
            show(`Rol actualizado. ${roleFixTarget.fullName} sigue pendiente.`, "success");
            void load();
          }}
          onStale={() => void load()}
        />
      )}
      {restoreTarget && (
        <RestoreUserDialog
          user={{
            id: restoreTarget.id,
            fullName: restoreTarget.fullName,
            email: restoreTarget.email,
          }}
          onClose={() => setRestoreTarget(null)}
          onRestored={() => {
            setRestoreTarget(null);
            show("Usuario restaurado correctamente.", "success");
            void loadDeleted();
            // Ajuste QA: sin este refresco, el listado activo quedaba con el estado viejo
            // (sin el usuario restaurado) al volver a "Ver usuarios activos".
            void load();
          }}
          onRestore={handleRestoreUser}
        />
      )}
    </div>
  );
}


/** HU #13655: mensaje cuando falta el rol al invitar (el rol es obligatorio para todos). */
const ROLE_REQUIRED_MESSAGE = "Elige el rol de la persona.";

function errorCodeOf(body: unknown): string | undefined {
  if (body && typeof body === "object" && "error" in body) {
    const code = (body as { error?: unknown }).error;
    return typeof code === "string" ? code : undefined;
  }
  return undefined;
}

/**
 * Alta de usuario del organismo: ofrece los roles del catálogo TRANSIT_OFFICE. HU #13655: el rol es obligatorio
 * para todos (Admin OT, Super Admin y Gestor OT); no hay rol por defecto.
 */
function OtInviteUserDialog({
  onConfirm,
  onClose,
  isSuperAdmin,
  transitOfficeId,
  canSetClientScope = false,
  canInviteAdmins = true,
  inheritsRestrictedScope = false,
}: {
  onConfirm: (
    email: string,
    fullName: string,
    roleIds: string[],
    clientScope?: OtClientScopeInput,
  ) => Promise<void>;
  onClose: () => void;
  isSuperAdmin: boolean;
  transitOfficeId: string;
  /** Solo Admin OT y Super Admin definen el alcance de clientes del invitado. */
  canSetClientScope?: boolean;
  /** HU #13655: quien no es administrador no ofrece roles de administrador. */
  canInviteAdmins?: boolean;
  /** Gestor OT restringido: el invitado hereda su alcance de clientes (solo nota informativa). */
  inheritsRestrictedScope?: boolean;
}) {
  useBloqueoScroll(true);
  const [email, setEmail] = useState("");
  const [fullName, setFullName] = useState("");
  const [busy, setBusy] = useState(false);
  const [roles, setRoles] = useState<TenantRole[]>([]);
  const [rolesLoading, setRolesLoading] = useState(true);
  const [selectedRoleIds, setSelectedRoleIds] = useState<string[]>([]);
  const [clientScope, setClientScope] = useState<ClientScopeValue>(CLIENT_SCOPE_DEFAULT);

  // El SuperAdmin lee el catálogo global; el ot_admin usa /security/roles, que ya resuelve
  // TRANSIT_OFFICE por su propio tenant.
  useEffect(() => {
    let cancelled = false;
    const load = isSuperAdmin
      ? superadminClient.listRoles("TRANSIT_OFFICE").then((list) =>
          list
            .filter((r) => r.isActive)
            .map((r) => ({
              id: r.id,
              code: r.code,
              name: r.name,
              description: r.description,
              isSystem: r.isSystem,
              permissionCount: r.permissionCount,
              createdAt: r.createdAt,
            })),
        )
      : getRoles();

    void load
      .then((list) => {
        if (!cancelled) setRoles(canInviteAdmins ? list : list.filter((r) => !isAdministratorRoleCode(r.code)));
      })
      .catch(() => {
        if (!cancelled) setRoles([]);
      })
      .finally(() => {
        if (!cancelled) setRolesLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [isSuperAdmin, canInviteAdmins]);

  const missingRole = selectedRoleIds.length === 0;
  const invalidScope = canSetClientScope && !isClientScopeValid(clientScope);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (missingRole || invalidScope) return;
    setBusy(true);
    await onConfirm(
      normalizeEmail(email),
      fullName.trim(),
      selectedRoleIds,
      canSetClientScope ? toClientScopeInput(clientScope) : undefined,
    );
    setBusy(false);
  }

  return (
    <div
      className={`fixed inset-0 z-50 flex items-start justify-center p-4 ${DIALOGO_VELO_CLS}`}
      role="dialog"
      aria-modal="true"
      aria-labelledby="ot-invite-user-title"
    >
      <div
        className={`flex max-h-[calc(100dvh-2rem)] w-full max-w-md flex-col overflow-hidden p-6 ${DIALOGO_PANEL_CLS}`}
      >
        <FranjaDialogo icono="persona" className="-mx-6 -mt-6 mb-5">
          <div>
            <h2 id="ot-invite-user-title" className={`text-base font-bold mb-1 ${DIALOGO_TITULO_CLS}`}>
              Invitar usuario
            </h2>
            <p className="text-xs opacity-85">
              Perfil <strong>Organismo de Tránsito</strong>. Elige los roles con los que entra el
              usuario.
            </p>
          </div>
        </FranjaDialogo>
        <form
          id="ot-invite-form"
          onSubmit={handleSubmit}
          className="min-h-0 flex-1 space-y-4 overflow-y-auto overscroll-contain pb-1"
        >
          <OtField label="Nombre completo" htmlFor="ot-invite-name">
            <input
              id="ot-invite-name"
              value={fullName}
              onChange={(e) => setFullName(e.target.value)}
              required
              placeholder="Ej. Laura García"
              className="w-full px-3 py-2 text-sm rounded-lg border outline-none focus:ring-2 focus:ring-ring"
            />
          </OtField>
          <OtField label="Correo electrónico" htmlFor="ot-invite-email">
            <input
              id="ot-invite-email"
              type="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              required
              placeholder="laura@transito.gov.co"
              className="w-full px-3 py-2 text-sm rounded-lg border outline-none focus:ring-2 focus:ring-ring"
            />
          </OtField>
          {rolesLoading ? (
            <p className="text-xs opacity-60">Cargando roles…</p>
          ) : roles.length > 0 ? (
            <fieldset>
              <legend className="block text-xs font-medium mb-1 text-foreground">Rol</legend>
              {/* Selección ÚNICA: un usuario tiene un solo rol y lo que define lo que puede
                  hacer son los permisos de ese rol. */}
              <div className="grid grid-cols-1 gap-x-4 gap-y-1.5 rounded-lg border px-3 py-2.5 sm:grid-cols-2">
                {roles.map((r) => (
                  <label key={r.id} className="flex cursor-pointer items-center gap-2 text-xs">
                    <input
                      type="radio"
                      name="ot-invite-role"
                      required
                      aria-describedby="ot-invite-role-hint"
                      checked={selectedRoleIds[0] === r.id}
                      onChange={() => setSelectedRoleIds([r.id])}
                      className="h-3.5 w-3.5 accent-flit-brand"
                    />
                    <span>{r.name}</span>
                  </label>
                ))}
              </div>
              <p id="ot-invite-role-hint" className="mt-1 text-[10px] opacity-60">
                {missingRole ? ROLE_REQUIRED_MESSAGE : "Un usuario tiene un solo rol."}
              </p>
            </fieldset>
          ) : (
            <p className="text-xs opacity-60">No hay roles disponibles para invitar.</p>
          )}
          {canSetClientScope && (
            <div
              className="rounded-xl border px-3 py-2.5"
              style={{ borderColor: "var(--border)", background: "var(--secondary)" }}
            >
              <ClientScopeFields
                transitOfficeId={transitOfficeId}
                value={clientScope}
                onChange={setClientScope}
                idPrefix="ot-invite-scope"
                preferSpecificWhenRestricted
              />
            </div>
          )}
          {!canSetClientScope && inheritsRestrictedScope && (
            <p className="text-[10px] opacity-70" data-testid="invite-inherits-scope-note">
              El usuario invitado tendrá los mismos clientes que tú gestionas.
            </p>
          )}
        </form>
        <div className="mt-4 flex shrink-0 gap-3 border-t border-[color:var(--di-divider)] pt-4">
          <button
            type="button"
            onClick={onClose}
            disabled={busy}
            className={buttonClass({ variant: "secondary", className: "flex-1" })}
          >
            Cancelar
          </button>
          <button
            type="submit"
            form="ot-invite-form"
            disabled={busy || missingRole || invalidScope}
            className={buttonClass({ className: "flex-1" })}
          >
            {busy ? "Enviando…" : "Enviar invitación"}
          </button>
        </div>
      </div>
    </div>
  );
}

function OtField({
  label,
  htmlFor,
  children,
}: {
  label: string;
  htmlFor: string;
  children: React.ReactNode;
}) {
  return (
    <div>
      <label htmlFor={htmlFor} className="block text-xs font-medium mb-1 text-foreground">
        {label}
      </label>
      {children}
    </div>
  );
}

/** HU #12731 — usuarios eliminados con DataTable canónico. */
function DeletedUsersTable({
  status,
  users,
  onRetry,
  onRestore,
}: {
  status: UiStatus;
  users: OtUserItem[];
  onRetry: () => void;
  onRestore: (user: OtUserItem) => void;
}) {
  // Bug #13055 — tabla homologada con el modelo de trámites: paginación en cliente con filas por página.
  const pg = usePaginacion("transit-offices.OtUsersSection");
  const columns: DataTableColumn<OtUserItem>[] = useMemo(
    () => [
      {
        key: "user",
        header: "Usuario",
        render: (u) => (
          <div>
            <div className="text-sm font-medium">{u.fullName}</div>
            <div className="text-xs text-[var(--badge-info-fg)]">{u.email}</div>
          </div>
        ),
      },
      {
        key: "deletedAt",
        header: "Eliminado el",
        render: (u) => (
          <span className="opacity-70">{u.deletedAt ? formatOtDate(u.deletedAt) : "—"}</span>
        ),
      },
      {
        key: "actions",
        header: "Acciones",
        align: "right",
        render: (u) => (
          <RowActions
            actions={[
              {
                icon: iconoComo("reintento"),
                label: `Restaurar usuario ${u.fullName}`,
                tone: "primary",
                onClick: () => onRestore(u),
              },
            ]}
          />
        ),
      },
    ],
    [onRestore],
  );

  if (status === "loading") return <CarLoaderModal label="Cargando usuarios eliminados…" />;

  return (
    <UiStateBoundary
      status={status}
      emptyMessage="No hay usuarios eliminados en este organismo de tránsito."
      errorMessage="No se pudo cargar el listado de usuarios eliminados."
      onRetry={onRetry}
    >
      <DataTable
        columns={columns}
        rows={pg.paginar(users)}
        getRowKey={(u) => u.id}
        ariaLabel="Usuarios eliminados del organismo de tránsito"
        minWidth={640}
        pagination={{
          page: pg.page,
          pageSize: pg.pageSize,
          totalCount: users.length,
          onPageChange: pg.setPage,
          onPageSizeChange: pg.setPageSize,
        }}
      />
    </UiStateBoundary>
  );
}
