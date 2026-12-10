"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { apiFetch } from "@/lib/api";
import { hrefConEmpresa, useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";

interface PlacaFila {
  id: string;
  placa: string;
  estado: string | null;
  capa: string | null;
  errorCodigo: string | null;
  ejecucionId: string | null;
  liquidacionId: string | null;
}

interface Ejecucion {
  id: string;
  liquidacionId: string;
  tipo: string | null;
  estado: string;
  capa: string | null;
  errorCodigo: string | null;
  errorMensaje: string | null;
  resultadoStatus: string | null;
  actualizadoEn: string;
  exitosa: boolean;
}

export default function PaginaPlacas() {
  const { empresa } = useEmpresaSeleccionada();
  const [origen, setOrigen] = useState<"" | "express">("");
  const [filas, setFilas] = useState<PlacaFila[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [abierta, setAbierta] = useState<string | null>(null);
  const [ejecuciones, setEjecuciones] = useState<Ejecucion[]>([]);
  const [elegidas, setElegidas] = useState<PlacaFila[]>([]);
  const [aviso, setAviso] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    const query = origen === "express" ? "?origen=express" : "";
    apiFetch<{ items: PlacaFila[] }>(`/liquidaciones/placas${query}`, { signal: control.signal, empresa })
      .then((p) => setFilas(p.items))
      .catch((e: unknown) => {
        if (!control.signal.aborted) setError(mensajeErrorFijo(e, "No se pudieron cargar las placas."));
      });
    return () => control.abort();
  }, [empresa, origen]);

  async function abrir(placa: string) {
    setAbierta(placa);
    setEjecuciones([]);
    try {
      setEjecuciones(await apiFetch<Ejecucion[]>(`/liquidaciones/placas/${encodeURIComponent(placa)}/ejecuciones`, { empresa }));
    } catch (e) {
      setAviso(mensajeErrorFijo(e, "No se pudo abrir el historial."));
    }
  }

  async function reprocesar() {
    const items = elegidas.filter((f) => f.ejecucionId && f.liquidacionId).map((f) => ({ liquidacionId: f.liquidacionId, itemId: f.ejecucionId }));
    if (items.length === 0) return;
    try {
      const r = await apiFetch<{ aceptados: string[]; rechazados: { itemId: string }[] }>("/liquidaciones/reprocesos", {
        method: "POST",
        body: { items },
        empresa,
      });
      setAviso(`Reproceso pedido para ${r.aceptados.length} placa(s). ${r.rechazados.length} no se pudieron relanzar.`);
      setElegidas([]);
    } catch (e) {
      setAviso(mensajeErrorFijo(e, "No se pudo reprocesar."));
    }
  }

  return (
    <>
      <CabeceraModulo titulo="Placas" icono="pesos" descripcion="Una fila por placa. Las ejecuciones van de la más reciente a la más antigua." />
      <div className="mb-3 flex gap-2">
        <Button type="button" onClick={() => { setFilas(null); setOrigen(""); }}>Todas</Button>
        <Button type="button" onClick={() => { setFilas(null); setOrigen("express"); }}>Por placa (express)</Button>
        <Link href="/liquidaciones?tipo=MASIVA">Masivas</Link>
        <Button type="button" onClick={() => void reprocesar()} disabled={elegidas.length === 0}>Reprocesar selección</Button>
      </div>
      {aviso && <InlineAlert tone="info">{aviso}</InlineAlert>}
      {error && <InlineAlert tone="error">{error}</InlineAlert>}
      {!filas && !error && <VehicleLoader label="Cargando placas…" />}
      {filas && filas.length === 0 && <p>No hay placas en esta vista.</p>}
      {filas && filas.map((f) => (
        <article key={f.id} className="mb-2 rounded border p-3">
          <label className="flex items-center gap-2">
            <input
              type="checkbox"
              checked={elegidas.some((e) => e.id === f.id)}
              onChange={(ev) => setElegidas((actual) => ev.target.checked ? [...actual, f] : actual.filter((e) => e.id !== f.id))}
            />
            <button type="button" onClick={() => void abrir(f.placa)}>{f.placa}</button>
            <span>{f.estado === "EXITOSO" ? "Exitosa" : f.estado === "ERROR" ? "Fallida" : f.estado === "OMITIDA" ? "Ya liquidada hoy" : f.estado ?? "Sin ejecución"}</span>
            {f.capa && <span>Capa {f.capa === "RUNT" ? "RUNT" : "Impuesto"}</span>}
          </label>
          {abierta === f.placa && (
            <ol className="mt-2 flex flex-col gap-2">
              {ejecuciones.map((e) => (
                <li key={e.id}>
                  <Link href={hrefConEmpresa(`/liquidaciones/${e.liquidacionId}/items/${e.id}`, empresa)}>
                    {new Date(e.actualizadoEn).toLocaleString("es-CO")} · {e.exitosa ? "Exitosa" : e.estado === "OMITIDA" ? "Omitida" : "Fallida"}
                    {e.capa ? ` · ${e.capa === "RUNT" ? "RUNT" : "Impuesto"}` : ""}
                    {e.tipo === "INDIVIDUAL" ? " · Express" : e.tipo === "MASIVA" ? " · Lote" : ""}
                  </Link>
                  {e.errorMensaje && <p>{e.errorMensaje}</p>}
                </li>
              ))}
            </ol>
          )}
        </article>
      ))}
    </>
  );
}
