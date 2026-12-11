"use client";

import { useState, useEffect, useCallback, useMemo } from "react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import {
  superadminClient,
  RbacModule,
  RbacPermission,
  RbacRole,
  RbacRoleDetail,
  RoleTargetEntityType,
} from "@/lib/api/superadmin-client";
import { getAccessibleModules, type AccessibleModule } from "@/lib/api/security";
import { Modal } from "@/components/atom/Modal";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { RowActionsMenu, destructivasAlFinal } from "@/components/atom/RowActionsMenu";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { activeTone } from "@/components/atom/statusTones";
import { ToastProvider, useToast } from "@/components/admin/Toast";
import { ModuleTitle } from "./ModuleTitle";
import { FamilyPairCheckboxes } from "@/components/shared/permissions/FamilyPairCheckboxes";
import { RoleEditorSections } from "@/components/shared/permissions/RoleEditorSections";
import { SectionTabs } from "@/components/atom/SectionTabs";
import { modulesForRoleTarget } from "@/lib/permissions/otModules";
import {
  FAMILY_CREATE_REQUIRES_READ_MESSAGE,
  findFamilyPair,
  isFamilyCreateRequiresReadError,
  isServiceTypeModule,
  normalizeFamilyPairs,
  sortServiceTypeModules,
  toggleRolePermission,
} from "@/lib/permissions/familyPairs";
import { digitsOnly } from "@/lib/format/currency";

const RBAC_TABS = [
  { id: "modules", label: "Módulos y Permisos" },
  { id: "roles", label: "Roles del sistema" },
] as const;
type RbacTabId = (typeof RBAC_TABS)[number]["id"];

