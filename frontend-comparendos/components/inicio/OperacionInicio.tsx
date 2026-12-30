"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { ChipFiltro, EMBUDO_CLS } from "@flit/ui/ChipsFiltro";
import { METRICAS_GRID_CLS, TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { BarrasSimples } from "@/components/inicio/BarrasSimples";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { VerComoTabla } from "@/components/reportes/gerente/VerComoTabla";
import { formatoPesos } from "@/lib/format/date";
import { etiquetaMes, formatoTasa, hrefBandeja, hrefTramo, PASOS_GESTION, pesosCorto, queryCalendario, queryPasoGestion, textoEnCartas, type Cifra, type Operacion } from "@/lib/reportes";

const n = (x: number) => x.toLocaleString("es-CO");
const comparendos = (x: number) => `${n(x)} ${x === 1 ? "comparendo" : "comparendos"}`;
/** «· $ 3,8 M» solo si el usuario ve pesos. */
const conPesos = (v: number | null) => (v === null ? "" : ` · ${pesosCorto(v)}`);

function Evitable({ etiqueta, cifra, pie, href }: { etiqueta: string; cifra: Cifra; pie: string; href?: string }) {
  const enlaza = !!href && cifra.cantidad > 0;
  return (
    <TarjetaMetrica
      etiqueta={etiqueta}
      href={enlaza ? href : undefined}
      enlace={Link}
      aria-label={enlaza ? `${etiqueta}: ${comparendos(cifra.cantidad)}${cifra.valor === null ? "" : ` por un valor de ${formatoPesos(cifra.valor)}`}. Ver en la bandeja` : undefined}
      cifra={n(cifra.cantidad)}
      colorCifra={cifra.cantidad === 0 ? "var(--di-text-tertiary)" : "var(--badge-warning-fg)"}
      title={cifra.valor === null ? undefined : `Valor de esos comparendos: ${formatoPesos(cifra.valor)}`}
      pie={`${pie}${conPesos(cifra.valor)}`}
    />
  );
}

/** Periodo de imposición y NIT de Gestión, en los parámetros de la bandeja: cada cifra abre la bandeja con su mismo corte. */
export interface CorteBandeja {
  imposicionDesde?: string;
  imposicionHasta?: string;
  nits?: string;
}

const conCorte = (query: Record<string, string>, corte: CorteBandeja): Record<string, string> => {
  const q: Record<string, string> = { ...query };
  for (const [k, v] of Object.entries(corte)) if (v) q[k] = v;
  return q;
};

/** Un tramo de antigüedad cortado además por el periodo de Gestión (la intersección de los dos rangos de imposición). */
function hrefTramoConCorte(
  t: { desde: string | null; hasta: string | null },
  empresa: string | null,
  corte: CorteBandeja,
  origen?: "inicio" | "reportes",
): string | null {
  if (!t.desde && !t.hasta) return null;
  const mayor = (a: string | null | undefined, b: string | null | undefined) => (!a ? (b ?? null) : !b ? a : a > b ? a : b);
  const menor = (a: string | null | undefined, b: string | null | undefined) => (!a ? (b ?? null) : !b ? a : a < b ? a : b);
  const desde = mayor(t.desde, corte.imposicionDesde);
  const hasta = menor(t.hasta, corte.imposicionHasta);
  if (!corte.imposicionDesde && !corte.imposicionHasta && !corte.nits) return hrefTramo(t, empresa, origen);
  const q: Record<string, string> = { pagado: "false" };
  if (desde) q.imposicionDesde = desde;
  if (hasta) q.imposicionHasta = hasta;
  if (corte.nits) q.nits = corte.nits;
  return hrefBandeja(q, { empresa, origen });
}

export interface OperacionInicioProps {
  o: Operacion;
  empresa: string | null;
  /**
   * Decisión 1 de Reportes 2.0: quien tiene el módulo de reportes ve en el Inicio solo el embudo y el calendario legal; lo
   * demás (vehículos, infracciones, evitables, antigüedad y DP por organismo) vive en Reportes › Gestión. Quien no tiene el
   * módulo no puede abrir Gestión y conserva todo aquí.
   */
  recorte?: boolean;
  /** Enlace «Ver en Reportes» del recorte (ya con la empresa del SuperAdmin). */
  hrefReportes?: string;
  corte?: CorteBandeja;
  /**
   * En Reportes › Gestión no se muestra la tasa del embudo (estado actual de los comparendos): la tasa de éxito de Reportes
   * es la canónica de la pestaña DP y del Resumen, y dos porcentajes con el mismo nombre confunden (REX).
   */
  sinTasa?: boolean;
  /** Epic #14971: de dónde salen los enlaces a la bandeja, para que ella lo diga («inicio» o «reportes»). */
  origen?: "inicio" | "reportes";
  /** «Ver todo en Reportes» de los bloques que vuelven al Inicio (la pestaña Vehículos). */
  hrefVehiculos?: string;
  /** Epic #14971 (Gestión): la parte de la deuda que suma el 10 % de los vehículos, 0–1. Va junto a la de cantidad. */
  concentracionValor?: number | null;
}

/**
 * La lente de operación de la gestora (rediseño R2, GET /comparendos/operacion; en Reportes › Gestión, GET /reportes/gestion):
 * gestión, vehículos que más repiten, lo que se pudo evitar, calendario legal, antigüedad y DP por organismo. Sin el módulo
 * no hay pesos. Cada cifra que tiene filtro en la bandeja lleva a ella.
 */
export function OperacionInicio({ o, empresa, recorte = false, hrefReportes, corte = {}, sinTasa = false, origen, hrefVehiculos, concentracionValor = null }: OperacionInicioProps) {
  const router = useRouter();
  const v = o.vehiculos;
  const pendientes = o.resumen.pendientes;
  const evitables = o.evitables.soat.cantidad + o.evitables.tecnicoMecanica.cantidad;
  const bandeja = (query: Record<string, string>) => hrefBandeja(conCorte(query, corte), { empresa, origen });
  const verEnReportes = hrefReportes ? (
    <Link
      href={hrefReportes}
      data-testid="ver-en-reportes"
      className="text-sm font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]"
    >
      Ver en Reportes
    </Link>
  ) : undefined;
  const calendarioLegal = (
    <PanelInicio
      titulo="Calendario legal"
      subtitulo="Lo que caduca (un año sin decisión) o prescribe (tres años sin cobro) en los próximos seis meses: ahí se puede pedir que no se cobre."
      icono="calendario"
      data-testid="calendario"
    >
      <BarrasSimples
        color="var(--kit-amarillo)"
        vacio="Ningún comparendo caduca ni prescribe en los próximos seis meses."
        filas={o.calendario.map((m) => {
          const total = m.caducan + m.prescriben;
          // Epic #14971: cada parte abre la bandeja con su rango (un enlace no puede pedir «caduca o prescribe»). El corte
          // de Gestión (imposición y NIT) va también en el enlace, igual que lo aplica la API a los pendientes.
          const parte = (cantidad: number, tipo: "caducidad" | "prescripcion", texto: string) =>
            cantidad > 0 ? (
              <Link
                href={bandeja(queryCalendario(m.periodo, o.hoy, tipo))}
                aria-label={`${n(cantidad)} ${texto} en ${etiquetaMes(m.periodo)}. Ver en la bandeja`}
                className="inline-flex items-center font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)] max-sm:min-h-11"
              >
                {n(cantidad)} {texto}
              </Link>
            ) : (
              <span>
                {n(cantidad)} {texto}
              </span>
            );
          return {
            clave: m.periodo,
            etiqueta: <span className="capitalize">{etiquetaMes(m.periodo)}</span>,
            valor: total,
            cifra: `${n(total)}${conPesos(m.valor ?? null)}`,
            detalle: (
              <span className="inline-flex flex-wrap items-center gap-x-1">
                {parte(m.caducan, "caducidad", "caducan")}
                <span aria-hidden="true">·</span>
                {parte(m.prescriben, "prescripcion", "prescriben")}
              </span>
            ),
          };
        })}
      />
      <VerComoTabla
        titulo="Calendario legal"
        columnas={[{ titulo: "Mes" }, { titulo: "Caducan", numero: true }, { titulo: "Prescriben", numero: true }, ...(o.conValores ? [{ titulo: "Valor", numero: true }] : [])]}
        filas={o.calendario.map((m) => ({
          clave: m.periodo,
          celdas: [etiquetaMes(m.periodo), n(m.caducan), n(m.prescriben), ...(o.conValores ? [formatoPesos(m.valor ?? null)] : [])],
        }))}
      />
    </PanelInicio>
  );
  return (
    <>
      <PanelInicio
        titulo="Gestión de los comparendos"
        subtitulo={sinTasa || o.gestion.tasaExito === null ? "Cada paso abre la bandeja con ese estado." : `De lo que ya tuvo respuesta, ${formatoTasa(o.gestion.tasaExito)} salió favorable.`}
        icono="procesos"
        accion={verEnReportes}
        data-testid="gestion"
      >
        <div role="group" aria-label="Gestión de los comparendos" className={EMBUDO_CLS}>
          {o.gestion.pasos.map((p) => (
            <ChipFiltro
              key={p.estadoProceso}
              cifra={n(p.cantidad)}
              etiqueta={PASOS_GESTION[p.estadoProceso] ?? p.estadoProceso}
              activo={false}
              disabled={p.cantidad === 0}
              aria-label={`${PASOS_GESTION[p.estadoProceso] ?? p.estadoProceso}: ${comparendos(p.cantidad)}. Ver en la bandeja`}
              onClick={() => router.push(bandeja(queryPasoGestion(p.estadoProceso)))}
            />
          ))}
        </div>
      </PanelInicio>

      {recorte ? (
        // Forma (Samuel): calendario y placas lado a lado con el mismo alto; lo evitable, a todo el ancho y compacto.
        <>
        <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
          {calendarioLegal}

          {/* Epic #14971: vuelven las placas y lo evitable (los datos ya llegan aquí); el resto sigue en Reportes. */}
            <PanelInicio
              titulo="Placas que más deben"
              subtitulo={
                (o.placasPorValor ?? []).length === 0
                  ? "Ningún vehículo con comparendos pendientes."
                  : `${n(v.conTresOMas)} ${v.conTresOMas === 1 ? "vehículo tiene" : "vehículos tienen"} tres o más pendientes.`
              }
              icono="carro"
              data-testid="placas-valor"
            >
              <BarrasSimples
                vacio="Sin placas con deuda pendiente."
                filas={(o.placasPorValor ?? []).slice(0, 5).map((x) => ({
                  clave: x.placa,
                  etiqueta: <span className="font-semibold tracking-wide">{x.placa}</span>,
                  // Ordenadas por valor: la barra mide pesos (o la cantidad si no los ve).
                  valor: x.valor ?? x.cantidad,
                  cifra: x.valor === null ? comparendos(x.cantidad) : pesosCorto(x.valor),
                  detalle: `${comparendos(x.cantidad)} · ${x.organismos === 0 ? "organismo sin identificar" : `${n(x.organismos)} ${x.organismos === 1 ? "organismo" : "organismos"}`}`,
                  href: bandeja({ placas: x.placa, pagado: "false" }),
                  ariaLabel: `${x.placa}: ${comparendos(x.cantidad)}${x.valor === null ? "" : ` por ${formatoPesos(x.valor)}`}. Ver en la bandeja`,
                }))}
              />
            </PanelInicio>
        </div>
            <PanelInicio
              titulo="Lo que se pudo evitar"
              subtitulo={pendientes === 0 ? "Sin comparendos pendientes." : `${comparendos(evitables)} por SOAT o técnico-mecánica vencidos.`}
              icono="escudo"
              accion={
                hrefVehiculos ? (
                  <Link
                    href={hrefVehiculos}
                    data-testid="ver-todo-en-reportes"
                    className="inline-flex min-h-11 items-center text-sm font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]"
                  >
                    Ver todo en Reportes
                  </Link>
                ) : undefined
              }
              data-testid="evitables"
            >
              <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                <Evitable etiqueta="SOAT vencido (D02)" cifra={o.evitables.soat} pie="Seguro obligatorio" href={bandeja({ codigoInfraccion: "D02", pagado: "false" })} />
                <Evitable
                  etiqueta="Técnico-mecánica (C35)"
                  cifra={o.evitables.tecnicoMecanica}
                  pie="Revisión vencida"
                  href={bandeja({ codigoInfraccion: "C35", pagado: "false" })}
                />
              </div>
            </PanelInicio>
          </>

      ) : (
        <>
      <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
        <PanelInicio
          titulo="Vehículos que más repiten"
          subtitulo={
            v.top.length === 0
              ? "Ningún vehículo con comparendos pendientes."
              : `${n(v.conTresOMas)} ${v.conTresOMas === 1 ? "vehículo tiene" : "vehículos tienen"} tres o más pendientes${
                  v.concentracionDiezPorCiento === null ? "" : `; el 10 % de los vehículos suma el ${formatoTasa(v.concentracionDiezPorCiento)} de los comparendos`
                }${
                  // Epic #14971: la cifra por valor va al lado; la de cantidad no se toca.
                  concentracionValor === null ? "" : ` y el ${formatoTasa(concentracionValor)} de la deuda`
                }.`
          }
          icono="carro"
          data-testid="vehiculos"
        >
          <BarrasSimples
            filas={v.top.map((x) => ({
              clave: x.placa,
              etiqueta: <span className="font-semibold tracking-wide">{x.placa}</span>,
              valor: x.cantidad,
              cifra: comparendos(x.cantidad),
              detalle: `${x.organismos === 0 ? "Organismo sin identificar" : `Ante ${n(x.organismos)} ${x.organismos === 1 ? "organismo" : "organismos"}`}${conPesos(x.valor)}`,
              // pagado=false: la cifra son sus pendientes, y la bandeja debe mostrar los mismos.
              href: bandeja({ placas: x.placa, pagado: "false" }),
              ariaLabel: `${x.placa}: ${comparendos(x.cantidad)}${x.organismos === 0 ? "" : ` ante ${n(x.organismos)} ${x.organismos === 1 ? "organismo" : "organismos"}`}${x.valor === null ? "" : `, por un valor de ${formatoPesos(x.valor)}`}. Ver en la bandeja`,
            }))}
          />
        </PanelInicio>

        <PanelInicio
          titulo="Lo que se pudo evitar"
          subtitulo={
            pendientes === 0 ? "Sin comparendos pendientes." : `${comparendos(evitables)} pendientes por SOAT o técnico-mecánica vencidos: se evitan con la flota al día.`
          }
          icono="escudo"
          data-testid="evitables"
        >
          <div className="flex flex-col gap-5">
            <div className={METRICAS_GRID_CLS}>
              <Evitable etiqueta="SOAT vencido (D02)" cifra={o.evitables.soat} pie="Seguro obligatorio" href={bandeja({ codigoInfraccion: "D02", pagado: "false" })} />
              <Evitable
                etiqueta="Técnico-mecánica (C35)"
                cifra={o.evitables.tecnicoMecanica}
                pie="Revisión vencida"
                href={bandeja({ codigoInfraccion: "C35", pagado: "false" })}
              />
            </div>
            <div>
              <h3 className="mb-2 text-sm font-semibold text-[color:var(--di-text-primary)]">Infracciones más frecuentes</h3>
              <BarrasSimples
                color="var(--kit-naranja)"
                vacio="Sin infracciones pendientes."
                filas={o.infracciones.map((i) => ({
                  clave: i.codigo,
                  etiqueta: (
                    <>
                      <span className="font-semibold">{i.codigo}</span> <span className="text-[color:var(--di-text-secondary)]">{i.descripcion}</span>
                    </>
                  ),
                  valor: i.cantidad,
                  titulo: `${i.codigo} ${i.descripcion}`,
                  cifra: `${n(i.cantidad)}${conPesos(i.valor)}`,
                }))}
              />
            </div>
          </div>
        </PanelInicio>
      </div>

      <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
        {calendarioLegal}

        <PanelInicio titulo="Antigüedad de lo pendiente" subtitulo="Hace cuánto ocurrió la infracción. Cada tramo abre la bandeja." icono="reloj" data-testid="antiguedad">
          <BarrasSimples
            color="var(--kit-gris)"
            filas={o.antiguedad.map((t) => {
              // «Sin fecha de imposición» no tiene filtro en la bandeja: ni enlace ni «Ver en la bandeja».
              const href = t.cantidad > 0 ? (hrefTramoConCorte(t, empresa, corte, origen) ?? undefined) : undefined;
              return {
                clave: t.tramo,
                etiqueta: t.tramo,
                valor: t.cantidad,
                cifra: `${n(t.cantidad)}${conPesos(t.valor)}`,
                href,
                ariaLabel: href ? `${t.tramo}: ${comparendos(t.cantidad)}${t.valor === null ? "" : `, por un valor de ${formatoPesos(t.valor)}`}. Ver en la bandeja` : undefined,
              };
            })}
          />
        </PanelInicio>
      </div>

      <PanelInicio
        titulo="Derechos de petición por organismo"
        subtitulo="Todo lo enviado, también de comparendos ya pagados o cerrados: cuántos salieron favorables y cuánto tardan en responder."
        icono="documento"
        data-testid="dp-organismos"
      >
        <BarrasSimples
          color="var(--kit-verde)"
          vacio="Todavía no se han enviado derechos de petición."
          filas={o.dpPorOrganismo.map((d) => ({
            clave: d.organismoId ?? "sin-organismo",
            etiqueta: d.nombre,
            valor: d.enviados,
            cifra: `${n(d.favorables)} de ${n(d.enviados)} favorables`,
            // «40 enviados en 3 cartas · 12 con respuesta · 9 días en promedio».
            detalle: [
              textoEnCartas(d.enviados, d.cartas) && `${n(d.enviados)} enviados ${textoEnCartas(d.enviados, d.cartas)}`,
              d.respondidos === 0 ? "Sin respuestas todavía" : `${n(d.respondidos)} con respuesta`,
              d.respondidos > 0 && d.diasPromedio !== null && `${String(d.diasPromedio).replace(".", ",")} días en promedio`,
            ].filter(Boolean).join(" · "),
            // Solo el NIT: la cifra se cortó por fecha de radicación, no de imposición (REX); la bandeja no filtra por radicación.
            // activos=todos: la cifra cuenta también los DP de comparendos inactivos (p. ej. los que desaparecieron de la fuente)
            // y la bandeja, por defecto, solo muestra activos (bug #14725).
            href: d.organismoId ? hrefBandeja(conCorte({ organismos: d.organismoId, conDp: "true", activos: "todos" }, { nits: corte.nits }), { empresa, origen }) : undefined,
            // La bandeja muestra activos e inactivos con DP; el corte por fecha de radicación no se puede reproducir allí.
            ariaLabel: `${d.nombre}: ${n(d.favorables)} de ${n(d.enviados)} derechos de petición favorables. Ver sus comparendos con DP en la bandeja`,
          }))}
        />
      </PanelInicio>
        </>
      )}
    </>
  );
}
