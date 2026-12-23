"use client";

import { useEffect, useEffectEvent, useRef, useState } from "react";
import { useRouter } from "next/navigation";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { BOTON_REINTENTAR_CLS, TARJETA_CLS } from "@/components/comun/estilos";
import { hrefConEmpresa } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";
import { obtenerTrabajoCarga, reintentarTrabajoCarga } from "@/lib/flota/api";
import type { TrabajoCarga } from "@/lib/flota/tipos";
import { formatoCifra } from "@/lib/liquidaciones/formato";

/** Sondeo del trabajo de carga (plan 1b): cada 2 s, el doble si no cambió, hasta 10 s. */
export const SONDEO_TRABAJO_INICIAL_MS = 2_000;
export const SONDEO_TRABAJO_MAXIMO_MS = 10_000;

export const MENSAJE_TRABAJO_RESPALDO = "No se pudo procesar el archivo. Vuelve a cargarlo.";

type Estado = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; trabajo: TrabajoCarga };

/**
 * A5: progreso del trabajo de carga masiva en el detalle del lote. Mientras el trabajo esté PENDIENTE o PROCESANDO se
 * muestra la barra «Cargando placas: N de M» y se sondea; en LISTA avisa con `onLista`; en ERROR, el mensaje en español
 * del servidor y «Reintentar carga» (vuelve a la carga masiva). Un fallo de red del sondeo no corta la barra: reintenta.
 */
export function ProgresoCarga({ trabajoId, empresa, onLista }: { trabajoId: string; empresa: string | null; onLista: () => void }) {
  const router = useRouter();
  const [estado, setEstado] = useState<Estado>({ tipo: "cargando" });
  const retraso = useRef(SONDEO_TRABAJO_INICIAL_MS);
  const ultimo = useRef("");
  const [vuelta, setVuelta] = useState(0);
  const lista = useEffectEvent(onLista);

  useEffect(() => {
    const control = new AbortController();
    const pedir = () =>
      obtenerTrabajoCarga(trabajoId, { empresa, signal: control.signal }).then(
        (trabajo) => {
          if (control.signal.aborted) return;
          const serial = JSON.stringify(trabajo);
          retraso.current = serial === ultimo.current ? Math.min(retraso.current * 2, SONDEO_TRABAJO_MAXIMO_MS) : SONDEO_TRABAJO_INICIAL_MS;
          ultimo.current = serial;
          setEstado({ tipo: "listo", trabajo });
          if (trabajo.estado === "LISTA") lista();
          else if (trabajo.estado !== "ERROR") setVuelta((n) => n + 1);
        },
        (e: unknown) => {
          if (control.signal.aborted) return;
          retraso.current = Math.min(retraso.current * 2, SONDEO_TRABAJO_MAXIMO_MS);
          setEstado((actual) => (actual.tipo === "listo" ? actual : { tipo: "error", texto: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.") }));
          setVuelta((n) => n + 1);
        },
      );
    const t = vuelta === 0 ? null : setTimeout(() => void pedir(), retraso.current);
    if (vuelta === 0) void pedir();
    return () => {
      if (t) clearTimeout(t);
      control.abort();
    };
  }, [trabajoId, empresa, vuelta]);

  // A4: un trabajo `reintentable` se reanuda en el servidor (POST …/reintentar); si no, se vuelve a la carga masiva.
  const reintentarCarga = () => {
    if (estado.tipo === "listo" && estado.trabajo.reintentable) {
      reintentarTrabajoCarga(trabajoId, { empresa }).then(
        (trabajo) => {
          setEstado({ tipo: "listo", trabajo });
          setVuelta((n) => n + 1);
        },
        () => router.push(hrefConEmpresa("/liquidaciones/masiva", empresa)),
      );
      return;
    }
    router.push(hrefConEmpresa("/liquidaciones/masiva", empresa));
  };

  if (estado.tipo === "cargando") return <VehicleLoader label="Consultando la carga…" />;
  if (estado.tipo === "error") {
    return (
      <InlineAlert tone="error" title="No se pudo consultar la carga">
        {estado.texto}
      </InlineAlert>
    );
  }
  const { trabajo } = estado;
  if (trabajo.estado === "ERROR") {
    return (
      <InlineAlert
        tone="error"
        title="La carga no terminó"
        action={
          <button type="button" onClick={reintentarCarga} className={BOTON_REINTENTAR_CLS}>
            Reintentar carga
          </button>
        }
      >
        {trabajo.mensajeAmigable?.trim() || trabajo.mensaje?.trim() || MENSAJE_TRABAJO_RESPALDO}
      </InlineAlert>
    );
  }
  const texto = `Cargando placas: ${formatoCifra(trabajo.procesadas)} de ${formatoCifra(trabajo.total)}`;
  return (
    <section aria-label="Carga de placas" className={`${TARJETA_CLS} flex flex-col gap-2`}>
      <BarraProgreso etiqueta="Cargando placas" valor={trabajo.procesadas} maximo={Math.max(trabajo.total, 1)} textoValor={texto} />
      <p className="text-sm text-flit-primary" aria-live="polite" aria-atomic="true">
        {texto}
      </p>
    </section>
  );
}