export function RbacAdmin() {
  const [activeTab, setActiveTab] = useState<RbacTabId>("modules");

  // ── Módulos ──
  const [modules, setModules] = useState<RbacModule[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});
  const [permissions, setPermissions] = useState<Record<string, RbacPermission[]>>({});
  // Bug #13055 — tabla homologada con el modelo de trámites: pagina en cliente con «Filas por página».
  const pgModules = usePaginacion("modulos.RbacAdmin.modules");
  const [showCreateModule, setShowCreateModule] = useState(false);
  const [createPermissionForModule, setCreatePermissionForModule] = useState<RbacModule | null>(null);

  async function loadModules() {
    setLoading(true);
    setError(null);
    try {
      const data = await superadminClient.listModules();
      setModules(data);
    } catch {
      setError("Error al cargar módulos.");
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    loadModules();
  }, []);

  async function toggleExpand(mod: RbacModule) {
    const id = mod.id;
    if (expanded[id]) {
      setExpanded((e) => ({ ...e, [id]: false }));
    } else {
      if (!permissions[id]) {
        try {
          const perms = await superadminClient.listPermissions(id);
          setPermissions((p) => ({ ...p, [id]: perms }));
        } catch {
          /* silent */
        }
      }
      setExpanded((e) => ({ ...e, [id]: true }));
    }
  }

  async function handleDeactivateModule(id: string) {
    try {
      await superadminClient.deactivateModule(id);
      loadModules();
    } catch {
      /* silent */
    }
  }

  async function handleActivateModule(id: string) {
    try {
      await superadminClient.activateModule(id);
      loadModules();
    } catch {
      /* silent */
    }
  }

  async function handleDeleteModule(id: string) {
    try {
      await superadminClient.deleteModule(id);
      loadModules();
    } catch (err: unknown) {
      const body = err instanceof Error ? err.message : "";
      if (body.includes("MODULE_HAS_ACTIVE_PERMISSIONS")) {
        alert("No se puede eliminar: tiene permisos activos.");
      }
    }
  }

  const moduleColumns: DataTableColumn<RbacModule>[] = [
    {
      key: "expand",
      header: "",
      render: (mod) => (
        <button
          onClick={() => toggleExpand(mod)}
          aria-label={expanded[mod.id] ? "Colapsar permisos" : "Expandir permisos"}
          className="inline-flex min-h-[1.5rem] min-w-[1.5rem] items-center justify-center opacity-60 hover:opacity-100"
        >
          {expanded[mod.id] ? <Icono nombre="abajo" className="h-4 w-4" /> : <Icono nombre="derecha" className="h-4 w-4" />}
        </button>
      ),
    },
    { key: "code", header: "Código", render: (mod) => <span className="font-mono">{mod.code}</span> },
    { key: "name", header: "Nombre", render: (mod) => <span className="font-semibold">{mod.name}</span> },
    { key: "desc", header: "Descripción", render: (mod) => <span className="opacity-70">{mod.description ?? "—"}</span> },
    {
      key: "perms",
      header: "Permisos",
      align: "center",
      render: (mod) => (
        <span className="font-bold" style={{ color: "var(--color-flit-brand)" }}>{mod.permissionCount}</span>
      ),
    },
    {
      key: "active",
      header: "Activo",
      align: "center",
      render: (mod) => <StatusBadge tone={activeTone(mod.isActive)} label={mod.isActive ? "Activo" : "Inactivo"} />,
    },
    {
      key: "actions",
      header: "Acciones",
      align: "right",
      // HU #13653: un solo botón «Acciones» con menú (RowActionsMenu, como trámites y mandatos); destructivas al final.
      render: (mod) => (
        <RowActionsMenu
          ariaLabel={`Acciones de ${mod.name}`}
          subject={mod.name}
          actions={destructivasAlFinal([
            { icon: iconoComo("rol"), label: `Agregar permiso a ${mod.name}`, tone: "primary", onClick: () => setCreatePermissionForModule(mod) },
            mod.isActive
              ? { icon: iconoComo("asistente-apagado"), label: `Desactivar módulo ${mod.name}`, tone: "danger", onClick: () => void handleDeactivateModule(mod.id) }
              : { icon: iconoComo("encendido"), label: `Activar módulo ${mod.name}`, onClick: () => void handleActivateModule(mod.id) },
            { icon: iconoComo("papelera"), label: `Eliminar módulo ${mod.name}`, tone: "danger", onClick: () => void handleDeleteModule(mod.id) },
          ])}
        />
      ),
    },
  ];

  const renderModulePermissions = (mod: RbacModule) => {
    if (!expanded[mod.id]) return null;
    const perms = permissions[mod.id] ?? [];
    return (
      <div className="rounded-xl px-4 py-3 bg-secondary dark:bg-secondary">
        {perms.length === 0 ? (
          <p className="text-xs opacity-60">Sin permisos. Para agregar uno, abre «Acciones» y elige «Agregar permiso».</p>
        ) : (
          <div className="space-y-1">
            {perms.map((p) => (
              <div key={p.id} className="flex items-center gap-3 text-xs">
                <span className="font-mono text-[11px] px-2 py-0.5 rounded-md" style={{ background: "var(--border)" }}>
                  {p.slug}
                </span>
                <span className="font-medium">{p.name}</span>
                <span className="opacity-60">{p.action}</span>
                <StatusBadge tone={activeTone(p.isActive)} label={p.isActive ? "Activo" : "Inactivo"} />
              </div>
            ))}
          </div>
        )}
      </div>
    );
  };

  return (
    <div
      className="app-bg min-h-screen px-4 lg:px-6 pt-6 pb-10 flex flex-col gap-4 text-flit-primary"
      style={{ fontFamily: "Poppins, sans-serif" }}
    >
      {/* Header — unificado con ModuleTitle (HU #10493): botón fuera de la caja del título. */}
      <div className="flex flex-col gap-3">
        <button
          onClick={() => window.history.back()}
          className="flex w-fit min-h-[1.5rem] items-center gap-1 text-xs opacity-60 hover:opacity-100"
        >
          ← Volver
        </button>
        <ModuleTitle
          title="RBAC — Administración"
          subtitle="Gestiona módulos, permisos y roles del sistema."
          action={
            activeTab === "modules" ? (
              <button
                onClick={() => setShowCreateModule(true)}
                className="flex w-full items-center justify-center gap-2 px-4 py-2.5 rounded-xl text-sm font-semibold text-white sm:w-auto"
                style={{ background: "var(--gradient-action)" }}
              >
                Nuevo módulo
              </button>
            ) : undefined
          }
        />
      </div>

      {/* Tabs */}
      <div className="flex flex-wrap gap-1 border-b border-border">
        {RBAC_TABS.map((t) => (
          <button
            key={t.id}
            onClick={() => setActiveTab(t.id)}
            className="relative px-4 py-2.5 text-xs font-semibold transition"
            style={{ color: activeTab === t.id ? "var(--color-flit-brand)" : "var(--color-flit-primary)", opacity: activeTab === t.id ? 1 : 0.6 }}
          >
            {t.label}
            {activeTab === t.id && (
              <span className="absolute bottom-0 left-0 right-0 h-0.5 rounded-full" style={{ background: "var(--color-flit-brand)" }} />
            )}
          </button>
        ))}
      </div>

      {/* ── Pestaña Módulos y Permisos ── */}
      {activeTab === "modules" && (
        <DataTable
          columns={moduleColumns}
          rows={pgModules.paginar(modules)}
          getRowKey={(m) => m.id}
          pagination={{
            page: pgModules.page,
            pageSize: pgModules.pageSize,
            totalCount: modules.length,
            onPageChange: pgModules.setPage,
            onPageSizeChange: pgModules.setPageSize,
          }}
          status={loading ? "loading" : error ? "error" : "ready"}
          errorMessage={error ?? undefined}
          emptyMessage="No hay módulos. Crea el primero."
          minWidth={760}
          renderExpanded={renderModulePermissions}
        />
      )}

      {/* ── Pestaña Roles del sistema (HU #10509) ── */}
      {activeTab === "roles" && <RolesTab />}

      {/* Modal crear módulo */}
      {showCreateModule && (
        <CreateModuleModal
          onClose={() => setShowCreateModule(false)}
          onCreated={() => {
            setShowCreateModule(false);
            loadModules();
          }}
        />
      )}

      {/* Modal crear permiso */}
      {createPermissionForModule && (
        <CreatePermissionModal
          module={createPermissionForModule}
          onClose={() => setCreatePermissionForModule(null)}
          onCreated={() => {
            const id = createPermissionForModule.id;
            superadminClient
              .listPermissions(id)
              .then((perms) => setPermissions((p) => ({ ...p, [id]: perms })))
              .catch(() => {});
            setCreatePermissionForModule(null);
            loadModules();
          }}
        />
      )}
    </div>
  );
}

