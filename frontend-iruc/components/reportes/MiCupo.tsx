"use client";

import { useCallback, useEffect, useId, useState } from "react";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { ApiError } from "@/lib/api";
import { ToastProvider, useToast } from "../Toast";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { sufijoFecha } from "@/lib/exportar/csv";
import { descargarArchivo } from "@/lib/exportar/descarga";
import { bogotaClock, buildXlsx, XLSX_MIME } from "@/lib/exportar/xlsx";
import { diaDeBogota, formatearFechaHora, formatearNumero, formatearPesos } from "@/lib/formato";
import {
  DIAS_ALERTA_VENCIMIENTO,
  miCupo as miCupoPorDefecto,
  todasLasRecargas,
  type CupoServicio,
  type MiCupo as MiCupoDatos,
  type MiCupoRepositorio,
  type PaginaRecargas,
  type Recarga,
} from "@/lib/habilitaciones/mi-cupo";
import { diaLegible } from "@/lib/reportes/periodo";

const PANEL = "flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";
const AYUDA = "text-sm text-[color:var(--di-text-secondary)]";
const TITULO = "text-base font-bold text-[color:var(--di-text-primary)]";

/** Mensaje cuando el servidor responde 403: el rol no puede ver el cupo de la compañía. */
export const MENSAJE_SIN_PERMISO_CUPO = "Tu rol no puede ver el cupo de la compañía.";
const esProhibido = (e: unknown) => e instanceof ApiError && e.status === 403;

const TONO_ESTADO: Record<string, StatusTone> = {
  Activo: "success",
  Pausado: "warning",
  Vencido: "danger",
  Agotado: "danger",
};

/** «Vence el 31/01/2027 (en 12 días)»; con 15 días o menos se pinta de alerta. */
function vencimiento(s: CupoServicio): { texto: string; alerta: boolean } | null {
  if (!s.periodoFin) return null;
  const fecha = diaLegible(diaDeBogota(s.periodoFin));
  const dias = s.diasParaVencer;
  if (dias == null) return { texto: fecha, alerta: false };
  if (dias < 0) return { texto: `${fecha} (vencido)`, alerta: true };
  if (dias === 0) return { texto: `${fecha} (vence hoy)`, alerta: true };
  return {
    texto: `${fecha} (en ${formatearNumero(dias)} ${dias === 1 ? "día" : "días"})`,
    alerta: dias <= DIAS_ALERTA_VENCIMIENTO,
  };
}

function Tarjeta({ s }: { s: CupoServicio }) {
  const vence = vencimiento(s);
  const pocas = vence?.alerta ?? false;
  return (
    <li className={PANEL} data-testid="tarjeta-cupo">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className={TITULO}>{s.servicioNombre}</h3>
        {s.estado ? <StatusBadge label={s.estado} tone={TONO_ESTADO[s.estado] ?? "neutral"} /> : null}
      </div>
      <p>
        <strong className="text-2xl text-[color:var(--di-action)]">{s.cuposDisponibles == null ? "—" : formatearNumero(s.cuposDisponibles)}</strong>{" "}
        <span className={AYUDA}>consultas disponibles</span>
      </p>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt className={AYUDA}>Saldo</dt>
        <dd className="text-right font-semibold">{s.saldo == null ? "—" : formatearPesos(s.saldo)}</dd>
        <dt className={AYUDA}>Precio por consulta</dt>
        <dd className="text-right font-semibold">{s.precioUnitario == null ? "—" : formatearPesos(s.precioUnitario)}</dd>
        {vence ? (
          <>
            <dt className={AYUDA}>Vence</dt>
            <dd className="text-right font-semibold">{vence.texto}</dd>
          </>
        ) : null}
        {s.alcanzaDias != null && (s.cuposDisponibles ?? 0) > 0 ? (
          <>
            <dt className={AYUDA}>Al ritmo actual alcanza</dt>
            <dd className="text-right font-semibold">{`unos ${formatearNumero(s.alcanzaDias)} ${s.alcanzaDias === 1 ? "día" : "días"}`}</dd>
          </>
        ) : null}
      </dl>
      {pocas ? <InlineAlert tone="warning">Este cupo vence pronto. Pide la recarga a FLIT para no quedarte sin el servicio.</InlineAlert> : null}
    </li>
  );
}

export interface MiCupoProps {
  repo?: MiCupoRepositorio;
}

