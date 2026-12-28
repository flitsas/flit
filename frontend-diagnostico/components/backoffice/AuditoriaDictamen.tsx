"use client";

import { useEffect, useRef, useState } from "react";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { PanelModal } from "@flit/ui/PanelModal";
import { VehicleLoader } from "@flit/ui/Loader";
import { BOTON_REINTENTAR_CLS } from "@/components/configuracion/estilos";
import { fechaDelDato } from "@/lib/fechas";
import { Etiqueta, TEXTO_SECUNDARIO_CLS } from "@/components/tablero/vistasDetalle/comun";
import { mensajeErrorBackoffice, obtenerVersionesDictamen, rutaVersionesDictamenPdf, type AlertamientoVersion, type VersionDictamen } from "@/lib/backoffice/api";
import { apiGetArchivo } from "@/lib/api";
import { BotonDescargarPdf, CELDA_BOTON_PDF_AL_LADO_CLS } from "@/components/comun/BotonDescargarPdf";
import { guardarBlob } from "@/lib/guardar-blob";
import { CODIGO_AJUSTE_FLIT } from "@/lib/backoffice/ajusteDictamen";
import { rotuloAlerta } from "@/lib/dictamen/api";
import { EFECTOS_DICTAMEN } from "@/lib/rotulos";

export interface AuditoriaDictamenProps {
  diagnosticoId: string;
  vehiculoId: string;
  empresa: string;
  /** Feature B — cuántas versiones cargaron (el panel decide si ofrece el PDF). */
  onVersiones?: (n: number) => void;
}

type Carga = { tipo: "cargando" } | { tipo: "error"; error: unknown } | { tipo: "listo"; versiones: VersionDictamen[] };

const ORIGEN: Record<VersionDictamen["origen"], string> = { AUTOMATICO: "Automático", AJUSTE_FLIT: "Ajuste FLIT" };
const VEREDICTO: Record<VersionDictamen["veredicto"], string> = { VIABLE: "Viable", BLOQUEADO: "Bloqueado" };
const AJUSTE: Record<"AGREGADO" | "EDITADO", string> = { AGREGADO: "Agregado", EDITADO: "Editado" };

const tituloAlerta = (a: AlertamientoVersion) => (a.codigo === CODIGO_AJUSTE_FLIT ? "Alertamiento libre" : rotuloAlerta({ ...a, etiqueta: null }));

function ListaAlertas({ etiqueta, alertas, conAjuste }: { etiqueta: string; alertas: AlertamientoVersion[]; conAjuste: boolean }) {
  return (
    <ul aria-label={etiqueta} className="flex flex-col gap-1.5">
      {alertas.map((a, i) => (
        <li key={`${a.codigo}-${i}`} className="flex flex-col gap-0.5 rounded-[9px] border border-[color:var(--di-border)] px-3 py-2 text-sm">
          <span className="flex flex-wrap items-center gap-2 font-semibold text-[color:var(--di-text-primary)]">
            {tituloAlerta(a)}
            <Etiqueta tono={a.efecto === "BLOQUEA" ? "danger" : "warning"}>{EFECTOS_DICTAMEN[a.efecto] ?? a.efecto}</Etiqueta>
            {conAjuste && a.ajuste && <Etiqueta tono="info">{AJUSTE[a.ajuste]}</Etiqueta>}
          </span>
          <span className="text-[color:var(--di-text-secondary)]">{a.texto}</span>
        </li>
      ))}
    </ul>
  );
}

/**
 * Auditoría del dictamen de un vehículo (HU #14562 · AC47, D6/D7). Solo operación FLIT: la abren el backoffice y, desde
 * HU #14584 §6.4, el menú «Acciones» del tablero cuando la sesión trae verAuditoria (la API valida el permiso). Versiones de la más nueva a la más vieja, con origen, usuario,
 * motivo, fecha, alertamientos agregados o editados, eliminados y la marca «Superado por recálculo». Cuatro estados.
 */
