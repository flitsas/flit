"use client";

import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { Pestanas, type Pestana } from "@flit/ui/Pestanas";
import {
  parseProcedureMessageThreadId,
  procedureMessagesApi,
  ProcedureMessagesApiError,
  type ProcedureMessageItem,
  type ProcedureMessageSurface,
  type ProcedureMessageThreadCapability,
  type ProcedureMessageThreadId,
  type ProcedureMessageThreadResult,
} from "@/lib/api/procedure-messages";
import {
  MuroHilo,
  ROTULO_PESTANA,
  type MuroContraparte,
  type MuroHiloEstado,
  type MuroViewer,
} from "./MuroHilo";

export type { MuroViewer } from "./MuroHilo";

export interface TramiteMuroMensajesCardProps {
  /** ID de `tramites.procedure_instances`. */
  procedureInstanceId: string;
  /** Quién mira: decide las pestañas y los literales (spec-ui §1). */
  viewer: MuroViewer;
  /**
   * Ruta que se consume. Por defecto sale del viewer (gestor → gestor, cabeza → red, ot → ot,
   * superadmin → superadmin). El SuperAdmin en el hub OT pasa `"ot"` con su `transitOfficeId`.
   */
  surface?: ProcedureMessageSurface;
  /** Organismo explícito cuando el SuperAdmin consulta desde el hub OT. */
  transitOfficeId?: string | null;
  /** Solo lectura de la superficie (OT sin permiso de escritura). */
  readOnly?: boolean;
  /** Hilo del enlace profundo (`?hilo=`); inválido o no visible ⇒ se ignora (A-25). */
  initialHilo?: string | null;
}

const SUPERFICIE_POR_VIEWER: Record<MuroViewer, ProcedureMessageSurface> = {
  gestor: "gestor",
  "gestor-cabeza": "red",
  ot: "ot",
  superadmin: "superadmin",
};

/** Hilos que admite cada ruta (contrato §1), en el orden de spec-ui §1. */
const HILOS_POR_SUPERFICIE: Record<ProcedureMessageSurface, ProcedureMessageThreadId[]> = {
  gestor: ["gestor-organismo", "gestor-plataforma"],
  red: ["gestor-organismo", "gestor-plataforma"],
  ot: ["organismo-plataforma", "gestor-organismo"],
  superadmin: ["organismo-plataforma", "gestor-plataforma", "gestor-organismo"],
};

/** Contraparte de cada hilo según quién mira; `null` = hilo prohibido para ese viewer (G3/G5). */
function contraparteDe(viewer: MuroViewer, thread: ProcedureMessageThreadId): MuroContraparte | null {
  if (viewer === "gestor" || viewer === "gestor-cabeza") {
    if (thread === "gestor-organismo") return "organismo";
    if (thread === "gestor-plataforma") return "plataforma";
    return null;
  }
  if (viewer === "ot") {
    if (thread === "organismo-plataforma") return "plataforma";
    if (thread === "gestor-organismo") return "empresa";
    return null;
  }
  if (thread === "organismo-plataforma") return "organismo";
  if (thread === "gestor-plataforma") return "empresa";
  return "empresa-organismo";
}

/**
 * Pestañas = las que ofrece el servidor (SP-24) ∩ las que admite la ruta y el viewer. Si una
 * respuesta antigua no trae `availableThreads`, queda solo el hilo pedido.
 */
function pestanasDesde(
  data: ProcedureMessageThreadResult,
  pedido: ProcedureMessageThreadId,
  permitidos: ProcedureMessageThreadId[],
): ProcedureMessageThreadCapability[] {
  const ofrecidas = Array.isArray(data.availableThreads) ? data.availableThreads : [];
  const filtradas = ofrecidas.filter((c) => permitidos.includes(c.thread));
  if (filtradas.length > 0) return filtradas;
  return [
    {
      thread: pedido,
      readOnly: Boolean(data.readOnly),
      canPublish: data.canPublish,
      cannotPublishCode: data.cannotPublishCode ?? null,
    },
  ];
}

