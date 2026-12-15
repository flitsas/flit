"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { iconoComo } from "@flit/ui/iconoComo";
import { CreateButton } from "@/components/atom/CreateButton";
import { Pagination } from "@/components/atom/Pagination";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { RowActions } from "@/components/atom/RowActions";
import { SwitchToggle } from "@/components/ui/SwitchToggle";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { InviteUserModal } from "@/components/atom/modules/users/InviteUserModal";
import {
  createChildCompany,
  fetchCompanyChildren,
  inviteChildCompanyUser,
} from "@/lib/api/admin-companies";
import { getRoles, type TenantRole } from "@/lib/api/security";
import { tenantTypeLabel } from "@/lib/api/types";
import type { CompanyChildListItem, CompanyListItem } from "@/lib/api/types";
import { TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { EncabezadoFiltrable } from "@/components/atom/FiltroColumna";
import { filtrarFilas, type AccesoresFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { columnasHijas } from "./company-filter-columns";
import { BulkDeactivateChildrenDialog } from "./BulkDeactivateChildrenDialog";
import { ChildCompanyStatusDialog } from "./ChildCompanyStatusDialog";
import { CreateChildCompanyDialog } from "./CreateChildCompanyDialog";

import { formatFechaHora } from "@/lib/format/date";
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_FILA_ANCHA_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from "@/components/atom/table-styles";
const COLUMNAS = columnasHijas("Cliente");
const ACCESORES: AccesoresFiltro<CompanyChildListItem> = {
  columnas: {
    razonSocial: (c) => c.razonSocial,
    nit: (c) => c.nit,
    tipo: (c) => c.tenantType,
    estado: (c) => String(c.estadoActivo),
    vinculacion: (c) => c.fechaVinculacion,
  },
};

export interface NetworkChildrenPanelProps {
  headTenantId: string;
  headTenantType: string;
}

/** HU #12356 — panel de red para cabeza de grupo. */
export function NetworkChildrenPanel({ headTenantId, headTenantType }: NetworkChildrenPanelProps) {
  const router = useRouter();
  const [status, setStatus] = useState<UiStatus>("loading");
  const pg = usePaginacion("companies.NetworkChildrenPanel");
  // HU #13999 — filtros por columna en cliente (estándar HU #13997).
  const { setPage } = pg;
  // HU #14954 — selección múltiple de hijas activas; se limpia al cambiar página o filtro.
  const [seleccion, setSeleccion] = useState<Set<string>>(new Set());
  const [bulkOpen, setBulkOpen] = useState(false);
  const [bulkActivar, setBulkActivar] = useState(false);
  const filtros = useTablaFiltros({
    columnas: COLUMNAS,
    onCambio: () => {
      setPage(1);
      setSeleccion(new Set());
    },
  });
  const [children, setChildren] = useState<CompanyChildListItem[]>([]);
  const visibles = useMemo(
    () => filtrarFilas(children, filtros.condicionesTotales, filtros.busqueda, ACCESORES),
    [children, filtros.condicionesTotales, filtros.busqueda],
  );
  const [createOpen, setCreateOpen] = useState(false);
  const [statusTarget, setStatusTarget] = useState<CompanyChildListItem | null>(null);
  const [inviteTarget, setInviteTarget] = useState<CompanyChildListItem | null>(null);
  const [roles, setRoles] = useState<TenantRole[]>([]);
  const [rolesLoading, setRolesLoading] = useState(false);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const data = await fetchCompanyChildren(headTenantId, signal);
        if (signal?.aborted) return;
        setChildren(data);
        setStatus(data.length === 0 ? "empty" : "ready");
      } catch {
        if (!signal?.aborted) {
          setStatus("error");
        }
      }
    },
    [headTenantId],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(() => {
    if (!inviteTarget) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setRolesLoading(true);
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
        setRoles(list.filter((r) => allowed.has(r.code.toLowerCase())));
      })
      .catch(() => setRoles([]))
      .finally(() => setRolesLoading(false));
  }, [inviteTarget]);

  const handleCreated = (created: CompanyListItem) => {
    setCreateOpen(false);
    setChildren((prev) => [
      {
        id: created.id,
        nit: created.nit,
        razonSocial: created.razonSocial,
        code: created.code,
        tenantType: created.tenantType,
        estadoActivo: created.estadoActivo,
        fechaVinculacion: created.fechaCreacion,
        rowVersion: created.rowVersion,
      },
      ...prev,
    ]);
    setStatus("ready");
  };

  const paginaActual = pg.paginar(visibles);
  const todasMarcadas =
    paginaActual.length > 0 && paginaActual.every((c) => seleccion.has(c.id));
  const seleccionadas = children.filter((c) => seleccion.has(c.id));
  const activasSeleccionadas = seleccionadas.filter((c) => c.estadoActivo);
  const inactivasSeleccionadas = seleccionadas.filter((c) => !c.estadoActivo);

  const toggleUna = (id: string) =>
    setSeleccion((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  const toggleTodas = () =>
    setSeleccion(todasMarcadas ? new Set() : new Set(paginaActual.map((c) => c.id)));

  const handleBulkConfirmed = (updated: CompanyListItem[]) => {
    const porId = new Map(updated.map((u) => [u.id, u]));
    setChildren((prev) =>
      prev.map((c) => {
        const u = porId.get(c.id);
        return u ? { ...c, estadoActivo: u.estadoActivo, rowVersion: u.rowVersion } : c;
      }),
    );
    setSeleccion(new Set());
    setBulkOpen(false);
  };

  const handleStatusConfirmed = (updated: CompanyChildListItem) => {
    setChildren((prev) => prev.map((c) => (c.id === updated.id ? updated : c)));
    setStatusTarget(null);
  };

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="text-lg font-bold">Red de clientes</h1>
          <p className="text-xs opacity-70">
            Administra los clientes hijos de tu cabeza de grupo. No incluye vincular clientes
            existentes (solo el SuperAdmin puede hacerlo).
          </p>
        </div>
        <CreateButton
          label="Agregar cliente a la red"
          icon={iconoComo("persona")}
          onClick={() => setCreateOpen(true)}
        />
      </div>

      {status === "loading" ? (
        <CarLoaderModal label="Cargando tu red de clientes…" />
      ) : (
        <UiStateBoundary
          status={status}
          onRetry={() => void load()}
          emptyMessage="Aún no tienes clientes en tu red. Crea el primero."
          emptyCta={
            <button
              type="button"
              onClick={() => setCreateOpen(true)}
              className="mt-3 rounded-xl px-4 py-2 text-xs font-semibold text-white"
              style={{
                background:
                  "var(--gradient-action)",
              }}
            >
              Agregar cliente a la red
            </button>
          }
          errorMessage="No se pudo cargar tu red de clientes."
          skeletonRows={4}
        >
          {(
            <div className={TABLA_TARJETA_CLS}>
              <div
                className="flex flex-wrap items-center justify-between gap-2 px-4 py-2 text-xs"
                role="status"
              >
                <span className="font-semibold">
                  {seleccionadas.length} {seleccionadas.length === 1 ? "hija seleccionada" : "hijas seleccionadas"}
                </span>
                <span className="flex gap-2">
                  <button
                    type="button"
                    onClick={() => setSeleccion(new Set())}
                    disabled={seleccionadas.length === 0}
                    className="rounded-xl border px-3 py-1.5 text-xs font-medium disabled:opacity-60"
                  >
                    Quitar selección
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      setBulkActivar(false);
                      setBulkOpen(true);
                    }}
                    disabled={activasSeleccionadas.length === 0}
                    className="rounded-xl px-3 py-1.5 text-xs font-semibold disabled:opacity-60"
                    style={{ background: "var(--destructive)", color: "var(--destructive-foreground)" }}
                  >
                    Desactivar seleccionadas
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      setBulkActivar(true);
                      setBulkOpen(true);
                    }}
                    disabled={inactivasSeleccionadas.length === 0}
                    className="rounded-xl px-3 py-1.5 text-xs font-semibold text-white disabled:opacity-60"
                    style={{ background: "var(--gradient-action)" }}
                  >
                    Activar seleccionadas
                  </button>
                </span>
              </div>
              <div className="overflow-x-auto">
                {/* Bug #13055 — tabla homologada con el modelo de trámites */}
                <table
                  aria-label="Red de clientes"
                  className={`min-w-[720px] text-xs ${TABLA_MOVIL_TABLE_CLS}`}
                  style={{ width: "100%", borderCollapse: "separate", borderSpacing: "0 8px" }}
                >
                  <thead className={TABLA_MOVIL_THEAD_CLS}>
                    <tr>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS} rounded-l-xl w-10`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <input
                          type="checkbox"
                          aria-label="Seleccionar todas las hijas de esta página"
                          className="h-4 w-4 accent-flit-brand"
                          checked={todasMarcadas}
                          disabled={paginaActual.length === 0}
                          onChange={toggleTodas}
                        />
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="razonSocial">
                          Cliente
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="nit">
                          NIT
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="tipo">
                          Tipo
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="estado">
                          Estado
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="vinculacion">
                          Vinculación
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS} rounded-r-xl text-right`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        Acciones
                      </th>
                    </tr>
                  </thead>
                  <tbody className={TABLA_MOVIL_TBODY_CLS}>
                    {visibles.length === 0 && filtros.hayFiltros ? (
                      <tr className={TABLA_MOVIL_FILA_ANCHA_CLS}>
                        <td colSpan={7} className={TABLA_MOVIL_FILA_ANCHA_CLS}>
                          <TablaFiltrosVacio onLimpiar={filtros.limpiar} />
                        </td>
                      </tr>
                    ) : null}
                    {paginaActual.map((child) => (
                      <tr
                        key={child.id}
                        className={`bg-card ${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`}
                      >
                        <td
                          data-label="Seleccionar"
                          className={`rounded-l-xl border-y border-l px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`}
                          style={{ borderColor: "var(--border)" }}
                        >
                          <input
                            type="checkbox"
                            aria-label={`Seleccionar ${child.razonSocial}`}
                            className="h-4 w-4 accent-flit-brand"
                            checked={seleccion.has(child.id)}
                            onChange={() => toggleUna(child.id)}
                          />
                        </td>
                        <td
                          data-label="Cliente"
                          className={`border-y px-4 py-3 font-semibold ${TABLA_MOVIL_CELL_CLS} ${TABLA_MOVIL_CELL_TITULO_CLS}`}
                          style={{ borderColor: "var(--border)" }}
                        >
                          {child.razonSocial}
                        </td>
                        <td
                          data-label="NIT"
                          className={`border-y px-4 py-3 font-mono ${TABLA_MOVIL_CELL_CLS}`}
                          style={{ borderColor: "var(--border)" }}
                        >
                          {child.nit}
                        </td>
                        <td data-label="Tipo" className={`border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`} style={{ borderColor: "var(--border)" }}>
                          {tenantTypeLabel(child.tenantType)}
                        </td>
                        <td data-label="Estado" className={`border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`} style={{ borderColor: "var(--border)" }}>
                          {child.estadoActivo ? (
                            <StatusBadge label="Activo" tone="success" />
                          ) : (
                            <StatusBadge label="Inactivo" tone="danger" />
                          )}
                        </td>
                        <td
                          data-label="Vinculación"
                          className={`border-y px-4 py-3 opacity-70 ${TABLA_MOVIL_CELL_CLS}`}
                          style={{ borderColor: "var(--border)" }}
                        >
                          {formatDate(child.fechaVinculacion)}
                        </td>
                        <td
                          data-label="Acciones"
                          className={`rounded-r-xl border-y border-r px-4 py-3 text-right ${TABLA_MOVIL_CELL_CLS}`}
                          style={{ borderColor: "var(--border)" }}
                        >
                          <div className="flex items-center justify-end gap-1">
                            <RowActions
                              actions={[
                                {
                                  icon: iconoComo("correo"),
                                  label: `Invitar usuario a ${child.razonSocial}`,
                                  tone: "primary",
                                  onClick: () => setInviteTarget(child),
                                },
                              ]}
                            />
                            <SwitchToggle
                              checked={child.estadoActivo}
                              onChange={() => setStatusTarget(child)}
                              label={`${child.estadoActivo ? "Desactivar" : "Activar"} ${child.razonSocial}`}
                            />
                            <RowActions
                              actions={[
                                {
                                  icon: iconoComo("ajustes"),
                                  label: `Abrir configuración de ${child.razonSocial}`,
                                  tone: "primary",
                                  onClick: () =>
                                    router.push(
                                      `/admin/companies/${child.id}?networkHead=${headTenantId}`,
                                    ),
                                },
                              ]}
                            />
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {/* Bug #13055 — paginación en cliente con filas por página, como el listado de trámites */}
              {visibles.length > 0 && (
                <Pagination
                  page={pg.page}
                  pageSize={pg.pageSize}
                  totalCount={visibles.length}
                  onPageChange={(p) => {
                    setSeleccion(new Set());
                    pg.setPage(p);
                  }}
                  onPageSizeChange={(n) => {
                    setSeleccion(new Set());
                    pg.setPageSize(n);
                  }}
                  noun="clientes"
                />
              )}
            </div>
          )}
        </UiStateBoundary>
      )}

      <CreateChildCompanyDialog
        open={createOpen}
        headTenantId={headTenantId}
        headTenantType={headTenantType}
        onClose={() => setCreateOpen(false)}
        onCreate={createChildCompany}
        onCreated={handleCreated}
      />

      {statusTarget && (
        <ChildCompanyStatusDialog
          headTenantId={headTenantId}
          child={statusTarget}
          onClose={() => setStatusTarget(null)}
          onConfirmed={handleStatusConfirmed}
        />
      )}

      {bulkOpen && (bulkActivar ? inactivasSeleccionadas : activasSeleccionadas).length > 0 && (
        <BulkDeactivateChildrenDialog
          headTenantId={headTenantId}
          selected={bulkActivar ? inactivasSeleccionadas : activasSeleccionadas}
          activar={bulkActivar}
          onClose={() => setBulkOpen(false)}
          onConfirmed={handleBulkConfirmed}
        />
      )}

      {inviteTarget && (
        <InviteUserModal
          onClose={() => setInviteTarget(null)}
          onSuccess={() => setInviteTarget(null)}
          isSuperAdmin={false}
          roles={roles}
          rolesLoading={rolesLoading}
          fixedTarget={{
            tenantId: inviteTarget.id,
            profile: "GESTOR",
            name: inviteTarget.razonSocial,
          }}
          submitInvitation={({ email, fullName, roleIds }) =>
            inviteChildCompanyUser(headTenantId, inviteTarget.id, { email, fullName, roleIds })
          }
        />
      )}
    </div>
  );
}

function formatDate(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) return iso;
  return formatFechaHora(parsed);
}
