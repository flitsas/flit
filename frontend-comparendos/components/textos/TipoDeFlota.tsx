"use client";

import { useState } from "react";
import { DataTable, InlineAlert } from "@flit/ui";
import { mensajeDe } from "@/components/membrete/reglas";
import { useToast } from "@/components/Toast";
import { INPUT_CLS } from "@/components/ui/estilos";
import { textosDp, type FlotaPropietario, type TipoFlota } from "@/lib/textosDp";
import { useCarga } from "@/lib/useCarga";

const OPCIONES: { valor: TipoFlota | ""; texto: string }[] = [
  { valor: "", texto: "Sin definir" },
  { valor: "Arrendada", texto: "Los entrega a terceros" },
  { valor: "Propia", texto: "Los usa el propietario" },
];

/** Quién tiene los vehículos de cada propietario. La carta lo afirma, así que sin definir no dice nada. */
export function TipoDeFlota({ empresa, puedeEditar }: { empresa: string | null; puedeEditar: boolean }) {
  const toast = useToast();
  const flotas = useCarga(`tipo-flota:${empresa ?? "propia"}`, (signal) => textosDp.flotas(signal, empresa ?? undefined));
  const [guardadas, setGuardadas] = useState<FlotaPropietario[] | null>(null);
  const [ocupado, setOcupado] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const guardar = async (f: FlotaPropietario, tipoFlota: TipoFlota | null) => {
    setOcupado(f.nit);
    setError(null);
    try {
      setGuardadas(await textosDp.guardarFlota({ nit: f.nit, tipoFlota }));
      toast.show(`Guardado para ${f.nombre ?? f.nit}. Vale para las cartas nuevas.`, "success");
    } catch (e) {
      setError(mensajeDe(e));
    } finally {
      setOcupado(null);
    }
  };

  return (
    <section aria-label="Quién tiene los vehículos" className="flex min-w-0 flex-col gap-3 rounded-xl border border-border bg-card p-4 md:p-5">
      <div className="flex flex-col gap-1">
        <h2 className="text-base font-semibold">Quién tiene los vehículos</h2>
        <p className="text-sm text-muted-foreground">
          Si el propietario los entrega a terceros, la carta lo dice en su defensa. Sin definir, la carta no afirma nada sobre eso.
        </p>
      </div>
      {error && <InlineAlert tone="error" compact>{error}</InlineAlert>}
      <DataTable
        tarjeta={false}
        ariaLabel="Quién tiene los vehículos de cada propietario"
        rows={guardadas ?? flotas.datos ?? []}
        getRowKey={(f) => f.nit}
        status={flotas.estado}
        errorMessage={flotas.error ?? undefined}
        onRetry={flotas.recargar}
        emptyMessage="No hay ningún NIT en seguimiento."
        columns={[
          {
            key: "propietario",
            header: "Propietario",
            render: (f) => (
              <span className="flex min-w-0 flex-col">
                <span className="wrap-anywhere font-semibold">{f.nombre ?? "Sin nombre"}</span>
                <span className="text-xs text-muted-foreground">
                  NIT {f.nit}
                  {f.esLaEmpresa && (empresa ? " · la empresa" : " · tu empresa")}
                </span>
              </span>
            ),
          },
          {
            key: "tipo",
            header: "Los vehículos",
            render: (f) =>
              puedeEditar ? (
                <select
                  className={`${INPUT_CLS} max-sm:h-11 sm:w-60`}
                  aria-label={`Quién tiene los vehículos de ${f.nombre ?? f.nit}`}
                  value={f.tipoFlota ?? ""}
                  disabled={ocupado !== null}
                  onChange={(e) => void guardar(f, (e.target.value || null) as TipoFlota | null)}
                >
                  {OPCIONES.map((o) => (
                    <option key={o.valor} value={o.valor}>
                      {o.texto}
                    </option>
                  ))}
                </select>
              ) : (
                OPCIONES.find((o) => o.valor === (f.tipoFlota ?? ""))?.texto
              ),
          },
        ]}
      />
    </section>
  );
}
