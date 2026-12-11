"use client";

import { useState } from "react";
import Link from "next/link";
import { InlineAlert } from "@flit/ui";
import { ChipFiltro, CHIPS_FILTRO_FILA_CLS } from "@flit/ui/ChipsFiltro";
import { Cargador } from "@flit/ui/Loader";
import { TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { BarrasSimples } from "@/components/inicio/BarrasSimples";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { VerComoTabla } from "@/components/reportes/gerente/VerComoTabla";
import { formatoPesos } from "@/lib/format/date";
import type { OperacionGerente } from "@/lib/gerente";
import { hrefBandeja, pesosCorto } from "@/lib/reportes";
import type { Carga } from "@/lib/useCarga";

const n = (x: number) => x.toLocaleString("es-CO");
const comparendos = (x: number) => `${n(x)} ${x === 1 ? "comparendo" : "comparendos"}`;
export const DIAS = ["Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo"];
const DIAS_CORTOS = ["Lun", "Mar", "Mié", "Jue", "Vie", "Sáb", "Dom"];
const FRANJAS = [0, 3, 6, 9, 12, 15, 18, 21];
const franja = (h: number) => `${h} a ${h + 3} h`;

/** La celda con más infracciones del mapa: «viernes de 15 a 18 h». null si no hay ninguna. */
export function picoHoraDia(celdas: number[][]): { dia: number; franja: number; cantidad: number } | null {
  let pico: { dia: number; franja: number; cantidad: number } | null = null;
  celdas.forEach((fila, d) => fila.forEach((c, f) => { if (c > 0 && (!pico || c > pico.cantidad)) pico = { dia: d, franja: f, cantidad: c }; }));
  return pico;
}

/** Mapa de calor hora × día con tokens del kit (sin hex): más oscuro = más infracciones. Los datos completos van en la tabla. */
function MapaHoraDia({ celdas, sinHora }: { celdas: number[][]; sinHora: number }) {
  const maximo = Math.max(1, ...celdas.flat());
  const pico = picoHoraDia(celdas);
  const resumen = pico
    ? `Mapa de infracciones por día y franja de 3 horas. Más infracciones: ${DIAS[pico.dia].toLowerCase()} de ${franja(FRANJAS[pico.franja])} (${n(pico.cantidad)}).`
    : "Sin infracciones con hora registrada.";
  if (!pico) return <p className="text-sm text-[color:var(--di-text-tertiary)]">Ningún comparendo pendiente tiene hora registrada.</p>;
  return (
    <div className="grid grid-cols-1 gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)] lg:items-start">
      <div role="img" aria-label={resumen} className="grid grid-cols-[2.5rem_repeat(8,minmax(0,1fr))] items-center gap-[3px] text-[0.6875rem]" data-testid="mapa-hora-dia">
        <span />
        {FRANJAS.map((h) => (
          <span key={h} className="text-center text-[color:var(--di-text-tertiary)]" aria-hidden="true">
            {h} h
          </span>
        ))}
        {celdas.map((fila, d) => (
          <div key={DIAS[d]} className="contents" aria-hidden="true">
            <span className="text-[color:var(--di-text-tertiary)]">{DIAS_CORTOS[d]}</span>
            {fila.map((c, f) => (
              <span
                key={FRANJAS[f]}
                title={`${DIAS[d]}, ${franja(FRANJAS[f])}: ${n(c)}`}
                className="h-6 rounded"
                style={{ background: `color-mix(in srgb, var(--kit-azul) ${Math.round((c / maximo) * 100)}%, var(--kit-hover))` }}
              />
            ))}
          </div>
        ))}
      </div>
      {/* La lectura: al lado del mapa en pantallas anchas, debajo en móvil (forma, Samuel). */}
      <div className="flex min-w-0 flex-col gap-1">
        <p className="m-0 text-[0.8125rem] text-[color:var(--di-text-secondary)]">{resumen.replace("Mapa de infracciones por día y franja de 3 horas. ", "")}</p>
        {sinHora > 0 && <p className="m-0 text-xs text-[color:var(--di-text-tertiary)]">{comparendos(sinHora)} sin hora registrada no entran en el mapa.</p>}
        <VerComoTabla
        titulo="Infracciones por día y franja de 3 horas"
        columnas={[{ titulo: "Día" }, ...FRANJAS.map((h) => ({ titulo: franja(h), numero: true }))]}
        filas={celdas.map((fila, d) => ({ clave: DIAS[d], celdas: [DIAS[d], ...fila.map(n)] }))}
        />
      </div>
    </div>
  );
}

/**
 * Lo nuevo de Reportes › Gestión (Epic #14971, `GET /reportes/gerente/operacion`): infracciones más costosas, lo que no
 * tiene fecha de notificación y cuándo ocurren. No reemplaza ninguna cifra de la pestaña: va debajo, y si falla, lo de
 * siempre sigue igual.
 */
export function GestionGerente({ carga, corte, empresa }: { carga: Carga<OperacionGerente>; corte: Record<string, string>; empresa: string | null }) {
  const [porValor, setPorValor] = useState(true);
  const bandeja = (q: Record<string, string>) => hrefBandeja({ ...q, ...corte }, { empresa, origen: "reportes" });
  if (carga.estado === "loading")
    return (
      <div className="flex min-h-64 items-center justify-center" role="status" aria-label="Cargando las infracciones más costosas y cuándo ocurren">
        <Cargador />
      </div>
    );
  if (carga.estado === "error")
    return (
      <InlineAlert tone="error" compact>
        No se pudieron cargar las infracciones más costosas, lo que no tiene notificación ni cuándo ocurren. {carga.error}{" "}
        <button type="button" className="font-semibold underline" onClick={carga.recargar}>
          Reintentar
        </button>
      </InlineAlert>
    );
  const g = carga.datos;
  if (!g) return null;
  const conPesos = g.infraccionesCostosas.some((i) => i.valor !== null);
  const valorDe = conPesos && porValor;
  const infracciones = [...g.infraccionesCostosas].sort((a, b) => (valorDe ? (b.valor ?? 0) - (a.valor ?? 0) : b.cantidad - a.cantidad));
  return (
    <>
      {/* Forma (Samuel): cada panel a todo el ancho; «Sin fecha de notificación» es una tarjeta de la fila de arriba. */}
        <PanelInicio
          titulo="Infracciones más costosas"
          subtitulo="Las diez que más deuda suman. Cada una abre la bandeja con sus comparendos sin pagar."
          icono="alerta"
          data-testid="infracciones-costosas"
          accion={
            conPesos ? (
              <div className={CHIPS_FILTRO_FILA_CLS} role="group" aria-label="Ordenar las infracciones">
                <ChipFiltro etiqueta="Ordenar por valor" activo={porValor} onClick={() => setPorValor(true)} />
                <ChipFiltro etiqueta="Ordenar por cantidad" activo={!porValor} onClick={() => setPorValor(false)} />
              </div>
            ) : undefined
          }
        >
          <BarrasSimples
            color="var(--kit-naranja)"
            vacio="Sin infracciones pendientes."
            filas={infracciones.map((i) => ({
              clave: i.codigo,
              etiqueta: (
                <>
                  <span className="font-semibold">{i.codigo}</span> <span className="text-[color:var(--di-text-secondary)]">{i.descripcion}</span>
                </>
              ),
              titulo: `${i.codigo} ${i.descripcion}`,
              valor: valorDe ? (i.valor ?? 0) : i.cantidad,
              cifra: i.valor === null ? n(i.cantidad) : valorDe ? `${pesosCorto(i.valor)} · ${n(i.cantidad)}` : `${n(i.cantidad)} · ${pesosCorto(i.valor)}`,
              href: i.cantidad > 0 ? bandeja({ codigoInfraccion: i.codigo, pagado: "false" }) : undefined,
              ariaLabel: `${i.codigo} ${i.descripcion}: ${comparendos(i.cantidad)}${i.valor === null ? "" : ` por ${formatoPesos(i.valor)}`}. Ver en la bandeja`,
            }))}
          />
          <VerComoTabla
            titulo="Infracciones más costosas"
            columnas={[{ titulo: "Código" }, { titulo: "Descripción" }, { titulo: "Comparendos", numero: true }, ...(conPesos ? [{ titulo: "Valor", numero: true }] : [])]}
            filas={infracciones.map((i) => ({
              clave: i.codigo,
              celdas: [i.codigo, i.descripcion, n(i.cantidad), ...(conPesos ? [formatoPesos(i.valor)] : [])],
              href: i.cantidad > 0 ? bandeja({ codigoInfraccion: i.codigo, pagado: "false" }) : undefined,
              ariaLabel: `${i.codigo}: ${comparendos(i.cantidad)}. Ver en la bandeja`,
            }))}
          />
        </PanelInicio>

          <PanelInicio titulo="Cuándo ocurren" subtitulo="Infracciones pendientes por día y franja de 3 horas. Más oscuro = más infracciones." icono="reloj" data-testid="hora-dia">
            <MapaHoraDia celdas={g.horaDia.celdas} sinHora={g.horaDia.sinHora} />
          </PanelInicio>
    </>
  );
}

/**
 * «Sin fecha de notificación» como tarjeta de la fila de arriba de Gestión (forma, Samuel: es una sola cifra). Mientras
 * carga ocupa su sitio con «—»; si falló no aparece (el aviso con «Reintentar» va con los paneles nuevos).
 */
export function TarjetaSinNotificacion({ carga, corte, empresa }: { carga: Carga<OperacionGerente>; corte: Record<string, string>; empresa: string | null }) {
  if (carga.estado === "error") return null;
  const sn = carga.estado === "ready" ? carga.datos?.sinNotificacion : undefined;
  const enlaza = !!sn && sn.cantidad > 0;
  return (
    <TarjetaMetrica
      etiqueta="Sin fecha de notificación"
      cifra={sn ? n(sn.cantidad) : "—"}
      pie={!sn ? "Sin notificación no arrancan los plazos" : sn.valor === null ? "No reciben DP automático" : `${pesosCorto(sn.valor)} · no reciben DP automático`}
      colorCifra={sn && sn.cantidad === 0 ? "var(--di-text-tertiary)" : undefined}
      href={enlaza ? hrefBandeja({ estadoLegal: "SinNotificar", pagado: "false", ...corte }, { empresa, origen: "reportes" }) : undefined}
      enlace={Link}
      aria-label={enlaza ? `${comparendos(sn!.cantidad)} sin fecha de notificación${sn!.valor === null ? "" : ` por ${formatoPesos(sn!.valor)}`}. Ver en la bandeja` : undefined}
      data-testid="sin-notificacion"
    />
  );
}