// HU #10509 — el catálogo de roles es GLOBAL por tipo de entidad (HU #10505); ya no se filtra
// por tenant. Se muestran SIEMPRE ambas tablas (AC2) y la creación/edición vive en modales.
// HU #13653: cada tabla en su sub-pestaña «Compañía | Organismo de Tránsito» (SectionTabs, como Mandatos).
const ENTITY_TABLES: { type: RoleTargetEntityType; title: string }[] = [
  { type: "COMPANY", title: "Compañía" },
  { type: "TRANSIT_OFFICE", title: "Organismo de Tránsito" },
];

function RolesTab() {
  return (
    <ToastProvider>
      <RolesTabContent />
    </ToastProvider>
  );
}

function RolesTabContent() {
  const { show } = useToast();
  const [companyRoles, setCompanyRoles] = useState<RbacRole[]>([]);
  const [otRoles, setOtRoles] = useState<RbacRole[]>([]);
  // Bug #13055 — cada tabla de roles pagina en cliente.
  const pgCompany = usePaginacion("modulos.RbacAdmin.company");
  const pgOt = usePaginacion("modulos.RbacAdmin.ot");
  const [companyStatus, setCompanyStatus] = useState<"loading" | "error" | "ready">("loading");
  const [otStatus, setOtStatus] = useState<"loading" | "error" | "ready">("loading");
  const [busyIds, setBusyIds] = useState<Record<string, boolean>>({});
  const [showCreateRole, setShowCreateRole] = useState(false);
  const [editTarget, setEditTarget] = useState<{ role: RbacRole; targetEntityType: RoleTargetEntityType } | null>(null);
  const [entityTab, setEntityTab] = useState<RoleTargetEntityType>("COMPANY");

  const loadRoles = useCallback((type: RoleTargetEntityType) => {
    const setStatus = type === "COMPANY" ? setCompanyStatus : setOtStatus;
    const setRoles = type === "COMPANY" ? setCompanyRoles : setOtRoles;
    setStatus("loading");
    superadminClient
      .listRoles(type)
      .then((data) => {
        setRoles(data);
        setStatus("ready");
      })
      .catch(() => setStatus("error"));
  }, []);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    loadRoles("COMPANY");
    loadRoles("TRANSIT_OFFICE");
  }, [loadRoles]);

  async function handleToggleActive(role: RbacRole, targetEntityType: RoleTargetEntityType) {
    setBusyIds((b) => ({ ...b, [role.id]: true }));
    try {
      if (role.isActive) {
        await superadminClient.deactivateRole(role.id);
        show(`Rol «${role.name}» desactivado.`, "success");
      } else {
        await superadminClient.activateRole(role.id);
        show(`Rol «${role.name}» activado.`, "success");
      }
      const setRoles = targetEntityType === "COMPANY" ? setCompanyRoles : setOtRoles;
      setRoles((rows) => rows.map((r) => (r.id === role.id ? { ...r, isActive: !r.isActive } : r)));
    } catch {
      show("No se pudo cambiar el estado del rol.", "error");
    } finally {
      setBusyIds((b) => ({ ...b, [role.id]: false }));
    }
  }

  async function handleDelete(role: RbacRole, targetEntityType: RoleTargetEntityType) {
    if (!confirm(`¿Eliminar el rol «${role.name}»? Esta acción no se puede deshacer.`)) return;
    setBusyIds((b) => ({ ...b, [role.id]: true }));
    try {
      await superadminClient.deleteRole(role.id);
      show(`Rol «${role.name}» eliminado.`, "success");
      const setRoles = targetEntityType === "COMPANY" ? setCompanyRoles : setOtRoles;
      setRoles((rows) => rows.filter((r) => r.id !== role.id));
    } catch (err: unknown) {
      // AC3 — el backend rechaza el borrado con 409 { code: "ROLE_HAS_ACTIVE_USERS" } cuando
      // el rol tiene usuarios asignados (DeleteRoleHandler / RoleHasActiveUsersException).
      const msg = err instanceof Error ? err.message : "";
      if (msg.includes("ROLE_HAS_ACTIVE_USERS")) {
        show("Este rol tiene usuarios asignados y no puede eliminarse.", "error");
      } else if (msg.includes("ROLE_SYSTEM_LOCKED")) {
        show("No se puede eliminar: es un rol de sistema.", "error");
      } else {
        show("No se pudo eliminar el rol.", "error");
      }
    } finally {
      setBusyIds((b) => ({ ...b, [role.id]: false }));
    }
  }

  return (
    <div className="flex flex-col gap-5">
      <div className="flex justify-end">
        <button
          onClick={() => setShowCreateRole(true)}
          className="flex items-center gap-2 px-4 py-2 rounded-xl text-sm font-semibold text-white"
          style={{ background: "var(--gradient-action)" }}
        >
          Nuevo rol
        </button>
      </div>

      <SectionTabs
        ariaLabel="Roles del sistema por tipo de entidad"
        active={entityTab}
        onChange={setEntityTab}
        tabs={ENTITY_TABLES.map(({ type, title }) => {
        const roles = type === "COMPANY" ? companyRoles : otRoles;
        const pgRoles = type === "COMPANY" ? pgCompany : pgOt;
        const status = type === "COMPANY" ? companyStatus : otStatus;
        const columns: DataTableColumn<RbacRole>[] = [
          {
            key: "name",
            header: "Nombre",
            render: (r) => (
              <div className="min-w-0">
                <p className="font-semibold truncate">{r.name}</p>
              </div>
            ),
          },
          { key: "desc", header: "Descripción", render: (r) => <span className="opacity-70">{r.description ?? "—"}</span> },
          {
            key: "perms",
            header: "Permisos",
            align: "center",
            render: (r) => <span className="font-bold" style={{ color: "var(--color-flit-brand)" }}>{r.permissionCount}</span>,
          },
          {
            key: "estado",
            header: "Estado",
            align: "center",
            render: (r) => <StatusBadge tone={activeTone(r.isActive)} label={r.isActive ? "Activo" : "Inactivo"} />,
          },
          {
            key: "actions",
            header: "Acciones",
            align: "right",
            // HU #13653: un solo botón «Acciones» con menú (RowActionsMenu, como trámites y mandatos); destructivas al final.
            render: (r) => (
              <RowActionsMenu
                ariaLabel={`Acciones de ${r.name}`}
                subject={r.name}
                actions={destructivasAlFinal([
                  {
                    icon: iconoComo("lapiz"),
                    label: `Editar permisos de ${r.name}`,
                    tone: "primary",
                    disabled: busyIds[r.id],
                    onClick: () => setEditTarget({ role: r, targetEntityType: type }),
                  },
                  r.isActive
                    ? { icon: iconoComo("asistente-apagado"), label: `Desactivar rol ${r.name}`, tone: "danger", disabled: busyIds[r.id], onClick: () => void handleToggleActive(r, type) }
                    : { icon: iconoComo("encendido"), label: `Activar rol ${r.name}`, disabled: busyIds[r.id], onClick: () => void handleToggleActive(r, type) },
                  {
                    icon: iconoComo("papelera"),
                    label: `Eliminar rol ${r.name}`,
                    tone: "danger",
                    disabled: busyIds[r.id] || r.isSystem,
                    disabledTitle: r.isSystem ? "No se puede eliminar: es un rol de sistema" : undefined,
                    onClick: () => void handleDelete(r, type),
                  },
                ])}
              />
            ),
          },
        ];
        return {
          id: type,
          label: title,
          content: (
            <DataTable
              columns={columns}
              rows={pgRoles.paginar(roles)}
              getRowKey={(r) => r.id}
              pagination={{
                page: pgRoles.page,
                pageSize: pgRoles.pageSize,
                totalCount: roles.length,
                onPageChange: pgRoles.setPage,
                onPageSizeChange: pgRoles.setPageSize,
              }}
              status={status}
              emptyMessage={`No hay roles ${type === "COMPANY" ? "de compañía" : "de organismo de tránsito"}. Crea el primero.`}
              minWidth={640}
              ariaLabel={`Roles de ${title}`}
            />
          ),
        };
      })}
      />

      {showCreateRole && (
        <CreateRoleModal
          onClose={() => setShowCreateRole(false)}
          onCreated={(targetEntityType) => {
            setShowCreateRole(false);
            loadRoles(targetEntityType);
          }}
        />
      )}

      {editTarget && (
        <EditRolePermissionsModal
          role={editTarget.role}
          onClose={() => setEditTarget(null)}
          onSaved={(_permissions, newName) => {
            loadRoles(editTarget.targetEntityType);
            setEditTarget(null);
            show(`Rol «${newName}» actualizado.`, "success");
          }}
        />
      )}
    </div>
  );
}

