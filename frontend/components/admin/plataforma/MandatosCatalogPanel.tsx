"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { Modal } from "@/components/atom/Modal";
import { SectionTabs } from "@/components/atom/SectionTabs";
import { ActionsMenu } from "@/components/atom/ActionsMenu";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  MandatoOtConfigForm,
  type MandatoOtConfigPanelMode,
} from "@/components/admin/plataforma/MandatoOtConfigForm";
import { MandatoFormatoEditor } from "@/components/admin/plataforma/MandatoFormatoEditor";
import { MandatosFormatosTable } from "@/components/admin/plataforma/MandatosFormatosTable";
import { MandatoSimuladorPanel } from "@/components/admin/plataforma/MandatoSimuladorPanel";
import {
  deleteMandateOtConfig,
  fetchMandatoTemplatePreview,
  listMandateOtConfigs,
  resetMandatoFormatTemplate,
  type MandateOtConfigView,
} from "@/lib/api/admin-plataforma-mandatos";
import { ApiError } from "@/lib/api/types";
import { openPdfBlobInNewTab } from "@/lib/documents/open-document-tab";
import { useMandatoFormatos } from "@/hooks/useMandatoFormatos";
import type { MandatoFormatView } from "@/lib/api/admin-plataforma-mandatos";
import {
  mandatoFormatName,
  resumenTiposPorCompania,
} from "@/lib/plataforma/mandato-templates";
import { useToast } from "@/components/admin/Toast";
import { FlitMandatarioPanel } from "@/components/admin/plataforma/flit-mandatario/FlitMandatarioPanel";
import { usePermissions } from "@/hooks/usePermissions";

/**
 * Configurador SuperAdmin — plantillas + config por OT (Plataforma → Mandatos).
 */
