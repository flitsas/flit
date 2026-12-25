/**
 * Plan Estratégico de Seguridad Vial: nivel de la organización, avance de los 24 pasos, plan anual, metas,
 * indicadores, hallazgos e infracciones por código, con el borrador del reporte anual en PDF.
 */
import { useState, type CSSProperties } from "react";
import { useLocation, useSearch } from "wouter";
import { NIVEL_PESV_TEXTO, type EstadoPaso } from "@shared/pesv";
import { descarga, formatNumber, trpc, usePuedeGestionar } from "../lib/trpc";
import { Configurar, ProgramarActividad, RegistrarHallazgo } from "./pesv/Formularios";
import { VistaHallazgos, VistaIndicadores, VistaInfracciones, VistaMetas, VistaPasos, VistaPlan } from "./pesv/Vistas";

type Vista = "pasos" | "plan" | "metas" | "indicadores" | "hallazgos" | "infracciones";
const VISTAS: { clave: Vista; titulo: string }[] = [
  { clave: "pasos", titulo: "Los 24 pasos" }, { clave: "plan", titulo: "Plan anual" }, { clave: "metas", titulo: "Metas" },
  { clave: "indicadores", titulo: "Indicadores" }, { clave: "hallazgos", titulo: "Hallazgos y mejora" }, { clave: "infracciones", titulo: "Infracciones por código" },
];
const ANIO = Number(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date()).slice(0, 4));

