"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { cotizarTramite, leerCotizacion, type QuoteDto } from "@/lib/api/tramites-cotizacion";
import { errorAlCotizar, errorDeLectura } from "./cotizacion-textos";

/** Botón del aviso. Los dos solo leen: `comprobar` además dice si la cotización perdida se guardó. */
export interface BotonAviso {
  texto: string;
  accion: "leer" | "comprobar";
}

export interface AvisoCotizacion {
  mensaje: string;
  tono: "error" | "info";
  boton?: BotonAviso;
  /** No se sabe cuál es la vigente: no se ofrece cotizar. */
  sinCotizar?: boolean;
  /** Salió al abrir o releer, no por una acción del usuario: se anuncia sin interrumpir. */
  discreto?: boolean;
  /** Segundos que el botón de cotizar queda bloqueado (429). */
  esperaSegundos?: number | null;
}

/** Cómo termina una petición. Sin `cotizacion`, se conserva la que se veía. */
interface Desenlace {
  cotizacion?: QuoteDto | null;
  aviso: AvisoCotizacion | null;
  exito?: boolean;
  retirar?: boolean;
}

interface Peticion {
  inicio: number;
  anterior: QuoteDto | null;
  promesa: Promise<Desenlace>;
}

export interface VistaCotizacion {
  /** `undefined` mientras no se conoce; `null` si el trámite no tiene. */
  cotizacion: QuoteDto | null | undefined;
  aviso: AvisoCotizacion | null;
  /** El servidor ya dijo que este usuario o este trámite no pueden cotizar. */
  retirado: boolean;
  exito: boolean;
  /** Lectura pedida con el botón del aviso. */
  leyendo: boolean;
  espera: { inicio: number; larga: boolean } | null;
}

const MS_ESPERA_LARGA = 25_000;
/** Tope de `setTimeout`: por encima se dispararía de inmediato. */
const MS_MAXIMO = 2_147_483_647;
const REINTENTAR: BotonAviso = { texto: "Reintentar", accion: "leer" };
const SIN_ACTUALIZAR: AvisoCotizacion = {
  mensaje: "No pudimos actualizar la cotización.",
  tono: "error",
  boton: REINTENTAR,
  sinCotizar: true,
};

/**
 * Cotizaciones en curso por empresa y trámite. Cada una paga consultas, así que salir de la pantalla no la aborta: al
 * volver, la pantalla se une a ella. Solo en memoria, y se borra al terminar.
 */
const enCurso = new Map<string, Peticion>();

export const claveCotizacion = (instanceId: string, tenantId?: string): string => `${tenantId ?? ""}|${instanceId}`;

/** Sin estado HTTP no hubo respuesta; 502 y 504 los da la pasarela. En los tres casos el servidor pudo haber guardado. */
export const respuestaPerdida = (err: unknown): boolean => {
  const { status } = (err ?? {}) as { status?: unknown };
  return typeof status !== "number" || status === 0 || status === 502 || status === 504;
};

async function leer(instanceId: string, tenantId: string | undefined): Promise<Desenlace> {
  try {
    return { cotizacion: await leerCotizacion(instanceId, { tenantId }), aviso: null };
  } catch (err) {
    const { mensaje, reintentar } = errorDeLectura(err);
    return { aviso: { mensaje, tono: "error", boton: reintentar ? REINTENTAR : undefined, sinCotizar: true } };
  }
}

async function comprobar(instanceId: string, tenantId: string | undefined, anterior: QuoteDto | null): Promise<Desenlace> {
  try {
    const cotizacion = await leerCotizacion(instanceId, { tenantId });
    if (cotizacion && cotizacion.id !== anterior?.id) return { cotizacion, aviso: null, exito: true };
    return {
      cotizacion,
      aviso: { mensaje: "No recibimos la respuesta. La cotización no cambió.", tono: "error" },
    };
  } catch {
    return {
      aviso: {
        mensaje: "No pudimos comprobar si la cotización se guardó.",
        tono: "error",
        boton: { texto: "Comprobar de nuevo", accion: "comprobar" },
        sinCotizar: true,
      },
    };
  }
}

