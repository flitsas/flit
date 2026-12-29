"use client";

import { useEffect, useState } from "react";
import { DataTable, InlineAlert, Modal } from "@flit/ui";
import { Estado } from "@/components/detalle/EstadoTexto";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { useToast } from "@/components/Toast";
import { CuerpoCorreo } from "@/components/detalle/CorreosOrganismo";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { apiDownload, apiFetch } from "@/lib/api";
import { BUSQUEDA_MAX, BUSQUEDA_MIN, busquedaCandidatosValida, clasificacionCorreo, comparendosDeCandidato, unirCandidatos, type CandidatoDp, type CorreoSinAsociar } from "@/lib/buzon";
import { formatoFechaHora } from "@/lib/format/date";
import { useCarga } from "@/lib/useCarga";

const ENLACE_CLS = "text-xs font-semibold text-flit-brand-ink hover:underline";

/** Espera a que la persona deje de escribir: cada búsqueda queda auditada en el servidor. */
function useRetardado(valor: string, ms: number): string {
  const [v, setV] = useState(valor);
  useEffect(() => {
    const t = setTimeout(() => setV(valor), ms);
    return () => clearTimeout(t);
  }, [valor, ms]);
  return v;
}

function OpcionCandidato({ c, elegido, onElegir }: { c: CandidatoDp; elegido: string; onElegir: (id: string) => void }) {
  return (
    <label className="flex items-start gap-2 rounded-[9px] border border-[color:var(--di-border)] p-2 text-sm">
      <input type="radio" name="candidato" className="mt-1" checked={elegido === c.derechoPeticionId} onChange={() => onElegir(c.derechoPeticionId)} />
      <span className="flex min-w-0 flex-col">
        <span className="break-all font-mono font-semibold">{c.radicadoDp}</span>
        <span className="text-muted-foreground">
          {c.empresa} · {c.placa ? `${c.placa} · ` : ""}
          <span className="wrap-anywhere">{comparendosDeCandidato(c)}</span>
        </span>
      </span>
    </label>
  );
}

/**
 * Asignar un correo a un derecho de petición: uno de sus candidatos o uno buscado por placa, número de comparendo o
 * radicado (de cualquier empresa; ningún correo se pierde). Al asignar, la empresa del correo pasa a ser la del DP.
 */
