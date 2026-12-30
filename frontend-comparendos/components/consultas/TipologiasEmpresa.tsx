"use client";

import { DataTable } from "@flit/ui";
import { apiFetch } from "@/lib/api";
import { estadoLegal } from "@/lib/etiquetas";
import type { Tipologia } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

/**
 * Tipologías de derecho de petición habilitadas para la empresa, en solo lectura (AC1 de la HU #13476). Las habilita el
 * SuperAdmin en el parametrizador; aquí la empresa sabe cuáles puede usar.
 */
export function TipologiasEmpresa({ empresa }: { empresa?: string | null }) {
  const lista = useCarga(`tipologias-empresa:${empresa ?? "propia"}`, (signal) =>
    apiFetch<Tipologia[]>("/tipologias", { signal, query: { soloHabilitadas: true, empresa: empresa ?? undefined } }),
  );
  return (
    <section className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold">Otros escritos que tu empresa puede enviar</h3>
      <p className="text-xs text-muted-foreground">
        La carta que pide archivar comparendos no está aquí: sus argumentos los elige FLIT en cada caso. Estos se envían a mano, desde el detalle de cada comparendo. Los habilita FLIT: si necesitas otro, solicítalo a operaciones.
      </p>
      <DataTable
        ariaLabel="Otros escritos habilitados"
        rows={lista.datos ?? []}
        getRowKey={(t) => t.id}
        status={lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        emptyMessage="Tu empresa no tiene otros escritos habilitados."
        columns={[
          { key: "codigo", header: "Código", render: (t) => <span className="font-mono font-semibold">{t.codigo}</span> },
          { key: "nombre", header: "Escrito", render: (t) => t.nombre },
          { key: "estados", header: "Procede en", render: (t) => t.estadosLegalesPermitidos.map((e) => estadoLegal(e).texto).join(", ") },
          { key: "plazo", header: "Plazo de respuesta del OT", align: "right", render: (t) => (t.plazoRespuestaOtDiasHabiles === 1 ? "1 día hábil" : `${t.plazoRespuestaOtDiasHabiles} días hábiles`) },
        ]}
      />
    </section>
  );
}
