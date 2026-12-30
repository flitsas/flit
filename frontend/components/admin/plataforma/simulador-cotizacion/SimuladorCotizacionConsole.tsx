"use client";

import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { flushSync } from "react-dom";
import { useCarga } from "@/components/admin/transit-offices/tarifario/useCarga";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { CotizacionResultado } from "@/components/cotizacion/CotizacionResultado";
import {
  listarGestorasSimulables,
  listarTiposSimulables,
  simularCotizacion,
} from "@/lib/api/admin-plataforma-simulador";
import { esSinPermiso } from "@/lib/api/admin-ot-tarifario";
import type { QuoteSimulationDto } from "@/lib/api/tramites-cotizacion";
import { formatFechaHora } from "@/lib/format/date";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { enfocarCampo, ID_AVISO, ID_SIMULAR, SimuladorForm, type ListasSimulador } from "./SimuladorForm";
import {
  CAMPOS,
  errorAlSimular,
  NOTA_SIMULACION,
  prepararSimulacion,
  VALORES_VACIOS,
  type CampoSimulador,
  type ErroresSimulador,
  type ErrorSimulacion,
  type ValoresSimulador,
} from "./simulador-textos";

const ESPERA_LARGA_MS = 25_000;
/** `setTimeout` no admite más; una espera mayor se comprueba de nuevo con el siguiente envío. */
const MAX_TEMPORIZADOR_MS = 2_147_483_647;

/**
 * Simulador de cotización (HU #15311). Placa y documentos viven solo en el estado de {@link Simulacion}: `Limpiar` y
 * salir de la página la montan de nuevo, vacía (SG-9). Aquí queda lo que no tiene datos personales.
 */
export function SimuladorCotizacionConsole({
  onSinAcceso,
}: {
  /** El servidor negó el permiso (403). Debe ser estable. */
  onSinAcceso: () => void;
}) {
  const tipos = useCarga(listarTiposSimulables, onSinAcceso);
  const gestoras = useCarga(listarGestorasSimulables, onSinAcceso);
  const [vuelta, setVuelta] = useState({ n: 0, enfocar: false });
  const [limite, setLimite] = useState<ErrorSimulacion | null>(null);

  useEffect(() => {
    // Antes de que el navegador guarde la página para el botón Atrás; por eso no puede esperar al siguiente render.
    const alSalir = () => flushSync(() => setVuelta((v) => ({ n: v.n + 1, enfocar: false })));
    window.addEventListener("pagehide", alSalir);
    return () => window.removeEventListener("pagehide", alSalir);
  }, []);

  useEffect(() => {
    if (!limite?.esperaSegundos) return;
    const id = setTimeout(() => setLimite(null), Math.min(limite.esperaSegundos * 1000, MAX_TEMPORIZADOR_MS));
    return () => clearTimeout(id);
  }, [limite]);

  const limpiar = useCallback(() => setVuelta((v) => ({ n: v.n + 1, enfocar: true })), []);

  return (
    <Simulacion
      key={vuelta.n}
      listas={{ tipos, gestoras }}
      enfocarPlaca={vuelta.enfocar}
      limite={limite}
      onLimite={setLimite}
      onLimpiar={limpiar}
      onSinAcceso={onSinAcceso}
    />
  );
}

/** Un campo, el botón `Simular` si el foco se perdió, o el título del resultado. */
type Destino = CampoSimulador | "simular" | "resultado";

