import { useEffect, useMemo, useState, type CSSProperties, type ReactNode } from "react";
import { oraciones } from "@shared/textos";
import { formatDate, formatMoney, formatNumber, formatPlainDay, conPunto } from "../lib/trpc";

type Documento = { vence: string | null; estado: "vigente" | "por_vencer" | "vencido" | "sin_dato"; texto: string };
type Portal = {
  empresa: string; referencia: string; vence: string; al: string; recortado: boolean;
  vehiculos: { placa: string; desde: string; hasta: string | null }[];
  comparendos: { numero: string; placa: string | null; fecha: string | null; codigo: string | null; descripcion: string | null; secretaria: string | null; situacion: string; pendiente: boolean; valor: number; recobro: string }[];
  carpeta: {
    documentos: { placa: string; vehiculo: string | null; verificado: string | null; soat: Documento; rtm: Documento; odometro: { kilometraje: number; leido: string } | null }[];
    impuestos: { placa: string; vigencia: number; departamento: string | null; estado: string; texto: string; valor: number | null; pagado: string | null }[];
    siniestros: { placa: string; ocurrido: string; municipio: string | null; tipo: string; texto: string; heridos: number; fallecidos: number; laboral: boolean | null; reclamo: string }[];
    mantenimientos: { placa: string; fecha: string; kilometraje: number | null; tipo: string; descripcion: string | null; taller: string | null }[];
    infracciones: { anio: number; codigo: string; descripcion: string | null; n: number; valor: number }[];
  };
  resumen: { total: number; pendientes: number; valorPendiente: number; documentosVencidos: number; documentosSinDato: number; impuestoPendiente: number; siniestros: number };
};

const VISTAS = [
  { clave: "comparendos", titulo: "Comparendos" },
  { clave: "documentos", titulo: "Documentos" },
  { clave: "infracciones", titulo: "Infracciones por código" },
  { clave: "impuesto", titulo: "Impuesto" },
  { clave: "siniestros", titulo: "Siniestros" },
  { clave: "mantenimiento", titulo: "Mantenimiento" },
] as const;
type Vista = (typeof VISTAS)[number]["clave"];
const TONO_DOCUMENTO = { vigente: "chip--riesgo-bajo", por_vencer: "chip--riesgo-medio", vencido: "chip--riesgo-alto", sin_dato: "chip--siniestro-otro" } as const;

function Vacio({ children }: { children: ReactNode }) {
  return <p className="table-card__empty table-card__empty--art"><img src="/ilustraciones/vacio.webp" alt="" aria-hidden="true" width={72} height={72} />{children}</p>;
}

/**
 * Lo que ve el cliente de la empresa con el enlace que ella le compartió: los comparendos atribuidos a su contrato y la
 * carpeta del vehículo para su Plan Estratégico de Seguridad Vial, en solo lectura. No pide ingreso y no muestra nada
 * de la empresa fuera de ese contrato.
 */
