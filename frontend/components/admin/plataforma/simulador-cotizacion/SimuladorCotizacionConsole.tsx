"use client";

import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { flushSync } from "react-dom";
import { useCarga } from "@/components/admin/transit-offices/tarifario/useCarga";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { CotizacionResultado } from "@/components/cotizacion/CotizacionResultado";
import type { RotuloComprador } from "@/components/cotizacion/DetalleComparendos";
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
  mensajeDeLimite,
  NOTA_SIMULACION,
  prepararSimulacion,
  VALORES_VACIOS,
  type CampoSimulador,
  type ErroresSimulador,
  type ErrorSimulacion,
  type ValoresSimulador,
} from "./simulador-textos";

const ESPERA_LARGA_MS = 25_000;

/** Límite de simulaciones: hasta cuándo se espera y los segundos que faltan, para el texto. */
interface Limite {
  hasta: number;
  restan: number;
}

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
  const [limite, setLimite] = useState<Limite | null>(null);

  useEffect(() => {
    // Antes de que el navegador guarde la página para el botón Atrás; por eso no puede esperar al siguiente render.
    const alSalir = () => flushSync(() => setVuelta((v) => ({ n: v.n + 1, enfocar: false })));
    window.addEventListener("pagehide", alSalir);
    return () => window.removeEventListener("pagehide", alSalir);
  }, []);

  const limitado = limite !== null;
  useEffect(() => {
    if (!limitado) return;
    // Se cuenta contra el reloj: en segundo plano o en la caché del botón Atrás los temporizadores se detienen.
    const actualizar = () => {
      const ahora = Date.now();
      setLimite((l) => {
        const restan = l ? Math.ceil((l.hasta - ahora) / 1000) : 0;
        return l && restan > 0 ? { ...l, restan } : null;
      });
    };
    const id = setInterval(actualizar, 1000);
    document.addEventListener("visibilitychange", actualizar);
    window.addEventListener("pageshow", actualizar);
    return () => {
      clearInterval(id);
      document.removeEventListener("visibilitychange", actualizar);
      window.removeEventListener("pageshow", actualizar);
    };
  }, [limitado]);
  const alLimite = useCallback(
    (segundos: number) => setLimite({ hasta: Date.now() + segundos * 1000, restan: segundos }),
    [],
  );

  const limpiar = useCallback(() => setVuelta((v) => ({ n: v.n + 1, enfocar: true })), []);

  return (
    <Simulacion
      key={vuelta.n}
      listas={{ tipos, gestoras }}
      enfocarPlaca={vuelta.enfocar}
      limite={limite}
      onLimite={alLimite}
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
  limite: Limite | null;
  onLimite: (segundos: number) => void;
  onLimpiar: () => void;
  onSinAcceso: () => void;
}) {
  const [valores, setValores] = useState<ValoresSimulador>(VALORES_VACIOS);
  const [errores, setErrores] = useState<ErroresSimulador>({});
  const [aviso, setAviso] = useState<ErrorSimulacion | null>(null);
  const [simulando, setSimulando] = useState(false);
  const [resultado, setResultado] = useState<{
    datos: QuoteSimulationDto;
    enviado: string;
    comprador: RotuloComprador;
  } | null>(null);
  const [foco, setFoco] = useState<{ destino: Destino; error?: string } | null>(
    enfocarPlaca ? { destino: "placa" } : null,
  );
  // Lo que el foco no alcanza a leer. Cada envío lo quita y lo vuelve a poner, para que se anuncie otra vez.
  // `deLimite`: vale mientras dure la espera del 429.
  const [anuncio, setAnuncio] = useState<{ texto: string; deLimite?: boolean } | null>(null);
  const peticion = useRef<AbortController | null>(null);
  const titulo = useRef<HTMLHeadingElement>(null);

  useEffect(() => () => peticion.current?.abort(), []);

  useEffect(() => {
    if (!foco) return;
    if (foco.destino === "resultado") {
      titulo.current?.focus({ preventScroll: true });
      titulo.current?.scrollIntoView?.({ block: "start" });
    } else if (foco.destino !== "simular") {
      const leido = enfocarCampo(foco.destino);
      const { error } = foco;
      // Hay que esperar al foco para saber si el lector leerá el error como descripción del campo.
      // eslint-disable-next-line react-hooks/set-state-in-effect
      if (error && !leido) setAnuncio({ texto: error });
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
    else if (error.esperaSegundos) {
      onLimite(error.esperaSegundos);
      setAnuncio({ texto: error.mensaje, deLimite: true });
    } else setAviso(error);
    if (error.recargar) listas[error.recargar].recargar();
    setFoco(error.campo ? { destino: error.campo, error: error.mensaje } : { destino: error.foco ?? "simular" });
  }

  async function enviar(e: FormEvent) {
    e.preventDefault();
    if (peticion.current || limite || tipos.datos?.length === 0 || gestoras.datos?.length === 0) return;
    setAviso(null);
    setAnuncio(null);
    setErrores(preparado.errores);
    if (!preparado.cuerpo) {
      const primero = CAMPOS.find((c) => preparado.errores[c]);
      if (primero) setFoco({ destino: primero, error: preparado.errores[primero] });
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
      setResultado({
        datos,
        enviado: JSON.stringify(preparado.cuerpo),
        // Se guarda con el resultado: el tipo del formulario puede cambiar después.
        comprador: valores.familia === "TRASPASO" ? "Comprador" : "Propietario",
      });
      setFoco({ destino: "resultado" });
    } catch (err) {
      if (control.signal.aborted) return;
      alFallar(err);
    }
    peticion.current = null;
    setSimulando(false);
  }

  return (
    <div className="flex flex-col gap-6">
      {anuncio && (!anuncio.deLimite || limite) && (
        <p role="alert" className="sr-only">
          {anuncio.texto}
        </p>
      )}
      <SimuladorForm
        valores={valores}
        errores={errores}
        listas={listas}
        enEspera={simulando}
        bloqueado={limite !== null}
        onValores={(cambio, campos) => {
          setAnuncio((a) => (a?.deLimite ? a : null));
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
          limite ? (
            // El tiempo cambia: si fuera una región viva, se anunciaría en cada cambio.
            <InlineAlert id={ID_AVISO} tone="error" vivo={false}>
              {mensajeDeLimite(limite.restan)}
            </InlineAlert>
          ) : (
            aviso && (
              <InlineAlert id={ID_AVISO} tone={aviso.tono}>
                {aviso.mensaje}
              </InlineAlert>
            )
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
            comprador={resultado.comprador}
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
