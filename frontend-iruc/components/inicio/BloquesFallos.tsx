"use client";

import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Icono } from "@flit/ui/Icono";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { type UiStatus } from "@flit/ui/UiStateBoundary";
import { BarList } from "@/components/reportes/BarList";
import { nombreDeUsuario } from "@/components/reportes/PorUsuario";
import type { RegistroHistorial } from "@/lib/consulta/tipos";
import { formatearFechaHora, formatearNumero } from "@/lib/formato";
import type { TotalesTramo } from "@/lib/inicio/api";
import { tasaExito } from "@/lib/inicio/analisis";
import { SIN_MOTIVO, estadoProveedor, segundos, textoMotivo, type EstadoProveedor, type ProveedorMotivo, type ReporteFallos } from "@/lib/inicio/fallos";
import { AYUDA, Bloque } from "./Bloque";
import { usePeriodoTexto } from "./PeriodoTexto";

const pct = (v: number) => `${v.toFixed(1).replace(".", ",")} %`;

/** Tono del chip de un motivo: sin motivo, neutro; datos del usuario, aviso; el resto, peligro. */
export function tonoMotivo(motivo?: string | null): StatusTone {
  if (!motivo || motivo === "sin_motivo") return "neutral";
  return motivo === "dato_no_encontrado" || motivo === "dato_invalido" ? "warning" : "danger";
}

const MENSAJE_SIN_PERMISO_FALLOS = "Tu rol no puede ver los fallos.";

/** Tarjetas de «Fallos»: fallidas del mes, tasa de éxito (con puntos contra el mes pasado) y fallos de hoy. */
export function TarjetasFallos({
  fallidasDelMes,
  total,
  anterior,
  fallosHoy,
  normal,
}: {
  fallidasDelMes: number;
  total: TotalesTramo;
  anterior: TotalesTramo | null | undefined;
  fallosHoy: number;
  normal: number | null;
}) {
  const tp = usePeriodoTexto();
  const t = tasaExito(total);
  const tAnt = anterior ? tasaExito(anterior) : null;
  const dif = t !== null && tAnt !== null ? t - tAnt : null;
  const pieTasa =
    dif === null
      ? tp("Exitosas sobre el total del mes")
      : Math.abs(dif) < 0.05
        ? tp("Igual que el mes pasado")
        : tp(`${dif > 0 ? "+" : "−"}${Math.abs(dif).toFixed(1).replace(".", ",")} puntos vs el mes pasado`);
  return (
    <div className={METRICAS_GRID_CLS}>
      <TarjetaMetrica
        etiqueta={tp("Fallidas del mes")}
        cifra={fallidasDelMes}
        icono="historial-placa"
        pie="Quedan registradas; no se cobran"
        pendiente={fallidasDelMes > 0}
      />
      <TarjetaMetrica etiqueta="Tasa de éxito" cifra={t === null ? "—" : pct(t)} icono="porcentaje" pie={pieTasa} />
      <TarjetaMetrica
        etiqueta="Fallos hoy"
        cifra={fallosHoy}
        icono="rapido"
        pie={normal === null ? "Quedan registradas; no se cobran" : `Lo normal son ${normal}`}
        pendiente={fallosHoy > 0 && normal !== null && fallosHoy > normal}
      />
    </div>
  );
}

/** Barras con valor y porcentaje a la derecha, de mayor a menor. */
function itemsConPorcentaje<T>(filas: T[], clave: (f: T) => string, etiqueta: (f: T) => string, cantidad: (f: T) => number, hint?: (f: T) => string) {
  const orden = [...filas].sort((x, y) => cantidad(y) - cantidad(x));
  const total = orden.reduce((s, f) => s + cantidad(f), 0);
  return orden.map((f) => ({
    key: clave(f),
    label: etiqueta(f),
    value: cantidad(f),
    valueLabel: `${formatearNumero(cantidad(f))} · ${total > 0 ? Math.round((cantidad(f) / total) * 100) : 0} %`,
    hint: hint?.(f),
  }));
}

