"use client";

import { useCallback, useEffect, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import {
  assignRole,
  getRoles,
  getUsers,
  updateUser,
  updateChildInvitationRoles,
  updateInvitationRoles,
  type TenantRole,
  type TenantUser,
} from "@/lib/api/security";
import { EditUserModal } from "@/components/atom/modules/users/EditUserModal";
import { InviteUserModal } from "@/components/atom/modules/users/InviteUserModal";
import { EditInvitationRoleModal } from "@/components/atom/modules/users/EditInvitationRoleModal";
import { UsersTable, toUserRow } from "@/components/atom/modules/users/UsersTable";
import { UserAuditHistoryDrawer } from "@/components/atom/modules/users/UserAuditHistoryDrawer";
import type { RowAction } from "@/components/atom/RowActions";
import { isSuperAdminRole, resolveProfile } from "@/lib/users/profiles";
import { isInvitationRow } from "@/lib/users/invitationRow";
import { superadminClient } from "@/lib/api/superadmin-client";
import { usePermissions } from "@/hooks/usePermissions";
import { fetchChildCompanyUsers, inviteChildCompanyUser } from "@/lib/api/admin-companies";

export interface CompanyUsersPanelProps {
  tenantId: string;
  /** Si la ficha es un cliente hijo, la cabeza opera usuarios por rutas de red. */
  networkHeadId?: string | null;
}

/**
 * Pestaña "Usuarios" de la ficha de compañía: el SuperAdmin invita y administra los usuarios
 * del tenant sin salir de /admin/companies/[tenantId]. Comparte tabla, filtros, acciones y
 * modal de alta con el módulo Usuarios y con el hub OT.
 */
export function CompanyUsersPanel({ tenantId, networkHeadId }: CompanyUsersPanelProps) {
  const { isSuperAdmin } = usePermissions();
  const managingChild = Boolean(networkHeadId);
  const [users, setUsers] = useState<TenantUser[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [inviteOpen, setInviteOpen] = useState(false);
  const [editTarget, setEditTarget] = useState<TenantUser | null>(null);
  const [auditTarget, setAuditTarget] = useState<TenantUser | null>(null);
  // HU #14956 — «Corregir rol» de una invitación pendiente de una compañía hija.
  const [roleFixTarget, setRoleFixTarget] = useState<TenantUser | null>(null);
  const [editRoles, setEditRoles] = useState<TenantRole[]>([]);
  const [editRolesLoading, setEditRolesLoading] = useState(false);
  const [inviteRoles, setInviteRoles] = useState<TenantRole[]>([]);
  const [inviteRolesLoading, setInviteRolesLoading] = useState(false);
  const [roleFixRoles, setRoleFixRoles] = useState<TenantRole[]>([]);
  const [roleFixRolesLoading, setRoleFixRolesLoading] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      if (networkHeadId) {
        const items = await fetchChildCompanyUsers(networkHeadId, tenantId);
        setUsers(
          items.map((u) => ({
            id: u.userId,
            fullName: u.displayName,
            email: u.email,
            role: u.roleCode,
            roleCode: u.roleCode,
            roleId: u.roleId,
            // Bug #14714: las invitaciones (pending/cancelled) llegan con su estado real.
            status:
              u.status === "inactive" || u.status === "pending" || u.status === "cancelled"
                ? u.status
                : "active",
            createdAt: null,
            isSuspended: false,
            tenantId,
            rowVersion: 0,
          })),
        );
      } else {
        const all = await getUsers();
        setUsers(all.filter((u) => u.tenantId === tenantId));
      }
    } catch {
      setError("No se pudieron cargar los usuarios de esta compañía.");
    } finally {
      setLoading(false);
    }
  }, [tenantId, networkHeadId]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load();
  }, [load]);

  useEffect(() => {
    if (!editTarget || isInvitationRow(editTarget)) {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setEditRoles([]);
      return;
    }
    if (resolveProfile(editTarget) === "FLIT") {
      setEditRoles([]);
      return;
    }
    let cancelled = false;
    setEditRolesLoading(true);
    void superadminClient
      .listRoles("COMPANY")
      .then((list) => {
        if (cancelled) return;
        setEditRoles(
          list
            // El rol de sistema SuperAdmin es el perfil FLIT: nunca se asigna desde la ficha
            // de una compañía.
            .filter((r) => r.isActive && !isSuperAdminRole(r.code))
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
        );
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
  }, [editTarget]);

  useEffect(() => {
    if (!managingChild || !inviteOpen) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setInviteRolesLoading(true);
    void getRoles()
      .then((list) => {
        const allowed = new Set([
          "admincompany",
          "radicador",
          "gestor",
          "documentador",
          "validador",
          "operariofull",
        ]);
        setInviteRoles(list.filter((r) => allowed.has(r.code.toLowerCase())));
      })
      .catch(() => setInviteRoles([]))
      .finally(() => setInviteRolesLoading(false));
  }, [inviteOpen, managingChild]);

  useEffect(() => {
    // Bug #15093: corregir el rol de una invitación pendiente en la hija y en la ficha propia,
    // con cualquier rol activo (también uno personalizado), no solo los seis del alta.
    if (!roleFixTarget) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setRoleFixRolesLoading(true);
    const pedido = managingChild
      ? getRoles().then((list) => list.filter((r) => r.isActive !== false && !isSuperAdminRole(r.code)))
      : superadminClient.listRoles("COMPANY").then((list) =>
          list
            .filter((r) => r.isActive && !isSuperAdminRole(r.code))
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
        );
    void pedido
      .then((list) => setRoleFixRoles(list))
      .catch(() => setRoleFixRoles([]))
      .finally(() => setRoleFixRolesLoading(false));
  }, [roleFixTarget, managingChild]);

  function actionsFor(userId: string): RowAction[] {
    const u = users.find((x) => x.id === userId);
    // HU #11552 / ADR-0048: `status === "pending"` dejaba de excluir "cancelled" — con solo ese
    // guarda, una invitación cancelada ofrecía "Ver historial" y "Editar" sobre un id que es un
    // invitationId, no un userId.
    // HU #14956 / Bug #15093: la invitación pendiente ofrece «Corregir rol» en la hija y en la ficha propia.
    // El rol elegido trae sus permisos; la persona sigue pendiente hasta que acepte.
    if (u && u.status === "pending") {
      return [
        {
          icon: iconoComo("lapiz"),
          label: `Corregir rol de ${u.fullName}`,
          tone: "primary",
          onClick: () => setRoleFixTarget(u),
        },
      ];
    }
    if (!u || isInvitationRow(u) || managingChild) return [];
    return [
      {
        icon: iconoComo("reloj"),
        label: `Ver historial de ${u.fullName}`,
        tone: "primary",
        onClick: () => setAuditTarget(u),
      },
      {
        icon: iconoComo("lapiz"),
        label: `Editar usuario ${u.fullName}`,
        tone: "primary",
        onClick: () => setEditTarget(u),
      },
    ];
  }

  if (!isSuperAdmin && !managingChild) {
    return (
      <p className="py-10 text-center text-sm opacity-60">
        Solo el Super Admin puede gestionar usuarios desde la ficha de compañía.
      </p>
    );
  }

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h3 className="text-sm font-bold">Usuarios de la compañía</h3>
          <p className="text-xs opacity-70">
            Invita usuarios de perfil Gestor y elige el rol con el que entran.
          </p>
        </div>
        <button
          type="button"
          onClick={() => setInviteOpen(true)}
          className="inline-flex items-center gap-1.5 rounded-xl px-3 py-2 text-xs font-semibold text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand/40 focus-visible:ring-offset-2"
          style={{ background: "var(--gradient-action)" }}
        >
          <Icono nombre="persona" className="h-3.5 w-3.5" />
          Invitar usuario
        </button>
      </div>

      <UsersTable
        rows={users.map((u) => toUserRow(u, { tenantType: "COMPANY" }))}
        loading={loading}
        error={error}
        onRetry={load}
        emptyMessage="No hay usuarios en esta compañía. Invita al primero."
        actionsFor={(row) => actionsFor(row.id)}
      />

      {inviteOpen && (
        <InviteUserModal
          onClose={() => setInviteOpen(false)}
          onSuccess={() => {
            setInviteOpen(false);
            void load();
          }}
          roles={managingChild ? inviteRoles : []}
          rolesLoading={managingChild ? inviteRolesLoading : false}
          isSuperAdmin={isSuperAdmin && !managingChild}
          fixedTarget={{ tenantId, profile: "GESTOR", name: "Esta compañía — perfil Gestor" }}
          submitInvitation={
            managingChild && networkHeadId
              ? ({ email, fullName, roleIds }) =>
                  inviteChildCompanyUser(networkHeadId, tenantId, { email, fullName, roleIds })
              : undefined
          }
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
          roles={roleFixRoles}
          rolesLoading={roleFixRolesLoading}
          onSave={(invitationId, roleIds) =>
            managingChild && networkHeadId
              ? updateChildInvitationRoles(networkHeadId, tenantId, invitationId, roleIds)
              : updateInvitationRoles(invitationId, roleIds)
          }
          onClose={() => setRoleFixTarget(null)}
          onSaved={() => void load()}
          onStale={() => void load()}
        />
      )}

      {editTarget && (
        <EditUserModal
          user={{
            id: editTarget.id,
            fullName: editTarget.fullName,
            email: editTarget.email,
            rowVersion: editTarget.rowVersion,
          }}
          onClose={() => setEditTarget(null)}
          onSaved={() => {
            setEditTarget(null);
            void load();
          }}
          onUpdate={updateUser}
          profile={resolveProfile(editTarget)}
          roleSection={{
            currentRoleName: editTarget.role,
            currentRoleId: editTarget.roleId,
            tenantId,
            roles: editRoles,
            rolesLoading: editRolesLoading,
            onAssignRole: async (roleId) => {
              await assignRole(editTarget.id, roleId);
              await load();
            },
          }}
        />
      )}

      {auditTarget && (
        <UserAuditHistoryDrawer
          userId={auditTarget.id}
          userLabel={auditTarget.fullName}
          onClose={() => setAuditTarget(null)}
        />
      )}
    </div>
  );
}
