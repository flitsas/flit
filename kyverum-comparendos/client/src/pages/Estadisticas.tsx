import { Link, useLocation, useSearch } from "wouter";
import { descarga, formatMoney, formatMoneyShort, formatNumber, trpc, type Me } from "../lib/trpc";
import { Comparativo, FichaPlaca } from "./estadisticas/Extras";
import { Cartera, Gestion, Plazos, Resumen, Vehiculos, percent, plural } from "./estadisticas/Secciones";

type Ver = "resumen" | "cartera" | "plazos" | "gestion" | "vehiculos" | "camaras" | "empresas";
const VISTAS: { clave: Ver; titulo: string; soloPlataforma?: boolean }[] = [
  { clave: "resumen", titulo: "Resumen" },
  { clave: "cartera", titulo: "Cartera" },
  { clave: "plazos", titulo: "Plazos" },
  { clave: "gestion", titulo: "Gestión jurídica" },
  { clave: "vehiculos", titulo: "Vehículos" },
  { clave: "camaras", titulo: "Puntos de cámara" },
  { clave: "empresas", titulo: "Empresas", soloPlataforma: true },
];
const timeFormat = new Intl.DateTimeFormat("es-CO", { hour: "numeric", minute: "2-digit", timeZone: "America/Bogota" });

export function Estadisticas({ me }: { me: Me }) {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const placa = (search.get("placa") ?? "").toUpperCase().slice(0, 8);
  const vistas = VISTAS.filter(item => !item.soloPlataforma || me.plataforma);
  const ver: Ver = placa ? "vehiculos" : vistas.find(item => item.clave === search.get("ver"))?.clave ?? "resumen";
  const query = trpc.estadisticas.resumen.useQuery(undefined, { refetchInterval: 120_000 });
  const ir = (clave: string) => { if (clave === "camaras") { navigate("/puntos"); return; } navigate(clave === "resumen" ? "/estadisticas" : `/estadisticas?${new URLSearchParams({ ver: clave })}`); requestAnimationFrame(() => document.getElementById("secciones")?.scrollIntoView({ behavior: "smooth", block: "start" })); };
  const verPlaca = (value: string) => { navigate(value ? `/estadisticas?${new URLSearchParams({ placa: value })}` : "/estadisticas?ver=vehiculos", { replace: true }); setTimeout(() => document.getElementById("placa")?.scrollIntoView({ behavior: "smooth" }), 80); };

  if (query.isLoading) return <p className="panel" role="status">Cargando las estadísticas</p>;
  if (query.isError && !query.data) return <p className="panel" role="alert">No fue posible cargar las estadísticas. {query.error.message}</p>;
  const data = query.data!;
  const t = data.totales, g = data.gestion;
  if (t.pendientes === 0 && g.seguimiento === 0) {
    return <section className="panel"><p className="eyebrow">Gerencia</p><h1>Estadísticas</h1><p className="panel__lead">Aún no hay comparendos de esta empresa. Aparecen aquí después de la primera verificación.</p></section>;
  }

  return (
    <>
      <header className="hero hero--stats hero--art">
        <img className="hero__art" src="/ilustraciones/estadisticas.webp" alt="" aria-hidden="true" width={132} height={132} />
        <div className="hero__text">
          <p className="hero__live"><span className="live" aria-hidden="true" />Gerencia<small>Actualizado a las {timeFormat.format(new Date(query.dataUpdatedAt))}</small></p>
          <h1>Estadísticas</h1>
          <p className="hero__lead">
            {me.empresa?.nombre ?? "La empresa"} tiene {plural(t.pendientes, "comparendo pendiente", "comparendos pendientes")} por {formatMoney(t.valor)} en {plural(t.placas, "vehículo", "vehículos")}.
            {" "}En los últimos 30 días ocurrieron {plural(t.nuevos, "infracción nueva", "infracciones nuevas")} y {formatNumber(t.salidos)} dejaron de estar pendientes.
          </p>
          <div className="hero__actions">
            <a href={descarga("/api/informes/gerencial.pdf")} target="_blank" rel="noopener" className="button button--light">Informe gerencial en PDF</a>
          </div>
        </div>
        <div className="hero__figures">
          <Link href="/flota" className="hero__figure"><span>Por pagar</span><strong>{formatMoneyShort(t.valor)}</strong><small>{formatNumber(t.pendientes)} comparendos</small></Link>
          <Link href="/flota?ver=vehiculos" className="hero__figure"><span>Promedio por vehículo</span><strong>{formatMoneyShort(t.placas ? t.valor / t.placas : 0)}</strong><small>{formatNumber(t.placas)} con pendientes</small></Link>
          <Link href="/comparendos?estado=retirado" className="hero__figure hero__figure--ok"><span>Ahorro logrado</span><strong>{formatMoneyShort(g.ahorro)}</strong><small>{formatNumber(g.exitosos)} exitosos, {percent(g.exitosos, g.seguimiento)}</small></Link>
          <Link href="/estadisticas?ver=cartera" className="hero__figure" title="Ver la tendencia por mes"><span>Últimos 30 días</span><strong>{formatNumber(t.nuevos)}</strong><small>{formatMoneyShort(t.valorNuevos)} en infracciones nuevas</small></Link>
        </div>
      </header>

      <nav className="tabs" id="secciones" aria-label="Secciones de las estadísticas">
        {vistas.map(item => (
          <button key={item.clave} type="button" className="tabs__item" aria-current={ver === item.clave ? "page" : undefined} onClick={() => ir(item.clave)}>{item.titulo}</button>
        ))}
      </nav>

      <div className="stat-view" key={ver}>
        {ver === "resumen" && <Resumen data={data} ir={ir} />}
        {ver === "cartera" && <Cartera data={data} />}
        {ver === "plazos" && <Plazos data={data} />}
        {ver === "gestion" && <Gestion data={data} />}
        {ver === "vehiculos" && (<><Vehiculos data={data} verPlaca={verPlaca} /><FichaPlaca key={placa} placa={placa} onPick={verPlaca} /></>)}
        {ver === "empresas" && me.plataforma && <Comparativo actual={me.empresa?.id ?? null} />}
      </div>
    </>
  );
}
