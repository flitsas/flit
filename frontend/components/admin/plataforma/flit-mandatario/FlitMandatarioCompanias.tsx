"use client";

// HU #15265 — «Compañías asociadas» de la ficha del Mandatario de FLIT: nada se guarda sin vista previa y confirmación.

import { useCallback, useEffect, useState } from "react";
import { buttonClass } from "@flit/ui/Button";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { Modal } from "@/components/atom/Modal";
import { SearchableSelect } from "@/components/atom/SearchableSelect";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  CARDLIST_CELL,
  CARDLIST_HEAD_ROW,
  CARDLIST_ROW,
  CARDLIST_TABLE,
  CARDLIST_TH,
} from "@/components/atom/table-cardlist";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { fetchAllCompanies } from "@/lib/api/admin-companies";
import {
  assignFlitCompany,
  listFlitAssignments,
  previewFlitAssignment,
  removeFlitCompany,
  type FlitAssignedCompany,
  type FlitAssignmentPreview,
  type FlitMandateSigner,
} from "@/lib/api/admin-flit-mandate-signers";
import type { CompanyListItem } from "@/lib/api/types";
import {
  VISTA_PREVIA_CAMBIO,
  advertenciaIdentidad,
  avisoGuardado,
  mensajeCambio,
  mensajeErrorAsignacion,
  textoFirmante,
  vistaPreviaDelConflicto,
} from "@/lib/plataforma/mandatario-flit-companias";
import { AVISO_ACTUALIZA_MANDATOS } from "@/lib/plataforma/mandatario-flit";

type Operacion = "assign" | "remove";

function mostrarLista(event: { currentTarget: HTMLElement }) {
  const campo = event.currentTarget;
  // La lista aún no está pintada cuando llega el foco.
  requestAnimationFrame(() => campo.querySelector('[role="listbox"]')?.scrollIntoView?.({ block: "nearest" }));
}

