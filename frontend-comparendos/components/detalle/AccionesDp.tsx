"use client";

import Link from "next/link";
import { useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { InlineAlert, Modal } from "@flit/ui";
import { ArmarCartas } from "@/components/cartas/ArmarCartas";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import { CorreosOrganismo } from "@/components/detalle/CorreosOrganismo";
import { PanelAlegar } from "@/components/detalle/PanelAlegar";
import { rutaCartaDelComparendo } from "@/components/detalle/ruta";
import { useToast } from "@/components/Toast";
import { BOTON_CONTORNO_PELIGRO_CLS, BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, ETIQUETA_CLS, FECHA_CLS, INPUT_CLS, controlCls } from "@/components/ui/estilos";
import { SelectorArchivo } from "@/components/ui/SelectorArchivo";
import { apiFetch } from "@/lib/api";
import { ESCRITOS_A_MANO, permisoDeEnvio } from "@/lib/armarCarta";
import { pedidoRespuestaDesdeCorreo, type CorreoOrganismo } from "@/lib/buzon";
import {
  armarRespuestaDp, erroresRespuestaDp, esSentidoRespuesta, ORIGEN_AUTOMATICO, ordenarTipologias, puedeRegistrarRespuestaDp, respuestaDesde, seGestionaEnLaCarta, SENTIDO_POR_CONFIRMAR, SENTIDO_SIN_FONDO, SENTIDOS_RESPUESTA, venceSinRespuesta,
  type FormRespuestaDp, type TipologiaComparendo,
} from "@/lib/dp";
import { diaColombia } from "@/lib/format/date";
import { P } from "@/lib/nav";
import { capacidades, tienePermiso } from "@/lib/sesion";
import { useCarga } from "@/lib/useCarga";

const Z = "z-[120]";

/**
 * Armar la carta de este comparendo (S4.1) o uno de los escritos que siguen a mano: audiencia, notificación del acto y acto
 * administrativo.
 */
function ArmarDesdeDetalle({ ctx }: { ctx: ContextoDetalle }) {
  const d = ctx.detalle;
  const tipologias = useCarga(`dp-tipologias:${d.id}`, (signal) => apiFetch<TipologiaComparendo[]>(`/comparendos/${d.id}/dp/tipologias`, { signal }));
  const escritos = ordenarTipologias((tipologias.datos ?? []).filter((t) => ESCRITOS_A_MANO.includes(t.codigo)));
  const [elegido, setElegido] = useState("");
  const escrito = escritos.find((t) => t.id === elegido);
  const [armando, setArmando] = useState<{ tipologia?: { id: string; nombre: string } } | null>(null);

  return (
    <div className="flex flex-col gap-4">
      <PanelAlegar ctx={ctx} onArmar={() => setArmando({})} />
      {escritos.length > 0 && (
        <div className="flex flex-col gap-2 border-t border-border pt-3">
          <div className="flex flex-wrap items-end gap-2">
            <label className={`${ETIQUETA_CLS} min-w-0 flex-[1_1_16rem] sm:max-w-sm`}>
              Otro escrito
              <select className={INPUT_CLS} value={elegido} onChange={(e) => setElegido(e.target.value)}>
                <option value="">Elige un escrito</option>
                {escritos.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.nombre}
                    {t.procede ? "" : " (no procede hoy)"}
                  </option>
                ))}
              </select>
            </label>
            <button type="button" className={`${controlCls(false)} h-10`} disabled={!escrito} onClick={() => escrito && setArmando({ tipologia: { id: escrito.id, nombre: escrito.nombre } })}>
              <Icono nombre="documento" className="h-3.5 w-3.5" />
              Armar el escrito
            </button>
          </div>
          {escrito && <p className="text-xs text-muted-foreground">{escrito.descripcionJuridica}</p>}
        </div>
      )}
      {armando && (
        <ArmarCartas
          comparendoIds={[d.id]}
          tipologia={armando.tipologia}
          zClassName={Z}
          zEncima="z-[130]"
          onCerrar={(creadas) => {
            setArmando(null);
            if (creadas) ctx.recargar();
          }}
        />
      )}
    </div>
  );
}

