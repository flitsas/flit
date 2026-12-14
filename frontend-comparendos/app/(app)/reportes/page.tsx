"use client";

import { Suspense, useState } from "react";
import dynamic from "next/dynamic";
import { useRouter } from "next/navigation";
import { DataTable, InlineAlert, usePaginacion } from "@flit/ui";
import { ChipFiltro, CHIPS_FILTRO_FILA_CLS } from "@flit/ui/ChipsFiltro";
import { Cargador } from "@flit/ui/Loader";
import { useSesion } from "@/components/ComparendosShell";
import { Encabezado } from "@/components/Pantalla";
import { FiltrosPeriodo, type Periodo } from "@/components/reportes/FiltrosPeriodo";
import { BotonExcel } from "@/components/reportes/gestion/excel";
import { hojasResumen } from "@/components/reportes/gestion/excelResumen";
import { periodoEfectivo, useFiltrosUrl } from "@/components/reportes/gestion/filtrosUrl";
import { BarrasApiladas } from "@/components/inicio/BarrasApiladas";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { RequiereReportes } from "@/components/reportes/RequiereReportes";
import { FranjaActualizacion } from "@/components/reportes/FranjaActualizacion";
import { BotonInformePdf } from "@/components/reportes/resumen/BotonInformePdf";
import { CarteraGerente } from "@/components/reportes/resumen/CarteraGerente";
import { LoQueHayQueSaber } from "@/components/reportes/resumen/LoQueHayQueSaber";
import { hojasResumenGerente, parte } from "@/components/reportes/gerente/excelGerente";
import { VerComoTabla } from "@/components/reportes/gerente/VerComoTabla";
import { cifraHallazgo, esMesEnCurso, hrefMesInfraccion, lecturaTendencia, type CarteraGerente as Cartera, type Hallazgo, type MesInfraccion } from "@/lib/gerente";
import { ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { apiFetch } from "@/lib/api";
import { formatoFecha, formatoPesos } from "@/lib/format/date";
import { P } from "@/lib/nav";
import {
  ahorroPorConfirmarCorto,
  etiquetaMes,
  formatoTasa,
  nombreMes,
  numeroCorto,
  pesosCorto,
  SERIES,
  textoPorConfirmar,
  valorSerie,
  type Dashboard as DatosDashboard,
  type RespuestaDinero,
  type Serie,
} from "@/lib/reportes";
import { tienePermiso } from "@/lib/sesion";
import type { Nit } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

/** Las gráficas de dinero (recharts) se cargan aparte: el resto de Reportes pinta sin esperarlas. */
const DineroGraficas = dynamic(() => import("@/components/reportes/DineroGraficas").then((m) => m.DineroGraficas), { loading: () => <Cargador /> });
import { METRICAS_GRID_CLS, TarjetaMetrica } from "@flit/ui/TarjetaMetrica";

const AZUL = "var(--kit-azul)";
const AZUL_CLARO = "color-mix(in srgb, var(--kit-azul) 35%, transparent)";
const PAGOS = [
  { etiqueta: "CC · cambio de contraventor", color: "var(--kit-azul)", clave: "pagosCc" },
  { etiqueta: "PC · pagó el contraventor", color: "var(--kit-verde)", clave: "pagosPc" },
  { etiqueta: "BC · banco / empresa", color: "var(--kit-naranja)", clave: "pagosBc" },
] as const;

/** Cifra del tablero con la tarjeta de la propuesta (HU #14486, `TarjetaMetrica` de @flit/ui). */
function Kpi({ titulo, valor, detalle, title, ariaLabel, onClick }: { titulo: string; valor: string; detalle?: string; title?: string; ariaLabel?: string; onClick?: () => void }) {
  return <TarjetaMetrica etiqueta={titulo} cifra={valor} pie={detalle} title={title} aria-label={ariaLabel} onClick={onClick} />;
}

function SelectorNit({ empresa, valor, onCambio }: { empresa: string | null; valor: string | null; onCambio: (id: string | null) => void }) {
  const nits = useCarga(`nits-reporte:${empresa}`, (signal) => apiFetch<Nit[]>("/monitoreo/nits", { signal, query: { empresa } }));
  return (
    <label className={ETIQUETA_CLS}>
      NIT
      <select className={`${INPUT_CLS} w-full sm:w-60`} value={valor ?? ""} onChange={(e) => onCambio(e.target.value || null)} disabled={nits.estado !== "ready"}>
        <option value="">Todos los NIT</option>
        {(nits.datos ?? []).map((n) => (
          <option key={n.id} value={n.id}>
            {n.numero} {n.nombreTitular ? `· ${n.nombreTitular}` : ""}
          </option>
        ))}
      </select>
    </label>
  );
}

function Contenido() {
  const { sesion } = useSesion();
  // Reportes 2.0 (S3, autorizado por S0): el periodo, el NIT y la empresa viven en la URL (desde, hasta, nit, empresa) y
  // viajan entre pestañas; sin ellos, el mes en curso como antes.
  const { filtros, escribir, errorUrl } = useFiltrosUrl();
  const periodo: Periodo = { ...periodoEfectivo(filtros), empresa: filtros.empresa };
  const nit = filtros.nit;
  const setNit = (id: string | null) => escribir({ nit: id });
  // Epic #14971: «Por fecha de infracción» cambia la base del eje (cuándo ocurrió, no cuándo entró a FLIT); no quita series.
  const [serie, setSerie] = useState<Serie | "infraccion">("ingresados");
  const porInfraccion = serie === "infraccion";
  const router = useRouter();
  const pg = usePaginacion(10);

  // R8: un rango inválido escrito a mano en la URL no se consulta (los filtros ya muestran el aviso).
  const datos = useCarga(errorUrl ? null : JSON.stringify({ ...periodo, nit }), (signal) =>
    apiFetch<DatosDashboard>("/reportes/dashboard", { signal, query: { empresa: periodo.empresa, nit, desde: periodo.desde, hasta: periodo.hasta } }),
  );
  // R2: la lente de dinero completa vive aquí (tendencia, dona, organismos y cobro coactivo salieron del Inicio). Su
  // reparto por estado también rotula el indicador de deuda: una sola llamada para las dos cosas.
  const dinero = useCarga(errorUrl ? null : `dinero:${JSON.stringify({ ...periodo, nit })}`, (signal) =>
    apiFetch<RespuestaDinero>("/reportes/dinero", { signal, query: { empresa: periodo.empresa, nit, desde: periodo.desde, hasta: periodo.hasta } }),
  );
  const reparto = dinero.datos?.dinero;
  // Epic #14971: hallazgos y cartera del gerente, con el mismo alcance. Cada uno falla por su lado sin tumbar el Resumen.
  const alcanceQuery = { empresa: periodo.empresa, nit, desde: periodo.desde, hasta: periodo.hasta };
  const claveAlcance = errorUrl ? null : JSON.stringify(alcanceQuery);
  const hallazgos = useCarga(claveAlcance && `hallazgos:${claveAlcance}`, (signal) =>
    apiFetch<{ hallazgos: Hallazgo[] }>("/reportes/gerente/hallazgos", { signal, query: alcanceQuery }),
  );
  const cartera = useCarga(claveAlcance && `cartera:${claveAlcance}`, (signal) => apiFetch<Cartera>("/reportes/gerente/cartera", { signal, query: alcanceQuery }));
  // La serie por fecha de infracción solo se pide al elegir el chip (HANNAH).
  const serieInfraccion = useCarga(claveAlcance && porInfraccion ? `serie-infraccion:${claveAlcance}` : null, (signal) =>
    apiFetch<{ meses: MesInfraccion[] }>("/reportes/gerente/serie-infraccion", { signal, query: alcanceQuery }),
  );
  const esSuperAdmin = !!sesion?.usuario.esSuperAdmin;
  // HU #14990: las hojas nuevas salen de lo ya cargado (la serie, solo si se abrió); lo que no cargó, «Notas» lo dice.
  const excelGerente = hojasResumenGerente({
    hallazgos: parte({ estado: hallazgos.estado, datos: hallazgos.datos?.hallazgos ?? null }),
    cartera: parte(cartera),
    serie: parte({ estado: serieInfraccion.estado, datos: serieInfraccion.datos?.meses ?? null }, porInfraccion),
  });
  const alcanceEnlace = { empresa: esSuperAdmin ? periodo.empresa : null, nit };
  const d = datos.datos;
  const empresaNits = sesion?.usuario.esSuperAdmin ? periodo.empresa : (sesion?.empresa?.id ?? null);
  const puedeVerNits = !!empresaNits && tienePermiso(sesion, P.monitoreoVer);
  const def = porInfraccion
    ? { clave: "infraccion", titulo: "Infracciones por fecha en que ocurrieron", pesos: false }
    : (SERIES.find((s) => s.clave === serie) ?? SERIES[0]);
  const meses = serieInfraccion.estado === "ready" ? (serieInfraccion.datos?.meses ?? []) : [];
  // Si la API mandó el hallazgo de tendencia, la pantalla dice su misma frase; si no, la lectura del último mes cerrado.
  const hallazgoTendencia = hallazgos.estado === "ready" ? hallazgos.datos?.hallazgos.find((h) => h.tipo === "tendencia") : undefined;
  const lectura = hallazgoTendencia
    ? `${cifraHallazgo(hallazgoTendencia)} ${hallazgoTendencia.titulo}. ${hallazgoTendencia.detalle}`
    : lecturaTendencia(meses, (p) => etiquetaMes(p), undefined, periodo.hasta);
  // El mes en curso se sigue viendo, pero rotulado: todavía no cierra.
  const rotuloMes = (p: string) => (esMesEnCurso(p) ? `${etiquetaMes(p)} (en curso)` : etiquetaMes(p));
  // El eje lleva el rótulo corto (el largo escondía el mes anterior); el tooltip y la tabla dicen «(en curso)».
  const rotuloEje = (etiqueta: string) => {
    const m = meses.find((x) => etiquetaMes(x.periodo) === etiqueta);
    return m ? rotuloMes(m.periodo) : etiqueta;
  };
  // Cada mes abre la bandeja con lo que ocurrió en él, pagado o no (activos=todos): la serie cuenta también lo resuelto.
  const hrefMes = (m: MesInfraccion) => hrefMesInfraccion(m.periodo, alcanceEnlace);
  const formato = (n: number) => (def.pesos ? formatoPesos(n) : n.toLocaleString("es-CO"));
  const formatoEje = (n: number) => (def.pesos ? (n === 0 ? "0" : `$${numeroCorto(n)}`) : numeroCorto(n));
  const anioActual = Number(periodo.hasta.slice(0, 4));

  const aplicar = (p: Periodo) => escribir({ desde: p.desde, hasta: p.hasta, empresa: p.empresa, ...(p.empresa !== periodo.empresa ? { nit: null } : {}) });

  return (
    <section className="flex flex-col gap-6">
      <Encabezado
        titulo="Resumen"
        descripcion="Deuda, resultados de los derechos de petición, ahorro y lo que está por vencer. La deuda y el radar son a hoy; las tasas y el ahorro, del periodo. La deuda sin pagar incluye lo caducado y lo prescrito."
      />
      <FiltrosPeriodo
        // La URL manda: si cambia por «atrás» o por otra pestaña, el borrador vuelve a leerla.
        key={`${periodo.desde}|${periodo.hasta}|${periodo.empresa ?? ""}`}
        valor={periodo}
        onAplicar={aplicar}
        accion={
          <span className="flex flex-wrap items-center gap-2">
          <BotonExcel
            corte={{
              pestana: "resumen",
              titulo: "Reportes › Resumen",
              empresa: periodo.empresa,
              nit,
              desde: periodo.desde,
              hasta: periodo.hasta,
              corte: `Del ${formatoFecha(periodo.desde)} al ${formatoFecha(periodo.hasta)}`,
              aclaraciones: [
                "La deuda y el radar son a hoy; las tasas y el ahorro, del periodo.",
                "La deuda sin pagar incluye lo caducado y lo prescrito.",
                // REX: si las gráficas de dinero no cargaron, el archivo lo dice en vez de omitirlas en silencio.
                ...(dinero.estado === "error" ? ["No se incluyeron las hojas de dinero (deuda por estado, ingresado y pagado, deuda por organismo): no cargaron en la pantalla."] : []),
                ...excelGerente.notas,
              ],
            }}
            hojas={d && datos.estado === "ready" ? () => [...hojasResumen(d, dinero.estado === "ready" ? (reparto ?? null) : null), ...excelGerente.hojas] : null}
            // Espera también las gráficas de dinero y lo nuevo del gerente: sin ellas el archivo no sería el de la pantalla.
            deshabilitado={
              datos.estado !== "ready" ||
              dinero.estado === "loading" ||
              hallazgos.estado === "loading" ||
              cartera.estado === "loading" ||
              (porInfraccion && serieInfraccion.estado === "loading") ||
              !!errorUrl
            }
          />
          <BotonInformePdf
            empresa={periodo.empresa}
            nit={nit}
            desde={periodo.desde}
            hasta={periodo.hasta}
            sinEmpresa={esSuperAdmin && !periodo.empresa}
            deshabilitado={!!errorUrl}
          />
          </span>
        }
        extra={puedeVerNits ? <SelectorNit key={empresaNits} empresa={empresaNits} valor={nit} onCambio={setNit} /> : undefined}
      />

      {cartera.estado === "ready" && <FranjaActualizacion datosAl={cartera.datos?.datosAl} />}
      {datos.estado === "loading" && <Cargador />}
      {datos.estado === "error" && (
        <InlineAlert tone="error" title="No se pudo cargar el dashboard">
          {datos.error}{" "}
          <button type="button" className="font-semibold underline" onClick={datos.recargar}>
            Reintentar
          </button>
        </InlineAlert>
      )}

      {d && datos.estado === "ready" && (
        <>
          <div className={METRICAS_GRID_CLS}>
            <Kpi
              titulo="Deuda sin pagar"
              valor={pesosCorto(d.kpis.deudaActivaTotal)}
              title={formatoPesos(d.kpis.deudaActivaTotal)}
              detalle={
                reparto
                  ? `${pesosCorto(reparto.exigible.valor)} se puede cobrar · ${pesosCorto(reparto.noExigible.valor)} ya caducó o prescribió`
                  : `${d.kpis.comparendosConDeuda.toLocaleString("es-CO")} comparendos activos sin pagar, incluidos los caducados y prescritos`
              }
            />
            <Kpi
              titulo="Tasa de éxito de DP"
              valor={formatoTasa(d.kpis.tasaExitoDp)}
              detalle={[`${d.kpis.dpFavorables} favorables · ${d.kpis.dpDesfavorables} desfavorables · ${d.kpis.dpSinRespuesta} esperando respuesta`, textoPorConfirmar(d.kpis.dpPorConfirmar)].filter(Boolean).join(" · ")}
            />
            <Kpi
              titulo="Ahorro confirmado"
              valor={pesosCorto(d.kpis.ahorroAcumulado)}
              title={[formatoPesos(d.kpis.ahorroAcumulado), d.kpis.ahorroPorConfirmar ? `${formatoPesos(d.kpis.ahorroPorConfirmar)} por confirmar` : ""].filter(Boolean).join(" · ")}
              detalle={[ahorroPorConfirmarCorto(d.kpis.ahorroPorConfirmar), "Valor al radicar de los DP favorables confirmados del periodo (incluye intereses)"].filter(Boolean).join(" · ")}
            />
            <Kpi
              titulo="Radar de vencimientos"
              valor={d.kpis.radarCantidad.toLocaleString("es-CO")}
              detalle={`${pesosCorto(d.kpis.radarValor)} · vencen antes del ${formatoFecha(d.kpis.radarHasta)}`}
              title={formatoPesos(d.kpis.radarValor)}
              ariaLabel={`Radar de vencimientos: ${d.kpis.radarCantidad.toLocaleString("es-CO")} comparendos · ${formatoPesos(d.kpis.radarValor)}. Ver en la bandeja`}
              onClick={() => {
                // Clic en el radar → la bandeja filtrada con el mismo criterio (§7.8).
                const q = new URLSearchParams({ rapido: "Radar" });
                if (nit) q.set("nit", nit);
                if (sesion?.usuario.esSuperAdmin && periodo.empresa) q.set("empresa", periodo.empresa);
                q.set("origen", "reportes");
                router.push(`/bandeja?${q.toString()}`);
              }}
            />
          </div>

          <LoQueHayQueSaber
            estado={hallazgos.estado}
            hallazgos={hallazgos.datos?.hallazgos ?? null}
            error={hallazgos.error}
            onReintentar={hallazgos.recargar}
            alcance={alcanceEnlace}
          />
          <CarteraGerente carga={cartera} alcance={alcanceEnlace} />

          {reparto && <DineroGraficas d={reparto} empresa={sesion?.usuario.esSuperAdmin ? periodo.empresa : null} />}

          <div className={CHIPS_FILTRO_FILA_CLS} role="group" aria-label="Indicador de las gráficas">
            {SERIES.map((s) => (
              <ChipFiltro key={s.clave} etiqueta={s.titulo} activo={serie === s.clave} onClick={() => setSerie(s.clave)} />
            ))}
            <ChipFiltro etiqueta="Por fecha de infracción" activo={porInfraccion} onClick={() => setSerie("infraccion")} />
          </div>
          {porInfraccion ? (
            <div className="grid grid-cols-1 gap-6 xl:grid-cols-2" data-testid="serie-infraccion">
              <PanelInicio titulo="Infracciones por mes en que ocurrieron · últimos 12 meses" subtitulo="Cuenta también lo ya pagado o resuelto." icono="reportes">
                {serieInfraccion.estado === "loading" && (
                  <div className="flex min-h-64 items-center justify-center" role="status" aria-label="Cargando la serie">
                    <Cargador />
                  </div>
                )}
                {serieInfraccion.estado === "error" && (
                  <InlineAlert tone="error" compact>
                    No se pudo cargar la serie por fecha de infracción. {serieInfraccion.error}{" "}
                    <button type="button" className="font-semibold underline" onClick={serieInfraccion.recargar}>
                      Reintentar
                    </button>
                  </InlineAlert>
                )}
                {serieInfraccion.estado === "ready" && (
                  <>
                    <BarrasApiladas
                      orientacion="vertical"
                      filas={meses.map((m) => ({ etiqueta: etiquetaMes(m.periodo), valor: m.cantidad }))}
                      rotuloTooltip={rotuloEje}
                      series={[{ clave: "valor", etiqueta: "Infracciones", color: AZUL }]}
                      formatoEje={numeroCorto}
                      formato={(v) => v.toLocaleString("es-CO")}
                      onClickBarra={(i) => meses[i] && router.push(hrefMes(meses[i]))}
                    />
                    {lectura && (
                      <p className="mt-2 text-[0.8125rem] text-[color:var(--di-text-secondary)]" data-testid="lectura-tendencia">
                        {lectura}
                      </p>
                    )}
                    <VerComoTabla
                      titulo="Infracciones por mes en que ocurrieron"
                      columnas={[{ titulo: "Mes" }, { titulo: "Infracciones", numero: true }, { titulo: "Valor", numero: true }]}
                      filas={meses.map((m) => ({
                        clave: m.periodo,
                        celdas: [rotuloMes(m.periodo), m.cantidad.toLocaleString("es-CO"), formatoPesos(m.valor)],
                        href: m.cantidad > 0 ? hrefMes(m) : undefined,
                        // 4. Plural correcto: «1 infracción».
                        ariaLabel: `${rotuloMes(m.periodo)}: ${m.cantidad.toLocaleString("es-CO")} ${m.cantidad === 1 ? "infracción" : "infracciones"}. Ver en la bandeja`,
                      }))}
                    />
                  </>
                )}
              </PanelInicio>
              <PanelInicio titulo="Valor de esas infracciones · últimos 12 meses" icono="calendario">
                {serieInfraccion.estado === "ready" ? (
                  <BarrasApiladas
                    orientacion="vertical"
                    filas={meses.map((m) => ({ etiqueta: etiquetaMes(m.periodo), valor: m.valor }))}
                    rotuloTooltip={rotuloEje}
                    series={[{ clave: "valor", etiqueta: "Valor", color: AZUL }]}
                    formatoEje={(v) => (v === 0 ? "0" : `$${numeroCorto(v)}`)}
                    formato={formatoPesos}
                    onClickBarra={(i) => meses[i] && router.push(hrefMes(meses[i]))}
                  />
                ) : (
                  <div className="min-h-64" aria-hidden="true" />
                )}
              </PanelInicio>
            </div>
          ) : (
          <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
            <PanelInicio titulo={`${def.titulo} · últimos 12 meses`} icono="reportes">
              <BarrasApiladas
                orientacion="vertical"
                filas={d.mensual.map((p) => ({ etiqueta: etiquetaMes(p.periodo), valor: valorSerie(p, serie), pagosCc: p.pagosCc, pagosPc: p.pagosPc, pagosBc: p.pagosBc }))}
                series={serie === "pagos" ? PAGOS : [{ clave: "valor", etiqueta: def.titulo, color: AZUL }]}
                formatoEje={formatoEje}
                formato={formato}
              />
            </PanelInicio>
            <PanelInicio titulo={`${def.titulo} · ${anioActual} contra ${anioActual - 1}`} icono="calendario">
              <BarrasApiladas
                orientacion="vertical"
                agrupadas
                filas={Array.from({ length: 12 }, (_, i) => ({
                  etiqueta: nombreMes(i),
                  anterior: valorSerie(d.anual.anterior[i], serie),
                  actual: valorSerie(d.anual.actual[i], serie),
                }))}
                series={[
                  { clave: "anterior", etiqueta: String(anioActual - 1), color: AZUL_CLARO },
                  { clave: "actual", etiqueta: String(anioActual), color: AZUL },
                ]}
                formatoEje={formatoEje}
                formato={formato}
              />
            </PanelInicio>
          </div>
          )}

          <div className="flex flex-col gap-2">
            <h2 className="text-sm font-semibold">Totales por NIT</h2>
            <DataTable
              ariaLabel="Totales por NIT"
              rows={pg.paginar(d.porNit)}
              getRowKey={(f) => f.nitId ?? "sin-nit"}
              emptyMessage="No hay comparendos para estos filtros."
              minWidth={820}
              columns={[
                { key: "nit", header: "NIT", render: (f) => (f.nit ? <span className="font-semibold">{f.nit}</span> : "—") },
                { key: "titular", header: "Titular", render: (f) => f.titular ?? "—" },
                { key: "total", header: "Comparendos", align: "right", render: (f) => f.total.toLocaleString("es-CO") },
                { key: "activos", header: "Activos", align: "right", render: (f) => f.activos.toLocaleString("es-CO") },
                { key: "deuda", header: "Deuda sin pagar", align: "right", render: (f) => formatoPesos(f.deudaActiva) },
                { key: "dp", header: "Con DP", align: "right", render: (f) => f.conDp.toLocaleString("es-CO") },
                { key: "pagados", header: "Pagados", align: "right", render: (f) => f.pagados.toLocaleString("es-CO") },
              ]}
              pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: d.porNit.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
            />
          </div>
        </>
      )}

    </section>
  );
}

/** Dashboard ejecutivo (HU #13500 sobre la API de la HU #13498; §6.16, §7.8). */
export default function Reportes() {
  return (
    <RequiereReportes permiso={P.reportesVer}>
      <Suspense fallback={<Cargador />}>
        <Contenido />
      </Suspense>
    </RequiereReportes>
  );
}
