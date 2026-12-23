"use client";

import { useId, useState, type FormEvent } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Interruptor } from "@flit/ui/Interruptor";
import { AYUDA_CLS, CAMPO_CLS, CAMPO_INVALIDO_CLS, ERROR_CLS, ETIQUETA_CLS } from "@/components/comun/estilos";
import {
  ERRORES_CONFIGURACION,
  FRECUENCIAS_RELIQUIDACION,
  UMBRAL_POR_DEFECTO,
  guardarConfiguracionOperativa,
  type ConfiguracionImpuestos,
} from "@/lib/configuracion/api";
import { campoDeError, mensajeErrorFijo } from "@/lib/errores";

export const AVISO_CUPO = "Consume cupo del proveedor";

export interface PestanaAlertasProps {
  configuracion: ConfiguracionImpuestos;
  puedeEditar: boolean;
  empresa: string | null;
  onGuardado: (configuracion: ConfiguracionImpuestos) => void;
}

/**
 * G8: Configuración › Alertas. Minutos para considerar detenido un reproceso (G4, entero ≥ 1) y la reliquidación después
 * del vencimiento (G7, D17: desactivada por defecto; quien la activa elige la frecuencia). Se guarda con PUT /configuracion
 * reenviando los demás campos de la operativa tal como llegaron. Sin impuestos.configuracion.editar: solo lectura.
 */
export function PestanaAlertas({ configuracion, puedeEditar, empresa, onGuardado }: PestanaAlertasProps) {
  const id = useId();
  const op = configuracion.operativa;
  const inicial = {
    umbral: String(op.umbralReprocesoDetenidoMinutos ?? UMBRAL_POR_DEFECTO),
    activa: op.reliquidacionProgramada?.activa === true,
    frecuencia: String(op.reliquidacionProgramada?.frecuenciaDias ?? 7),
  };
  const [umbral, setUmbral] = useState(inicial.umbral);
  const [activa, setActiva] = useState(inicial.activa);
  const [frecuencia, setFrecuencia] = useState(inicial.frecuencia);
  const [errorUmbral, setErrorUmbral] = useState<string | null>(null);
  const [errorGuardar, setErrorGuardar] = useState<string | null>(null);
  const [guardado, setGuardado] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const bloqueado = !puedeEditar || guardando;

  async function guardar(ev: FormEvent) {
    ev.preventDefault();
    if (guardando) return;
    setGuardado(false);
    setErrorGuardar(null);
    const n = Number(umbral.trim());
    if (!umbral.trim() || !Number.isInteger(n) || n < 1) {
      setErrorUmbral(ERRORES_CONFIGURACION.UMBRAL_INVALIDO);
      return;
    }
    setErrorUmbral(null);
    setGuardando(true);
    try {
      const nueva = await guardarConfiguracionOperativa(
        { ...op, umbralReprocesoDetenidoMinutos: n, reliquidacionProgramada: { activa, frecuenciaDias: activa ? Number(frecuencia) : null } },
        empresa,
      );
      setGuardado(true);
      onGuardado(nueva);
    } catch (e) {
      const texto = mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.", ERRORES_CONFIGURACION);
      if (campoDeError(e) === "umbralReprocesoDetenidoMinutos") setErrorUmbral(texto);
      else setErrorGuardar(texto);
    } finally {
      setGuardando(false);
    }
  }

  return (
    <form noValidate onSubmit={(ev) => void guardar(ev)} className="flex flex-col gap-5" aria-label="Configuración de alertas">
      {!puedeEditar && (
        <InlineAlert tone="info" title="Solo lectura" vivo={false}>
          Puedes ver la configuración, pero no cambiarla.
        </InlineAlert>
      )}
      <div className="flex max-w-md flex-col gap-1">
        <label htmlFor={`${id}-umbral`} className={ETIQUETA_CLS}>
          Minutos para considerar detenido un reproceso
        </label>
        <input
          id={`${id}-umbral`}
          type="number"
          inputMode="numeric"
          min={1}
          step={1}
          value={umbral}
          onChange={(e) => setUmbral(e.target.value)}
          disabled={bloqueado}
          aria-invalid={errorUmbral ? true : undefined}
          aria-describedby={[`${id}-umbral-ayuda`, errorUmbral ? `${id}-umbral-error` : null].filter(Boolean).join(" ")}
          className={`${CAMPO_CLS} ${CAMPO_INVALIDO_CLS} tabular-nums`}
        />
        <p id={`${id}-umbral-ayuda`} className={AYUDA_CLS}>
          Un reproceso sin respuesta por más de estos minutos aparece en Alertas. Por defecto, 15.
        </p>
        {errorUmbral && (
          <p id={`${id}-umbral-error`} className={ERROR_CLS}>
            {errorUmbral}
          </p>
        )}
      </div>
      <div className="flex max-w-xl flex-col gap-2">
        <div className="flex items-center gap-3">
          <Interruptor id={`${id}-reliquidar`} checked={activa} onChange={setActiva} disabled={bloqueado} aria-labelledby={`${id}-reliquidar-etiqueta`} aria-describedby={`${id}-reliquidar-ayuda`} />
          <span id={`${id}-reliquidar-etiqueta`} className={ETIQUETA_CLS}>
            Reliquidar después del vencimiento
          </span>
        </div>
        <p id={`${id}-reliquidar-ayuda`} className={AYUDA_CLS}>
          Vuelve a liquidar las placas con deuda abierta cuya fecha límite del recibo ya pasó. Las placas sin fecha límite del portal no entran.
        </p>
        {activa ? (
          <>
            <div className="flex max-w-xs flex-col gap-1">
              <label htmlFor={`${id}-frecuencia`} className={ETIQUETA_CLS}>
                Frecuencia
              </label>
              <select id={`${id}-frecuencia`} value={frecuencia} onChange={(e) => setFrecuencia(e.target.value)} disabled={bloqueado} className={CAMPO_CLS}>
                {FRECUENCIAS_RELIQUIDACION.map((d) => (
                  <option key={d} value={String(d)}>
                    {d === 1 ? "Cada día" : `Cada ${d} días`}
                  </option>
                ))}
              </select>
            </div>
            <InlineAlert tone="warning" vivo={false}>
              {AVISO_CUPO}
            </InlineAlert>
          </>
        ) : null}
      </div>
      {errorGuardar && (
        <InlineAlert tone="error" title="No se guardó la configuración">
          {errorGuardar}
        </InlineAlert>
      )}
      <div role="status" aria-live="polite" aria-atomic="true">
        {guardado && (
          <InlineAlert tone="success" vivo={false}>
            Configuración guardada.
          </InlineAlert>
        )}
      </div>
      {puedeEditar && (
        <div className="flex justify-end">
          <Button type="submit" size="sm" cargando={guardando}>
            Guardar configuración
          </Button>
        </div>
      )}
    </form>
  );
}