/** El POST va una sola vez; todo lo demás son lecturas. */
async function cotizar(instanceId: string, tenantId: string | undefined, anterior: QuoteDto | null): Promise<Desenlace> {
  try {
    const cotizacion = await cotizarTramite(instanceId, anterior?.id ?? null, tenantId);
    return { cotizacion, aviso: null, exito: true };
  } catch (err) {
    if (respuestaPerdida(err)) return comprobar(instanceId, tenantId, anterior);
    const { mensaje, tono, accion, esperaSegundos } = errorAlCotizar(err, anterior !== null);
    const desenlace: Desenlace = {
      aviso: {
        mensaje,
        tono,
        esperaSegundos,
        boton: accion === "actualizar" ? { texto: "Actualizar", accion: "leer" } : undefined,
      },
      retirar: accion === "retirar" || accion === "releer_y_retirar",
    };
    if (accion !== "releer" && accion !== "releer_y_retirar") return desenlace;
    const { cotizacion, aviso } = await leer(instanceId, tenantId);
    if (aviso && accion === "releer") {
      return {
        aviso: { ...aviso, mensaje: "La cotización cambió, pero no pudimos cargarla.", boton: REINTENTAR },
      };
    }
    return { ...desenlace, cotizacion };
  }
}

/**
 * Lectura y cotización de un trámite. Abrir solo lee. Quien lo usa monta uno por `claveCotizacion`: con otra clave se
 * desmonta, y lo que llegue tarde no aparece en otro trámite ni en otra empresa.
 * `antesDeCambiar` se llama justo antes de mostrar un resultado; debe ser estable.
 */
