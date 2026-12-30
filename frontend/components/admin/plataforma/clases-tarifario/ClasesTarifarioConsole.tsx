"use client";

import { useCallback, useState } from "react";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { SectionTabs, type SectionTab } from "@/components/atom/SectionTabs";
import { ClasesCanonicasTab } from "./ClasesCanonicasTab";
import { MapeosOrganismoTab } from "./MapeosOrganismoTab";
import { MapeosRuntTab } from "./MapeosRuntTab";
import { useClasesCanonicas } from "./useClasesCanonicas";

type TabId = "clases" | "runt" | "organismo";

export function ClasesTarifarioConsole() {
  const catalogo = useClasesCanonicas();
  const [active, setActive] = useState<TabId>("clases");
  const [visited, setVisited] = useState<ReadonlySet<TabId>>(() => new Set<TabId>(["clases"]));

  const onChange = useCallback((id: TabId) => {
    setActive(id);
    setVisited((prev) => (prev.has(id) ? prev : new Set(prev).add(id)));
  }, []);

  const tabs: SectionTab<TabId>[] = [
    {
      id: "clases",
      label: "Clases canónicas",
      title: "Catálogo canónico de plataforma",
      content: visited.has("clases") ? <ClasesCanonicasTab catalogo={catalogo} visible={active === "clases"} /> : null,
    },
    {
      id: "runt",
      label: "Mapeos RUNT",
      title: "Clase RUNT hacia la clase canónica",
      content: visited.has("runt") ? <MapeosRuntTab catalogo={catalogo} /> : null,
    },
    {
      id: "organismo",
      label: "Mapeos por organismo",
      title: "Etiqueta del organismo hacia la clase canónica",
      content: visited.has("organismo") ? <MapeosOrganismoTab catalogo={catalogo} /> : null,
    },
  ];

  return (
    <div className="flex flex-col gap-6">
      <InlineAlert tone="info">
        Esta pantalla mantiene la cadena de clases del tarifario de compañía. No muestra montos, no cotiza y no es el
        FUR.
      </InlineAlert>
      <SectionTabs tabs={tabs} active={active} onChange={onChange} ariaLabel="Secciones de clases y mapeos" />
    </div>
  );
}
