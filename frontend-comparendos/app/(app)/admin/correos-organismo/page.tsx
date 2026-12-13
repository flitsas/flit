"use client";

import { useState } from "react";
import { DataTable, InlineAlert, Modal } from "@flit/ui";
import { Estado } from "@/components/detalle/EstadoTexto";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { useToast } from "@/components/Toast";
import { BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { apiDownload, apiFetch } from "@/lib/api";
import { clasificacionCorreo, type CorreoSinAsociar } from "@/lib/buzon";
import { formatoFechaHora } from "@/lib/format/date";
import { useCarga } from "@/lib/useCarga";

const ENLACE_CLS = "text-xs font-semibold text-flit-brand-ink hover:underline";

/** Asignar un correo a uno de sus DP candidatos. Al asignar, la empresa del correo pasa a ser la del DP elegido. */
function Asignar({ correo, onCerrar, onHecho }: { correo: CorreoSinAsociar; onCerrar: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [elegido, setElegido] = useState(correo.candidatos.length === 1 ? correo.candidatos[0].derechoPeticionId : "");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const asignar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await apiFetch(`/buzon/correos/${correo.id}/asignar`, { method: "POST", body: { derechoPeticionId: elegido } });
      toast.show("Correo asignado al derecho de petición.", "success");
      onHecho();
      onCerrar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo asignar el correo.");
    } finally {
      setOcupado(false);
    }
  };
  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      busy={ocupado}
      size="lg"
      title="Asignar el correo a un derecho de petición"
      description={`${correo.remitente} · ${formatoFechaHora(correo.recibidoEn)}`}
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado || !elegido} onClick={asignar}>
            {ocupado ? "Asignando…" : "Asignar"}
          </button>
        </div>
      }
    >
      <fieldset className="flex flex-col gap-2">
        <legend className="mb-1 text-[11px] font-semibold text-muted-foreground">Derecho de petición</legend>
        {correo.candidatos.map((c) => (
          <label key={c.derechoPeticionId} className="flex items-start gap-2 rounded-[9px] border border-[color:var(--di-border)] p-2 text-sm">
            <input type="radio" name="candidato" className="mt-1" checked={elegido === c.derechoPeticionId} onChange={() => setElegido(c.derechoPeticionId)} />
            <span className="flex min-w-0 flex-col">
              <span className="break-all font-mono font-semibold">{c.radicadoDp}</span>
              <span className="text-muted-foreground">
                {c.empresa} · {c.placa ? `${c.placa} · ` : ""}
                <span className="break-all">{c.numeroComparendo}</span>
              </span>
            </span>
          </label>
        ))}
      </fieldset>
      <p className="mt-3 text-xs text-muted-foreground">Al asignarlo, la empresa del correo es la del derecho de petición elegido y queda registrado quién lo asignó.</p>
      {error && (
        <InlineAlert tone="error" compact className="mt-3">
          {error}
        </InlineAlert>
      )}
    </Modal>
  );
}

function Descartar({ correo, onCerrar, onHecho }: { correo: CorreoSinAsociar; onCerrar: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const descartar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await apiFetch(`/buzon/correos/${correo.id}/descartar`, { method: "POST" });
      toast.show("Correo descartado.", "success");
      onHecho();
      onCerrar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo descartar el correo.");
    } finally {
      setOcupado(false);
    }
  };
  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      busy={ocupado}
      title="¿Descartar el correo?"
      description="Sale de esta lista porque no es la respuesta de ningún derecho de petición. El buzón no se toca."
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} disabled={ocupado} onClick={descartar}>
            {ocupado ? "Descartando…" : "Descartar"}
          </button>
        </div>
      }
    >
      <p className="break-words text-sm">
        {correo.remitente} · {correo.asunto || "(sin asunto)"}
      </p>
      {error && (
        <InlineAlert tone="error" compact className="mt-3">
          {error}
        </InlineAlert>
      )}
    </Modal>
  );
}

