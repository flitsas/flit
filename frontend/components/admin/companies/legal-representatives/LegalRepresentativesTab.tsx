"use client";

import { useCallback, useEffect, useMemo, useState, type ComponentType } from "react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { Modal } from "@/components/atom/Modal";
import { Pagination } from "@/components/atom/Pagination";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { RowActions } from "@/components/atom/RowActions";
import { EncabezadoFiltrable } from "@/components/atom/FiltroColumna";
import { SearchInput } from "@/components/atom/SearchInput";
import { FilaVaciaFiltros } from "@/components/atom/FilaVaciaFiltros";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from "@/components/atom/table-styles";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { IDENTITY_MODULE_HREF } from "@/lib/admin/identity-vigencia";
import {
  createLegalRepresentative,
  deleteLegalRepresentative,
  fetchAssignableProcedureTypes,
  fetchLegalRepresentatives,
  updateLegalRepresentative,
  SIGNAL_SIN_FIRMA_NI_IDENTIDAD,
  type AssignableProcedureType,
  type LegalRepresentativeInput,
  type LegalRepresentativeItem,
  type LegalRepresentativeSaved,
} from "@/lib/api/admin-legal-representatives";
import { LegalRepresentativesFormPanel, type PanelMode } from "./LegalRepresentativesFormPanel";
import {
  formatDocumentNumber,
  fullName,
  procedureTypeLabels,
  signatureStatus,
} from "./legalRepresentativesDisplay";
import {
  RL_COLOR,
  rlDangerCtaClass,
  rlDangerCtaStyle,
  rlPrimaryCtaClass,
  rlPrimaryCtaStyle,
} from "./rl-flit-styles";

const LOAD_PAGE_SIZE = 100;
const MAX_PAGES = 50;

/** Valores de la columna «Firma / Identidad»: exactamente los dos estados que pinta la celda. */
const FIRMA_CON = "con";
const FIRMA_SIN = "sin";
const firmaDe = (i: LegalRepresentativeItem) => (i.hasSignatureOrIdentity ? FIRMA_CON : FIRMA_SIN);

/** Minúsculas, sin tildes, puntos, guiones ni espacios: «1.098-765» coincide con «1098765». */
const normaliza = (v: string) =>
  v
    .toLowerCase()
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .replace(/[\s.\-]/g, "");

/**
 * Directorio de representantes legales.
 * Acciones por fila (iconos lineales FLIT): Editar, Empresas, Eliminar.
 * Bug #13055 — tabla homologada con la de Trámites (table-styles, RowActions, Pagination y el loader
 * del carrito), sin tarjeta blanca envolvente.
 * La ficha completa (modo view) queda disponible en código pero sin entrada en el grid.
 */