export function MandatosCatalogPanel() {
  const router = useRouter();
  const [seccion, setSeccion] = useState<"formatos" | "organismos" | "simulador" | "flit">("formatos");
  const { isSuperAdmin } = usePermissions();
  // La pestaña de FLIT consulta al abrirla por primera vez, no al entrar a la pantalla.
  const [flitVisitada, setFlitVisitada] = useState(false);
  const { show: showToast } = useToast();
  const formatos = useMandatoFormatos();
  const [search, setSearch] = useState("");
  // Bug #13055 — tabla homologada con el modelo de trámites: filas por página elegibles.
  const pg = usePaginacion("plataforma.MandatosCatalogPanel");
  const [rows, setRows] = useState<MandateOtConfigView[]>([]);
  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading");
  const [previewing, setPreviewing] = useState<string | null>(null);
  // HU #13175 — formato abierto en el editor (nombre, tipo y plantilla).
  const [editingFormat, setEditingFormat] = useState<string | null>(null);
  const [actingId, setActingId] = useState<string | null>(null);
  // HU #13153 — confirmación detallada antes de restablecer.
  const [resetTarget, setResetTarget] = useState<MandateOtConfigView | null>(null);
  // Formato cuya redacción de fábrica se va a restablecer (pestaña «Formatos de contrato»).
  const [resetFormat, setResetFormat] = useState<MandatoFormatView | null>(null);
  const [resettingFormat, setResettingFormat] = useState(false);
  const [editing, setEditing] = useState<{
    office: MandateOtConfigView;
    mode: MandatoOtConfigPanelMode;
  } | null>(null);

  const load = useCallback(async () => {
    setStatus("loading");
    try {
      const items = await listMandateOtConfigs();
      setRows(items);
      setStatus("ready");
    } catch {
      setStatus("error");
    }
  }, []);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API
    void load();
  }, [load]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return rows;
    return rows.filter(
      (row) =>
        row.code.toLowerCase().includes(q) ||
        row.name.toLowerCase().includes(q) ||
        row.templateCode.toLowerCase().includes(q) ||
        mandatoFormatName(formatos.formatos, row.templateCode).toLowerCase().includes(q),
    );
  }, [rows, search, formatos.formatos]);

  const pageRows = pg.paginar(filtered);

  const handlePreviewTemplate = async (code: string) => {
    setPreviewing(code);
    try {
      await openPdfBlobInNewTab(() => fetchMandatoTemplatePreview(code));
    } catch {
      showToast(
        "No se pudo abrir el mandato. Verifica la sesión SuperAdmin e inténtalo de nuevo.",
        "error",
      );
    } finally {
      setPreviewing(null);
    }
  };

  const handleReset = async (row: MandateOtConfigView) => {
    if (!row.hasExplicitConfig) return;
    setActingId(row.officeId);
    try {
      await deleteMandateOtConfig(row.officeId);
      setResetTarget(null);
      await load();
      showToast(`Se restableció el default implícito (genérico) para ${row.name}.`, "success");
    } catch {
      setResetTarget(null);
      showToast("No se pudo restablecer la configuración.", "error");
    } finally {
      setActingId(null);
    }
  };

  const handleResetFormat = async (formato: MandatoFormatView) => {
    setResettingFormat(true);
    try {
      const { format } = await resetMandatoFormatTemplate(formato.code, formato.rowVersion);
      setResetFormat(null);
      formatos.reload();
      showToast(`«${format.name}» volvió a la redacción de fábrica.`, "success");
    } catch (err) {
      setResetFormat(null);
      formatos.reload();
      showToast(
        err instanceof ApiError && err.status === 409
          ? `Alguien cambió «${formato.name}» mientras tanto. Revisa la lista e inténtalo de nuevo.`
          : `No se pudo restablecer «${formato.name}». Inténtalo de nuevo.`,
        "error",
      );
    } finally {
      setResettingFormat(false);
    }
  };

  const columns: DataTableColumn<MandateOtConfigView>[] = [
    {
      key: "office",
      header: "Organismo",
      render: (row) => (
        <div className="flex flex-col gap-0.5">
          <span className="font-semibold text-foreground">{row.name}</span>
          <span className="font-mono text-[11px] text-muted-foreground">{row.code}</span>
        </div>
      ),
    },
    {
      key: "template",
      header: "Plantilla",
      render: (row) => (
        <div className="flex flex-col gap-0.5">
          <span className="text-sm font-medium text-foreground">
            {row.hasCustomTemplate ? "Propia" : mandatoFormatName(formatos.formatos, row.templateCode)}
          </span>
          {!row.hasCustomTemplate ? (
            <span className="font-mono text-[11px] text-muted-foreground">
              {row.templateCode}
            </span>
          ) : null}
        </div>
      ),
    },
    {
      key: "tipo",
      header: "Tipos por compañía",
      render: (row) => (
        <span
          className="text-sm text-foreground"
          data-testid={`mandato-tipos-${row.officeId}`}
        >
          {resumenTiposPorCompania(row.explicitPersonaJuridica, row.explicitMandatoAbierto)}
        </span>
      ),
    },
    {
      key: "origen",
      header: "Origen",
      render: (row) => (
        <StatusBadge
          label={row.hasExplicitConfig ? "Config OT" : "Default"}
          tone={row.hasExplicitConfig ? "success" : "neutral"}
        />
      ),
    },
    {
      key: "actions",
      header: "Acciones",
      align: "right",
      render: (row) => (
        <ActionsMenu
          ariaLabel={`Acciones de mandato para ${row.name}`}
          items={[
            {
              key: "mandato",
              label: "Configuración del mandato",
              icon: iconoComo("documento"),
              onSelect: () => setEditing({ office: row, mode: "mandato" }),
              disabled: actingId !== null || previewing !== null,
              disabledReason: "Hay otra acción en curso.",
            },
            {
              key: "mandatario",
              label: "Configuración del mandatario",
              icon: iconoComo("usuarios"),
              onSelect: () => setEditing({ office: row, mode: "mandatario" }),
              disabled: actingId !== null || previewing !== null,
              disabledReason: "Hay otra acción en curso.",
            },
            {
              key: "personas",
              label: "Mandatarios del organismo",
              icon: iconoComo("persona"),
              onSelect: () => router.push(`/admin/transit-offices/${row.officeId}/mandatos`),
            },
            ...(row.hasExplicitConfig
              ? [
                  {
                    key: "default",
                    label: "Restablecer default",
                    icon: iconoComo("reintento"),
                    onSelect: () => setResetTarget(row),
                    disabled: actingId !== null,
                    disabledReason: "Hay otra acción en curso.",
                  },
                ]
              : []),
          ]}
        />
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-6" data-testid="mandatos-catalog-panel">
      <SectionTabs
        ariaLabel="Secciones de mandatos de la plataforma"
        active={seccion}
        onChange={(id) => {
          setSeccion(id);
          if (id === "flit") setFlitVisitada(true);
        }}
        tabs={[
          {
            id: "formatos",
            label: "Formatos de contrato",
            count: formatos.status === "ready" ? formatos.formatos.length : undefined,
            content: (
      <section aria-labelledby="mandatos-plantillas-heading" className="flex flex-col gap-3">
        <div className="flex flex-col gap-1">
          <h2
            id="mandatos-plantillas-heading"
            className="text-sm font-semibold text-foreground"
          >
            Formatos de contrato{formatos.status === "ready" ? ` (${formatos.formatos.length})` : ""}
          </h2>
          <p className="text-xs text-muted-foreground">
            Texto del contrato que FLIT genera por organismo. El Genérico es el respaldo. El tipo
            por defecto de un organismo nuevo es Mandatario de la compañía. Institucional y Abierto solo aplican si la
            plantilla del organismo lo implica (p. ej. Sabaneta). Esta pantalla convive con el hub
            del organismo → Mandatos: es la misma configuración.
          </p>
        </div>
        {formatos.status === "loading" ? (
          <p role="status" aria-live="polite" className="text-xs text-muted-foreground" data-testid="mandatos-formatos-loading">
            Cargando formatos de contrato…
          </p>
        ) : formatos.status === "error" ? (
          <div
            role="alert"
            data-testid="mandatos-formatos-error"
            className="flex flex-wrap items-center gap-2 rounded-xl border border-[var(--badge-danger-border)] bg-[var(--badge-danger-bg)] px-3 py-2 text-xs text-destructive"
          >
            <span>No se pudo cargar la lista de formatos de contrato.</span>
            <button
              type="button"
              onClick={formatos.reload}
              className="rounded-full border border-[var(--badge-danger-border)] px-3 py-1 font-semibold"
            >
              Reintentar
            </button>
          </div>
        ) : (
          <MandatosFormatosTable
            formatos={formatos.formatos}
            previewing={previewing}
            onEdit={setEditingFormat}
            onPreview={handlePreviewTemplate}
            onResetTemplate={setResetFormat}
          />
        )}
      </section>
            ),
          },
          {
            id: "organismos",
            label: "Configuración por organismo",
            count: filtered.length,
            content: (
      <section aria-labelledby="mandatos-aplicacion-heading" className="flex flex-col gap-3">
        <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
          <h2
            id="mandatos-aplicacion-heading"
            className="text-sm font-semibold text-foreground"
          >
            Configuración por organismo
          </h2>
          <label className="relative block w-full sm:max-w-xs">
            <span className="sr-only">Buscar organismo o plantilla</span>
            <Icono nombre="buscar" className="pointer-events-none absolute top-1/2 left-3 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
            <input
              type="search"
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                pg.setPage(1);
              }}
              placeholder="Buscar OT o plantilla…"
              className="w-full rounded-xl border border-border bg-card py-2 pr-3 pl-9 text-sm text-foreground outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            />
          </label>
        </div>

        <DataTable
          tarjeta={false}
          columns={columns}
          rows={pageRows}
          getRowKey={(row) => row.officeId}
          status={status === "loading" ? "loading" : status === "error" ? "error" : undefined}
          onRetry={() => void load()}
          errorMessage="No se pudo cargar la configuración de mandatos."
          ariaLabel="Configuración de mandato por organismo"
          emptyMessage="No hay organismos activos en FLIT, o ninguno coincide con la búsqueda."
          minWidth={860}
          pagination={{
            page: Math.min(pg.page, Math.max(1, Math.ceil(filtered.length / pg.pageSize))),
            pageSize: pg.pageSize,
            totalCount: filtered.length,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      </section>
            ),
          },
          {
            id: "simulador",
            label: "Simulador",
            content: (
      <MandatoSimuladorPanel offices={rows} />
            ),
          },
          ...(isSuperAdmin
            ? [
                {
                  id: "flit" as const,
                  label: "Mandatario de FLIT",
                  content: flitVisitada ? <FlitMandatarioPanel /> : null,
                },
              ]
            : []),
        ]}
      />

      {resetTarget ? (
        <ResetConfirmDialog
          row={resetTarget}
          formatos={formatos.formatos}
          busy={actingId !== null}
          onConfirm={() => void handleReset(resetTarget)}
          onCancel={() => setResetTarget(null)}
        />
      ) : null}

      {resetFormat ? (
        <ResetFormatoDialog
          formato={resetFormat}
          busy={resettingFormat}
          onConfirm={() => void handleResetFormat(resetFormat)}
          onCancel={() => setResetFormat(null)}
        />
      ) : null}

      {editingFormat ? (
        <MandatoFormatoEditor
          code={editingFormat}
          onClose={() => setEditingFormat(null)}
          onConflict={formatos.reload}
          onSaved={(format, info) => {
            setEditingFormat(null);
            formatos.reload();
            // Las filas por organismo muestran el nombre del formato: se recargan con el catálogo.
            void load();
            showToast(
              info.published
                ? `Se publicó la versión ${info.published} de «${format.name}».`
                : info.changed
                  ? `Se guardó el formato «${format.name}».`
                  : `No había cambios en «${format.name}».`,
              "success",
            );
          }}
        />
      ) : null}

      {editing ? (
        <MandatoOtConfigForm
          office={editing.office}
          mode={editing.mode}
          editableCompanyType
          formatos={formatos}
          onClose={() => setEditing(null)}
          onSaved={(view) => {
            setRows((prev) => prev.map((r) => (r.officeId === view.officeId ? view : r)));
            setEditing(null);
            showToast(
              editing.mode === "mandatario"
                ? `Mandatario actualizado para ${view.name}.`
                : `Configuración guardada para ${view.name}.`,
              "success",
            );
          }}
        />
      ) : null}
    </div>
  );
}

/** Confirmación de «Restablecer redacción de fábrica» de un formato de contrato. */
function ResetFormatoDialog({
  formato,
  busy,
  onConfirm,
  onCancel,
}: {
  formato: MandatoFormatView;
  busy: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  return (
    <Modal
      open
      onClose={onCancel}
      busy={busy}
      icono="alerta"
      iconBg="var(--color-flit-alert)"
      title="Restablecer redacción de fábrica"
      titleClassName="text-base font-bold text-flit-primary"
      size="md"
    >
      <div className="space-y-3 text-xs" data-testid="mandatos-formato-reset-dialog">
        <p>
          <strong>{formato.name}</strong> dejará de usar el texto editado (versión {formato.currentVersion}) y volverá
          al texto original de FLIT en los mandatos que se generen desde ahora.
        </p>
        <p
          className="rounded-xl border px-3 py-2 leading-relaxed"
          style={{ borderColor: "var(--badge-warning-border)", background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)" }}
          role="note"
        >
          El nombre, el tipo y el historial de versiones se conservan. Los mandatos ya generados no cambian.
        </p>
        <div className="flex justify-end gap-2 pt-1">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-xl border px-4 py-2 text-xs font-semibold disabled:opacity-50"
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={onConfirm}
            disabled={busy}
            className="rounded-xl px-4 py-2 text-xs font-semibold text-white disabled:opacity-60"
            style={{ background: "var(--gradient-action)" }}
          >
            {busy ? "Restableciendo…" : "Restablecer"}
          </button>
        </div>
      </div>
    </Modal>
  );
}

function ResetConfirmDialog({
  row,
  formatos,
  busy,
  onConfirm,
  onCancel,
}: {
  row: MandateOtConfigView;
  formatos: readonly MandatoFormatView[];
  busy: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  const loses: string[] = [
    `La redacción elegida (${
      !row.configuredTemplateCode || row.configuredTemplateCode === "auto"
        ? "Automática"
        : mandatoFormatName(formatos, row.configuredTemplateCode)
    }).`,
  ];
  if (row.defaultMandateSignerId) {
    loses.push(
      `El mandatario general del OT${row.defaultMandateSignerName ? ` (${row.defaultMandateSignerName})` : ""}.`,
    );
  }
  if (row.hasCustomTemplate) loses.push("La plantilla propia del organismo.");
  return (
    <Modal
      open
      onClose={onCancel}
      busy={busy}
      icono="alerta"
      iconBg="var(--color-flit-alert)"
      title="Restablecer configuración"
      titleClassName="text-base font-bold text-flit-primary"
      size="md"
    >
      <div className="space-y-3 text-xs" data-testid="mandatos-reset-dialog">
        <p>
          Vas a restablecer <strong>{row.name}</strong> al default. Se perderá:
        </p>
        <ul className="list-disc space-y-1 pl-5" data-testid="mandatos-reset-lista">
          {loses.map((t) => (
            <li key={t}>{t}</li>
          ))}
        </ul>
        <p
          className="rounded-xl border px-3 py-2 leading-relaxed"
          style={{ borderColor: "var(--badge-warning-border)", background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)" }}
          role="note"
        >
          Las reglas por compañía no se eliminan.
        </p>
        <div className="flex justify-end gap-2 pt-1">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-xl border px-4 py-2 text-xs font-semibold disabled:opacity-50"
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={onConfirm}
            disabled={busy}
            className="rounded-xl px-4 py-2 text-xs font-semibold text-white disabled:opacity-60"
            style={{ background: "var(--gradient-action)" }}
          >
            {busy ? "Restableciendo…" : "Restablecer"}
          </button>
        </div>
      </div>
    </Modal>
  );
}
