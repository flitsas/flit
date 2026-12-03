import { useEffect, useRef, useState } from "react";
import { Link } from "wouter";
import { EXITOSO_LARGO, POR_CONFIRMAR_LABEL, estadoLabel } from "@shared/estados";
import { CAUSALES } from "@shared/fundamento";
import { Mapa } from "../components/Mapa";
import { Tareas } from "../components/Tareas";
import { cuenta, descarga, formatDate, formatDay, formatMoney, formatMoneyShort, formatNumber, trpc } from "../lib/trpc";

type Item = { clave: string; etiqueta: string; total: number; nota?: string; href?: string; parte?: number };

const MESES = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
const mesCorto = (clave: string) => `${MESES[Number(clave.slice(5, 7)) - 1]} ${clave.slice(2, 4)}`;
const mesLargo = (clave: string) => `${MESES[Number(clave.slice(5, 7)) - 1]} de ${clave.slice(0, 4)}`;
const percent = (part: number, whole: number) => (whole ? `${((part / whole) * 100).toLocaleString("es-CO", { maximumFractionDigits: 1 })} %` : "0 %");
const filterLink = (key: string, value: string) => `/comparendos?${new URLSearchParams({ [key]: value })}`;
const hourFormat = new Intl.DateTimeFormat("es-CO", { hour: "numeric", minute: "2-digit", timeZone: "America/Bogota" });
const timeFormat = new Intl.DateTimeFormat("es-CO", { hour: "numeric", minute: "2-digit", second: "2-digit", timeZone: "America/Bogota" });

/** La cifra sube hasta su valor cuando cambia; sin animación si la persona pidió menos movimiento. */
function useCount(target: number): number {
  const [value, setValue] = useState(target);
  const from = useRef(target);
  useEffect(() => {
    const start = from.current;
    if (start === target || window.matchMedia("(prefers-reduced-motion: reduce)").matches) { from.current = target; setValue(target); return; }
    const began = performance.now();
    let frame = 0;
    const step = (now: number) => {
      const t = Math.min(1, (now - began) / 700);
      const next = start + (target - start) * (1 - Math.pow(1 - t, 3));
      from.current = next;
      setValue(next);
      if (t < 1) frame = requestAnimationFrame(step);
    };
    frame = requestAnimationFrame(step);
    return () => cancelAnimationFrame(frame);
  }, [target]);
  return value;
}

function Kpi({ label, value, format = formatNumber, note, href, tone }: { label: string; value: number; format?: (value: number) => string; note?: string; href?: string; tone?: "ok" | "run" }) {
  const shown = useCount(value);
  const body = (
    <>
      <span className="kpi__label">{label}</span>
      <strong className="kpi__value">{format(Math.round(shown))}</strong>
      {note && <span className="kpi__note">{note}</span>}
    </>
  );
  const className = `kpi${tone ? ` kpi--${tone}` : ""}${href ? " kpi--link" : ""}`;
  return href ? <Link href={href} className={className}>{body}</Link> : <div className={className}>{body}</div>;
}

/** Anillo de efectividad: exitosos sobre los comparendos ya consultados. */
function Ring({ part, whole }: { part: number; whole: number }) {
  const ratio = whole ? part / whole : 0;
  const shown = useCount(Math.round(ratio * 1000) / 10);
  const length = 2 * Math.PI * 52;
  return (
    <Link href={filterLink("estado", "retirado")} className="ring" aria-label={`${percent(part, whole)} de efectividad: ${formatNumber(part)} exitosos de ${formatNumber(whole)} verificados. Ver los exitosos`}>
      <svg viewBox="0 0 120 120" aria-hidden="true">
        <circle cx="60" cy="60" r="52" className="ring__track" />
        <circle cx="60" cy="60" r="52" className="ring__value" strokeDasharray={`${length * ratio} ${length}`} transform="rotate(-90 60 60)" />
      </svg>
      <div className="ring__text">
        <strong>{shown.toLocaleString("es-CO", { maximumFractionDigits: 1 })} %</strong>
        <span>Efectividad</span>
      </div>
    </Link>
  );
}