/**
 * Ola muro-gestor (HU 15076 A5 · 15077 A6 · 15081 B4 · 15082 B5) — tarjeta «Mensajes del trámite»
 * con un hilo por canal en pestañas del kit (`@flit/ui/Pestanas`).
 *
 * - Las pestañas salen de `availableThreads` del servidor, filtradas por la ruta: una pestaña que el
 *   actor no puede ver no existe en el DOM ni dispara petición (G3/G5, SP-24). Antes de la primera
 *   respuesta (o si falla) se pintan los hilos permitidos para la ruta y el viewer (UA-2).
 * - Carga perezosa: al abrir se pide solo el hilo activo; cada panel se pide la primera vez que se
 *   abre y conserva su estado al cambiar de pestaña (A-5). «Actualizar» recarga solo el activo.
 * - Una sola región viva por tarjeta (A-16). Tokens del kit; sin HEX (A-20).
 */
export function TramiteMuroMensajesCard(props: TramiteMuroMensajesCardProps) {
  const surface = props.surface ?? SUPERFICIE_POR_VIEWER[props.viewer];
  // Cambiar de trámite, ruta u organismo reinicia la tarjeta entera: ningún hilo de otro trámite
  // queda en pantalla mientras llega el nuevo.
  return (
    <TarjetaMuro
      key={`${props.procedureInstanceId}|${surface}|${props.transitOfficeId ?? ""}|${props.viewer}`}
      {...props}
      surface={surface}
    />
  );
}

