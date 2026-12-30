"use client";

import { Suspense } from "react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { Icono } from "@flit/ui/Icono";
import { DataTable, InlineAlert, Modal, usePaginacion, VehicleLoader } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { Chip } from "@/components/ui/Chip";
import { BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { apiFetch } from "@/lib/api";
import { avanceLote, ESTADO_ITEM_LOTE, ESTADO_LOTE, hojaLote } from "@/lib/dp";
import type { Etiqueta } from "@/lib/etiquetas";
import { formatoFechaHora } from "@/lib/format/date";
import { P } from "@/lib/nav";
import { useCarga } from "@/lib/useCarga";
import { useSondeo } from "@/lib/useSondeo";
import { buildXlsx, XLSX_MIME } from "@/lib/xlsx";

interface Lote {
  id: string;
  estado: string;
  total: number;
  enviados: number;
  omitidos: number;
  fallidos: number;
  creadoEn: string;
  terminadoEn: string | null;
}

interface ItemLote {
  comparendoId: string;
  numero: string | null;
  estado: string;
  motivo: string | null;
  radicado: string | null;
}

const etiqueta = (mapa: Record<string, Etiqueta>, v: string): Etiqueta => mapa[v] ?? { texto: v, tono: "neutral" };

function Avance({ l }: { l: Lote }) {
  const pct = avanceLote(l);
  return (
    <div className="flex min-w-32 items-center gap-2">
      <div className="h-1.5 flex-1 overflow-hidden rounded-full bg-secondary">
        <div className="h-full rounded-full bg-flit-brand" style={{ width: `${pct}%` }} />
      </div>
      <span className="tabular-nums text-muted-foreground">{pct}%</span>
    </div>
  );
}

/** Descarga el resumen del lote como Excel (§7.3.2); se arma en el navegador con lo que ya está en pantalla. */
function exportar(l: Lote & { items: ItemLote[] }) {
  const url = URL.createObjectURL(new Blob([buildXlsx(hojaLote(l))], { type: XLSX_MIME }));
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = `envio-masivo-dp-${l.creadoEn.slice(0, 10)}.xlsx`;
  enlace.click();
  URL.revokeObjectURL(url);
}

function DetalleLote({ id, onCerrar }: { id: string; onCerrar: () => void }) {
  const carga = useCarga(`lote-dp:${id}`, (signal) => apiFetch<Lote & { items: ItemLote[] }>(`/dp/lotes/${id}`, { signal }));
  const pg = usePaginacion(25);
  const l = carga.datos;
  useSondeo(l?.estado === "EnCurso", carga.recargar);
  const items = l?.items ?? [];

  return (
    <Modal icono="radicacion" open onClose={onCerrar} size="2xl" title="Envío masivo de derechos de petición" description={l ? `Creado ${formatoFechaHora(l.creadoEn)}` : undefined}>
      {carga.estado === "error" && <InlineAlert tone="error">{carga.error}</InlineAlert>}
      {l && (
        <div className="flex flex-col gap-3">
          <div className="flex flex-wrap items-center gap-4 text-xs">
            <Chip e={etiqueta(ESTADO_LOTE, l.estado)} />
            <span>
              <b>{l.enviados}</b> enviados · <b>{l.omitidos}</b> omitidos · <b>{l.fallidos}</b> fallidos de <b>{l.total}</b>
            </span>
            <Avance l={l} />
            <button type="button" className={`${controlCls(false)} ml-auto`} disabled={items.length === 0} onClick={() => exportar(l)}>
              <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
              Exportar resumen
            </button>
          </div>
          <DataTable
            tarjeta={false}
            ariaLabel="Comparendos del lote"
            rows={pg.paginar(items)}
            getRowKey={(i) => i.comparendoId}
            status={carga.estado === "loading" && !l ? "loading" : "ready"}
            emptyMessage="El lote no tiene comparendos."
            allowHorizontalScroll={false}
            columns={[
              { key: "numero", header: "Comparendo", render: (i) => <span className="font-semibold">{i.numero ?? "—"}</span> },
              { key: "estado", header: "Estado", render: (i) => <Chip e={etiqueta(ESTADO_ITEM_LOTE, i.estado)} /> },
              { key: "radicado", header: "Radicado", render: (i) => <span className="font-mono">{i.radicado ?? "—"}</span> },
              { key: "motivo", header: "Motivo", render: (i) => i.motivo ?? "—" },
            ]}
            pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: items.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
          />
        </div>
      )}
    </Modal>
  );
}

function Lotes() {
  const router = useRouter();
  const ruta = usePathname();
  const params = useSearchParams();
  const abierto = params.get("lote");
  const pg = usePaginacion(10);
  const lista = useCarga("lotes-dp", (signal) => apiFetch<Lote[]>("/dp/lotes", { signal }));
  const filas = lista.datos ?? [];
  useSondeo(filas.some((l) => l.estado === "EnCurso"), lista.recargar, 6000);
  const abrir = (id: string | null) => router.replace(id ? `${ruta}?lote=${id}` : ruta);

  return (
    <section className="flex flex-col gap-4">
      <Encabezado
        titulo="Envíos masivos anteriores"
        descripcion="El historial de los que salieron uno por comparendo. Ahora se envían cartas: en la bandeja eliges los comparendos y FLIT los reúne por propietario y organismo."
        acciones={
          <>
            <Link href="/cartas" className={controlCls(false)}>
              Ver las cartas
            </Link>
            <Link href="/bandeja" className={BOTON_PRIMARIO_CLS}>
              Ir a la bandeja
            </Link>
          </>
        }
      />
      <DataTable
        ariaLabel="Envíos masivos anteriores"
        rows={pg.paginar(filas)}
        getRowKey={(l) => l.id}
        onRowClick={(l) => abrir(l.id)}
        status={lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        emptyMessage="Tu empresa no hizo envíos masivos antes de las cartas."
        columns={[
          { key: "creado", header: "Creado", render: (l) => formatoFechaHora(l.creadoEn) },
          { key: "estado", header: "Estado", render: (l) => <Chip e={etiqueta(ESTADO_LOTE, l.estado)} /> },
          { key: "total", header: "Comparendos", align: "right", render: (l) => l.total },
          { key: "enviados", header: "Enviados", align: "right", render: (l) => l.enviados },
          { key: "omitidos", header: "Omitidos", align: "right", render: (l) => l.omitidos },
          { key: "fallidos", header: "Fallidos", align: "right", render: (l) => l.fallidos },
          { key: "avance", header: "Avance", render: (l) => <Avance l={l} /> },
          { key: "terminado", header: "Terminado", render: (l) => formatoFechaHora(l.terminadoEn) },
        ]}
        pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: filas.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
      />
      {abierto && <DetalleLote id={abierto} onCerrar={() => abrir(null)} />}
    </section>
  );
}

/** Los lotes de DP de antes de las cartas (HU #13491): solo se consultan. */
export default function LotesDp() {
  return (
    <Requiere permiso={P.dpEnviarMasivo}>
      <Suspense fallback={<VehicleLoader label="Cargando…" />}>
        <Lotes />
      </Suspense>
    </Requiere>
  );
}
