"use client";

import { useCallback, useEffect, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { CarLoader } from "@/components/atom/CarLoader";
import { InlineAlert } from "@/components/atom/InlineAlert";
import {
  DR_FLIT_PRODUCTOS,
  getDrFlitProductos,
  interpretarErrorDrFlitSettings,
  putDrFlitProducto,
  type DrFlitProductoSettings,
} from "@/lib/api/admin-plataforma-dr-flit";
import { ApiError } from "@/lib/api/types";

type Estado = "loading" | "error" | "ready";

function nombreDe(producto: string): string {
  return DR_FLIT_PRODUCTOS.find((p) => p.codigo === producto)?.nombre ?? producto;
}

/** Orden fijo de la suite; un código desconocido va al final, tal cual llega. */
function ordenar(items: DrFlitProductoSettings[]): DrFlitProductoSettings[] {
  const pos = (c: string) => {
    const i = DR_FLIT_PRODUCTOS.findIndex((p) => p.codigo === c);
    return i === -1 ? DR_FLIT_PRODUCTOS.length : i;
  };
  return [...items].sort((a, b) => pos(a.producto) - pos(b.producto));
}

/**
 * HU #14772 y #14925 (Épica #14791) — SuperAdmin: un interruptor de DR. FLIT por producto de la suite. Cada fila guarda
 * sola (`PUT …/productos/{producto}` con su `rowVersion`; null si el producto aún no tiene fila y el PUT la crea): mientras una guarda, las demás siguen usables, y un 409
 * refresca solo esa fila con el valor actual del servidor.
 */
export function DrFlitVisibilidadPanel() {
  const [estado, setEstado] = useState<Estado>("loading");
  const [items, setItems] = useState<DrFlitProductoSettings[]>([]);
  const [errorCarga, setErrorCarga] = useState<string | null>(null);
  const [guardando, setGuardando] = useState<Record<string, boolean>>({});
  const [errores, setErrores] = useState<Record<string, string | null>>({});
  const [recarga, setRecarga] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    void getDrFlitProductos(controller.signal)
      .then((data) => {
        if (controller.signal.aborted) return;
        setItems(ordenar(data));
        setErrores({});
        setEstado("ready");
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted || (err instanceof DOMException && err.name === "AbortError")) return;
        setErrorCarga(interpretarErrorDrFlitSettings(err));
        setEstado("error");
      });
    return () => controller.abort();
  }, [recarga]);

  const reintentar = useCallback(() => {
    setErrorCarga(null);
    setEstado("loading");
    setRecarga((n) => n + 1);
  }, []);

  const reemplazar = useCallback((item: DrFlitProductoSettings) => {
    setItems((prev) => prev.map((i) => (i.producto === item.producto ? item : i)));
  }, []);

  const guardar = useCallback(
    async (item: DrFlitProductoSettings, uiEnabled: boolean) => {
      const { producto } = item;
      setGuardando((g) => ({ ...g, [producto]: true }));
      setErrores((e) => ({ ...e, [producto]: null }));
      try {
        reemplazar(await putDrFlitProducto(producto, { uiEnabled, rowVersion: item.rowVersion }));
      } catch (err) {
        setErrores((e) => ({ ...e, [producto]: interpretarErrorDrFlitSettings(err) }));
        if (err instanceof ApiError && err.status === 409) {
          // Valor viejo: se trae el actual de esa fila para poder reintentar sin recargar la página.
          try {
            const actual = (await getDrFlitProductos()).find((i) => i.producto === producto);
            if (actual) reemplazar(actual);
          } catch {
            /* se conserva el mensaje del 409 */
          }
        }
      } finally {
        setGuardando((g) => ({ ...g, [producto]: false }));
      }
    },
    [reemplazar],
  );

  if (estado === "loading") {
    return (
      <div className="flex min-h-[200px] items-center justify-center" data-testid="dr-flit-settings-loading">
        <CarLoader label="Cargando configuración de DR. FLIT…" />
      </div>
    );
  }

  if (estado === "error") {
    return (
      <InlineAlert
        tone="error"
        title="No se pudo cargar la configuración"
        action={
          <button type="button" onClick={reintentar} className="text-xs font-semibold underline">
            Reintentar
          </button>
        }
      >
        {errorCarga ?? "Inténtalo de nuevo."}
      </InlineAlert>
    );
  }

  if (items.length === 0) {
    return (
      <InlineAlert tone="info" title="Sin configuración">
        Aún no hay productos configurados para DR. FLIT en este ambiente.
      </InlineAlert>
    );
  }

  return (
    <div className="space-y-4" data-testid="dr-flit-settings-ready">
      <p className="text-xs text-muted-foreground">
        Cuando un producto está activo, sus usuarios ven el botón flotante y el panel del asistente. Apagado, no se
        muestra y el servidor rechaza el uso del asistente en ese producto.
      </p>

      <ul className="divide-y divide-border rounded-xl border border-border bg-background/60">
        {items.map((item) => {
          const nombre = nombreDe(item.producto);
          const busy = guardando[item.producto] === true;
          const error = errores[item.producto];
          return (
            <li key={item.producto} className="space-y-2 p-4" data-testid={`dr-flit-producto-${item.producto}`}>
              <div className="flex flex-wrap items-center justify-between gap-4">
                <div className="min-w-0 space-y-0.5">
                  <p className="text-sm font-semibold text-foreground">{nombre}</p>
                  <p className="text-[11px] text-muted-foreground">
                    {item.uiEnabled ? "Activo" : "Apagado"}
                    {item.rowVersion === null ? " · Sin configurar" : ""}
                    {item.updatedAt ? ` · Último cambio: ${new Date(item.updatedAt).toLocaleString("es-CO")}` : ""}
                  </p>
                </div>
                <button
                  type="button"
                  role="switch"
                  aria-checked={item.uiEnabled}
                  aria-label={`Mostrar DR. FLIT en ${nombre}`}
                  disabled={busy}
                  onClick={() => void guardar(item, !item.uiEnabled)}
                  className={[
                    "relative h-8 w-14 shrink-0 rounded-full transition focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand",
                    item.uiEnabled ? "bg-flit-brand" : "bg-muted",
                    busy ? "opacity-60" : "",
                  ].join(" ")}
                >
                  <span
                    className={[
                      "absolute top-1 h-6 w-6 rounded-full bg-white shadow transition",
                      item.uiEnabled ? "left-7" : "left-1",
                    ].join(" ")}
                  />
                </button>
              </div>
              {error ? (
                <InlineAlert tone="error" title={`No se pudo guardar ${nombre}`}>
                  {error}
                </InlineAlert>
              ) : null}
            </li>
          );
        })}
      </ul>

      <button
        type="button"
        onClick={reintentar}
        className="inline-flex items-center gap-1.5 rounded-md text-xs font-semibold text-flit-brand focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
      >
        <Icono nombre="reintento" className="h-3.5 w-3.5" />
        Actualizar
      </button>
    </div>
  );
}
