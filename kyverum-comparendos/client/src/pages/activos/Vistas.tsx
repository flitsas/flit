/** Las vistas de la página de activos. Cada fila lleva a la ficha del vehículo; cada conteo filtra. */
import { useState } from "react";
import { Link } from "wouter";
import { ESTADO_ACTIVO_TEXTO, NIVEL_TEXTO, textoDelFiltro, type FiltroMotivo, RECLAMO_TEXTO, TIPO_SINIESTRO_TEXTO, TIPOS_SINIESTRO, type EstadoActivo, type Nivel } from "@shared/activos";
import { Confirmar, Notice } from "../../components/ui";
import { useEnCurso } from "../../lib/enCurso";
import { cuenta, formatDay, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../../lib/trpc";
import { Conciliar, RegistrarSiniestro, type SiniestroEditable } from "./Formularios";

export type Filtros = { q: string; nivel: Nivel | ""; motivo: FiltroMotivo | ""; pagina: number; tipo: string; ver: "por_conciliar" | "por_aclarar" | "fuera" };
type Ir = (cambios: Record<string, string>) => void;

export const ficha = (placa: string) => `/activos/vehiculo/${placa}`;
export function NivelChip({ nivel }: { nivel: Nivel }) {
  return <span className={`chip chip--riesgo-${nivel}`}>{NIVEL_TEXTO[nivel]}</span>;
}
function Vacio({ children }: { children: string }) {
  return <div className="table-card__empty table-card__empty--art"><img src="/ilustraciones/vacio.webp" alt="" aria-hidden="true" width={72} height={72} /><p>{children}</p></div>;
}
function Paginas({ total, porPagina, pagina, ir }: { total: number; porPagina: number; pagina: number; ir: Ir }) {
  const paginas = Math.max(1, Math.ceil(total / porPagina));
  if (paginas <= 1) return null;
  return (
    <nav className="pager" aria-label="Páginas">
      <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => ir({ pagina: String(pagina - 1) })}>Anterior</button>
      <span>Página {pagina} de {formatNumber(paginas)}</span>
      <button className="button button--ghost button--small" type="button" disabled={pagina >= paginas} onClick={() => ir({ pagina: String(pagina + 1) })}>Siguiente</button>
    </nav>
  );
}
/** Conteos por nivel de riesgo: cada uno filtra la lista; pulsado otra vez quita el filtro. */
function FiltroNivel({ nivel, cuentas, ir }: { nivel: Nivel | ""; cuentas: Record<Nivel, number>; ir: Ir }) {
  return (
    <div className="quick" role="group" aria-label="Filtrar por nivel de riesgo">
      {(["alto", "medio", "bajo"] as const).map(clave => (
        <button key={clave} type="button" className={`filter${clave === "alto" ? " filter--alert" : ""}`} aria-pressed={nivel === clave} disabled={cuentas[clave] === 0 && nivel !== clave} onClick={() => ir({ nivel: nivel === clave ? "" : clave })}>
          {NIVEL_TEXTO[clave]} <b>{formatNumber(cuentas[clave])}</b>
        </button>
      ))}
    </div>
  );
}

