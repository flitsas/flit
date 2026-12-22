"use client";

import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { BarList } from "@/components/reportes/BarList";
import { formatearNumero, formatearPesos } from "@/lib/formato";
import type { HabilitacionInicio, TotalesTramo } from "@/lib/inicio/api";
import { costoPorConsulta, tasaExito, textoHace, textoVariacion, type FilaPorCompania, type FilaPorServicio } from "@/lib/inicio/analisis";
import { AYUDA, Bloque } from "./Bloque";
import { Dona, LineaIngresoCosto } from "./Graficos";
import { usePeriodoTexto } from "./PeriodoTexto";
import type { SerieSemanal } from "@/lib/inicio/fallos";
import type { UiStatus } from "@flit/ui/UiStateBoundary";

/** Fila nueva del Super Admin: margen, costo de proveedores, ingreso por consulta y tasa de éxito. Solo con lo que ya se sabe. */
export function FilaFinanciera({
  filas,
  total,
  anterior,
  hayCosto,
}: {
  filas: FilaPorServicio[];
  total: TotalesTramo;
  anterior: TotalesTramo | null | undefined;
  hayCosto: boolean;
}) {
  const costo = filas.reduce((s, f) => s + (f.costo ?? 0), 0);
  const margen = filas.reduce((s, f) => s + (f.margen ?? 0), 0);
  const porConsulta = costoPorConsulta(total);
  const exito = tasaExito(total);
  const tp = usePeriodoTexto();
  return (
    <div className={METRICAS_GRID_CLS}>
      {hayCosto ? (
        <>
          <TarjetaMetrica
            etiqueta={tp("Margen del mes")}
            cifra={formatearPesos(margen)}
            icono="reportes"
            pie={total.ingreso > 0 ? `${Math.round((margen / total.ingreso) * 100)} % del ingreso` : tp("Sin ingreso este mes")}
          />
          <TarjetaMetrica etiqueta="Costo de proveedores" cifra={formatearPesos(costo)} icono="pesos" pie="Lo que cobran los proveedores por las consultas" />
        </>
      ) : (
        <TarjetaMetrica etiqueta="Costo de proveedores" cifra="Sin configurar" icono="pesos" pie="Aún no hay costo cargado para calcular el margen" />
      )}
      <TarjetaMetrica
        etiqueta="Ingreso por consulta"
        cifra={porConsulta === null ? "—" : formatearPesos(Math.round(porConsulta))}
        icono="ingreso"
        pie={tp("Promedio del mes")}
      />
      <TarjetaMetrica
        etiqueta="Tasa de éxito"
        cifra={exito === null ? "—" : `${exito.toFixed(1).replace(".", ",")} %`}
        icono="porcentaje"
        pie={tp(textoVariacion(total.consultas, anterior?.consultas, "consultas") ?? "Exitosas sobre el total del mes")}
      />
    </div>
  );
}

/** «¿Quién te deja más?»: las 5 compañías con más ingreso del mes. */
export function TopCompanias({ companias, etiqueta }: { companias: FilaPorCompania[]; etiqueta: (f: FilaPorCompania) => string }) {
  const top = companias.filter((c) => c.ingreso > 0).slice(0, 5);
  return (
    <Bloque
      id="titulo-quien-deja-mas"
      titulo="¿Quién te deja más?"
      ayuda="Las 5 compañías con más ingreso del mes"
      vacio={top.length === 0 ? "Todavía no hay ingresos este mes." : null}
    >
      <BarList
        items={top.map((c) => ({
          key: c.id,
          label: etiqueta(c),
          value: c.ingreso,
          valueLabel: formatearPesos(c.ingreso),
        }))}
      />
    </Bloque>
  );
}

/** «¿Qué se consulta?»: consultas del mes por servicio. */
export function QueSeConsulta({ filas }: { filas: FilaPorServicio[] }) {
  const tp = usePeriodoTexto();
  const con = filas.filter((f) => f.consultas > 0);
  const total = con.reduce((s, f) => s + f.consultas, 0);
  return (
    <Bloque
      id="titulo-que-se-consulta"
      titulo="¿Qué se consulta?"
      ayuda="Consultas del mes por servicio"
      vacio={con.length === 0 ? "Todavía no hay consultas este mes." : null}
    >
      <Dona
        nombre={tp("Consultas del mes por servicio")}
        porciones={con.map((f) => ({ key: f.id, label: f.nombre, valor: f.consultas }))}
        total={formatearNumero(total)}
        etiquetaTotal={tp("Total del mes")}
      />
    </Bloque>
  );
}

