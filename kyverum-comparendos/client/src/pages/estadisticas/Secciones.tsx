import type { inferRouterOutputs } from "@trpc/server";
import type { ReactNode } from "react";
import { Link } from "wouter";
import type { AppRouter } from "../../../../server/routers";
import { Barras, Columnas, Dona, Embudo, Segmentos } from "../../components/Graficas";
import { formatMoney, formatMoneyShort, formatNumber } from "../../lib/trpc";

export type Datos = inferRouterOutputs<AppRouter>["estadisticas"]["resumen"];
const MESES = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
const mesCorto = (clave: string) => `${MESES[Number(clave.slice(5, 7)) - 1]} ${clave.slice(2, 4)}`;
const mesLargo = (clave: string) => `${MESES[Number(clave.slice(5, 7)) - 1]} de ${clave.slice(0, 4)}`;
export const percent = (part: number, whole: number) => (whole ? `${((part / whole) * 100).toLocaleString("es-CO", { maximumFractionDigits: 1 })} %` : "0 %");
export const plural = (n: number, uno: string, varios: string) => `${formatNumber(n)} ${n === 1 ? uno : varios}`;
const ANTIGUEDAD: Record<string, string> = { d30: "Menos de 30 días", m6: "De 1 a 6 meses", a1: "De 6 a 12 meses", a3: "De 1 a 3 años", mas: "Más de 3 años", sin_fecha: "Sin fecha" };
/** La descripción legal de una infracción es larga: en la lista va solo su primera frase. */
const primeraFrase = (text: string | null) => (text ? text.split(/\.\s/)[0].replace(/\.$/, "") : null);

function Panel({ eyebrow, title, children, foot }: { eyebrow: string; title: string; children: ReactNode; foot?: ReactNode }) {
  return <section className="panel"><p className="eyebrow">{eyebrow}</p><h2>{title}</h2>{children}{foot && <p className="panel__foot">{foot}</p>}</section>;
}

/** Lo más importante de la situación, redactado: cada hallazgo lleva a la lista o a la sección que lo explica. */
function Hallazgos({ data, ir }: { data: Datos; ir: (ver: string) => void }) {
  const t = data.totales, c = data.concentracion;
  const top = data.autoridades[0];
  const plazoMes = data.vencimientos.filter(item => item.mes === data.vencimientos[0]?.mes).reduce((sum, item) => sum + item.total, 0);
  const meses = data.tendencia;
  const ultimo = meses[meses.length - 2], previo = meses[meses.length - 3];
  const sube = ultimo && previo && ultimo.total > previo.total;
  // Cada hallazgo abre con su cifra: el número es lo que se ve primero, sin adornos.
  const items: { clave: string; cifra: string; titulo: string; texto: string; tono?: "alerta" | "ok"; accion: string; onClick?: () => void; href?: string }[] = [];
  if (top) items.push({ clave: "aut", cifra: percent(top.valor, t.valor), titulo: `de la deuda está en ${top.clave}`, texto: `${formatMoney(top.valor)} en ${plural(top.total, "comparendo", "comparendos")}.`, accion: "Ver esos comparendos", href: `/flota?${new URLSearchParams({ secretaria: top.clave })}` });
  if (ultimo && previo) items.push({ clave: "ten", cifra: percent(Math.abs(ultimo.total - previo.total), previo.total), tono: sube ? "alerta" : "ok", titulo: `${sube ? "más" : "menos"} infracciones en ${mesLargo(ultimo.clave)} que el mes anterior`, texto: `${formatNumber(ultimo.total)} frente a ${formatNumber(previo.total)} en ${mesLargo(previo.clave)}.`, accion: "Ver la tendencia", onClick: () => ir("cartera") });
  if (c.reincidentes > 0) items.push({ clave: "rei", cifra: formatNumber(c.reincidentes), titulo: `${c.reincidentes === 1 ? "vehículo acumula" : "vehículos acumulan"} tres o más comparendos`, texto: c.placas >= 10 ? `El 10 % de los vehículos concentra el ${percent(c.decil, c.total)} del valor.` : "Conviene revisar quién los conduce.", accion: "Ver los vehículos", onClick: () => ir("vehiculos") });
  if (plazoMes > 0) items.push({ clave: "pla", cifra: formatNumber(plazoMes), titulo: `${plazoMes === 1 ? "comparendo cumple" : "comparendos cumplen"} plazo en ${mesLargo(data.vencimientos[0].mes)}`, texto: "Al cumplir uno o tres años se puede alegar caducidad o prescripción.", accion: "Ver el calendario", onClick: () => ir("plazos") });
  if (t.cobro > 0) items.push({ clave: "cob", cifra: formatNumber(t.cobro), tono: "alerta", titulo: `${t.cobro === 1 ? "comparendo está" : "comparendos están"} en cobro coactivo`, texto: `${formatMoney(t.valorCobro)} con riesgo de embargo.`, accion: "Ver la cartera", href: "/flota?ver=cobro" });
  if (t.evitables > 0) items.push({ clave: "evi", cifra: formatNumber(t.evitables), titulo: `${t.evitables === 1 ? "comparendo era evitable" : "comparendos eran evitables"}`, texto: `Seguro obligatorio y revisión técnico-mecánica vencidos: ${formatMoney(t.valorEvitables)}.`, accion: "Ver por infracción", onClick: () => ir("cartera") });
  return (
    <ul className="insights">
      {items.slice(0, 6).map(item => {
        const body = (<><span className="insight__figure">{item.cifra}</span><strong>{item.titulo}</strong><p>{item.texto}</p><span className="insight__go">{item.accion}</span></>);
        const className = `insight${item.tono ? ` insight--${item.tono}` : ""}`;
        return <li key={item.clave}>{item.href ? <Link href={item.href} className={className}>{body}</Link> : <button type="button" className={className} onClick={item.onClick}>{body}</button>}</li>;
      })}
    </ul>
  );
}