export function VistaRiesgo({ f, ir, cuentas }: { f: Filtros; ir: Ir; cuentas: Record<Nivel, number> }) {
  const lista = trpc.activos.riesgo.useQuery({ nivel: f.nivel || undefined, motivo: f.motivo || undefined, q: f.q, pagina: f.pagina }, { placeholderData: previous => previous });
  return (
    <>
      <FiltroNivel nivel={f.nivel} cuentas={cuentas} ir={ir} />
      {f.motivo && <p className="admin__count" role="status">Solo los vehículos con: <strong>{textoDelFiltro(f.motivo)}</strong> <button className="link" type="button" onClick={() => ir({ motivo: "" })}>Quitar filtro</button></p>}
      <div className="table-card">
        {lista.isLoading ? <p className="table-card__empty" role="status">Cargando</p>
          : lista.error ? <p className="table-card__empty" role="alert">No fue posible cargar los vehículos. {lista.error.message}</p>
          : lista.data!.total === 0 ? <Vacio>{f.q || f.nivel || f.motivo ? "Ningún vehículo coincide con el filtro." : "Aún no hay vehículos en la flota."}</Vacio>
          : (
            <table className="table table--cards">
              <thead><tr><th>Vehículo</th><th>Riesgo</th><th>Por qué</th><th>Contrato vigente</th><th className="table__money">Por pagar</th><th className="table__money">Costo en 12 meses</th></tr></thead>
              <tbody>
                {lista.data!.filas.map(row => (
                  <tr key={row.placa}>
                    <td data-label="Vehículo" className="table__lead"><Link href={ficha(row.placa)} className="table__main"><strong>{row.placa}</strong></Link><span className="table__note">{[row.marca, row.linea, row.modelo].filter(Boolean).join(" ") || "Sin datos del activo"}</span>{row.estado !== "activo" && <span className="table__note">{ESTADO_ACTIVO_TEXTO[row.estado]}</span>}</td>
                    <td data-label="Riesgo"><NivelChip nivel={row.nivel} /></td>
                    <td data-label="Por qué">{row.motivos.length ? <ul className="motivos">{row.motivos.slice(0, 3).map(item => <li key={item.texto} className={`motivos__item motivos__item--${item.nivel}`}>{item.texto}</li>)}{row.motivos.length > 3 && <li className="motivos__mas">y {cuenta(row.motivos.length - 3, "motivo más", "motivos más")}</li>}</ul> : <span className="table__none">Nada pendiente</span>}</td>
                    <td data-label="Contrato vigente">{row.contrato ? <>{row.contrato.referencia}<span className="table__note">Desde el {formatPlainDay(row.contrato.desde)}</span></> : <span className="table__none">Sin contrato</span>}</td>
                    <td data-label="Por pagar" className="table__money">{row.pendientes ? <>{formatMoney(row.valor)}<span className="table__note">{cuenta(row.pendientes, "comparendo", "comparendos")}</span></> : <span className="table__none">Sin pendientes</span>}</td>
                    <td data-label="Costo en 12 meses" className="table__money">{row.costo.total ? formatMoney(row.costo.total) : <span className="table__none">Sin costos registrados</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </div>
      {lista.data && <Paginas total={lista.data.total} porPagina={lista.data.porPagina} pagina={f.pagina} ir={ir} />}
    </>
  );
}

export function VistaCumplimiento({ f, ir }: { f: Filtros; ir: Ir }) {
  const lista = trpc.activos.cumplimiento.useQuery({ q: f.q, nivel: f.nivel || undefined, pagina: f.pagina }, { placeholderData: previous => previous });
  return (
    <>
      {lista.data && <FiltroNivel nivel={f.nivel} cuentas={lista.data.cuentas} ir={ir} />}
      {lista.data && lista.data.sinContrato > 0 && <p className="admin__count">{cuenta(lista.data.sinContrato, "vehículo de la flota no tiene", "vehículos de la flota no tienen")} contrato vigente cargado: lo que generen no se puede cobrar a un locatario. Cárgalos en Recobro, con «Cargar contratos».</p>}
      <div className="table-card">
        {lista.isLoading ? <p className="table-card__empty" role="status">Cargando</p>
          : lista.error ? <p className="table-card__empty" role="alert">No fue posible cargar los contratos. {lista.error.message}</p>
          : lista.data!.total === 0 ? <Vacio>{f.q || f.nivel ? "Ningún contrato coincide con el filtro." : "No hay contratos vigentes cargados. Se cargan en Recobro, con «Cargar contratos»."}</Vacio>
          : (
            <table className="table table--cards">
              <thead><tr><th>Contrato</th><th>Riesgo</th><th>Vehículos</th><th className="table__money">Comparendos por pagar</th><th className="table__money">Por cobrar al locatario</th><th>Otros pendientes</th></tr></thead>
              <tbody>
                {lista.data!.filas.map(row => (
                  <tr key={row.referencia}>
                    <td data-label="Contrato" className="table__lead"><strong>{row.referencia}</strong>{row.motivos.map(texto => <span key={texto} className="table__note table__note--alert">{texto}</span>)}</td>
                    <td data-label="Riesgo"><NivelChip nivel={row.nivel} /></td>
                    <td data-label="Vehículos"><span className="placas">{row.placas.slice(0, 6).map(placa => <Link key={placa} href={ficha(placa)} className="chip chip--link chip--placa">{placa}</Link>)}{row.placas.length > 6 && <span className="table__note">y {formatNumber(row.placas.length - 6)} más</span>}</span></td>
                    <td data-label="Comparendos por pagar" className="table__money">{row.pendientes ? <>{formatMoney(row.valor)}<span className="table__note">{cuenta(row.pendientes, "comparendo", "comparendos")}</span></> : <span className="table__none">Sin pendientes</span>}</td>
                    <td data-label="Por cobrar al locatario" className="table__money">{row.porCobrar.n ? <Link href={`/recobro?${new URLSearchParams({ q: row.referencia })}`} className="text-link">{formatMoney(row.porCobrar.valor)}<span className="table__note">{cuenta(row.porCobrar.n, "comparendo", "comparendos")}</span></Link> : <span className="table__none">Nada por cobrar</span>}</td>
                    <td data-label="Otros pendientes">{[row.documentosVencidos && cuenta(row.documentosVencidos, "documento vencido", "documentos vencidos"), row.impuestoMora && cuenta(row.impuestoMora, "vigencia de impuesto en mora", "vigencias de impuesto en mora"), row.siniestros12 && cuenta(row.siniestros12, "siniestro en 12 meses", "siniestros en 12 meses")].filter(Boolean).join("; ") || <span className="table__none">Ninguno</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </div>
      {lista.data && <Paginas total={lista.data.total} porPagina={lista.data.porPagina} pagina={f.pagina} ir={ir} />}
    </>
  );
}

export function TablaSiniestros({ filas, conPlaca }: { filas: (SiniestroEditable & { contrato?: string | null })[]; conPlaca: boolean }) {
  const utils = trpc.useUtils();
  const puede = usePuedeGestionar();
  const [editando, setEditando] = useState<SiniestroEditable | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const quitando = useEnCurso((v: { id: number }) => v.id);
  const quitar = trpc.hojaVida.quitarSiniestro.useMutation({
    onMutate: quitando.empezar, onSettled: quitando.terminar,
    onSuccess: async () => { await Promise.all([utils.hojaVida.invalidate(), utils.activos.invalidate()]); },
    onError: failure => setAviso(failure.message),
  });
  return (
    <>
      {aviso && <Notice tone="error">{aviso}</Notice>}
      <table className="table table--cards">
        <thead><tr>{conPlaca && <th>Vehículo</th>}<th>Fecha</th><th>Tipo</th><th>Víctimas</th><th className="table__money">Costo</th><th>Reclamación</th><th><span className="sr-only">Acciones</span></th></tr></thead>
        <tbody>
          {filas.map(row => (
            <tr key={row.id}>
              {conPlaca && <td data-label="Vehículo" className="table__lead"><Link href={ficha(row.placa)} className="table__main"><strong>{row.placa}</strong></Link>{row.contrato && <span className="table__note">Contrato {row.contrato}</span>}</td>}
              <td data-label="Fecha">{formatPlainDay(row.ocurrido)}{row.municipio && <span className="table__note">{row.municipio}</span>}</td>
              <td data-label="Tipo"><span className={`chip chip--siniestro-${row.tipo}`}>{TIPO_SINIESTRO_TEXTO[row.tipo as keyof typeof TIPO_SINIESTRO_TEXTO]}</span>{row.conductor && <span className="table__note">Conductor {row.conductor}</span>}</td>
              <td data-label="Víctimas">{row.heridos || row.fallecidos ? [row.heridos && cuenta(row.heridos, "herido", "heridos"), row.fallecidos && cuenta(row.fallecidos, "fallecido", "fallecidos")].filter(Boolean).join(", ") : <span className="table__none">Ninguna</span>}</td>
              <td data-label="Costo" className="table__money">{row.directo !== null || row.indirecto !== null ? formatMoney((row.directo ?? 0) + (row.indirecto ?? 0)) : <span className="table__none">Sin dato</span>}{row.indemnizado !== null && <span className="table__note">Indemnizado {formatMoney(row.indemnizado)}</span>}</td>
              <td data-label="Reclamación">{RECLAMO_TEXTO[row.reclamo as keyof typeof RECLAMO_TEXTO]}</td>
              <td className="table__actions">{puede && <><button className="link" type="button" onClick={() => setEditando(row)}>Corregir</button><Confirmar peligro className="link" pregunta={`¿Quitar el siniestro del ${formatPlainDay(row.ocurrido)} de ${row.placa}?`} si="Sí, quitar" disabled={quitando.esta(row.id)} onConfirm={() => { setAviso(null); quitar.mutate({ id: row.id }); }}>Quitar</Confirmar></>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {editando && <RegistrarSiniestro siniestro={editando} onClose={() => setEditando(null)} />}
    </>
  );
}

export function VistaSiniestros({ f, ir }: { f: Filtros; ir: Ir }) {
  const tipo = (TIPOS_SINIESTRO as readonly string[]).includes(f.tipo) ? (f.tipo as (typeof TIPOS_SINIESTRO)[number]) : undefined;
  const lista = trpc.hojaVida.siniestros.useQuery({ q: f.q, tipo, pagina: f.pagina }, { placeholderData: previous => previous });
  const a = lista.data?.ultimoAnio;
  return (
    <>
      {a && (
        <dl className="facts">
          <div><dt>Siniestros en 12 meses</dt><dd>{formatNumber(a.siniestros)}<small>{cuenta(a.vehiculos, "vehículo", "vehículos")}</small></dd></div>
          <div><dt>Graves</dt><dd>{formatNumber(a.graves)}<small>Heridos graves, víctimas fatales u hurto</small></dd></div>
          <div><dt>Víctimas</dt><dd>{cuenta(a.heridos, "herido", "heridos")}<small>{cuenta(a.fallecidos, "fallecido", "fallecidos")}</small></dd></div>
          <div><dt>Costo</dt><dd>{formatMoney(a.costo)}<small>Indemnizado {formatMoney(a.indemnizado)}; {cuenta(a.enTramite, "reclamación en trámite", "reclamaciones en trámite")}</small></dd></div>
        </dl>
      )}
      <label className="filters__select">Tipo
        <select value={tipo ?? ""} onChange={event => ir({ tipo: event.target.value })}><option value="">Todos</option>{TIPOS_SINIESTRO.map(item => <option key={item} value={item}>{TIPO_SINIESTRO_TEXTO[item]}</option>)}</select>
      </label>
      <div className="table-card">
        {lista.isLoading ? <p className="table-card__empty" role="status">Cargando</p>
          : lista.error ? <p className="table-card__empty" role="alert">No fue posible cargar los siniestros. {lista.error.message}</p>
          : lista.data!.total === 0 ? <Vacio>{f.q || tipo ? "Ningún siniestro coincide con el filtro." : "Aún no hay siniestros registrados. Regístralos uno a uno o carga el archivo de la aseguradora."}</Vacio>
          : <TablaSiniestros filas={lista.data!.filas} conPlaca />}
      </div>
      {lista.data && <Paginas total={lista.data.total} porPagina={lista.data.porPagina} pagina={f.pagina} ir={ir} />}
    </>
  );
}

export function TablaMantenimientos({ filas, conPlaca }: { filas: { id: number; placa?: string; fecha: string; kilometraje: number | null; tipo: string; descripcion: string | null; taller: string | null; costo: number | null }[]; conPlaca: boolean }) {
  const utils = trpc.useUtils();
  const puede = usePuedeGestionar();
  const quitando = useEnCurso((v: { id: number }) => v.id);
  const quitar = trpc.hojaVida.quitarMantenimiento.useMutation({ onMutate: quitando.empezar, onSettled: quitando.terminar, onSuccess: async () => { await Promise.all([utils.hojaVida.invalidate(), utils.activos.invalidate()]); } });
  return (
    <table className="table table--cards">
      <thead><tr>{conPlaca && <th>Vehículo</th>}<th>Fecha</th><th>Tipo</th><th>Trabajo</th><th>Kilometraje</th><th className="table__money">Costo</th><th><span className="sr-only">Acciones</span></th></tr></thead>
      <tbody>
        {filas.map(row => (
          <tr key={row.id}>
            {conPlaca && row.placa && <td data-label="Vehículo" className="table__lead"><Link href={ficha(row.placa)} className="table__main"><strong>{row.placa}</strong></Link></td>}
            <td data-label="Fecha">{formatPlainDay(row.fecha)}</td>
            <td data-label="Tipo"><span className={`chip ${row.tipo === "preventivo" ? "chip--active" : "chip--estado-vigente"}`}>{row.tipo === "preventivo" ? "Preventivo" : "Correctivo"}</span></td>
            <td data-label="Trabajo">{row.descripcion ?? <span className="table__none">Sin descripción</span>}{row.taller && <span className="table__note">{row.taller}</span>}</td>
            <td data-label="Kilometraje">{row.kilometraje === null ? <span className="table__none">Sin dato</span> : `${formatNumber(row.kilometraje)} km`}</td>
            <td data-label="Costo" className="table__money">{formatMoney(row.costo) ?? <span className="table__none">Sin dato</span>}</td>
            <td className="table__actions">{puede && <Confirmar peligro className="link" pregunta="¿Quitar este mantenimiento?" si="Sí, quitar" disabled={quitando.esta(row.id)} onConfirm={() => quitar.mutate({ id: row.id })}>Quitar</Confirmar>}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export function VistaMantenimiento({ f, ir }: { f: Filtros; ir: Ir }) {
  const tipo = f.tipo === "preventivo" || f.tipo === "correctivo" ? f.tipo : undefined;
  const lista = trpc.hojaVida.mantenimientos.useQuery({ q: f.q, tipo, pagina: f.pagina }, { placeholderData: previous => previous });
  const a = lista.data?.ultimoAnio;
  return (
    <>
      {a && (
        <div className="quick" role="group" aria-label="Filtrar por tipo de mantenimiento">
          <button type="button" className="filter" aria-pressed={tipo === "preventivo"} disabled={!a.preventivos && tipo !== "preventivo"} onClick={() => ir({ tipo: tipo === "preventivo" ? "" : "preventivo" })}>Preventivos en 12 meses <b>{formatNumber(a.preventivos)}</b></button>
          <button type="button" className="filter" aria-pressed={tipo === "correctivo"} disabled={!a.correctivos && tipo !== "correctivo"} onClick={() => ir({ tipo: tipo === "correctivo" ? "" : "correctivo" })}>Correctivos en 12 meses <b>{formatNumber(a.correctivos)}</b></button>
        </div>
      )}
      {a && <p className="admin__count">{cuenta(a.vehiculos, "vehículo tuvo", "vehículos tuvieron")} mantenimiento en los últimos 12 meses, de {formatNumber(a.flota)} en la flota; costo {formatMoney(a.costo)}.</p>}
      <div className="table-card">
        {lista.isLoading ? <p className="table-card__empty" role="status">Cargando</p>
          : lista.error ? <p className="table-card__empty" role="alert">No fue posible cargar los mantenimientos. {lista.error.message}</p>
          : lista.data!.total === 0 ? <Vacio>{f.q || tipo ? "Ningún mantenimiento coincide con el filtro." : "Aún no hay mantenimientos registrados. Regístralos uno a uno o carga el archivo del taller."}</Vacio>
          : <TablaMantenimientos filas={lista.data!.filas} conPlaca />}
      </div>
      {lista.data && <Paginas total={lista.data.total} porPagina={lista.data.porPagina} pagina={f.pagina} ir={ir} />}
    </>
  );
}

const VER: { clave: Filtros["ver"]; titulo: string; cuenta: "porConciliar" | "porAclarar" | "fuera" }[] = [
  { clave: "por_conciliar", titulo: "Ya no figuran a nombre de la empresa", cuenta: "porConciliar" },
  { clave: "por_aclarar", titulo: "Por aclarar", cuenta: "porAclarar" },
  { clave: "fuera", titulo: "Fuera del inventario", cuenta: "fuera" },
];
export function VistaConciliacion({ f, ir }: { f: Filtros; ir: Ir }) {
  const puede = usePuedeGestionar();
  const lista = trpc.activos.conciliacion.useQuery({ ver: f.ver, q: f.q.slice(0, 10), pagina: f.pagina }, { placeholderData: previous => previous });
  const [elegidas, setElegidas] = useState<string[]>([]);
  const [conciliando, setConciliando] = useState<{ placas: string[]; actual?: EstadoActivo } | null>(null);
  const filas = lista.data?.filas ?? [];
  const todas = filas.length > 0 && filas.every(row => elegidas.includes(row.placa));
  return (
    <>
      <div className="quick" role="group" aria-label="Qué vehículos conciliar">
        {VER.map(item => (
          <button key={item.clave} type="button" className={`filter${item.clave === "por_conciliar" ? " filter--alert" : ""}`} aria-pressed={f.ver === item.clave} onClick={() => { setElegidas([]); ir({ ver: item.clave === "por_conciliar" ? "" : item.clave }); }}>
            {item.titulo} <b>{formatNumber(lista.data?.cuentas[item.cuenta] ?? 0)}</b>
          </button>
        ))}
      </div>
      {elegidas.length > 0 && puede && (
        <div className="action-bar" role="status">
          <p>{cuenta(elegidas.length, "vehículo elegido", "vehículos elegidos")}</p>
          <button className="button button--primary button--small" type="button" onClick={() => setConciliando({ placas: elegidas })}>Conciliar los elegidos</button>
        </div>
      )}
      <div className="table-card">
        {lista.isLoading ? <p className="table-card__empty" role="status">Cargando</p>
          : lista.error ? <p className="table-card__empty" role="alert">No fue posible cargar la conciliación. {lista.error.message}</p>
          : lista.data!.total === 0 ? <Vacio>{f.ver === "por_conciliar" ? "No hay vehículos por conciliar: todos los que verificó el registro de tránsito figuran a nombre de la empresa o ya tienen su situación." : "No hay vehículos en este grupo."}</Vacio>
          : (
            <table className="table table--cards">
              <thead><tr>{puede && <th><input type="checkbox" aria-label="Elegir todos los de esta página" checked={todas} onChange={() => setElegidas(todas ? [] : filas.map(row => row.placa))} /></th>}<th>Vehículo</th><th>Situación</th><th>Último contrato</th><th className="table__money">Comparendos por pagar</th><th><span className="sr-only">Acciones</span></th></tr></thead>
              <tbody>
                {filas.map(row => (
                  <tr key={row.placa}>
                    {puede && <td className="table__check"><input type="checkbox" aria-label={`Elegir ${row.placa}`} checked={elegidas.includes(row.placa)} onChange={() => setElegidas(actual => actual.includes(row.placa) ? actual.filter(p => p !== row.placa) : [...actual, row.placa])} /></td>}
                    <td data-label="Vehículo" className="table__lead"><Link href={ficha(row.placa)} className="table__main"><strong>{row.placa}</strong></Link>{row.verificado && <span className="table__note">Verificado el {formatDay(row.verificado)}</span>}</td>
                    <td data-label="Situación">{ESTADO_ACTIVO_TEXTO[row.estado]}{row.desde && <span className="table__note">Desde el {formatPlainDay(row.desde)}</span>}{row.nota && <span className="table__note">{row.nota}</span>}</td>
                    <td data-label="Último contrato">{row.contrato ?? <span className="table__none">Sin contrato</span>}</td>
                    <td data-label="Comparendos por pagar" className="table__money">{row.pendientes ? <>{formatMoney(row.valor)}<span className="table__note">{cuenta(row.pendientes, "comparendo", "comparendos")}</span></> : <span className="table__none">Sin pendientes</span>}</td>
                    <td className="table__actions">{puede && <button className="link" type="button" onClick={() => setConciliando({ placas: [row.placa], actual: row.estado })}>Conciliar</button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </div>
      {lista.data && <Paginas total={lista.data.total} porPagina={lista.data.porPagina} pagina={f.pagina} ir={ir} />}
      {conciliando && <Conciliar placas={conciliando.placas} actual={conciliando.actual} onClose={() => setConciliando(null)} onDone={() => setElegidas([])} />}
    </>
  );
}
