"use client";

import { Suspense, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { X } from "lucide-react";
import { DataTable, EstadoVacio, InlineAlert, usePaginacion, type DataTableColumn } from "@flit/ui";
import { useSesion } from "@/components/ComparendosShell";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { useAbrirDetalle } from "@/components/detalle/useAbrirDetalle";
import { controlCls } from "@/components/ui/estilos";
import { apiFetch } from "@/lib/api";
import { formatoFecha, formatoPesos } from "@/lib/format/date";
import { P } from "@/lib/nav";
import { nitConDv } from "@/lib/nit";
import type { FilaResolucion, Pagina } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

/**
 * Resoluciones de los NIT monitoreados (HU #14759). Llega desde «Más información» del dashboard con `?nit=<id>`; sin
 * NIT muestra las de todos los NIT de la empresa. Mismo permiso, tabla y paginación que la bandeja.
 */
export default function ResolucionesPagina() {
  return (
    <Requiere permiso={P.bandejaVer}>
      <Suspense fallback={<p className="text-sm opacity-60" role="status">Cargando…</p>}>
        <ContenidoResoluciones />
      </Suspense>
    </Requiere>
  );
}

function ContenidoResoluciones() {
  const { sesion } = useSesion();
  const router = useRouter();
  const params = useSearchParams();
  const abrir = useAbrirDetalle();
  const nit = params.get("nit")?.trim() || null;
  const esSuperAdmin = !!sesion?.usuario.esSuperAdmin;
  const [empresa, setEmpresa] = useState<string | null>(params.get("empresa"));
  const pg = usePaginacion("comparendos.resoluciones");
  const listo = !!sesion && (!esSuperAdmin || !!empresa);

  const clave = listo ? JSON.stringify({ nit, empresa, page: pg.page, size: pg.pageSize }) : null;
  const lista = useCarga(clave, (signal) =>
    apiFetch<Pagina<FilaResolucion>>("/comparendos/resoluciones", {
      signal,
      query: { nit: nit ?? undefined, empresa: esSuperAdmin ? (empresa ?? undefined) : undefined, pagina: pg.page, tamano: pg.pageSize },
    }),
  );
  const filas = lista.datos?.items ?? [];
  // El NIT legible sale de las filas; mientras tanto (o sin filas) se muestra lo que llegó en la URL.
  const nitDeFilas = filas.find((f) => f.nit)?.nit;
  // Un Guid (id interno) nunca se muestra: solo un NIT en dígitos, con o sin DV.
  const nitUrl = nit && /^[\d.]+(-\d)?$/.test(nit) ? nit : null;
  const nitLegible = nitConDv(nitDeFilas ?? nitUrl);

  const quitarNit = () => {
    pg.setPage(1);
    const q = new URLSearchParams(params.toString());
    q.delete("nit");
    const s = q.toString();
    router.replace(s ? `/resoluciones?${s}` : "/resoluciones", { scroll: false });
  };

  const columnas: DataTableColumn<FilaResolucion>[] = [
    { key: "numero", header: "Resolución", render: (f) => <span className="font-semibold">{f.numero}</span> },
    { key: "fecha", header: "Fecha", render: (f) => formatoFecha(f.fechaResolucion) },
    {
      key: "comparendo",
      header: "Comparendo de origen",
      render: (f) =>
        f.comparendoId ? (
          <button
            type="button"
            className="font-semibold text-flit-brand-ink hover:underline"
            aria-label={`Abrir el comparendo ${f.numeroComparendo ?? ""}`.trim()}
            onClick={() => abrir(f.comparendoId)}
          >
            {f.numeroComparendo ?? "Ver comparendo"}
          </button>
        ) : (
          (f.numeroComparendo ?? "—")
        ),
    },
    { key: "nit", header: "NIT", render: (f) => nitConDv(f.nit) ?? "—" },
    { key: "secretaria", header: "Secretaría", render: (f) => f.secretaria ?? "—" },
    { key: "estado", header: "Estado", render: (f) => f.estadoFuente ?? "—" },
    { key: "valor", header: "Valor", align: "right", render: (f) => formatoPesos(f.valorTotal) },
  ];

  return (
    <section className="flex flex-col gap-4">
      <Encabezado
        titulo="Resoluciones"
        descripcion={esSuperAdmin ? "Vista de administración FLIT: elige una empresa para ver sus resoluciones. Solo lectura." : sesion?.empresa?.nombre}
        ilustracion="comparendos"
      />

      {esSuperAdmin && (
        <SelectorEmpresa
          valor={empresa}
          onCambio={(id) => {
            setEmpresa(id);
            pg.setPage(1);
          }}
        />
      )}

      {nit && (
        <div className="flex flex-wrap items-center gap-2" data-testid="filtro-nit">
          <span className="inline-flex items-center gap-1 rounded-full bg-flit-brand-soft px-3 py-1 text-sm font-semibold text-flit-brand-ink">{nitLegible ? `NIT: ${nitLegible}` : "NIT seleccionado"}</span>
          <button type="button" className={`${controlCls(false)} inline-flex items-center gap-1`} onClick={quitarNit}>
            <X className="h-4 w-4" aria-hidden="true" />
            Quitar filtro
          </button>
        </div>
      )}

      {esSuperAdmin && !empresa ? (
        <InlineAlert tone="info">Elige una empresa para ver sus resoluciones.</InlineAlert>
      ) : (
        <DataTable
          ariaLabel="Resoluciones"
          columns={columnas}
          rows={filas}
          getRowKey={(f) => f.id}
          status={lista.estado}
          errorMessage={lista.error ?? undefined}
          onRetry={lista.recargar}
          emptyMessage={nit ? "No hay resoluciones para este NIT" : "No hay resoluciones"}
          emptyContent={
            <EstadoVacio
              nivelTitulo={3}
              titulo={nit ? "No hay resoluciones para este NIT" : "No hay resoluciones"}
              acciones={nit ? [<button key="todas" type="button" className={controlCls(false)} onClick={quitarNit}>Ver las de todos mis NIT</button>] : undefined}
            />
          }
          minWidth={900}
          pagination={{
            page: pg.page,
            pageSize: pg.pageSize,
            totalCount: lista.datos?.total ?? 0,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      )}
    </section>
  );
}