/** Checklist de permisos por módulo (mismo patrón visual de `/empresa/roles` — HU #10509 lo
 * trae a RbacAdmin.tsx, único lugar con CRUD de roles tras HU #10508). */
function ModulePermissionsChecklist({
  modules, modulesLoading, selected, onToggle, onToggleModule,
}: {
  modules: AccessibleModule[];
  modulesLoading: boolean;
  selected: Set<string>;
  onToggle: (id: string) => void;
  onToggleModule: (m: AccessibleModule) => void;
}) {
  if (modulesLoading) {
    return <p className="text-xs text-center py-6 opacity-60">Cargando módulos…</p>;
  }
  if (modules.length === 0) {
    return <p className="text-xs text-center py-6 opacity-60">No hay módulos con permisos disponibles.</p>;
  }
  return (
    <div className="space-y-4">
      {modules.map((m) => {
        const allSelected = m.actions.length > 0 && m.actions.every((a) => selected.has(a.id));
        const someSelected = m.actions.some((a) => selected.has(a.id));
        const pair = findFamilyPair(m.actions);
        return (
          <div key={m.id}>
            <button
              type="button"
              onClick={() => onToggleModule(m)}
              className="flex items-center gap-2 w-full text-left mb-1.5"
            >
              <span
                className="h-4 w-4 rounded border grid place-items-center flex-shrink-0"
                style={{
                  borderColor: allSelected || someSelected ? "var(--color-flit-brand)" : "var(--border)",
                  background: allSelected ? "var(--color-flit-brand)" : someSelected ? "color-mix(in srgb, var(--color-flit-brand) 15%, transparent)" : "transparent",
                }}
              >
                {(allSelected || someSelected) && (
                  <span className="block h-2 w-2 rounded-sm" style={{ background: allSelected ? "var(--card)" : "var(--color-flit-brand)" }} />
                )}
              </span>
              <span className="text-sm font-semibold">{m.name}</span>
            </button>
            <div className="ml-6 grid grid-cols-1 sm:grid-cols-2 gap-x-4 gap-y-1">
              {pair && <FamilyPairCheckboxes moduleName={m.name} read={pair.read} create={pair.create} selected={selected} onToggle={onToggle} />}
              {m.actions.filter((a) => !pair || (a.id !== pair.read.id && a.id !== pair.create.id)).map((a) => (
                <label key={a.id} className="flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={selected.has(a.id)}
                    onChange={() => onToggle(a.id)}
                    className="h-3.5 w-3.5 accent-flit-brand"
                  />
                  <span className="text-xs">{a.name}</span>
                </label>
              ))}
            </div>
          </div>
        );
      })}
    </div>
  );
}

