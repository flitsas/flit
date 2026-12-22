"use client";

import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { formatearFechaHora, formatearNumero, formatearPesos } from "@/lib/formato";
import type { EnvioProgramado, EnviosFallidos, FilaPorVencer, HistorialAvisos, RecargasRecientesAdmin, VenceHabilitacion } from "@/lib/inicio/fallos";
import { diaLegible } from "@/lib/reportes/periodo";
import { AYUDA, Bloque } from "./Bloque";

const cuantos = (n: number) => `a ${formatearNumero(n)} ${n === 1 ? "correo" : "correos"}`;
const MENSAJE_SIN_PERMISO = "Tu rol no puede ver esta información.";

/** «Envíos programados»: cuándo salen, si están activos y cómo salió el último. Solo la cantidad de correos, nunca los correos. */
export function EnviosProgramados({
  status,
  datos,
  prohibido,
  onReintentar,
  onAdministrar,
}: {
  status: UiStatus;
  datos: EnvioProgramado[];
  prohibido?: boolean;
  onReintentar: () => void;
  onAdministrar: () => void;
}) {
  const columnas: DataTableColumn<EnvioProgramado>[] = [
    {
      key: "envio",
      header: "Envío",
      render: (e) => <span className="font-semibold">{e.nombre}</span>,
    },
    { key: "cuando", header: "Cuándo", render: (e) => e.frecuencia },
    {
      key: "estado",
      header: "Estado",
      render: (e) => <StatusBadge label={e.activa ? "Activo" : "En pausa"} tone={e.activa ? "success" : "warning"} />,
    },
    {
      key: "ultimo",
      header: "Último envío",
      render: (e) =>
        e.ultimoEnvio ? (
          <span>
            <StatusBadge label={e.ultimoEnvio.entregado ? "Entregado" : "Fallido"} tone={e.ultimoEnvio.entregado ? "success" : "danger"} />{" "}
            {formatearFechaHora(e.ultimoEnvio.fecha)} · {cuantos(e.destinatarios)}
          </span>
        ) : (
          `Aún no se ha enviado · ${cuantos(e.destinatarios)}`
        ),
    },
  ];
  return (
    <Bloque
      id="titulo-envios-programados"
      titulo="Envíos programados"
      ayuda="Tus próximos correos automáticos"
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO : "No se pudieron cargar los envíos programados."}
      vacio={status === "ready" && datos.length === 0 ? "No tienes envíos programados." : null}
    >
      <DataTable ariaLabel="Envíos programados" columns={columnas} rows={datos} getRowKey={(e) => e.consultaId} />
      <div className="mt-3">
        <Button size="sm" variant="secondary" onClick={onAdministrar}>
          Administrar envíos
        </Button>
      </div>
    </Bloque>
  );
}

/** «Avisos que te enviamos»: solo para quien ve dinero. Cuántos correos, no a quién. */
export function AvisosEnviados({
  status,
  datos,
  prohibido,
  onReintentar,
}: {
  status: UiStatus;
  datos: HistorialAvisos | null;
  prohibido?: boolean;
  onReintentar: () => void;
}) {
  const avisos = datos?.avisos ?? [];
  return (
    <Bloque
      id="titulo-avisos-enviados"
      titulo="Avisos que te enviamos"
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO : "No se pudieron cargar los avisos."}
      vacio={status === "ready" && avisos.length === 0 ? "Todavía no te hemos enviado avisos." : null}
    >
      <ul aria-label="Avisos enviados" className="m-0 flex list-none flex-col gap-2 p-0">
        {avisos.map((a, i) => (
          <li key={`${a.tipo}-${a.fecha}-${i}`} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 text-sm">
            <span>
              <strong>{a.tipoTexto}</strong>
              {a.servicio ? ` · ${a.servicio}` : ""}
            </span>
            <span className="flex flex-wrap items-center gap-2">
              <StatusBadge label={a.entregado ? "Entregado" : "No entregado"} tone={a.entregado ? "success" : "danger"} />
              <span className={AYUDA}>
                {formatearFechaHora(a.fecha)}
                {a.correos != null ? ` · ${cuantos(a.correos)}` : ""}
              </span>
            </span>
          </li>
        ))}
      </ul>
      <p className={`mt-3 ${AYUDA}`}>Solo mostramos cuántos correos, no a quién.</p>
      {datos?.truncado ? <p className={AYUDA}>Mostrando los más recientes.</p> : null}
    </Bloque>
  );
}

