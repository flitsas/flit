"use client";

import { useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { InlineAlert, Modal } from "@flit/ui";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import { CorreosOrganismo } from "@/components/detalle/CorreosOrganismo";
import { PanelAlegar } from "@/components/detalle/PanelAlegar";
import { VistaPreviaDpModal } from "@/components/detalle/VistaPreviaDpModal";
import { useToast } from "@/components/Toast";
import { Datos } from "@/components/ui/Acordeon";
import { BOTON_CONTORNO_PELIGRO_CLS, BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, ETIQUETA_CLS, FECHA_CLS, INPUT_CLS, controlCls } from "@/components/ui/estilos";
import { SelectorArchivo } from "@/components/ui/SelectorArchivo";
import { apiFetch } from "@/lib/api";
import { pedidoRespuestaDesdeCorreo, type CorreoOrganismo } from "@/lib/buzon";
import { armarRespuestaDp, erroresRespuestaDp, ORIGEN_AUTOMATICO, ordenarTipologias, puedeRegistrarRespuestaDp, SENTIDO_POR_CONFIRMAR, type FormRespuestaDp, type TipologiaComparendo, type VistaPreviaDp } from "@/lib/dp";
import { estadoLegal } from "@/lib/etiquetas";
import { diaColombia } from "@/lib/format/date";
import { P } from "@/lib/nav";
import { capacidades, tienePermiso } from "@/lib/sesion";
import { useCarga } from "@/lib/useCarga";

const Z = "z-[120]";

/** Elegir tipología, ver la vista previa con sus bloqueos y generar y enviar el DP (§7.3, HU #13488). */
function GenerarDp({ ctx }: { ctx: ContextoDetalle }) {
  const toast = useToast();
  const d = ctx.detalle;
  const puedeEnviar = tienePermiso(ctx.sesion, P.dpEnviar);
  const tipologias = useCarga(`dp-tipologias:${d.id}`, (signal) => apiFetch<TipologiaComparendo[]>(`/comparendos/${d.id}/dp/tipologias`, { signal }));
  const [elegida, setElegida] = useState<string>("");
  const previa = useCarga(elegida ? `dp-previa:${d.id}:${elegida}` : null, (signal) =>
    apiFetch<VistaPreviaDp>(`/comparendos/${d.id}/dp/vista-previa`, { method: "POST", body: { tipologiaId: elegida }, signal }),
  );
  const [confirmar, setConfirmar] = useState(false);
  const [verComoLlegaria, setVerComoLlegaria] = useState(false);
  const [enviando, setEnviando] = useState(false);
  const lista = ordenarTipologias(tipologias.datos ?? []);
  const tipologia = lista.find((t) => t.id === elegida);
  const v = previa.datos;

  const enviar = async () => {
    setEnviando(true);
    try {
      const r = await apiFetch<{ radicado: string; estado: string }>(`/comparendos/${d.id}/dp`, { method: "POST", body: { tipologiaId: elegida } });
      toast.show(
        r.estado === "EnvioFallido" ? `Se radicó ${r.radicado}, pero el correo al organismo falló: puedes reintentar.` : `Derecho de petición ${r.radicado} enviado al organismo.`,
        r.estado === "EnvioFallido" ? "error" : "success",
      );
      setConfirmar(false);
      ctx.recargar();
    } catch (e) {
      toast.show(e instanceof Error ? e.message : "No se pudo enviar el derecho de petición.", "error");
    } finally {
      setEnviando(false);
    }
  };

  return (
    <div className="flex flex-col gap-3 border-t border-border pt-3">
      <h3 className="text-xs font-semibold">Generar derecho de petición</h3>
      {tipologias.estado === "loading" && <p className="text-xs opacity-60">Cargando tipologías…</p>}
      {tipologias.estado === "error" && <InlineAlert tone="error">{tipologias.error}</InlineAlert>}
      {tipologias.estado === "ready" && lista.length === 0 && (
        <p className="text-xs opacity-70">Tu empresa no tiene tipologías de derecho de petición habilitadas. Pídelas al administrador de FLIT.</p>
      )}
      {lista.length > 0 && (
        <label className={ETIQUETA_CLS}>
          Tipología
          <select className={INPUT_CLS} value={elegida} onChange={(e) => setElegida(e.target.value)}>
            <option value="">Elige una tipología</option>
            {lista.map((t) => (
              <option key={t.id} value={t.id}>
                {t.codigo} — {t.nombre}
                {t.procede ? "" : " (no procede hoy)"}
              </option>
            ))}
          </select>
        </label>
      )}
      {tipologia && <p className="text-xs opacity-70">{tipologia.descripcionJuridica}</p>}

      {elegida && previa.estado === "loading" && <p className="text-xs opacity-60">Revisando si se puede enviar…</p>}
      {previa.estado === "error" && <InlineAlert tone="error">{previa.error}</InlineAlert>}
      {v && (
        <div className="flex flex-col gap-3">
          {v.bloqueos.length > 0 && (
            <InlineAlert tone="error" title="No se puede enviar todavía">
              <ul className="list-disc pl-4">
                {v.bloqueos.map((b) => (
                  <li key={b.codigo}>{b.mensaje}</li>
                ))}
              </ul>
            </InlineAlert>
          )}
          {v.advertencias.length > 0 && (
            <InlineAlert tone="warning" compact>
              {v.advertencias.join(" ")}
            </InlineAlert>
          )}
          <Datos
            filas={[
              ["Radicado (se asigna al enviar)", <span key="r" className="font-mono">{v.radicado}</span>],
              ["Estado legal hoy", estadoLegal(v.estadoLegal).texto],
              ["Organismo de tránsito", v.organismo],
              ["Se envía a", v.destinatarios.join(", ") || null],
              ["Con copia (CC)", v.cc.length > 0 ? v.cc.join(", ") : null],
              ["Copia oculta (CCO)", v.bcc.length > 0 ? v.bcc.join(", ") : null],
              ["Firma", v.representante ? `${v.representante.nombres}${v.representante.cargo ? ` (${v.representante.cargo})` : ""}` : null],
              ["Anexos", v.anexos.join(", ")],
            ]}
          />
          <p className="text-xs opacity-70">Antes de enviar, mira cómo llegaría el derecho de petición y su correo. Es solo una vista previa: no se envía nada.</p>
          <div className="flex flex-wrap gap-2">
            <button type="button" className={controlCls(true)} onClick={() => setVerComoLlegaria(true)}>
              <Icono nombre="documento" className="h-3.5 w-3.5" />
              Ver cómo llegaría
            </button>
            {puedeEnviar && (
              <button type="button" className={BOTON_PRIMARIO_CLS} disabled={!v.puedeEnviar} onClick={() => setConfirmar(true)}>
                <Icono nombre="radicacion" className="h-3.5 w-3.5" />
                Generar y enviar
              </button>
            )}
          </div>
        </div>
      )}

      {verComoLlegaria && v && (
        <VistaPreviaDpModal
          comparendoId={d.id}
          tipologiaId={elegida}
          vista={v}
          sinPdf={v.bloqueos.some((b) => b.codigo === "SIN_PLANTILLA")}
          onCerrar={() => setVerComoLlegaria(false)}
          zClassName={Z}
        />
      )}

      <Modal icono="radicacion"
        open={confirmar}
        onClose={() => setConfirmar(false)}
        busy={enviando}
        zClassName={Z}
        title="¿Enviar el derecho de petición?"
        footer={
          <div className="flex justify-end gap-2">
            <button type="button" className={controlCls(false)} onClick={() => setConfirmar(false)} disabled={enviando}>
              Cancelar
            </button>
            <button type="button" className={BOTON_PRIMARIO_CLS} disabled={enviando} onClick={enviar}>
              {enviando ? "Enviando…" : "Enviar al organismo"}
            </button>
          </div>
        }
      >
        <p className="text-sm">
          Se asigna el radicado, se genera el PDF y se envía por correo a {v?.destinatarios.join(", ") || "el organismo"}. Un comparendo tiene un solo derecho de
          petición: no se podrá generar otro.
        </p>
      </Modal>
    </div>
  );
}

/**
 * Registrar lo que respondió el organismo (HU #13490): radicado, fecha, sentido y PDF. No se puede modificar después.
 * Épica #14915: con `correo`, el PDF es el del correo del organismo (ya guardado) y el sentido llega marcado con la
 * sugerencia; la gestora revisa y guarda (POST /dp/respuesta-desde-correo).
 */
function ResponderDp({ ctx, correo, onCerrar }: { ctx: ContextoDetalle; correo?: CorreoOrganismo; onCerrar: () => void }) {
  const toast = useToast();
  const dp = ctx.detalle.dp!;
  const hoy = diaColombia();
  const sugerido = correo?.sentidoSugerido === "Favorable" || correo?.sentidoSugerido === "Desfavorable" ? correo.sentidoSugerido : "";
  const fechaCorreo = correo ? diaColombia(correo.recibidoEn) : hoy;
  const [f, setF] = useState<FormRespuestaDp>({ radicadoOt: "", fecha: fechaCorreo, sentido: sugerido, archivo: null });
  const [archivoId, setArchivoId] = useState(correo?.adjuntos[0]?.archivoId ?? "");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const errores = [...erroresRespuestaDp(f, dp.fechaRadicacion, hoy, !!correo), ...(correo && !archivoId ? ["Elige el PDF del correo."] : [])];
  // Los errores se muestran después de salir de un campo o de intentar guardar, no apenas se abre el formulario.
  const [mostrarErrores, setMostrarErrores] = useState(false);
  const tocar = () => setMostrarErrores(true);

  const guardar = async () => {
    if (errores.length > 0) {
      setMostrarErrores(true);
      return;
    }
    setOcupado(true);
    setError(null);
    try {
      if (correo && f.sentido)
        await apiFetch(`/comparendos/${ctx.detalle.id}/dp/respuesta-desde-correo`, {
          method: "POST",
          body: pedidoRespuestaDesdeCorreo(correo.id, archivoId, f.radicadoOt, f.fecha, f.sentido),
        });
      else await apiFetch(`/comparendos/${ctx.detalle.id}/dp/respuesta`, { method: "POST", body: armarRespuestaDp(f) });
      toast.show("Respuesta del organismo registrada.", "success");
      ctx.recargar();
      onCerrar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo registrar la respuesta.");
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      busy={ocupado}
      zClassName={Z}
      size="lg"
      title="Respuesta del organismo"
      description={
        dp.respuesta?.origen === ORIGEN_AUTOMATICO
          ? `Derecho de petición ${dp.radicado}. Reemplaza a la respuesta automática; una vez registrada no se puede modificar.`
          : `Derecho de petición ${dp.radicado}. Una vez registrada no se puede modificar.`
      }
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado} onClick={guardar}>
            {ocupado ? "Guardando…" : "Registrar respuesta"}
          </button>
        </div>
      }
    >
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
        <label className={ETIQUETA_CLS}>
          Radicado de la respuesta
          <input className={INPUT_CLS} value={f.radicadoOt} maxLength={60} onBlur={tocar} onChange={(e) => setF({ ...f, radicadoOt: e.target.value })} />
        </label>
        <label className={ETIQUETA_CLS}>
          Fecha de la respuesta
          <input className={FECHA_CLS} type="date" max={hoy} min={dp.fechaRadicacion?.slice(0, 10)} value={f.fecha} onBlur={tocar} onChange={(e) => setF({ ...f, fecha: e.target.value })} />
        </label>
        <fieldset className="flex flex-col gap-1 md:col-span-2">
          <legend className="text-[11px] font-semibold text-muted-foreground">Sentido</legend>
          <div className="flex gap-4 text-xs">
            {(["Favorable", "Desfavorable"] as const).map((s) => (
              <label key={s} className="flex items-center gap-1.5">
                <input type="radio" name="sentido" checked={f.sentido === s} onChange={() => setF({ ...f, sentido: s })} />
                {s}
              </label>
            ))}
          </div>
        </fieldset>
        {correo ? (
          correo.adjuntos.length > 1 ? (
            <label className={`${ETIQUETA_CLS} md:col-span-2`}>
              PDF del correo
              <select className={INPUT_CLS} value={archivoId} onChange={(e) => setArchivoId(e.target.value)}>
                {correo.adjuntos.map((a) => (
                  <option key={a.archivoId} value={a.archivoId}>
                    {a.nombre}
                  </option>
                ))}
              </select>
            </label>
          ) : (
            <div className={`${ETIQUETA_CLS} md:col-span-2`}>
              PDF del correo
              <span className="flex items-center gap-1.5 text-sm font-normal text-foreground">
                <Icono nombre="documento" className="h-3.5 w-3.5" />
                {correo.adjuntos[0]?.nombre ?? "—"}
              </span>
            </div>
          )
        ) : (
          <div className={`${ETIQUETA_CLS} md:col-span-2`}>
            PDF de la respuesta
            <SelectorArchivo archivo={f.archivo} accept="application/pdf" texto="Elegir PDF" onCambio={(archivo) => setF({ ...f, archivo })} />
          </div>
        )}
        {correo && sugerido && (
          <p className="text-xs text-muted-foreground md:col-span-2">
            El sentido viene marcado con la sugerencia automática. Revísalo con el PDF antes de guardar.
          </p>
        )}
      </div>
      {mostrarErrores && errores.length > 0 && (
        <InlineAlert tone="warning" compact className="mt-3">
          {errores.join(" ")}
        </InlineAlert>
      )}
      {error && (
        <InlineAlert tone="error" compact className="mt-3">
          {error}
        </InlineAlert>
      )}
    </Modal>
  );
}

