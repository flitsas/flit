import { useState, type FormEvent } from "react";
import { Search } from "lucide-react";
import { Link } from "wouter";
import { descarga, empresaElegida, formatMoney, formatNumber, formatPlainDay, trpc } from "../../lib/trpc";

/** Ficha de un vehículo: se busca por placa o se llega desde la lista de vehículos con más deuda. */
export function FichaPlaca({ placa, onPick }: { placa: string; onPick: (placa: string) => void }) {
  const [texto, setTexto] = useState(placa);
  const valida = /^[A-Z0-9]{4,8}$/.test(placa);
  const ficha = trpc.estadisticas.placa.useQuery({ placa }, { enabled: valida });
  const submit = (event: FormEvent) => { event.preventDefault(); onPick(texto.trim().toUpperCase().replace(/[^A-Z0-9]/g, "")); };
  const data = ficha.data;
  return (
    <section className="panel" id="placa">
      <div className="panel__head">
        <div>
          <p className="eyebrow">Por vehículo</p>
          <h2>Consulta por placa</h2>
        </div>
        <form className="stat-search" onSubmit={submit} role="search">
          <label className="toolbar__search">
            <Search size={18} aria-hidden="true" />
            <input type="search" value={texto} onChange={event => setTexto(event.target.value.toUpperCase())} placeholder="Placa" aria-label="Placa del vehículo" maxLength={8} />
          </label>
          <button className="button button--primary button--small" type="submit">Consultar</button>
        </form>
      </div>
      {!placa ? (
        <p className="panel__lead">Escribe una placa o toca un vehículo de la lista para ver lo que debe, ante quién y qué se ha gestionado.</p>
      ) : !valida ? (
        <p className="panel__lead" role="alert">Escribe la placa sin espacios ni guiones.</p>
      ) : ficha.isLoading ? (
        <p className="panel__lead" role="status">Consultando {placa}</p>
      ) : ficha.isError || !data ? (
        <p className="panel__lead" role="alert">No fue posible consultar la placa. {ficha.error?.message}</p>
      ) : data.filas.length === 0 ? (
        <p className="panel__lead">La placa {data.placa} no tiene comparendos registrados para esta empresa{data.enFlota ? "" : " y no está en su flota"}.</p>
      ) : (
        <>
          <div className="stat-tiles">
            <Link href={`/flota?${new URLSearchParams({ q: data.placa })}`} className="stat-tile"><strong>{formatNumber(data.pendientes)}</strong><span>pendientes por {formatMoney(data.valor)}</span></Link>
            <div className="stat-tile"><strong>{formatNumber(data.autoridades)}</strong><span>{data.autoridades === 1 ? "autoridad de tránsito" : "autoridades de tránsito"}</span></div>
            <Link href={`/comparendos?${new URLSearchParams({ q: data.placa })}`} className="stat-tile"><strong>{formatNumber(data.seguimiento)}</strong><span>con derecho de petición enviado; {formatNumber(data.exitosos)} exitosos</span></Link>
            <div className="stat-tile"><strong>{formatNumber(data.resueltos)}</strong><span>dejaron de estar pendientes</span></div>
          </div>
          <p className="panel__foot">Infracciones entre el {formatPlainDay(data.primera) ?? "sin fecha"} y el {formatPlainDay(data.ultima) ?? "sin fecha"}.</p>
          <p className="panel__actions stat-actions"><a href={descarga(`/api/constancias/placa/${data.placa}.pdf`)} target="_blank" rel="noopener" className="button button--ghost button--small">Constancia de estado en PDF</a></p>
          <table className="table table--cards stat-table">
            <thead><tr><th>Comparendo</th><th>Autoridad</th><th>Infracción</th><th>Estado</th><th className="table__money">Por pagar</th></tr></thead>
            <tbody>
              {data.filas.map(row => (
                <tr key={row.numero}>
                  <td data-label="Comparendo" className="table__lead">{row.comparendoId ? <Link href={`/comparendos/${row.comparendoId}`} className="table__main"><strong>{row.numero}</strong></Link> : <Link href={`/flota/comparendo/${row.numero}`} className="table__main" title="Ver la ficha del comparendo"><strong>{row.numero}</strong></Link>}</td>
                  <td data-label="Autoridad">{row.secretaria ?? "Sin dato"}</td>
                  <td data-label="Infracción">{row.codigo ?? "Sin dato"}<span className="table__note">{formatPlainDay(row.fecha) ?? ""}</span></td>
                  <td data-label="Estado">{row.figura ? "Pendiente" : "Resuelto"}{row.comparendoId && <span className="table__note">Con derecho de petición</span>}</td>
                  <td data-label="Por pagar" className="table__money">{formatMoney(row.valor) ?? <span className="table__none">Sin dato</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </section>
  );
}

/** Comparativo entre las empresas de la plataforma: en total y por cada 100 vehículos. */
export function Comparativo({ actual }: { actual: number | null }) {
  const utils = trpc.useUtils();
  const lista = trpc.estadisticas.empresas.useQuery();
  if (!lista.data || lista.data.length < 2) return null;
  const abrir = async (id: number) => { empresaElegida.set(id); await utils.invalidate(); window.scrollTo({ top: 0, behavior: "smooth" }); };
  return (
    <section className="panel">
      <p className="eyebrow">Por empresa</p>
      <h2>Comparativo entre empresas</h2>
      <table className="table table--cards stat-table">
        <thead><tr><th>Empresa</th><th>Vehículos</th><th>Pendientes</th><th>Por cada 100 vehículos</th><th>Con derecho de petición</th><th className="table__money">Por pagar</th></tr></thead>
        <tbody>
          {lista.data.map(row => (
            <tr key={row.id}>
              <td data-label="Empresa" className="table__lead">
                <button type="button" className="table__main table__main--text link--plain" onClick={() => abrir(row.id)} title="Ver las estadísticas de esta empresa"><strong>{row.nombre}</strong></button>
                <span>NIT {row.nit}{row.id === actual ? " · La estás viendo" : ""}</span>
              </td>
              <td data-label="Vehículos">{formatNumber(row.vehiculos)}</td>
              <td data-label="Pendientes">{formatNumber(row.pendientes)}</td>
              <td data-label="Por cada 100">{row.vehiculos ? formatNumber(Math.round((row.pendientes / row.vehiculos) * 100)) : "Sin vehículos"}</td>
              <td data-label="Con petición">{formatNumber(row.seguimiento)}<span className="table__note">{formatNumber(row.exitosos)} exitosos</span></td>
              <td data-label="Por pagar" className="table__money">{formatMoney(row.valor)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}
