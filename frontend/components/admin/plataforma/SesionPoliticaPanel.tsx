"use client";

import { AlertCircle } from "lucide-react";
import { useCallback, useEffect, useMemo, useState } from "react";
import { CarLoader } from "@/components/atom/CarLoader";
import { InlineAlert } from "@/components/atom/InlineAlert";
import {
  MINUTOS_MAXIMOS,
  POLITICA_SESION_POR_DEFECTO,
  getPoliticaSesion,
  mensajeErrorSesion,
  putPoliticaSesion,
  type PoliticaSesion,
} from "@/lib/api/admin-plataforma-sesion";

type Estado = "loading" | "error" | "ready";
type Texto = { cierre: string; aviso: string };
type Errores = { cierre?: string; aviso?: string; relacion?: string };

const ID_CIERRE = "sesion-minutos-cierre";
const ID_AVISO = "sesion-minutos-aviso";

const aTexto = (p: PoliticaSesion): Texto => ({
  cierre: String(p.idleTimeoutMinutes),
  aviso: String(p.warnAfterMinutes),
});

function entero(texto: string): number | null {
  const t = texto.trim();
  return /^\d+$/.test(t) && Number.isSafeInteger(Number(t)) ? Number(t) : null;
}

/** Validación del cliente: enteros positivos (≤ tope) y aviso menor que el cierre. */
export function validarSesion(v: Texto): Errores {
  const errores: Errores = {};
  const c = entero(v.cierre);
  const a = entero(v.aviso);
  const msg = `Escribe un número entero entre 1 y ${MINUTOS_MAXIMOS}.`;
  if (c === null || c < 1 || c > MINUTOS_MAXIMOS) errores.cierre = msg;
  if (a === null || a < 1 || a > MINUTOS_MAXIMOS) errores.aviso = msg;
  if (c !== null && a !== null && !errores.cierre && !errores.aviso && a >= c) {
    errores.relacion =
      "Los minutos de aviso deben ser menores que los minutos para cerrar la sesión.";
  }
  return errores;
}

function MensajeError({ id, children }: { id: string; children: string }) {
  return (
    <p
      id={id}
      className="flex items-start gap-1.5 text-[11px] font-semibold text-[color:var(--badge-danger-fg)]"
    >
      <AlertCircle className="mt-px h-3.5 w-3.5 shrink-0" aria-hidden="true" />
      <span>{children}</span>
    </p>
  );
}

/**
 * HU #14835 (Épica #14492, ADR-0097 C) — Plataforma → Sesión. Dos campos de minutos (cierre por inactividad y aviso
 * previo). Estados: cargando, error, vacío (respuesta sin valores → 60 y 55) y lleno. Valida en el cliente que el
 * aviso sea menor que el cierre; si el servidor rechaza, muestra su mensaje sin perder lo escrito.
 */
