import type { CSSProperties } from "react";
import { Link, useLocation, useSearch } from "wouter";
import { oraciones } from "@shared/textos";
import { conPunto, descarga, formatDate, formatMoney, formatMoneyShort, formatNumber, formatPlainDay, trpc } from "../lib/trpc";

type Punto = { id: number; direccion: string; municipio: string; latitud: number | null; longitud: number | null; velocidad: string | null; tecnologia: string | null; estado: string; infracciones: string[]; seguros: number; estimado: number; autoridad?: string };
const plural = (n: number, uno: string, varios: string) => `${formatNumber(n)} ${n === 1 ? uno : varios}`;
const mapa = (p: Punto) => (p.latitud !== null && p.longitud !== null ? `https://www.google.com/maps/search/?api=1&query=${p.latitud},${p.longitud}` : null);
const velocidad = (value: string | null) => (value ? `${value}${/km/i.test(value) ? "" : " km/h"}` : null);
const FORMATO_MES = new Intl.DateTimeFormat("es-CO", { month: "short", timeZone: "UTC" });
/** Mes en tres letras, como en el resto de la plataforma (el navegador escribe «sept»). */
const MES = { format: (fecha: Date) => FORMATO_MES.format(fecha).replace(/\.$/, "").replace(/^sept$/, "sep") };
const con = (path: string, params: Record<string, string>) => { const base = descarga(path); return `${base}${base.includes("?") ? "&" : "?"}${new URLSearchParams(params)}`; };

function FilaPunto({ punto, onAutoridad }: { punto: Punto; onAutoridad?: (clave: string) => void }) {
  const enlace = mapa(punto);
  return (
    <li>
      <div className="approvals__main">
        <strong>{punto.direccion}</strong>
        <span>{[punto.municipio, velocidad(punto.velocidad) ? `Máxima ${velocidad(punto.velocidad)}` : "", punto.infracciones.length ? `Detecta ${punto.infracciones.slice(0, 5).join(", ")}` : ""].filter(Boolean).join(" · ")}</span>
        <small>{[punto.tecnologia ?? "", punto.estado].filter(Boolean).join(" · ")}</small>
      </div>
      <p className="approvals__figure"><strong>{formatNumber(punto.estimado)}</strong><span>{punto.seguros > 0 ? `${plural(punto.seguros, "atribuido", "atribuidos")} con certeza` : "comparendos estimados"}</span></p>
      <div className="approvals__actions">
        {onAutoridad && punto.autoridad && <button className="button button--ghost button--small" type="button" onClick={() => onAutoridad(punto.autoridad!)}>{punto.autoridad}</button>}
        {enlace && <a className="button button--ghost button--small" href={enlace} target="_blank" rel="noopener noreferrer">Ver en el mapa</a>}
      </div>
    </li>
  );
}

/** La primera oración de la descripción, completa y con mayúscula inicial: no se corta a media palabra. */
const primeraOracion = (texto: string) => oraciones(texto.split(/\.\s/)[0].trim().replace(/\.$/, ""))!;

