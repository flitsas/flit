"use client";

import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { type UiStatus } from "@flit/ui/UiStateBoundary";
import { MENSAJE_SIN_PERMISO_CUPO } from "@/components/reportes/MiCupo";
import { BarList } from "@/components/reportes/BarList";
import { nombreDeUsuario } from "@/components/reportes/PorUsuario";
import { diaDeBogota, formatearNumero, formatearPesos } from "@/lib/formato";
import type { TotalesTramo } from "@/lib/inicio/api";
import { MAX_DIAS_CON_CIFRA, costoPorConsulta, diasParaVencer, fechaCorta, tasaExito, type FilaPorServicio } from "@/lib/inicio/analisis";
import { DIAS_ALERTA_VENCIMIENTO, type CupoServicio, type Recarga } from "@/lib/habilitaciones/mi-cupo";
import { diaLegible } from "@/lib/reportes/periodo";
import type { ReportePorUsuario } from "@/lib/reportes/tipos";
import { AYUDA, Bloque } from "./Bloque";
import { BarrasPorDia, Dona, type PuntoDia } from "./Graficos";
import { usePeriodoTexto } from "./PeriodoTexto";

const pct1 = (v: number) => `${v.toFixed(1).replace(".", ",")} %`;

/** «¿En qué gastas?»: gasto del mes por servicio. Solo quien ve dinero. */
export function GastoPorServicio({ filas }: { filas: FilaPorServicio[] }) {
  const tp = usePeriodoTexto();
  const con = filas.filter((f) => f.ingreso > 0);
  const total = con.reduce((s, f) => s + f.ingreso, 0);
  return (
    <Bloque
      id="titulo-en-que-gastas"
      titulo="¿En qué gastas?"
      ayuda="Gasto del mes por servicio"
      vacio={con.length === 0 ? "Todavía no has gastado nada este mes." : null}
    >
      <Dona
        nombre={tp("Gasto del mes por servicio")}
        porciones={con.map((f) => ({
          key: f.id,
          label: f.nombre,
          valor: f.ingreso,
          texto: formatearPesos(f.ingreso),
        }))}
        total={formatearPesos(total)}
        etiquetaTotal={tp("Total del mes")}
      />
    </Bloque>
  );
}

export interface CupoGlobal {
  quedan: number;
  total: number;
  /** Días que alcanza al ritmo del mes; null si no hay ritmo. */
  dias: number | null;
  hoy: string;
}

/** «Tu cupo»: saldo en consultas, hasta cuándo alcanza, vencimiento y última recarga. */
export function TuCupo({
  global,
  cupo,
  recargas,
  onVer,
}: {
  global: CupoGlobal;
  cupo: {
    status: UiStatus;
    servicios: CupoServicio[];
    reintentar: () => void;
    prohibido?: boolean;
  };
  recargas: Recarga[] | null;
  onVer: () => void;
}) {
  const { quedan, total, dias, hoy } = global;
  const hasta =
    dias && dias <= MAX_DIAS_CON_CIFRA ? fechaCorta(new Date(Date.parse(`${hoy}T00:00:00Z`) + dias * 86_400_000).toISOString().slice(0, 10), hoy) : null;
  const vencen = cupo.servicios
    .filter((s) => s.periodoFin)
    .map((s) => s.periodoFin!.slice(0, 10))
    .sort();
  const ultima = recargas && recargas.length > 0 ? [...recargas].sort((a, b) => (a.fecha < b.fecha ? 1 : -1))[0] : null;
  return (
    <Bloque
      id="titulo-tu-cupo"
      titulo="Tu cupo"
      status={cupo.status}
      onRetry={cupo.prohibido ? undefined : cupo.reintentar}
      errorMessage={cupo.prohibido ? MENSAJE_SIN_PERMISO_CUPO : "No se pudo cargar tu cupo."}
    >
      <p>
        <strong className="text-3xl text-[color:var(--di-action)]">{formatearNumero(quedan)}</strong>{" "}
        <span className={AYUDA}>consultas disponibles de {formatearNumero(total)}</span>
      </p>
      <div className="my-2">
        <BarraProgreso etiqueta="Cupo disponible" valor={quedan} maximo={total} textoValor={`${formatearNumero(quedan)} de ${formatearNumero(total)}`} />
      </div>
      {hasta ? (
        <p className="text-sm">
          Te alcanza hasta el <strong>{hasta}</strong>.
        </p>
      ) : dias ? (
        <p className="text-sm">Te alcanza más de un año.</p>
      ) : null}
      <p className={`mt-1 ${AYUDA}`}>
        {vencen.length > 0 ? `Vence el ${diaLegible(vencen[0])}` : "Sin fecha de vencimiento"}
        {ultima ? ` · Última recarga: ${diaLegible(diaDeBogota(ultima.fecha))}` : ""}
      </p>
      <div className="mt-3">
        <Button size="sm" variant="secondary" onClick={onVer}>
          Ver mi cupo
        </Button>
      </div>
    </Bloque>
  );
}