function MotivosBloque({
  status,
  datos,
  onReintentar,
  prohibido,
}: {
  status: UiStatus;
  datos: ReporteFallos | null;
  onReintentar: () => void;
  prohibido?: boolean;
}) {
  const filas = datos?.porMotivo ?? [];
  const total = filas.reduce((s, f) => s + f.cantidad, 0);
  return (
    <Bloque
      id="titulo-por-que-fallan"
      titulo="Por qué fallan"
      ayuda={total > 0 ? `Motivo de las ${formatearNumero(total)} consultas fallidas de los últimos 30 días` : "Últimos 30 días"}
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO_FALLOS : "No se pudieron cargar los motivos de los fallos."}
      vacio={status === "ready" && filas.length === 0 ? "No hubo fallos en los últimos 30 días." : null}
    >
      <BarList
        color="var(--kit-naranja-boton)"
        items={itemsConPorcentaje(
          filas,
          (f) => f.motivo,
          (f) => textoMotivo(f.motivo, f.motivoTexto),
          (f) => f.cantidad,
        )}
      />
    </Bloque>
  );
}

/** Pestaña «Fallos» del cliente: sin nombres de proveedor ni tiempos. */
export function FallosCliente({
  status,
  datos,
  prohibido,
  onReintentar,
  nombreServicio,
  recientes,
  onVerHistorial,
}: {
  status: UiStatus;
  datos: ReporteFallos | null;
  prohibido?: boolean;
  onReintentar: () => void;
  nombreServicio: (codigo: string) => string;
  recientes: RegistroHistorial[];
  onVerHistorial: () => void;
}) {
  const porServicio = (datos?.porServicio ?? []).filter((s) => s.fallidas > 0).sort((a, b) => b.fallidas - a.fallidas);
  const colRecientes: DataTableColumn<RegistroHistorial>[] = [
    { key: "fecha", header: "Fecha", render: (r) => formatearFechaHora(r.fecha) },
    {
      key: "servicio",
      header: "Servicio",
      render: (r) => <span className="font-semibold">{r.servicio}</span>,
    },
    {
      key: "usuario",
      header: "Consultado por",
      render: (r) =>
        nombreDeUsuario({
          usuario: r.usuario,
          nombreUsuario: r.nombreUsuario,
          consultas: 0,
          exitosas: 0,
          fallidas: 0,
          gasto: 0,
        }),
    },
    {
      key: "motivo",
      header: "Motivo",
      render: (r) => <StatusBadge label={textoMotivo(r.motivo, r.motivoTexto)} tone={tonoMotivo(r.motivo)} />,
    },
  ];
  return (
    <>
      <div className="grid gap-4 lg:grid-cols-2">
        <MotivosBloque status={status} datos={datos} onReintentar={onReintentar} prohibido={prohibido} />
        <Bloque
          id="titulo-fallos-servicio"
          titulo="Fallos por servicio"
          status={status}
          onRetry={prohibido ? undefined : onReintentar}
          errorMessage={prohibido ? MENSAJE_SIN_PERMISO_FALLOS : "No se pudieron cargar los fallos por servicio."}
          vacio={status === "ready" && porServicio.length === 0 ? "Ningún servicio tuvo fallos en los últimos 30 días." : null}
        >
          <BarList
            color="var(--kit-naranja-boton)"
            testId="barras-fallos-servicio"
            items={itemsConPorcentaje(
              porServicio,
              (x) => x.servicio,
              (x) => nombreServicio(x.servicio),
              (x) => x.fallidas,
              (x) => `Éxito ${pct(x.tasaExito)}`,
            )}
          />
        </Bloque>
      </div>
      <Bloque
        id="titulo-fallidas-recientes"
        titulo="Fallidas recientes"
        ayuda="Las últimas 10 de este mes."
        vacio={recientes.length === 0 ? "No hay consultas fallidas este mes." : null}
      >
        <DataTable ariaLabel="Fallidas recientes" columns={colRecientes} rows={recientes} getRowKey={(r) => r.id} />
        <div className="mt-3">
          <Button size="sm" variant="secondary" onClick={onVerHistorial}>
            Ver historial
          </Button>
        </div>
      </Bloque>
    </>
  );
}

