/**
 * Control del activo: qué riesgo tiene hoy cada vehículo para la empresa, el cumplimiento de cada contrato, los
 * siniestros, los mantenimientos y la conciliación del inventario. Las cifras de arriba filtran; la vista vive en la
 * dirección para poder compartirla y volver.
 */
import { useState, type CSSProperties } from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { FILTROS_MOTIVO, type FiltroMotivo, type Nivel } from "@shared/activos";
import { cuenta, formatMoney, formatMoneyShort, formatNumber, trpc, usePuedeGestionar } from "../lib/trpc";
import { CargarArchivo, type Carga } from "./activos/Cargas";
import { RegistrarMantenimiento, RegistrarSiniestro } from "./activos/Formularios";
import { VistaConciliacion, VistaCumplimiento, VistaMantenimiento, VistaRiesgo, VistaSiniestros, type Filtros } from "./activos/Vistas";

type Vista = "riesgo" | "cumplimiento" | "siniestros" | "mantenimiento" | "conciliacion";
const VISTAS: { clave: Vista; titulo: string; buscar: string }[] = [
  { clave: "riesgo", titulo: "Riesgo por vehículo", buscar: "Placa o contrato" },
  { clave: "cumplimiento", titulo: "Cumplimiento por contrato", buscar: "Contrato o placa" },
  { clave: "siniestros", titulo: "Siniestros", buscar: "Placa, municipio o contrato" },
  { clave: "mantenimiento", titulo: "Mantenimiento", buscar: "Placa, taller o trabajo" },
  { clave: "conciliacion", titulo: "Conciliación del inventario", buscar: "Placa" },
];