/**
 * Frente 2: la gestora confirma a mano un «favorable por confirmar» (POST /dp/confirmar). Pide el motivo porque queda
 * en la línea de tiempo y en el detalle; después cuenta como ahorro.
 */
function ConfirmarDp({ ctx, onCerrar }: { ctx: ContextoDetalle; onCerrar: () => void }) {
  const toast = useToast();
  const [motivo, setMotivo] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const valido = motivo.trim().length > 0 && motivo.trim().length <= 200;

  const confirmar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await apiFetch(`/comparendos/${ctx.detalle.id}/dp/confirmar`, { method: "POST", body: { motivo: motivo.trim() } });
      toast.show("Favorable confirmado: ya cuenta como ahorro.", "success");
      ctx.recargar();
      onCerrar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo confirmar.");
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      busy={ocupado}
      zClassName={Z}
      title="¿Confirmar el favorable?"
      description="El comparendo dejó de aparecer en la fuente. Confírmalo solo si sabes que no se pagó ni se trasladó: desde ese momento cuenta como ahorro."
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado || !valido} onClick={confirmar}>
            {ocupado ? "Confirmando…" : "Confirmar favorable"}
          </button>
        </div>
      }
    >
      <label className={ETIQUETA_CLS}>
        Motivo
        <input className={INPUT_CLS} value={motivo} maxLength={200} placeholder="Por ejemplo: el organismo lo archivó por teléfono" onChange={(e) => setMotivo(e.target.value)} />
      </label>
      {error && (
        <InlineAlert tone="error" compact className="mt-3">
          {error}
        </InlineAlert>
      )}
    </Modal>
  );
}