const tonoDias = (dias: number | null): StatusTone => (dias === null ? "neutral" : dias <= 7 ? "danger" : dias <= 30 ? "warning" : "success");

/** «Cupos por vencer» del Super Admin: del vencimiento más cercano al más lejano. */
export function CuposPorVencer({
  status,
  filas,
  truncado,
  prohibido,
  onReintentar,
  etiqueta,
  onVerCompania,
}: {
  status: UiStatus;
  filas: FilaPorVencer[];
  truncado: boolean;
  prohibido?: boolean;
  onReintentar: () => void;
  etiqueta: (f: VenceHabilitacion) => string;
  onVerCompania?: (tenantId: string) => void;
}) {
  const pg = usePaginacion("iruc.inicio-cupos-vencer");
  const columnas: DataTableColumn<(typeof filas)[number]>[] = [
    {
      key: "compania",
      header: "Compañía",
      render: (f) => <span className="font-semibold">{etiqueta(f)}</span>,
    },
    { key: "servicio", header: "Servicio", render: (f) => f.servicioNombre },
    {
      key: "vence",
      header: "Vence",
      render: (f) => (f.fin && f.dias !== null ? <StatusBadge label={diaLegible(f.fin.slice(0, 10))} tone={tonoDias(f.dias)} /> : "Sin fecha"),
    },
    {
      key: "dias",
      header: "Días",
      align: "right",
      render: (f) => (f.dias === null ? "—" : f.dias === 0 ? "Hoy" : formatearNumero(f.dias)),
    },
    // Saldo y «alcanza» solo si el servidor ya los entrega: hoy /habilitaciones no los trae, y no se inventan.
    ...(filas.some((f) => f.saldo != null)
      ? ([
          {
            key: "saldo",
            header: "Saldo",
            align: "right",
            render: (f) => (f.saldo == null ? "—" : formatearPesos(f.saldo)),
          },
        ] as DataTableColumn<(typeof filas)[number]>[])
      : []),
    ...(filas.some((f) => f.alcanzaDias != null)
      ? ([
          {
            key: "alcanza",
            header: "Alcanza",
            align: "right",
            render: (f) => (f.alcanzaDias == null ? "—" : f.alcanzaDias > 365 ? "Más de un año" : `${formatearNumero(f.alcanzaDias)} días`),
          },
        ] as DataTableColumn<(typeof filas)[number]>[])
      : []),
    ...(onVerCompania
      ? ([
          {
            key: "accion",
            header: "Acción",
            align: "right",
            render: (f) => (
              <Button size="sm" variant="secondary" aria-label={`Ver compañía ${etiqueta(f)}`} onClick={() => onVerCompania(f.tenantId)}>
                Ver compañía
              </Button>
            ),
          },
        ] as DataTableColumn<(typeof filas)[number]>[])
      : []),
  ];
  return (
    <Bloque
      id="titulo-cupos-por-vencer"
      titulo="Cupos por vencer"
      ayuda="Lo más urgente primero. Entran los que vencen y los que alcanzan 14 días o menos. En rojo, 7 días o menos; en ámbar, 30 o menos."
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO : "No se pudieron cargar los vencimientos."}
      vacio={status === "ready" && filas.length === 0 ? "No hay servicios por vencer." : null}
    >
      <DataTable
        ariaLabel="Cupos por vencer"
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
      {truncado ? <p className={`mt-2 ${AYUDA}`}>Hay más habilitaciones de las que se pudieron leer; se muestran las primeras.</p> : null}
    </Bloque>
  );
}

