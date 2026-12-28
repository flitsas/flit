"use client";

import { useState, type ReactNode } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PELIGRO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { MOTIVO_MAXIMO, textoQuedanLibres } from "@/lib/gestionCarta";

const RADICADO_CLS = "whitespace-nowrap font-mono font-semibold";

/** Pide el motivo antes de algo que cambia en qué va una carta. Si falla, lo dice ahí mismo y la ficha se vuelve a leer. */
function PedirMotivo({ titulo, accion, haciendo, hecho, ejemplo, que, pedir, onHecho, onCerrar, children }: {
  titulo: string;
  accion: string;
  haciendo: string;
  hecho: string;
  ejemplo: string;
  /** De qué se perdió la pista si se cae la conexión: «la carta», «la insistencia». */
  que: string;
  pedir: (motivo: string) => Promise<unknown>;
  onHecho: (logrado: boolean) => void;
  onCerrar: () => void;
  children: ReactNode;
}) {
  const toast = useToast();
  const [motivo, setMotivo] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<{ mensaje: string; otraVez: boolean } | null>(null);

  const confirmar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await pedir(motivo.trim());
      toast.show(hecho, "success");
      onHecho(true);
      onCerrar();
    } catch (e) {
      setError(e instanceof ApiError ? { mensaje: e.message, otraVez: true } : { mensaje: `Se perdió la conexión. Cierra y mira en qué quedó ${que}.`, otraVez: false });
      onHecho(false);
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal
      icono="radicacion"
      open
      onClose={onCerrar}
      busy={ocupado}
      title={titulo}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Volver
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} onClick={confirmar} disabled={ocupado || !motivo.trim() || error?.otraVez === false}>
            {ocupado ? haciendo : accion}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        {children}
        <label className={ETIQUETA_CLS}>
          Motivo
          <input className={INPUT_CLS} value={motivo} maxLength={MOTIVO_MAXIMO} placeholder={ejemplo} onChange={(e) => setMotivo(e.target.value)} />
        </label>
        {error && (
          <AvisoVisible>
            <InlineAlert tone="error" compact>
              <span className="break-words">{error.mensaje}</span>
            </InlineAlert>
          </AvisoVisible>
        )}
      </div>
    </Modal>
  );
}

/** La salida de lo que nunca llegó al organismo: la carta suelta sus comparendos y la insistencia deja armar otra. No se deshace. */
export function DescartarEnvio({ que, envio, quedaPorQuien = true, descartar, onHecho, onCerrar }: {
  que: "carta" | "insistencia";
  envio: { radicado: string; estado: string; total: number };
  /** Falso = ningún comparendo de la carta espera respuesta: no se promete otra insistencia. */
  quedaPorQuien?: boolean;
  descartar: (motivo: string) => Promise<unknown>;
  onHecho: (descartada: boolean) => void;
  onCerrar: () => void;
}) {
  return (
    <PedirMotivo
      titulo={`¿Descartar esta ${que}?`}
      accion={`Descartar ${que}`}
      haciendo="Descartando…"
      hecho={que === "carta" ? "Carta descartada." : "Insistencia descartada."}
      ejemplo="Por ejemplo: el organismo cambió de correo"
      que={`la ${que}`}
      pedir={descartar}
      onHecho={onHecho}
      onCerrar={onCerrar}
    >
      <p>
        {que === "carta" ? `${textoQuedanLibres(envio.total)} para otra carta y` : quedaPorQuien ? "Podrás armar otra insistencia y" : "La insistencia"} <span className={RADICADO_CLS}>{envio.radicado}</span> no se vuelve a usar. No se puede deshacer.
      </p>
      {envio.estado === "PorRadicar" && <p>Si ya la radicaste en el organismo, no la descartes: registra la radicación.</p>}
    </PedirMotivo>
  );
}

/** Alguien registró la radicación de otra carta, o con otra fecha u otro número: mientras siga así, corre un plazo que no es. */
export function AnularRadicacion({ radicado, anular, onHecho, onCerrar }: { radicado: string; anular: (motivo: string) => Promise<unknown>; onHecho: (anulada: boolean) => void; onCerrar: () => void }) {
  return (
    <PedirMotivo
      titulo="¿Anular la radicación?"
      accion="Anular la radicación"
      haciendo="Anulando…"
      hecho="Radicación anulada. Vuelve a estar por radicar."
      ejemplo="Por ejemplo: la constancia era de otra carta"
      que="la radicación"
      pedir={anular}
      onHecho={onHecho}
      onCerrar={onCerrar}
    >
      <p>
        Es para corregir una que se registró mal. <span className={RADICADO_CLS}>{radicado}</span> vuelve a «Por radicar» con el mismo documento y el plazo del organismo deja de correr hasta que registres la correcta.
      </p>
    </PedirMotivo>
  );
}
