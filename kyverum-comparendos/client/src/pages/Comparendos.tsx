import type { CSSProperties } from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { ESTADOS, ESTADO_LABEL, POR_CONFIRMAR_LABEL, estadoLabel, type Estado } from "@shared/estados";
import { descarga, formatDay, formatMoney, formatNumber, trpc } from "../lib/trpc";

const KEYS = ["q", "secretaria", "codigo", "estado", "mes", "edad", "envios"] as const;
const EDAD: Record<string, string> = { "0": "menos de 1 año", "1": "1 año", "2": "2 años", "3": "3 años", "4": "4 años", "5": "5 años o más" };
type Filtro = Estado | "en_proceso" | "por_confirmar" | "";
const QUICK: [Filtro, string][] = [["", "Todos"], ["retirado", "Exitosos"], ["por_confirmar", "Por confirmar"], ["en_proceso", "En proceso"], ["pagado", "Pagados"]];
/** El selector de estado ofrece también los grupos de los botones rápidos, para que muestre el filtro activo. */
const OPCIONES: [Filtro, string][] = [["en_proceso", "En proceso (vigente, acuerdo o cobro)"], ...ESTADOS.map((item): [Filtro, string] => [item, item === "retirado" ? "Exitoso confirmado" : ESTADO_LABEL[item]]), ["por_confirmar", POR_CONFIRMAR_LABEL]];

