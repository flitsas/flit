"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { claveCotizacion, respuestaPerdida } from "@/components/cotizacion/useCotizacionTramite";
import { leerConciliaciones, registrarFactura, type ReconciliationHistoryDto } from "@/lib/api/tramites-conciliacion";
import {
  CONFLICTO,
  errorAlRegistrar,
  errorDeLectura,
  leerFactura,
  SIN_COMPROBAR,
  SIN_RESPUESTA,
  type EfectoError,
} from "./conciliacion-textos";

type Historial = ReconciliationHistoryDto;

/** Cómo termina una petición. Sin `historial`, se conserva el que se veía. */
interface Desenlace {
  historial?: Historial;
  /** La lectura falló: no se sabe qué hay. Se muestra en lugar del aviso. */
  errorLectura?: { mensaje: string; reintentar: boolean };
  aviso?: string;
  efecto?: EfectoError;
  exito?: boolean;
  /** Envío que no se sabe si quedó: no se puede registrar otro. */
  sinComprobar?: Envio;
  /** Lo que muestra la tarjeta de cotización quedó viejo. */
  cambio?: boolean;
}

interface Envio {
  /** Historial que veía el usuario al enviar. */
  anterior: Historial;
  factura: number;
  texto: string;
}

interface Peticion extends Envio {
  inicio: number;
  promesa: Promise<Desenlace>;
}

/** Dónde está el foco justo antes de mostrar un resultado. */
export interface Foco {
  /** En la tarjeta. */
  dentro: boolean;
  /** En ninguna parte. */
  perdido: boolean;
  enCampo: boolean;
  enAviso: boolean;
}

export interface VistaConciliacion {
  /** `undefined` mientras no se conoce. */
  historial: Historial | undefined;
  errorLectura: Desenlace["errorLectura"] | null;
  /** `anunciar`: `false` si el foco va al aviso, que ya lo lee. `n` distingue un aviso del siguiente. */
  aviso: { mensaje: string; anunciar: boolean; n: number } | null;
  /** El servidor ya dijo que no se puede registrar; `prohibido`, además, que no se puede ver el historial. */
  retirado: boolean;
  prohibido: boolean;
  exito: boolean;
  /** Envío cuya suerte no se conoce. */
  sinComprobar: Envio | null;
  comprobando: boolean;
  /** El usuario pidió releer: la tarjeta no desaparece aunque no haya nada que mostrar. */
  pedida: boolean;
  espera: { inicio: number; larga: boolean } | null;
  texto: string;
  /** `anunciar`: `false` si el foco va al campo, que ya lo lee. `n` cambia en cada envío con error. */
  errorCampo: { mensaje: string; anunciar: boolean; n: number } | null;
  /** A dónde llevar el foco. Cada resultado trae un objeto nuevo. */
  foco: { destino: "titulo" | "aviso" | "campo" } | null;
}

const MS_ESPERA_LARGA = 10_000;

/**
 * Registros en curso por empresa y trámite. Cambiar de pestaña no los aborta: al volver, la tarjeta se une al suyo en vez
 * de dejar enviar otro. Solo en memoria, y se borra al terminar.
 */
const enCurso = new Map<string, Peticion>();

/** Tarjetas montadas por empresa y trámite. */
const montadas = new Map<string, number>();
/**
 * Registros que no terminaron bien sin ninguna tarjeta que lo mostrara. Se guardan por empresa y trámite, solo en memoria,
 * hasta que se muestran al volver.
 */
const sinMostrar = new Map<string, { texto: string; desenlace: Desenlace }>();

export const vigenteDe = (h: Historial | undefined) => h?.items.find((i) => i.isCurrent) ?? null;

async function leer(instanceId: string, tenantId: string | undefined): Promise<Desenlace> {
  try {
    return { historial: await leerConciliaciones(instanceId, tenantId) };
  } catch (err) {
    return { errorLectura: errorDeLectura(err) };
  }
}

/** Después de perder la respuesta: solo lee. */
async function comprobar(instanceId: string, tenantId: string | undefined, envio: Envio): Promise<Desenlace> {
  const { historial } = await leer(instanceId, tenantId);
  if (!historial) return { aviso: SIN_COMPROBAR, sinComprobar: envio };
  const vigente = vigenteDe(historial);
  if ((vigente?.id ?? null) === (vigenteDe(envio.anterior)?.id ?? null)) return { historial, aviso: SIN_RESPUESTA };
  if (vigente?.invoiceAmountCop === envio.factura) return { historial, exito: true, cambio: true };
  return { historial, aviso: CONFLICTO.mensaje, efecto: CONFLICTO.efecto, cambio: true };
}

