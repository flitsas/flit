"use client";

// HU #15261 — pestaña «Mandatario de FLIT» (Plataforma → Mandatos, solo Super Admin).

import { useCallback, useEffect, useState } from "react";
import { iconoComo } from "@flit/ui/iconoComo";
import { buttonClass } from "@flit/ui/Button";
import { ActionsMenu } from "@/components/atom/ActionsMenu";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { Modal } from "@/components/atom/Modal";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import {
  inactivateFlitMandateSigner,
  listFlitMandateSigners,
  type FlitMandateSigner,
} from "@/lib/api/admin-flit-mandate-signers";
import { presentarValidacionFlit } from "@/lib/plataforma/mandatario-flit";
import { FlitMandatarioFicha } from "./FlitMandatarioFicha";
import { FlitMandatarioForm } from "./FlitMandatarioForm";
import { vigenciaFlit } from "./vigencia";

export function FlitMandatarioPanel() {
  const { show: showToast } = useToast();
  const [rows, setRows] = useState<FlitMandateSigner[]>([]);
  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading");
  const [fichaId, setFichaId] = useState<string | null>(null);
  const [form, setForm] = useState<{ editing: FlitMandateSigner | null } | null>(null);
  const [baja, setBaja] = useState<FlitMandateSigner | null>(null);
  const [bajando, setBajando] = useState(false);

  const load = useCallback(async () => {
    setStatus("loading");
    try {
      setRows(await listFlitMandateSigners());
      setStatus("ready");
    } catch {
      setStatus("error");
    }
  }, []);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API
    void load();
  }, [load]);

  const upsert = useCallback((signer: FlitMandateSigner) => {
    setRows((prev) =>
      prev.some((r) => r.id === signer.id)
        ? prev.map((r) => (r.id === signer.id ? signer : r))
        : [signer, ...prev],
    );
  }, []);

  const desactivar = async (signer: FlitMandateSigner) => {
    setBajando(true);
    try {
      await inactivateFlitMandateSigner(signer.id);
      upsert({ ...signer, isActive: false });
      showToast(`Se desactivó a ${signer.fullName}.`, "success");
    } catch {
      showToast("No se pudo desactivar. Inténtalo de nuevo.", "error");
    } finally {
      setBajando(false);
      setBaja(null);
    }
  };

  const ficha = rows.find((r) => r.id === fichaId) ?? null;
  const crear = (
    <CreateButton label="Crear Mandatario de FLIT" icon={iconoComo("persona")} onClick={() => setForm({ editing: null })} />
  );

  const columns: DataTableColumn<FlitMandateSigner>[] = [
    {
      key: "nombre",
      header: "Mandatario",
      render: (row) => (
        <div className="flex flex-col items-start gap-1">
          <span className="font-semibold text-foreground">{row.fullName}</span>
          <StatusBadge tone="info" label="Mandatario de FLIT" />
          {!row.isActive && <StatusBadge tone="neutral" label="Inactivo" />}
        </div>
      ),
    },
    {
      key: "documento",
      header: "Documento",
      render: (row) => `${row.documentType} ${row.documentNumber ?? ""}`,
    },
    { key: "vigencia", header: "Vigencia", render: (row) => vigenciaFlit(row) },
    {
      key: "validacion",
      header: "Validación",
      render: (row) => {
        const vista = presentarValidacionFlit(row.identityStatus);
        return <StatusBadge tone={vista.tone} label={vista.texto} ariaLabel={`Validación: ${vista.texto}`} />;
      },
    },
    {
      key: "actions",
      header: "Acciones",
      align: "right",
      render: (row) => (
        <ActionsMenu
          ariaLabel={`Acciones de ${row.fullName}`}
          items={[
            { key: "ficha", label: "Ver ficha", icon: iconoComo("ojo"), onSelect: () => setFichaId(row.id) },
            ...(row.isActive
              ? [
                  {
                    key: "editar",
                    label: "Editar",
                    icon: iconoComo("lapiz"),
                    onSelect: () => setForm({ editing: row }),
                  },
                  {
                    key: "desactivar",
                    label: "Desactivar",
                    icon: iconoComo("encendido"),
                    tone: "danger" as const,
                    onSelect: () => setBaja(row),
                  },
                ]
              : []),
          ]}
        />
      ),
    },
  ];

  return (
    <section aria-label="Mandatario de FLIT" className="flex flex-col gap-3" data-testid="flit-mandatario-panel">
      <p className="text-xs text-muted-foreground">
        Persona de FLIT que acude como mandatario de las compañías. Valida su identidad una sola vez.
      </p>
      {status === "loading" ? (
        <CarLoaderModal label="Cargando…" />
      ) : status === "error" ? (
        <UiStateBoundary
          status="error"
          errorMessage="No se pudo cargar el Mandatario de FLIT."
          onRetry={() => void load()}
        />
      ) : rows.length === 0 ? (
        <UiStateBoundary status="empty" emptyMessage="Aún no hay un Mandatario de FLIT." emptyCta={crear} />
      ) : (
        <>
          <div className="flex justify-end">{crear}</div>
          <DataTable
            tarjeta={false}
            columns={columns}
            rows={rows}
            getRowKey={(row) => row.id}
            ariaLabel="Mandatarios de FLIT"
            minWidth={720}
          />
        </>
      )}

      {form ? (
        <FlitMandatarioForm
          editing={form.editing}
          onClose={() => setForm(null)}
          onSaved={(signer) => {
            upsert(signer);
            // Tras el alta se abre la ficha: ahí están el estado y el reenvío.
            if (!form.editing) setFichaId(signer.id);
            setForm(null);
            showToast(`Se guardó a ${signer.fullName}.`, "success");
          }}
        />
      ) : null}

      {ficha ? (
        <FlitMandatarioFicha key={ficha.id} signer={ficha} onChange={upsert} onClose={() => setFichaId(null)} />
      ) : null}

      {baja ? (
        <Modal
          open
          icono="alerta"
          iconBg="var(--destructive)"
          title="Desactivar Mandatario de FLIT"
          onClose={() => setBaja(null)}
          busy={bajando}
          size="md"
        >
          <div className="space-y-3 text-xs">
            <p>
              <strong>{baja.fullName}</strong> dejará de actuar como mandatario de FLIT.
            </p>
            <div className="flex flex-wrap justify-end gap-2">
              <button
                type="button"
                onClick={() => setBaja(null)}
                disabled={bajando}
                className={buttonClass({ variant: "secondary", size: "sm" })}
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => void desactivar(baja)}
                disabled={bajando}
                className={buttonClass({ size: "sm" })}
              >
                {bajando ? "Desactivando…" : "Desactivar"}
              </button>
            </div>
          </div>
        </Modal>
      ) : null}
    </section>
  );
}