/** «¿Quién consulta más?»: las primeras personas por consultas; el resto se junta en «Otros». */
export function TopUsuarios({
  status,
  datos,
  limite,
  onReintentar,
  onVerTodos,
  conOtros = false,
}: {
  status: UiStatus;
  datos: ReportePorUsuario | null;
  limite: number;
  onReintentar: () => void;
  onVerTodos?: () => void;
  conOtros?: boolean;
}) {
  const filas = [...(datos?.filas ?? [])].sort((a, b) => b.consultas - a.consultas);
  const top = filas.slice(0, limite);
  const resto = filas.slice(limite);
  const items = top.map((f) => ({
    key: f.usuario,
    label: nombreDeUsuario(f),
    value: f.consultas,
    valueLabel: `${formatearNumero(f.consultas)} consultas`,
  }));
  if (conOtros && resto.length > 0) {
    items.push({
      key: "otros",
      label: `Otros ${resto.length}`,
      value: resto.reduce((s, f) => s + f.consultas, 0),
      valueLabel: `${formatearNumero(resto.reduce((s, f) => s + f.consultas, 0))} consultas`,
    });
  }
  return (
    <Bloque
      id={`titulo-quien-consulta-${limite}`}
      titulo="¿Quién consulta más?"
      ayuda="Consultas del mes por persona o integración de tu compañía."
      status={status}
      onRetry={onReintentar}
      errorMessage="No se pudo cargar quién consulta más."
      vacio={status === "ready" && filas.length === 0 ? "Nadie ha consultado este mes." : null}
    >
      <BarList items={items} />
      {datos?.truncado ? <p className={`mt-3 ${AYUDA}`}>Hay más personas de las que se muestran: la lista está cortada.</p> : null}
      {onVerTodos && filas.length > limite ? (
        <div className="mt-3">
          <Button size="sm" variant="secondary" onClick={onVerTodos}>
            Ver todos
          </Button>
        </div>
      ) : null}
    </Bloque>
  );
}

export function ConsultasPorDia({
  status,
  puntos,
  recortado,
  onReintentar,
}: {
  status: UiStatus;
  puntos: PuntoDia[] | null;
  recortado: boolean;
  onReintentar: () => void;
}) {
  const hay = (puntos ?? []).some((p) => p.exitosas + p.fallidas > 0);
  return (
    <Bloque
      id="titulo-consultas-por-dia"
      titulo="Consultas por día"
      ayuda="Tus últimos 30 días, exitosas y fallidas"
      status={status}
      onRetry={onReintentar}
      errorMessage="No se pudieron cargar las consultas por día."
      vacio={status === "ready" && !hay ? "No hubo consultas en los últimos 30 días." : null}
    >
      {puntos ? <BarrasPorDia puntos={puntos} /> : null}
      {recortado ? (
        <p className={`mt-2 ${AYUDA}`}>Hay muchas consultas en este periodo: el gráfico muestra las más recientes y puede quedar incompleto.</p>
      ) : null}
    </Bloque>
  );
}

interface Cambio {
  texto: string;
  tono: StatusTone;
}

/** Cambio en % contra el mes pasado: verde si sube o queda igual, naranja si baja; sin base, lo dice. */
function cambioPorcentual(actual: number, anterior: number, sinBase: string): Cambio {
  if (anterior <= 0) return actual > 0 ? { texto: sinBase, tono: "neutral" } : { texto: "Sin cambio", tono: "neutral" };
  const v = Math.round(((actual - anterior) / anterior) * 100);
  if (v === 0) return { texto: "Igual que el mes pasado", tono: "neutral" };
  return {
    texto: `${v > 0 ? "+" : "−"}${Math.abs(v)} % vs el mes pasado`,
    tono: v > 0 ? "success" : "warning",
  };
}

