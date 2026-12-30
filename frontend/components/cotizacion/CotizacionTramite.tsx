"use client";

import { useCallback, useEffect, useRef } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { useConsultaMode } from "@/components/operacion/ConsultaModeContext";
import { SeccionCargando } from "@/components/operacion/detalle/primitivos";
import { useFamilyAccess } from "@/hooks/useFamilyAccess";
import { empresaDeLaPeticion } from "@/lib/api/empresa-activa";
import type { ProcedureFamily } from "@/lib/api/types/procedure-parametrization";
import { COPY_SECCION_FUERA_DE_ALCANCE } from "@/lib/tramites/network-scope";
import { CotizacionResultado } from "./CotizacionResultado";
import { SECUNDARIO_CLS } from "./piezas";
import { claveCotizacion, useCotizacionTramite, type AvisoCotizacion } from "./useCotizacionTramite";

export interface CotizacionTramiteProps {
  instanceId: string;
  /** Empresa del trámite, cuando no es la de la sesión. */
  tenantId?: string;
  /** Estado del trámite; `null` mientras no se conoce. Solo se cotiza en borrador. */
  estado: string | null;
  /** Familia del tipo, para el permiso de crear. Sin ella no se ofrece cotizar. */
  familia: ProcedureFamily | null;
  readOnly: boolean;
  procedureTypeId?: string;
  nivelTitulo: 4 | 5;
  /** Señal para volver a leer: cada valor distinto lo pide una vez. */
  recarga?: number;
}

export const ACCION_CLS = "self-start max-lg:min-h-11 max-sm:w-full";
export const BLOQUEADO_CLS =
  "aria-disabled:cursor-not-allowed aria-disabled:bg-[color:var(--kit-gris)] aria-disabled:hover:brightness-100 aria-disabled:active:translate-y-0";

export function desplazarAlAviso(aviso: HTMLElement) {
  const reducido = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches;
  aviso.scrollIntoView?.({ block: "nearest", behavior: reducido ? "auto" : "smooth" });
}

function Aviso({ aviso, leyendo, onPulsar }: { aviso: AvisoCotizacion; leyendo: boolean; onPulsar: () => void }) {
  return (
    <InlineAlert tone={aviso.tono} vivo={!aviso.discreto}>
      <p>{aviso.mensaje}</p>
      {aviso.boton && (
        <Button size="sm" variant="secondary" className={`mt-2 ${ACCION_CLS}`} cargando={leyendo} onClick={onPulsar}>
          {aviso.boton.texto}
        </Button>
      )}
    </InlineAlert>
  );
}