export function PortalLocatario({ token }: { token: string }) {
  const [estado, setEstado] = useState<{ data?: Portal; error?: string }>({});
  const [vista, setVista] = useState<Vista>("comparendos");
  const [anio, setAnio] = useState<number | null>(null);
  useEffect(() => {
    let vivo = true;
    fetch(`/api/locatario/${encodeURIComponent(token)}`, { credentials: "omit" })
      .then(async res => { const body = await res.json().catch(() => ({})); if (!vivo) return; setEstado(res.ok ? { data: body as Portal } : { error: (body as { error?: string }).error ?? "No fue posible cargar la información." }); })
      .catch(() => { if (vivo) setEstado({ error: "No fue posible conectar con la plataforma. Intenta de nuevo en unos minutos." }); });
    return () => { vivo = false; };
  }, [token]);
  const { data, error } = estado;
  const anios = useMemo(() => {
    const actual = new Date().getFullYear();
    return [...new Set([actual, actual - 1, ...(data?.carpeta.infracciones.map(row => row.anio) ?? [])])].sort((a, b) => b - a);
  }, [data]);
  // Por defecto, el año anterior: es el que se reporta en el reporte anual del PESV.
  const elegido = anio ?? new Date().getFullYear() - 1;
  const delAnio = data?.carpeta.infracciones.filter(row => row.anio === elegido) ?? [];

  const cifra = (clave: Vista, ilustracion: string, etiqueta: string, valor: number, nota: string, tono = "") => (
    <button type="button" className={`kpi kpi--tab kpi--art${tono}${vista === clave ? " is-on" : ""}`} aria-pressed={vista === clave} onClick={() => setVista(clave)}>
      <img className="kpi__art" src={`/ilustraciones/${ilustracion}.webp`} alt="" aria-hidden="true" width={44} height={44} />
      <span className="kpi__label">{etiqueta}</span><strong className="kpi__value">{formatNumber(valor)}</strong><span className="kpi__note">{nota}</span>
    </button>
  );

  return (
    <div className="portal">
      <header className="portal__top">
        <img className="logo--claro" src="/flit-logo.svg" alt="FLIT" width={96} height={36} />
        <img className="logo--oscuro" src="/flit-logo-blanco.svg" alt="FLIT" width={96} height={36} />
        <span>Tu contrato y la carpeta del vehículo</span>
      </header>
      <main className="portal__main">
        {!data && !error && <p className="table-card__empty" role="status">Cargando</p>}
        {error && (
          <section className="panel" role="alert">
            <h1>No se pudo abrir</h1>
            <p className="panel__lead">{error}</p>
          </section>
        )}
        {data && (
          <>
            <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/ficha-vehiculo.webp)" } as CSSProperties}>
              <div>
                <p className="eyebrow">{data.empresa}</p>
                <h1>Contrato {data.referencia}</h1>
              </div>
              <div className="admin__actions">
                <a className="button button--primary" href={`/api/locatario/${encodeURIComponent(token)}/carpeta/${elegido}.pdf`} target="_blank" rel="noopener">Carpeta PESV en PDF</a>
              </div>
              <p className="admin__count">Información al {formatDate(data.al)} · Enlace válido hasta el {conPunto(formatDate(data.vence) ?? "")} Sirve como evidencia de tu Plan Estratégico de Seguridad Vial: documentos, mantenimiento e infracciones por código para el reporte anual.</p>
            </div>

            <div className="kpis">
              {cifra("comparendos", "comparendos", "Comparendos pendientes", data.resumen.pendientes, data.resumen.pendientes ? `${formatMoney(data.resumen.valorPendiente)} por pagar hoy` : "Ninguno pendiente", data.resumen.pendientes ? " kpi--run" : " kpi--ok")}
              {cifra("documentos", "ficha-vehiculo", "Documentos vencidos", data.resumen.documentosVencidos, data.resumen.documentosVencidos ? "Seguro obligatorio o revisión" : data.resumen.documentosSinDato ? "Hay vehículos sin dato del registro todavía" : "Seguro y revisión al día", data.resumen.documentosVencidos ? " kpi--run" : data.resumen.documentosSinDato ? "" : " kpi--ok")}
              {cifra("impuesto", "impuestos", "Impuesto pendiente", data.resumen.impuestoPendiente, data.resumen.impuestoPendiente ? "Vigencias en mora o en cobro" : "Sin vigencias pendientes")}
              {cifra("siniestros", "siniestros", "Siniestros declarados", data.resumen.siniestros, "Durante este contrato")}
            </div>

            <section className="panel">
              <p className="eyebrow">Vigencia</p>
              <h2>{data.vehiculos.length === 1 ? "Vehículo del contrato" : `${formatNumber(data.vehiculos.length)} vehículos del contrato`}</h2>
              <ul className="portal__vehiculos">
                {data.vehiculos.map(item => <li key={`${item.placa}-${item.desde}`}><strong className="mono">{item.placa}</strong><span>Desde el {formatPlainDay(item.desde)}{item.hasta ? ` hasta el ${formatPlainDay(item.hasta)}` : ", sin fecha de fin"}</span></li>)}
              </ul>
            </section>

            <nav className="tabs tabs--portal" aria-label="Partes de la carpeta">
              {VISTAS.map(item => <button key={item.clave} type="button" className="tabs__item" aria-current={vista === item.clave ? "page" : undefined} onClick={() => setVista(item.clave)}>{item.titulo}</button>)}
            </nav>

            {vista === "comparendos" && (
              <>
                <div className="table-card">
                  {data.comparendos.length === 0 ? <Vacio>No hay comparendos atribuidos a este contrato.</Vacio> : (
                    <table className="table table--cards">
                      <thead><tr><th>Comparendo</th><th>Infracción</th><th>Secretaría</th><th>Situación</th><th className="table__money">Valor</th><th>Cobro</th></tr></thead>
                      <tbody>
                        {data.comparendos.map(item => (
                          <tr key={item.numero}>
                            <td data-label="Comparendo" className="table__lead"><strong className="mono">{item.numero}</strong>{item.placa && <span>Placa {item.placa}</span>}</td>
                            <td data-label="Infracción">{item.codigo ?? "Sin código"}<span className="table__note">{item.fecha ? formatPlainDay(item.fecha) : "Sin fecha conocida"}{item.descripcion ? `. ${oraciones(item.descripcion)}` : ""}</span></td>
                            <td data-label="Secretaría">{item.secretaria ?? <span className="table__none">Sin dato</span>}</td>
                            <td data-label="Situación">{item.situacion}</td>
                            <td data-label="Valor" className="table__money">{formatMoney(item.valor)}</td>
                            <td data-label="Cobro">{item.recobro}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  )}
                </div>
                {data.recortado && <p className="panel__foot">Se muestran los primeros 1.000 comparendos. Pídele a la empresa el listado completo.</p>}
              </>
            )}

            {vista === "documentos" && (
              <div className="table-card">
                {data.carpeta.documentos.length === 0 ? <Vacio>Todavía no hay datos de los vehículos de este contrato.</Vacio> : (
                  <table className="table table--cards">
                    <thead><tr><th>Placa</th><th>Seguro obligatorio</th><th>Revisión técnico-mecánica</th><th>Último kilometraje</th></tr></thead>
                    <tbody>
                      {data.carpeta.documentos.map(item => (
                        <tr key={item.placa}>
                          <td data-label="Placa" className="table__lead"><strong className="mono">{item.placa}</strong>{item.vehiculo && <span>{item.vehiculo}</span>}</td>
                          {([["Seguro obligatorio", item.soat], ["Revisión técnico-mecánica", item.rtm]] as const).map(([rotulo, doc]) => (
                            <td key={rotulo} data-label={rotulo}><span className={`chip ${TONO_DOCUMENTO[doc.estado]}`}>{doc.texto}</span>{doc.vence && <span className="table__note">Vence el {formatPlainDay(doc.vence)}</span>}</td>
                          ))}
                          <td data-label="Último kilometraje">{item.odometro ? <>{formatNumber(item.odometro.kilometraje)} km<span className="table__note">Leído el {formatPlainDay(item.odometro.leido)}</span></> : <span className="table__none">Sin lectura</span>}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            )}

            {vista === "infracciones" && (
              <section className="panel">
                <div className="panel__head-row">
                  <div>
                    <p className="eyebrow">Paso 20, literal k</p>
                    <h2>Infracciones por código de {elegido}</h2>
                  </div>
                  <label className="filters__select">Año
                    <select value={elegido} onChange={event => setAnio(Number(event.target.value))}>{anios.map(a => <option key={a} value={a}>{a}</option>)}</select>
                  </label>
                </div>
                <p className="panel__lead">Los comparendos de los vehículos de este contrato, agrupados por código de infracción, como los pide el reporte anual del PESV (Resolución 40595 de 2022). El PDF de la carpeta trae esta misma tabla para el año elegido.</p>
                {delAnio.length === 0 ? <Vacio>Sin comparendos de {elegido} atribuidos a este contrato.</Vacio> : (
                  <table className="table table--cards">
                    <thead><tr><th>Código</th><th>Infracción</th><th className="table__money">Cantidad</th><th className="table__money">Valor</th></tr></thead>
                    <tbody>
                      {delAnio.map(row => (
                        <tr key={row.codigo}>
                          <td data-label="Código" className="table__lead"><strong className="mono">{row.codigo}</strong></td>
                          <td data-label="Infracción">{row.descripcion ?? <span className="table__none">Sin descripción</span>}</td>
                          <td data-label="Cantidad" className="table__money">{formatNumber(row.n)}</td>
                          <td data-label="Valor" className="table__money">{formatMoney(row.valor)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
                {delAnio.length > 0 && <p className="panel__foot">Total de {elegido}: {formatNumber(delAnio.reduce((s, r) => s + r.n, 0))} infracciones por {formatMoney(delAnio.reduce((s, r) => s + r.valor, 0))}.</p>}
              </section>
            )}

            {vista === "impuesto" && (
              <div className="table-card">
                {data.carpeta.impuestos.length === 0 ? <Vacio>Sin vigencias de impuesto registradas para el periodo del contrato.</Vacio> : (
                  <table className="table table--cards">
                    <thead><tr><th>Placa</th><th>Vigencia</th><th>Departamento</th><th>Estado</th><th className="table__money">Valor</th></tr></thead>
                    <tbody>
                      {data.carpeta.impuestos.map(row => (
                        <tr key={`${row.placa}-${row.vigencia}`}>
                          <td data-label="Placa" className="table__lead"><strong className="mono">{row.placa}</strong></td>
                          <td data-label="Vigencia">{row.vigencia}</td>
                          <td data-label="Departamento">{row.departamento ?? <span className="table__none">Sin dato</span>}</td>
                          <td data-label="Estado"><span className={`chip ${row.estado === "al_dia" ? "chip--riesgo-bajo" : row.estado === "en_cobro" ? "chip--riesgo-alto" : "chip--riesgo-medio"}`}>{row.texto}</span>{row.pagado && <span className="table__note">Pagado el {formatPlainDay(row.pagado)}</span>}</td>
                          <td data-label="Valor" className="table__money">{row.valor === null ? <span className="table__none">Sin dato</span> : formatMoney(row.valor)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            )}

            {vista === "siniestros" && (
              <div className="table-card">
                {data.carpeta.siniestros.length === 0 ? <Vacio>Sin siniestros declarados durante este contrato.</Vacio> : (
                  <table className="table table--cards">
                    <thead><tr><th>Fecha</th><th>Tipo</th><th>Municipio</th><th className="table__money">Heridos</th><th className="table__money">Fallecidos</th><th>Reclamación</th></tr></thead>
                    <tbody>
                      {data.carpeta.siniestros.map((row, i) => (
                        <tr key={`${row.placa}-${row.ocurrido}-${i}`}>
                          <td data-label="Fecha" className="table__lead"><strong>{formatPlainDay(row.ocurrido)}</strong><span>Placa {row.placa}</span></td>
                          <td data-label="Tipo"><span className={`chip chip--siniestro-${row.tipo}`}>{row.texto}</span>{row.laboral !== null && <span className="table__note">{row.laboral ? "En desplazamiento laboral" : "Fuera de la labor"}</span>}</td>
                          <td data-label="Municipio">{row.municipio ?? <span className="table__none">Sin dato</span>}</td>
                          <td data-label="Heridos" className="table__money">{formatNumber(row.heridos)}</td>
                          <td data-label="Fallecidos" className="table__money">{formatNumber(row.fallecidos)}</td>
                          <td data-label="Reclamación">{row.reclamo}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            )}

            {vista === "mantenimiento" && (
              <div className="table-card">
                {data.carpeta.mantenimientos.length === 0 ? <Vacio>Sin mantenimientos registrados durante este contrato.</Vacio> : (
                  <table className="table table--cards">
                    <thead><tr><th>Fecha</th><th>Tipo</th><th className="table__money">Kilometraje</th><th>Trabajo</th><th>Taller</th></tr></thead>
                    <tbody>
                      {data.carpeta.mantenimientos.map((row, i) => (
                        <tr key={`${row.placa}-${row.fecha}-${i}`}>
                          <td data-label="Fecha" className="table__lead"><strong>{formatPlainDay(row.fecha)}</strong><span>Placa {row.placa}</span></td>
                          <td data-label="Tipo">{row.tipo}</td>
                          <td data-label="Kilometraje" className="table__money">{row.kilometraje === null ? <span className="table__none">Sin dato</span> : `${formatNumber(row.kilometraje)} km`}</td>
                          <td data-label="Trabajo">{row.descripcion ?? <span className="table__none">Sin descripción</span>}</td>
                          <td data-label="Taller">{row.taller ?? <span className="table__none">Sin dato</span>}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            )}

            <p className="panel__foot">Esta página es de solo lectura y la comparte {data.empresa} con su cliente. Muestra solo lo ocurrido mientras los vehículos estuvieron bajo este contrato. Para aclarar un cobro o un dato, comunícate con la empresa.</p>
          </>
        )}
      </main>
    </div>
  );
}