/**
 * HU #13653: reparte el catálogo en las secciones «Módulos» y «Tipos de servicio» (RoleEditorSections), con los tipos
 * de servicio en el orden Matrículas, Traspasos, Otros trámites. Mientras carga, o si hay una sola clase, una sola lista.
 */
function permissionSections(
  modules: AccessibleModule[],
  modulesLoading: boolean,
  selected: Set<string>,
  onToggle: (id: string) => void,
  onToggleModule: (m: AccessibleModule) => void,
) {
  const services = sortServiceTypeModules(modules.filter(isServiceTypeModule));
  const regular = modules.filter((m) => !isServiceTypeModule(m));
  const checklist = (list: AccessibleModule[]) => (
    <ModulePermissionsChecklist
      modules={list}
      modulesLoading={modulesLoading}
      selected={selected}
      onToggle={onToggle}
      onToggleModule={onToggleModule}
    />
  );
  // Una sola clase de módulos (o aún cargando): una sola lista, sin sección vacía.
  if (modulesLoading || services.length === 0 || regular.length === 0) return { modules: checklist(modules), services: null };
  return { modules: checklist(regular), services: checklist(services) };
}

/** HU #10664 — RBAC puro: los módulos son transversales (no dependen del tipo de entidad).
 * HU #12964: un rol solo puede tener permisos de módulos de su producto, así que el catálogo se
 * filtra por el producto del rol. Un rol nuevo es de Trámites. Un rol de compañía no ofrece los módulos OT. */
function useModulesCatalog(product: string, targetEntityType: RoleTargetEntityType) {
  const [modules, setModules] = useState<AccessibleModule[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let active = true;
    getAccessibleModules(product)
      .then((m) => { if (active) setModules(m); })
      .catch(() => {})
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [product]);

  const visible = useMemo(() => modulesForRoleTarget(modules, targetEntityType), [modules, targetEntityType]);
  return { modules: visible.modules, hiddenIds: visible.hiddenIds, loading };
}