export function Resumen({ data, ir }: { data: Datos; ir: (ver: string) => void }) {
  const t = data.totales;
  return (
    <>
      <Hallazgos data={data} ir={ir} />
      <div className="board-grid board-grid--wide">
        <Panel eyebrow="Composición" title="De qué está hecha la cartera" foot="Proporciones por número de comparendos pendientes.">
          <div className="donas">
            <Dona parte={t.camara} total={t.conTipo} etiqueta="Detectados por cámara" nota={`${formatNumber(t.camara)} de ${formatNumber(t.conTipo)} pendientes con tipo conocido`} />
            <Dona parte={t.cobro} total={t.pendientes} etiqueta="En cobro coactivo" nota={`${formatNumber(t.cobro)} comparendos, ${formatMoneyShort(t.valorCobro)}`} href="/flota" />
            <Dona parte={t.evitables} total={t.pendientes} etiqueta="Evitables" nota={`Seguro y técnico-mecánica: ${formatMoneyShort(t.valorEvitables)}`} />
            <Dona parte={t.placas} total={t.vehiculos} etiqueta="Vehículos con pendientes" nota={`${formatNumber(t.placas)} de ${formatNumber(t.vehiculos)} en la flota`} href="/flota?ver=vehiculos" />
          </div>
        </Panel>
        <Panel eyebrow="Antigüedad" title="Hace cuánto ocurrió la infracción" foot="Proporciones por valor por pagar; debajo, el número de comparendos.">
          <Segmentos items={data.antiguedad.map(item => ({ clave: item.clave, etiqueta: ANTIGUEDAD[item.clave], valor: item.valor, texto: formatMoneyShort(item.valor), sub: plural(item.total, "comparendo", "comparendos") }))} />
        </Panel>
      </div>
    </>
  );
}

