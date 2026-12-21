"use client";

import { useCallback, useEffect, useId, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { MAX_DESTINATARIOS, normalizarCorreo } from "@/lib/habilitaciones/recarga";
import type { HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { DestinatarioAviso } from "@/lib/habilitaciones/tipos";

/**
 * Destinatarios del aviso de una recarga (HU #15187): los sugeridos por el backend (marcados por defecto) más los que
 * se agreguen a mano. Lo agregado a mano se conserva aunque los sugeridos lleguen después o fallen.
 */
export function useDestinatariosAviso(repo: HabilitacionesRepositorio, habilitacionId: string) {
  const [lista, setLista] = useState<DestinatarioAviso[]>([]);
  const [estado, setEstado] = useState<"cargando" | "listo" | "error">("cargando");
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    let vigente = true;
    repo
      .destinatarios(habilitacionId)
      .then((sugeridos) => {
        if (!vigente) return;
        setLista((previa) => [...sugeridos, ...previa.filter((p) => !sugeridos.some((s) => s.correo === p.correo))]);
        setEstado("listo");
      })
      .catch(() => vigente && setEstado("error"));
    return () => {
      vigente = false;
    };
  }, [repo, habilitacionId, intento]);

  /** Vuelve a pedir los sugeridos desde cero (reintento o una recarga nueva). */
  const recargar = useCallback(() => {
    setLista([]);
    setEstado("cargando");
    setIntento((n) => n + 1);
  }, []);

  const reintentar = useCallback(() => {
    setEstado("cargando");
    setIntento((n) => n + 1);
  }, []);

  const alternar = useCallback((correo: string) => {
    setLista((l) => l.map((d) => (d.correo === correo ? { ...d, marcado: !d.marcado } : d)));
  }, []);

  /** Agrega el correo marcado; si ya estaba, lo marca. */
  const agregar = useCallback((correo: string) => {
    setLista((l) =>
      l.some((d) => d.correo === correo)
        ? l.map((d) => (d.correo === correo ? { ...d, marcado: true } : d))
        : [...l, { correo, marcado: true }],
    );
  }, []);

  return { lista, estado, recargar, reintentar, alternar, agregar };
}

interface Props {
  aviso: ReturnType<typeof useDestinatariosAviso>;
  /** Error al guardar (sin destinatarios, tope o el que devuelva el backend). */
  error: string | null;
  /** Se llama cuando cambia la selección, para retirar el error anterior. */
  onCambio: () => void;
  deshabilitado?: boolean;
}

export function DestinatariosAviso({ aviso, error, onCambio, deshabilitado = false }: Props) {
  const id = useId();
  const [correo, setCorreo] = useState("");
  const [errorCorreo, setErrorCorreo] = useState<string | null>(null);
  const [anuncio, setAnuncio] = useState("");
  const { lista, estado } = aviso;

  const agregar = () => {
    const limpio = normalizarCorreo(correo);
    if (!limpio) {
      setErrorCorreo("Escriba un correo válido, por ejemplo nombre@empresa.com.");
      return;
    }
    aviso.agregar(limpio);
    setCorreo("");
    setErrorCorreo(null);
    setAnuncio(`Se agregó ${limpio}.`);
    onCambio();
  };

  return (
    <section
      aria-labelledby={`${id}-titulo`}
      className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5"
    >
      <h2 id={`${id}-titulo`} className="text-base font-bold text-[color:var(--di-text-primary)]">
        ¿A quién avisamos de esta recarga?
      </h2>
      <p className="mt-1 text-sm text-[color:var(--di-text-secondary)]">
        Este correo es aparte del aviso de cupo al 80 % y al 100 %. Máximo {MAX_DESTINATARIOS} destinatarios.
      </p>

      {estado === "cargando" ? <VehicleLoader label="Buscando destinatarios…" /> : null}
      {estado === "error" ? (
        <div className="mt-4 flex flex-col items-start gap-2">
          <InlineAlert tone="error">No se pudieron cargar los correos sugeridos. Reintente o agregue uno a mano.</InlineAlert>
          <Button variant="ghost" size="sm" onClick={aviso.reintentar}>
            Reintentar
          </Button>
        </div>
      ) : null}
      {estado === "listo" && lista.length === 0 ? (
        <p className="mt-4 text-sm text-[color:var(--di-text-secondary)]">
          No hay correos sugeridos para este cliente. Agregue al menos uno.
        </p>
      ) : null}

      {lista.length > 0 ? (
        <ul aria-label="Destinatarios del aviso" className="mt-4 flex flex-wrap gap-2">
          {lista.map((d) => (
            <li key={d.correo} className="max-w-full">
              <label
                className={`flex min-h-11 cursor-pointer items-center gap-2 rounded-full border px-4 py-1.5 text-sm font-semibold focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[var(--di-action)] ${
                  d.marcado
                    ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] text-[color:var(--di-text-primary)]"
                    : "border-[color:var(--di-border)] text-[color:var(--di-text-secondary)]"
                }`}
              >
                <input
                  type="checkbox"
                  checked={d.marcado}
                  disabled={deshabilitado}
                  onChange={() => {
                    aviso.alternar(d.correo);
                    onCambio();
                  }}
                  className="h-4 w-4 shrink-0 accent-[var(--di-action)]"
                />
                <span className="min-w-0 break-all">{d.correo}</span>
              </label>
            </li>
          ))}
        </ul>
      ) : null}

      <div className="mt-4">
        <label htmlFor={`${id}-correo`} className="block text-sm font-semibold text-[color:var(--di-text-primary)]">
          Otro correo
        </label>
        <div className="mt-1 flex flex-wrap gap-2">
          <input
            id={`${id}-correo`}
            type="email"
            autoComplete="off"
            placeholder="nombre@empresa.com"
            value={correo}
            disabled={deshabilitado}
            aria-invalid={errorCorreo ? true : undefined}
            aria-describedby={errorCorreo ? `${id}-error-correo` : undefined}
            onChange={(e) => {
              setCorreo(e.target.value);
              setErrorCorreo(null);
            }}
            onKeyDown={(e) => {
              if (e.key !== "Enter") return;
              e.preventDefault();
              agregar();
            }}
            className="min-h-11 min-w-0 flex-1 rounded-[9px] border border-[color:var(--di-border)] bg-white px-3 text-sm text-[color:var(--di-text-primary)] focus-visible:border-[color:var(--di-action)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
          />
          <Button variant="secondary" onClick={agregar} disabled={deshabilitado}>
            Agregar
          </Button>
        </div>
        {errorCorreo ? (
          <p id={`${id}-error-correo`} role="alert" className="mt-1 text-sm text-[color:var(--badge-danger-fg)]">
            {errorCorreo}
          </p>
        ) : null}
        <p role="status" className="sr-only">
          {anuncio}
        </p>
      </div>

      {error ? (
        <div className="mt-4">
          <InlineAlert tone="error">{error}</InlineAlert>
        </div>
      ) : null}
    </section>
  );
}