/**
 * Pestaña «Mi cupo» de Reportes (solo el administrador de la compañía): tarjetas por servicio con saldo, cupos, precio
 * y vencimiento, y debajo el historial de recargas con filtro de fechas, paginación y Excel.
 */
export function MiCupo(props: MiCupoProps) {
  return (
    <ToastProvider>
      <Pantalla {...props} />
    </ToastProvider>
  );
}

function Pantalla({ repo = miCupoPorDefecto }: MiCupoProps) {
  const [datos, setDatos] = useState<{
    intento: number;
    cupo: MiCupoDatos | null;
    prohibido?: boolean;
  } | null>(null);
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    let vigente = true;
    repo
      .cupo()
      .then((cupo) => vigente && setDatos({ intento, cupo }))
      .catch((e: unknown) => vigente && setDatos({ intento, cupo: null, prohibido: esProhibido(e) }));
    return () => {
      vigente = false;
    };
  }, [repo, intento]);

  const actual = datos?.intento === intento ? datos : null;
  const status: UiStatus = !actual ? "loading" : actual.cupo === null ? "error" : "ready";
  const reintentar = useCallback(() => setIntento((n) => n + 1), []);

  return (
    <section aria-label="Mi cupo" className="flex flex-col gap-4">
      <p className={AYUDA}>Lo que tienes disponible en cada servicio y lo que has recargado.</p>
      <UiStateBoundary status={status} errorMessage={actual?.prohibido ? MENSAJE_SIN_PERMISO_CUPO : "No se pudo cargar tu cupo."} onRetry={actual?.prohibido ? undefined : reintentar}>
        {actual?.cupo && actual.cupo.servicios.length === 0 ? (
          <EstadoVacio titulo="Aún no tienes servicios habilitados" mensaje="Cuando FLIT habilite un servicio para tu compañía, aquí verás su saldo, precio y vencimiento." />
        ) : (
          <ul aria-label="Cupo por servicio" className="grid list-none gap-4 p-0 sm:grid-cols-2 lg:grid-cols-3">
            {actual?.cupo?.servicios.map((s) => (
              <Tarjeta key={s.habilitacionId} s={s} />
            ))}
          </ul>
        )}
      </UiStateBoundary>
      <Recargas repo={repo} />
    </section>
  );
}