export function FlitMandatarioCompanias({ signer }: { signer: FlitMandateSigner }) {
  const [asociadas, setAsociadas] = useState<FlitAssignedCompany[]>([]);
  const [companias, setCompanias] = useState<CompanyListItem[]>([]);
  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading");
  const [seleccion, setSeleccion] = useState("");
  const [consultando, setConsultando] = useState(false);
  const [falloVista, setFalloVista] = useState<{ companyId: string; operacion: Operacion; texto: string } | null>(null);
  const [vista, setVista] = useState<{ preview: FlitAssignmentPreview; operacion: Operacion } | null>(null);
  const [guardando, setGuardando] = useState(false);
  const [errorGuardado, setErrorGuardado] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);

  const load = useCallback(async () => {
    setStatus("loading");
    try {
      const [lista, todas] = await Promise.all([listFlitAssignments(signer.id), fetchAllCompanies()]);
      setAsociadas(lista);
      setCompanias(todas);
      setStatus("ready");
    } catch {
      setStatus("error");
    }
  }, [signer.id]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API
    void load();
  }, [load]);

  const consultar = async (companyId: string, operacion: Operacion) => {
    setConsultando(true);
    setFalloVista(null);
    setErrorGuardado(null);
    setAviso(null);
    try {
      setVista({ preview: await previewFlitAssignment(signer.id, companyId, operacion), operacion });
    } catch (err) {
      setFalloVista({
        companyId,
        operacion,
        texto: mensajeErrorAsignacion(err, "No se pudo consultar quién firma. Inténtalo de nuevo."),
      });
    } finally {
      setConsultando(false);
    }
  };

  const cerrar = () => {
    setVista(null);
    setErrorGuardado(null);
    setSeleccion("");
  };

  const confirmar = async () => {
    if (!vista || guardando) return;
    const { preview, operacion } = vista;
    const companyId = preview.companyTenantId;
    setGuardando(true);
    setErrorGuardado(null);
    try {
      const guardar = operacion === "remove" ? removeFlitCompany : assignFlitCompany;
      await guardar(signer.id, companyId, preview.fingerprint);
      setAsociadas((prev) => {
        const resto = prev.filter((a) => a.companyTenantId !== companyId);
        return operacion === "remove"
          ? resto
          : [...resto, { companyTenantId: companyId, name: preview.companyName, assignedAt: new Date().toISOString() }];
      });
      setAviso(avisoGuardado(preview, signer.fullName));
      cerrar();
    } catch (err) {
      const actual = vistaPreviaDelConflicto(err);
      if (actual) {
        setVista({ preview: actual, operacion });
        setErrorGuardado(VISTA_PREVIA_CAMBIO);
      } else {
        setErrorGuardado(mensajeErrorAsignacion(err, "No se pudo guardar. Inténtalo de nuevo."));
      }
    } finally {
      setGuardando(false);
    }
  };

  const ocupadas = new Set(asociadas.map((a) => a.companyTenantId));
  const opciones = companias
    .filter((c) => !c.isTransitOffice && c.estadoActivo && !ocupadas.has(c.id))
    .map((c) => ({ value: c.id, label: c.razonSocial, hint: c.nit }));

  return (
    <section
      className="rounded-xl border p-3"
      aria-label="Compañías asociadas"
      data-testid="flit-companias"
    >
      <h3 className="mb-1.5 text-xs font-semibold">Compañías asociadas</h3>
      {status === "loading" ? (
        <CarLoaderModal label="Cargando…" />
      ) : status === "error" ? (
        <UiStateBoundary
          status="error"
          errorMessage="No se pudieron cargar las compañías."
          onRetry={() => void load()}
        />
      ) : (
        <div className="space-y-2">
          {signer.isActive && (
            // La ficha tiene su propio desplazamiento y recortaba la lista flotante: aquí va en el
            // flujo de la ficha y se desplaza hasta quedar a la vista al abrirse.
            <div onFocus={mostrarLista} onClick={mostrarLista}>
              <SearchableSelect
                // La lupa y la flecha se centran en el contenedor: con la lista en el flujo se anclan a la caja (h-10).
                className="[&_.relative>div]:top-5 [&_.relative>svg]:top-5 [&_[role=listbox]]:static [&_[role=listbox]]:max-h-48"
                label="Asociar compañía"
                placeholder="Buscar por nombre o NIT…"
                options={opciones}
                value={seleccion}
                onChange={(companyId) => {
                  setSeleccion(companyId);
                  if (companyId) void consultar(companyId, "assign");
                  else setFalloVista(null);
                }}
                disabled={consultando}
              />
            </div>
          )}
          {consultando && <CarLoaderModal label="Consultando…" />}
          {falloVista && (
            <div className="flex flex-wrap items-center gap-2" role="alert">
              <p className="text-destructive">{falloVista.texto}</p>
              <button
                type="button"
                onClick={() => void consultar(falloVista.companyId, falloVista.operacion)}
                className={buttonClass({ variant: "secondary", size: "sm" })}
              >
                Reintentar
              </button>
            </div>
          )}
          {aviso && (
            <p className="leading-tight" role="status">
              {aviso}
            </p>
          )}
          {asociadas.length === 0 ? (
            <p className="text-muted-foreground" data-testid="flit-companias-vacio">
              Aún no hay compañías asociadas.
            </p>
          ) : (
            <ul className="divide-y">
              {asociadas.map((a) => (
                <li key={a.companyTenantId} className="flex flex-wrap items-center justify-between gap-2 py-1.5">
                  <span className="min-w-0 break-words font-semibold">{a.name}</span>
                  <button
                    type="button"
                    onClick={() => void consultar(a.companyTenantId, "remove")}
                    disabled={consultando}
                    aria-label={`Quitar ${a.name}`}
                    className={buttonClass({ variant: "secondary", size: "sm" })}
                  >
                    Quitar
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}

      {vista ? (
        <Confirmacion
          preview={vista.preview}
          mandatario={signer.fullName}
          busy={guardando}
          error={errorGuardado}
          onCancel={cerrar}
          onConfirm={() => void confirmar()}
        />
      ) : null}
    </section>
  );
}

function Confirmacion({
  preview,
  mandatario,
  busy,
  error,
  onCancel,
  onConfirm,
}: {
  preview: FlitAssignmentPreview;
  mandatario: string;
  busy: boolean;
  error: string | null;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  const quitar = preview.operation === "remove";
  const cambio = mensajeCambio(preview, mandatario);
  const identidad = advertenciaIdentidad(preview, mandatario);
  const titulo = quitar
    ? "Quitar compañía"
    : preview.operation === "replace"
      ? "Reemplazar Mandatario de FLIT"
      : "Asociar compañía";
  const celda = `${CARDLIST_CELL} max-sm:!px-2 break-words align-top`;
  const th = `${CARDLIST_TH} max-sm:!px-2`;

  return (
    <Modal open icono={quitar ? "alerta" : "persona"} title={titulo} onClose={onCancel} busy={busy} size="lg">
      <div className="space-y-3 text-xs" data-testid="flit-vista-previa">
        {error && (
          <p className="text-destructive" role="alert">
            {error}
          </p>
        )}
        {cambio && <p className="font-semibold">{cambio}</p>}
        {preview.operation === "none" && <p>{preview.companyName} ya está asociada a {mandatario}.</p>}
        {preview.offices.length === 0 ? (
          <p>
            {preview.companyName} no tiene organismos hoy.{" "}
            {quitar
              ? "Si se le agregan, el Mandatario de FLIT ya no firmará allí."
              : "La asignación valdrá para los que se agreguen."}
          </p>
        ) : (
          <table className={`${CARDLIST_TABLE} table-fixed`} aria-label="Quién firma hoy y quién firmará">
            <thead>
              <tr className={CARDLIST_HEAD_ROW}>
                <th scope="col" className={th}>
                  Compañía y organismo
                </th>
                <th scope="col" className={th}>
                  Firma hoy
                </th>
                <th scope="col" className={th}>
                  Firmará
                </th>
              </tr>
            </thead>
            <tbody>
              {preview.offices.map((o) => (
                <tr key={o.transitOfficeId} className={CARDLIST_ROW}>
                  <td className={celda}>
                    <span className="block font-semibold">{preview.companyName}</span>
                    <span className="block text-muted-foreground">{o.transitOfficeName}</span>
                  </td>
                  <td className={celda}>{textoFirmante(o.current)}</td>
                  <td className={celda}>
                    <span className="block">{textoFirmante(o.next)}</span>
                    {!o.replaced && (
                      <StatusBadge
                        tone="neutral"
                        wrap
                        label={`No se reemplaza: ${o.assignmentMode === "open" ? "abierto" : "institucional"}`}
                      />
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {identidad && <p style={{ color: "var(--flit-warning-ink)" }}>{identidad}</p>}
        {preview.operation !== "none" && <p>{AVISO_ACTUALIZA_MANDATOS}</p>}
        <div className="flex flex-wrap justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className={buttonClass({ variant: "secondary", size: "sm" })}
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={onConfirm}
            disabled={busy || preview.operation === "none"}
            className={buttonClass({ size: "sm" })}
          >
            {busy ? "Guardando…" : quitar ? "Quitar" : "Confirmar"}
          </button>
        </div>
      </div>
    </Modal>
  );
}