/** Barras horizontales: la etiqueta y la cifra van en texto; la barra muestra la magnitud y, si la hay, la parte exitosa. */
function Bars({ items, total }: { items: Item[]; total: number }) {
  const max = Math.max(1, ...items.map(item => item.total));
  return (
    <ul className="bars">
      {items.map(item => {
        const row = (
          <>
            <span className="bars__label">{item.etiqueta}{item.nota && <small>{item.nota}</small>}</span>
            <span className="bars__track" aria-hidden="true">
              <span className="bars__fill" style={{ width: `${Math.max(0.8, (item.total / max) * 100)}%` }}>
                {item.parte ? <i style={{ width: `${(item.parte / item.total) * 100}%` }} /> : null}
              </span>
            </span>
            <span className="bars__value">{formatNumber(item.total)}<small>{item.parte ? `${formatNumber(item.parte)} ${item.parte === 1 ? "exitoso" : "exitosos"}` : percent(item.total, total)}</small></span>
          </>
        );
        const title = `${item.etiqueta}: ${formatNumber(item.total)} comparendos${item.parte ? `, ${formatNumber(item.parte)} exitosos` : ` (${percent(item.total, total)})`}`;
        return (
          <li key={item.clave}>
            {item.href ? <Link href={item.href} className="bars__row bars__row--link" title={`${title}. Ver el listado`}>{row}</Link> : <div className="bars__row" title={title}>{row}</div>}
          </li>
        );
      })}
    </ul>
  );
}

/** Columnas por mes del primer envío, con la parte que ya es exitosa resaltada. Eje único desde cero. */
function Months({ items }: { items: { clave: string; total: number; exitosos: number }[] }) {
  const [active, setActive] = useState<number | null>(null);
  const max = Math.max(1, ...items.map(item => item.total));
  const step = Math.pow(10, Math.floor(Math.log10(max)));
  const top = Math.ceil(max / step) * step;
  const peak = items.reduce((best, item, index) => (item.total > items[best].total ? index : best), 0);
  const shown = active ?? peak;
  return (
    <figure className="months">
      <p className="months__readout" aria-live="polite">
        <strong>{formatNumber(items[shown].total)}</strong> comparendos con primer envío en {mesLargo(items[shown].clave)}, <strong>{formatNumber(items[shown].exitosos)}</strong> exitosos
      </p>
      <p className="legend" aria-hidden="true"><span><i className="legend__all" />Con derecho de petición enviado</span><span><i className="legend__ok" />Exitosos</span></p>
      <div className="months__plot">
        <div className="months__axis" aria-hidden="true"><span>{formatNumber(top)}</span><span>{formatNumber(top / 2)}</span><span>0</span></div>
        <ol className="months__cols" onMouseLeave={() => setActive(null)}>
          {items.map((item, index) => (
            <li key={item.clave}>
              <Link
                href={filterLink("mes", item.clave)}
                className={`months__col${index === shown ? " is-active" : ""}`}
                aria-label={`${mesLargo(item.clave)}: ${formatNumber(item.total)} comparendos, ${formatNumber(item.exitosos)} exitosos. Ver el listado`}
                onMouseEnter={() => setActive(index)}
                onFocus={() => setActive(index)}
                onBlur={() => setActive(null)}
              >
                <span className="months__bar" style={{ height: `${Math.max(1, (item.total / top) * 100)}%` }}>
                  <i style={{ height: `${item.total ? (item.exitosos / item.total) * 100 : 0}%` }} />
                </span>
              </Link>
              <span className="months__label" aria-hidden="true">{mesCorto(item.clave)}</span>
            </li>
          ))}
        </ol>
      </div>
      <details className="months__table">
        <summary>Ver como tabla</summary>
        <table className="mini">
          <thead><tr><th>Mes del primer envío</th><th>Comparendos</th><th>Exitosos</th></tr></thead>
          <tbody>{items.map(item => <tr key={item.clave}><td>{mesLargo(item.clave)}</td><td>{formatNumber(item.total)}</td><td>{formatNumber(item.exitosos)}</td></tr>)}</tbody>
        </table>
      </details>
    </figure>
  );
}