export function Cartera({ data }: { data: Datos }) {
  return (
    <>
      <Panel eyebrow="Tendencia" title="Infracciones pendientes por mes en que ocurrieron">
        <Columnas items={data.tendencia.map(item => ({ clave: item.clave, etiqueta: mesCorto(item.clave), total: item.total, largo: `${mesLargo(item.clave)}: ${formatNumber(item.total)} comparendos`, lectura: <><strong>{formatNumber(item.total)}</strong> comparendos de {mesLargo(item.clave)} siguen pendientes, por <strong>{formatMoney(item.valor)}</strong></> }))} />
      </Panel>
      <div className="board-grid board-grid--two">
        <Panel eyebrow="Por autoridad" title="Autoridades con más deuda">
          <Barras items={data.autoridades.map(item => ({ clave: item.clave, etiqueta: item.clave, valor: item.valor, texto: formatMoneyShort(item.valor), sub: formatNumber(item.total), href: `/flota?${new URLSearchParams({ secretaria: item.clave })}` }))} />
        </Panel>
        <Panel eyebrow="Por infracción" title="Infracciones más costosas" foot="Las diez que suman más valor por pagar.">
          <Barras items={data.codigos.map(item => ({ clave: item.clave, etiqueta: item.clave, nota: primeraFrase(item.descripcion), valor: item.valor, texto: formatMoneyShort(item.valor), sub: formatNumber(item.total), href: `/flota?${new URLSearchParams({ codigo: item.clave })}` }))} />
        </Panel>
      </div>
    </>
  );
}

export function Plazos({ data }: { data: Datos }) {
  const meses = [...new Set(data.vencimientos.map(item => item.mes))];
  const vence = meses.map(mes => {
    const cad = data.vencimientos.find(item => item.mes === mes && item.tipo === "caducidad");
    const pre = data.vencimientos.find(item => item.mes === mes && item.tipo === "prescripcion");
    const total = (cad?.total ?? 0) + (pre?.total ?? 0);
    return { clave: mes, etiqueta: mesCorto(mes), total, parte: pre?.total ?? 0, largo: `${mesLargo(mes)}: ${formatNumber(total)} comparendos cumplen plazo`,
      lectura: <><strong>{formatNumber(total)}</strong> comparendos cumplen plazo en {mesLargo(mes)}: {formatNumber(cad?.total ?? 0)} un año y {formatNumber(pre?.total ?? 0)} tres años, por <strong>{formatMoney((cad?.valor ?? 0) + (pre?.valor ?? 0))}</strong></> };
  });
  return (
    <div className="board-grid board-grid--wide">
      <Panel eyebrow="Calendario legal" title="Lo que cumple plazo en los próximos seis meses" foot="Al cumplir el plazo se puede alegar caducidad o prescripción, si la autoridad no decidió o no notificó el cobro a tiempo.">
        {vence.some(item => item.total > 0)
          ? <Columnas items={vence} leyenda={{ todo: "Un año sin decisión", parte: "Tres años sin mandamiento de pago" }} />
          : <p className="panel__lead">Ningún comparendo cumple uno o tres años en los próximos seis meses.</p>}
      </Panel>
      <Panel eyebrow="Antigüedad" title="Deuda por edad de la infracción">
        <Barras items={data.antiguedad.map(item => ({ clave: item.clave, etiqueta: ANTIGUEDAD[item.clave], valor: item.valor, texto: formatMoneyShort(item.valor), sub: formatNumber(item.total) }))} />
      </Panel>
    </div>
  );
}