function CreateRoleModal({
  onClose, onCreated,
}: {
  onClose: () => void;
  onCreated: (targetEntityType: RoleTargetEntityType) => void;
}) {
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [targetEntityType, setTargetEntityType] = useState<RoleTargetEntityType>("COMPANY");
  const { modules, loading: modulesLoading } = useModulesCatalog("tramites", targetEntityType);
  const catalogIds = useMemo(() => new Set(modules.flatMap((m) => m.actions.map((a) => a.id))), [modules]);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Aviso de un campo de «Datos del rol»: va debajo del campo, visible aunque la lista de permisos sea larga.
  const [fieldError, setFieldError] = useState<{ field: "name"; message: string } | null>(null);

  // HU #13666: «crear exige ver» — apagar «Ver» apaga también «Crear» de ese tipo de servicio.
  function toggle(id: string) {
    setSelected((prev) => toggleRolePermission(prev, id, modules));
  }

  function toggleModule(m: AccessibleModule) {
    const allSelected = m.actions.every((a) => selected.has(a.id));
    setSelected((prev) => {
      const next = new Set(prev);
      if (allSelected) m.actions.forEach((a) => next.delete(a.id));
      else m.actions.forEach((a) => next.add(a.id));
      return normalizeFamilyPairs(next, modules);
    });
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (!name.trim()) {
      // Lleva el foco al campo que falta (está arriba de la misma lista).
      document.getElementById("role-name")?.focus();
      setFieldError({ field: "name", message: "Escribe un nombre para el rol." });
      return;
    }
    // Si se cambió el tipo a Compañía tras marcar permisos OT, esos ya no se ven y no se envían.
    const ids = [...selected].filter((id) => catalogIds.has(id));
    // HU #10664 AC2 — un rol debe otorgar acceso a al menos un permiso (mínimo uno por módulo).
    if (ids.length === 0) {
      setError("Selecciona al menos un permiso para el rol (mínimo uno por módulo).");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      // HU #13653: el código del rol lo genera el servidor a partir del nombre (identificador interno).
      const { id } = await superadminClient.createRole({
        targetEntityType,
        name: name.trim(),
        description: description.trim() || undefined,
      });
      await superadminClient.setRolePermissions(id, ids);
      onCreated(targetEntityType);
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : "";
      setError(
        isFamilyCreateRequiresReadError(err)
          ? FAMILY_CREATE_REQUIRES_READ_MESSAGE
          : msg.includes("ROLE_CODE_DUPLICATE") ? "No se pudo crear el rol. Intenta de nuevo." : "Error al crear el rol.",
      );
      setBusy(false);
    }
  }

  return (
    <Modal open onClose={onClose} busy={busy} size="md" title="Nuevo rol" titleClassName="text-lg font-bold text-flit-primary">
      <form onSubmit={handleSubmit} className="space-y-3" noValidate>
        {/* HU #13653: una sola lista «Datos del rol» → «Módulos» → «Tipos de servicio»; «Crear rol» guarda todo. */}
        <RoleEditorSections
          data={
            <div className="space-y-3">
              {/* HU #13653: sin campo «Código»; el identificador interno lo genera el servidor a partir del nombre. */}
              <div>
                <label htmlFor="role-target-type" className="text-xs font-semibold block mb-1">Tipo de entidad <span aria-hidden="true" className="text-destructive"><Icono nombre="asterisco" className="inline-block h-[0.6em] w-[0.6em] align-[0.3em]" /></span></label>
                <select
                  id="role-target-type"
                  required
                  value={targetEntityType}
                  onChange={(e) => setTargetEntityType(e.target.value as RoleTargetEntityType)}
                  className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
                >
                  <option value="COMPANY">Compañía</option>
                  <option value="TRANSIT_OFFICE">Organismo de Tránsito</option>
                </select>
              </div>
              <div>
                <label htmlFor="role-name" className="text-xs font-semibold block mb-1">Nombre <span aria-hidden="true" className="text-destructive"><Icono nombre="asterisco" className="inline-block h-[0.6em] w-[0.6em] align-[0.3em]" /></span></label>
                <input id="role-name" value={name} onChange={(e) => { setName(e.target.value); if (fieldError?.field === "name") setFieldError(null); }} placeholder="Supervisor de trámites" className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand" />
                {fieldError?.field === "name" && <span role="alert" className="mt-1 block text-xs font-semibold text-destructive">{fieldError.message}</span>}
              </div>
              <div>
                <label htmlFor="role-desc" className="text-xs font-semibold block mb-1">Descripción</label>
                <input id="role-desc" value={description} onChange={(e) => setDescription(e.target.value)} placeholder="Describe brevemente el propósito del rol" className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand" />
              </div>
            </div>
          }
          {...permissionSections(modules, modulesLoading, selected, toggle, toggleModule)}
        />
        {error && <p role="alert" className="text-xs py-2 px-3 rounded-xl font-medium" style={{ background: "var(--badge-danger-bg)", color: "var(--destructive)" }}>{error}</p>}
        <button type="submit" disabled={busy} className="w-full py-2.5 rounded-xl text-sm font-semibold text-white disabled:opacity-60" style={{ background: "var(--gradient-action)" }}>
          {busy ? "Creando…" : "Crear rol"}
        </button>
      </form>
    </Modal>
  );
}