type QueAnular = "respuesta" | "confirmacion";

const ANULAR: Record<QueAnular, { ruta: string; titulo: string; descripcion: string; boton: string; ocupado: string; hecho: string }> = {
  respuesta: {
    ruta: "anular-respuesta",
    titulo: "¿Anular la respuesta del organismo?",
    descripcion: "El derecho de petición vuelve a esperar respuesta. Las cifras de ahorro y tasa de éxito se recalculan.",
    boton: "Anular respuesta",
    ocupado: "Anulando…",
    hecho: "Respuesta del organismo anulada: el derecho de petición vuelve a esperar respuesta.",
  },
  confirmacion: {
    ruta: "anular-confirmacion",
    titulo: "¿Anular la confirmación del favorable?",
    descripcion: "Vuelve a favorable por confirmar y el contador empieza de cero. Las cifras de ahorro y tasa de éxito se recalculan.",
    boton: "Anular confirmación",
    ocupado: "Anulando…",
    hecho: "Confirmación anulada: vuelve a favorable por confirmar.",
  },
};

/**
 * HU #15207/#15208: el administrador anula una respuesta registrada por una persona o la confirmación de un favorable
 * (POST /dp/anular-respuesta | /dp/anular-confirmacion). El motivo es obligatorio: queda en la auditoría y en la línea de tiempo.
 */
