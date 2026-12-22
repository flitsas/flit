"use client";

import { useCallback, useEffect, useState } from "react";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { ApiError } from "@/lib/api";
import { formatearNumero, formatearPesos } from "@/lib/formato";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { FilaUsuario, RangoReporte, ReportePorUsuario } from "@/lib/reportes/tipos";

const PANEL = "flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";
const AYUDA = "text-sm text-[color:var(--di-text-secondary)]";

/** Un correo no se muestra como nombre: se usa el nombre visible o un rótulo único (igual que «Quién consultó»). */
export function nombreDeUsuario(f: FilaUsuario): string {
  return f.nombreUsuario && !f.nombreUsuario.includes("@") ? f.nombreUsuario : "Usuario de la compañía";
}

/**
 * «Consumo por persona» (pestaña Consumo del Inicio): cuántas consultas hizo cada persona y cuánto gastó. Solo para quien ve dinero: si el
 * servidor responde 403 la sección desaparece (no se avisa de un permiso que la persona nunca tuvo).
 */
export function PorUsuario({ repo, rango }: { repo: Pick<ReportesRepositorio, "porUsuario">; rango: RangoReporte }) {
  const pg = usePaginacion("iruc.reporte-por-usuario");
  const clave = `${rango.desde ?? ""}|${rango.hasta ?? ""}|${rango.tenantId ?? ""}`;
  const [intento, setIntento] = useState(0);
  const llave = `${clave}|${intento}`;
  const [datos, setDatos] = useState<{ llave: string; reporte: ReportePorUsuario | null; prohibido: boolean } | null>(null);

  useEffect(() => {
    let vigente = true;
    repo
      .porUsuario({ desde: rango.desde, hasta: rango.hasta, tenantId: rango.tenantId })
      .then((reporte) => vigente && setDatos({ llave, reporte, prohibido: false }))
      .catch((e: unknown) => vigente && setDatos({ llave, reporte: null, prohibido: e instanceof ApiError && e.status === 403 }));
    return () => {
      vigente = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- el rango se compara por contenido (`clave`)
  }, [repo, llave]);

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  const actual = datos?.llave === llave ? datos : null;
  if (actual?.prohibido) return null;
  const reporte = actual?.reporte ?? null;
  const status: UiStatus = !actual ? "loading" : reporte === null ? "error" : "ready";
  const filas = reporte?.filas ?? [];
  const columnas: DataTableColumn<FilaUsuario>[] = [
    { key: "usuario", header: "Usuario", render: (f) => <span className="font-semibold">{nombreDeUsuario(f)}</span> },
    { key: "consultas", header: "Consultas", render: (f) => formatearNumero(f.consultas) },
    { key: "exitosas", header: "Exitosas", render: (f) => formatearNumero(f.exitosas) },
    { key: "fallidas", header: "Fallidas", render: (f) => formatearNumero(f.fallidas) },
    { key: "gasto", header: "Gasto", render: (f) => formatearPesos(f.gasto) },
  ];

  return (
    <section aria-labelledby="titulo-por-usuario" className={PANEL}>
      <h2 id="titulo-por-usuario" className="text-base font-bold text-[color:var(--di-text-primary)]">
        Consumo por persona
      </h2>
      <p className={AYUDA}>Consultas y gasto de cada persona o integración de tu compañía en el periodo.</p>
      <UiStateBoundary status={status} errorMessage="No se pudo cargar el consumo por usuario." onRetry={reintentar}>
        {filas.length === 0 ? (
          <EstadoVacio titulo="Nadie consultó en este periodo" mensaje="Cuando alguien haga consultas, aquí verás cuántas hizo y cuánto gastó." />
        ) : (
          <>
            <DataTable
              ariaLabel="Consumo por usuario"
              columns={columnas}
              rows={pg.paginar(filas)}
              getRowKey={(f) => f.usuario}
              pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: filas.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
            />
            {reporte?.totales ? (
              <p className={AYUDA} data-testid="totales-por-usuario">
                Total: {formatearNumero(reporte.totales.consultas)} consultas · {formatearPesos(reporte.totales.gasto)}
              </p>
            ) : null}
          </>
        )}
      </UiStateBoundary>
    </section>
  );
}