function Recargas({ repo }: { repo: MiCupoRepositorio }) {
  const base = useId();
  const avisar = useToast().show;
  const pg = usePaginacion("iruc.mi-cupo-recargas");
  const { page, pageSize } = pg;
  const [borrador, setBorrador] = useState({ desde: "", hasta: "" });
  const [aplicado, setAplicado] = useState({ desde: "", hasta: "" });
  const [datos, setDatos] = useState<{
    clave: string;
    pagina: PaginaRecargas | null;
    prohibido?: boolean;
  } | null>(null);
  const [intento, setIntento] = useState(0);
  const [exportando, setExportando] = useState(false);
  const clave = `${aplicado.desde}|${aplicado.hasta}|${page}|${pageSize}|${intento}`;
  const rangoInvalido = borrador.desde !== "" && borrador.hasta !== "" && borrador.desde > borrador.hasta;

  useEffect(() => {
    let vigente = true;
    repo
      .recargas({ ...aplicado, pagina: page, tamano: pageSize })
      .then((pagina) => vigente && setDatos({ clave, pagina }))
      .catch((e: unknown) => vigente && setDatos({ clave, pagina: null, prohibido: esProhibido(e) }));
    return () => {
      vigente = false;
    };
  }, [repo, aplicado, page, pageSize, clave]);

  const actual = datos?.clave === clave ? datos : null;
  const pagina = actual?.pagina ?? null;
  const status: UiStatus = !actual ? "loading" : pagina === null ? "error" : "ready";
  const reintentar = useCallback(() => setIntento((n) => n + 1), []);

  const buscar = () => {
    if (rangoInvalido) return;
    pg.setPage(1);
    setAplicado({ ...borrador });
    setIntento((n) => n + 1);
  };
  const limpiar = () => {
    setBorrador({ desde: "", hasta: "" });
    setAplicado({ desde: "", hasta: "" });
    pg.setPage(1);
    setIntento((n) => n + 1);
  };

  const descargarExcel = async () => {
    setExportando(true);
    try {
      const todas = await todasLasRecargas(repo, aplicado);
      if (todas.length === 0) {
        avisar("No hay recargas para exportar.", "error");
        return;
      }
      const libro = buildXlsx({
        name: "Recargas",
        columns: [
          { header: "Fecha", width: 18 },
          { header: "Servicio", width: 36 },
          { header: "Consultas", width: 12 },
          { header: "Valor pagado", width: 16 },
          { header: "Precio por consulta", width: 18 },
          { header: "Saldo antes", width: 16 },
          { header: "Saldo después", width: 16 },
        ],
        rows: todas.map((r) => [bogotaClock(r.fecha), r.servicioNombre, r.cupos, r.valorPagado, r.precioUnitario ?? "", r.saldoAnterior ?? "", r.saldoNuevo ?? ""]),
      });
      descargarArchivo(`recargas-${sufijoFecha()}.xlsx`, libro, XLSX_MIME);
    } catch {
      avisar("No se pudo armar el Excel. Intenta de nuevo.", "error");
    } finally {
      setExportando(false);
    }
  };

  const pesos = (v?: number | null) => (v == null ? "—" : formatearPesos(v));
  const columnas: DataTableColumn<Recarga>[] = [
    { key: "fecha", header: "Fecha", render: (r) => formatearFechaHora(r.fecha) },
    {
      key: "servicio",
      header: "Servicio",
      render: (r) => <span className="font-semibold">{r.servicioNombre}</span>,
    },
    { key: "cupos", header: "Consultas", render: (r) => formatearNumero(r.cupos) },
    { key: "valor", header: "Valor pagado", render: (r) => pesos(r.valorPagado) },
    { key: "precio", header: "Precio por consulta", render: (r) => pesos(r.precioUnitario) },
    { key: "antes", header: "Saldo antes", render: (r) => pesos(r.saldoAnterior) },
    { key: "despues", header: "Saldo después", render: (r) => pesos(r.saldoNuevo) },
  ];
  const sinRecargas = pagina !== null && pagina.total === 0;

  return (
    <section aria-labelledby={`${base}-titulo`} className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id={`${base}-titulo`} className={TITULO}>
          Recargas
        </h2>
        <Button variant="secondary" onClick={() => void descargarExcel()} disabled={status !== "ready" || exportando}>
          Descargar Excel
        </Button>
      </div>
      <form
        aria-label="Filtro de recargas"
        className={PANEL}
        onSubmit={(e) => {
          e.preventDefault();
          buscar();
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor={`${base}-desde`} className={WIZARD_LABEL}>
              Desde
            </label>
            <input
              id={`${base}-desde`}
              type="date"
              className={WIZARD_INPUT}
              value={borrador.desde}
              max={borrador.hasta || undefined}
              onChange={(e) => setBorrador((b) => ({ ...b, desde: e.target.value }))}
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${base}-hasta`} className={WIZARD_LABEL}>
              Hasta
            </label>
            <input
              id={`${base}-hasta`}
              type="date"
              className={WIZARD_INPUT}
              value={borrador.hasta}
              min={borrador.desde || undefined}
              onChange={(e) => setBorrador((b) => ({ ...b, hasta: e.target.value }))}
            />
          </div>
        </div>
        {rangoInvalido ? <InlineAlert tone="error">La fecha inicial no puede ser posterior a la final.</InlineAlert> : null}
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={limpiar}>
            Limpiar
          </Button>
          <Button type="submit" disabled={rangoInvalido}>
            Buscar
          </Button>
        </div>
      </form>
      {exportando ? <VehicleLoader label="Armando el Excel…" /> : null}
      <p role="status" className={AYUDA}>
        {pagina ? `${formatearNumero(pagina.total)} ${pagina.total === 1 ? "recarga" : "recargas"}` : ""}
      </p>
      <UiStateBoundary status={status} errorMessage={actual?.prohibido ? MENSAJE_SIN_PERMISO_CUPO : "No se pudieron cargar las recargas."} onRetry={actual?.prohibido ? undefined : reintentar}>
        {sinRecargas ? (
          <EstadoVacio titulo="No hay recargas para mostrar" mensaje="Ninguna recarga coincide con las fechas elegidas." />
        ) : (
          <DataTable
            ariaLabel="Recargas de la compañía"
            columns={columnas}
            rows={pagina?.filas ?? []}
            getRowKey={(r) => r.id}
            pagination={{
              page,
              pageSize,
              totalCount: pagina?.total ?? 0,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
        )}
      </UiStateBoundary>
    </section>
  );
}