export function Comparendos() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const value = (key: string) => search.get(key) ?? "";
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const estado: Filtro = OPCIONES.find(([key]) => key === value("estado"))?.[0] ?? "";
  const mes = /^\d{4}-(0[1-9]|1[0-2])$/.test(value("mes")) ? value("mes") : "";
  const edad = /^[0-5]$/.test(value("edad")) ? value("edad") : "";
  const envios = /^[1-9]$/.test(value("envios")) ? value("envios") : "";
  const extra = [mes && `primer envío en ${new Intl.DateTimeFormat("es-CO", { month: "long", year: "numeric", timeZone: "UTC" }).format(new Date(`${mes}-15T12:00:00Z`))}`, edad && `${EDAD[edad]} entre la infracción y el envío`, envios && `${envios} ${envios === "1" ? "envío" : "envíos"}`].filter(Boolean).join(", ");
  const filtros = trpc.seguimiento.filtros.useQuery(undefined, { staleTime: 300_000 });
  // La descarga lleva los mismos filtros que la lista.
  const conFiltros = (base: string) => {
    const pedido = Object.entries({ q: value("q").slice(0, 40), secretaria: value("secretaria"), codigo: value("codigo"), estado, mes, edad, envios }).filter(([, valor]) => valor);
    return pedido.length ? `${base}${base.includes("?") ? "&" : "?"}${new URLSearchParams(pedido)}` : base;
  };
  const lista = trpc.seguimiento.lista.useQuery(
    { q: value("q").slice(0, 40), secretaria: value("secretaria"), codigo: value("codigo"), estado, mes, edad, envios, pagina },
    { placeholderData: previous => previous, refetchInterval: 30_000 },
  );

  const go = (params: URLSearchParams, replace = true) => {
    const text = params.toString();
    navigate(text ? `/comparendos?${text}` : "/comparendos", { replace });
  };
  const set = (changes: Record<string, string>) => {
    const next = new URLSearchParams(search);
    next.delete("pagina");
    for (const [key, item] of Object.entries(changes)) {
      if (item) next.set(key, item);
      else next.delete(key);
    }
    go(next);
  };
  const page = (target: number) => { const next = new URLSearchParams(search); next.set("pagina", String(target)); go(next, false); window.scrollTo({ top: 0 }); };
  const active = KEYS.filter(key => value(key));
  const data = lista.data;
  const pages = data ? Math.max(1, Math.ceil(data.total / data.porPagina)) : 1;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/comparendos.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Seguimiento</p>
          <h1>Comparendos</h1>
        </div>
        <div className="admin__actions">
          <a href={conFiltros(descarga("/api/exportar/seguimiento.xlsx"))} className="button button--ghost button--small">Descargar en Excel</a>
          <a href={descarga("/api/informes/general.pdf")} target="_blank" rel="noopener" className="button button--ghost button--small">Informe general en PDF</a>
        </div>
        <p className="admin__count" role="status">
          {data && !lista.isPlaceholderData ? <><strong>{formatNumber(data.total)}</strong> {data.total === 1 ? "comparendo" : "comparendos"}{data.ahorro > 0 && <> · <strong>{formatMoney(data.ahorro)}</strong> de ahorro</>}</> : "Cargando"}
        </p>
      </div>

      <div className="quick" role="group" aria-label="Filtrar por resultado">
        {QUICK.map(([key, label]) => (
          <button key={key || "todos"} type="button" className="filter" aria-pressed={estado === key} onClick={() => set({ estado: key })}>{label}</button>
        ))}
      </div>

      <div className="filters">
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={value("q")} onChange={event => set({ q: event.target.value })} placeholder="Número, placa o derecho" aria-label="Buscar por número de comparendo, placa o derecho de petición" maxLength={40} />
        </label>
        <label className="filters__select">
          <span>Secretaría</span>
          <select value={value("secretaria")} onChange={event => set({ secretaria: event.target.value })}>
            <option value="">Todas</option>
            {filtros.data?.secretarias.map(item => <option key={item} value={item}>{item}</option>)}
          </select>
        </label>
        <label className="filters__select">
          <span>Infracción</span>
          <select value={value("codigo")} onChange={event => set({ codigo: event.target.value })}>
            <option value="">Todas</option>
            {filtros.data?.codigos.map(item => <option key={item} value={item}>{item}</option>)}
          </select>
        </label>
        <label className="filters__select">
          <span>Estado</span>
          <select value={estado} onChange={event => set({ estado: event.target.value })}>
            <option value="">Todos</option>
            {OPCIONES.map(([key, label]) => <option key={key} value={key}>{label}</option>)}
          </select>
        </label>
        {active.length > 0 && (
          <button className="link" type="button" onClick={() => navigate("/comparendos", { replace: true })}>
            Quitar filtros{extra ? ` (${extra})` : ""}
          </button>
        )}
      </div>

      <div className="table-card">
        {lista.isLoading ? (
          <p className="table-card__empty" role="status">Cargando comparendos</p>
        ) : lista.isError ? (
          <p className="table-card__empty" role="alert">No fue posible cargar los comparendos. {lista.error.message}</p>
        ) : data!.filas.length === 0 ? (
          <p className="table-card__empty">{[...search.keys()].some(key => key !== "pagina" && search.get(key)) ? "Ningún comparendo coincide con los filtros." : "La empresa aún no tiene comparendos en seguimiento: aparecen aquí cuando se envía su primer derecho de petición."}</p>
        ) : (
          <table className="table table--cards">
            <thead>
              <tr><th>Comparendo</th><th>Secretaría</th><th>Infracción</th><th>Derecho de petición</th><th>Resultado</th><th className="table__money">Valor</th></tr>
            </thead>
            <tbody>
              {data!.filas.map(row => (
                <tr key={row.id}>
                  <td data-label="Comparendo" className="table__lead">
                    <Link href={`/comparendos/${row.id}`} className="table__main"><strong>{row.numero}</strong></Link>
                    <span>Placa {row.placa}</span>
                  </td>
                  <td data-label="Secretaría">{row.secretaria}</td>
                  <td data-label="Infracción">{row.codigo}<span className="table__note">{formatDay(row.fechaInfraccion)}</span></td>
                  <td data-label="Derecho de petición">{formatDay(row.primerEnvio)}<span className="table__note">{row.envios} {row.envios === 1 ? "envío" : "envíos"}</span></td>
                  <td data-label="Resultado">
                    {row.estado === "retirado" && !row.confirmado
                      ? <button type="button" className="chip chip--link" title="Dejó de figurar, pero falta verificar el pago o la vía. Filtrar por este estado" onClick={() => set({ estado: "por_confirmar" })}>{POR_CONFIRMAR_LABEL}</button>
                      : <button type="button" className={`chip chip--link chip--estado-${row.estado}`} title="Filtrar por este estado" onClick={() => set({ estado: row.estado })}>{estadoLabel(row.estado)}</button>}
                    {row.estado === "retirado" && <span className="table__note">{row.confirmado ? "Sin pago registrado" : row.pago === null ? "Pago sin verificar" : `Desde el ${formatDay(row.estadoDesde)}`}</span>}
                  </td>
                  <td data-label="Valor" className="table__money">
                    {row.estado === "retirado" && !row.confirmado
                      ? <>{formatMoney(row.ahorroPorConfirmar) ?? <span className="table__none">Sin valor de referencia</span>}{row.ahorroPorConfirmar !== null && <span className="table__note">Ahorro por confirmar</span>}</>
                      : row.estado === "retirado"
                      ? <>{formatMoney(row.ahorro) ?? <span className="table__none">Sin valor de referencia</span>}{row.ahorro !== null && <span className="table__note">Ahorro</span>}</>
                      : row.estado === "pagado"
                      ? <>{formatMoney(row.pagoValor) ?? <span className="table__none">Pagado</span>}{row.pagoValor !== null && <span className="table__note">Pagado</span>}</>
                      : row.valor !== null
                        ? <>{formatMoney(row.valor)}<span className="table__note">Por pagar</span></>
                        : <span className="table__none">Sin verificar</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {data && pages > 1 && (
        <nav className="pager" aria-label="Páginas">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => page(pagina - 1)}>Anterior</button>
          <span>Página {pagina} de {pages}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => page(pagina + 1)}>Siguiente</button>
        </nav>
      )}
    </section>
  );
}