export function SesionPoliticaPanel() {
  const [estado, setEstado] = useState<Estado>("loading");
  const [persistido, setPersistido] = useState<PoliticaSesion>(POLITICA_SESION_POR_DEFECTO);
  const [valores, setValores] = useState<Texto>(aTexto(POLITICA_SESION_POR_DEFECTO));
  const [errorCarga, setErrorCarga] = useState("");
  const [errorServidor, setErrorServidor] = useState<string | null>(null);
  const [resultado, setResultado] = useState("");
  const [guardando, setGuardando] = useState(false);

  const cargar = useCallback(async (signal?: AbortSignal) => {
    setEstado("loading");
    try {
      const p = await getPoliticaSesion(signal);
      if (signal?.aborted) return;
      // Estado vacío: sin valores guardados se usan los de por defecto.
      const vigente =
        p && Number.isInteger(p.idleTimeoutMinutes) && Number.isInteger(p.warnAfterMinutes)
          ? p
          : POLITICA_SESION_POR_DEFECTO;
      setPersistido(vigente);
      setValores(aTexto(vigente));
      setErrorServidor(null);
      setEstado("ready");
    } catch (err) {
      if (signal?.aborted || (err instanceof DOMException && err.name === "AbortError")) return;
      setErrorCarga(mensajeErrorSesion(err));
      setEstado("error");
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API (mismo patrón que ParametrosMotorLotePanel)
    void cargar(controller.signal);
    return () => controller.abort();
  }, [cargar]);

  const errores = useMemo(() => validarSesion(valores), [valores]);
  const hayErrores = Boolean(errores.cierre || errores.aviso || errores.relacion);
  const sucio =
    valores.cierre.trim() !== String(persistido.idleTimeoutMinutes) ||
    valores.aviso.trim() !== String(persistido.warnAfterMinutes);

  const cambiar = (campo: keyof Texto, valor: string) => {
    setValores((v) => ({ ...v, [campo]: valor }));
    setErrorServidor(null);
    setResultado("");
  };

  const guardar = async (e: React.FormEvent) => {
    e.preventDefault();
    if (hayErrores || !sucio) return;
    setGuardando(true);
    setErrorServidor(null);
    setResultado("");
    const envio: PoliticaSesion = {
      idleTimeoutMinutes: Number(valores.cierre.trim()),
      warnAfterMinutes: Number(valores.aviso.trim()),
    };
    try {
      const guardado = await putPoliticaSesion(envio);
      const vigente = guardado && Number.isInteger(guardado.idleTimeoutMinutes) ? guardado : envio;
      setPersistido(vigente);
      setValores(aTexto(vigente));
      setResultado(
        "Cambios guardados. Los nuevos minutos aplican a las sesiones desde su próxima actividad.",
      );
    } catch (err) {
      // Conserva lo escrito: solo se muestra el motivo.
      setErrorServidor(mensajeErrorSesion(err));
    } finally {
      setGuardando(false);
    }
  };

  if (estado === "loading") {
    return (
      <div className="py-16" data-testid="sesion-loading">
        <CarLoader label="Cargando los minutos de sesión…" />
      </div>
    );
  }

  if (estado === "error") {
    return (
      <InlineAlert
        tone="error"
        title="No se pudieron cargar los minutos de sesión"
        action={
          <button
            type="button"
            onClick={() => void cargar()}
            className="rounded-md text-xs font-semibold underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          >
            Reintentar
          </button>
        }
      >
        {errorCarga}
      </InlineAlert>
    );
  }

  const campo = (
    id: string,
    etiqueta: string,
    ayuda: string,
    clave: keyof Texto,
    error?: string,
  ) => (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-xs font-semibold text-flit-primary">
        {etiqueta}
      </label>
      <div
        className={`flex items-center rounded-xl border bg-card ${
          error ? "border-[color:var(--badge-danger-fg)]" : "border-border"
        }`}
      >
        <input
          id={id}
          name={clave}
          type="number"
          inputMode="numeric"
          step={1}
          min={1}
          max={MINUTOS_MAXIMOS}
          value={valores[clave]}
          onChange={(e) => cambiar(clave, e.target.value)}
          disabled={guardando}
          aria-invalid={error ? true : undefined}
          aria-describedby={`${id}-hint${error ? ` ${id}-error` : ""}`}
          className="w-full min-w-0 rounded-xl bg-transparent px-3 py-2 font-mono text-sm text-flit-primary outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
        />
        <span className="shrink-0 pr-3 text-[11px] text-muted-foreground" aria-hidden="true">
          min
        </span>
      </div>
      <p id={`${id}-hint`} className="text-[11px] leading-snug text-muted-foreground">
        {ayuda}
      </p>
      {error ? <MensajeError id={`${id}-error`}>{error}</MensajeError> : null}
    </div>
  );

  return (
    <form
      onSubmit={(e) => void guardar(e)}
      noValidate
      aria-label="Minutos de sesión"
      className="flex flex-col gap-5"
      data-testid="sesion-form"
    >
      <div className="rounded-2xl border border-border bg-card p-4">
        <div className="grid gap-x-5 gap-y-4 [grid-template-columns:repeat(auto-fit,minmax(260px,1fr))]">
          {campo(
            ID_CIERRE,
            "Minutos sin actividad para cerrar la sesión",
            `Tras este tiempo sin actividad se cierra la sesión. Por defecto ${POLITICA_SESION_POR_DEFECTO.idleTimeoutMinutes}.`,
            "cierre",
            errores.cierre,
          )}
          {campo(
            ID_AVISO,
            "Minutos para avisar antes del cierre",
            `Minutos sin actividad a los que se avisa al usuario; debe ser menor que el cierre. Por defecto ${POLITICA_SESION_POR_DEFECTO.warnAfterMinutes}.`,
            "aviso",
            errores.aviso,
          )}
        </div>
        {errores.relacion ? (
          <div className="mt-3" data-testid="sesion-motivo">
            <MensajeError id="sesion-relacion-error">{errores.relacion}</MensajeError>
          </div>
        ) : null}
      </div>

      {errorServidor ? (
        <div data-testid="sesion-error-servidor">
          <InlineAlert tone="error" title="No se guardó">
            {errorServidor}
          </InlineAlert>
        </div>
      ) : null}

      <div className="flex flex-wrap items-center gap-2">
        <button
          type="submit"
          disabled={guardando || hayErrores || !sucio}
          className="rounded-full bg-gradient-to-r from-flit-tech to-flit-brand px-4 py-2 text-xs font-semibold text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 disabled:opacity-50"
        >
          {guardando ? "Guardando…" : "Guardar cambios"}
        </button>
      </div>

      <p
        data-testid="sesion-resultado"
        role="status"
        aria-live="polite"
        className="text-xs font-semibold text-flit-primary"
      >
        {resultado}
      </p>
    </form>
  );
}
