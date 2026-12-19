/** Ficha del vehículo: todo lo que se sabe de él en una página, con su riesgo de hoy y por qué. */
import { useState, type CSSProperties } from "react";
import { Link } from "wouter";
import { ESTADO_ACTIVO_TEXTO } from "@shared/activos";
import { cuenta, descarga, formatDay, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../../lib/trpc";
import { Vence } from "../flota/Vencimientos";
import { Conciliar, EditarDatos, RegistrarLectura, RegistrarMantenimiento, RegistrarSiniestro } from "./Formularios";
import { NivelChip, TablaMantenimientos, TablaSiniestros } from "./Vistas";

const IMPUESTO = { al_dia: "Al día", en_mora: "En mora", en_cobro: "En cobro coactivo" } as const;
type Abierto = "datos" | "conciliar" | "siniestro" | "mantenimiento" | "lectura" | null;

export function FichaVehiculo({ placa }: { placa: string }) {
  const puede = usePuedeGestionar();
  const consulta = trpc.activos.ficha.useQuery({ placa });
  const [abierto, setAbierto] = useState<Abierto>(null);
  if (consulta.isLoading) return <section className="admin"><p className="panel" role="status">Cargando la ficha de {placa}</p></section>;
  if (consulta.error) return (
    <section className="admin">
      <div className="panel" role="alert">
        <p className="eyebrow">Ficha del vehículo</p>
        <h1 className="page-title">{placa}</h1>
        <p className="panel__lead">{consulta.error.message} Revisa la placa o búscala en la flota.</p>
        <p className="panel__extra"><Link href="/activos" className="button button--ghost">Volver a activos</Link></p>
      </div>
    </section>
  );
  const d = consulta.data!;
  const v = d.vehiculo, s = d.situacion;
  const describe = [v.marca, v.linea, v.modelo].filter(Boolean).join(" ") || [v.clase, v.modelo].filter(Boolean).join(" ");
  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/ficha-vehiculo.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Ficha del vehículo</p>
          <h1>{v.placa}</h1>
        </div>
        <div className="admin__actions">
          <a href={descarga(`/api/constancias/placa/${v.placa}.pdf`)} target="_blank" rel="noopener" className="button button--ghost">Constancia en PDF</a>
          <Link href={`/flota?${new URLSearchParams({ ver: "pendientes", q: v.placa })}`} className="button button--ghost">Ver sus comparendos</Link>
          {puede && <button className="button button--ghost" type="button" onClick={() => setAbierto("conciliar")}>Conciliar</button>}
          {puede && <button className="button button--primary" type="button" onClick={() => setAbierto("datos")}>Editar datos del activo</button>}
        </div>
        <p className="admin__count">{describe || "Sin datos del activo todavía"}{v.estado !== "activo" && <> · {ESTADO_ACTIVO_TEXTO[v.estado]}{v.estadoDesde && ` desde el ${formatPlainDay(v.estadoDesde)}`}</>} · En la flota desde el {formatDay(v.agregado)}</p>
      </div>

      <section className={`panel riesgo riesgo--${s.nivel}`} aria-labelledby="riesgo-titulo">
        <div className="panel__head">
          <div><p className="eyebrow">Riesgo de hoy</p><h2 id="riesgo-titulo">{s.motivos.length ? "Lo que hay que atender" : "Nada pendiente con este vehículo"}</h2></div>
          <NivelChip nivel={s.nivel} />
        </div>
        {s.motivos.length > 0 && <ul className="motivos motivos--grande">{s.motivos.map(item => <li key={item.texto} className={`motivos__item motivos__item--${item.nivel}`}>{item.texto}</li>)}</ul>}
        {v.estadoNota && <p className="panel__foot">Nota de la conciliación: {v.estadoNota}</p>}
      </section>

      <div className="ficha-grid">
        <section className="panel">
          <p className="eyebrow">El activo</p>
          <h2>Datos del vehículo</h2>
          <dl className="facts">
            <div><dt>Marca y línea</dt><dd>{[v.marca, v.linea].filter(Boolean).join(" ") || "Sin dato"}</dd></div>
            <div><dt>Clase y servicio</dt><dd>{[v.clase, v.servicio].filter(Boolean).join(", ") || "Sin dato"}<small>{[v.modelo && `Modelo ${v.modelo}`, v.cilindraje && `${formatNumber(v.cilindraje)} c.c.`].filter(Boolean).join(" · ")}</small></dd></div>
            <div><dt>VIN</dt><dd className="mono">{v.vin ?? "Sin dato"}</dd></div>
            <div><dt>Matrícula</dt><dd>{v.organismo ?? "Sin dato"}<small>{v.departamento ?? ""}</small></dd></div>
            <div><dt>Entregado</dt><dd>{formatPlainDay(v.entregado) ?? "Sin dato"}</dd></div>
            <div><dt>Valor del activo</dt><dd>{formatMoney(v.valor) ?? "Sin dato"}</dd></div>
            <div><dt>Registro de tránsito</dt><dd>{v.otroPropietario ? "Ya no figura a nombre de la empresa" : v.verificado ? "A nombre de la empresa" : "Sin verificar"}<small>{v.verificado ? `Verificado el ${formatDay(v.verificado)}` : "Se verifica en la tanda nocturna"}</small></dd></div>
            <div><dt>Conductor asignado hoy</dt><dd>{d.conductor ?? "Sin asignación"}<small>Código interno de la empresa</small></dd></div>
          </dl>
        </section>

        <section className="panel">
          <p className="eyebrow">Contrato</p>
          <h2>{s.contrato ? `Contrato ${s.contrato.referencia}` : "Sin contrato vigente"}</h2>
          <p className="panel__lead">{s.contrato ? `Vigente desde el ${formatPlainDay(s.contrato.desde)}${s.contrato.hasta ? ` hasta el ${formatPlainDay(s.contrato.hasta)}` : ", sin fecha de fin"}. Lo que genere el vehículo se cobra a este locatario.` : "Sin contrato vigente no se sabe a quién cobrarle lo que genere el vehículo. Se cargan en Recobro, con «Cargar contratos»."}</p>
          {(d.contratos.length > 1 || (d.contratos.length === 1 && !s.contrato)) && <ul className="plain">{d.contratos.map(item => <li key={`${item.referencia}-${item.desde}`}><span>{item.referencia}</span><span className="table__note">{formatPlainDay(item.desde)} a {item.hasta ? formatPlainDay(item.hasta) : "hoy"}</span><span /></li>)}</ul>}
          <dl className="facts facts--compact">
            <div><dt>Seguro obligatorio</dt><dd><Vence fecha={s.soat} hoy={d.hoy} /></dd></div>
            <div><dt>Técnico-mecánica</dt><dd><Vence fecha={s.rtm} hoy={d.hoy} /></dd></div>
          </dl>
        </section>
      </div>

      <div className="ficha-grid">
        <section className="panel">
          <p className="eyebrow">Comparendos</p>
          <h2>{s.pendientes ? `${cuenta(s.pendientes, "comparendo pendiente", "comparendos pendientes")}, ${formatMoney(s.valor)}` : "Sin comparendos pendientes"}</h2>
          <dl className="facts">
            <div><dt>En cobro coactivo</dt><dd>{formatNumber(s.enCobro)}</dd></div>
            <div><dt>En toda la historia</dt><dd>{formatNumber(d.comparendos.total)}<small>{cuenta(d.comparendos.camara, "de cámara", "de cámara")}</small></dd></div>
            <div><dt>Infracción más frecuente</dt><dd>{d.comparendos.masFrecuente ?? "Sin dato"}</dd></div>
            <div><dt>Recuperado del locatario</dt><dd>{formatMoney(d.comparendos.recuperado)}</dd></div>
          </dl>
          {s.pendientes > 0 && <p className="panel__extra"><Link href={`/flota?${new URLSearchParams({ ver: "pendientes", q: v.placa })}`} className="button button--ghost button--small">Ver qué conviene con cada uno</Link></p>}
        </section>

        <section className="panel">
          <p className="eyebrow">Costo conocido</p>
          <h2>{formatMoney(s.costo.total)} en los últimos 12 meses</h2>
          <dl className="facts">
            <div><dt>Comparendos</dt><dd>{formatMoney(s.costo.multas)}</dd></div>
            <div><dt>Impuesto pagado</dt><dd>{formatMoney(s.costo.impuesto)}</dd></div>
            <div><dt>Siniestros</dt><dd>{formatMoney(s.costo.siniestros)}<small>Costo menos lo indemnizado</small></dd></div>
            <div><dt>Mantenimiento</dt><dd>{formatMoney(s.costo.mantenimiento)}</dd></div>
          </dl>
          {d.impuestos.length > 0 && (
            <ul className="plain">{d.impuestos.map(item => <li key={item.vigencia}><span>Impuesto {item.vigencia}</span><span className={`chip chip--imp-${item.estado}`}>{IMPUESTO[item.estado as keyof typeof IMPUESTO] ?? item.estado}</span><span className="table__money">{formatMoney(item.valor) ?? "Sin valor"}</span></li>)}</ul>
          )}
        </section>
      </div>

      <section className="panel">
        <div className="panel__head">
          <div><p className="eyebrow">Hoja de vida</p><h2>Siniestros</h2></div>
          {puede && <button className="button button--primary button--small" type="button" onClick={() => setAbierto("siniestro")}>Registrar siniestro</button>}
        </div>
        {d.siniestros.length ? <div className="table-card table-card--inner"><TablaSiniestros filas={d.siniestros.map(item => ({ ...item, placa: v.placa }))} conPlaca={false} /></div> : <p className="panel__lead">Sin siniestros registrados.</p>}
      </section>

      <section className="panel">
        <div className="panel__head">
          <div><p className="eyebrow">Hoja de vida</p><h2>Mantenimiento y kilometraje</h2></div>
          {puede && <div className="admin__actions"><button className="button button--ghost button--small" type="button" onClick={() => setAbierto("lectura")}>Registrar kilometraje</button><button className="button button--primary button--small" type="button" onClick={() => setAbierto("mantenimiento")}>Registrar mantenimiento</button></div>}
        </div>
        <dl className="facts facts--compact">
          <div><dt>Última lectura</dt><dd>{d.odometro.ultima ? `${formatNumber(d.odometro.ultima.kilometraje)} km` : "Sin lecturas"}<small>{d.odometro.ultima ? `El ${formatPlainDay(d.odometro.ultima.leido)}` : "Registra el kilometraje o carga los mantenimientos"}</small></dd></div>
          <div><dt>Kilómetros por mes</dt><dd>{d.odometro.kmMes === null ? "Sin dato" : formatNumber(d.odometro.kmMes)}<small>{d.odometro.kmMes === null ? "Hacen falta dos lecturas con un mes o más entre ellas" : `Entre ${cuenta(d.odometro.lecturas.length, "lectura", "lecturas")}`}</small></dd></div>
        </dl>
        {d.mantenimientos.length ? <div className="table-card table-card--inner"><TablaMantenimientos filas={d.mantenimientos} conPlaca={false} /></div> : <p className="panel__lead">Sin mantenimientos registrados.</p>}
      </section>

      {abierto === "datos" && <EditarDatos datos={{ placa: v.placa, marca: v.marca, linea: v.linea, vin: v.vin, entregado: v.entregado, valor: v.valor }} onClose={() => setAbierto(null)} />}
      {abierto === "conciliar" && <Conciliar placas={[v.placa]} actual={v.estado} onClose={() => setAbierto(null)} />}
      {abierto === "siniestro" && <RegistrarSiniestro placa={v.placa} onClose={() => setAbierto(null)} />}
      {abierto === "mantenimiento" && <RegistrarMantenimiento placa={v.placa} onClose={() => setAbierto(null)} />}
      {abierto === "lectura" && <RegistrarLectura placa={v.placa} onClose={() => setAbierto(null)} />}
    </section>
  );
}