/**
 * Épica #14915 · Correos del organismo sin asociar (solo SuperAdmin): los que no tenían pistas o apuntaban a más de un
 * derecho de petición. Se asignan a mano a un candidato o se descartan. Lo que lleva 90 días sin asociar se borra solo.
 */
export default function CorreosOrganismoSinAsociar() {
  // La lista se pide dentro de Requiere: un usuario de empresa no llega a pedirla.
  return (
    <Requiere superAdmin>
      <Lista />
    </Requiere>
  );
}

function Lista() {
  const toast = useToast();
  const lista = useCarga("buzon-sin-asociar", (signal) => apiFetch<CorreoSinAsociar[]>("/buzon/sin-asociar", { signal }));
  const [asignando, setAsignando] = useState<CorreoSinAsociar | null>(null);
  const [descartando, setDescartando] = useState<CorreoSinAsociar | null>(null);
  const descargar = (archivoId: string, nombre: string) =>
    apiDownload(`/archivos/${archivoId}`, nombre).catch((e: unknown) => toast.show(e instanceof Error ? e.message : "No se pudo descargar.", "error"));

  return (
    <section className="flex flex-col gap-4">
      <Encabezado
        titulo="Correos del organismo sin asociar"
        descripcion="Respuestas de los organismos que no se pudieron asociar solas a un derecho de petición. Asígnalas al que corresponde o descártalas. Lo que lleva 90 días sin asociar se borra."
      />
      <DataTable
        ariaLabel="Correos del organismo sin asociar"
        rows={lista.datos ?? []}
        getRowKey={(c) => c.id}
        status={lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        emptyMessage="No hay correos sin asociar."
        columns={[
          { key: "recibido", header: "Recibido", render: (c) => <span className="whitespace-nowrap">{formatoFechaHora(c.recibidoEn)}</span> },
          {
            key: "de",
            header: "De",
            render: (c) => (
              <span className="flex min-w-0 flex-col">
                <span className="break-all">{c.remitente}</span>
                <span className="break-words text-xs text-muted-foreground">{c.asunto || "(sin asunto)"}</span>
              </span>
            ),
          },
          { key: "tipo", header: "Tipo", render: (c) => <Estado e={clasificacionCorreo(c.clasificacion)} /> },
          {
            key: "motivo",
            header: "Motivo",
            render: (c) => c.motivo ?? (c.candidatos.length > 1 ? `Coincide con ${c.candidatos.length} derechos de petición` : c.candidatos.length === 0 ? "Sin pistas" : "—"),
          },
          {
            key: "adjuntos",
            header: "Adjuntos",
            render: (c) =>
              c.adjuntos.length === 0 ? (
                "—"
              ) : (
                <span className="flex flex-col gap-0.5">
                  {c.adjuntos.map((a) => (
                    <button key={a.archivoId} type="button" className={`${ENLACE_CLS} break-all text-left`} onClick={() => descargar(a.archivoId, a.nombre)}>
                      {a.nombre}
                    </button>
                  ))}
                </span>
              ),
          },
          {
            key: "acciones",
            header: "",
            align: "right",
            render: (c) => (
              <span className="flex flex-wrap justify-end gap-3">
                {c.candidatos.length > 0 ? (
                  <button type="button" className={ENLACE_CLS} onClick={() => setAsignando(c)}>
                    {c.candidatos.length > 1 ? "Elegir" : "Asignar"}
                  </button>
                ) : (
                  <span className="text-xs text-muted-foreground">Sin candidatos</span>
                )}
                <button type="button" className={ENLACE_CLS} onClick={() => setDescartando(c)}>
                  Descartar
                </button>
              </span>
            ),
          },
        ]}
      />
      {asignando && <Asignar correo={asignando} onCerrar={() => setAsignando(null)} onHecho={lista.recargar} />}
      {descartando && <Descartar correo={descartando} onCerrar={() => setDescartando(null)} onHecho={lista.recargar} />}
    </section>
  );
}
