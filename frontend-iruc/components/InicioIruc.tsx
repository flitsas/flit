"use client";

import { useEffect, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearFechaHora } from "@/lib/formato";
import { cargarInicio, type DatosInicio } from "@/lib/inicio/api";
import type { RegistroHistorial, ResultadoConsulta } from "@/lib/consulta/tipos";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

/** Mismo borde y fondo que las tarjetas de cifra de la plataforma (TarjetaMetrica). */
const PANEL = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";

const TONO: Record<ResultadoConsulta, StatusTone> = { Exitosa: "success", Fallida: "danger" };

const MONEDA = new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 });

// Columnas filtrables de «Últimas consultas»: el filtro actúa sobre todo el mes y luego se recortan las últimas.
const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "fecha", label: "Fecha", tipo: "fecha" },
  { id: "servicio", label: "Servicio", tipo: "texto" },
  { id: "usuario", label: "Consultado por", tipo: "texto" },
  { id: "resultado", label: "Resultado", tipo: "seleccion", opciones: (["Exitosa", "Fallida"] as const).map((v) => ({ value: v, label: v })) },
];
const ACCESORES = {
  columnas: {
    fecha: (r: RegistroHistorial) => r.fecha,
    servicio: (r: RegistroHistorial) => r.servicio,
    usuario: (r: RegistroHistorial) => r.nombreUsuario || "Usuario de la compañía",
    resultado: (r: RegistroHistorial) => r.resultado,
  },
  busqueda: (r: RegistroHistorial) => [r.servicio, r.nombreUsuario],
};

/** Cuántas consultas mostrar en el inicio. El historial completo está en «Historial». */
const ULTIMAS = 5;

/**
 * Inicio de IRUC: cupo del ciclo, consultas de hoy, gasto del mes, fallidas, últimas consultas, consumo por servicio y
 * servicios disponibles. Todo sale de core-iruc: el cupo de `/servicios`, el historial y el reporte del cliente.
 */
