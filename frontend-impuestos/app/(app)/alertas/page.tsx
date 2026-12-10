"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { apiFetch } from "@/lib/api";
import { hrefConEmpresa, useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";

interface Alerta {
  id: string;
  liquidacionId: string;
  placa: string;
  errorCodigo?: string;
  errorMensaje?: string | null;
  estado?: string;
  actualizadoEn: string;
}

interface Bandeja {
  detenidas: Alerta[];
  capsolver: Alerta[];
  api: Alerta[];
}

export default function PaginaAlertas() {
  const { empresa } = useEmpresaSeleccionada();
  const [bandeja, setBandeja] = useState<Bandeja | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    apiFetch<Bandeja>("/alertas", { signal: control.signal, empresa })
      .then(setBandeja)
      .catch((e: unknown) => {
        if (!control.signal.aborted) setError(mensajeErrorFijo(e, "No se pudieron cargar las alertas."));
      });
    return () => control.abort();
  }, [empresa]);

  return (
    <>
      <CabeceraModulo titulo="Alertas" icono="campana" descripcion="Reprocesos detenidos, CapSolver y fallas de la API. Solo en pantalla." />
      {error && <InlineAlert tone="error">{error}</InlineAlert>}
      {!bandeja && !error && <VehicleLoader label="Cargando alertas…" />}
      {bandeja && (
        <div className="flex flex-col gap-6">
          <Seccion titulo="Detenidas" vacio="No hay ejecuciones detenidas." filas={bandeja.detenidas} empresa={empresa} />
          <Seccion titulo="CapSolver" vacio="No hay fallas de CapSolver." filas={bandeja.capsolver} empresa={empresa} />
          <Seccion titulo="API" vacio="No hay fallas de la API." filas={bandeja.api} empresa={empresa} />
        </div>
      )}
    </>
  );
}

function Seccion({ titulo, vacio, filas, empresa }: { titulo: string; vacio: string; filas: Alerta[]; empresa: string | null }) {
  return (
    <section>
      <h2 className="mb-2 text-lg font-semibold">{titulo}</h2>
      {filas.length === 0 ? <p>{vacio}</p> : (
        <ul className="flex flex-col gap-2">
          {filas.map((f) => (
            <li key={f.id}>
              <Link href={hrefConEmpresa(`/liquidaciones/${f.liquidacionId}/items/${f.id}`, empresa)}>
                {f.placa} · {f.errorCodigo ?? f.estado ?? "en curso"}
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