function Cotizacion({
  instanceId,
  tenantId,
  estado,
  familia,
  readOnly,
  procedureTypeId,
  nivelTitulo,
  recarga,
}: CotizacionTramiteProps) {
  const { canCreate } = useFamilyAccess();
  const raiz = useRef<HTMLDivElement>(null);
  const boton = useRef<HTMLDivElement>(null);
  const zonaAviso = useRef<HTMLDivElement>(null);
  const titulo = useRef<HTMLHeadingElement>(null);
  /** Dónde estaba el foco justo antes de mostrar un resultado. */
  const previo = useRef<{ dentro: boolean; enBoton: boolean; pedidoPorUsuario: boolean } | null>(null);

  const antesDeCambiar = useCallback((pedidoPorUsuario: boolean) => {
    const activo = document.activeElement;
    previo.current = {
      dentro: raiz.current?.contains(activo) ?? false,
      enBoton: boton.current?.contains(activo) ?? false,
      pedidoPorUsuario,
    };
  }, []);
  const { vista, cotizar, pulsarAviso } = useCotizacionTramite({
    instanceId,
    tenantId,
    estado,
    recarga,
    antesDeCambiar,
  });
  const { cotizacion, aviso, espera, exito, leyendo, retirado } = vista;

  useEffect(() => {
    const antes = previo.current;
    previo.current = null;
    if (!antes) return;
    if (aviso && antes.pedidoPorUsuario && zonaAviso.current) desplazarAlAviso(zonaAviso.current);
    // El foco solo se mueve si estaba aquí: al resultado nuevo, o a lo que quede si desapareció lo que lo tenía.
    const perdido = antes.dentro && !raiz.current?.contains(document.activeElement);
    if (perdido || (exito && antes.enBoton)) {
      ((aviso && !aviso.discreto && zonaAviso.current) || titulo.current || raiz.current)?.focus();
    }
  }, [vista, aviso, exito]);

  const permitido = estado === "borrador" && !readOnly && !retirado && familia !== null && canCreate(familia);
  const conocida = cotizacion !== undefined && !aviso?.sinCotizar;
  const puedeCotizar = permitido && conocida && (cotizacion === null || cotizacion.canRequote);
  const bloqueado = Boolean(aviso?.esperaSegundos);
  const avisoVisible = aviso && (
    <Aviso aviso={aviso} leyendo={leyendo} onPulsar={() => aviso.boton && pulsarAviso(aviso.boton)} />
  );

  return (
    <div
      ref={raiz}
      tabIndex={-1}
      className="flex min-w-0 flex-col gap-3 text-sm text-[color:var(--di-text-primary)] focus:outline-none"
    >
      {cotizacion === null && !espera && conocida && (
        <div>
          <p>{permitido ? "Este trámite todavía no tiene cotización." : "Este trámite no tiene cotización."}</p>
          {permitido && (
            <p className={SECUNDARIO_CLS}>Consulta el RUNT, el avalúo y los comparendos para calcular el costo.</p>
          )}
        </div>
      )}
      <div className="flex flex-col gap-1">
        <div ref={boton} className="flex flex-col gap-1 empty:hidden">
          {puedeCotizar && (
            <Button
              size="sm"
              className={`${ACCION_CLS} ${BLOQUEADO_CLS}`}
              cargando={espera !== null}
              aria-disabled={bloqueado || undefined}
              onClick={cotizar}
            >
              {espera ? "Cotizando…" : cotizacion ? "Recotizar" : "Cotizar"}
            </Button>
          )}
          {puedeCotizar && cotizacion && (
            <p className={SECUNDARIO_CLS}>Si cambias los datos del trámite, vuelve a cotizar.</p>
          )}
        </div>
        {/* Siempre montada: una región que aparece junto con su texto puede no anunciarse. */}
        <div role="status" aria-atomic="true">
          {espera && <p>Consultando RUNT, avalúo y comparendos. Puede tardar hasta un minuto.</p>}
          {espera?.larga && <p>Sigue en proceso. No cierres esta ventana.</p>}
          {exito && <p>Cotización actualizada.</p>}
          {aviso?.discreto && avisoVisible}
        </div>
      </div>
      <div ref={zonaAviso} tabIndex={-1} className="focus:outline-none empty:hidden">
        {!aviso?.discreto && avisoVisible}
      </div>
      {cotizacion === undefined && !aviso && !espera && <SeccionCargando etiqueta="Cargando la cotización" />}
      {espera && !cotizacion && (
        // La espera ya se anuncia arriba.
        <div aria-hidden="true">
          <SeccionCargando etiqueta="Rubros de la cotización" filas={5} />
        </div>
      )}
      {espera && cotizacion && <p className="font-semibold">Esta es la cotización anterior.</p>}
      {cotizacion && (
        <CotizacionResultado
          resultado={cotizacion}
          contexto="tramite"
          nivelTitulo={nivelTitulo}
          procedureTypeId={procedureTypeId}
          tituloRef={titulo}
        />
      )}
    </div>
  );
}

/**
 * Cotización de un trámite: la lee al abrir y solo cotiza con el botón (HU #15307 y #15308). No interviene en la
 * radicación. En modo consulta no llama a la API: el trámite es de otra empresa de la red.
 */
export function CotizacionTramite(props: CotizacionTramiteProps) {
  const consultaMode = useConsultaMode();
  if (consultaMode) {
    return (
      <p className="text-xs text-muted-foreground" role="status">
        {COPY_SECCION_FUERA_DE_ALCANCE}
      </p>
    );
  }
  // La empresa que viaja, no la recibida: el Resumen la toma de la activa y el detalle la pasa explícita.
  const tenantId = empresaDeLaPeticion(props.tenantId);
  return <Cotizacion {...props} tenantId={tenantId} key={claveCotizacion(props.instanceId, tenantId)} />;
}