/** «Comparación con el mes pasado»: el mes en curso contra el mismo tramo del mes pasado, con el cambio al lado de cada cifra. */
export function ComparacionMes({ actual, anterior, verDinero }: { actual: TotalesTramo; anterior: TotalesTramo | null | undefined; verDinero: boolean }) {
  const tp = usePeriodoTexto();
  const sinConsultas = "Sin consultas el mes pasado";
  const sinAnterior = anterior == null;
  const filas: {
    etiqueta: string;
    valor: string;
    cambio: Cambio | null;
    num?: number;
    ant?: number | null;
    fmt?: (n: number) => string;
  }[] = [];

  let cConsultas: Cambio | null = null;
  if (anterior) {
    if (anterior.consultas <= 0)
      cConsultas = actual.consultas > 0 ? { texto: `+${formatearNumero(actual.consultas)} vs 0`, tono: "success" } : { texto: "Sin cambio", tono: "neutral" };
    else {
      const d = actual.consultas - anterior.consultas;
      cConsultas = {
        ...cambioPorcentual(actual.consultas, anterior.consultas, sinConsultas),
        texto:
          d === 0
            ? "Igual que el mes pasado"
            : `${d > 0 ? "+" : "−"}${formatearNumero(Math.abs(d))} (${cambioPorcentual(actual.consultas, anterior.consultas, "").texto.replace(" vs el mes pasado", "")})`,
      };
    }
  }
  filas.push({
    etiqueta: "Consultas",
    valor: formatearNumero(actual.consultas),
    cambio: cConsultas,
    num: actual.consultas,
    ant: anterior ? anterior.consultas : null,
    fmt: formatearNumero,
  });

  if (verDinero)
    filas.push({
      etiqueta: "Gasto",
      valor: formatearPesos(actual.ingreso),
      cambio: anterior ? cambioPorcentual(actual.ingreso, anterior.ingreso, sinConsultas) : null,
      num: actual.ingreso,
      ant: anterior ? anterior.ingreso : null,
      fmt: formatearPesos,
    });

  const t = tasaExito(actual);
  const tAnt = anterior ? tasaExito(anterior) : null;
  let cTasa: Cambio | null = null;
  if (anterior) {
    if (t === null || tAnt === null)
      cTasa = {
        texto: anterior.consultas <= 0 ? sinConsultas : "Sin consultas este mes",
        tono: "neutral",
      };
    else {
      const dif = t - tAnt;
      cTasa =
        Math.abs(dif) < 0.05
          ? { texto: "Igual que el mes pasado", tono: "neutral" }
          : {
              texto: `${dif > 0 ? "+" : "−"}${Math.abs(dif).toFixed(1).replace(".", ",")} puntos`,
              tono: dif > 0 ? "success" : "warning",
            };
    }
  }
  filas.push({ etiqueta: "Tasa de éxito", valor: t === null ? "—" : pct1(t), cambio: cTasa });

  if (verDinero) {
    const c = costoPorConsulta(actual);
    const cAnt = anterior ? costoPorConsulta(anterior) : null;
    filas.push({
      etiqueta: "Costo por consulta",
      valor: c === null ? "—" : formatearPesos(Math.round(c)),
      cambio: anterior
        ? c !== null && cAnt !== null
          ? cambioPorcentual(c, cAnt, sinConsultas)
          : {
              texto: anterior.consultas <= 0 ? sinConsultas : "Sin consultas este mes",
              tono: "neutral",
            }
        : null,
    });
  }
  return (
    <Bloque
      id="titulo-comparacion"
      titulo="Comparación con el mes pasado"
      ayuda={sinAnterior ? "No se pudo leer el mes pasado, por eso no hay comparación." : "Lo que va del mes contra los mismos días del mes pasado"}
    >
      <dl className="m-0 flex flex-col gap-3">
        {filas.map((f) => (
          <div key={f.etiqueta} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 text-sm">
            <dt>{f.etiqueta}</dt>
            <dd className="m-0 flex flex-wrap items-center justify-end gap-2">
              <strong>{f.valor}</strong>
              {f.cambio ? <StatusBadge label={tp(f.cambio.texto)} tone={f.cambio.tono} /> : null}
            </dd>
            {f.num !== undefined && f.ant != null && f.fmt ? (
              <div className="basis-full" data-testid={`barra-comparacion-${f.etiqueta}`}>
                {[
                  { n: "Este mes", v: f.num, c: "var(--kit-azul-relleno)" },
                  { n: "Mes pasado", v: f.ant, c: "var(--di-borde-fuerte, #9AA7B8)" },
                ].map((b) => {
                  const max = Math.max(f.num ?? 0, f.ant ?? 0, 1);
                  return (
                    <div key={b.n} className="flex items-center gap-2 text-xs">
                      <span className="w-24 shrink-0">{tp(b.n)}</span>
                      <span aria-hidden className="h-2 flex-1 rounded-full bg-[#EEF1F5]">
                        <span className="block h-2 rounded-full" style={{ width: `${Math.max(2, (b.v / max) * 100)}%`, background: b.c }} />
                      </span>
                      <span className="w-24 shrink-0 text-right tabular-nums">{f.fmt?.(b.v)}</span>
                    </div>
                  );
                })}
              </div>
            ) : null}
          </div>
        ))}
      </dl>
    </Bloque>
  );
}