function EditRolePermissionsModal({
  role, onClose, onSaved,
}: {
  role: RbacRole;
  onClose: () => void;
  onSaved: (permissions: RbacRoleDetail["permissions"], name: string) => void;
}) {
  const [name, setName] = useState(role.name);
  const [nameError, setNameError] = useState<string | null>(null);
  // HU #10664 — RBAC puro. HU #12964: solo los módulos del producto del rol.
  const { modules, hiddenIds, loading: modulesLoading } = useModulesCatalog(role.productCode ?? "tramites", role.targetEntityType);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [loadingCurrent, setLoadingCurrent] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    superadminClient
      .getRole(role.id)
      .then((detail) => {
        if (cancelled) return;
        setSelected(new Set(detail.permissions.map((p) => p.id)));
      })
      .catch(() => {
        if (!cancelled) setError("No se pudieron recuperar los permisos actuales de este rol.");
      })
      .finally(() => {
        if (!cancelled) setLoadingCurrent(false);
      });
    return () => {
      cancelled = true;
    };
  }, [role.id]);

  // HU #13666: «crear exige ver» — apagar «Ver» apaga también «Crear» de ese tipo de servicio.
  function toggle(id: string) {
    setSelected((prev) => toggleRolePermission(prev, id, modules));
  }

  function toggleModule(m: AccessibleModule) {
    const allSelected = m.actions.every((a) => selected.has(a.id));
    setSelected((prev) => {
      const next = new Set(prev);
      if (allSelected) m.actions.forEach((a) => next.delete(a.id));
      else m.actions.forEach((a) => next.add(a.id));
      return normalizeFamilyPairs(next, modules);
    });
  }

  // HU #12964: el servidor rechaza permisos de módulos de otro producto. Un rol anterior a la separación por producto
  // puede traer alguno; no se ve en el catálogo, así que se avisa y se quita al guardar en vez de fallar.
  const catalogIds = useMemo(() => new Set(modules.flatMap((m) => m.actions.map((a) => a.id))), [modules]);
  const foreignCount = modulesLoading ? 0 : [...selected].filter((id) => !catalogIds.has(id) && !hiddenIds.has(id)).length;
  const otCount = modulesLoading ? 0 : [...selected].filter((id) => hiddenIds.has(id)).length;

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    const ids = [...selected].filter((id) => catalogIds.has(id));
    // HU #14958: el nombre vacío gana sobre el de «mínimo un permiso» y no se envía nada.
    const trimmedName = name.trim();
    if (!role.isSystem && !trimmedName) {
      setNameError("El nombre no puede quedar vacío.");
      document.getElementById("edit-role-name")?.focus();
      return;
    }
    setNameError(null);
    // HU #10664 AC2 — un rol debe conservar acceso a al menos un permiso (mínimo uno por módulo).
    if (ids.length === 0) {
      setError("Selecciona al menos un permiso para el rol (mínimo uno por módulo).");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      // Una sola llamada: nombre (solo si cambió y el rol no es de sistema) y permisos en la misma transacción.
      const renamed = !role.isSystem && trimmedName !== role.name;
      const detail = renamed
        ? await superadminClient.setRolePermissions(role.id, ids, { name: trimmedName })
        : await superadminClient.setRolePermissions(role.id, ids);
      onSaved(detail.permissions, renamed ? trimmedName : role.name);
    } catch (err: unknown) {
      const code = (err as { body?: { code?: string } | null } | null)?.body?.code;
      if (code === "ROLE_NAME_EMPTY") setNameError("El nombre no puede quedar vacío.");
      else if (code === "ROLE_NAME_TOO_LONG") setNameError("El nombre no puede superar 100 caracteres.");
      else if (code === "ROLE_SYSTEM_RENAME_LOCKED") setError("El nombre de un rol de sistema no se puede cambiar.");
      else setError(isFamilyCreateRequiresReadError(err) ? FAMILY_CREATE_REQUIRES_READ_MESSAGE : "No se pudieron actualizar los permisos.");
      setBusy(false);
    }
  }

  return (
    <Modal open onClose={onClose} busy={busy} size="md" title="Editar rol" titleClassName="text-lg font-bold text-flit-primary">
      <form onSubmit={handleSubmit} className="space-y-3" noValidate>
        <div>
          <label htmlFor="edit-role-name" className="text-xs font-semibold block mb-1">Nombre del rol</label>
          <input
            id="edit-role-name"
            value={name}
            onChange={(e) => { setName(e.target.value); setNameError(null); }}
            maxLength={100}
            readOnly={role.isSystem}
            aria-invalid={nameError ? true : undefined}
            aria-describedby={nameError ? "edit-role-name-error" : role.isSystem ? "edit-role-name-note" : undefined}
            className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand read-only:opacity-70"
          />
          {nameError && (
            <p id="edit-role-name-error" role="alert" className="mt-1 text-xs font-semibold text-destructive">{nameError}</p>
          )}
          {role.isSystem && (
            <p id="edit-role-name-note" className="mt-1 text-xs opacity-70">El nombre de un rol de sistema no se puede cambiar.</p>
          )}
        </div>
        {loadingCurrent ? (
          <div className="py-10 text-center text-sm opacity-60">Cargando permisos actuales…</div>
        ) : (
          // HU #13653: «Módulos» → «Tipos de servicio» en una sola lista (sin tipos de servicio, solo la lista).
          <RoleEditorSections
            {...permissionSections(modules, modulesLoading, selected, toggle, toggleModule)}
          />
        )}
        {foreignCount > 0 && (
          <p role="status" className="rounded-xl border border-[var(--badge-danger-border)] px-3 py-2 text-xs">
            Este rol tiene {foreignCount === 1 ? "1 permiso" : `${foreignCount} permisos`} de módulos de otro producto. Un
            rol solo puede tener permisos de su producto, así que al guardar se {foreignCount === 1 ? "quita" : "quitan"}.
          </p>
        )}
        {otCount > 0 && (
          <p role="status" className="rounded-xl border border-[var(--badge-danger-border)] px-3 py-2 text-xs">
            Este rol tiene {otCount === 1 ? "1 permiso" : `${otCount} permisos`} del organismo de tránsito, que no
            {otCount === 1 ? " aplica" : " aplican"} a un rol de compañía. Al guardar se {otCount === 1 ? "quita" : "quitan"}.
          </p>
        )}
        {error && <p role="alert" className="text-xs py-2 px-3 rounded-xl font-medium" style={{ background: "var(--badge-danger-bg)", color: "var(--destructive)" }}>{error}</p>}
        <button
          type="submit"
          disabled={busy || loadingCurrent}
          className="w-full py-2.5 rounded-xl text-sm font-semibold text-white disabled:opacity-60"
          style={{ background: "var(--gradient-action)" }}
        >
          {busy ? "Guardando…" : "Guardar permisos"}
        </button>
      </form>
    </Modal>
  );
}

