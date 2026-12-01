/** Vistas del PESV: pasos, plan anual, metas, hallazgos, indicadores e infracciones por código. */
import { useState, type FormEvent } from "react";
import { APORTE_DEL_SISTEMA, ESTADO_PASO_TEXTO, FASE_TEXTO, INDICADORES, ORIGEN_HALLAZGO_TEXTO, TIPO_ACTIVIDAD_TEXTO, type EstadoPaso, type Fase } from "@shared/pesv";
import { Confirmar, Notice } from "../../components/ui";
import { cuenta, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../../lib/trpc";
import { ActualizarPaso, RegistrarMedicion, type PasoEditable } from "./Formularios";
import type { inferRouterOutputs } from "@trpc/server";
import type { AppRouter } from "../../../../server/routers";

type Tablero = inferRouterOutputs<AppRouter>["pesv"]["tablero"];
const hoy = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const CHIP: Record<EstadoPaso, string> = { pendiente: "chip--estado-vigente", en_curso: "chip--admin", cumplido: "chip--estado-retirado", no_aplica: "chip--disabled" };

function Vacio({ children }: { children: string }) {
  return <div className="table-card__empty table-card__empty--art"><img src="/ilustraciones/vacio.webp" alt="" aria-hidden="true" width={72} height={72} /><p>{children}</p></div>;
}

export function VistaPasos({ t, estado, onEstado }: { t: Tablero; estado: EstadoPaso | ""; onEstado: (e: EstadoPaso | "") => void }) {
  const puede = usePuedeGestionar();
  const [editando, setEditando] = useState<PasoEditable | null>(null);
  const cuentas = Object.fromEntries((["pendiente", "en_curso", "cumplido", "no_aplica"] as const).map(e => [e, t.pasos.filter(p => p.estado === e).length])) as Record<EstadoPaso, number>;
  return (
    <>
      <div className="quick" role="group" aria-label="Filtrar pasos por estado">
        {(["pendiente", "en_curso", "cumplido", "no_aplica"] as const).map(e => (
          <button key={e} type="button" className={`filter${e === "pendiente" ? " filter--alert" : ""}`} aria-pressed={estado === e} disabled={!cuentas[e] && estado !== e} onClick={() => onEstado(estado === e ? "" : e)}>{ESTADO_PASO_TEXTO[e]} <b>{formatNumber(cuentas[e])}</b></button>
        ))}
      </div>
      {(["planear", "hacer", "verificar", "actuar"] as Fase[]).map(fase => {
        const pasos = t.pasos.filter(p => p.fase === fase && (!estado || p.estado === estado));
        if (!pasos.length) return null;
        return (
          <section key={fase} className="panel">
            <p className="eyebrow">{FASE_TEXTO[fase]}</p>
            <h2>{cuenta(pasos.length, "paso", "pasos")}</h2>
            <ol className="pasos">
              {pasos.map(paso => (
                <li key={paso.n} className={`paso${paso.aplica ? "" : " paso--fuera"}`}>
                  <span className="paso__n" aria-hidden="true">{paso.n}</span>
                  <div className="paso__texto">
                    <strong>{paso.nombre}</strong>
                    {paso.aplica ? <span className="table__note">{paso.responsable ? `Responsable: ${paso.responsable}` : "Sin responsable"}{paso.revisado ? ` · revisado el ${formatPlainDay(paso.revisado)}` : ""}</span> : <span className="table__note">No aplica al nivel {t.nivel ? "de la organización" : "(la organización no está obligada por tamaño)"}</span>}
                    {paso.evidencia && <span className="paso__evidencia">{paso.evidencia}</span>}
                    {APORTE_DEL_SISTEMA[paso.n] && paso.aplica && <span className="paso__aporte">La plataforma aporta: {APORTE_DEL_SISTEMA[paso.n]}</span>}
                  </div>
                  <span className={`chip ${CHIP[paso.estado]}`}>{ESTADO_PASO_TEXTO[paso.estado]}</span>
                  {puede && <button className="link" type="button" onClick={() => setEditando(paso)}>Actualizar</button>}
                </li>
              ))}
            </ol>
          </section>
        );
      })}
      {editando && <ActualizarPaso anio={t.anio} paso={editando} onClose={() => setEditando(null)} />}
    </>
  );
}

export function VistaPlan({ t, soloAtrasadas, onAtrasadas }: { t: Tablero; soloAtrasadas: boolean; onAtrasadas: (v: boolean) => void }) {
  const puede = usePuedeGestionar();
  const utils = trpc.useUtils();
  const [error, setError] = useState<string | null>(null);
  const al = { onSuccess: () => utils.pesv.invalidate(), onError: (f: { message: string }) => setError(f.message) };
  const ejecutar = trpc.pesv.ejecutarActividad.useMutation(al);
  const quitar = trpc.pesv.quitar.useMutation(al);
  const h = hoy();
  const filas = t.actividades.filter(a => !soloAtrasadas || (!a.ejecutada && a.programada < h));
  return (
    <>
      <div className="quick" role="group" aria-label="Filtrar el plan">
        <button type="button" className="filter filter--alert" aria-pressed={soloAtrasadas} disabled={!t.atrasadas && !soloAtrasadas} onClick={() => onAtrasadas(!soloAtrasadas)}>Atrasadas <b>{formatNumber(t.atrasadas)}</b></button>
      </div>
      {error && <Notice tone="error">{error}</Notice>}
      <div className="table-card">
        {filas.length === 0 ? <Vacio>{soloAtrasadas ? "No hay actividades atrasadas." : "Aún no hay actividades en el plan de este año. Prográmalas con el botón de arriba."}</Vacio> : (
          <table className="table table--cards">
            <thead><tr><th>Programada</th><th>Actividad</th><th>Tipo</th><th>Estado</th><th><span className="sr-only">Acciones</span></th></tr></thead>
            <tbody>
              {filas.map(a => (
                <tr key={a.id}>
                  <td data-label="Programada">{formatPlainDay(a.programada)}</td>
                  <td data-label="Actividad" className="table__lead"><strong>{a.descripcion}</strong><span className="table__note">{[a.paso && `Paso ${a.paso}`, a.responsable].filter(Boolean).join(" · ") || "Sin responsable"}</span></td>
                  <td data-label="Tipo">{TIPO_ACTIVIDAD_TEXTO[a.tipo as keyof typeof TIPO_ACTIVIDAD_TEXTO]}</td>
                  <td data-label="Estado">{a.ejecutada ? <span className="chip chip--estado-retirado">Ejecutada el {formatPlainDay(a.ejecutada)}</span> : a.programada < h ? <span className="chip chip--riesgo-alto">Atrasada</span> : <span className="chip chip--active">Programada</span>}</td>
                  <td className="table__actions">{puede && <>
                    {a.ejecutada ? <button className="link" type="button" onClick={() => ejecutar.mutate({ id: a.id, ejecutada: null })}>Deshacer</button> : <button className="link" type="button" onClick={() => { setError(null); ejecutar.mutate({ id: a.id, ejecutada: h }); }}>Marcar ejecutada hoy</button>}
                    <Confirmar peligro className="link" pregunta="¿Quitar esta actividad del plan?" si="Sí, quitar" onConfirm={() => quitar.mutate({ que: "actividad", id: a.id })}>Quitar</Confirmar>
                  </>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </>
  );
}

export function VistaMetas({ t }: { t: Tablero }) {
  const puede = usePuedeGestionar();
  const utils = trpc.useUtils();
  const [descripcion, setDescripcion] = useState("");
  const [indicador, setIndicador] = useState("");
  const [error, setError] = useState<string | null>(null);
  const al = { onSuccess: () => utils.pesv.invalidate(), onError: (f: { message: string }) => setError(f.message) };
  const crear = trpc.pesv.crearMeta.useMutation({ ...al, onSuccess: () => { setDescripcion(""); setIndicador(""); return utils.pesv.invalidate(); } });
  const marcar = trpc.pesv.marcarMeta.useMutation(al);
  const quitar = trpc.pesv.quitar.useMutation(al);
  const submit = (event: FormEvent) => { event.preventDefault(); setError(null); crear.mutate({ anio: t.anio, descripcion, indicador: indicador ? Number(indicador) : null }); };
  return (
    <section className="panel">
      <p className="eyebrow">Paso 7</p>
      <h2>Objetivos y metas de {t.anio}</h2>
      <p className="panel__lead">Cada meta se evalúa al cierre; las alcanzadas sobre las definidas dan el indicador 4.</p>
      {error && <Notice tone="error">{error}</Notice>}
      {t.metas.length ? (
        <ul className="plain">
          {t.metas.map(m => (
            <li key={m.id}>
              <span>{m.descripcion}{m.indicador && <span className="table__note">Indicador {m.indicador}. {INDICADORES[m.indicador - 1].nombre}</span>}</span>
              <span />
              <span className="table__actions">
                {puede ? (
                  <select className="select--compacta" aria-label={`Resultado de la meta: ${m.descripcion}`} value={m.alcanzada === null ? "" : m.alcanzada ? "si" : "no"} onChange={event => marcar.mutate({ id: m.id, alcanzada: event.target.value === "" ? null : event.target.value === "si" })}>
                    <option value="">Sin evaluar</option><option value="si">Alcanzada</option><option value="no">No alcanzada</option>
                  </select>
                ) : <span className="chip chip--active">{m.alcanzada === null ? "Sin evaluar" : m.alcanzada ? "Alcanzada" : "No alcanzada"}</span>}
                {puede && <Confirmar peligro className="link" pregunta="¿Quitar esta meta?" si="Sí, quitar" onConfirm={() => quitar.mutate({ que: "meta", id: m.id })}>Quitar</Confirmar>}
              </span>
            </li>
          ))}
        </ul>
      ) : <p className="panel__lead">Aún no hay metas para este año.</p>}
      {puede && (
        <form className="meta-nueva" onSubmit={submit}>
          <label className="field"><span>Nueva meta</span><input value={descripcion} onChange={event => setDescripcion(event.target.value)} maxLength={300} required placeholder="Por ejemplo: reducir 10 % los siniestros con heridos" /></label>
          <label className="field"><span>Indicador que la mide</span><select value={indicador} onChange={event => setIndicador(event.target.value)}><option value="">Ninguno</option>{INDICADORES.map(i => <option key={i.n} value={i.n}>{i.n}. {i.nombre}</option>)}</select></label>
          <button className="button button--primary" type="submit" disabled={crear.isPending}>{crear.isPending ? "Guardando" : "Agregar meta"}</button>
        </form>
      )}
    </section>
  );
}

export function VistaHallazgos({ t, soloAbiertos, onAbiertos }: { t: Tablero; soloAbiertos: boolean; onAbiertos: (v: boolean) => void }) {
  const puede = usePuedeGestionar();
  const utils = trpc.useUtils();
  const al = { onSuccess: () => utils.pesv.invalidate() };
  const cerrar = trpc.pesv.cerrarHallazgo.useMutation(al);
  const quitar = trpc.pesv.quitar.useMutation(al);
  const h = hoy();
  const filas = t.hallazgos.filter(x => !soloAbiertos || !x.cerrado);
  return (
    <>
      <div className="quick" role="group" aria-label="Filtrar hallazgos">
        <button type="button" className="filter filter--alert" aria-pressed={soloAbiertos} disabled={!t.hallazgosAbiertos && !soloAbiertos} onClick={() => onAbiertos(!soloAbiertos)}>Abiertos <b>{formatNumber(t.hallazgosAbiertos)}</b></button>
      </div>
      <div className="table-card">
        {filas.length === 0 ? <Vacio>{soloAbiertos ? "No hay hallazgos abiertos." : "Aún no hay hallazgos registrados este año."}</Vacio> : (
          <table className="table table--cards">
            <thead><tr><th>Hallazgo</th><th>Acción</th><th>Fecha límite</th><th>Estado</th><th><span className="sr-only">Acciones</span></th></tr></thead>
            <tbody>
              {filas.map(x => (
                <tr key={x.id}>
                  <td data-label="Hallazgo" className="table__lead"><strong>{x.descripcion}</strong><span className="table__note">{ORIGEN_HALLAZGO_TEXTO[x.origen as keyof typeof ORIGEN_HALLAZGO_TEXTO]}</span></td>
                  <td data-label="Acción">{x.accion ?? <span className="table__none">Sin acción definida</span>}{x.responsable && <span className="table__note">{x.responsable}</span>}</td>
                  <td data-label="Fecha límite">{formatPlainDay(x.vence) ?? <span className="table__none">Sin fecha</span>}</td>
                  <td data-label="Estado">{x.cerrado ? <span className="chip chip--estado-retirado">Cerrado el {formatPlainDay(x.cerrado)}</span> : x.vence && x.vence < h ? <span className="chip chip--riesgo-alto">Vencido</span> : <span className="chip chip--estado-vigente">Abierto</span>}</td>
                  <td className="table__actions">{puede && <>
                    {x.cerrado ? <button className="link" type="button" onClick={() => cerrar.mutate({ id: x.id, cerrado: null })}>Reabrir</button> : <button className="link" type="button" onClick={() => cerrar.mutate({ id: x.id, cerrado: h })}>Cerrar hoy</button>}
                    <Confirmar peligro className="link" pregunta="¿Quitar este hallazgo?" si="Sí, quitar" onConfirm={() => quitar.mutate({ que: "hallazgo", id: x.id })}>Quitar</Confirmar>
                  </>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </>
  );
}

const formato = (valor: number | null, unidad: string) => (valor === null ? "Sin dato" : unidad === "%" ? `${valor.toLocaleString("es-CO")} %` : unidad === "$" ? formatMoney(valor)! : valor.toLocaleString("es-CO"));
export function VistaIndicadores({ anio }: { anio: number }) {
  const puede = usePuedeGestionar();
  const consulta = trpc.pesv.indicadores.useQuery({ anio });
  const [midiendo, setMidiendo] = useState<number | null>(null);
  if (consulta.isLoading) return <p className="panel" role="status">Cargando los indicadores</p>;
  if (consulta.error) return <p className="panel" role="alert">No fue posible calcular los indicadores. {consulta.error.message}</p>;
  return (
    <>
      <p className="admin__count">Los que calcula el sistema usan los siniestros, el kilometraje, las metas, el plan y los hallazgos registrados en la plataforma para todos los vehículos de la empresa; los de registro manual los mide la organización.</p>
      <div className="indicadores">
        {consulta.data!.indicadores.map(ind => {
          const anual = ind.valores.find(v => v.periodo === "A");
          return (
            <article key={ind.n} className={`panel indicador${ind.aplica ? "" : " indicador--fuera"}`}>
              <div className="panel__head">
                <div><p className="eyebrow">Indicador {ind.n}</p><h2>{ind.nombre}</h2></div>
                <span className={`chip ${ind.fuente === "sistema" ? "chip--active" : "chip--usuario"}`}>{ind.fuente === "sistema" ? "Lo calcula el sistema" : "Registro manual"}</span>
              </div>
              <p className="panel__lead">{ind.formula}. Frecuencia {ind.frecuencia}.{ind.aplica ? "" : " No aplica al nivel de la organización."}</p>
              {ind.fuente === "sistema" ? (
                <>
                  <dl className="facts facts--compact">
                    {ind.valores.map(v => <div key={v.periodo}><dt>{v.periodo === "A" ? `Año ${anio}` : `Trimestre ${v.periodo.slice(1)}`}</dt><dd>{formato(v.valor, ind.unidad)}</dd></div>)}
                  </dl>
                  {anual && <p className="panel__foot">{anual.detalle}</p>}
                </>
              ) : (
                <>
                  {ind.manuales.length ? <dl className="facts facts--compact">{ind.manuales.map(m => <div key={m.periodo}><dt>{m.periodo === "A" ? "Año" : m.periodo.startsWith("T") ? `Trimestre ${m.periodo.slice(1)}` : `Mes ${m.periodo.slice(1)}`}</dt><dd>{formato(m.valor, ind.unidad)}<small>{m.denominador !== null ? `${m.numerador.toLocaleString("es-CO")} de ${m.denominador.toLocaleString("es-CO")}` : ""}{m.nota ? ` · ${m.nota}` : ""}</small></dd></div>)}</dl> : <p className="panel__foot">Sin mediciones registradas.</p>}
                  {puede && ind.aplica && <p className="panel__extra"><button className="button button--ghost button--small" type="button" onClick={() => setMidiendo(ind.n)}>Registrar medición</button></p>}
                </>
              )}
            </article>
          );
        })}
      </div>
      {midiendo && <RegistrarMedicion anio={anio} indicador={midiendo} onClose={() => setMidiendo(null)} />}
    </>
  );
}

export function VistaInfracciones({ anio }: { anio: number }) {
  const consulta = trpc.pesv.infracciones.useQuery({ anio });
  const filas = consulta.data ?? [];
  const total = filas.reduce((s, f) => s + f.n, 0);
  return (
    <section className="panel">
      <p className="eyebrow">Paso 20, literal k</p>
      <h2>Infracciones de {anio} por código</h2>
      <p className="panel__lead">Lo que pide el reporte anual: el número de infracciones por tipo o código de la flota de la organización. «Con conductor» cuenta las que se atribuyen a un conductor por su asignación de ese día.</p>
      <div className="table-card table-card--inner">
        {consulta.isLoading ? <p className="table-card__empty" role="status">Cargando</p> : filas.length === 0 ? <Vacio>Sin comparendos registrados en el año.</Vacio> : (
          <table className="table table--cards">
            <thead><tr><th>Código</th><th>Infracción</th><th className="table__money">Cantidad</th><th className="table__money">Con conductor</th><th className="table__money">Valor</th></tr></thead>
            <tbody>
              {filas.map(f => (
                <tr key={f.codigo}>
                  <td data-label="Código" className="table__lead"><strong>{f.codigo}</strong></td>
                  <td data-label="Infracción">{f.descripcion ?? <span className="table__none">Sin descripción</span>}</td>
                  <td data-label="Cantidad" className="table__money">{formatNumber(f.n)}</td>
                  <td data-label="Con conductor" className="table__money">{formatNumber(f.conConductor)}</td>
                  <td data-label="Valor" className="table__money">{formatMoney(f.valor)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      {total > 0 && <p className="panel__foot">{cuenta(total, "infracción", "infracciones")} en {cuenta(filas.length, "código", "códigos")}.</p>}
    </section>
  );
}
