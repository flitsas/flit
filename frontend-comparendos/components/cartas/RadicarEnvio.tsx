"use client";

import { useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { useToast } from "@/components/Toast";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, FECHA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { SelectorArchivo } from "@/components/ui/SelectorArchivo";
import { ApiError } from "@/lib/api";
import type { DatosRadicacion, MedioRadicacion } from "@/lib/cartasDp";
import { MEDIO_RADICACION } from "@/lib/etiquetas";
import { diaColombia } from "@/lib/format/date";
import { erroresRadicacion, medioInicial, MEDIOS_A_MANO, SOPORTE_ACCEPT } from "@/lib/gestionCarta";

/**
 * Lo que FLIT no puede enviar por correo lo radica una persona: aquí dice cuándo, por dónde y con qué número. Sirve igual para la
 * carta y para una insistencia.
 */
export function RadicarEnvio({ envio, organismo, radicar, onHecho, onCerrar }: {
  envio: { radicado: string; canal: string; creadaEn: string };
  organismo: string;
  radicar: (datos: DatosRadicacion) => Promise<unknown>;
  onHecho: () => void;
  onCerrar: () => void;
}) {
  const toast = useToast();
  const hoy = diaColombia();
  const desde = diaColombia(envio.creadaEn);
  const [f, setF] = useState<DatosRadicacion>({ fecha: hoy, radicadoOrganismo: "", medio: medioInicial(envio.canal), soporte: null });
  const [ocupado, setOcupado] = useState(false);
  const [intentos, setIntentos] = useState(0);
  const [error, setError] = useState<{ mensaje: string; disponible: boolean } | null>(null);
  const errores = erroresRadicacion(f, desde, hoy);

  const guardar = async () => {
    setIntentos((n) => n + 1);
    if (errores.length > 0) return;
    setOcupado(true);
    setError(null);
    try {
      await radicar(f);
      toast.show("Radicación registrada: ya corre el plazo del organismo.", "success");
      onHecho();
      onCerrar();
    } catch (e) {
      setError(e instanceof ApiError ? { mensaje: e.message, disponible: e.status !== 501 } : { mensaje: "Se perdió la conexión. Cierra y mira si la radicación quedó registrada antes de intentar de nuevo.", disponible: false });
      onHecho();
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
      size="lg"
      title="Registrar la radicación"
      description={<>{organismo} · <span className="whitespace-nowrap">{envio.radicado}</span></>}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={guardar} disabled={ocupado || error?.disponible === false}>
            {ocupado ? "Guardando…" : "Registrar radicación"}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className={ETIQUETA_CLS}>
            Número de radicado del organismo
            <input className={INPUT_CLS} value={f.radicadoOrganismo} maxLength={60} autoComplete="off" onChange={(e) => setF({ ...f, radicadoOrganismo: e.target.value })} />
          </label>
          <label className={ETIQUETA_CLS}>
            Fecha en que la radicaste
            <input className={FECHA_CLS} type="date" min={desde} max={hoy} value={f.fecha} onChange={(e) => setF({ ...f, fecha: e.target.value })} />
          </label>
          <label className={ETIQUETA_CLS}>
            Por dónde
            <select className={INPUT_CLS} value={f.medio} onChange={(e) => setF({ ...f, medio: e.target.value as MedioRadicacion })}>
              {MEDIOS_A_MANO.map((m) => (
                <option key={m} value={m}>
                  {MEDIO_RADICACION[m]}
                </option>
              ))}
            </select>
          </label>
          <div className={ETIQUETA_CLS}>
            Constancia (PDF o imagen)
            <SelectorArchivo archivo={f.soporte} accept={SOPORTE_ACCEPT} texto="Elegir archivo" onCambio={(soporte) => setF({ ...f, soporte })} />
          </div>
        </div>
        <p className="text-xs text-muted-foreground">Desde esa fecha corre el plazo para que el organismo responda, y la constancia lo prueba.</p>
        {intentos > 0 && errores.length > 0 && (
          <AvisoVisible vez={intentos}>
            <InlineAlert tone="warning" compact>
              {errores.join(" ")}
            </InlineAlert>
          </AvisoVisible>
        )}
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