function Simulacion({
  listas,
  enfocarPlaca,
  limite,
  onLimite,
  onLimpiar,
  onSinAcceso,
}: {
  listas: ListasSimulador;
  enfocarPlaca: boolean;
  /** Límite de simulaciones con tiempo de espera: bloquea el botón. */
  limite: ErrorSimulacion | null;
  onLimite: (error: ErrorSimulacion) => void;
  onLimpiar: () => void;
  onSinAcceso: () => void;
}) {
  const [valores, setValores] = useState<ValoresSimulador>(VALORES_VACIOS);
  const [errores, setErrores] = useState<ErroresSimulador>({});
  const [aviso, setAviso] = useState<ErrorSimulacion | null>(null);
  const [simulando, setSimulando] = useState(false);
  const [resultado, setResultado] = useState<{ datos: QuoteSimulationDto; enviado: string } | null>(null);
  const [foco, setFoco] = useState<{ destino: Destino } | null>(enfocarPlaca ? { destino: "placa" } : null);
  const peticion = useRef<AbortController | null>(null);
  const titulo = useRef<HTMLHeadingElement>(null);

  useEffect(() => () => peticion.current?.abort(), []);

  useEffect(() => {
    if (!foco) return;
    if (foco.destino === "resultado") {
      titulo.current?.focus({ preventScroll: true });
      titulo.current?.scrollIntoView?.({ block: "start" });
    } else if (foco.destino !== "simular") {
      enfocarCampo(foco.destino);
    }
    // El control que tenía el foco pudo desaparecer con la espera.
    if (document.activeElement === document.body) document.getElementById(ID_SIMULAR)?.focus();
  }, [foco]);

  const { tipos, gestoras } = listas;
  const preparado = prepararSimulacion(valores, {
    tipo: Boolean(tipos.datos?.some((t) => t.id === valores.tipoId)),
    gestora: Boolean(gestoras.datos?.some((g) => g.id === valores.gestoraId)),
  });
  const cambiado = resultado !== null && JSON.stringify(preparado.cuerpo) !== resultado.enviado;

  function alFallar(err: unknown) {
    if (esSinPermiso(err)) return onSinAcceso();
    const error = errorAlSimular(err, valores);
    if (error.campo) setErrores({ [error.campo]: error.mensaje });
    else if (error.esperaSegundos) onLimite(error);
    else setAviso(error);
    if (error.recargar) listas[error.recargar].recargar();
    setFoco({ destino: error.campo ?? error.foco ?? "simular" });
  }

  async function enviar(e: FormEvent) {
    e.preventDefault();
    if (peticion.current || limite || tipos.datos?.length === 0 || gestoras.datos?.length === 0) return;
    setAviso(null);
    setErrores(preparado.errores);
    if (!preparado.cuerpo) {
      const primero = CAMPOS.find((c) => preparado.errores[c]);
      if (primero) setFoco({ destino: primero });
      return;
    }
    // La referencia bloquea un segundo envío antes del nuevo render.
    const control = new AbortController();
    peticion.current = control;
    setSimulando(true);
    setResultado(null);
    try {
      const datos = await simularCotizacion(preparado.cuerpo, control.signal);
      if (control.signal.aborted) return;
      setResultado({ datos, enviado: JSON.stringify(preparado.cuerpo) });
      setFoco({ destino: "resultado" });
    } catch (err) {
      if (control.signal.aborted) return;
      alFallar(err);
    }
    peticion.current = null;
    setSimulando(false);
  }

  const avisoVisible = aviso ?? limite;
  return (
    <div className="flex flex-col gap-6">
      <SimuladorForm
        valores={valores}
        errores={errores}
        listas={listas}
        enEspera={simulando}
        bloqueado={limite !== null}
        onValores={(cambio, campos) => {
          setValores((v) => ({ ...v, ...cambio }));
          setErrores((previos) => {
            const quedan = { ...previos };
            for (const c of campos) delete quedan[c];
            return quedan;
          });
        }}
        onError={(campo, mensaje) => setErrores((previos) => ({ ...previos, [campo]: mensaje }))}
        onEnviar={enviar}
        onLimpiar={onLimpiar}
        aviso={
          avisoVisible && (
            <InlineAlert id={ID_AVISO} tone={avisoVisible.tono}>
              {avisoVisible.mensaje}
            </InlineAlert>
          )
        }
      />
      <div role="status" aria-atomic="true" className="text-sm text-[color:var(--di-text-primary)] empty:hidden">
        {simulando && <TextoEspera />}
        {cambiado && (
          <InlineAlert vivo={false}>Cambiaste los datos. Vuelve a simular para actualizar el resultado.</InlineAlert>
        )}
      </div>
      {simulando && <Esqueleto />}
      {!simulando && !resultado && (
        <EstadoVacio titulo="Aún no hay simulación." mensaje="Completa los datos y pulsa Simular." />
      )}
      {resultado && (
        <section aria-labelledby="sim-resultado" className="flex min-w-0 flex-col gap-3">
          <div className="flex flex-col gap-1">
            <h2
              id="sim-resultado"
              ref={titulo}
              tabIndex={-1}
              className="scroll-mt-24 text-lg font-semibold text-[color:var(--di-heading)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
            >
              Resultado de la simulación
            </h2>
            <p className="text-sm text-[color:var(--di-text-primary)] [overflow-wrap:anywhere]">
              {[
                resultado.datos.procedureType.name,
                resultado.datos.company.name,
                formatFechaHora(resultado.datos.simulatedAt),
              ].join(" · ")}
            </p>
            <p className="text-xs text-[color:var(--di-text-tertiary)]">{NOTA_SIMULACION}</p>
          </div>
          <CotizacionResultado
            resultado={resultado.datos}
            contexto="simulacion"
            nivelTitulo={3}
            procedureTypeId={resultado.datos.procedureType.id}
          />
        </section>
      )}
    </div>
  );
}

function TextoEspera() {
  const [larga, setLarga] = useState(false);
  useEffect(() => {
    const id = setTimeout(() => setLarga(true), ESPERA_LARGA_MS);
    return () => clearTimeout(id);
  }, []);
  return (
    <>
      <p>Consultando RUNT, avalúo y comparendos. Puede tardar hasta un minuto.</p>
      {larga && <p>Sigue en proceso. No cierres esta ventana.</p>}
    </>
  );
}

/** Ocupa el lugar del total y de los dos grupos de rubros. */
function Esqueleto() {
  const bloque = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-sunken)]";
  return (
    <div data-parte="esqueleto" aria-hidden="true" className="flex flex-col gap-4 motion-safe:animate-pulse">
      <div className={`h-28 ${bloque}`} />
      <div className="grid gap-4 lg:grid-cols-2">
        <div className={`h-52 ${bloque}`} />
        <div className={`h-52 ${bloque}`} />
      </div>
    </div>
  );
}