export function Gestion({ data }: { data: Datos }) {
  const g = data.gestion, r = data.respuestas;
  const etapas = [
    { clave: "sin", etiqueta: "Pendientes sin gestión", valor: g.sinGestion, href: "/peticiones", nota: "Aún sin derecho de petición" },
    { clave: "gen", etiqueta: "Con documento por enviar", valor: g.generados, href: "/peticiones?ver=generado", nota: plural(g.docsGenerados, "documento generado", "documentos generados") },
    { clave: "seg", etiqueta: "Con derecho de petición enviado", valor: g.seguimiento, href: "/comparendos", nota: "En seguimiento" },
    { clave: "ok", etiqueta: "Exitosos confirmados", valor: g.exitosos, href: "/comparendos?estado=retirado", nota: `${percent(g.exitosos, g.seguimiento)} de los enviados` },
    { clave: "conf", etiqueta: "Exitosos por confirmar", valor: g.porConfirmar, href: "/comparendos?estado=por_confirmar", nota: "Dejaron de figurar; falta verificar el pago o la vía" },
    { clave: "pag", etiqueta: "Pagados", valor: g.pagados, href: "/pagos", nota: "Salieron por pago" },
  ].filter(item => item.valor > 0 || ["sin", "seg", "ok"].includes(item.clave));
  return (
    <>
      <div className="board-grid board-grid--wide">
        <Panel
          eyebrow="Gestión jurídica"
          title="En qué etapa está cada comparendo"
          foot={r.enviadas > 0 && (
            <>De {plural(r.enviadas, "derecho de petición enviado", "derechos de petición enviados")} desde la plataforma, {plural(r.respondidas, "tiene", "tienen")} respuesta ({formatNumber(r.aTiempo)} dentro del término)
              {r.vencidas > 0 ? <> y <Link href="/peticiones?ver=enviado&plazo=vencidas" className="text-link">{plural(r.vencidas, "tiene", "tienen")} el término vencido sin respuesta</Link>.</> : "."}</>
          )}
        >
          <Embudo items={etapas} />
        </Panel>
        <Panel eyebrow="Argumentos" title="Qué se alega en los documentos">
          {data.argumentos.length > 0
            ? <Barras items={data.argumentos.map(item => ({ clave: item.id, etiqueta: `${item.letra}. ${item.corto}`, valor: item.total, texto: formatNumber(item.total), sub: formatMoneyShort(item.valor), href: `/peticiones?${new URLSearchParams({ ver: "generado", arg: item.id })}` }))} />
            : <p className="panel__lead">Aún no se han generado derechos de petición en la plataforma.</p>}
        </Panel>
      </div>
      {data.exito.length > 0 && (
        <Panel eyebrow="Resultado" title="Éxito del derecho de petición por autoridad" foot="Autoridades con cinco o más comparendos enviados. La parte oscura de la barra son los exitosos.">
          <Barras items={data.exito.map(item => ({ clave: item.clave, etiqueta: item.nombre, nota: item.dias === null ? null : `${formatNumber(item.dias)} días en promedio hasta el resultado`, valor: item.enviados, parte: item.exitosos, texto: percent(item.exitosos, item.enviados), sub: `${formatNumber(item.exitosos)} de ${formatNumber(item.enviados)}`, href: `/comparendos?${new URLSearchParams({ secretaria: item.nombre })}` }))} />
        </Panel>
      )}
    </>
  );
}

export function Vehiculos({ data, verPlaca }: { data: Datos; verPlaca: (placa: string) => void }) {
  const c = data.concentracion;
  return (
    <Panel eyebrow="Por vehículo" title="Vehículos con más deuda" foot={`${plural(c.reincidentes, "vehículo tiene", "vehículos tienen")} tres o más comparendos pendientes${c.placas >= 10 ? `; el 10 % de los vehículos concentra el ${percent(c.decil, c.total)} del valor` : ""}.`}>
      <ol className="rank">
        {data.placas.map((item, index) => (
          <li key={item.clave}>
            <button type="button" className="rank__row" onClick={() => verPlaca(item.clave)} title={`Ver la ficha de ${item.clave}`}>
              <span className="rank__pos" aria-hidden="true">{index + 1}</span>
              <span className="rank__name"><b>{item.clave}</b><small>{plural(item.total, "comparendo", "comparendos")} ante {plural(item.autoridades, "autoridad", "autoridades")}</small></span>
              <span className="rank__bar" aria-hidden="true"><i style={{ width: `${Math.max(2, (item.valor / Math.max(1, data.placas[0].valor)) * 100)}%` }} /></span>
              <strong>{formatMoney(item.valor)}</strong>
            </button>
          </li>
        ))}
      </ol>
    </Panel>
  );
}