/** Tabla «Por servicio». El costo promedio y el gasto solo los ve quien ve dinero. */
export function TablaPorServicio({ filas, verDinero }: { filas: FilaPorServicio[]; verDinero: boolean }) {
  const tp = usePeriodoTexto();
  const columnas: DataTableColumn<FilaPorServicio>[] = [
    {
      key: "servicio",
      header: "Servicio",
      render: (f) => <span className="font-semibold">{f.nombre}</span>,
    },
    {
      key: "consultas",
      header: "Consultas",
      align: "right",
      render: (f) => formatearNumero(f.consultas),
    },
    {
      key: "exito",
      header: "Éxito",
      align: "right",
      render: (f) => (f.consultas > 0 ? `${Math.round((f.exitosas / f.consultas) * 100)} %` : "—"),
    },
    ...(verDinero
      ? ([
          {
            key: "costo",
            header: "Costo promedio",
            align: "right",
            render: (f) => (f.exitosas > 0 ? formatearPesos(Math.round(f.ingreso / f.exitosas)) : "—"),
          },
          {
            key: "gasto",
            header: "Gasto",
            align: "right",
            render: (f) => formatearPesos(f.ingreso),
          },
        ] as DataTableColumn<FilaPorServicio>[])
      : []),
  ];
  return (
    <section aria-labelledby="titulo-por-servicio" className="flex flex-col gap-3">
      <h2 id="titulo-por-servicio" className="text-base font-semibold">
        Por servicio
      </h2>
      {filas.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">{tp("Todavía no hay consultas este mes.")}</p>
      ) : (
        <DataTable ariaLabel={tp("Consumo por servicio del mes")} columns={columnas} rows={filas} getRowKey={(f) => f.id} />
      )}
    </section>
  );
}

/** «Placas repetidas»: solo cuántas y cuánto se pagó, nunca la lista de placas. */
export function PlacasRepetidas({
  status,
  repetidas,
  onReintentar,
}: {
  status: UiStatus;
  repetidas: { cantidad: number; pagado: number } | null;
  onReintentar: () => void;
}) {
  return (
    <Bloque
      id="titulo-placas-repetidas"
      titulo="Placas repetidas"
      ayuda="Misma placa y mismo servicio en 24 horas, en los últimos 30 días"
      status={status}
      onRetry={onReintentar}
      errorMessage="No se pudo calcular las placas repetidas."
    >
      {repetidas && repetidas.cantidad > 0 ? (
        <>
          <p>
            <strong className="text-3xl text-[color:var(--di-action)]">{formatearNumero(repetidas.cantidad)}</strong>{" "}
            <span className={AYUDA}>{repetidas.cantidad === 1 ? "consulta repetida" : "consultas repetidas"}</span>
          </p>
          <p className={`mt-1 ${AYUDA}`}>Pagaste {formatearPesos(repetidas.pagado)} por ellas. Solo se muestra el conteo, no las placas.</p>
        </>
      ) : (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">No hubo consultas repetidas en los últimos 30 días.</p>
      )}
    </Bloque>
  );
}