/**
 * Registrar lo que respondió el organismo (HU #13490): radicado, fecha, sentido y PDF. No se puede modificar después, salvo
 * la que no es de fondo: el comparendo sigue esperando y la siguiente respuesta la reemplaza.
 * Épica #14915: con `correo`, el PDF es el del correo del organismo (ya guardado) y el sentido llega marcado con la
 * sugerencia; la gestora revisa y guarda (POST /dp/respuesta-desde-correo).
 */
function ResponderDp({ ctx, correo, onCerrar }: { ctx: ContextoDetalle; correo?: CorreoOrganismo; onCerrar: () => void }) {
  const toast = useToast();
  const dp = ctx.detalle.dp!;
  const desde = respuestaDesde(dp);
  const hoy = diaColombia();
  const delCorreo = correo?.sentidoSugerido;
  const sugerido = esSentidoRespuesta(delCorreo) ? delCorreo : "";
  const fechaCorreo = correo ? diaColombia(correo.recibidoEn) : hoy;
  const [f, setF] = useState<FormRespuestaDp>({ radicadoOt: "", fecha: fechaCorreo, sentido: sugerido, archivo: null });
  const [archivoId, setArchivoId] = useState(correo?.adjuntos[0]?.archivoId ?? "");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const errores = [...erroresRespuestaDp(f, desde, hoy, !!correo), ...(correo && !archivoId ? ["Elige el PDF del correo."] : [])];
  // Solo al intentar guardar. Al salir de un campo, el aviso movía el diálogo a mitad del clic y el sentido no quedaba marcado.
  const [mostrarErrores, setMostrarErrores] = useState(false);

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
      toast.show(f.sentido === SENTIDO_SIN_FONDO ? "Respuesta registrada: el comparendo sigue esperando una de fondo." : "Respuesta del organismo registrada.", "success");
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
        `Derecho de petición ${dp.radicado}. ${
          dp.respuesta?.sentido === SENTIDO_SIN_FONDO
            ? "Reemplaza a la que no era de fondo."
            : dp.respuesta?.origen === ORIGEN_AUTOMATICO
              ? "Reemplaza a la respuesta automática; una vez registrada no se puede modificar."
              : "Una vez registrada no se puede modificar."
        }`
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
          <input className={INPUT_CLS} value={f.radicadoOt} maxLength={60} onChange={(e) => setF({ ...f, radicadoOt: e.target.value })} />
        </label>
        <label className={ETIQUETA_CLS}>
          Fecha de la respuesta
          <input className={FECHA_CLS} type="date" max={hoy} min={desde?.slice(0, 10)} value={f.fecha} onChange={(e) => setF({ ...f, fecha: e.target.value })} />
        </label>
        <fieldset className="flex flex-col gap-1 md:col-span-2">
          <legend className="text-[11px] font-semibold text-muted-foreground">Sentido</legend>
          <div className="flex flex-wrap gap-x-4 text-sm">
            {SENTIDOS_RESPUESTA.map((s) => (
              <label key={s.valor} className="flex min-h-9 cursor-pointer items-center gap-2">
                <input type="radio" name="sentido" className="h-4 w-4" checked={f.sentido === s.valor} onChange={() => setF({ ...f, sentido: s.valor })} />
                {s.texto}
              </label>
            ))}
          </div>
          {f.sentido === SENTIDO_SIN_FONDO && (
            <p className="m-0 text-xs text-muted-foreground">El organismo contestó sin resolver lo pedido: el comparendo sigue esperando y podrás registrar la siguiente respuesta.</p>
          )}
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
        {dp.carta && dp.carta.total > 1 && (
          <p className="text-xs text-muted-foreground md:col-span-2">
            Queda solo en este comparendo. Si el organismo respondió por varios de la carta,{" "}
            <Link href={rutaCartaDelComparendo(dp.carta.id, ctx.detalle.id)} prefetch={false} className="font-semibold text-flit-brand-ink underline">
              regístrala desde la carta
            </Link>
            .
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

/** La carta sale entera: lo que le falte se hace en su ficha, y aquí va el enlace. null = nada pendiente, o sin permiso. */
function pendienteDeCarta(dp: NonNullable<ContextoDetalle["detalle"]["dp"]>, puede: (permiso: string) => boolean, llegoRespuesta: boolean, pagado: boolean): string | null {
  const { carta } = dp;
  if (!carta) return null;
  // Por uno pagado no se insiste.
  if (venceSinRespuesta(dp, diaColombia())) return !llegoRespuesta && !pagado && puede(permisoDeEnvio(carta.total)) ? "Ver la carta vencida" : null;
  if (!seGestionaEnLaCarta(dp)) return null;
  if (dp.estado === "PorRadicar") return puede(P.dpEnviar) ? "Radicar la carta" : null;
  if (dp.estado !== "EnvioFallido") return null;
  if (carta.reintentable) return puede(permisoDeEnvio(carta.total)) ? "Reintentar desde la carta" : null;
  return puede(P.dpEnviar) ? "Descartar la carta y armar otra" : null;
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
  const [correoConfirmable, setCorreoConfirmable] = useState<CorreoOrganismo | null>(null);
  const [anular, setAnular] = useState<QueAnular | null>(null);
  const [reintentando, setReintentando] = useState(false);
  if (!capacidades(ctx.sesion).derechosPeticion) return null;

  if (!d.dp) {
    if (!tienePermiso(ctx.sesion, P.dpGenerar)) return null;
    // Inactivo o pagado: no se puede generar, pero el panel explica por qué en vez de dejar el bloque vacío.
    return d.activo && !d.pagado ? <ArmarDesdeDetalle ctx={ctx} /> : <PanelAlegar ctx={ctx} />;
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

  const { carta } = d.dp;
  const enLaCarta = seGestionaEnLaCarta(d.dp);
  const puedeReintentar = !enLaCarta && d.dp.estado === "EnvioFallido" && tienePermiso(ctx.sesion, P.dpEnviar);
  // Con una respuesta en el buzón se registra primero: la insistencia afirma que no contestaron.
  const enSuFicha = pendienteDeCarta(d.dp, (p) => tienePermiso(ctx.sesion, p), !!correoConfirmable, d.pagado);
  // Frente 2: también sobre una respuesta automática (por confirmar o confirmada); la de una persona no se reemplaza.
  const puedeResponder = puedeRegistrarRespuestaDp(d) && tienePermiso(ctx.sesion, P.dpResponder);
  const puedeConfirmar = d.dp.respuesta?.sentido === SENTIDO_POR_CONFIRMAR && tienePermiso(ctx.sesion, P.dpResponder);
  // HU #15208: la API dice si hay algo que anular; el permiso es solo de administración y el SuperAdmin solo lee
  // (tienePermiso le da todo, por eso se mira soloLectura aquí también).
  const anulador = !ctx.soloLectura && tienePermiso(ctx.sesion, P.dpAnular);
  const puedeAnularRespuesta = anulador && !!d.dp.puedeAnularRespuesta;
  const puedeAnularConfirmacion = anulador && !!d.dp.puedeAnularConfirmacion;
  const hayBotones = puedeReintentar || !!enSuFicha || puedeResponder || puedeConfirmar || puedeAnularRespuesta || puedeAnularConfirmacion;
  const conCorreos = d.dp.estado === "Enviado" || d.dp.estado === "Respondido";
  if (!hayBotones && !conCorreos) return null;

  return (
    <div className="flex flex-col gap-3">
      {conCorreos && (
        <CorreosOrganismo
          // Al registrar o anular una respuesta cambia cuáles correos siguen sin registrar.
          key={`${d.dp.respuesta?.respuestaRegistradaEn}:${d.dp.respuesta?.respuestaArchivoId}`}
          origen={{ tipo: "comparendo", id: d.id }}
          puedeRegistrar={puedeResponder}
          puedeDesasociar={tienePermiso(ctx.sesion, P.dpResponder)}
          hrefCarta={carta && carta.total > 1 ? rutaCartaDelComparendo(carta.id, d.id) : undefined}
          onConfirmar={(correo) => setResponder(correo)}
          onConfirmable={setCorreoConfirmable}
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
          {carta && enSuFicha && (
            <Link href={rutaCartaDelComparendo(carta.id, d.id)} prefetch={false} className={BOTON_PRIMARIO_CLS}>
              {enSuFicha}
            </Link>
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