/** Lee y, si un registro falló sin que nadie lo viera, lo cuenta con los datos actuales. */
async function leerYAvisar(clave: string, instanceId: string, tenantId: string | undefined): Promise<Desenlace> {
  const desenlace = sinMostrar.get(clave)?.desenlace;
  if (!desenlace) return leer(instanceId, tenantId);
  // La cotización se montó a la vez y ya leyó lo último: `cambio` sobra.
  if (desenlace.sinComprobar) {
    const { anterior } = desenlace.sinComprobar;
    return { historial: anterior, ...(await comprobar(instanceId, tenantId, desenlace.sinComprobar)), cambio: false };
  }
  return { ...desenlace, errorLectura: undefined, ...(await leer(instanceId, tenantId)), cambio: false };
}

/** El POST va una sola vez; todo lo demás son lecturas. */
async function registrar(
  instanceId: string,
  tenantId: string | undefined,
  quoteId: string,
  envio: Envio,
): Promise<Desenlace> {
  try {
    const historial = await registrarFactura(
      instanceId,
      {
        quoteId,
        currentReconciliationId: vigenteDe(envio.anterior)?.id ?? null,
        invoiceAmountCop: envio.factura,
      },
      tenantId,
    );
    return { historial, exito: true, cambio: true };
  } catch (err) {
    if (respuestaPerdida(err)) return comprobar(instanceId, tenantId, envio);
    const { mensaje, efecto } = errorAlRegistrar(err);
    const desenlace: Desenlace = { aviso: mensaje, efecto };
    if (efecto !== "conflicto" && efecto !== "releer_y_retirar") return desenlace;
    const lectura = await leer(instanceId, tenantId);
    // Sin campo, basta el motivo. Tras un conflicto hay que ver lo que cambió antes de registrar de nuevo.
    if (efecto === "releer_y_retirar") return { ...desenlace, historial: lectura.historial };
    return { ...desenlace, ...lectura, cambio: true };
  }
}

/**
 * Lectura y registro de las conciliaciones de un trámite. Quien lo usa monta uno por `claveCotizacion`: con otra clave se
 * desmonta, y lo que llegue tarde no aparece en otro trámite ni en otra empresa. `mirarFoco` y `onCambio` deben ser
 * estables.
 */