const EDAD: Record<string, string> = { "0": "Menos de 1 año", "1": "1 año", "2": "2 años", "3": "3 años", "4": "4 años", "5": "5 años o más" };

export function Tablero() {
  const query = trpc.seguimiento.resumen.useQuery(undefined, {
    // En línea: mientras hay una consulta en curso se refresca cada pocos segundos.
    refetchInterval: current => (current.state.data?.corrida ? 8_000 : 60_000),
    refetchOnWindowFocus: true,
  });
  const [allCodes, setAllCodes] = useState(false);
  const flota = trpc.flota.resumen.useQuery(undefined, { refetchInterval: 60_000 });
  const total = flota.data && flota.data.pendientes > 0 ? flota.data : null;
  // Todo lo que la empresa tiene pendiente, tenga o no derecho de petición: el seguimiento es una parte de ese total.
  const cartera = total && (
    <section className="panel panel--total" aria-labelledby="total-empresa">
      <div className="panel__head">
        <div>
          <p className="eyebrow">Toda la empresa</p>
          <h2 id="total-empresa">{cuenta(total.pendientes, "comparendo pendiente", "comparendos pendientes")} por {formatMoney(total.valor)}</h2>
          <p className="panel__lead">Incluye los comparendos a nombre de la empresa y los de sus vehículos. El seguimiento con derecho de petición es una parte de este total.</p>
        </div>
        <Link href="/flota" className="button button--ghost button--small">Ver toda la flota</Link>
      </div>
      <div className="kpis">
        <Kpi label="Comparendos pendientes" value={total.pendientes} note={`${formatMoneyShort(total.valor)} por pagar`} href="/flota" />
        <Kpi label="Pendientes con derecho de petición" value={total.pendientes - total.sinDerecho} tone="ok" note={`${percent(total.pendientes - total.sinDerecho, total.pendientes)} de los pendientes ya tiene derecho de petición enviado`} href="/flota?ver=con_derecho" />
        <Kpi label="Pendientes sin derecho de petición" value={total.sinDerecho} tone="run" note="Genera o envía sus derechos de petición" href="/flota?ver=sin_derecho" />
        <Kpi label="Vehículos" value={total.vehiculos} note={`${formatNumber(total.conPendientes)} con comparendos pendientes`} href="/flota?ver=vehiculos" />
      </div>
    </section>
  );
  if (query.isLoading) return <p className="panel" role="status">Cargando el tablero</p>;
  if (query.isError && !query.data) return <p className="panel" role="alert">No fue posible cargar el tablero. {query.error.message}</p>;
  const data = query.data!;

  if (data.comparendos === 0) {
    return (
      <>
        <section className="panel">
          <p className="eyebrow">Tablero</p>
          <h1>Aún no hay derechos de petición cargados</h1>
          <p className="panel__lead">Cuando se cargue el archivo de envíos de derechos de petición, aquí aparecen las cifras y la línea de tiempo de cada comparendo.</p>
        </section>
        <Tareas />
        {cartera}
      </>
    );
  }

  const codes = data.porCodigo.map(item => ({ clave: item.clave, etiqueta: item.clave, nota: item.descripcion ?? undefined, total: item.total, parte: item.exitosos, href: filterLink("codigo", item.clave) }));
  const ages = data.porEdad.map(item => ({ clave: item.clave, etiqueta: EDAD[item.clave] ?? item.clave, total: item.total, href: filterLink("edad", item.clave) }));
  const sends = data.porEnvios.map(item => ({ clave: item.clave, etiqueta: item.clave === "1" ? "1 envío" : `${item.clave} envíos`, total: item.total, href: filterLink("envios", item.clave) }));
  const pending = data.comparendos - data.consultados;
  // La fuente de pagos se publica con corte propio: si es de hace más de una semana, el tablero lo dice en vez de «al día».
  const pagosViejos = data.cortePagos !== null && Date.now() - new Date(data.cortePagos).getTime() > 7 * 86_400_000;
  // Pendientes con derecho de petición en la flota que el seguimiento no tiene en proceso (ya no aparecen en la verificación por placa o aún no se verifican).
  const fueraDeProceso = total?.conDerechoFueraDeProceso ?? 0;
  const progress = data.corrida ? Math.min(100, (data.corrida.placas / Math.max(1, data.placas)) * 100) : null;

  return (
    <>
      <header className="hero hero--art">
        <img className="hero__art" src="/ilustraciones/tablero.webp" alt="" aria-hidden="true" width={132} height={132} />
        <div className="hero__text">
          <p className="hero__live">
            <span className={`live${data.corrida ? " live--on" : ""}`} aria-hidden="true" />
            {data.corrida ? "Actualizando la información" : "Verificación al día"}
            <small>Actualizado a las {timeFormat.format(new Date(query.dataUpdatedAt))}{pagosViejos ? ` · La información de pagos tiene corte al ${formatDay(data.cortePagos)}` : ""}</small>
          </p>
          <h1>Seguimiento de comparendos</h1>
          <p className="hero__lead">
            {total ? `La empresa tiene ${cuenta(total.pendientes, "comparendo pendiente", "comparendos pendientes")}. El seguimiento cubre ` : ""}{cuenta(data.comparendos, "comparendo", "comparendos")} con derecho de petición enviado ante {cuenta(data.secretarias, "secretaría", "secretarías")} de tránsito,
            entre el {formatDay(data.primerEnvio)} y el {formatDay(data.ultimoEnvio)}.
          </p>
          {progress !== null && (
            <div className="hero__progress" role="status">
              <span>Actualizando: {formatNumber(data.corrida!.placas)} de {formatNumber(data.placas)} vehículos</span>
              <div className="meter" aria-hidden="true"><i style={{ width: `${progress}%` }} /></div>
            </div>
          )}
          <div className="hero__actions">
            <Link href={filterLink("estado", "retirado")} className="button button--light">Ver los exitosos</Link>
            <Link href="/comparendos" className="button button--outline">Todos los comparendos</Link>
            <a href={descarga("/api/informes/general.pdf")} target="_blank" rel="noopener" className="button button--outline">Informe general en PDF</a>
          </div>
        </div>
        <Ring part={data.exitosos} whole={data.consultados} />
      </header>

      <Tareas />

      {cartera}

      <section className="kpis" aria-label="Cifras del seguimiento con derecho de petición">
        <Kpi label={EXITOSO_LARGO} value={data.exitosos} tone="ok" note={data.consultados ? `${percent(data.exitosos, data.consultados)} de los ${formatNumber(data.consultados)} verificados, con verificación de que no se pagaron${data.porConfirmar ? `. ${formatNumber(data.porConfirmar)} más por confirmar` : ""}` : "Verificación pendiente"} href={filterLink("estado", "retirado")} />
        <Kpi label="Ahorro logrado" value={data.ahorro} format={formatMoneyShort} tone="ok" note={data.exitosos ? `${formatMoney(data.ahorro)} en exitosos confirmados${data.ahorroPorConfirmar ? `; ${formatMoneyShort(data.ahorroPorConfirmar)} más por confirmar` : ""}` : "Se calcula con cada comparendo exitoso"} href={filterLink("estado", "retirado")} />
        <Kpi label="En proceso" value={data.enProceso} tone="run" note={`${formatMoneyShort(data.valorEnProceso)} por pagar${fueraDeProceso ? `. ${cuenta(fueraDeProceso, "pendiente con derecho de petición en la flota no está", "pendientes con derecho de petición en la flota no están")} aquí: ya no ${fueraDeProceso === 1 ? "aparece" : "aparecen"} en la verificación por placa o falta verificarlos` : ""}`} href={filterLink("estado", "en_proceso")} />
        <Kpi label="En seguimiento, en total" value={data.comparendos} note={[pending ? `${formatNumber(pending)} por verificar` : `Todos verificados el ${formatDate(data.ultimaConsulta)}`, "incluye los exitosos", data.porConfirmar ? `${formatNumber(data.porConfirmar)} por confirmar` : "", data.pagados ? `${formatNumber(data.pagados)} pagados` : ""].filter(Boolean).join("; ")} href="/comparendos" />
      </section>

      <section className="panel">
        <div className="panel__head">
          <div>
            <p className="eyebrow">Mapa interactivo</p>
            <h2>Resultados por secretaría de tránsito</h2>
          </div>
          {data.diasPromedio !== null && data.exitosos > 0 && (
            <p className="panel__stat"><strong>{formatNumber(data.diasPromedio)} días</strong> en promedio entre el primer envío y la constatación del resultado</p>
          )}
        </div>
        <Mapa sedes={data.mapa} />
      </section>

      <section className="panel legal-card">
        <div>
          <p className="eyebrow">Fundamento legal</p>
          <h2>Por qué el derecho de petición retira un comparendo</h2>
          <p className="panel__lead">
            La petición obliga a la secretaría a revisar el expediente y decidir de fondo en quince días (Ley 1755 de 2015, artículo 14).
            Si la sanción prescribió, caducó, no se notificó en debida forma o recae sobre un propietario que no conducía, la autoridad debe retirarla.
          </p>
        </div>
        <ul className="legal-card__chips">
          {CAUSALES.map(item => (
            <li key={item.id}><Link href={`/fundamento#${item.id}`}>{item.corto}<small>{item.norma.split(";")[0]}</small></Link></li>
          ))}
        </ul>
        <Link href="/fundamento" className="button button--ghost button--small">Leer el fundamento completo</Link>
      </section>

      <div className="board-grid board-grid--wide">
        <section className="panel">
          <p className="eyebrow">Línea de tiempo</p>
          <h2>Derechos de petición por mes y su resultado</h2>
          <Months items={data.porMes} />
        </section>
        <section className="panel">
          <p className="eyebrow">Actividad</p>
          <h2>Últimas verificaciones</h2>
          {data.ultimaConsulta && <p className="panel__lead">Verificación del {formatDay(data.ultimaConsulta)}</p>}
          {data.ultimas.length === 0 ? (
            <p className="panel__lead">Todavía no hay verificaciones registradas.</p>
          ) : (
            <ol className="feed">
              {data.ultimas.slice(0, 7).map(item => (
                <li key={item.id}>
                  <Link href={`/comparendos/${item.id}`} className="feed__row">
                    {item.estado === "retirado" && !item.confirmado
                      ? <span className="chip">{POR_CONFIRMAR_LABEL}</span>
                      : <span className={`chip chip--estado-${item.estado}`}>{estadoLabel(item.estado)}</span>}
                    <span className="feed__main"><strong>{item.placa}</strong> {item.secretaria}<small className="table__note" title={`Comparendo ${item.numero}`}> · comparendo terminado en {item.numero.slice(-6)}</small></span>
                    <time dateTime={item.fecha}>{hourFormat.format(new Date(item.fecha))}</time>
                  </Link>
                </li>
              ))}
            </ol>
          )}
        </section>
      </div>

      <div className="board-grid board-grid--three">
        <section className="panel">
          <p className="eyebrow">Por qué</p>
          <h2>Por infracción</h2>
          <Bars items={allCodes ? codes : codes.slice(0, 5)} total={data.comparendos} />
          {codes.length > 5 && (
            <button className="link" type="button" onClick={() => setAllCodes(current => !current)} aria-expanded={allCodes}>
              {allCodes ? "Ver solo las 5 primeras" : `Ver las ${codes.length} infracciones`}
            </button>
          )}
        </section>
        <section className="panel">
          <p className="eyebrow">Antigüedad</p>
          <h2>De la infracción al primer envío</h2>
          <Bars items={ages} total={data.comparendos} />
        </section>
        <section className="panel">
          <p className="eyebrow">Insistencia</p>
          <h2>Envíos por comparendo</h2>
          <Bars items={sends} total={data.comparendos} />
          <p className="panel__foot">{formatNumber(data.sinNotificacion)} comparendos ({percent(data.sinNotificacion, data.comparendos)}) no tienen fecha de notificación registrada.</p>
        </section>
      </div>

    </>
  );
}