function AnularDp({ ctx, que, onCerrar }: { ctx: ContextoDetalle; que: QueAnular; onCerrar: () => void }) {
  const toast = useToast();
  const t = ANULAR[que];
  const [motivo, setMotivo] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const valido = motivo.trim().length > 0 && motivo.trim().length <= 200;

  const anular = async () => {
    setOcupado(true);
    setError(null);
    try {
      await apiFetch(`/comparendos/${ctx.detalle.id}/dp/${t.ruta}`, { method: "POST", body: { motivo: motivo.trim() } });
      toast.show(t.hecho, "success");
      ctx.recargar();
      onCerrar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo anular.");
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      busy={ocupado}
      zClassName={Z}
      title={t.titulo}
      description={t.descripcion}
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} disabled={ocupado || !valido} onClick={anular}>
            {ocupado ? t.ocupado : t.boton}
          </button>
        </div>
      }
    >
      <label className={ETIQUETA_CLS}>
        Motivo
        <input className={INPUT_CLS} value={motivo} maxLength={200} placeholder="Por ejemplo: se registró en el comparendo equivocado" onChange={(e) => setMotivo(e.target.value)} />
      </label>
      {error && (
        <InlineAlert tone="error" compact className="mt-3">
          {error}
        </InlineAlert>
      )}
    </Modal>
  );
}