export function InicioIruc({ cargar = cargarInicio }: { cargar?: () => Promise<DatosInicio> }) {
  const router = useRouter();
  const [intento, setIntento] = useState(0);
  const [estado, setEstado] = useState<{ intento: number; datos: DatosInicio | null } | null>(null);

  useEffect(() => {
    let vigente = true;
    cargar()
      .then((datos) => vigente && setEstado({ intento, datos }))
      .catch(() => vigente && setEstado({ intento, datos: null }));
    return () => {
      vigente = false;
    };
  }, [cargar, intento]);

  const actual = estado?.intento === intento ? estado : null;
  const datos = actual?.datos ?? null;
  const status: UiStatus = !actual ? "loading" : datos === null ? "error" : "ready";
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO });
  const delMes = useMemo(() => datos?.consultasDelMes ?? [], [datos]);
  const ultimas = useMemo(
    () => filtrarFilas(delMes, filtros.condiciones, filtros.busqueda, ACCESORES).slice(0, ULTIMAS),
    [delMes, filtros.condiciones, filtros.busqueda],
  );
  const columnas: DataTableColumn<RegistroHistorial>[] = [
    { key: "fecha", header: encabezadoFiltrable(COLUMNAS_FILTRO, "fecha", filtros), render: (r) => formatearFechaHora(r.fecha) },
    { key: "servicio", header: encabezadoFiltrable(COLUMNAS_FILTRO, "servicio", filtros), render: (r) => <span className="font-semibold">{r.servicio}</span> },
    { key: "usuario", header: encabezadoFiltrable(COLUMNAS_FILTRO, "usuario", filtros), render: (r) => r.nombreUsuario || "Usuario de la compañía" },
    { key: "resultado", header: encabezadoFiltrable(COLUMNAS_FILTRO, "resultado", filtros), render: (r) => <StatusBadge label={r.resultado} tone={TONO[r.resultado]} /> },
    { key: "cobro", header: "Cobro", render: (r) => (r.resultado === "Exitosa" ? "Descontada" : "No descontada") },
  ];

  const cupo = useMemo(() => {
    if (!datos) return { total: 0, usado: 0 };
    return {
      total: datos.habilitaciones.reduce((s, h) => s + h.total, 0),
      usado: datos.habilitaciones.reduce((s, h) => s + h.usado, 0),
    };
  }, [datos]);

  const quedan = cupo.total - cupo.usado;

  return (
    <section aria-labelledby="titulo-inicio" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-inicio"
        aria-labelledby="titulo-inicio"
        titulo="Inicio de IRUC"
        descripcion="Cupo del ciclo, consultas del mes y servicios disponibles"
        icono="consulta-placa"
        acciones={
          <Button onClick={() => router.push("/consulta")} disabled={status !== "ready"}>
            Nueva consulta
          </Button>
        }
      />

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el inicio." onRetry={() => setIntento((n) => n + 1)}>
        {datos && (
          <>
            {cupo.total > 0 && quedan <= Math.ceil(cupo.total * 0.2) && (
              <div role="status" className="rounded-[9px] border border-[#f9ac00] bg-[#fff1cc] px-4 py-3 text-sm">
                <strong>
                  Te quedan {quedan} de {cupo.total} consultas del ciclo.
                </strong>{" "}
                Cuando se agoten, las consultas se rechazan hasta la siguiente recarga.
              </div>
            )}

            <div className={METRICAS_GRID_CLS}>
              <TarjetaMetrica etiqueta="Cupo usado" cifra={`${cupo.usado} de ${cupo.total}`} icono="consulta-placa" pie={`Quedan ${quedan} consultas del ciclo`} />
              <TarjetaMetrica etiqueta="Consultas hoy" cifra={datos.consultasHoy} icono="rapido" pie="Exitosas y fallidas" />
              <TarjetaMetrica etiqueta="Gasto del mes" cifra={MONEDA.format(datos.gastoDelMes)} icono="reportes" pie="Lo que paga la compañía en consultas" />
              <TarjetaMetrica
                etiqueta="Fallidas del mes"
                cifra={datos.fallidasDelMes}
                icono="historial-placa"
                pie="Quedan registradas; no se cobran"
                pendiente={datos.fallidasDelMes > 0}
              />
            </div>

            <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
              <div className="flex min-w-0 flex-col gap-4">
                <section aria-labelledby="titulo-ultimas" className={PANEL}>
                  <h2 id="titulo-ultimas" className="mb-1 text-base font-semibold">
                    Últimas consultas
                  </h2>
                  <p className="mb-3 text-sm text-[color:var(--di-text-tertiary)]">Las fallidas quedan registradas, pero no se cobran.</p>
                  {datos.consultasDelMes.length === 0 ? (
                    <p className="text-sm text-[color:var(--di-text-tertiary)]">Todavía no hay consultas este mes.</p>
                  ) : ultimas.length === 0 ? (
                    <p className="text-sm text-[color:var(--di-text-tertiary)]">Ninguna consulta coincide con los filtros elegidos.</p>
                  ) : (
                    <DataTable ariaLabel="Últimas consultas" columns={columnas} rows={ultimas} getRowKey={(r) => r.id} />
                  )}
                  <div className="mt-3">
                    <Button variant="secondary" onClick={() => router.push("/historial")}>
                      Ver historial completo
                    </Button>
                  </div>
                </section>

                <section aria-labelledby="titulo-consumo" className={PANEL}>
                  <h2 id="titulo-consumo" className="mb-3 text-base font-semibold">
                    Consumo por servicio
                  </h2>
                  {datos.habilitaciones.length === 0 ? (
                    <p className="text-sm text-[color:var(--di-text-tertiary)]">No hay servicios habilitados.</p>
                  ) : (
                    <ul className="flex flex-col gap-4">
                      {datos.habilitaciones.map((h, i) => {
                        const pct = h.total > 0 ? Math.round((h.usado / h.total) * 100) : 0;
                        const agotado = h.total > 0 && h.usado >= h.total;
                        return (
                          <li key={`${h.id}-${i}`} className="flex min-w-0 flex-col gap-1.5">
                            <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
                              <span className="min-w-0 break-words text-sm font-semibold text-[color:var(--di-text-primary)]">{h.nombre}</span>
                              <span className="text-sm text-[color:var(--di-text-secondary)]">
                                <strong className="text-[color:var(--di-text-primary)]">{h.usado}</strong> de {h.total} · {Math.min(100, pct)} % usado
                              </span>
                            </div>
                            <BarraProgreso etiqueta={h.nombre} valor={h.usado} maximo={h.total} textoValor={`${h.usado} de ${h.total}`} />
                            <span className="text-xs text-[color:var(--di-text-tertiary)]">
                              {agotado ? "Cupo agotado: las consultas se rechazan hasta la recarga." : `Quedan ${h.total - h.usado} consultas de este servicio.`}
                            </span>
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </section>
              </div>

              <section aria-labelledby="titulo-servicios" className={`${PANEL} self-start`}>
                <h2 id="titulo-servicios" className="mb-3 text-base font-semibold">
                  Servicios disponibles
                </h2>
                {datos.habilitaciones.length === 0 ? (
                  <p className="text-sm text-[color:var(--di-text-tertiary)]">Tu compañía no tiene servicios habilitados.</p>
                ) : (
                  <ul className="flex flex-col gap-1">
                    {datos.habilitaciones.map((h, i) => {
                      const agotado = h.total > 0 && h.usado >= h.total;
                      return (
                        <li key={`${h.id}-${i}`} className="flex min-w-0 items-start gap-3 rounded-[7px] px-2 py-2.5 hover:bg-[color:var(--di-surface-sunken)]">
                          <span
                            aria-hidden="true"
                            className={`mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full ${agotado ? "bg-[color:var(--di-danger)]" : "bg-[color:var(--di-success)]"}`}
                          />
                          <div className="flex min-w-0 flex-col">
                            <span className="break-words text-sm font-semibold leading-snug text-[color:var(--di-text-primary)]">{h.nombre}</span>
                            <span className="text-xs text-[color:var(--di-text-tertiary)]">
                              {agotado ? "Cupo agotado" : `${h.total - h.usado} consultas disponibles`}
                            </span>
                          </div>
                        </li>
                      );
                    })}
                  </ul>
                )}
              </section>
            </div>
          </>
        )}
      </UiStateBoundary>
    </section>
  );
}