const ESTADO: Record<EstadoProveedor, { texto: string; tono: StatusTone; icono: "check" | "alerta" | "exclamacion" }> = {
  normal: { texto: "Normal", tono: "success", icono: "check" },
  atencion: { texto: "Atención", tono: "warning", icono: "alerta" },
  degradado: { texto: "Degradado", tono: "danger", icono: "exclamacion" },
};

/** Chip de estado de un proveedor: icono y texto, no solo color. */
export function EstadoChip({ estado }: { estado: EstadoProveedor }) {
  const e = ESTADO[estado];
  return (
    <span className="inline-flex items-center gap-1.5">
      <Icono nombre={e.icono} size={14} />
      <StatusBadge label={e.texto} tone={e.tono} />
    </span>
  );
}

/** «¿Cómo están tus proveedores?»: un chip por proveedor. Se usa en el Resumen y en la pestaña Proveedores del Super Admin. */
export function ProveedoresChips({
  status,
  datos,
  prohibido,
  onReintentar,
}: {
  status: UiStatus;
  datos: ReporteFallos | null;
  prohibido?: boolean;
  onReintentar: () => void;
}) {
  const proveedores = datos?.porProveedor ?? [];
  return (
    <Bloque
      id="titulo-proveedores"
      titulo="¿Cómo están tus proveedores?"
      ayuda="Éxito de los últimos 30 días. Normal desde 95 %, atención de 90 % a 95 % y degradado por debajo de 90 %."
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? "Tu rol no puede ver los proveedores." : "No se pudieron cargar los proveedores."}
      vacio={status === "ready" && proveedores.length === 0 ? "Todavía no hay consultas de proveedores en los últimos 30 días." : null}
    >
      <ul aria-label="Estado de los proveedores" className="m-0 grid list-none gap-3 p-0 sm:grid-cols-2 lg:grid-cols-4">
        {proveedores.map((p) => (
          <li key={p.proveedor} className="rounded-[12px] border border-[color:var(--di-border)] px-3.5 py-2.5">
            <p className="text-sm font-bold">{p.proveedor}</p>
            <p className={AYUDA}>{pct(p.tasaExito)} de éxito</p>
            <div className="mt-1">
              <EstadoChip estado={estadoProveedor(p.tasaExito)} />
            </div>
          </li>
        ))}
      </ul>
    </Bloque>
  );
}

/** «Tiempo de respuesta por servicio»: solo si el servidor lo entrega (Super Admin). Si no llega, no se pinta. */
export function TiempoPorServicio({ datos }: { datos: ReporteFallos | null }) {
  const filas = datos?.porServicioDuracion;
  if (!filas || filas.length === 0) return null;
  const items = [...filas]
    .filter((f) => f.duracionPromedioMs != null)
    .sort((a, b) => (b.duracionPromedioMs ?? 0) - (a.duracionPromedioMs ?? 0))
    .map((f) => ({
      key: f.servicio,
      label: f.servicio,
      value: f.duracionPromedioMs ?? 0,
      valueLabel: segundos(f.duracionPromedioMs),
      hint: `p95 ${segundos(f.duracionP95Ms)} · ${formatearNumero(f.consultas)} consultas`,
    }));
  return (
    <Bloque id="titulo-tiempo-servicio" titulo="Tiempo de respuesta por servicio" ayuda="Tiempo promedio de los últimos 30 días, en segundos.">
      <BarList items={items} testId="barras-tiempo-servicio" />
    </Bloque>
  );
}