/**
 * Acciones del derecho de petición dentro del acordeón Resolución OT / DP (HU #13491, §7.3): generar y enviar si no hay
 * DP, reintentar si el correo falló y registrar la respuesta del organismo cuando ya se envió.
 */
export function AccionesDp({ ctx }: { ctx: ContextoDetalle }) {
  const toast = useToast();
  const d = ctx.detalle;
  // true = formulario en blanco; un correo = formulario con el PDF y el sentido del correo (Épica #14915).
  const [responder, setResponder] = useState<boolean | CorreoOrganismo>(false);
  const [confirmarFavorable, setConfirmarFavorable] = useState(false);
  const [correoConfirmable, setCorreoConfirmable] = useState(false);
  const [anular, setAnular] = useState<QueAnular | null>(null);
  const [reintentando, setReintentando] = useState(false);
  if (!capacidades(ctx.sesion).derechosPeticion) return null;

  if (!d.dp) {
    if (!tienePermiso(ctx.sesion, P.dpGenerar)) return null;
    // Inactivo o pagado: no se puede generar, pero el panel explica por qué en vez de dejar el bloque vacío.
    return (
      <div className="flex flex-col gap-4">
        <PanelAlegar ctx={ctx} />
        {d.activo && !d.pagado && <GenerarDp ctx={ctx} />}
      </div>
    );
  }

  const reintentar = async () => {
    setReintentando(true);
    try {
      const r = await apiFetch<{ radicado: string; estado: string }>(`/comparendos/${d.id}/dp/reintentar`, { method: "POST" });
      toast.show(r.estado === "EnvioFallido" ? "El correo volvió a fallar. Revisa los correos del organismo." : "Derecho de petición reenviado.", r.estado === "EnvioFallido" ? "error" : "success");
      ctx.recargar();
    } catch (e) {
      toast.show(e instanceof Error ? e.message : "No se pudo reintentar.", "error");
    } finally {
      setReintentando(false);
    }
  };

  const puedeReintentar = d.dp.estado === "EnvioFallido" && tienePermiso(ctx.sesion, P.dpEnviar);
  // Frente 2: también sobre una respuesta automática (por confirmar o confirmada); la de una persona no se reemplaza.
  const puedeResponder = puedeRegistrarRespuestaDp(d) && tienePermiso(ctx.sesion, P.dpResponder);
  const puedeConfirmar = d.dp.respuesta?.sentido === SENTIDO_POR_CONFIRMAR && tienePermiso(ctx.sesion, P.dpResponder);
  // HU #15208: la API dice si hay algo que anular; el permiso es solo de administración y el SuperAdmin solo lee
  // (tienePermiso le da todo, por eso se mira soloLectura aquí también).
  const anulador = !ctx.soloLectura && tienePermiso(ctx.sesion, P.dpAnular);
  const puedeAnularRespuesta = anulador && !!d.dp.puedeAnularRespuesta;
  const puedeAnularConfirmacion = anulador && !!d.dp.puedeAnularConfirmacion;
  const hayBotones = puedeReintentar || puedeResponder || puedeConfirmar || puedeAnularRespuesta || puedeAnularConfirmacion;
  const conCorreos = d.dp.estado === "Enviado" || d.dp.estado === "Respondido";
  if (!hayBotones && !conCorreos) return null;

  return (
    <div className="flex flex-col gap-3">
      {conCorreos && (
        <CorreosOrganismo
          comparendoId={d.id}
          puedeRegistrar={puedeResponder}
          puedeDesasociar={tienePermiso(ctx.sesion, P.dpResponder)}
          onConfirmar={(correo) => setResponder(correo)}
          onHayConfirmable={setCorreoConfirmable}
        />
      )}
      {hayBotones && (
        <div className="flex flex-wrap gap-2 border-t border-border pt-3">
          {puedeReintentar && (
            <button type="button" className={controlCls(false)} disabled={reintentando} onClick={reintentar}>
              <Icono nombre="reintento" className="h-3.5 w-3.5" />
              {reintentando ? "Reintentando…" : "Reintentar envío"}
            </button>
          )}
          {puedeResponder && (
            <button type="button" className={d.dp.respuesta?.origen === ORIGEN_AUTOMATICO && !correoConfirmable ? BOTON_PRIMARIO_CLS : controlCls(false)} onClick={() => setResponder(true)}>
              <Icono nombre="log-mensajes" className="h-3.5 w-3.5" />
              Registrar respuesta del organismo
            </button>
          )}
          {puedeConfirmar && (
            <button type="button" className={controlCls(false)} onClick={() => setConfirmarFavorable(true)}>
              <Icono nombre="check" className="h-3.5 w-3.5" />
              Confirmar favorable
            </button>
          )}
          {puedeAnularRespuesta && (
            <button type="button" className={BOTON_CONTORNO_PELIGRO_CLS} onClick={() => setAnular("respuesta")}>
              Anular respuesta
            </button>
          )}
          {puedeAnularConfirmacion && (
            <button type="button" className={BOTON_CONTORNO_PELIGRO_CLS} onClick={() => setAnular("confirmacion")}>
              Anular confirmación
            </button>
          )}
          {confirmarFavorable && <ConfirmarDp ctx={ctx} onCerrar={() => setConfirmarFavorable(false)} />}
          {anular && <AnularDp ctx={ctx} que={anular} onCerrar={() => setAnular(null)} />}
        </div>
      )}
      {responder && <ResponderDp ctx={ctx} correo={responder === true ? undefined : responder} onCerrar={() => setResponder(false)} />}
    </div>
  );
}