export function useConciliacion({
  instanceId,
  tenantId,
  estado,
  mirarFoco,
  onCambio,
}: {
  instanceId: string;
  tenantId?: string;
  estado: string | null;
  mirarFoco: () => Foco;
  /** La cotización debe volver a leerse. */
  onCambio: () => void;
}) {
  const clave = claveCotizacion(instanceId, tenantId);
  const [vista, setVista] = useState<VistaConciliacion>(() => {
    const peticion = enCurso.get(clave);
    return {
      historial: peticion?.anterior,
      errorLectura: null,
      aviso: null,
      retirado: false,
      prohibido: false,
      exito: false,
      sinComprobar: null,
      comprobando: false,
      pedida: false,
      espera: peticion ? { inicio: peticion.inicio, larga: false } : null,
      texto: (peticion ?? sinMostrar.get(clave))?.texto ?? "",
      errorCampo: null,
      foco: null,
    };
  });
  /** Cambia al desmontar, con cada lectura y con cada resultado: lo pedido antes ya no se muestra. */
  const turno = useRef(0);
  const montaje = useRef(0);

  const mostrar = useCallback(
    (d: Desenlace) => {
      turno.current += 1;
      if (!d.errorLectura) sinMostrar.delete(clave);
      const { dentro: enTarjeta, perdido, enCampo, enAviso } = mirarFoco();
      // Abrir la tarjeta no toma el foco; el resultado de una acción sí lo recupera si se había perdido.
      const dentro = enTarjeta || (perdido && (d.exito === true || d.aviso !== undefined));
      const deCampo = d.efecto === "campo";
      const retirado = d.efecto === "retirar" || d.efecto === "releer_y_retirar" || d.efecto === "prohibir";
      const conAviso = d.aviso !== undefined && !deCampo && !d.errorLectura;
      const destino = (historial: Historial | undefined): "titulo" | "aviso" | "campo" | null => {
        if (!dentro) return null;
        if (d.exito) return "titulo";
        if (deCampo) return "campo";
        const quedaCampo = !retirado && !d.errorLectura && Boolean(historial?.canReconcile);
        if (quedaCampo && !enAviso) return null;
        return conAviso ? "aviso" : "titulo";
      };
      setVista((v) => {
        const historial = d.errorLectura ? undefined : (d.historial ?? v.historial);
        const a = destino(historial);
        return {
          historial,
          errorLectura: d.errorLectura ?? null,
          aviso: conAviso ? { mensaje: d.aviso!, anunciar: a !== "aviso", n: (v.aviso?.n ?? 0) + 1 } : null,
          retirado,
          prohibido: d.efecto === "prohibir",
          exito: Boolean(d.exito),
          sinComprobar: d.sinComprobar ?? null,
          comprobando: false,
          pedida: v.pedida,
          espera: null,
          texto: d.exito ? "" : v.texto,
          errorCampo: deCampo
            ? { mensaje: d.aviso!, anunciar: enCampo || !dentro, n: (v.errorCampo?.n ?? 0) + 1 }
            : null,
          foco: a && { destino: a },
        };
      });
      if (d.cambio) onCambio();
    },
    [clave, mirarFoco, onCambio],
  );

  const mostrarLectura = useCallback(
    async (pedir: () => Promise<Desenlace>) => {
      turno.current += 1;
      const mio = turno.current;
      const desenlace = await pedir();
      // Con un registro en curso, manda su resultado.
      if (mio === turno.current && !enCurso.has(clave)) mostrar(desenlace);
    },
    [clave, mostrar],
  );

  const seguir = useCallback(
    async (peticion: Peticion) => {
      const mio = montaje.current;
      const desenlace = await peticion.promesa;
      if (mio === montaje.current) mostrar(desenlace);
    },
    [mostrar],
  );

  useEffect(() => {
    montadas.set(clave, (montadas.get(clave) ?? 0) + 1);
    const peticion = enCurso.get(clave);
    if (peticion) void seguir(peticion);
    else void mostrarLectura(() => leerYAvisar(clave, instanceId, tenantId));
    return () => {
      const quedan = (montadas.get(clave) ?? 1) - 1;
      if (quedan > 0) montadas.set(clave, quedan);
      else montadas.delete(clave);
      montaje.current += 1;
      turno.current += 1;
    };
  }, [clave, instanceId, tenantId, seguir, mostrarLectura]);

  const estadoLeido = useRef(estado);
  useEffect(() => {
    const antes = estadoLeido.current;
    estadoLeido.current = estado;
    if (antes && estado && antes !== estado) void mostrarLectura(() => leerYAvisar(clave, instanceId, tenantId));
  }, [estado, clave, instanceId, tenantId, mostrarLectura]);

  const inicio = vista.espera?.inicio;
  useEffect(() => {
    if (inicio === undefined) return;
    const reloj = setTimeout(
      () => setVista((v) => (v.espera ? { ...v, espera: { ...v.espera, larga: true } } : v)),
      Math.max(0, inicio + MS_ESPERA_LARGA - Date.now()),
    );
    return () => clearTimeout(reloj);
  }, [inicio]);

  return {
    vista,
    escribir: (texto: string) => setVista((v) => ({ ...v, texto, errorCampo: null, exito: false })),
    marcarError: (mensaje: string, anunciar: boolean) =>
      setVista((v) => ({ ...v, errorCampo: { mensaje, anunciar, n: (v.errorCampo?.n ?? 0) + 1 }, exito: false })),
    registrar: () => {
      // El registro se consulta y se llena en el mismo clic: el segundo no alcanza a enviar otro POST.
      const { historial, sinComprobar, texto } = vista;
      const leido = leerFactura(texto);
      if (enCurso.has(clave) || sinComprobar || !historial?.quote || leido.tipo === "error") return;
      const envio: Envio = { anterior: historial, factura: leido.valor, texto };
      const peticion: Peticion = {
        ...envio,
        inicio: Date.now(),
        promesa: registrar(instanceId, tenantId, historial.quote.id, envio)
          .then((desenlace) => {
            if (!desenlace.exito && !montadas.has(clave)) sinMostrar.set(clave, { texto, desenlace });
            return desenlace;
          })
          .finally(() => enCurso.delete(clave)),
      };
      enCurso.set(clave, peticion);
      setVista((v) => ({
        ...v,
        aviso: null,
        errorCampo: null,
        exito: false,
        espera: { inicio: peticion.inicio, larga: false },
      }));
      void seguir(peticion);
    },
    comprobarDeNuevo: () => {
      const { sinComprobar, comprobando } = vista;
      if (!sinComprobar || comprobando) return;
      setVista((v) => ({ ...v, comprobando: true }));
      void mostrarLectura(() => comprobar(instanceId, tenantId, sinComprobar));
    },
    reintentarLectura: () => {
      setVista((v) => ({ ...v, errorLectura: null, pedida: true }));
      void mostrarLectura(() => leerYAvisar(clave, instanceId, tenantId));
    },
  };
}
