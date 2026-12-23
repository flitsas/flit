"use client";

import { Suspense, useEffect, useRef, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { DataTable, EstadoVacio, VehicleLoader, type DataTableColumn } from "@flit/ui";
import { EditarCanal } from "@/components/cartas/EditarCanal";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { SearchInput } from "@/components/SearchInput";
import { useToast } from "@/components/Toast";
import { Chip } from "@/components/ui/Chip";
import { controlCls } from "@/components/ui/estilos";
import { Interruptor } from "@/components/ui/Interruptor";
import { repartirCorreos } from "@/lib/canalOrganismo";
import { canalesDp, type CanalOrganismo } from "@/lib/cartasDp";
import { MEDIO_RADICACION } from "@/lib/etiquetas";
import { formatoFecha } from "@/lib/format/date";
import { crearUrlPropia } from "@/lib/urlPropia";
import { useCarga } from "@/lib/useCarga";

const UrlCanales = crearUrlPropia();
const TAMANO = 25;
const SUAVE_CLS = "text-xs text-muted-foreground";
const PILAS_CLS = "flex min-w-0 flex-col items-start gap-0.5 max-lg:items-end";

function columnas(editar: (c: CanalOrganismo) => void): DataTableColumn<CanalOrganismo>[] {
  return [
    {
      key: "organismo",
      header: "Organismo",
      render: (c) => (
        <span className={PILAS_CLS}>
          <button
            type="button"
            className="min-h-6 text-left font-semibold text-flit-brand-ink hover:underline max-lg:text-right"
            onClick={(e) => {
              e.stopPropagation();
              editar(c);
            }}
          >
            {c.organismo}
          </button>
          <span className={SUAVE_CLS}>{[c.codigo, c.municipio].filter(Boolean).join(" · ")}</span>
        </span>
      ),
    },
    { key: "canal", header: "Recibe por", render: (c) => MEDIO_RADICACION[c.canal] ?? c.canal },
    {
      key: "correos",
      header: "A dónde va",
      render: (c) => {
        if (c.canal !== "Correo") return c.enlacePortal ? <span className="wrap-anywhere">{c.enlacePortal}</span> : <span className="text-muted-foreground">Se radica a mano</span>;
        const { destino, copia } = repartirCorreos(c.correos);
        return (
          <span className={PILAS_CLS}>
            {destino.length > 0 ? <span className="wrap-anywhere">{destino.join(", ")}</span> : <span className="text-muted-foreground">Sin correo de peticiones</span>}
            {copia.length > 0 && <span className={SUAVE_CLS}>{copia.length === 1 ? "1 correo en copia" : `${copia.length} correos en copia`}</span>}
          </span>
        );
      },
    },
    {
      key: "comprobado",
      header: "Datos",
      render: (c) => (
        <span className={PILAS_CLS}>
          <Chip e={c.comprobado ? { texto: "Comprobados", tono: "success" } : { texto: "Sin comprobar", tono: "warning" }} />
          {c.comprobado && c.comprobadoEn && <span className={SUAVE_CLS}>{formatoFecha(c.comprobadoEn)}</span>}
        </span>
      ),
    },
  ];
}

function CanalesConUrl() {
  const version = UrlCanales.useVersion(useSearchParams().toString());
  return <Lista key={version} />;
}

function Lista() {
  const toast = useToast();
  const router = useRouter();
  const params = useSearchParams();
  const [texto, setTexto] = useState(() => params.get("buscar") ?? "");
  const [buscar, setBuscar] = useState(texto);
  const [sinComprobar, setSinComprobar] = useState(params.get("sinComprobar") === "true");
  const [pagina, setPagina] = useState(() => Math.max(1, Number.parseInt(params.get("pagina") ?? "1", 10) || 1));
  const [tamano, setTamano] = useState(TAMANO);
  const [editando, setEditando] = useState<CanalOrganismo | null>(null);

  // La búsqueda espera a que se deje de escribir.
  const espera = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(espera.current), []);
  const escribir = (v: string) => {
    setTexto(v);
    clearTimeout(espera.current);
    espera.current = setTimeout(() => {
      setBuscar(v.trim());
      setPagina(1);
    }, 400);
  };

  const q = new URLSearchParams();
  if (buscar) q.set("buscar", buscar);
  if (sinComprobar) q.set("sinComprobar", "true");
  if (pagina > 1) q.set("pagina", String(pagina));
  const query = q.toString();
  useEffect(() => {
    UrlCanales.registrar(query);
    if (query === new URLSearchParams(window.location.search).toString()) return;
    router.replace(query ? `/admin/canales-dp?${query}` : "/admin/canales-dp", { scroll: false });
  }, [query, router]);

  const lista = useCarga(`canales-dp:${query}:${tamano}`, (signal) => canalesDp.listar({ buscar: buscar || undefined, sinComprobar: sinComprobar || undefined, pagina, tamano }, signal));
  const filas = lista.datos?.items ?? [];
  const total = lista.datos?.total ?? 0;
  if (lista.estado === "ready" && filas.length === 0 && total > 0 && pagina > 1) setPagina(Math.max(1, Math.min(pagina - 1, Math.ceil(total / tamano))));

  return (
    <section className="flex flex-col gap-4">
      <Encabezado
        titulo="Canal de cada organismo"
        ilustracion="organismos"
        descripcion="Por dónde recibe peticiones cada organismo de tránsito y a qué correos se le escribe. Vale para las cartas de todas las empresas."
      />
      <div className="flex flex-wrap items-center gap-3">
        <SearchInput value={texto} onChange={escribir} label="Buscar organismo" placeholder="Nombre, código o municipio" className="w-full sm:w-80" />
        <Interruptor
          activo={sinComprobar}
          onCambio={(v) => {
            setSinComprobar(v);
            setPagina(1);
          }}
          etiqueta="Solo los que faltan por comprobar"
        />
      </div>
      <DataTable
        ariaLabel="Canal de cada organismo"
        rows={filas}
        getRowKey={(c) => c.organismoId}
        status={lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        onRowClick={setEditando}
        emptyContent={
          <EstadoVacio
            className="border-0"
            titulo="Ningún organismo coincide"
            mensaje="Prueba con otra búsqueda."
            acciones={
              query
                ? [
                    <button
                      key="q"
                      type="button"
                      className={controlCls(false)}
                      onClick={() => {
                        clearTimeout(espera.current);
                        setTexto("");
                        setBuscar("");
                        setSinComprobar(false);
                        setPagina(1);
                      }}
                    >
                      Ver todos
                    </button>,
                  ]
                : undefined
            }
          />
        }
        columns={columnas(setEditando)}
        pagination={{
          page: pagina,
          pageSize: tamano,
          totalCount: total,
          onPageChange: setPagina,
          onPageSizeChange: (n) => {
            setTamano(n);
            setPagina(1);
          },
        }}
      />
      {editando && (
        <EditarCanal
          key={editando.organismoId}
          canal={editando}
          onCerrar={() => setEditando(null)}
          onGuardado={() => {
            setEditando(null);
            lista.recargar();
            toast.show("Canal actualizado.", "success");
          }}
        />
      )}
    </section>
  );
}

/** DP 2.0 (S4.3): por dónde recibe peticiones cada organismo de tránsito. Solo SuperAdmin. */
export default function CanalesDeOrganismos() {
  return (
    <Requiere superAdmin>
      <Suspense fallback={<VehicleLoader label="Cargando…" />}>
        <CanalesConUrl />
      </Suspense>
    </Requiere>
  );
}