const estaAgotado = (s: CupoServicio) => s.estado === "Agotado" || s.cuposDisponibles === 0;

const TONO_VENCE: Record<"vencido" | "pronto" | "ok", StatusTone> = {
  vencido: "danger",
  pronto: "warning",
  ok: "success",
};

/** «Cupo por servicio»: saldo, precio, vencimiento con chip de color y días que alcanza. */
export function CupoPorServicio({
  status,
  servicios,
  hoy,
  onReintentar,
  prohibido = false,
}: {
  status: UiStatus;
  servicios: CupoServicio[];
  hoy: string;
  onReintentar: () => void;
  prohibido?: boolean;
}) {
  const columnas: DataTableColumn<CupoServicio>[] = [
    {
      key: "servicio",
      header: "Servicio",
      render: (s) => <span className="font-semibold">{s.servicioNombre}</span>,
    },
    {
      key: "saldo",
      header: "Saldo",
      align: "right",
      render: (s) => (s.saldo == null ? "—" : formatearPesos(s.saldo)),
    },
    {
      key: "precio",
      header: "Precio",
      align: "right",
      render: (s) => (s.precioUnitario == null ? "—" : formatearPesos(s.precioUnitario)),
    },
    {
      key: "vence",
      header: "Vence",
      render: (s) => {
        if (!s.periodoFin) return "Sin fecha";
        const dias = diasParaVencer(s, hoy);
        const tono = dias === null ? "ok" : dias < 0 ? "vencido" : dias <= DIAS_ALERTA_VENCIMIENTO ? "pronto" : "ok";
        return <StatusBadge label={diaLegible(diaDeBogota(s.periodoFin))} tone={TONO_VENCE[tono]} />;
      },
    },
    {
      key: "alcanza",
      header: "Alcanza",
      render: (s) => {
        if (estaAgotado(s)) return <StatusBadge label="Agotado" tone="danger" />;
        return s.alcanzaDias != null
          ? s.alcanzaDias > MAX_DIAS_CON_CIFRA
            ? "Más de un año"
            : `${formatearNumero(s.alcanzaDias)} ${s.alcanzaDias === 1 ? "día" : "días"}`
          : "—";
      },
    },
  ];
  return (
    <Bloque
      id="titulo-cupo-por-servicio"
      titulo="Cupo por servicio"
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO_CUPO : "No se pudo cargar el cupo por servicio."}
      vacio={status === "ready" && servicios.length === 0 ? "Aún no tienes servicios habilitados." : null}
    >
      <DataTable ariaLabel="Cupo por servicio" columns={columnas} rows={servicios} getRowKey={(s) => s.habilitacionId} />
    </Bloque>
  );
}

/** «Recargas recientes»: las últimas que se hicieron a la compañía. */
export function RecargasRecientes({
  status,
  recargas,
  onReintentar,
  onVerTodas,
  prohibido = false,
}: {
  status: UiStatus;
  recargas: Recarga[];
  onReintentar: () => void;
  onVerTodas: () => void;
  prohibido?: boolean;
}) {
  const columnas: DataTableColumn<Recarga>[] = [
    { key: "fecha", header: "Fecha", render: (r) => diaLegible(diaDeBogota(r.fecha)) },
    { key: "servicio", header: "Servicio", render: (r) => r.servicioNombre },
    { key: "valor", header: "Valor", align: "right", render: (r) => formatearPesos(r.valorPagado) },
    { key: "cupos", header: "Consultas", align: "right", render: (r) => formatearNumero(r.cupos) },
  ];
  return (
    <Bloque
      id="titulo-recargas-recientes"
      titulo="Recargas recientes"
      status={status}
      onRetry={prohibido ? undefined : onReintentar}
      errorMessage={prohibido ? MENSAJE_SIN_PERMISO_CUPO : "No se pudieron cargar las recargas."}
      vacio={status === "ready" && recargas.length === 0 ? "Todavía no tienes recargas." : null}
    >
      <DataTable ariaLabel="Recargas recientes" columns={columnas} rows={recargas} getRowKey={(r) => r.id} />
      <div className="mt-3">
        <Button size="sm" variant="secondary" onClick={onVerTodas}>
          Ver todas las recargas
        </Button>
      </div>
    </Bloque>
  );
}