/** «Compañías activas»: cuántas consultaron este mes y cuántas llevan 14 días o más sin consultar. */
export function CompaniasActivas({
  activas,
  totales,
  sinConsultar,
  onVer,
}: {
  activas: number;
  totales: number | null;
  sinConsultar: number | null;
  onVer: () => void;
}) {
  const tp = usePeriodoTexto();
  return (
    <Bloque id="titulo-companias-activas" titulo="Compañías activas">
      <p>
        <strong className="text-3xl text-[color:var(--di-action)]">{formatearNumero(activas)}</strong>{" "}
        <span className={AYUDA}>
          {tp(
            totales !== null
              ? `de ${formatearNumero(totales)} consultaron este mes`
              : activas === 1
                ? "compañía consultó este mes"
                : "compañías consultaron este mes",
          )}
        </span>
      </p>
      {sinConsultar !== null ? (
        <p className={`mt-1 ${AYUDA}`}>
          {sinConsultar === 0 ? "Todas consultaron en los últimos 14 días." : `${formatearNumero(sinConsultar)} sin consultar hace 14 días o más.`}
        </p>
      ) : null}
      <div className="mt-3">
        <Button size="sm" variant="secondary" onClick={onVer}>
          Ver compañías
        </Button>
      </div>
    </Bloque>
  );
}

export interface FilaCompaniaTabla extends FilaPorCompania {
  /** Última consulta: día conocido del mes, o null si no se sabe. */
  ultimo?: string;
  /** 14 días o más sin consultar (null = no se sabe). */
  sinConsultar: boolean | null;
}