export function useCotizacionTramite({
  instanceId,
  tenantId,
  estado,
  recarga,
  antesDeCambiar,
}: {
  instanceId: string;
  tenantId?: string;
  /** Estado del trámite; `null` mientras no se conoce. */
  estado: string | null;
  /** Cada valor distinto pide otra lectura, sin quitar lo que se ve. */
  recarga?: number;
  antesDeCambiar: (pedidoPorUsuario: boolean) => void;
}) {
  const clave = claveCotizacion(instanceId, tenantId);
  const [vista, setVista] = useState<VistaCotizacion>(() => {
    const peticion = enCurso.get(clave);
    return {
      cotizacion: peticion?.anterior,
      aviso: null,
      retirado: false,
      exito: false,
      leyendo: false,
      espera: peticion ? { inicio: peticion.inicio, larga: false } : null,
    };
  });
  /** Cambia al desmontar y con cada resultado: lo pedido antes ya no se muestra. */
  const turno = useRef(0);

  const mostrar = useCallback(
    (d: Desenlace, pedidoPorUsuario: boolean, esRecarga = false) => {
      turno.current += 1;
      antesDeCambiar(pedidoPorUsuario);
      setVista((v) => ({
        cotizacion: d.cotizacion === undefined ? v.cotizacion : d.cotizacion,
        // Si falla la recarga, la cotización sigue a la vista: el aviso no dice que no cargó.
        aviso: d.aviso && {
          ...(esRecarga && v.cotizacion !== undefined ? SIN_ACTUALIZAR : d.aviso),
          discreto: !pedidoPorUsuario,
        },
        retirado: v.retirado || Boolean(d.retirar),
        exito: Boolean(d.exito),
        leyendo: false,
        espera: null,
      }));
    },
    [antesDeCambiar],
  );

  const mostrarLectura = useCallback(
    async (lectura: Promise<Desenlace>, pedidoPorUsuario: boolean, esRecarga = false) => {
      const mio = turno.current;
      const desenlace = await lectura;
      // Con una cotización en curso, manda su resultado.
      if (mio === turno.current && !enCurso.has(clave)) mostrar(desenlace, pedidoPorUsuario, esRecarga);
    },
    [clave, mostrar],
  );

  const montaje = useRef(0);
  /** Petición que ya sigue esta vista: un doble clic no la sigue dos veces. */
  const seguida = useRef<Peticion | null>(null);
  const seguir = useCallback(
    async (peticion: Peticion) => {
      seguida.current = peticion;
      const mio = montaje.current;
      const desenlace = await peticion.promesa;
      if (mio === montaje.current) mostrar(desenlace, true);
    },
    [mostrar],
  );

  useEffect(() => {
    const peticion = enCurso.get(clave);
    if (peticion) void seguir(peticion);
    else void mostrarLectura(leer(instanceId, tenantId), false);
    return () => {
      montaje.current += 1;
      turno.current += 1;
    };
  }, [clave, instanceId, tenantId, seguir, mostrarLectura]);

  const estadoLeido = useRef(estado);
  useEffect(() => {
    const antes = estadoLeido.current;
    estadoLeido.current = estado;
    if (antes && estado && antes !== estado) void mostrarLectura(leer(instanceId, tenantId), false);
  }, [estado, instanceId, tenantId, mostrarLectura]);

  const recargaLeida = useRef(recarga);
  useEffect(() => {
    if (recargaLeida.current === recarga) return;
    recargaLeida.current = recarga;
    // Una cotización en curso ya trae lo último.
    if (enCurso.has(clave)) return;
    // Lo que se estuviera leyendo es anterior al cambio.
    turno.current += 1;
    void mostrarLectura(leer(instanceId, tenantId), false, true);
  }, [recarga, clave, instanceId, tenantId, mostrarLectura]);

  const inicio = vista.espera?.inicio;
  useEffect(() => {
    if (inicio === undefined) return;
    const reloj = setTimeout(
      () => setVista((v) => (v.espera ? { ...v, espera: { ...v.espera, larga: true } } : v)),
      Math.max(0, inicio + MS_ESPERA_LARGA - Date.now()),
    );
    return () => clearTimeout(reloj);
  }, [inicio]);

  const { aviso } = vista;
  useEffect(() => {
    if (!aviso?.esperaSegundos) return;
    const reloj = setTimeout(
      () => setVista((v) => (v.aviso === aviso ? { ...v, aviso: null } : v)),
      Math.min(aviso.esperaSegundos * 1000, MS_MAXIMO),
    );
    return () => clearTimeout(reloj);
  }, [aviso]);

  return {
    vista,
    cotizar: () => {
      // El registro se consulta y se llena en el mismo clic: el segundo no alcanza a enviar otro POST.
      // Si la petición es de otra pantalla del mismo trámite, esta se une a ella.
      const yaEnCurso = enCurso.get(clave);
      if (yaEnCurso && yaEnCurso === seguida.current) return;
      if (vista.cotizacion === undefined || aviso?.esperaSegundos) return;
      const anterior = vista.cotizacion;
      const peticion: Peticion = yaEnCurso ?? {
        inicio: Date.now(),
        anterior,
        promesa: cotizar(instanceId, tenantId, anterior).finally(() => enCurso.delete(clave)),
      };
      enCurso.set(clave, peticion);
      setVista((v) => ({
        ...v,
        aviso: null,
        exito: false,
        leyendo: false,
        espera: { inicio: peticion.inicio, larga: false },
      }));
      void seguir(peticion);
    },
    pulsarAviso: ({ accion }: BotonAviso) => {
      if (vista.leyendo) return;
      setVista((v) => ({ ...v, leyendo: true }));
      const anterior = vista.cotizacion ?? null;
      void mostrarLectura(
        accion === "leer" ? leer(instanceId, tenantId) : comprobar(instanceId, tenantId, anterior),
        true,
      );
    },
  };
}