export function Activos() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const puede = usePuedeGestionar();
  const vista: Vista = VISTAS.find(item => item.clave === search.get("vista"))?.clave ?? "riesgo";
  const nivelCrudo = search.get("nivel");
  const f: Filtros = {
    q: (search.get("q") ?? "").slice(0, 40),
    nivel: nivelCrudo === "alto" || nivelCrudo === "medio" || nivelCrudo === "bajo" ? nivelCrudo : "",
    motivo: (FILTROS_MOTIVO as string[]).includes(search.get("motivo") ?? "") ? (search.get("motivo") as FiltroMotivo) : "",
    pagina: Math.max(1, Number(search.get("pagina")) || 1),
    tipo: (search.get("tipo") ?? "").slice(0, 20),
    ver: search.get("ver") === "por_aclarar" ? "por_aclarar" : search.get("ver") === "fuera" ? "fuera" : "por_conciliar",
  };
  const [carga, setCarga] = useState<Carga | null>(null);
  const [registrando, setRegistrando] = useState<"siniestro" | "mantenimiento" | null>(null);
  const resumen = trpc.activos.resumen.useQuery(undefined, { refetchInterval: 120_000 });
  const r = resumen.data;
  const ir = (cambios: Record<string, string>, base = search) => {
    const next = new URLSearchParams(base);
    if (!("pagina" in cambios)) next.delete("pagina");
    for (const [clave, valor] of Object.entries(cambios)) { if (valor) next.set(clave, valor); else next.delete(clave); }
    navigate(`/activos?${next}`, { replace: true });
  };
  // Cambiar de vista limpia los filtros propios de la anterior.
  const verVista = (clave: Vista, extra: Record<string, string> = {}) => ir({ vista: clave === "riesgo" ? "" : clave, ...extra }, new URLSearchParams());
  const cuentas: Record<Nivel, number> = { alto: r?.alto ?? 0, medio: r?.medio ?? 0, bajo: r?.bajo ?? 0 };
  const metrica = (clave: string, etiqueta: string, valor: number | undefined, nota: string, activa: boolean, alIr: () => void, tono = "") => (
    <button key={clave} type="button" className={`kpi kpi--tab kpi--art${tono}${activa ? " is-on" : ""}`} aria-pressed={activa} disabled={!valor && !activa} onClick={alIr}>
      <img className="kpi__art" src={`/ilustraciones/${clave}.webp`} alt="" aria-hidden="true" width={44} height={44} />
      <span className="kpi__label">{etiqueta}</span>
      <strong className="kpi__value">{valor === undefined ? "Cargando" : formatNumber(valor)}</strong>
      <span className="kpi__note">{nota}</span>
    </button>
  );

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/activos.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Control del activo</p>
          <h1>Activos</h1>
        </div>
        <div className="admin__actions">
          {puede && <button className="button button--ghost" type="button" onClick={() => setCarga("datos")}>Cargar datos de los vehículos</button>}
          {puede && vista === "siniestros" && <><button className="button button--ghost" type="button" onClick={() => setCarga("siniestros")}>Cargar siniestros</button><button className="button button--primary" type="button" onClick={() => setRegistrando("siniestro")}>Registrar siniestro</button></>}
          {puede && vista === "mantenimiento" && <><button className="button button--ghost" type="button" onClick={() => setCarga("mantenimientos")}>Cargar mantenimientos</button><button className="button button--primary" type="button" onClick={() => setRegistrando("mantenimiento")}>Registrar mantenimiento</button></>}
          <Link href="/pesv" className="button button--ghost">Plan de seguridad vial</Link>
          <Link href="/flota?ver=vehiculos" className="button button--ghost">Vehículos de la flota</Link>
        </div>
        <p className="admin__count">Lo que la empresa necesita saber de cada vehículo como propietaria: qué riesgo tiene hoy y por qué, qué debe cada contrato, sus siniestros y su mantenimiento, y los que ya no figuran a su nombre.</p>
      </div>

      <div className="kpis" role="group" aria-label="Cifras del control del activo">
        {metrica("riesgo", "Riesgo alto", r?.alto, "Documento vencido, cobro coactivo, siniestro grave o vehículo sin conciliar", vista === "riesgo" && f.nivel === "alto", () => verVista("riesgo", f.nivel === "alto" && vista === "riesgo" ? {} : { nivel: "alto" }), " kpi--run")}
        {metrica("ficha-vehiculo", "Riesgo medio", r?.medio, "Algo que hay que atender pronto", vista === "riesgo" && f.nivel === "medio", () => verVista("riesgo", f.nivel === "medio" && vista === "riesgo" ? {} : { nivel: "medio" }))}
        {metrica("conciliacion", "Por conciliar", r?.porConciliar, "Ya no figuran a nombre de la empresa en el registro de tránsito", vista === "conciliacion", () => verVista(vista === "conciliacion" ? "riesgo" : "conciliacion"))}
        {metrica("siniestros", "Siniestros en 12 meses", r?.siniestros12, "Declarados por el locatario, la aseguradora o la empresa", vista === "siniestros", () => verVista(vista === "siniestros" ? "riesgo" : "siniestros"))}
      </div>

      {r && vista === "riesgo" && !f.nivel && !f.motivo && (() => {
        const i = r.indicadores;
        const pct = (parte: number, base: number) => (base ? `${(Math.round((parte / base) * 1000) / 10).toLocaleString("es-CO")} %` : "0 %");
        const totalRecobro = i.recobro.recuperado + i.recobro.cobrado + i.recobro.porCobrar;
        // Al tocar un indicador, la lista que lo explica queda a la vista.
        const yLista = (accion: () => void) => () => {
          accion();
          const suave = !window.matchMedia("(prefers-reduced-motion: reduce)").matches;
          requestAnimationFrame(() => document.getElementById("vistas-activos")?.scrollIntoView({ behavior: suave ? "smooth" : "auto", block: "start" }));
        };
        const sinContratos = i.contratos === 0;
        const cargarContratos = () => navigate("/recobro");
        const tarjetas: { clave: string; titulo: string; valor: string; nota: string; ir: (() => void) | null }[] = [
          { clave: "exposicion", titulo: "Exposición por comparendos", valor: pct(i.exposicion.vehiculos, i.exposicion.base), nota: `${cuenta(i.exposicion.vehiculos, "vehículo", "vehículos")} con comparendos pendientes, ${formatMoneyShort(i.exposicion.valor)}`, ir: i.exposicion.vehiculos ? yLista(() => verVista("riesgo", { motivo: "con_pendientes" })) : null },
          sinContratos
            ? { clave: "recobro", titulo: "Recobro al locatario", valor: "Sin contratos", nota: "Carga el archivo de contratos en Recobro para medir lo que se le cobra al locatario", ir: cargarContratos }
            : { clave: "recobro", titulo: "Recobro al locatario", valor: pct(i.recobro.recuperado, totalRecobro), nota: `${formatMoneyShort(i.recobro.recuperado)} recuperado; ${formatMoneyShort(i.recobro.porCobrar)} por cobrar`, ir: totalRecobro ? () => navigate("/recobro") : null },
          { clave: "siniestralidad", titulo: "Siniestralidad", valor: i.siniestralidad.base ? (Math.round((i.siniestralidad.siniestros / i.siniestralidad.base) * 1000) / 10).toLocaleString("es-CO") : "0", nota: `Siniestros por cada 100 vehículos en 12 meses (${formatNumber(i.siniestralidad.siniestros)} en total)`, ir: i.siniestralidad.siniestros ? yLista(() => verVista("siniestros")) : null },
          { clave: "documentos", titulo: "Documentos vencidos", valor: pct(i.documentos.vencidos, i.documentos.base), nota: `${cuenta(i.documentos.vencidos, "vehículo", "vehículos")} con seguro obligatorio o revisión vencidos`, ir: i.documentos.vencidos ? yLista(() => verVista("riesgo", { motivo: "documentos_vencidos" })) : null },
          { clave: "control", titulo: "Activos sin control", valor: pct(i.sinControl.vehiculos, i.sinControl.base), nota: `${cuenta(i.sinControl.vehiculos, "vehículo", "vehículos")} que no figuran a nombre de la empresa o están por aclarar`, ir: i.sinControl.vehiculos ? yLista(() => verVista("conciliacion")) : null },
          sinContratos
            ? { clave: "causal", titulo: "Contratos con causal", valor: "Sin contratos", nota: "Sin contratos cargados no se sabe qué locatario incumple; se cargan en Recobro", ir: cargarContratos }
            : { clave: "causal", titulo: "Contratos con causal", valor: formatNumber(i.contratosEnCausal), nota: "Contratos con un vehículo en riesgo alto: incumplimiento que permite terminar el contrato", ir: i.contratosEnCausal ? yLista(() => verVista("cumplimiento")) : null },
        ];
        return (
          <section className="panel">
            <p className="eyebrow">Para la gerencia</p>
            <h2>Indicadores del mes</h2>
            <p className="panel__lead">Lo que el banco necesita seguir cada mes como propietario: cuánto lo exponen los comparendos, cuánto recupera, la siniestralidad, los documentos, los activos sin control y los contratos que ya dan causal de incumplimiento.</p>
            <div className="indicadores-gerencia">
              {tarjetas.map(t => {
                const cuerpo = <><span className="indicador-gerencia__titulo">{t.titulo}</span><strong className="indicador-gerencia__valor">{t.valor}</strong><span className="indicador-gerencia__nota">{t.nota}</span></>;
                // Lo que no puede hacer nada no se dibuja como botón.
                return t.ir ? <button key={t.clave} type="button" className="indicador-gerencia indicador-gerencia--accion" onClick={t.ir}>{cuerpo}</button> : <div key={t.clave} className="indicador-gerencia">{cuerpo}</div>;
              })}
            </div>
          </section>
        );
      })()}

      {r && r.costo.total > 0 && (
        <section className="panel panel--costo">
          <div className="panel__head">
            <div><p className="eyebrow">Costo conocido</p><h2>{formatMoney(r.costo.total)} en los últimos 12 meses</h2></div>
            <p className="panel__stat">{cuenta(r.enInventario, "vehículo en el inventario", "vehículos en el inventario")}</p>
          </div>
          <dl className="facts">
            <div><dt>Comparendos</dt><dd>{formatMoneyShort(r.costo.multas)}<small>Sanciones de los comparendos del año</small></dd></div>
            <div><dt>Impuesto pagado</dt><dd>{formatMoneyShort(r.costo.impuesto)}<small>Pagos registrados en los portales</small></dd></div>
            <div><dt>Siniestros</dt><dd>{formatMoneyShort(r.costo.siniestros)}<small>Costo menos lo indemnizado</small></dd></div>
            <div><dt>Mantenimiento</dt><dd>{formatMoneyShort(r.costo.mantenimiento)}<small>Registrado por el taller o la empresa</small></dd></div>
          </dl>
        </section>
      )}

      {r && r.motivos.length > 0 && vista === "riesgo" && (
        <section className="panel">
          <p className="eyebrow">Por qué</p>
          <h2>Lo que más pesa en el riesgo de la flota</h2>
          <p className="panel__lead">Cada motivo filtra la lista de vehículos de abajo; tócalo otra vez para quitar el filtro.</p>
          <ul className="bars">
            {r.motivos.map(item => (
              <li key={item.clave}>
                <button type="button" className="bars__row bars__row--link bars__row--button" aria-pressed={f.motivo === item.clave} onClick={() => ir({ motivo: f.motivo === item.clave ? "" : item.clave, nivel: "" })}>
                  <span className="bars__label">{item.texto}<small>{item.nivel === "alto" ? "Riesgo alto" : "Riesgo medio"}</small></span>
                  <span className="bars__track" aria-hidden="true"><span className={`bars__fill${item.nivel === "alto" ? " bars__fill--alerta" : ""}`} style={{ width: `${Math.max(1, (item.n / Math.max(...r.motivos.map(m => m.n))) * 100)}%` }} /></span>
                  <span className="bars__value">{cuenta(item.n, "vehículo", "vehículos")}</span>
                </button>
              </li>
            ))}
          </ul>
        </section>
      )}

      <nav className="tabs" id="vistas-activos" aria-label="Vistas del control del activo">
        {VISTAS.map(item => <button key={item.clave} type="button" className="tabs__item" aria-current={vista === item.clave ? "page" : undefined} onClick={() => verVista(item.clave)}>{item.titulo}</button>)}
      </nav>

      <div className="filters">
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={f.q} onChange={event => ir({ q: event.target.value })} placeholder={VISTAS.find(item => item.clave === vista)!.buscar} aria-label={VISTAS.find(item => item.clave === vista)!.buscar} maxLength={40} />
        </label>
      </div>

      {vista === "riesgo" && <VistaRiesgo f={f} ir={ir} cuentas={cuentas} />}
      {vista === "cumplimiento" && <VistaCumplimiento f={f} ir={ir} />}
      {vista === "siniestros" && <VistaSiniestros f={f} ir={ir} />}
      {vista === "mantenimiento" && <VistaMantenimiento f={f} ir={ir} />}
      {vista === "conciliacion" && <VistaConciliacion f={f} ir={ir} />}

      {carga && <CargarArchivo tipo={carga} onClose={() => setCarga(null)} />}
      {registrando === "siniestro" && <RegistrarSiniestro onClose={() => setRegistrando(null)} />}
      {registrando === "mantenimiento" && <RegistrarMantenimiento onClose={() => setRegistrando(null)} />}
    </section>
  );
}