/** Pestaña «Proveedores» del Super Admin. */
export function ProveedoresAdmin({
  status,
  datos,
  prohibido,
  onReintentar,
}: {
  status: UiStatus;
  datos: ReporteFallos | null;
  prohibido?: boolean;
  onReintentar: () => void;
}) {
  const proveedores = datos?.porProveedor ?? [];
  const lenta = datos?.masLenta ?? null;
  const columnas: DataTableColumn<(typeof proveedores)[number]>[] = [
    {
      key: "proveedor",
      header: "Proveedor",
      render: (p) => <span className="font-semibold">{p.proveedor}</span>,
    },
    {
      key: "consultas",
      header: "Consultas",
      align: "right",
      render: (p) => formatearNumero(p.consultas),
    },
    { key: "fallos", header: "Fallos", align: "right", render: (p) => formatearNumero(p.fallidas) },
    { key: "exito", header: "Éxito", align: "right", render: (p) => pct(p.tasaExito) },
    {
      key: "promedio",
      header: "Tiempo promedio",
      align: "right",
      render: (p) => segundos(p.duracionPromedioMs),
    },
    { key: "p95", header: "p95", align: "right", render: (p) => segundos(p.duracionP95Ms) },
  ];
  const errorMessage = prohibido ? "Tu rol no puede ver los proveedores." : "No se pudieron cargar los proveedores.";
  const vacio = status === "ready" && proveedores.length === 0 ? "Todavía no hay consultas de proveedores en los últimos 30 días." : null;
  return (
    <>
      <ProveedoresChips status={status} datos={datos} prohibido={prohibido} onReintentar={onReintentar} />
      <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
        <Bloque
          id="titulo-fallos-proveedor"
          titulo="Fallos por proveedor"
          status={status}
          onRetry={prohibido ? undefined : onReintentar}
          errorMessage={errorMessage}
          vacio={vacio}
        >
          <DataTable ariaLabel="Fallos por proveedor" columns={columnas} rows={proveedores} getRowKey={(p) => `${proveedores.indexOf(p)}-${p.proveedor}`} />
        </Bloque>
        <Bloque
          id="titulo-mas-lenta"
          titulo="Consulta más lenta"
          status={status}
          onRetry={prohibido ? undefined : onReintentar}
          errorMessage={errorMessage}
          vacio={status === "ready" && !lenta ? "Todavía no hay tiempos registrados." : null}
        >
          {lenta ? (
            <>
              <p>
                <strong className="text-3xl text-[color:var(--di-action)]">{segundos(lenta.duracionMs)}</strong>
              </p>
              <p className="mt-1 text-sm font-semibold">{lenta.servicio}</p>
              <p className={AYUDA}>{formatearFechaHora(lenta.ocurridoEn)}</p>
            </>
          ) : null}
        </Bloque>
      </div>
      <TiempoPorServicio datos={datos} />
      {datos?.porProveedorMotivo && datos.porProveedorMotivo.length > 0 ? (
        <FallosPorProveedorMotivo filas={datos.porProveedorMotivo} />
      ) : (
        <MotivosBloque status={status} datos={datos} onReintentar={onReintentar} prohibido={prohibido} />
      )}
    </>
  );
}

/** «Fallos por proveedor y motivo» (Super Admin): reemplaza «Por qué fallan» cuando el servidor lo entrega. */
export function FallosPorProveedorMotivo({ filas }: { filas: ProveedorMotivo[] }) {
  const ordenadas = [...filas].sort((a, b) => b.cantidad - a.cantidad);
  const columnas: DataTableColumn<ProveedorMotivo>[] = [
    {
      key: "proveedor",
      header: "Proveedor",
      render: (f) => <span className="font-semibold">{f.proveedor}</span>,
    },
    {
      key: "motivo",
      header: "Motivo",
      render: (f) => <StatusBadge label={textoMotivo(f.motivo, f.motivoTexto)} tone={tonoMotivo(f.motivo)} />,
    },
    { key: "fallos", header: "Fallos", align: "right", render: (f) => formatearNumero(f.cantidad) },
  ];
  return (
    <Bloque id="titulo-fallos-proveedor-motivo" titulo="Fallos por proveedor y motivo" ayuda="Últimos 30 días">
      <DataTable ariaLabel="Fallos por proveedor y motivo" columns={columnas} rows={ordenadas} getRowKey={(f) => `${f.proveedor}-${f.motivo}`} />
    </Bloque>
  );
}

export { SIN_MOTIVO };
