"use client";

import { Suspense } from "react";
import { useParams, useSearchParams } from "next/navigation";
import type { ListadoNit } from "@/lib/comparendos/destinos";
import { ListadoPorNit } from "./ListadoPorNit";

function Contenido({ listado }: { listado: ListadoNit }) {
  const params = useParams<{ nitId: string }>();
  const query = useSearchParams();
  const nitId = Array.isArray(params?.nitId) ? params.nitId[0] : (params?.nitId ?? "");
  return <ListadoPorNit listado={listado} nitId={nitId} tenantId={query?.get("tenantId") ?? undefined} />;
}

/** Monta el listado con el `nitId` de la ruta y el `?tenantId=` del SuperAdmin (HU #14759). */
export function ListadoPorNitRuta({ listado }: { listado: ListadoNit }) {
  return (
    <Suspense fallback={null}>
      <Contenido listado={listado} />
    </Suspense>
  );
}
