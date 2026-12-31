import { useState, type CSSProperties, type FormEvent } from "react";
import { Link, useLocation, useSearch } from "wouter";
import { estadoLabel } from "@shared/estados";
import { Barras } from "../components/Graficas";
import { Confirmar, Modal, Notice } from "../components/ui";
import { cuenta, formatDate, formatDay, formatMoney, formatNumber, trpc } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";

type Tab = "SI" | "NO" | "SIN";
const TABS: { clave: Tab; titulo: string; nota: string }[] = [
  { clave: "SI", titulo: "Pagados", nota: "Registran pago" },
  { clave: "NO", titulo: "Sin pago registrado", nota: "No registran pago" },
  { clave: "SIN", titulo: "Sin información", nota: "Aún sin información de pago" },
];

type Linea = { numero: string; resultado: "pagado" | "en_espera" | "desconocido" };
const RESULTADO: Record<Linea["resultado"], string> = {
  pagado: "Registrado. Ya no figuraba pendiente: queda como pagado.",
  en_espera: "Registrado. Sigue pendiente en la fuente hasta que confirme el pago; su ficha muestra que la empresa ya lo pagó.",
  desconocido: "No se registró: no es un comparendo de esta empresa.",
};

/** La empresa pega los comparendos que pagó; con eso dejan de contarse como exitosos. */
function RegistrarPagos({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [texto, setTexto] = useState("");
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const [lineas, setLineas] = useState<{ filas: Linea[]; total: number } | null>(null);
  const registrar = trpc.pagos.registrar.useMutation({
    onSuccess: async result => {
      await utils.invalidate();
      setTexto("");
      const partes = [
        result.registrados === 0 ? "No se registró ningún pago." : `${cuenta(result.registrados, "pago registrado", "pagos registrados")}.`,
        result.pagados ? `${cuenta(result.pagados, "comparendo ya no figuraba pendiente y queda", "comparendos ya no figuraban pendientes y quedan")} como ${result.pagados === 1 ? "pagado" : "pagados"}.` : "",
        result.enEspera ? `${cuenta(result.enEspera, "sigue pendiente", "siguen pendientes")} en la fuente: ${result.enEspera === 1 ? "queda registrado" : "quedan registrados"} a la espera de que la fuente confirme el pago, y su ficha muestra que la empresa ya lo pagó para no pagarlo dos veces.` : "",
        result.desconocidos ? `${cuenta(result.desconocidos, "número no es", "números no son")} de esta empresa y no se ${result.desconocidos === 1 ? "registró" : "registraron"}.` : "",
        result.repetidos ? `${cuenta(result.repetidos, "comparendo venía repetido", "comparendos venían repetidos")}: se tomó el último renglón de cada uno.` : "",
        result.fechasDescartadas ? `${cuenta(result.fechasDescartadas, "pago quedó", "pagos quedaron")} sin fecha porque la fecha no existe o es futura.` : "",
        result.valoresDescartados ? `${cuenta(result.valoresDescartados, "pago quedó", "pagos quedaron")} sin valor porque el valor no es válido.` : "",
        result.fechasDescartadas || result.valoresDescartados ? "Puedes volver a pegarlos con el dato corregido." : "",
      ].filter(Boolean);
      setNotice({ tone: result.registrados > 0 ? "ok" : "error", text: partes.join(" ") });
      setLineas({ filas: result.lineas, total: result.recibidos });
    },
    onError: failure => { setLineas(null); setNotice({ tone: "error", text: failure.message }); },
  });
  const submit = (event: FormEvent) => { event.preventDefault(); setNotice(null); setLineas(null); registrar.mutate({ texto }); };
  return (
    <Modal title="Registrar pagos" lead="Pega un comparendo por renglón. Después del número puedes poner la fecha y el valor del pago, si los tienes." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Comparendos pagados</span>
          <textarea value={texto} onChange={event => setTexto(event.target.value)} rows={7} maxLength={400000} required autoFocus placeholder={"05001000000012345678 15/10/2026 450.000\n11001000000087654321"} />
          <small>Sirve copiar las columnas desde una hoja de cálculo. Si un comparendo se repite, cuenta el último renglón.</small>
        </label>
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        {lineas && lineas.filas.length > 0 && (
          <ul className="pagos__lineas" aria-label="Qué pasó con cada renglón">
            {lineas.filas.map(item => <li key={item.numero}><span className="mono">{item.numero}</span><small>{RESULTADO[item.resultado]}</small></li>)}
            {lineas.total > lineas.filas.length && <li><small>Y {cuenta(lineas.total - lineas.filas.length, "renglón más", "renglones más")}.</small></li>}
          </ul>
        )}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={registrar.isPending}>{registrar.isPending ? "Registrando" : "Registrar pagos"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Los pagos que registró la empresa; uno puesto por error se quita y el comparendo vuelve a contar como exitoso. */
function PagosRegistrados() {
  const utils = trpc.useUtils();
  const [pagina, setPagina] = useState(1);
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const lista = trpc.pagos.registrados.useQuery({ pagina }, { placeholderData: previous => previous });
  const quitando = useEnCurso((v: { numero: string }) => v.numero);
  const quitar = trpc.pagos.quitar.useMutation({
    onMutate: quitando.empezar, onSettled: quitando.terminar,
    onSuccess: async result => {
      await utils.invalidate();
      setAviso({ tone: "ok", text: `Se quitó el pago del comparendo ${result.numero}.${result.vuelvenAExitoso ? " Vuelve a contar como exitoso." : ""}` });
    },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  const data = lista.data;
  if (!data || data.total === 0) return null;
  const pages = Math.max(1, Math.ceil(data.total / data.porPagina));
  return (
    <section className="panel" aria-labelledby="pagos-registrados">
      <p className="eyebrow">Registrados por la empresa</p>
      <h2 id="pagos-registrados">{formatNumber(data.total)} {data.total === 1 ? "pago registrado" : "pagos registrados"}</h2>
      {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
      <table className="table table--cards">
        <thead><tr><th>Comparendo</th><th>Fecha del pago</th><th className="table__money">Valor</th><th>Registrado</th>{data.puedeQuitar && <th>Acción</th>}</tr></thead>
        <tbody>
          {data.filas.map(row => (
            <tr key={row.numero}>
              <td data-label="Comparendo" className="table__lead"><strong>{row.numero}</strong>{row.placa && <span>Placa {row.placa}</span>}</td>
              <td data-label="Fecha del pago">{row.fecha ? formatDay(`${row.fecha}T12:00:00-05:00`) : <span className="table__none">Sin fecha</span>}</td>
              <td data-label="Valor" className="table__money">{formatMoney(row.valor) ?? <span className="table__none">Sin valor</span>}</td>
              <td data-label="Registrado">{formatDate(row.registrado)}</td>
              {data.puedeQuitar && (
                <td data-label="Acción">
                  <Confirmar peligro pregunta={`¿Quitar el pago del comparendo ${row.numero}?`} si="Quitar" disabled={quitando.esta(row.numero)} onConfirm={() => { setAviso(null); quitar.mutate({ numero: row.numero }); }}>Quitar</Confirmar>
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
      {pages > 1 && (
        <nav className="pager" aria-label="Páginas de pagos registrados">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => setPagina(pagina - 1)}>Anterior</button>
          <span>Página {pagina} de {pages}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => setPagina(pagina + 1)}>Siguiente</button>
        </nav>
      )}
    </section>
  );
}

export function Pagos() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const pedida = (["SI", "NO", "SIN"] as const).find(item => item === search.get("ver"));
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const resumen = trpc.seguimiento.pagos.useQuery(undefined, { refetchInterval: 60_000 });
  const historial = trpc.pagos.historial.useQuery();
  const [registrando, setRegistrando] = useState(false);
  const count = (clave: Tab, estado?: string) => (resumen.data?.grupos ?? []).filter(item => item.pago === clave && (!estado || item.estado === estado)).reduce((sum, item) => sum + item.total, 0);
  // Sin pestaña pedida se abre la primera que tiene comparendos, no una vacía.
  const tab: Tab = pedida ?? TABS.find(item => count(item.clave) > 0)?.clave ?? "SI";
  const lista = trpc.seguimiento.lista.useQuery({ pago: tab, pagina }, { placeholderData: previous => previous, enabled: Boolean(pedida) || Boolean(resumen.data) });
  const go = (ver: Tab, page = 1) => navigate(`/pagos?${new URLSearchParams({ ver, ...(page > 1 ? { pagina: String(page) } : {}) })}`, { replace: page === 1 });
  const data = lista.data;
  const pages = data ? Math.max(1, Math.ceil(data.total / data.porPagina)) : 1;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/pagos.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Verificación de pago</p>
          <h1>Pagos</h1>
        </div>
        {historial.data?.puedeRegistrar && <button className="button button--primary" type="button" onClick={() => setRegistrando(true)}>Registrar pagos</button>}
        <p className="admin__count">
          {resumen.data?.corte && <>Información de pagos al <strong>{formatDay(resumen.data.corte)}</strong></>}
          {resumen.data?.revisado && <>. Última verificación: {formatDate(resumen.data.revisado)}</>}
        </p>
      </div>

      <div className="kpis kpis--three" role="tablist" aria-label="Estado de pago">
        {TABS.map(item => (
          <button key={item.clave} type="button" role="tab" aria-selected={tab === item.clave} className={`kpi kpi--tab${tab === item.clave ? " is-on" : ""}`} onClick={() => go(item.clave)}>
            <span className="kpi__label">{item.titulo}</span>
            <strong className="kpi__value">{resumen.data ? formatNumber(count(item.clave)) : "Cargando"}</strong>
            <span className="kpi__note">
              {item.nota}
              {resumen.data && item.clave === "NO" && count(item.clave, "retirado") > 0 ? `; ${formatNumber(count(item.clave, "retirado"))} dejaron de figurar sin pago` : ""}
              {resumen.data && item.clave === "SIN" && count(item.clave, "retirado") > 0 ? `; ${formatNumber(count(item.clave, "retirado"))} dejaron de figurar y quedan por confirmar hasta saber si se pagaron` : ""}
            </span>
          </button>
        ))}
      </div>

      <div className="table-card" role="tabpanel">
        {lista.isPending ? (
          <p className="table-card__empty" role="status">Cargando comparendos</p>
        ) : lista.isError ? (
          <p className="table-card__empty" role="alert">No fue posible cargar los comparendos. {lista.error.message}</p>
        ) : data!.filas.length === 0 ? (
          <p className="table-card__empty">
            {tab !== "SI" ? "No hay comparendos en este grupo."
              : historial.data && historial.data.registrados > 0 ? `Ningún comparendo en seguimiento registra pago en la verificación de pagos. Los ${formatNumber(historial.data.registrados)} que registró la empresa están más abajo.`
              : "Ningún comparendo en seguimiento registra pago."}
          </p>
        ) : (
          <table className="table table--cards">
            <thead>
              <tr><th>Comparendo</th><th>Secretaría</th><th>Infracción</th><th>Estado en el seguimiento</th><th>Pago</th><th className="table__money">Valor de la multa</th></tr>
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
                  <td data-label="Estado"><Link href={`/comparendos?${new URLSearchParams({ estado: row.estado })}`} className={`chip chip--link chip--estado-${row.estado}`} title="Ver todos los comparendos en este estado">{estadoLabel(row.estado)}</Link></td>
                  <td data-label="Pago">{row.pago === "SI" ? "Pagado" : row.pago === "NO" ? "No pagado" : <span className="table__none">Sin información</span>}</td>
                  <td data-label="Valor de la multa" className="table__money">{formatMoney(row.pagoValor) ?? <span className="table__none">Sin dato</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {data && pages > 1 && (
        <nav className="pager" aria-label="Páginas">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => go(tab, pagina - 1)}>Anterior</button>
          <span>Página {pagina} de {pages}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => go(tab, pagina + 1)}>Siguiente</button>
        </nav>
      )}
      {historial.data && (historial.data.cursos > 0 || historial.data.registrados > 0 || historial.data.resueltos > 0 || historial.data.parciales > 0) && (
        <section className="panel">
          <p className="eyebrow">Historial</p>
          <h2>Pagos conocidos de la empresa</h2>
          <div className="stat-tiles">
            <div className="stat-tile"><strong>{formatNumber(historial.data.cursos)}</strong><span>comparendos pagados con descuento por curso{historial.data.ultimo ? `; el más reciente, del ${formatDay(`${historial.data.ultimo}T12:00:00-05:00`)}` : ""}</span></div>
            {historial.data.parciales > 0 && (
              <Link href="/flota?ver=pago_parcial" className="stat-tile"><strong>{formatNumber(historial.data.parciales)}</strong><span>pendientes con pago parcial ya registrado: se pagaron {formatMoney(historial.data.abonado)} y se cobra un saldo de {formatMoney(historial.data.saldo)}</span></Link>
            )}
            <div className="stat-tile"><strong>{formatNumber(historial.data.registrados)}</strong><span>{historial.data.registrados === 1 ? "pago registrado por la empresa" : "pagos registrados por la empresa"}</span></div>
            <Link href="/flota?ver=resueltos" className="stat-tile"><strong>{formatNumber(historial.data.resueltos)}</strong><span>dejaron de estar pendientes; {formatNumber(historial.data.resueltosPagados)} con pago conocido</span></Link>
          </div>
          {historial.data.porAnio.length > 0 && (
            <Barras items={historial.data.porAnio.map(item => ({ clave: item.anio, etiqueta: item.anio, valor: item.total, texto: formatNumber(item.total), sub: item.total === 1 ? "pagado con curso" : "pagados con curso" }))} />
          )}
          <p className="panel__foot">Un comparendo que deja de estar pendiente y tiene pago conocido cuenta como pagado, no como exitoso.{historial.data.parciales > 0 && " El pago parcial se deduce de la diferencia entre la sanción y lo que hoy se cobra en un comparendo que solo espera el curso."}</p>
        </section>
      )}
      <PagosRegistrados />
      {registrando && <RegistrarPagos onClose={() => setRegistrando(false)} />}
    </section>
  );
}
