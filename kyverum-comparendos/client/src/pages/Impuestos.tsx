import { Fragment, useState, type CSSProperties, type FormEvent } from "react";
import { Search } from "lucide-react";
import { useLocation, useSearch } from "wouter";
import { ESTADO_IMPUESTO, impuestosDeTabla, type FilaImpuesto } from "@shared/impuestos";
import { Modal, Notice } from "../components/ui";
import { tablaDeArchivo } from "../lib/tablaDeArchivo";
import { cuenta, formatDate, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";

type Ver = "todos" | "deben" | "coactivo" | "al_dia" | "sin_info" | "publicos";
const VERES: Ver[] = ["todos", "deben", "coactivo", "al_dia", "sin_info", "publicos"];

const TILDES: Record<string, string> = {
  BOGOTA: "Bogotá", BOLIVAR: "Bolívar", ATLANTICO: "Atlántico", CORDOBA: "Córdoba", NARINO: "Nariño", BOYACA: "Boyacá", CAQUETA: "Caquetá",
  CHOCO: "Chocó", GUAINIA: "Guainía", QUINDIO: "Quindío", VAUPES: "Vaupés", ANDRES: "Andrés",
};
/** «BOGOTA D.C.» → «Bogotá D.C.»; «NORTE DE SANTANDER» → «Norte de Santander». */
export function nombreDepartamento(raw: string | null | undefined): string {
  if (!raw) return "Sin dato";
  return raw.split(/\s+/).map((palabra, i) => {
    const limpia = palabra.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase();
    if (/^[A-Z]\.[A-Z]\.?$/.test(limpia)) return limpia.endsWith(".") ? limpia : `${limpia}.`;
    if (i > 0 && ["DE", "DEL", "Y", "LA"].includes(limpia)) return limpia.toLowerCase();
    return TILDES[limpia] ?? limpia.charAt(0) + limpia.slice(1).toLowerCase();
  }).join(" ");
}

/** Carga las vigencias del impuesto desde un archivo de la empresa. Sirve para cualquier departamento. */
function CargarImpuestos({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [leido, setLeido] = useState<ReturnType<typeof impuestosDeTabla> | null>(null);
  const [pendiente, setPendiente] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const cargar = trpc.impuestos.cargar.useMutation();
  const leer = async (file: File | undefined) => {
    if (!file) return;
    setNotice(null); setLeido(null);
    try {
      const resultado = impuestosDeTabla(await tablaDeArchivo(file));
      if (!resultado.conTitulos || !resultado.columnas.vigencia) throw new Error("El archivo debe tener una fila de títulos con la placa y la vigencia (el año). Por ejemplo «Placa» y «Vigencia».");
      if (resultado.filas.length === 0) throw new Error("No se encontraron filas con placa y año de vigencia.");
      setLeido(resultado);
    } catch (failure) { setNotice({ tone: "error", text: (failure as Error).message }); }
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!leido) return;
    setNotice(null); setPendiente(true);
    let cargadas = 0, ajenas = 0;
    try {
      for (let i = 0; i < leido.filas.length; i += 2000) {
        const result = await cargar.mutateAsync({ filas: leido.filas.slice(i, i + 2000) as FilaImpuesto[] });
        cargadas += result.cargadas; ajenas += result.ajenas;
      }
      await utils.impuestos.invalidate();
      setLeido(null);
      setNotice({ tone: "ok", text: `Se cargaron ${cuenta(cargadas, "vigencia", "vigencias")}.${ajenas ? ` ${formatNumber(ajenas)} no ${ajenas === 1 ? "corresponde" : "corresponden"} a un vehículo de la flota y no se ${ajenas === 1 ? "cargó" : "cargaron"}.` : ""}` });
    } catch (failure) {
      await utils.impuestos.invalidate();
      setNotice({ tone: "error", text: (failure as Error).message });
    } finally { setPendiente(false); }
  };
  const abiertos = leido?.filas.filter(item => item.estado !== "al_dia").length ?? 0;
  return (
    <Modal title="Cargar estado de cuenta del impuesto" lead="Sube un archivo de Excel o CSV con la placa y, por cada año de vigencia, el valor, el estado y la fecha de vencimiento. Solo se cargan las placas de la flota." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void leer(event.target.files?.[0])} />
          <small>El archivo se lee en tu equipo. A la plataforma solo viajan la placa, el año, el valor y las fechas.</small>
        </label>
        {leido && (
          <dl className="facts">
            <div><dt>Vigencias en el archivo</dt><dd>{formatNumber(leido.filas.length)}<small>{abiertos ? `${formatNumber(abiertos)} con saldo` : "Todas al día"}</small></dd></div>
            <div><dt>Valor</dt><dd>{leido.columnas.valor ?? "Sin columna"}<small>{leido.columnas.vence ? `Vence: ${leido.columnas.vence}` : "Sin fecha de vencimiento"}</small></dd></div>
            {leido.incompletas > 0 && <div><dt>Filas incompletas</dt><dd>{formatNumber(leido.incompletas)}<small>Sin placa válida o sin año</small></dd></div>}
          </dl>
        )}
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={pendiente || !leido}>{pendiente ? "Cargando" : "Cargar"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Todas las vigencias de una placa: estado, pago, avalúo y saldo. */
function Vigencias({ placa }: { placa: string }) {
  const lista = trpc.impuestos.vigencias.useQuery({ placa });
  if (!lista.data) return <p className="table__none" role="status">Cargando vigencias</p>;
  if (lista.data.length === 0) return <p className="table__none">Sin vigencias registradas.</p>;
  const conProceso = lista.data.some(item => item.proceso);
  return (
    <table className="table table--cards imp-vigencias">
      <thead>
        <tr><th>Vigencia</th><th>Estado</th><th>Pagado el</th><th className="table__money">Valor pagado</th><th className="table__money">Avalúo</th><th className="table__money">Saldo</th><th>Formulario de pago</th>{conProceso && <th>Proceso fiscal</th>}</tr>
      </thead>
      <tbody>
        {lista.data.map(item => (
          <tr key={item.vigencia}>
            <td data-label="Vigencia"><strong>{item.vigencia}</strong></td>
            <td data-label="Estado"><span className={`chip chip--imp-${item.estado}`}>{ESTADO_IMPUESTO[item.estado]}</span></td>
            <td data-label="Pagado el">{item.fechaPago ? formatPlainDay(item.fechaPago) : <span className="table__none">{item.estado === "al_dia" ? "Sin fecha de pago" : "Sin pago"}</span>}</td>
            <td data-label="Valor pagado" className="table__money">{formatMoney(item.valorPagado) ?? <span className="table__none">Sin dato</span>}</td>
            <td data-label="Avalúo" className="table__money">{formatMoney(item.avaluo) ?? <span className="table__none">Sin dato</span>}</td>
            <td data-label="Saldo" className="table__money">{item.estado === "al_dia" ? formatMoney(0) : formatMoney(item.saldo) ?? <span className="table__none">Por confirmar</span>}</td>
            <td data-label="Formulario de pago" className="mono">{item.formulario ?? <span className="table__none">Sin dato</span>}</td>
            {conProceso && <td data-label="Proceso fiscal">{item.proceso ?? <span className="table__none">Ninguno</span>}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export function Impuestos() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const ver: Ver = VERES.find(item => item === search.get("ver")) ?? "todos";
  const departamento = search.get("departamento") ?? "";
  const [q, setQ] = useState("");
  const [pagina, setPagina] = useState(1);
  const [abierto, setAbierto] = useState<string | null>(null);
  const [cargando, setCargando] = useState(false);
  const puede = usePuedeGestionar();
  const utils = trpc.useUtils();
  const actualizando = useEnCurso((v: { placa: string }) => v.placa);
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const actualizar = trpc.impuestos.consultar.useMutation({
    onMutate: actualizando.empezar,
    onSuccess: async result => {
      await utils.impuestos.invalidate();
      setAviso({ tone: "ok", text: result.resultado === "sin_registro"
        ? `${result.placa}: no hay impuesto registrado a nombre de la empresa en ${nombreDepartamento(result.departamento)}.`
        : `${result.placa} actualizado: ${cuenta(result.vigencias, "vigencia", "vigencias")}${result.debe ? `, ${cuenta(result.debe, "pendiente", "pendientes")}` : ", al día"}.` });
      setAbierto(result.placa);
    },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
    onSettled: actualizando.terminar,
  });
  const resumen = trpc.impuestos.resumen.useQuery({ departamento });
  const lista = trpc.impuestos.lista.useQuery({ ver, q, departamento, pagina }, { placeholderData: previous => previous });
  const ir = (cambios: { ver?: Ver; departamento?: string }) => {
    setPagina(1); setAbierto(null);
    const v = cambios.ver ?? ver, d = cambios.departamento ?? departamento;
    const params = new URLSearchParams({ ...(v !== "todos" ? { ver: v } : {}), ...(d ? { departamento: d } : {}) });
    navigate(params.size ? `/impuestos?${params}` : "/impuestos");
  };
  const r = resumen.data;
  const tarjetas: { clave: Ver; titulo: string; cifra: string; nota: string }[] = r ? [
    { clave: "deben", titulo: "Con impuesto pendiente", cifra: formatNumber(r.deben), nota: r.deben === 0 ? "Ningún vehículo debe" : r.deuda > 0 ? `${formatMoney(r.deuda)} por pagar${r.debenSinValor ? `; ${formatNumber(r.debenSinValor)} sin valor confirmado` : ""}` : "Valor por confirmar" },
    { clave: "coactivo", titulo: "En cobro coactivo", cifra: formatNumber(r.coactivo), nota: r.coactivo ? "Con proceso fiscal abierto" : "Ninguno en cobro" },
    { clave: "al_dia", titulo: "Al día", cifra: formatNumber(r.alDia), nota: r.pagaronAnio ? `${formatMoney(r.pagadoAnio)} pagados en ${r.anio}` : r.alDia ? "Sin deuda pendiente" : "Ninguno con la información completa" },
    { clave: "sin_info", titulo: "Sin información", cifra: formatNumber(r.sinInfo), nota: "Vehículos particulares sin estado de cuenta" },
  ] : [];
  const pages = lista.data ? Math.max(1, Math.ceil(lista.data.total / lista.data.porPagina)) : 1;
  const columnas = departamento ? 6 : 7;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/impuestos.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Flota</p>
          <h1>Impuesto vehicular</h1>
        </div>
        <div className="admin__actions">
          {puede && <button className="button button--primary" type="button" onClick={() => setCargando(true)}>Cargar estado de cuenta</button>}
        </div>
        <p className="admin__count">Lo pagado, lo pendiente y lo que está en cobro del impuesto de cada vehículo, en el departamento donde está matriculado.</p>
      </div>

      <div className="kpis" role="tablist" aria-label="Situación del impuesto">
        {r ? tarjetas.map(item => (
          <button key={item.clave} type="button" role="tab" aria-selected={ver === item.clave} className={`kpi kpi--tab${ver === item.clave ? " is-on" : ""}`} onClick={() => ir({ ver: ver === item.clave ? "todos" : item.clave })}>
            <span className="kpi__label">{item.titulo}</span>
            <strong className="kpi__value">{item.cifra}</strong>
            <span className="kpi__note">{item.nota}</span>
          </button>
        )) : <p className="table-card__empty" role="status">Cargando</p>}
      </div>

      {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}

      <div className="filters">
          <label className="toolbar__search">
            <Search size={18} aria-hidden="true" />
            <input type="search" value={q} onChange={event => { setQ(event.target.value); setPagina(1); }} placeholder="Placa" aria-label="Buscar por placa" maxLength={10} />
          </label>
          <label className="filters__select">
            <span>Departamento</span>
            <select value={departamento} onChange={event => ir({ departamento: event.target.value })}>
              <option value="">Todos</option>
              {r?.departamentos.map(item => <option key={item.departamento} value={item.departamento}>{nombreDepartamento(item.departamento)} ({formatNumber(item.vehiculos)})</option>)}
            </select>
          </label>
          {r && r.publicos > 0 && (
            <button className="link" type="button" onClick={() => ir({ ver: ver === "publicos" ? "todos" : "publicos" })}>
              {ver === "publicos" ? "Ver los particulares" : `${cuenta(r.publicos, "vehículo de servicio público", "vehículos de servicio público")}: no pagan este impuesto`}
            </button>
          )}
          {(ver !== "todos" || departamento) && <button className="link" type="button" onClick={() => { setQ(""); navigate("/impuestos"); }}>Quitar filtros</button>}
        </div>

      <div className="table-card" role="tabpanel">
        {!lista.data ? (
          <p className="table-card__empty" role="status">Cargando vehículos</p>
        ) : lista.data.filas.length === 0 ? (
          <p className="table-card__empty">{r && r.departamentos.length === 0 ? "Todavía no se conoce el departamento de matrícula de los vehículos de la flota." : "Ningún vehículo coincide con este filtro."}</p>
        ) : (
          <table className="table table--cards">
            <thead>
              <tr>
                <th>Placa</th>{!departamento && <th>Departamento</th>}<th>Situación</th><th>Último pago</th><th className="table__money">Avalúo</th><th>Actualizado</th><th><span className="imp-oculto">Acciones</span></th>
              </tr>
            </thead>
            <tbody>
              {lista.data.filas.map(item => {
                const situacion = item.publico ? { clase: "publico", texto: "Servicio público: no aplica" }
                  : item.coactivo ? { clase: "en_cobro", texto: item.deuda > 0 ? `Cobro coactivo · ${formatMoney(item.deuda)}` : "Cobro coactivo" }
                  : item.pendientes > 0 ? { clase: "en_mora", texto: item.deuda > 0 ? `Debe ${formatMoney(item.deuda)}` : cuenta(item.pendientes, "vigencia pendiente", "vigencias pendientes") }
                  : item.vigencias > 0 ? { clase: "al_dia", texto: "Al día" }
                  : item.sinRegistro ? { clase: "sin", texto: "Sin impuesto a nombre de la empresa" }
                  : { clase: "sin", texto: "Sin información" };
                return (
                  <Fragment key={item.placa}>
                    <tr>
                      <td data-label="Placa" className="table__lead"><strong className="mono">{item.placa}</strong></td>
                      {!departamento && <td data-label="Departamento">{nombreDepartamento(item.departamento)}</td>}
                      <td data-label="Situación"><span className={`chip chip--imp-${situacion.clase}`}>{situacion.texto}</span>{item.fallo && <span className="table__note table__note--alert">No se pudo actualizar la última vez</span>}</td>
                      <td data-label="Último pago">{item.ultimoPago ? <>{item.ultimoPago.valor !== null ? formatMoney(item.ultimoPago.valor) : "Pagado"}<span className="table__note">Vigencia {item.ultimoPago.vigencia}{item.ultimoPago.fecha ? `, el ${formatPlainDay(item.ultimoPago.fecha)}` : ""}</span></> : <span className="table__none">Sin pago registrado</span>}</td>
                      <td data-label="Avalúo" className="table__money">{formatMoney(item.avaluo) ?? <span className="table__none">Sin dato</span>}</td>
                      <td data-label="Actualizado">{item.actualizado ? formatDate(item.actualizado) : <span className="table__none">Nunca</span>}</td>
                      <td data-label="Acciones" className="imp-acciones">
                        {item.vigencias > 0 && <button className="button button--ghost button--small" type="button" aria-expanded={abierto === item.placa} onClick={() => setAbierto(abierto === item.placa ? null : item.placa)}>{abierto === item.placa ? "Ocultar" : "Ver vigencias"}</button>}
                        {puede && item.actualizable && <button className="button button--ghost button--small" type="button" disabled={actualizando.esta(item.placa)} onClick={() => { setAviso(null); actualizar.mutate({ placa: item.placa }); }}>{actualizando.esta(item.placa) ? "Actualizando" : "Actualizar"}</button>}
                      </td>
                    </tr>
                    {abierto === item.placa && (
                      <tr className="imp-detalle"><td colSpan={columnas}><Vigencias placa={item.placa} /></td></tr>
                    )}
                  </Fragment>
                );
              })}
            </tbody>
          </table>
        )}
      </div>
      {pages > 1 && (
        <nav className="pager" aria-label="Páginas de impuestos">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => setPagina(pagina - 1)}>Anterior</button>
          <span>Página {pagina} de {formatNumber(pages)}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => setPagina(pagina + 1)}>Siguiente</button>
        </nav>
      )}
      {cargando && <CargarImpuestos onClose={() => setCargando(false)} />}
    </section>
  );
}