export function Pesv() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const puede = usePuedeGestionar();
  const vista: Vista = VISTAS.find(item => item.clave === search.get("vista"))?.clave ?? "pasos";
  const anio = Math.min(ANIO + 1, Math.max(2022, Number(search.get("anio")) || ANIO));
  const estado = (["pendiente", "en_curso", "cumplido", "no_aplica"] as const).find(item => item === search.get("estado")) ?? "";
  const filtro = search.get("filtro") === "1";
  const [abierto, setAbierto] = useState<"config" | "actividad" | "hallazgo" | null>(null);
  const tablero = trpc.pesv.tablero.useQuery({ anio });
  const ir = (cambios: Record<string, string>, limpiar = false) => {
    const next = limpiar ? new URLSearchParams({ anio: String(anio) }) : new URLSearchParams(search);
    for (const [clave, valor] of Object.entries(cambios)) { if (valor) next.set(clave, valor); else next.delete(clave); }
    navigate(`/pesv?${next}`, { replace: true });
  };
  const t = tablero.data;
  const metrica = (ilustracion: string, etiqueta: string, valor: string, nota: string, activa: boolean, alIr: (() => void) | null, tono = "") => {
    const contenido = <><img className="kpi__art" src={`/ilustraciones/${ilustracion}.webp`} alt="" aria-hidden="true" width={44} height={44} /><span className="kpi__label">{etiqueta}</span><strong className="kpi__value">{valor}</strong><span className="kpi__note">{nota}</span></>;
    // Lo que no puede hacer nada no se dibuja como botón.
    return alIr ? <button type="button" className={`kpi kpi--tab kpi--art${tono}${activa ? " is-on" : ""}`} aria-pressed={activa} onClick={alIr}>{contenido}</button> : <div className={`kpi kpi--art${tono}`}>{contenido}</div>;
  };

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/pesv.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Seguridad vial</p>
          <h1>Plan Estratégico de Seguridad Vial</h1>
        </div>
        <div className="admin__actions">
          <label className="filters__select pesv__anio">Año
            <select value={anio} onChange={event => ir({ anio: event.target.value })}>{Array.from({ length: ANIO + 2 - 2022 }, (_, i) => ANIO + 1 - i).map(a => <option key={a} value={a}>{a}</option>)}</select>
          </label>
          <a href={descarga(`/api/pesv/reporte/${anio}.pdf`)} target="_blank" rel="noopener" className="button button--ghost">Reporte anual en PDF</a>
          {puede && vista === "plan" && <button className="button button--primary" type="button" onClick={() => setAbierto("actividad")}>Programar actividad</button>}
          {puede && vista === "hallazgos" && <button className="button button--primary" type="button" onClick={() => setAbierto("hallazgo")}>Registrar hallazgo</button>}
          {puede && <button className="button button--ghost" type="button" onClick={() => setAbierto("config")}>Datos del PESV</button>}
        </div>
        <p className="admin__count">El PESV de la organización según la Resolución 40595 de 2022: los pasos que le aplican por su nivel, el plan del año, las metas, los indicadores mínimos y lo que hay que mejorar. Los responsables van por cargo.</p>
      </div>

      {t && !t.configurado && (
        <section className="panel aviso-pesv" role="status">
          <img src="/ilustraciones/fundamento.webp" alt="" aria-hidden="true" width={56} height={56} />
          <div>
            <p className="eyebrow">Antes de empezar</p>
            <h2>Indica los vehículos y conductores propios de la organización</h2>
            <p className="panel__lead">Sin esos datos el nivel se calcula con toda la flota de la plataforma. Si los vehículos están entregados en leasing o renting, el PESV de esos vehículos es de cada locatario (Res. 40595 de 2022, capítulo I): el de la organización cuenta solo los vehículos y conductores a su servicio.</p>
          </div>
          {puede && <button className="button button--primary" type="button" onClick={() => setAbierto("config")}>Completar datos</button>}
        </section>
      )}
      {tablero.error && <p className="panel" role="alert">No fue posible cargar el PESV. {tablero.error.message}</p>}
      {t && (
        <div className="kpis" role="group" aria-label="Cifras del PESV">
          {metrica("indicadores", "Nivel", t.nivel ? NIVEL_PESV_TEXTO[t.nivel] : "Sin obligación", `${formatNumber(t.vehiculos)} vehículos y ${formatNumber(t.conductores)} conductores; misionalidad ${t.misionalidad}${t.configurado ? "" : ". Completa los datos del PESV"}`, false, puede ? () => setAbierto("config") : null)}
          {metrica("pesv", "Pasos cumplidos", `${t.avance.cumplidos} de ${t.avance.aplicables}`, `${t.avance.enCurso} en curso`, vista === "pasos" && estado === "pendiente", () => ir(vista === "pasos" && estado === "pendiente" ? { vista: "", estado: "" } : { vista: "", estado: "pendiente" }, true))}
          {metrica("plan", "Actividades atrasadas", formatNumber(t.atrasadas), `De ${formatNumber(t.actividades.length)} en el plan del año`, vista === "plan" && filtro, t.atrasadas || (vista === "plan" && filtro) ? () => ir(vista === "plan" && filtro ? { vista: "plan" } : { vista: "plan", filtro: "1" }, true) : null, t.atrasadas ? " kpi--run" : "")}
          {metrica("aprobaciones", "Hallazgos abiertos", formatNumber(t.hallazgosAbiertos), t.hallazgosVencidos ? `${formatNumber(t.hallazgosVencidos)} con la fecha límite vencida` : "Ninguno vencido", vista === "hallazgos" && filtro, t.hallazgosAbiertos || (vista === "hallazgos" && filtro) ? () => ir(vista === "hallazgos" && filtro ? { vista: "hallazgos" } : { vista: "hallazgos", filtro: "1" }, true) : null, t.hallazgosVencidos ? " kpi--run" : "")}
        </div>
      )}

      <nav className="tabs" aria-label="Partes del PESV">
        {VISTAS.map(item => <button key={item.clave} type="button" className="tabs__item" aria-current={vista === item.clave ? "page" : undefined} onClick={() => ir({ vista: item.clave === "pasos" ? "" : item.clave }, true)}>{item.titulo}</button>)}
      </nav>

      {!t ? (tablero.isLoading && <p className="panel" role="status">Cargando el PESV</p>) : (
        <>
          {vista === "pasos" && <VistaPasos t={t} estado={estado} onEstado={(e: EstadoPaso | "") => ir({ estado: e })} />}
          {vista === "plan" && <VistaPlan t={t} soloAtrasadas={filtro} onAtrasadas={v => ir({ filtro: v ? "1" : "" })} />}
          {vista === "metas" && <VistaMetas t={t} />}
          {vista === "hallazgos" && <VistaHallazgos t={t} soloAbiertos={filtro} onAbiertos={v => ir({ filtro: v ? "1" : "" })} />}
        </>
      )}
      {vista === "indicadores" && <VistaIndicadores anio={anio} />}
      {vista === "infracciones" && <VistaInfracciones anio={anio} />}

      {abierto === "config" && t && <Configurar actual={{ misionalidad: t.misionalidad, conductores: t.conductores, colaboradores: t.colaboradores, contratistas: t.contratistas, vehiculosPropios: t.vehiculosPropios, vehiculosFlota: t.vehiculosFlota, cargoLider: t.cargoLider }} onClose={() => setAbierto(null)} />}
      {abierto === "actividad" && <ProgramarActividad anio={anio} onClose={() => setAbierto(null)} />}
      {abierto === "hallazgo" && <RegistrarHallazgo anio={anio} onClose={() => setAbierto(null)} />}
    </section>
  );
}