export function AuditoriaDictamen({ diagnosticoId, vehiculoId, empresa, onVersiones }: AuditoriaDictamenProps) {
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [intento, setIntento] = useState(0);

  // El aviso al panel va por ref: el efecto de carga depende solo de qué se pide.
  const avisar = useRef(onVersiones);
  useEffect(() => {
    avisar.current = onVersiones;
  });
  useEffect(() => {
    const control = new AbortController();
    obtenerVersionesDictamen(diagnosticoId, vehiculoId, empresa, control.signal).then(
      (versiones) => {
        if (control.signal.aborted) return;
        setCarga({ tipo: "listo", versiones });
        avisar.current?.(versiones.length);
      },
      (error: unknown) => {
        if (control.signal.aborted) return;
        setCarga({ tipo: "error", error });
        avisar.current?.(0);
      },
    );
    return () => control.abort();
  }, [diagnosticoId, vehiculoId, empresa, intento]);

  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando la auditoría del dictamen…" />;
  if (carga.tipo === "error")
    return (
      <InlineAlert
        tone="error"
        title="No se pudo cargar la auditoría"
        action={
          <button
            type="button"
            onClick={() => {
              setCarga({ tipo: "cargando" });
              setIntento((n) => n + 1);
            }}
            className={BOTON_REINTENTAR_CLS}
          >
            Reintentar
          </button>
        }
      >
        {mensajeErrorBackoffice(carga.error, "Intenta de nuevo en un momento.")}
      </InlineAlert>
    );
  if (carga.versiones.length === 0) return <p className={TEXTO_SECUNDARIO_CLS}>Este vehículo aún no tiene dictamen.</p>;

  return (
    <ol aria-label="Versiones del dictamen" className="flex flex-col gap-3">
      {carga.versiones.map((v) => (
        <li
          key={v.version}
          aria-label={`Versión ${v.version}`}
          className="flex flex-col gap-2 rounded-[var(--di-radius-modal)] border border-[color:var(--di-border)] bg-[var(--di-surface)] p-4"
        >
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-sm font-semibold text-[color:var(--di-heading)]">{`Versión ${v.version}`}</span>
            <Etiqueta tono={v.origen === "AJUSTE_FLIT" ? "info" : "neutral"}>{ORIGEN[v.origen]}</Etiqueta>
            <Etiqueta tono={v.veredicto === "VIABLE" ? "success" : "danger"}>{VEREDICTO[v.veredicto]}</Etiqueta>
            {v.superado_por_recalculo && <Etiqueta tono="warning">Superado por recálculo</Etiqueta>}
          </div>
          <dl className="grid grid-cols-[7rem_1fr] gap-x-3 gap-y-1 text-sm">
            <dt className={TEXTO_SECUNDARIO_CLS}>Fecha</dt>
            <dd className="tabular-nums">
              <time dateTime={v.en}>{fechaDelDato(v.en)}</time>
            </dd>
            {v.origen === "AJUSTE_FLIT" && (
              <>
                <dt className={TEXTO_SECUNDARIO_CLS}>Usuario</dt>
                <dd>{v.usuario?.nombre?.trim() || "Usuario no disponible"}</dd>
                <dt className={TEXTO_SECUNDARIO_CLS}>Motivo</dt>
                <dd className="break-words">{v.motivo?.trim() || "Sin motivo registrado"}</dd>
              </>
            )}
          </dl>
          {v.alertamientos.length > 0 && (
            <ListaAlertas etiqueta={`Alertamientos de la versión ${v.version}`} alertas={v.alertamientos} conAjuste={v.origen === "AJUSTE_FLIT"} />
          )}
          {(v.eliminados?.length ?? 0) > 0 && (
            <div className="flex flex-col gap-1">
              <p className="text-xs font-semibold text-[color:var(--di-text-secondary)]">Eliminados</p>
              <ListaAlertas etiqueta={`Eliminados en la versión ${v.version}`} alertas={v.eliminados ?? []} conAjuste={false} />
            </div>
          )}
        </li>
      ))}
    </ol>
  );
}

/**
 * Panel «Auditoría del dictamen» (backoffice y menú «Acciones» del tablero). Feature B (oleada 5) — el PDF de las
 * versiones va en el pie del panel (MENOR 8w: antes, una fila sobre la lista dejaba ~48 px fijos); el pie sale cuando
 * hay versiones, junto con la lista.
 */
export function PanelAuditoriaDictamen({
  titulo,
  onCerrar,
  diagnosticoId,
  vehiculoId,
  empresa,
}: AuditoriaDictamenProps & { titulo: string; onCerrar: () => void }) {
  const [hayVersiones, setHayVersiones] = useState(false);
  return (
    <PanelModal
      abierto
      onCerrar={onCerrar}
      titulo={titulo}
      pie={
        hayVersiones ? (
          <div className="flex justify-end">
            <div className={CELDA_BOTON_PDF_AL_LADO_CLS}>
              <BotonDescargarPdf
                aviso="izquierda"
                objeto="de las versiones del dictamen"
                ariaLabel="Descargar PDF de las versiones del dictamen"
                onDescargar={async () => {
                  const { blob, filename } = await apiGetArchivo(rutaVersionesDictamenPdf(diagnosticoId, vehiculoId, empresa), `versiones-dictamen-${vehiculoId.slice(0, 8)}.pdf`);
                  guardarBlob(blob, filename);
                  return filename;
                }}
              />
            </div>
          </div>
        ) : undefined
      }
    >
      <AuditoriaDictamen diagnosticoId={diagnosticoId} vehiculoId={vehiculoId} empresa={empresa} onVersiones={(n) => setHayVersiones(n > 0)} />
    </PanelModal>
  );
}
