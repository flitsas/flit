"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { DataTable, InlineAlert, StatusBadge, type DataTableColumn } from "@flit/ui";
import { Placa } from "@flit/ui/Placa";
import { METRICAS_GRID_CLS, TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { useSesion } from "@/components/ComparendosShell";
import { useAbrirDetalle } from "@/components/detalle/useAbrirDetalle";
import { Encabezado } from "@/components/Pantalla";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { BotonExcel } from "@/components/reportes/gestion/excel";
import { hojasVehiculos, parte } from "@/components/reportes/gerente/excelGerente";
import { BarraFiltros, periodoEfectivo, useFiltrosUrl } from "@/components/reportes/gestion/filtrosUrl";
import type { RespuestaGestion } from "@/components/reportes/gestion/tipos";
import { BOTON_PRIMARIO_CLS, controlCls, INPUT_CLS } from "@/components/ui/estilos";
import { apiFetch, ApiError } from "@/lib/api";
import { ESTADO_LEGAL, type Etiqueta } from "@/lib/etiquetas";
import { formatoFecha, formatoPesos } from "@/lib/format/date";
import type { ComparendoFicha, ConductoresGerente, ConductorReincidente, FichaPlaca, PlacaValor, VehiculosGerente } from "@/lib/gerente";
import { hrefBandeja, pesosCorto, textoPeriodo } from "@/lib/reportes";
import { useCarga } from "@/lib/useCarga";

const n = (x: number) => x.toLocaleString("es-CO");
const comparendos = (x: number) => `${n(x)} ${x === 1 ? "comparendo" : "comparendos"}`;
const organismos = (x: number) => (x === 0 ? "organismo sin identificar" : `${n(x)} ${x === 1 ? "organismo" : "organismos"}`);
const TAMANO = 20;
const SIN_EMPRESA = "Elige una empresa para ver la ficha y los conductores";

/** La ficha trae también lo resuelto: «Pagado» e «Inactivo» se suman a los estados legales de la bandeja. */
const ESTADOS_FICHA: Record<string, Etiqueta> = {
  ...ESTADO_LEGAL,
  Pagado: { texto: "Pagado", tono: "success" },
  Inactivo: { texto: "Inactivo", tono: "neutral" },
};

/** Lo que se escribe en el buscador, como lo compara la bandeja: sin espacios ni guiones y en mayúsculas. */
export function normalizarPlaca(texto: string): string {
  return texto.replace(/[\s-]+/g, "").toUpperCase();
}

/** «Juan P. R.» con su documento enmascarado: así se ve el conductor en el ranking (el completo, solo en el detalle). */
export function textoConductor(c: Pick<ConductorReincidente, "tipoDocumento" | "documentoEnmascarado" | "nombreCorto">): string {
  const doc = [c.tipoDocumento, c.documentoEnmascarado].filter(Boolean).join(" ");
  return [doc, c.nombreCorto].filter(Boolean).join(" · ");
}

/**
 * Reportes › Vehículos (Epic #14971, HU #14982): la placa y el conductor que más le cuestan a la empresa. Placas: lo
 * pendiente con el alcance de Gestión (sin fechas, a hoy). Ficha: toda la historia de la placa, sin periodo. Conductores:
 * lo impuesto en el periodo (por defecto, el mes en curso). La ficha y los conductores son de una sola empresa (JULES).
 */
export function VehiculosReporte() {
  const { sesion } = useSesion();
  const esSuperAdmin = !!sesion?.usuario.esSuperAdmin;
  const { filtros, escribir, errorUrl } = useFiltrosUrl();
  const params = useSearchParams();
  const router = useRouter();
  const ruta = usePathname();
  const abrir = useAbrirDetalle();
  const placa = params.get("placa") ? normalizarPlaca(params.get("placa")!) : null;
  const sinEmpresa = esSuperAdmin && !filtros.empresa;
  const conPeriodo = !!(filtros.desde || filtros.hasta);
  const periodo = periodoEfectivo(filtros);
  const alcance = { empresa: filtros.empresa, nit: filtros.nit };
  const base = errorUrl ? null : JSON.stringify(filtros);

  const [pagina, setPagina] = useState(1);
  const [paginaFicha, setPaginaFicha] = useState(1);
  const [texto, setTexto] = useState(placa ?? "");
  // Al cambiar la placa (buscador, ranking o «atrás») la ficha vuelve a la primera página.
  const [placaVista, setPlacaVista] = useState(placa);
  if (placa !== placaVista) {
    setPlacaVista(placa);
    setPaginaFicha(1);
    setTexto(placa ?? "");
  }
  // REX: al cambiar empresa, NIT o periodo, el ranking vuelve a la página 1 (la página 3 de antes puede no existir).
  const [baseVista, setBaseVista] = useState(base);
  if (base !== baseVista) {
    setBaseVista(base);
    setPagina(1);
  }

  const placas = useCarga(base && `vehiculos:${base}:${pagina}`, (signal) =>
    apiFetch<VehiculosGerente>("/reportes/vehiculos", { signal, query: { ...alcance, desde: filtros.desde, hasta: filtros.hasta, pagina } }),
  );
  const ficha = useCarga(base && placa && !sinEmpresa ? `ficha:${base}:${placa}:${paginaFicha}` : null, (signal) =>
    // 404 = la placa no tiene comparendos en el alcance: no es un error técnico, es «no encontrada» (null).
    apiFetch<FichaPlaca>(`/reportes/vehiculos/${encodeURIComponent(placa!)}`, { signal, query: { ...alcance, pagina: paginaFicha } }).catch((e: unknown) => {
      if (e instanceof ApiError && e.status === 404) return null;
      throw e;
    }),
  );
  const conductores = useCarga(base && !sinEmpresa ? `conductores:${base}` : null, (signal) =>
    apiFetch<ConductoresGerente>("/reportes/conductores", { signal, query: { ...alcance, desde: periodo.desde, hasta: periodo.hasta } }),
  );
  // «Lo que se pudo evitar»: el mismo bloque y el mismo alcance de Gestión.
  const gestion = useCarga(base && `vehiculos-evitables:${base}`, (signal) =>
    apiFetch<RespuestaGestion>("/reportes/gestion", { signal, query: { ...alcance, desde: filtros.desde, hasta: filtros.hasta } }),
  );

  // BREGUET: la placa va con push, así «atrás» cierra la ficha y vuelve al ranking.
  const verFicha = (p: string | null) => {
    const q = new URLSearchParams(params.toString());
    if (p) q.set("placa", normalizarPlaca(p));
    else q.delete("placa");
    const s = q.toString();
    router.push(s ? `${ruta}?${s}` : ruta, { scroll: false });
  };
  const refFicha = useRef<HTMLDivElement>(null);
  useEffect(() => {
    // Si se eligió desde el ranking (más abajo), la ficha queda a la vista.
    if (placa) refFicha.current?.scrollIntoView?.({ block: "start", behavior: "smooth" });
  }, [placa]);

  const bandeja = (q: Record<string, string>) => hrefBandeja({ ...q, ...(filtros.nit ? { nits: filtros.nit } : {}) }, { empresa: filtros.empresa, origen: "reportes" });
  // Una fila de «todas las empresas» abre la bandeja de SU empresa: así la cifra coincide.
  const bandejaDe = (q: Record<string, string>, empresaId?: string | null) =>
    hrefBandeja({ ...q, ...(filtros.nit ? { nits: filtros.nit } : {}) }, { empresa: empresaId ?? filtros.empresa, origen: "reportes" });
  // Con periodo, las placas y lo evitable son lo pendiente impuesto en él: el enlace lleva el mismo corte (como Gestión).
  const corteImposicion: Record<string, string> = conPeriodo && filtros.desde && filtros.hasta ? { imposicionDesde: filtros.desde, imposicionHasta: filtros.hasta } : {};
  const noEncontrada = ficha.estado === "ready" && ficha.datos === null;

  const columnasPlacas: DataTableColumn<PlacaValor>[] = [
    {
      key: "placa",
      header: "Placa",
      render: (p) => (
        <span className="inline-flex flex-col items-start gap-1">
          <button type="button" onClick={() => verFicha(p.placa)} aria-label={`Ver la ficha de ${p.placa}`} className="rounded focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]" disabled={sinEmpresa}>
            <Placa placa={p.placa} />
          </button>
          {/* Con «todas las empresas» la misma placa puede salir en dos empresas: la fila dice de cuál es. */}
          {p.empresa && <span className="text-xs text-[color:var(--di-text-tertiary)]">{p.empresa}</span>}
        </span>
      ),
    },
    { key: "cantidad", header: "Pendientes", align: "right", render: (p) => n(p.cantidad) },
    { key: "organismos", header: "Organismos", align: "right", render: (p) => n(p.organismos) },
    { key: "valor", header: "Valor", align: "right", render: (p) => (p.valor === null ? "—" : <span title={formatoPesos(p.valor)}>{pesosCorto(p.valor)}</span>) },
    {
      key: "bandeja",
      header: <span className="sr-only">En la bandeja</span>,
      render: (p) => (
        <Link
          href={bandejaDe({ placas: p.placa, pagado: "false", ...corteImposicion }, p.empresaId)}
          aria-label={`${p.placa}${p.empresa ? ` de ${p.empresa}` : ""}: ${comparendos(p.cantidad)} pendientes ante ${organismos(p.organismos)}${p.valor === null ? "" : ` por ${formatoPesos(p.valor)}`}. Ver en la bandeja`}
          className="inline-flex min-h-11 items-center whitespace-nowrap text-sm font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline"
        >
          Ver en la bandeja
        </Link>
      ),
    },
  ];
  const columnasFicha: DataTableColumn<ComparendoFicha>[] = [
    { key: "numero", header: "Comparendo", render: (c) => <span className="font-semibold">{c.numero}</span> },
    { key: "organismo", header: "Organismo", render: (c) => c.organismo ?? "—" },
    { key: "infraccion", header: "Infracción", render: (c) => `${c.codigo ?? "—"} · ${formatoFecha(c.fechaImposicion)}` },
    {
      key: "estado",
      header: "Estado",
      render: (c) => {
        const e = ESTADOS_FICHA[c.estadoLegal] ?? { texto: c.estadoLegal, tono: "neutral" as const };
        return (
          <span className="inline-flex flex-wrap items-center gap-1">
            <StatusBadge label={e.texto} tone={e.tono} />
            {c.tieneDp && <span className="text-xs text-[color:var(--di-text-tertiary)]">con DP</span>}
          </span>
        );
      },
    },
    { key: "valor", header: "Valor", align: "right", render: (c) => formatoPesos(c.valor) },
  ];
  const columnasConductores: DataTableColumn<ConductorReincidente>[] = [
    {
      key: "conductor",
      header: "Conductor",
      render: (c) => (
        <Link
          href={bandeja({ mismoConductorQue: c.ref, activos: "todos", imposicionDesde: periodo.desde, imposicionHasta: periodo.hasta })}
          aria-label={`${textoConductor(c)}: ${comparendos(c.cantidad)} por ${formatoPesos(c.valor)}. Ver sus comparendos en la bandeja`}
          className="font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline"
        >
          {textoConductor(c)}
        </Link>
      ),
    },
    { key: "cantidad", header: "Comparendos", align: "right", render: (c) => n(c.cantidad) },
    { key: "valor", header: "Valor", align: "right", render: (c) => <span title={formatoPesos(c.valor)}>{pesosCorto(c.valor)}</span> },
    { key: "codigo", header: "Más frecuente", render: (c) => c.codigoFrecuente ?? "—" },
  ];

  const f = ficha.estado === "ready" ? ficha.datos : null;
  const v = placas.estado === "ready" ? placas.datos : null;
  const cd = conductores.estado === "ready" ? conductores.datos : null;
  const ev = gestion.estado === "ready" ? gestion.datos?.gestion.operacion.evitables : undefined;
  // HU #14990: el Excel de la pestaña con lo ya cargado. Una placa sin comparendos (404) no tiene ficha que exportar.
  const excelVehiculos = hojasVehiculos(
    {
      placas: parte(placas),
      conductores: parte(conductores, !sinEmpresa),
      ficha: parte(ficha, !!placa && !sinEmpresa && !noEncontrada),
    },
    conPeriodo,
  );

  return (
    <section className="flex flex-col gap-6">
      <Encabezado
        titulo="Vehículos"
        descripcion="La placa y el conductor que más le cuestan a la empresa: las placas por lo que deben, la ficha de cada una y los conductores que repiten."
      />
      <BarraFiltros
        filtros={filtros}
        escribir={escribir}
        errorUrl={errorUrl}
        vacioSinFechas
        accion={
          <BotonExcel
            corte={{
              pestana: "vehiculos",
              titulo: "Reportes › Vehículos",
              empresa: filtros.empresa,
              nit: filtros.nit,
              desde: filtros.desde,
              hasta: filtros.hasta,
              corte: conPeriodo ? `Placas impuestas en el periodo; conductores del ${textoPeriodo(periodo.desde, periodo.hasta)}` : `Placas: lo pendiente a hoy; conductores del ${textoPeriodo(periodo.desde, periodo.hasta)}`,
              aclaraciones: [...excelVehiculos.notas, ...(sinEmpresa ? [`La ficha y los conductores no se incluyeron: ${SIN_EMPRESA.toLowerCase()}.`] : [])],
            }}
            hojas={placas.estado === "ready" ? () => excelVehiculos.hojas : null}
            // Espera lo que se está viendo: el archivo es el de la pantalla.
            deshabilitado={placas.estado !== "ready" || conductores.estado === "loading" || (!!placa && !sinEmpresa && ficha.estado === "loading") || !!errorUrl}
          />
        }
      />
      <div className="flex flex-wrap items-center gap-2 text-xs" data-testid="vehiculos-alcance">
        <span className="rounded-full border border-[color:var(--di-border)] px-3 py-1 font-semibold text-[color:var(--kit-azul-texto)]">
          Placas: {conPeriodo ? "lo pendiente impuesto en el periodo" : "lo pendiente a hoy"}
        </span>
        <span className="rounded-full border border-[color:var(--di-border)] px-3 py-1 font-semibold text-[color:var(--kit-azul-texto)]">
          Conductores: impuestos del {textoPeriodo(periodo.desde, periodo.hasta)}
        </span>
        <span className="rounded-full border border-[color:var(--di-border)] px-3 py-1 font-semibold text-[color:var(--kit-azul-texto)]">Ficha: toda la historia de la placa</span>
      </div>

      <form
        className="flex flex-wrap items-end gap-2"
        role="search"
        aria-label="Buscar la ficha de una placa"
        onSubmit={(e) => {
          e.preventDefault();
          if (normalizarPlaca(texto)) verFicha(texto);
        }}
      >
        <label className="flex min-w-0 flex-[1_1_12rem] flex-col gap-1 text-[11px] font-semibold text-muted-foreground sm:max-w-xs">
          Placa
          <input
            className={INPUT_CLS}
            value={texto}
            onChange={(e) => setTexto(e.target.value)}
            placeholder="Buscar placa…"
            disabled={sinEmpresa}
            aria-describedby={sinEmpresa ? "vehiculos-sin-empresa" : undefined}
            autoCapitalize="characters"
          />
        </label>
        <button type="submit" className={BOTON_PRIMARIO_CLS} disabled={sinEmpresa || !normalizarPlaca(texto)}>
          Ver ficha
        </button>
        {sinEmpresa && (
          <p id="vehiculos-sin-empresa" className="m-0 basis-full text-xs text-[color:var(--di-text-tertiary)]">
            {SIN_EMPRESA}.
          </p>
        )}
      </form>

      {placa && !sinEmpresa && (
        <div ref={refFicha} className="scroll-mt-4">
          <PanelInicio
            titulo={<span className="sr-only">Ficha de la placa {placa}</span>}
            icono="carro"
            data-testid="ficha-placa"
            accion={
              <button type="button" className={controlCls(false)} onClick={() => verFicha(null)}>
                Cerrar ficha
              </button>
            }
          >
            {ficha.estado === "loading" && <div className="min-h-64" role="status" aria-label={`Cargando la ficha de ${placa}`} />}
            {noEncontrada && <p className="text-sm text-[color:var(--di-text-secondary)]">La placa {placa} no tiene comparendos en esta empresa.</p>}
            {ficha.estado === "error" && (
              <InlineAlert tone="error" compact>
                No se pudo cargar la ficha de {placa}. {ficha.error}{" "}
                <button type="button" className="font-semibold underline" onClick={ficha.recargar}>
                  Reintentar
                </button>
              </InlineAlert>
            )}
            {f && (
              <div className="flex flex-col gap-4">
                <div className="flex flex-wrap items-center gap-3">
                  <Placa placa={f.placa} size="lg" />
                  <p className="m-0 text-[0.8125rem] text-[color:var(--di-text-tertiary)]">
                    {f.primera && f.ultima ? `Infracciones entre el ${formatoFecha(f.primera)} y el ${formatoFecha(f.ultima)}` : "Sin fechas de infracción"} · ante {organismos(f.organismos)}
                  </p>
                </div>
                <div className={METRICAS_GRID_CLS}>
                  <TarjetaMetrica etiqueta="Pendientes" cifra={n(f.pendientes.cantidad)} pie={`${pesosCorto(f.pendientes.valor)} por pagar`} title={formatoPesos(f.pendientes.valor)} />
                  <TarjetaMetrica etiqueta="Resueltos" cifra={n(f.resueltos)} pie="Pagados o cerrados" />
                  <TarjetaMetrica etiqueta="Con DP" cifra={n(f.conDp)} pie={`${n(f.favorables)} ${f.favorables === 1 ? "favorable" : "favorables"}`} />
                  <TarjetaMetrica
                    etiqueta="En cobro coactivo"
                    cifra={n(f.coactivo.cantidad)}
                    pie={f.coactivo.cantidad > 0 ? pesosCorto(f.coactivo.valor) : "Ninguno"}
                    colorCifra={f.coactivo.cantidad > 0 ? "var(--badge-warning-fg)" : "var(--di-text-tertiary)"}
                  />
                </div>
                <DataTable
                  ariaLabel={`Comparendos de la placa ${f.placa}`}
                  tarjeta={false}
                  rows={f.comparendos}
                  getRowKey={(c) => c.id}
                  onRowClick={(c) => abrir(c.id)}
                  columns={columnasFicha}
                  emptyMessage="Sin comparendos."
                  minWidth={720}
                  pagination={
                    f.total > TAMANO
                      ? { page: paginaFicha, pageSize: TAMANO, totalCount: f.total, onPageChange: setPaginaFicha, pageSizeOptions: [TAMANO] }
                      : undefined
                  }
                />
                <Link
                  href={bandeja({ placas: f.placa, activos: "todos" })}
                  className="inline-flex min-h-11 items-center self-start text-sm font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline"
                >
                  Abrir los {comparendos(f.total)} en la bandeja
                </Link>
              </div>
            )}
          </PanelInicio>
        </div>
      )}

      {/* Forma (Samuel): placas y conductores, cada uno a todo el ancho. */}
      <div className="flex flex-col gap-6">
        <PanelInicio
          titulo="Placas que más deben"
          subtitulo={v ? `Ordenadas por valor pendiente; ${n(v.total)} ${v.total === 1 ? "placa" : "placas"} con pendientes. «Ver ficha» con la placa.` : "Ordenadas por valor pendiente."}
          icono="carro"
          data-testid="placas-ranking"
        >
          <DataTable
            ariaLabel="Placas que más deben"
            tarjeta={false}
            rows={v?.placas ?? []}
            getRowKey={(p) => (p.empresaId ? `${p.empresaId}:${p.placa}` : p.placa)}
            columns={columnasPlacas}
            status={placas.estado}
            errorMessage={placas.error ?? undefined}
            onRetry={placas.recargar}
            emptyMessage="Ninguna placa con comparendos pendientes."
            minWidth={560}
            pagination={v && v.total > TAMANO ? { page: pagina, pageSize: TAMANO, totalCount: v.total, onPageChange: setPagina, pageSizeOptions: [TAMANO] } : undefined}
          />
        </PanelInicio>

        <PanelInicio
          titulo="Conductores reincidentes"
          subtitulo={
            sinEmpresa
              ? `${SIN_EMPRESA}.`
              : cd && cd.sinConductor > 0
                ? `Con dos o más comparendos en el periodo. ${comparendos(cd.sinConductor)} sin conductor identificado no entran.`
                : "Con dos o más comparendos en el periodo."
          }
          icono="usuarios"
          data-testid="conductores"
        >
          {!sinEmpresa && (
            <DataTable
              ariaLabel="Conductores reincidentes"
              tarjeta={false}
              rows={cd?.conductores ?? []}
              getRowKey={(c) => c.ref}
              columns={columnasConductores}
              status={conductores.estado}
              errorMessage={conductores.error ?? undefined}
              onRetry={conductores.recargar}
              emptyMessage="Ningún conductor con dos o más comparendos en el periodo."
              minWidth={560}
            />
          )}
        </PanelInicio>
      </div>

      <PanelInicio
        titulo="Lo que se pudo evitar"
        subtitulo="Comparendos pendientes por SOAT o técnico-mecánica vencidos: se evitan con la flota al día."
        icono="escudo"
        data-testid="vehiculos-evitables"
      >
        {gestion.estado === "error" && (
          <InlineAlert tone="error" compact>
            No se pudo cargar lo que se pudo evitar. {gestion.error}{" "}
            <button type="button" className="font-semibold underline" onClick={gestion.recargar}>
              Reintentar
            </button>
          </InlineAlert>
        )}
        {gestion.estado === "loading" && <div className="min-h-28" aria-hidden="true" />}
        {ev && (
          <div className={METRICAS_GRID_CLS}>
            {[
              { etiqueta: "SOAT vencido (D02)", codigo: "D02", c: ev.soat },
              { etiqueta: "Técnico-mecánica (C35)", codigo: "C35", c: ev.tecnicoMecanica },
            ].map((x) => (
              <TarjetaMetrica
                key={x.codigo}
                etiqueta={x.etiqueta}
                cifra={n(x.c.cantidad)}
                colorCifra={x.c.cantidad === 0 ? "var(--di-text-tertiary)" : "var(--badge-warning-fg)"}
                pie={x.c.valor === null ? "Pendientes" : `${pesosCorto(x.c.valor)} pendientes`}
                href={x.c.cantidad > 0 ? bandeja({ codigoInfraccion: x.codigo, pagado: "false", ...corteImposicion }) : undefined}
                enlace={Link}
                aria-label={x.c.cantidad > 0 ? `${x.etiqueta}: ${comparendos(x.c.cantidad)}. Ver en la bandeja` : undefined}
              />
            ))}
          </div>
        )}
      </PanelInicio>
    </section>
  );
}