function Asignar({ correo, onCerrar, onHecho }: { correo: CorreoSinAsociar; onCerrar: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [elegido, setElegido] = useState(correo.candidatos.length === 1 ? correo.candidatos[0].derechoPeticionId : "");
  const [buscar, setBuscar] = useState("");
  const retardado = useRetardado(buscar, 400);
  const valida = busquedaCandidatosValida(retardado);
  const busqueda = useCarga(valida ? `buzon-candidatos:${retardado.trim()}` : null, (signal) =>
    apiFetch<CandidatoDp[]>("/buzon/candidatos", { signal, query: { buscar: retardado.trim() } }),
  );
  const encontrados = valida ? unirCandidatos([], busqueda.datos ?? []).filter((c) => !correo.candidatos.some((k) => k.derechoPeticionId === c.derechoPeticionId)) : [];
  // Si se aprende el dominio lo decide la API (remitente verificado, oficial, genérico): la pantalla solo lo muestra.
  const dominio = correo.dominioRemitente;
  const aprendizaje = dominio ? correo.aprendizajeDominio : "no";
  const [confiar, setConfiar] = useState(false);
  const [rebotado, setRebotado] = useState(false);
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const corta = buscar.trim().length > 0 && buscar.trim().length < BUSQUEDA_MIN;
  // Solo se asigna lo que se ve: si la búsqueda cambió y lo elegido ya no está en pantalla, no se manda a ciegas.
  const elegidoVisible = [...correo.candidatos, ...encontrados].some((c) => c.derechoPeticionId === elegido);

  const asignar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await apiFetch(`/buzon/correos/${correo.id}/asignar`, {
        method: "POST",
        body: { derechoPeticionId: elegido, aprenderDominio: aprendizaje === "opcional" && confiar, ...(correo.rebote && { confirmaRebote: rebotado }) },
      });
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
          <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado || !elegidoVisible} onClick={asignar}>
            {ocupado ? "Asignando…" : "Asignar"}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-4">
        <p className="break-words text-sm font-semibold">{correo.asunto || "(sin asunto)"}</p>
        <CuerpoCorreo cuerpo={correo.cuerpo} />
        {correo.candidatos.length > 0 && (
          <fieldset className="flex flex-col gap-2">
            <legend className="mb-1 text-[11px] font-semibold text-muted-foreground">Candidatos del correo</legend>
            {correo.candidatos.map((c) => (
              <OpcionCandidato key={c.derechoPeticionId} c={c} elegido={elegido} onElegir={setElegido} />
            ))}
          </fieldset>
        )}
        <label className={ETIQUETA_CLS}>
          {correo.candidatos.length > 0 ? "Buscar otro derecho de petición" : "Buscar el derecho de petición"}
          <input
            className={INPUT_CLS}
            type="search"
            value={buscar}
            maxLength={BUSQUEDA_MAX}
            placeholder="Placa, número de comparendo o radicado"
            onChange={(e) => setBuscar(e.target.value)}
          />
          <span className="font-normal text-muted-foreground">{corta ? `Escribe al menos ${BUSQUEDA_MIN} caracteres.` : "Busca en todas las empresas; se muestran hasta 20."}</span>
        </label>
        {valida && busqueda.estado === "loading" && <p className="text-xs text-muted-foreground">Buscando…</p>}
        {valida && busqueda.estado === "error" && (
          <InlineAlert tone="error" compact>
            {busqueda.error}
          </InlineAlert>
        )}
        {valida && busqueda.estado === "ready" && (
          encontrados.length > 0 ? (
            <fieldset className="flex flex-col gap-2" aria-live="polite">
              <legend className="mb-1 text-[11px] font-semibold text-muted-foreground">Encontrados</legend>
              {encontrados.map((c) => (
                <OpcionCandidato key={c.derechoPeticionId} c={c} elegido={elegido} onElegir={setElegido} />
              ))}
            </fieldset>
          ) : (
            <p className="text-sm text-muted-foreground" aria-live="polite">
              Ningún derecho de petición enviado coincide con «{retardado.trim()}».
            </p>
          )
        )}
        {correo.rebote && (
          <label className="flex items-start gap-2 text-sm">
            <input
              type="checkbox"
              className="mt-1"
              checked={rebotado}
              onChange={(e) => {
                setRebotado(e.target.checked);
                setError(null);
              }}
            />
            <span className="flex min-w-0 flex-col">
              <span>El correo sí rebotó: la carta no le llegó al organismo</span>
              <span className="text-xs text-muted-foreground">Si no le llegó a ningún buzón del organismo, la carta queda con el envío fallido y se puede volver a enviar.</span>
            </span>
          </label>
        )}
        {aprendizaje === "opcional" && (
          <label className="flex items-start gap-2 text-sm">
            <input type="checkbox" className="mt-1" checked={confiar} onChange={(e) => setConfiar(e.target.checked)} />
            <span className="flex min-w-0 flex-col">
              <span>
                Confiar en este dominio para el organismo: <span className="break-all font-semibold">{dominio}</span>
              </span>
              <span className="text-xs text-muted-foreground">Los próximos correos de este dominio se asociarán solos a este organismo.</span>
            </span>
          </label>
        )}
        {aprendizaje === "automatico" && (
          <p className="text-xs text-muted-foreground">
            <span className="break-all font-semibold">{dominio}</span> es un dominio oficial: los próximos correos de este dominio se asociarán solos a este organismo.
          </p>
        )}
        {aprendizaje === "no" && correo.remitenteVerificado === false && (
          <p className="text-xs text-muted-foreground">No se pudo verificar el remitente: este correo se asigna, pero su dominio no se aprende.</p>
        )}
        <p className="text-xs text-muted-foreground">Al asignarlo, la empresa del correo es la del derecho de petición elegido y queda registrado quién lo asignó.</p>
        {error && (
          <AvisoVisible>
            <InlineAlert tone="error" compact>
              {error}
            </InlineAlert>
          </AvisoVisible>
        )}
      </div>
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
        descripcion="Respuestas de los organismos que no se pudieron asociar solas a un derecho de petición. Asígnalas al que corresponde (puedes buscarlo por placa, número o radicado) o descártalas. Lo que lleva 90 días sin asociar se borra."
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
          { key: "tipo", header: "Tipo", render: (c) => <Estado e={clasificacionCorreo(c.clasificacion, c.rebote)} /> },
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
                    // Un nombre largo se corta con «…» en vez de partirse a mitad de palabra; completo al pasar el mouse.
                    <button
                      key={a.archivoId}
                      type="button"
                      className={`${ENLACE_CLS} block max-w-[14rem] truncate text-left`}
                      title={a.nombre}
                      onClick={() => descargar(a.archivoId, a.nombre)}
                    >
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
                {/* Siempre se puede asignar: sin candidatos, el modal permite buscar el derecho de petición. */}
                <button type="button" className={ENLACE_CLS} onClick={() => setAsignando(c)}>
                  {c.candidatos.length > 1 ? "Elegir" : "Asignar"}
                </button>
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