/** Tabla «Compañías del mes». Resalta las que llevan 14 días o más sin consultar. */
export function TablaCompanias({
  filas,
  hoy,
  etiqueta,
  hayCosto,
}: {
  filas: FilaCompaniaTabla[];
  hoy: string;
  etiqueta: (f: FilaCompaniaTabla) => string;
  hayCosto: boolean;
}) {
  const pg = usePaginacion("iruc.inicio-companias");
  const tp = usePeriodoTexto();
  const columnas: DataTableColumn<FilaCompaniaTabla>[] = [
    {
      key: "compania",
      header: "Compañía",
      render: (f) => <span className="font-semibold">{etiqueta(f)}</span>,
    },
    {
      key: "consultas",
      header: "Consultas",
      align: "right",
      render: (f) => formatearNumero(f.consultas),
    },
    { key: "ingreso", header: "Ingreso", align: "right", render: (f) => formatearPesos(f.ingreso) },
    ...(true
      ? ([
          {
            key: "margen",
            header: "Margen",
            align: "right",
            render: (f) => (!hayCosto || f.margen === null ? "—" : formatearPesos(f.margen)),
          },
        ] as DataTableColumn<FilaCompaniaTabla>[])
      : []),
    {
      key: "ultima",
      header: "Última consulta",
      render: (f) => {
        const hace = textoHace(hoy, f.ultimo);
        if (f.sinConsultar) return <StatusBadge label={hace ?? "Hace 14 días o más"} tone="warning" />;
        return hace ?? (f.sinConsultar === false ? "En los últimos 14 días" : "—");
      },
    },
  ];
  return (
    <section aria-labelledby="titulo-companias-mes" className="flex flex-col gap-3">
      <h2 id="titulo-companias-mes" className="text-base font-semibold">
        {tp("Compañías del mes")}
      </h2>
      <p className={AYUDA}>Ordenadas por ingreso. Las que llevan 14 días o más sin consultar salen resaltadas.</p>
      {filas.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">Todavía no hay compañías con consultas.</p>
      ) : (
        <DataTable
          ariaLabel={tp("Compañías del mes")}
          columns={columnas}
          rows={pg.paginar(filas)}
          getRowKey={(f) => f.id}
          pagination={{
            page: pg.page,
            pageSize: pg.pageSize,
            totalCount: filas.length,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      )}
    </section>
  );
}

/** «Margen por servicio». */
export function MargenPorServicio({ filas }: { filas: FilaPorServicio[] }) {
  const con = filas.filter((f) => f.margen !== null && f.margen !== 0).sort((a, b) => (b.margen ?? 0) - (a.margen ?? 0));
  return (
    <Bloque
      id="titulo-margen-por-servicio"
      titulo="Margen por servicio"
      ayuda="Ingreso menos costo del proveedor, en el mes"
      vacio={con.length === 0 ? "Todavía no hay margen este mes." : null}
    >
      <BarList
        items={con.map((f) => ({
          key: f.id,
          label: f.nombre,
          value: Math.max(0, f.margen ?? 0),
          valueLabel: formatearPesos(f.margen ?? 0),
        }))}
      />
    </Bloque>
  );
}

/** «Cupos por agotarse»: cupo del ciclo de cada compañía y servicio, de menos a más disponible. */
export function CuposPorCompania({ habilitaciones, etiqueta }: { habilitaciones: HabilitacionInicio[]; etiqueta: (h: HabilitacionInicio) => string }) {
  const pg = usePaginacion("iruc.inicio-cupos-companias");
  const filas = habilitaciones
    .filter((h) => h.total > 0)
    .map((h, i) => ({
      ...h,
      clave: `${h.id}-${h.companiaId ?? ""}-${i}`,
      quedan: Math.max(0, h.total - h.usado),
    }))
    .sort((a, b) => a.quedan / a.total - b.quedan / b.total);
  type Fila = (typeof filas)[number];
  const columnas: DataTableColumn<Fila>[] = [
    {
      key: "compania",
      header: "Compañía",
      render: (h) => <span className="font-semibold">{etiqueta(h)}</span>,
    },
    { key: "servicio", header: "Servicio", render: (h) => h.nombre },
    {
      key: "usado",
      header: "Usadas",
      align: "right",
      render: (h) => `${formatearNumero(h.usado)} de ${formatearNumero(h.total)}`,
    },
    { key: "quedan", header: "Quedan", align: "right", render: (h) => formatearNumero(h.quedan) },
    {
      key: "estado",
      header: "Estado",
      render: (h) =>
        h.quedan === 0 ? (
          <StatusBadge label="Agotado" tone="danger" />
        ) : h.quedan <= Math.ceil(h.total * 0.2) ? (
          <StatusBadge label="Por agotarse" tone="warning" />
        ) : (
          <StatusBadge label="Con cupo" tone="success" />
        ),
    },
  ];
  return (
    <section aria-labelledby="titulo-cupos-companias" className="flex flex-col gap-3">
      <h2 id="titulo-cupos-companias" className="text-base font-semibold">
        Cupos del ciclo por compañía
      </h2>
      <p className={AYUDA}>De los que están más cerca de agotarse a los que tienen más cupo.</p>
      {filas.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">No hay servicios habilitados.</p>
      ) : (
        <DataTable
          ariaLabel="Cupos del ciclo por compañía"
          columns={columnas}
          rows={pg.paginar(filas)}
          getRowKey={(h) => h.clave}
          pagination={{
            page: pg.page,
            pageSize: pg.pageSize,
            totalCount: filas.length,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      )}
    </section>
  );
}

/**
 * «Ingreso y costo por semana» (Super Admin). Si el servidor aún no tiene el endpoint (404) o no hay costo, no se pinta nada;
 * mientras carga o si falla, el bloque lo dice.
 */
export function IngresoCostoSemana({
  status,
  datos,
  onReintentar,
  hoy,
}: {
  status: UiStatus;
  datos: SerieSemanal | null;
  onReintentar: () => void;
  hoy?: string;
}) {
  if (status === "ready" && (!datos || !datos.disponible)) return null;
  const semanas = datos?.semanas ?? [];
  if (status === "ready" && semanas.reduce((s, x) => s + x.costo, 0) <= 0) return null;
  return (
    <Bloque
      id="titulo-ingreso-costo-semana"
      titulo="Ingreso y costo por semana"
      ayuda="Últimas 12 semanas"
      status={status}
      onRetry={onReintentar}
      errorMessage="No se pudo cargar el ingreso y el costo por semana."
      vacio={status === "ready" && semanas.length === 0 ? "Todavía no hay semanas con consultas." : null}
    >
      <LineaIngresoCosto puntos={semanas.map((x) => ({ semana: x.semana, ingreso: x.ingreso, costo: x.costo }))} formato={formatearPesos} hoy={hoy} />
    </Bloque>
  );
}
