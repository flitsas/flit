"use client";

import { useEffect, useState } from "react";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { Interruptor } from "@flit/ui/Interruptor";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { BarraConfiguracion } from "@/components/configuracion/BarraConfiguracion";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import {
  cargarEntregas, cargarSoloFlotas, cargarWebhook, consultarExternas, consultarImpuestoExterno, textoResultadoImpuesto, guardarSoloFlotas, guardarWebhook, textoResultadoExterno, urlWebhookValida,
  type EntregaWebhook, type EstadoSoloFlotas, type EstadoWebhook,
} from "@/lib/flota/integraciones";

const error = (e: unknown, texto: string) => (e instanceof ApiError ? e.message : texto);

/** /integraciones : consulta externa de comparendos («Solo Flotas») y webhook de avisos. Ambos vienen apagados. */
export function IntegracionesVista({
  puedeGestionar,
  seccion = "todas",
}: {
  puedeGestionar: boolean;
  seccion?: "todas" | "consultas" | "webhooks";
}) {
  const toast = useToast();
  const [solo, setSolo] = useState<EstadoSoloFlotas | null>(null);
  const [hook, setHook] = useState<EstadoWebhook | null>(null);
  const [entregas, setEntregas] = useState<EntregaWebhook[]>([]);
  const [url, setUrl] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [secreto, setSecreto] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarSoloFlotas(control.signal).then(setSolo).catch(() => undefined);
    if (puedeGestionar) {
      cargarWebhook(control.signal).then((w) => { setHook(w); setUrl(w.url ?? ""); }).catch(() => undefined);
      cargarEntregas(control.signal).then((r) => setEntregas(r.filas)).catch(() => undefined);
    }
    return () => control.abort();
  }, [puedeGestionar]);

  const alternarSolo = async () => {
    if (!solo) return;
    setOcupado(true);
    try {
      await guardarSoloFlotas(!solo.habilitada);
      setSolo({ ...solo, habilitada: !solo.habilitada });
    } catch (e) { toast.show(error(e, "No se pudo guardar."), "error"); } finally { setOcupado(false); }
  };

  const consultar = async () => {
    setOcupado(true);
    try {
      toast.show(textoResultadoExterno(await consultarExternas()));
      setSolo(await cargarSoloFlotas());
    } catch (e) { toast.show(error(e, "No se pudo consultar."), "error"); } finally { setOcupado(false); }
  };

  const consultarImpuesto = async () => {
    setOcupado(true);
    try {
      toast.show(textoResultadoImpuesto(await consultarImpuestoExterno()));
      setSolo(await cargarSoloFlotas());
    } catch (e) { toast.show(error(e, "No se pudo consultar el impuesto."), "error"); } finally { setOcupado(false); }
  };

  const guardarHook = async (habilitado: boolean, regenerar = false) => {
    if (habilitado && !urlWebhookValida(url)) { toast.show("La URL debe ser https y pública.", "error"); return; }
    setOcupado(true);
    try {
      const r = await guardarWebhook(habilitado, url, regenerar);
      setSecreto(r.secreto);
      setHook({ disponible: true, habilitado: r.habilitado, url: r.url, tieneSecreto: true });
      toast.show("Webhook guardado.");
    } catch (e) { toast.show(error(e, "No se pudo guardar el webhook."), "error"); } finally { setOcupado(false); }
  };

  const mostrarConsultas = seccion === "todas" || seccion === "consultas";
  const mostrarWebhooks = seccion === "todas" || seccion === "webhooks";
  const titulo =
    seccion === "consultas"
      ? "Consultas externas (Solo Flotas)"
      : seccion === "webhooks"
        ? "Integraciones y Webhooks"
        : "Integraciones";
  const descripcion =
    seccion === "consultas"
      ? "Consulta de comparendos e impuesto vehicular en fuentes externas cuando la compañía usa Solo Flotas."
      : seccion === "webhooks"
        ? "Envío en tiempo real de avisos de la flota a tu sistema con firma HMAC-SHA256."
        : "Consulta externa de comparendos y envío de avisos a tu sistema.";

  return (
    <div className="flex w-full flex-col gap-5 pb-8">
      <CabeceraModulo titulo={titulo} descripcion={descripcion} />
      <BarraConfiguracion />
      <div className="grid w-full gap-6 lg:grid-cols-2">
        {mostrarConsultas ? (
        <section aria-label="Solo Flotas" className="flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="flex items-center justify-between gap-2">
            <h2 className="text-sm font-semibold">Comparendos e impuestos por consulta externa (Solo Flotas)</h2>
            {solo && <StatusBadge tone={solo.habilitada ? "success" : "neutral"} label={solo.habilitada ? "Activo" : "Inactivo"} />}
          </div>
          {!solo ? <p className="text-sm">Cargando…</p> : !solo.disponible ? <p className="text-sm" role="status">No está disponible en este ambiente.</p> : (
            <>
              <p className="text-sm text-[color:var(--di-text-secondary)]">Si tu compañía no tiene el producto Comparendos, Flotas puede consultar los comparendos de tus placas en la fuente externa. Cada consulta usa cupo: hasta {solo.topeDiario.toLocaleString("es-CO")} por día; hoy van {solo.consumoHoy.toLocaleString("es-CO")}. Un resultado se reutiliza {solo.vigenciaHoras} horas.</p>
              <div className="flex flex-col gap-2 rounded-[9px] border border-[color:var(--di-divider)] bg-[var(--di-surface)] p-3.5">
                <div className="flex items-center justify-between text-xs">
                  <span className="font-medium text-[color:var(--di-text-secondary)]">Cupo diario consumido</span>
                  <span className="font-semibold tabular-nums">
                    {solo.consumoHoy.toLocaleString("es-CO")} / {solo.topeDiario.toLocaleString("es-CO")}
                  </span>
                </div>
                <BarraProgreso etiqueta="Cupo diario consumido" valor={solo.consumoHoy} maximo={solo.topeDiario} />
              </div>
              <div className="flex items-center justify-between gap-3">
                <span className="text-sm font-medium">Activar consultas externas para mi compañía</span>
                <Interruptor checked={solo.habilitada} disabled={!puedeGestionar || ocupado} onChange={() => void alternarSolo()} aria-label="Activar consultas externas" />
              </div>
              {solo.habilitada && puedeGestionar ? <div className="flex flex-wrap gap-2"><Button variant="secondary" onClick={() => void consultar()} cargando={ocupado}>Consultar comparendos ahora</Button>{solo.impuestoDisponible ? <Button variant="secondary" onClick={() => void consultarImpuesto()} disabled={ocupado}>Consultar impuesto ahora</Button> : null}</div> : null}
            </>
          )}
        </section>
        ) : null}
        {mostrarWebhooks && puedeGestionar ? (
          <section aria-label="Webhook" className="flex flex-col gap-3">
            <h2 className="font-semibold">Webhook de avisos</h2>
            {!hook ? <p className="text-sm">Cargando…</p> : !hook.disponible ? <p className="text-sm" role="status">No está disponible en este ambiente.</p> : (
              <>
                <p className="text-sm">Enviamos cada aviso nuevo a tu URL con una firma HMAC-SHA256 en <code>X-Flotas-Signature</code> (sobre <code>marca.cuerpo</code>, con la marca en <code>X-Flotas-Timestamp</code>). Si tu servidor no responde 2xx, reintentamos hasta 6 veces.</p>
                <label className="flex flex-col gap-1 text-sm">
                  URL de destino (https)
                  <input type="url" value={url} onChange={(e) => setUrl(e.target.value)} className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 py-2" />
                </label>
                {secreto ? <p role="alert" className="rounded border p-2 text-sm">Guarda este secreto ahora; no se volverá a mostrar: <code>{secreto}</code></p> : null}
                <div className="flex flex-wrap gap-2">
                  <Button onClick={() => void guardarHook(true)} cargando={ocupado}>{hook.habilitado ? "Guardar" : "Guardar y activar"}</Button>
                  {hook.habilitado ? <Button variant="ghost" onClick={() => void guardarHook(false)} disabled={ocupado}>Desactivar</Button> : null}
                  {hook.tieneSecreto ? <Button variant="ghost" onClick={() => void guardarHook(hook.habilitado, true)} disabled={ocupado}>Regenerar secreto</Button> : null}
                </div>
                {entregas.length > 0 ? (
                  <ul className="flex flex-col gap-1 text-sm" aria-label="Últimas entregas">
                    {entregas.map((e) => (
                      <li key={e.id} className="flex items-center gap-2">
                        <StatusBadge tone={e.estado === "entregado" ? "success" : e.estado === "fallido" ? "danger" : "warning"} label={e.estado} />
                        <span>{e.intentos} intento(s){e.ultimoCodigo ? ` · HTTP ${e.ultimoCodigo}` : ""}</span>
                      </li>
                    ))}
                  </ul>
                ) : null}
              </>
            )}
          </section>
        ) : null}
      </div>
    </div>
  );
}