function CreateModuleModal({
  onClose,
  onCreated,
}: {
  onClose: () => void;
  onCreated: () => void;
}) {
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [sortOrder, setSortOrder] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      await superadminClient.createModule({
        code: code.trim(),
        name: name.trim(),
        description: description.trim() || undefined,
        sortOrder: sortOrder ? parseInt(sortOrder) : undefined,
      });
      onCreated();
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : "";
      if (msg.includes("MODULE_CODE_DUPLICATE")) setError("Este código ya existe.");
      else setError("No se pudo crear el módulo.");
    } finally {
      setLoading(false);
    }
  }

  return (
    <Modal open onClose={onClose} busy={loading} size="sm" title="Nuevo módulo" titleClassName="text-lg font-bold text-flit-primary">
        <form onSubmit={handleSubmit} className="space-y-3">
          <div>
            <label htmlFor="mod-code" className="text-xs font-semibold block mb-1">
              Código *
            </label>
            <input
              id="mod-code"
              required
              value={code}
              onChange={(e) => setCode(e.target.value)}
              placeholder="tramites"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
              style={{ borderColor: error?.includes("código") ? "var(--destructive)" : "var(--border)" }}
            />
            {error?.includes("código") && (
              <p className="text-[11px] mt-1" style={{ color: "var(--destructive)" }}>
                {error}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="mod-name" className="text-xs font-semibold block mb-1">
              Nombre *
            </label>
            <input
              id="mod-name"
              required
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="Trámites"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
            />
          </div>
          <div>
            <label htmlFor="mod-desc" className="text-xs font-semibold block mb-1">
              Descripción
            </label>
            <input
              id="mod-desc"
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Gestión de trámites vehiculares"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
            />
          </div>
          <div>
            <label htmlFor="mod-sort" className="text-xs font-semibold block mb-1">
              Orden (sort)
            </label>
            <input
              id="mod-sort"
              type="text"
              inputMode="numeric"
              pattern="[0-9]*"
              autoComplete="off"
              value={sortOrder}
              onChange={(e) => setSortOrder(digitsOnly(e.target.value))}
              placeholder="1"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
            />
          </div>
          {error && !error.includes("código") && (
            <p
              role="alert"
              className="text-xs px-3 py-2 rounded-xl"
              style={{ background: "var(--badge-danger-bg)", color: "var(--destructive)" }}
            >
              {error}
            </p>
          )}
          <button
            type="submit"
            disabled={loading}
            className="w-full py-2.5 rounded-xl text-sm font-semibold text-white disabled:opacity-60"
            style={{ background: "var(--gradient-action)" }}
          >
            {loading ? "Creando…" : "Crear módulo"}
          </button>
        </form>
    </Modal>
  );
}

function CreatePermissionModal({
  module,
  onClose,
  onCreated,
}: {
  module: RbacModule;
  onClose: () => void;
  onCreated: () => void;
}) {
  const [slug, setSlug] = useState("");
  const [name, setName] = useState("");
  const [action, setAction] = useState("CUSTOM");
  const [description, setDescription] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      await superadminClient.createPermission({
        moduleId: module.id,
        slug: slug.trim(),
        name: name.trim(),
        action,
        description: description.trim() || undefined,
      });
      onCreated();
    } catch (err: unknown) {
      const msg = err instanceof Error ? err.message : "";
      if (msg.includes("PERMISSION_SLUG_DUPLICATE")) setError("Este slug ya existe.");
      else if (msg.includes("MODULE_INACTIVE"))
        setError("El módulo está inactivo. Actívalo primero.");
      else setError("No se pudo crear el permiso.");
    } finally {
      setLoading(false);
    }
  }

  return (
    <Modal open onClose={onClose} busy={loading} size="sm" title="Nuevo permiso" titleClassName="text-lg font-bold text-flit-primary">
        <p className="text-xs opacity-60 mb-4">
          Módulo: <strong>{module.name}</strong> ({module.code})
        </p>
        <form onSubmit={handleSubmit} className="space-y-3">
          <div>
            <label htmlFor="perm-slug" className="text-xs font-semibold block mb-1">
              Slug *
            </label>
            <input
              id="perm-slug"
              required
              value={slug}
              onChange={(e) => setSlug(e.target.value)}
              placeholder="tramites.read"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand font-mono"
            />
          </div>
          <div>
            <label htmlFor="perm-name" className="text-xs font-semibold block mb-1">
              Nombre *
            </label>
            <input
              id="perm-name"
              required
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="Leer trámites"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
            />
          </div>
          <div>
            <label htmlFor="perm-action" className="text-xs font-semibold block mb-1">
              Acción
            </label>
            <select
              id="perm-action"
              value={action}
              onChange={(e) => setAction(e.target.value)}
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none"
            >
              {["CUSTOM", "READ", "CREATE", "UPDATE", "DELETE"].map((a) => (
                <option key={a} value={a}>
                  {a}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label htmlFor="perm-desc" className="text-xs font-semibold block mb-1">
              Descripción
            </label>
            <input
              id="perm-desc"
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Permite leer el listado de trámites"
              className="w-full text-sm px-3 py-2.5 rounded-xl border bg-transparent outline-none focus:border-flit-brand"
            />
          </div>
          {error && (
            <p
              role="alert"
              className="text-xs px-3 py-2 rounded-xl"
              style={{ background: "var(--badge-danger-bg)", color: "var(--destructive)" }}
            >
              {error}
            </p>
          )}
          <button
            type="submit"
            disabled={loading}
            className="w-full py-2.5 rounded-xl text-sm font-semibold text-white disabled:opacity-60"
            style={{ background: "var(--gradient-action)" }}
          >
            {loading ? "Creando…" : "Crear permiso"}
          </button>
        </form>
    </Modal>
  );
}