function TarjetaMuro({
  procedureInstanceId,
  viewer,
  surface,
  transitOfficeId,
  readOnly = false,
  initialHilo,
}: TramiteMuroMensajesCardProps & { surface: ProcedureMessageSurface }) {
  const idBase = useId().replace(/[^a-zA-Z0-9_-]/g, "");
  const permitidos = useMemo(
    () => HILOS_POR_SUPERFICIE[surface].filter((t) => contraparteDe(viewer, t) !== null),
    [surface, viewer],
  );
  const porDefecto = permitidos[0];
  // Se lee una sola vez al montar: cambiar de pestaña no reescribe la URL ni vuelve a leerla (A-26).
  const [hiloDeEnlace] = useState<ProcedureMessageThreadId | null>(() => {
    const parsed = parseProcedureMessageThreadId(initialHilo);
    return parsed && permitidos.includes(parsed) ? parsed : null;
  });

  const [activo, setActivo] = useState<ProcedureMessageThreadId>(hiloDeEnlace ?? porDefecto);
  const [pestanas, setPestanas] = useState<ProcedureMessageThreadCapability[] | null>(null);
  const [hilos, setHilos] = useState<Partial<Record<ProcedureMessageThreadId, MuroHiloEstado>>>({});
  const [focoPanel, setFocoPanel] = useState<ProcedureMessageThreadId | null>(null);
  const [anuncio, setAnuncio] = useState({ texto: "", n: 0 });

  const sectionRef = useRef<HTMLElement | null>(null);
  const secuencia = useRef<Partial<Record<ProcedureMessageThreadId, number>>>({});
  const montado = useRef(true);
  const enlaceAplicado = useRef(false);

  useEffect(() => {
    montado.current = true;
    return () => {
      montado.current = false;
    };
  }, []);

  const cargar = useCallback(
    async (
      thread: ProcedureMessageThreadId,
      opciones: { marcarCargando?: boolean; enfocar?: boolean; desdeEnlace?: boolean } = {},
    ): Promise<"ok" | "descartado" | "error" | "obsoleto"> => {
      const n = (secuencia.current[thread] ?? 0) + 1;
      secuencia.current[thread] = n;
      if (opciones.marcarCargando) {
        setHilos((prev) => ({ ...prev, [thread]: { status: "loading", data: prev[thread]?.data ?? null } }));
      }
      try {
        const data = await procedureMessagesApi.listMessages(surface, procedureInstanceId, {
          thread,
          transitOfficeId,
        });
        if (!montado.current || secuencia.current[thread] !== n) return "obsoleto";
        setHilos((prev) => ({ ...prev, [thread]: { status: "ready", data } }));
        setPestanas((prev) => prev ?? pestanasDesde(data, thread, permitidos));
        if (opciones.enfocar) setFocoPanel(thread);
        return "ok";
      } catch (e) {
        if (!montado.current || secuencia.current[thread] !== n) return "obsoleto";
        // Un hilo del enlace que el servidor no reconoce (404) se ignora en silencio y se abre la
        // pestaña por defecto: nada revela que el hilo exista (A-25).
        if (
          opciones.desdeEnlace &&
          thread !== porDefecto &&
          e instanceof ProcedureMessagesApiError &&
          e.status === 404
        ) {
          setHilos((prev) => {
            const siguiente = { ...prev };
            delete siguiente[thread];
            return siguiente;
          });
          return "descartado";
        }
        setHilos((prev) => ({ ...prev, [thread]: { status: "error", data: prev[thread]?.data ?? null } }));
        return "error";
      }
    },
    [surface, procedureInstanceId, transitOfficeId, permitidos, porDefecto],
  );

  // Primera carga: solo el hilo activo.
  useEffect(() => {
    const primera = async () => {
      const r = await cargar(hiloDeEnlace ?? porDefecto, { desdeEnlace: hiloDeEnlace !== null });
      if (r === "descartado") {
        setActivo(porDefecto);
        await cargar(porDefecto);
      }
    };
    void primera();
  }, [cargar, hiloDeEnlace, porDefecto]);

  // Enlace profundo (A-24): al tener pestañas, se desplaza la tarjeta a la vista y se enfoca la pestaña.
  useEffect(() => {
    if (!pestanas || !hiloDeEnlace || enlaceAplicado.current) return;
    enlaceAplicado.current = true;
    const reducido =
      typeof window !== "undefined" &&
      typeof window.matchMedia === "function" &&
      window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    sectionRef.current?.scrollIntoView?.({ behavior: reducido ? "auto" : "smooth", block: "start" });
    sectionRef.current?.querySelector<HTMLElement>('[role="tab"][aria-selected="true"]')?.focus();
  }, [pestanas, hiloDeEnlace]);

  const cambiarPestana = (thread: ProcedureMessageThreadId) => {
    setActivo(thread);
    if (!hilos[thread]) {
      setHilos((prev) => ({ ...prev, [thread]: { status: "loading", data: null } }));
      void cargar(thread);
    }
    // A-22: en móvil la barra se desliza; la pestaña activa queda a la vista.
    requestAnimationFrame(() => {
      sectionRef.current
        ?.querySelector<HTMLElement>('[role="tab"][aria-selected="true"]')
        ?.scrollIntoView?.({ block: "nearest", inline: "nearest" });
    });
  };

  const anunciar = useCallback((texto: string) => {
    setAnuncio((prev) => ({ texto, n: prev.n + 1 }));
  }, []);

  const limpiarFoco = useCallback(() => setFocoPanel(null), []);

  const publicar = (thread: ProcedureMessageThreadId) => async (body: string): Promise<ProcedureMessageItem> => {
    if (surface === "red") throw new Error("La vista de red es de solo lectura.");
    const created = await procedureMessagesApi.publishMessage(surface, procedureInstanceId, body, {
      thread,
      transitOfficeId,
    });
    setHilos((prev) => {
      const actual = prev[thread];
      if (!actual?.data) return prev;
      return {
        ...prev,
        [thread]: { ...actual, data: { ...actual.data, messages: [...actual.data.messages, created] } },
      };
    });
    return created;
  };

  const editar =
    (thread: ProcedureMessageThreadId) =>
    async (messageId: string, body: string): Promise<ProcedureMessageItem> => {
      if (surface === "red") throw new Error("La vista de red es de solo lectura.");
      const updated = await procedureMessagesApi.editMessage(surface, procedureInstanceId, messageId, body, {
        thread,
        transitOfficeId,
      });
      setHilos((prev) => {
        const actual = prev[thread];
        if (!actual?.data) return prev;
        return {
          ...prev,
          [thread]: {
            ...actual,
            data: {
              ...actual.data,
              messages: actual.data.messages.map((m) => (m.id === updated.id ? updated : m)),
            },
          },
        };
      });
      return updated;
    };

  const estadoDe = (thread: ProcedureMessageThreadId): MuroHiloEstado =>
    hilos[thread] ?? { status: "loading", data: null };

  const panel = (thread: ProcedureMessageThreadId, compacta = false) => {
    const contraparte = contraparteDe(viewer, thread);
    if (!contraparte) return null;
    return (
      <MuroHilo
        viewer={viewer}
        contraparte={contraparte}
        estado={estadoDe(thread)}
        readOnly={readOnly}
        esSuperAdmin={viewer === "superadmin"}
        idBase={`${idBase}-${thread}`}
        compacta={compacta}
        enfocarAlCargar={focoPanel === thread}
        onEnfocado={limpiarFoco}
        onReintentar={() => void cargar(thread, { marcarCargando: true, enfocar: true })}
        onPublicar={publicar(thread)}
        onEditar={editar(thread)}
        onAnunciar={anunciar}
      />
    );
  };

  const estadoActivo = estadoDe(activo);
  const dataActiva = estadoActivo.status === "ready" ? estadoActivo.data : null;
  const referencia =
    dataActiva?.referenceNumber ??
    Object.values(hilos).find((h) => h?.data?.referenceNumber)?.data?.referenceNumber ??
    null;
  // A-14 (D-5): el gestor, antes de que el organismo reciba el trámite, ve una tarjeta compacta.
  const compacta =
    viewer === "gestor" &&
    dataActiva !== null &&
    !dataActiva.canPublish &&
    !dataActiva.readOnly &&
    dataActiva.cannotPublishCode === "organismo_no_asignado" &&
    dataActiva.messages.length === 0;

  // UA-2 (A-8): hasta la primera respuesta, la barra sale de los hilos permitidos para la ruta y el
  // viewer, así es operable mientras carga y si falla el hilo por defecto. Cuando llega
  // `availableThreads`, manda la intersección del servidor (G3/G5): nunca hay un hilo no permitido.
  const capacidades: ProcedureMessageThreadCapability[] =
    pestanas ??
    permitidos.map((thread) => ({ thread, readOnly: false, canPublish: false, cannotPublishCode: null }));

  const tabs: Pestana<ProcedureMessageThreadId>[] = capacidades.flatMap((c) => {
    const contraparte = contraparteDe(viewer, c.thread);
    if (!contraparte) return [];
    // UA-3: la superficie en solo lectura (gestor/SA desde el historial, OT sin permiso) también lleva
    // el candado; «Empresa y organismo» del SA es siempre de solo lectura (igual que `MuroHilo`).
    const soloLectura =
      c.readOnly ||
      readOnly ||
      viewer === "gestor-cabeza" ||
      (viewer === "superadmin" && contraparte === "empresa-organismo");
    return [
      {
        id: c.thread,
        label: (
          <span className="inline-flex items-center gap-1.5">
            {soloLectura ? <Icono nombre="candado" className="h-3.5 w-3.5" /> : null}
            {soloLectura ? `${ROTULO_PESTANA[contraparte]} ` : ROTULO_PESTANA[contraparte]}
            {soloLectura ? <span className="sr-only">(solo lectura)</span> : null}
          </span>
        ),
        content: hilos[c.thread] || c.thread === activo ? panel(c.thread) : null,
      },
    ];
  });

  return (
    <section
      ref={sectionRef}
      aria-label="Mensajes del trámite"
      data-testid="tramite-muro-mensajes-card"
      className="rounded-2xl border border-[var(--di-border)] bg-[var(--di-surface-elevated)] p-4 text-[var(--di-text-primary)]"
    >
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="flex min-w-0 flex-wrap items-center gap-2">
          <h3 className="m-0 flex items-center gap-1.5 text-sm font-bold text-[var(--di-text-primary)]">
            <Icono nombre="correo" className="h-4 w-4 text-[var(--di-action)]" />
            Mensajes del trámite
          </h3>
          {referencia && !compacta ? (
            <span className="inline-flex items-center rounded-full border border-[var(--badge-info-border)] bg-[var(--badge-info-bg)] px-2.5 py-0.5 text-[11px] font-semibold text-[var(--badge-info-fg)]">
              Anclado al radicado {referencia}
            </span>
          ) : null}
        </div>
        {!compacta ? (
          <button
            type="button"
            onClick={() => void cargar(activo, { marcarCargando: true })}
            disabled={estadoActivo.status === "loading"}
            className="inline-flex items-center gap-1 rounded-lg border border-[var(--di-border)] bg-[var(--di-surface-elevated)] px-2.5 py-1 text-[11px] font-semibold text-[var(--di-text-primary)] transition hover:bg-[var(--di-hover)] disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
          >
            Actualizar
          </button>
        ) : null}
      </div>

      <div className="mt-3">
        {compacta ? (
          panel(activo, true)
        ) : tabs.length > 0 ? (
          <Pestanas
            tabs={tabs}
            active={activo}
            onChange={cambiarPestana}
            ariaLabel="Canales de mensajes del trámite"
          />
        ) : (
          panel(activo)
        )}
      </div>

      <div
        role="status"
        aria-live="polite"
        aria-atomic="true"
        className="sr-only"
        data-testid="muro-mensajes-anuncio"
      >
        {anuncio.texto ? <span key={anuncio.n}>{anuncio.texto}</span> : null}
      </div>
    </section>
  );
}
