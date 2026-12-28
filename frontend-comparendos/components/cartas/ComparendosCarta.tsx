"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { ChipsFiltro, DataTable, TAMANO_DE_PAGINA_POR_DEFECTO, useTamanoDePagina, type DataTableColumn } from "@flit/ui";
import { Estado } from "@/components/detalle/EstadoTexto";
import { rutaDetalle } from "@/components/detalle/ruta";
import { SearchInput } from "@/components/SearchInput";
import { apiDownload } from "@/lib/api";
import type { CartaDetalle, RenglonCarta } from "@/lib/cartasDp";
import { contarArgumentos, filtrarRenglones, filtrosDeRenglones, leerFiltroRenglones, situacionRenglon, type FiltroRenglones } from "@/lib/cartasVista";
import { formatoFecha, formatoPesos } from "@/lib/format/date";
import { useToast } from "@/components/Toast";

/** Con menos que esto la lista se recorre de un vistazo: sin buscador. */
const MINIMO_PARA_BUSCAR = 6;

/**
 * Los comparendos de la carta (hasta 250), por páginas: en la tabla solo están los de la página. El filtro, la búsqueda y la
 * página quedan en la URL para volver igual desde la ficha de un comparendo.
 */
export function ComparendosCarta({ cartaId, comparendos, argumentos: alegados, enviada }: {
  cartaId: string;
  comparendos: RenglonCarta[];
  /** Vacío en audiencia, notificación y acto: ese escrito no alega argumentos. */
  argumentos: CartaDetalle["argumentos"];
  /** Antes de llegar al organismo no hay respuesta que mostrar: todos dirían el estado de la carta. */
  enviada: boolean;
}) {
  const toast = useToast();
  const params = useSearchParams();
  const [filtro, setFiltro] = useState<FiltroRenglones>(() => leerFiltroRenglones(params.get("respuesta")));
  const [buscar, setBuscar] = useState(() => params.get("buscar") ?? "");
  const [pagina, setPagina] = useState(() => Math.max(1, Number.parseInt(params.get("pagina") ?? "1", 10) || 1));
  const [tamano, setTamano] = useTamanoDePagina("cartas.comparendos");

  const filtros = useMemo(() => filtrosDeRenglones(comparendos), [comparendos]);
  // Un filtro que ya no separa nada (se registró la última respuesta) deja de aplicarse.
  const vigente = filtros.some((f) => f.valor === filtro) ? filtro : "";
  const visibles = useMemo(() => filtrarRenglones(comparendos, vigente, buscar), [comparendos, vigente, buscar]);
  const actual = Math.min(pagina, Math.max(1, Math.ceil(visibles.length / tamano)));
  const argumentos = useMemo(() => contarArgumentos(alegados, comparendos), [alegados, comparendos]);

  const q = new URLSearchParams();
  const volver = params.get("volver");
  if (volver) q.set("volver", volver);
  if (vigente) q.set("respuesta", vigente);
  if (buscar.trim()) q.set("buscar", buscar.trim());
  if (actual > 1) q.set("pagina", String(actual));
  const query = q.toString();
  useEffect(() => {
    // Con un respiro: Safari frena a quien reescribe la dirección en cada tecla.
    const t = setTimeout(() => {
      if (query !== new URLSearchParams(window.location.search).toString()) window.history.replaceState(null, "", `${window.location.pathname}${query ? `?${query}` : ""}`);
    }, 250);
    return () => clearTimeout(t);
  }, [query]);
  const aqui = `/cartas/${encodeURIComponent(cartaId)}${query ? `?${query}` : ""}`;

  const columnas: DataTableColumn<RenglonCarta>[] = [
    {
      key: "comparendo",
      header: "Comparendo",
      render: (r) => (
        <span className="flex flex-col gap-0.5">
          <Link href={rutaDetalle(r.comparendoId, { seccion: "dp", volver: aqui })} prefetch={false} className="inline-flex min-h-6 items-center self-start whitespace-nowrap font-mono max-lg:self-end text-sm font-semibold text-flit-brand-ink hover:underline">
            {r.numero}
          </Link>
          <span className="text-xs text-muted-foreground">N.º {r.orden} en la carta</span>
        </span>
      ),
    },
    { key: "placa", header: "Placa", render: (r) => <span className="font-semibold">{r.placa ?? "—"}</span> },
    { key: "fecha", header: "Fecha", render: (r) => <span className="whitespace-nowrap">{formatoFecha(r.fecha)}</span> },
    { key: "codigo", header: "Infracción", render: (r) => r.codigo ?? "—" },
    { key: "valor", header: "Valor", render: (r) => <span className="whitespace-nowrap tabular-nums">{formatoPesos(r.valor)}</span> },
    ...(argumentos.length > 0
      ? [{ key: "argumentos", header: "Alega", render: (r: RenglonCarta) => (r.argumentos.length === 0 ? "—" : <span className="block min-w-40">{r.argumentos.map((letra) => argumentos.find((a) => a.letra === letra)?.nombre ?? letra).join(", ")}</span>) }]
      : []),
  ];
  if (enviada)
    columnas.push({
      key: "respuesta",
      header: "Respuesta",
      render: (r) => (
        <span className="flex flex-col items-start gap-1 max-lg:items-end">
          <Estado e={situacionRenglon(r)} />
          {r.salioAntes && <span className="block max-w-56 text-xs text-muted-foreground max-lg:text-right">Dejó de aparecer antes de que el organismo recibiera la carta.</span>}
          {(r.fechaRespuesta || r.radicadoRespuesta) && (
            <span className="text-xs text-muted-foreground">
              {[r.fechaRespuesta && formatoFecha(r.fechaRespuesta), r.radicadoRespuesta && `Radicado ${r.radicadoRespuesta}`].filter(Boolean).join(" · ")}
            </span>
          )}
          {r.soporteRespuestaId && (
            <button
              type="button"
              className="min-h-6 text-xs font-semibold text-flit-brand-ink hover:underline"
              aria-label={`Descargar la respuesta de ${r.numero}`}
              onClick={() => void apiDownload(`/archivos/${r.soporteRespuestaId}`, `respuesta-${r.numero}.pdf`).catch((e: unknown) => toast.show(e instanceof Error ? e.message : "No se pudo descargar.", "error"))}
            >
              Descargar la respuesta
            </button>
          )}
        </span>
      ),
    });

  return (
    <div className="flex min-w-0 flex-col gap-3">
      {argumentos.length > 0 && (
        <p className="break-words text-sm">
          <span className="text-muted-foreground">Alega </span>
          {argumentos.map((a, i) => (
            <span key={a.letra}>
              {i > 0 && ", "}
              <span className="font-semibold">{a.nombre}</span>
              {comparendos.length > 1 && <span className="text-muted-foreground"> ({a.total === comparendos.length ? "todos" : a.total.toLocaleString("es-CO")})</span>}
            </span>
          ))}
          .
        </p>
      )}
      {(filtros.length > 0 || comparendos.length >= MINIMO_PARA_BUSCAR) && (
        <div className="flex flex-wrap items-center justify-between gap-3">
          {comparendos.length >= MINIMO_PARA_BUSCAR && (
            <SearchInput
              value={buscar}
              onChange={(v) => {
                setBuscar(v);
                setPagina(1);
              }}
              label="Buscar un comparendo de la carta"
              placeholder="Número o placa"
              className="w-full sm:w-72"
            />
          )}
          {filtros.length > 0 && (
            <ChipsFiltro
              ariaLabel="Filtrar por respuesta"
              opciones={filtros}
              valor={vigente}
              className="max-sm:-mx-1 max-sm:w-full max-sm:flex-nowrap max-sm:overflow-x-auto max-sm:p-1 max-sm:[&>*]:shrink-0"
              onChange={(v) => {
                setFiltro(v);
                setPagina(1);
              }}
            />
          )}
        </div>
      )}
      <DataTable
        ariaLabel="Comparendos de la carta"
        rows={visibles.slice((actual - 1) * tamano, actual * tamano)}
        getRowKey={(r) => r.derechoPeticionId}
        minWidth={900}
        emptyContent={<p className="text-sm text-muted-foreground">Ningún comparendo de esta carta coincide.</p>}
        columns={columnas}
        pagination={
          comparendos.length > TAMANO_DE_PAGINA_POR_DEFECTO
            ? {
                page: actual,
                pageSize: tamano,
                totalCount: visibles.length,
                onPageChange: setPagina,
                onPageSizeChange: (n) => {
                  setTamano(n);
                  setPagina(1);
                },
              }
            : undefined
        }
      />
    </div>
  );
}