export function LegalRepresentativesTab({
  tenantId,
  networkHeadId,
}: {
  tenantId: string;
  networkHeadId?: string | null;
}) {
  const { show } = useToast();
  // Bug #13055 — filas por página elegibles. El directorio de una compañía es corto: se carga completo
  // (páginas de 100 contra la misma API) y se busca y pagina en cliente, de modo que el resumen y la
  // búsqueda cubren a TODOS los representantes y no solo la página visible.
  const { page, pageSize, setPage, setPageSize, paginar } = usePaginacion(
    "legal-representatives.LegalRepresentativesTab",
  );
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState<UiStatus>("loading");
  const [items, setItems] = useState<LegalRepresentativeItem[]>([]);
  // Total que informa el API: si supera lo cargado (tope MAX_PAGES) se avisa en lugar de truncar en silencio.
  const [totalReported, setTotalReported] = useState(0);
  const [procedureTypes, setProcedureTypes] = useState<AssignableProcedureType[]>([]);

  // HU #14001 — filtro desplegable por columna, ADEMÁS del buscador de siempre (se combinan con AND).
  // El directorio está completo en memoria.
  const columnasFiltro = useMemo<ColumnaFiltro[]>(
    () => [
      { id: "representante", label: "Representante", tipo: "texto" },
      { id: "documento", label: "Documento", tipo: "texto" },
      {
        id: "tramites",
        label: "Trámites",
        tipo: "seleccion",
        opciones: procedureTypes.map((t) => ({ value: t.id, label: t.name || t.code })),
      },
      {
        id: "firma",
        label: "Firma / Identidad",
        tipo: "seleccion",
        opciones: [
          { value: FIRMA_CON, label: signatureStatus(true).label },
          { value: FIRMA_SIN, label: signatureStatus(false).label },
        ],
      },
    ],
    [procedureTypes],
  );
  const filtros = useTablaFiltros({ columnas: columnasFiltro, onCambio: () => setPage(1) });

  const [panelOpen, setPanelOpen] = useState(false);
  const [panelMode, setPanelMode] = useState<PanelMode>("create");
  const [panelRepresentativeId, setPanelRepresentativeId] = useState<string | null>(null);

  const [toDelete, setToDelete] = useState<LegalRepresentativeItem | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [pendingSignatureId, setPendingSignatureId] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const all: LegalRepresentativeItem[] = [];
        let reported = 0;
        for (let p = 1; p <= MAX_PAGES; p++) {
          const result = await fetchLegalRepresentatives(
            tenantId,
            p,
            LOAD_PAGE_SIZE,
            signal,
            networkHeadId,
          );
          if (signal?.aborted) return;
          reported = result.totalCount;
          all.push(...result.data);
          if (result.data.length === 0 || all.length >= result.totalCount) break;
        }
        setItems(all);
        setTotalReported(reported);
        setStatus(all.length === 0 ? "empty" : "ready");
      } catch {
        if (!signal?.aborted) setStatus("error");
      }
    },
    [tenantId, networkHeadId],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API con AbortController
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(() => {
    const controller = new AbortController();
    fetchAssignableProcedureTypes(tenantId, controller.signal, networkHeadId)
      .then((types) => {
        if (!controller.signal.aborted) setProcedureTypes(types);
      })
      .catch(() => {
        /* el aviso de "sin tipos habilitados" cubre el caso */
      });
    return () => controller.abort();
  }, [tenantId, networkHeadId]);

  const openCreate = () => {
    setPanelMode("create");
    setPanelRepresentativeId(null);
    setPanelOpen(true);
  };

  const openEdit = (item: LegalRepresentativeItem) => {
    setPanelMode("edit");
    setPanelRepresentativeId(item.id);
    setPanelOpen(true);
  };

  const openCompanies = (item: LegalRepresentativeItem) => {
    setPanelMode("companies");
    setPanelRepresentativeId(item.id);
    setPanelOpen(true);
  };

  const handleSwitchToEdit = () => {
    setPanelMode("edit");
  };

  const handleSwitchToCompanies = () => {
    setPanelMode("companies");
  };

  const closePanel = () => {
    setPanelOpen(false);
    setPanelRepresentativeId(null);
  };

  const handleSubmit = (input: LegalRepresentativeInput): Promise<LegalRepresentativeSaved> =>
    panelMode === "create" || !panelRepresentativeId
      ? createLegalRepresentative(tenantId, input, networkHeadId)
      : updateLegalRepresentative(tenantId, panelRepresentativeId, input, networkHeadId);

  const handleSaved = (saved: LegalRepresentativeSaved) => {
    const wasCreate = panelMode === "create";
    setPendingSignatureId(saved.signals.includes(SIGNAL_SIN_FIRMA_NI_IDENTIDAD) ? saved.id : null);
    void load();

    if (wasCreate) {
      show(
        "Representante registrado. Usa el ícono de empresas (el edificio) de su fila para asociar NITs y escrituras.",
        "success",
      );
      closePanel();
    } else if (panelMode === "companies") {
      show("Empresas actualizadas.", "success");
      closePanel();
    } else {
      show("Representante actualizado.", "success");
      closePanel();
    }
  };

  const confirmDelete = async () => {
    if (!toDelete) return;
    setDeleting(true);
    try {
      await deleteLegalRepresentative(tenantId, toDelete.id, networkHeadId);
      show(`Representante ${fullName(toDelete)} eliminado.`, "success");
      if (pendingSignatureId === toDelete.id) setPendingSignatureId(null);
      setToDelete(null);
      await load();
    } catch {
      show("No se pudo eliminar el representante.", "error");
    } finally {
      setDeleting(false);
    }
  };

  const filtered = useMemo(() => {
    const q = normaliza(search.trim());
    const base = q
      ? items.filter(
          (i) => normaliza(fullName(i)).includes(q) || normaliza(i.documentNumber).includes(q),
        )
      : items;
    return filtrarFilas(base, filtros.condicionesTotales, "", {
      columnas: {
        representante: (i) => fullName(i),
        documento: (i) => `${i.documentType} ${i.documentNumber}`,
        tramites: (i) => i.procedureTypeIds,
        firma: firmaDe,
      },
    });
  }, [items, search, filtros.condicionesTotales]);
  const sinFirma = items.filter((i) => !i.hasSignatureOrIdentity).length;

  const pendingItem = pendingSignatureId
    ? (items.find((i) => i.id === pendingSignatureId) ?? null)
    : null;

  const emptyCta = (
    <button
      type="button"
      onClick={openCreate}
      className={rlPrimaryCtaClass}
      style={rlPrimaryCtaStyle}
    >
      Registrar primer representante
    </button>
  );

  return (
    <div className="space-y-4">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <p className="max-w-xl text-xs" style={{ color: RL_COLOR.secondary }}>
          Gestiona los representantes legales de las compañías que la gestora representa, con sus
          datos, los tipos de trámite que pueden firmar y su estado de firma o validación de
          identidad.
        </p>
        <button
          type="button"
          className={`w-full sm:w-auto sm:shrink-0 ${rlPrimaryCtaClass}`}
          style={rlPrimaryCtaStyle}
          onClick={openCreate}
        >
          Nuevo representante
        </button>
      </div>

      {pendingItem && (
        <div
          role="status"
          className="flex flex-col gap-3 rounded-xl border px-4 py-3 sm:flex-row sm:items-center sm:justify-between"
          style={{
            borderColor: RL_COLOR.pending,
            background: RL_COLOR.pendingBg,
          }}
        >
          <p className="text-xs font-medium" style={{ color: RL_COLOR.pendingText }}>
            <strong>{fullName(pendingItem)}</strong> quedó guardado sin firma ni validación de
            identidad vigente. Valida su identidad desde el módulo Identidad o vincula una firma
            para que pueda firmar sus trámites.
          </p>
          <div className="flex shrink-0 gap-2">
            <a href={IDENTITY_MODULE_HREF} className={rlPrimaryCtaClass} style={rlPrimaryCtaStyle}>
              <Icono nombre="correo" className="h-3.5 w-3.5" />
              Ir al módulo Identidad
            </a>
            <SignatureAction
              icon={iconoComo("candado")}
              label="Asociar firma"
              onClick={() => openEdit(pendingItem)}
            />
          </div>
        </div>
      )}

      {status === "loading" ? (
        <CarLoaderModal label="Cargando representantes legales…" />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage="Esta compañía aún no tiene representantes legales registrados."
          emptyCta={emptyCta}
          errorMessage="No se pudieron cargar los representantes legales."
          onRetry={() => void load()}
          skeletonRows={4}
        >
          <div className="flex flex-col gap-3">
            <div className="flex flex-wrap items-center gap-3">
              <SearchInput
                value={search}
                onChange={(v) => {
                  setSearch(v);
                  setPage(1);
                }}
                label="Buscar representantes"
                placeholder="Buscar por nombre o documento…"
                className="max-w-md flex-1"
              />
              <p
                className="text-xs"
                style={{ color: RL_COLOR.secondary }}
                data-testid="representantes-resumen"
              >
                {items.length} {items.length === 1 ? "representante" : "representantes"}
                {sinFirma > 0 ? ` · ${sinFirma} sin firma ni identidad` : ""}
              </p>
              {totalReported > items.length && (
                <p
                  className="text-xs font-semibold text-[var(--badge-warning-fg)]"
                  role="status"
                  data-testid="representantes-truncado"
                >
                  Solo se cargaron {items.length} de {totalReported} representantes: la búsqueda y
                  el resumen no cubren el resto.
                </p>
              )}
            </div>

            {
              <div className={TABLA_TARJETA_CLS}>
                <div className="overflow-x-auto">
                  <table
                    className={`min-w-[820px] text-xs ${TABLA_MOVIL_TABLE_CLS}`}
                    style={{ width: "100%", borderCollapse: "separate", borderSpacing: "0 8px" }}
                  >
                    <caption className="sr-only">Representantes legales de la compañía</caption>
                    <thead className={TABLA_MOVIL_THEAD_CLS}>
                      <tr>
                        <th
                          scope="col"
                          className={`${TABLA_HEADER_CELL_CLS} rounded-l-xl`}
                          style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                        >
                          <EncabezadoFiltrable filtros={filtros} columnaId="representante">
                            Representante
                          </EncabezadoFiltrable>
                        </th>
                        <th
                          scope="col"
                          className={`${TABLA_HEADER_CELL_CLS}`}
                          style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                        >
                          <EncabezadoFiltrable filtros={filtros} columnaId="documento">
                            Documento
                          </EncabezadoFiltrable>
                        </th>
                        <th
                          scope="col"
                          className={`${TABLA_HEADER_CELL_CLS}`}
                          style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                        >
                          <EncabezadoFiltrable filtros={filtros} columnaId="tramites">
                            Trámites
                          </EncabezadoFiltrable>
                        </th>
                        <th
                          scope="col"
                          className={`${TABLA_HEADER_CELL_CLS}`}
                          style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                        >
                          <EncabezadoFiltrable filtros={filtros} columnaId="firma">
                            Firma / Identidad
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
                      {filtered.length === 0 ? (
                        <FilaVaciaFiltros
                          columnas={5}
                          mensaje="Ningún representante coincide con la búsqueda ni los filtros"
                          onLimpiar={() => {
                            filtros.limpiar();
                            setSearch("");
                          }}
                        />
                      ) : null}
                      {paginar(filtered).map((item) => {
                        const st = signatureStatus(item.hasSignatureOrIdentity);
                        const tramites = procedureTypeLabels(item.procedureTypeIds, procedureTypes);
                        return (
                          <tr
                            key={item.id}
                            className={`bg-card ${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`}
                          >
                            <td
                              data-label="Representante"
                              className={`rounded-l-xl border-y border-l px-4 py-3 font-semibold ${TABLA_MOVIL_CELL_CLS} ${TABLA_MOVIL_CELL_TITULO_CLS}`}
                              style={{ borderColor: RL_COLOR.border, color: RL_COLOR.navy }}
                            >
                              {fullName(item)}
                            </td>
                            <td
                              data-label="Documento"
                              className={`border-y px-4 py-3 font-mono ${TABLA_MOVIL_CELL_CLS}`}
                              style={{ borderColor: RL_COLOR.border }}
                            >
                              {item.documentType} {formatDocumentNumber(item.documentNumber)}
                            </td>
                            <td
                              data-label="Trámites"
                              className={`border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`}
                              style={{ borderColor: RL_COLOR.border }}
                            >
                              <div className="flex flex-wrap gap-1">
                                {tramites.length === 0 ? (
                                  <span style={{ color: RL_COLOR.muted }}>—</span>
                                ) : (
                                  tramites.map((t, i) => (
                                    <StatusBadge key={`${item.id}-${i}`} tone="info" label={t} />
                                  ))
                                )}
                              </div>
                            </td>
                            <td
                              data-label="Firma / Identidad"
                              className={`border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`}
                              style={{ borderColor: RL_COLOR.border }}
                            >
                              <StatusBadge
                                tone={st.tone}
                                ariaLabel={`Estado: ${st.label}`}
                                label={
                                  <span className="inline-flex items-center gap-1">
                                    {item.hasSignatureOrIdentity ? (
                                      <Icono nombre="check" className="h-3.5 w-3.5 shrink-0" />
                                    ) : (
                                      <Icono nombre="alerta" className="h-3.5 w-3.5 shrink-0" />
                                    )}
                                    {st.label}
                                  </span>
                                }
                              />
                            </td>
                            <td
                              data-label="Acciones"
                              className={`rounded-r-xl border-y border-r px-4 py-3 text-right ${TABLA_MOVIL_CELL_CLS}`}
                              style={{ borderColor: RL_COLOR.border }}
                            >
                              <RowActions
                                actions={[
                                  {
                                    icon: iconoComo("lapiz"),
                                    label: `Editar persona y firma de ${fullName(item)}`,
                                    onClick: () => openEdit(item),
                                    tone: "primary",
                                  },
                                  {
                                    icon: iconoComo("empresas"),
                                    label: `Asociar empresas de ${fullName(item)}`,
                                    onClick: () => openCompanies(item),
                                  },
                                  {
                                    icon: iconoComo("papelera"),
                                    label: `Eliminar ${fullName(item)}`,
                                    onClick: () => setToDelete(item),
                                    tone: "danger",
                                  },
                                ]}
                              />
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>

                {filtered.length > 0 ? (
                  <Pagination
                    page={page}
                    pageSize={pageSize}
                    totalCount={filtered.length}
                    onPageChange={setPage}
                    onPageSizeChange={setPageSize}
                    noun="representantes"
                  />
                ) : null}
              </div>
            }
          </div>
        </UiStateBoundary>
      )}

      <LegalRepresentativesFormPanel
        open={panelOpen}
        mode={panelMode}
        tenantId={tenantId}
        networkHeadId={networkHeadId}
        representativeId={panelRepresentativeId}
        procedureTypes={procedureTypes}
        onClose={closePanel}
        onSubmit={handleSubmit}
        onSaved={handleSaved}
        onError={(msg) => show(msg, "error")}
        onSwitchToEdit={handleSwitchToEdit}
        onSwitchToCompanies={handleSwitchToCompanies}
      />

      {toDelete && (
        <Modal
          open
          onClose={() => setToDelete(null)}
          busy={deleting}
          size="sm"
          icono="alerta"
          iconBg={RL_COLOR.danger}
          title="Eliminar representante"
        >
          <p className="mt-2 text-sm" style={{ color: RL_COLOR.secondary }}>
            Vas a eliminar a <strong>{fullName(toDelete)}</strong> del directorio. No aparecerá en
            esta pantalla ni se precargará en trámites nuevos. Los trámites ya radicados conservan
            la relación.
          </p>
          <div className="mt-5 flex gap-3">
            <button
              type="button"
              onClick={() => setToDelete(null)}
              disabled={deleting}
              className="flex-1 rounded-xl border py-2.5 text-sm font-medium disabled:opacity-60"
              style={{ borderColor: RL_COLOR.border, color: RL_COLOR.navy }}
            >
              Cancelar
            </button>
            <button
              type="button"
              onClick={() => void confirmDelete()}
              disabled={deleting}
              className={`flex-1 ${rlDangerCtaClass}`}
              style={rlDangerCtaStyle}
            >
              {deleting && <Icono nombre="girador" className="h-4 w-4 animate-spin" />}
              Eliminar
            </button>
          </div>
        </Modal>
      )}
    </div>
  );
}

function SignatureAction({
  icon: Icon,
  label,
  busy = false,
  onClick,
}: {
  icon: ComponentType<{ className?: string }>;
  label: string;
  busy?: boolean;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={busy}
      className={rlPrimaryCtaClass}
      style={rlPrimaryCtaStyle}
    >
      {busy ? <Icono nombre="girador" className="h-3.5 w-3.5 animate-spin" /> : <Icon className="h-3.5 w-3.5" />}
      {label}
    </button>
  );
}
