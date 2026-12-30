"use client";

import { useEffect, useId, useRef } from "react";
import { InlineAlert } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { controlCls } from "@/components/ui/estilos";
import { API_PREFIX } from "@/lib/api";
import type { ImagenMembrete, PiezaMembrete } from "@/lib/membrete";
import { PIEZAS } from "@/components/membrete/reglas";

/** El borrador guarda la imagen apenas se elige: no hay que darle guardar. El recuadro mide lo mismo con y sin imagen. */
export function CampoImagen({ pieza, imagen, ocupada, bloqueado, error, onElegir, onQuitar }: {
  pieza: PiezaMembrete;
  imagen?: ImagenMembrete;
  /** Se está cargando o quitando esta. */
  ocupada: boolean;
  /** Se está guardando otra cosa del mismo borrador. */
  bloqueado: boolean;
  error?: string;
  onElegir: (archivo: File) => void;
  onQuitar: () => void;
}) {
  const input = useRef<HTMLInputElement>(null);
  const cargar = useRef<HTMLButtonElement>(null);
  const quitada = useRef(false);
  const id = useId();
  const { titulo, ayuda } = PIEZAS[pieza];

  // «Quitar» desaparece al terminar: sin esto, quien usa el teclado vuelve al inicio de la página.
  useEffect(() => {
    if (!quitada.current || ocupada) return;
    quitada.current = false;
    cargar.current?.focus();
  }, [ocupada]);

  return (
    <div role="group" aria-labelledby={`${id}-titulo`} aria-describedby={`${id}-ayuda`} className="flex min-w-0 flex-col gap-2">
      <p id={`${id}-titulo`} className="text-sm font-semibold">{titulo}</p>
      {/* Blanco también en oscuro: así es la hoja y así es el correo. */}
      <div className={`flex items-center justify-center overflow-hidden rounded-[9px] border border-border p-2 ${pieza === "fondo" ? "h-64" : "h-24"} ${imagen && !ocupada ? "bg-white" : "border-dashed"}`}>
        {ocupada ? (
          <p role="status" className="text-xs text-muted-foreground">Guardando la imagen…</p>
        ) : imagen ? (
          // eslint-disable-next-line @next/next/no-img-element -- sale de la API, con sesión
          <img src={`${API_PREFIX}${imagen.url}`} alt={`${titulo}: imagen cargada`} className="max-h-full max-w-full object-contain" />
        ) : (
          <p className="text-xs text-muted-foreground">Sin imagen</p>
        )}
      </div>
      <p id={`${id}-ayuda`} className="text-xs text-muted-foreground">{ayuda}</p>
      <div className="flex flex-wrap gap-2">
        <input
          ref={input}
          type="file"
          accept=".png,.jpg,.jpeg"
          className="hidden"
          aria-label={`Archivo: ${titulo}`}
          onChange={(e) => {
            const archivo = e.target.files?.[0];
            // Permite volver a elegir el mismo archivo después de corregirlo.
            e.target.value = "";
            if (archivo) onElegir(archivo);
          }}
        />
        <button ref={cargar} type="button" className={`${controlCls(false)} max-sm:h-11`} disabled={bloqueado || ocupada} onClick={() => input.current?.click()}>
          <Icono nombre="archivo-subir" className="h-3.5 w-3.5" />
          {imagen ? "Cambiar" : "Cargar imagen"}
          <span className="sr-only">: {titulo}</span>
        </button>
        {imagen && (
          <button
            type="button"
            className="inline-flex h-9 items-center rounded-full px-3 text-sm font-semibold text-flit-brand-ink underline-offset-2 hover:underline disabled:opacity-50 max-sm:h-11"
            disabled={bloqueado || ocupada}
            onClick={() => {
              quitada.current = true;
              onQuitar();
            }}
          >
            Quitar
            <span className="sr-only">: {titulo}</span>
          </button>
        )}
      </div>
      {error && <InlineAlert tone="error" compact>{error}</InlineAlert>}
    </div>
  );
}