/** «Recargas recientes» de todas las compañías (Super Admin), con el total del mes. Si el servidor no lo tiene, no se pinta. */
export function RecargasRecientesSuper({
  status,
  datos,
  prohibido,
  onReintentar,
  etiqueta,
}: {
  status: UiStatus;
  datos: RecargasRecientesAdmin | null;
  prohibido?: boolean;
  onReintentar: () => void;
  etiqueta: (tenantId: string, cliente: string) => string;
}) {
  if (status === "ready" && (!datos || datos.disponible === false)) return null;
  const recargas = datos?.recargas ?? [];
  const columnas: DataTableColumn<(typeof recargas)[number]>[] = [
    { key: "fecha", header: "Fecha", render: (r) => formatearFechaHora(r.fecha) },
    {
      key: "compania",
      header: "Compañía",
      render: (r) => <span className="font-semibold">{etiqueta(r.tenantId, r.cliente)}</span>,
    },
    { key: "servicio", header: "Servicio", render: (r) => r.servicio },
    { key: "valor", header: "Valor", align: "right", render: (r) => formatearPesos(r.valor) },
  ];
  return (
    <Bloque
      id="titulo-recargas-recientes-admin"
      titulo="Recargas recientes"
      ayuda="Últimos 30 días"
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO : "No se pudieron cargar las recargas."}
      vacio={status === "ready" && recargas.length === 0 ? "No hubo recargas en los últimos 30 días." : null}
    >
      <DataTable
        ariaLabel="Recargas recientes"
        columns={columnas}
        rows={recargas}
        getRowKey={(r) => `${recargas.indexOf(r)}-${r.tenantId}-${r.fecha}-${r.servicio}-${r.valor}`}
      />
      {datos ? (
        <p className={`mt-3 ${AYUDA}`}>
          Recargas del mes: {formatearPesos(datos.totalMes)} ({formatearNumero(datos.cantidadMes)}){datos.truncado ? ". Se muestran las más recientes." : ""}
        </p>
      ) : null}
    </Bloque>
  );
}

/** «Envíos programados fallidos» de la semana (Super Admin). Si el servidor no lo tiene, no se pinta. */
export function EnviosProgramadosFallidos({
  status,
  datos,
  prohibido,
  onReintentar,
  etiqueta,
  onVerCompania,
}: {
  status: UiStatus;
  datos: EnviosFallidos | null;
  prohibido?: boolean;
  onReintentar: () => void;
  etiqueta: (tenantId: string, cliente: string) => string;
  onVerCompania: (tenantId: string) => void;
}) {
  if (status === "ready" && (!datos || datos.disponible === false)) return null;
  const lista = datos?.programaciones ?? [];
  const n = datos?.total ?? lista.length;
  return (
    <Bloque
      id="titulo-envios-fallidos"
      titulo="Envíos programados fallidos"
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO : "No se pudieron cargar los envíos fallidos."}
      vacio={status === "ready" && lista.length === 0 ? "No hay envíos fallidos" : null}
    >
      <p className="mb-2 text-sm font-semibold">
        {n === 1 ? "1 envío no se entregó esta semana" : `${formatearNumero(n)} envíos no se entregaron esta semana`}
      </p>
      <ul aria-label="Envíos fallidos" className="m-0 flex list-none flex-col gap-2 p-0">
        {lista.slice(0, 5).map((e) => (
          <li key={`${e.consultaId}-${e.fecha}`} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 text-sm">
            <span>
              <strong>{e.nombre}</strong> · {etiqueta(e.tenantId, e.cliente)}
            </span>
            <span className="flex flex-wrap items-center gap-2">
              <span className={AYUDA}>{formatearFechaHora(e.fecha)}</span>
              <Button
                size="sm"
                variant="secondary"
                aria-label={`Ver compañía ${etiqueta(e.tenantId, e.cliente)} para reintentar`}
                onClick={() => onVerCompania(e.tenantId)}
              >
                Ver compañía para reintentar
              </Button>
            </span>
          </li>
        ))}
      </ul>
      {lista.length > 5 ? <p className={`mt-2 ${AYUDA}`}>Y {formatearNumero(lista.length - 5)} más.</p> : null}
    </Bloque>
  );
}