/** Puntos de fotodetección: dónde se concentran los comparendos de cámara de la flota, para advertir a los conductores. */
export function Puntos() {
  const [, navigate] = useLocation();
  const search = new URLSearchParams(useSearch());
  const elegida = (search.get("autoridad") ?? "").slice(0, 80);
  const resumen = trpc.puntos.resumen.useQuery();
  const detalle = trpc.puntos.autoridad.useQuery({ clave: elegida }, { enabled: Boolean(elegida) });
  const elegir = (clave: string) => { navigate(clave ? `/puntos?${new URLSearchParams({ autoridad: clave })}` : "/puntos"); setTimeout(() => document.getElementById("autoridad")?.scrollIntoView({ behavior: "smooth", block: "start" }), 120); };

  if (resumen.isLoading) return <p className="panel" role="status">Cargando los puntos de fotodetección</p>;
  if (resumen.isError && !resumen.data) return <p className="panel" role="alert">No fue posible cargar los puntos. {resumen.error.message}</p>;
  const r = resumen.data!;
  const mayor = r.autoridades[0]?.total ?? 1;
  const d = detalle.data;
  const picoMes = d ? Math.max(1, ...d.meses.map(item => item.n)) : 1;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/puntos.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Prevención</p>
          <h1>Puntos de fotodetección</h1>
        </div>
        {r.total > 0 && (
          <div className="admin__actions">
            <a className="button button--ghost" href={descarga("/api/exportar/puntos.xlsx")}>Puntos en Excel</a>
            <a className="button button--primary" href={descarga("/api/puntos/aviso.pdf")} target="_blank" rel="noopener">Aviso para conductores</a>
          </div>
        )}
        <p className="admin__count">Dónde las cámaras sancionan más a la flota, para advertir a los conductores y reducir los comparendos.{r.corte ? ` Puntos autorizados al ${conPunto(formatDate(r.corte) ?? "")}` : ""}</p>
      </div>

      {r.total === 0 ? (
        <section className="panel"><h2>Aún no hay comparendos de cámara</h2><p className="panel__lead">Cuando la flota tenga comparendos detectados por cámara, aquí aparecen las autoridades y los puntos donde se concentran.</p></section>
      ) : (
        <>
          <div className="kpis">
            <div className="kpi kpi--run"><span className="kpi__label">Comparendos de cámara, pendientes y resueltos</span><strong className="kpi__value">{formatNumber(r.total)}</strong><span className="kpi__note">{formatMoneyShort(r.valor)} en sanciones. Incluye los que ya dejaron de estar pendientes</span></div>
            <div className="kpi"><span className="kpi__label">Vehículos sancionados</span><strong className="kpi__value">{formatNumber(r.placas)}</strong><span className="kpi__note">Con al menos un comparendo de cámara</span></div>
            <div className="kpi"><span className="kpi__label">Autoridades</span><strong className="kpi__value">{formatNumber(r.autoridades.length)}</strong><span className="kpi__note">Que han sancionado a la flota con cámara</span></div>
            <div className="kpi"><span className="kpi__label">Puntos autorizados</span><strong className="kpi__value">{formatNumber(r.puntos)}</strong><span className="kpi__note">{r.conLugar > 0 ? `${formatNumber(r.conLugar)} comparendos ya ubicados en su punto exacto` : "Que podían operar en las fechas de esos comparendos"}</span></div>
          </div>

          <section className="panel">
            <p className="eyebrow">Dónde</p>
            <h2>Autoridades que más sancionan con cámara</h2>
            <p className="panel__lead">Toca una autoridad para ver sus puntos, lo que más sanciona y los vehículos más afectados.</p>
            <ul className="bars">
              {r.autoridades.slice(0, 15).map(item => (
                <li key={item.clave}>
                  <button type="button" className={`bars__row bars__row--link bars__row--button${elegida === item.clave ? " is-on" : ""}`} onClick={() => elegir(elegida === item.clave ? "" : item.clave)} title="Ver los puntos de esta autoridad">
                    <span className="bars__label">{item.clave}</span>
                    <span className="bars__track" aria-hidden="true"><span className="bars__fill" style={{ width: `${Math.max(0.8, (item.total / mayor) * 100)}%` }} /></span>
                    <span className="bars__value">{formatNumber(item.total)}<small>{item.puntos === 0 ? "sin puntos autorizados conocidos" : plural(item.puntos, "punto", "puntos")}</small></span>
                  </button>
                </li>
              ))}
            </ul>
            {r.autoridades.length > 15 && (
              <label className="field field--inline">
                <span>Otra autoridad</span>
                <select value={r.autoridades.slice(15).some(item => item.clave === elegida) ? elegida : ""} onChange={event => elegir(event.target.value)}>
                  <option value="">Elegir entre las {formatNumber(r.autoridades.length - 15)} restantes</option>
                  {r.autoridades.slice(15).map(item => <option key={item.clave} value={item.clave}>{item.clave} ({formatNumber(item.total)})</option>)}
                </select>
              </label>
            )}
          </section>

          {elegida && (
            <section className="panel" id="autoridad">
              {!d ? <p role="status">{detalle.isLoading ? "Cargando la autoridad" : "Esta autoridad no tiene comparendos de cámara de la flota."}</p> : (
                <>
                  <div className="panel__head">
                    <div>
                      <p className="eyebrow">{d.clave}</p>
                      <h2>{plural(d.total, "comparendo", "comparendos")} de cámara por {formatMoney(d.valor)}</h2>
                    </div>
                    <div className="admin__actions">
                      <Link className="button button--ghost button--small" href={`/flota?${new URLSearchParams({ secretaria: d.clave, camara: "1" })}`}>Ver los {formatNumber(d.pendientes)} pendientes</Link>
                      <a className="button button--primary button--small" href={con("/api/puntos/aviso.pdf", { autoridad: d.clave })} target="_blank" rel="noopener">Aviso de esta autoridad</a>
                    </div>
                  </div>
                  <p className="panel__lead">{plural(d.pendientes, "sigue pendiente", "siguen pendientes")}. Último comparendo: {formatPlainDay(d.ultimo)}.{d.sinPunto > 0 ? ` ${plural(d.sinPunto, "comparendo es", "comparendos son")} de fechas o infracciones sin punto autorizado: tienen argumento para el derecho de petición.` : ""}</p>

                  <div className="trio">
                    <div>
                      <h3>Lo que más sanciona</h3>
                      <ul className="plain">
                        {d.infracciones.map(item => <li key={item.codigo}><Link className="text-link" href={`/flota?${new URLSearchParams({ secretaria: d.clave, codigo: item.codigo, camara: "1" })}`} title={`Ver los pendientes. ${item.descripcion}`}>{item.codigo}</Link><span>{item.descripcion ? primeraOracion(item.descripcion) : "Sin descripción"}</span><b>{formatNumber(item.n)}</b></li>)}
                      </ul>
                    </div>
                    <div>
                      <h3>Vehículos más sancionados</h3>
                      <ul className="plain">
                        {d.vehiculos.map(item => <li key={item.placa}><Link className="text-link mono" href={`/estadisticas?${new URLSearchParams({ placa: item.placa })}`}>{item.placa}</Link><span /><b>{formatNumber(item.n)}</b></li>)}
                      </ul>
                    </div>
                    <div>
                      <h3>Últimos doce meses</h3>
                      <ol className="mes12" aria-label="Comparendos de cámara por mes">
                        {d.meses.map(item => <li key={item.mes} title={`${item.mes}: ${item.n}`}><span style={{ height: `${Math.max(3, (item.n / picoMes) * 100)}%` }} /><small>{MES.format(new Date(`${item.mes}-01T00:00:00Z`)).replace(".", "")}</small><b>{item.n || ""}</b></li>)}
                      </ol>
                    </div>
                  </div>

                  <h3 className="panel__sub">{d.puntosTotal === 0 ? "Sin puntos autorizados conocidos" : `${plural(d.puntosTotal, "punto autorizado", "puntos autorizados")}${d.puntosTotal > d.puntos.length ? `, se muestran ${d.puntos.length}` : ""}`}</h3>
                  {d.puntos.length > 0 && <ul className="approvals approvals--wide">{d.puntos.map(item => <FilaPunto key={item.id} punto={item} />)}</ul>}
                </>
              )}
            </section>
          )}

          {!elegida && r.destacados.length > 0 && (
            <section className="panel">
              <p className="eyebrow">Para advertir primero</p>
              <h2>Los puntos con más comparendos</h2>
              <p className="panel__lead">Cuando se conoce el lugar de la infracción, el comparendo va a su punto exacto. Si no, y la autoridad solo tenía un punto autorizado para esa infracción ese día, se le atribuye con certeza; si tenía varios, se reparte entre ellos como estimación.</p>
              <ul className="approvals approvals--wide">{r.destacados.map(item => <FilaPunto key={item.id} punto={item} onAutoridad={elegir} />)}</ul>
            </section>
          )}
        </>
      )}
    </section>
  );
}
