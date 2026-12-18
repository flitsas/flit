"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { cargarMonitores, nombreMes, porcentaje, TRAMOS, type MonitorDocumento, type Monitores } from "@/lib/flota/monitores";
import { MOTIVO_SIN_CIFRAS, pesos, textoImpuesto } from "@/lib/flota/pilares";

type Pestana = "resumen" | "soat" | "rtm" | "comparendos" | "impuesto";
const PESTANAS: { clave: Pestana; etiqueta: string }[] = [
  { clave: "resumen", etiqueta: "Resumen" },
  { clave: "soat", etiqueta: "SOAT" },
  { clave: "rtm", etiqueta: "Revisión técnico-mecánica" },
  { clave: "comparendos", etiqueta: "Comparendos" },
  { clave: "impuesto", etiqueta: "Impuesto vehicular" },
];

function Barras({ datos, total }: { datos: { etiqueta: string; valor: number }[]; total: number }) {
  return (
    <ul className="flex flex-col gap-2" aria-label="Distribución">
      {datos.map((d) => (
        <li key={d.etiqueta} className="grid grid-cols-[9rem_1fr_6rem] items-center gap-3 text-sm">
          <span>{d.etiqueta}</span>
          <span className="h-3 rounded bg-[color:var(--di-surface-sunken,#eee)]" role="presentation">
            <span className="block h-3 rounded bg-[color:var(--di-accent,#0b3d6e)]" style={{ width: `${porcentaje(d.valor, total)}%` }} />
          </span>
          <span className="text-right tabular-nums">{d.valor.toLocaleString("es-CO")} · {porcentaje(d.valor, total)}%</span>
        </li>
      ))}
    </ul>
  );
}

function Documento({ nombre, m, total }: { nombre: string; m: MonitorDocumento; total: number }) {
  return (
    <div className="flex flex-col gap-6">
      <section aria-label={`Estado del ${nombre}`}>
        <h3 className="mb-2 font-semibold">Estado de {nombre}</h3>
        <Barras total={total} datos={TRAMOS.map((t) => ({ etiqueta: t.etiqueta, valor: m.distribucion[t.clave] }))} />
      </section>
      <section aria-label="Vencimientos por mes">
        <h3 className="mb-2 font-semibold">Vencen en los próximos meses</h3>
        <Barras total={Math.max(...m.meses.map((x) => x.vencen), 1)} datos={m.meses.map((x) => ({ etiqueta: nombreMes(x.mes), valor: x.vencen }))} />
      </section>
      <section aria-label="Próximos vencimientos">
        <h3 className="mb-2 font-semibold">Placas más urgentes</h3>
        {m.proximas.length === 0 ? <p className="text-sm">Sin fechas cargadas.</p> : (
          <ul className="flex flex-col gap-1 text-sm">
            {m.proximas.map((p) => (
              <li key={p.placa} className="flex items-center gap-3">
                <Link className="font-medium underline" href={`/activos/vehiculo/${p.placa}`}>{p.placa}</Link>
                <span>{p.vence}</span>
                <StatusBadge tone={(p.dias ?? 0) < 0 ? "danger" : (p.dias ?? 0) <= 30 ? "warning" : "success"} label={(p.dias ?? 0) < 0 ? `Vencido hace ${-(p.dias ?? 0)} d` : `En ${p.dias} d`} />
              </li>
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}

function SinPilar({ estado, apagado }: { estado: string | null; apagado: boolean }) {
  const texto = apagado ? "Este monitor no está activo todavía para tu compañía." : MOTIVO_SIN_CIFRAS[(estado ?? "no_disponible") as keyof typeof MOTIVO_SIN_CIFRAS] ?? "No disponible";
  return <p className="text-sm" role="status">{texto}. No significa que no haya registros: hoy no hay información para mostrar.</p>;
}

/** /monitores : cinco monitores de la flota (resumen, SOAT, revisión, comparendos e impuesto) con lo que Flotas ya sabe de cada placa. */
export function MonitoresVista() {
  const [datos, setDatos] = useState<Monitores | null>(null);
  const [error, setError] = useState(false);
  const [pestana, setPestana] = useState<Pestana>("resumen");

  useEffect(() => {
    const control = new AbortController();
    cargarMonitores(control.signal).then(setDatos).catch(() => { if (!control.signal.aborted) setError(true); });
    return () => control.abort();
  }, []);

  if (error) return <p role="alert">No se pudieron cargar los monitores. Intenta de nuevo en un momento.</p>;
  const r = datos?.resumen;
  const total = r?.vehiculos ?? 0;

  return (
    <>
      <CabeceraModulo titulo="Monitores" descripcion="Cómo está tu flota hoy: documentos, comparendos e impuesto vehicular." />
      <div role="tablist" aria-label="Monitores" className="mb-4 flex flex-wrap gap-2">
        {PESTANAS.map((p) => (
          <button key={p.clave} role="tab" type="button" aria-selected={pestana === p.clave} onClick={() => setPestana(p.clave)}
            className={`rounded-md border px-3 py-2 text-sm ${pestana === p.clave ? "font-semibold underline" : ""}`}>{p.etiqueta}</button>
        ))}
      </div>
      {!datos ? <p role="status">Cargando…</p> : (
        <div role="tabpanel">
          {datos.truncada && <p className="mb-3 text-sm" role="note">Se muestran las primeras {datos.evaluadas.toLocaleString("es-CO")} placas de tu flota.</p>}
          {pestana === "resumen" && r && (
            <div className="flex flex-col gap-6">
              <section aria-label="Resumen" className={METRICAS_GRID_CLS}>
                <TarjetaMetrica etiqueta="Vehículos" cifra={r.vehiculos} />
                <TarjetaMetrica etiqueta="Con SOAT y revisión al día" cifra={r.alDia} pie={`${porcentaje(r.alDia, total)}% de la flota`} />
                <TarjetaMetrica etiqueta="SOAT vencido" cifra={r.soatVencidos} colorCifra="var(--kit-rojo)" />
                <TarjetaMetrica etiqueta="Revisión vencida" cifra={r.rtmVencidos} colorCifra="var(--kit-rojo)" />
                <TarjetaMetrica etiqueta="Sin ninguna fecha" cifra={r.sinFechas} />
                <TarjetaMetrica etiqueta="Comparendos por pagar" cifra={datos.comparendos?.estado === "ok" ? pesos(datos.comparendos.valor) : "—"} pie={datos.comparendos && datos.comparendos.estado !== "ok" ? MOTIVO_SIN_CIFRAS[datos.comparendos.estado] : undefined} />
                <TarjetaMetrica etiqueta="Vehículos con impuesto en mora" cifra={datos.impuesto?.estado === "ok" ? datos.impuesto.placasConDeuda : "—"} pie={datos.impuesto && datos.impuesto.estado !== "ok" ? MOTIVO_SIN_CIFRAS[datos.impuesto.estado] : undefined} />
              </section>
            </div>
          )}
          {pestana === "soat" && <Documento nombre="SOAT" m={datos.soat} total={total} />}
          {pestana === "rtm" && <Documento nombre="la revisión técnico-mecánica" m={datos.rtm} total={total} />}
          {pestana === "comparendos" && (!datos.comparendos || datos.comparendos.estado !== "ok" ? <SinPilar estado={datos.comparendos?.estado ?? null} apagado={!datos.pilares} /> : (
            <div className="flex flex-col gap-4">
              <div className={METRICAS_GRID_CLS}>
                <TarjetaMetrica etiqueta="Vehículos con pendientes" cifra={datos.comparendos.placasConPendientes} />
                <TarjetaMetrica etiqueta="Valor por pagar" cifra={pesos(datos.comparendos.valor)} />
                <TarjetaMetrica etiqueta="En cobro coactivo" cifra={datos.comparendos.coactivo} colorCifra="var(--kit-rojo)" />
              </div>
              <h3 className="font-semibold">Mayor exposición</h3>
              <ul className="flex flex-col gap-1 text-sm">
                {datos.comparendos.placas.map((p) => (
                  <li key={p.placa} className="flex items-center gap-3">
                    <Link className="font-medium underline" href={`/activos/vehiculo/${p.placa}`}>{p.placa}</Link>
                    <span>{p.pendientes} pendientes · {pesos(p.valor)}</span>
                    {p.coactivo > 0 && <StatusBadge tone="danger" label={`${p.coactivo} en coactivo`} />}
                  </li>
                ))}
              </ul>
            </div>
          ))}
          {pestana === "impuesto" && (!datos.impuesto || datos.impuesto.estado !== "ok" ? <SinPilar estado={datos.impuesto?.estado ?? null} apagado={!datos.pilares} /> : (
            <div className="flex flex-col gap-4">
              <div className={METRICAS_GRID_CLS}>
                <TarjetaMetrica etiqueta="Vehículos con deuda" cifra={datos.impuesto.placasConDeuda} />
                <TarjetaMetrica etiqueta="Total por pagar" cifra={pesos(datos.impuesto.total)} />
                <TarjetaMetrica etiqueta="En cobro coactivo" cifra={datos.impuesto.coactivo} colorCifra="var(--kit-rojo)" />
              </div>
              <h3 className="font-semibold">Mayor exposición</h3>
              <ul className="flex flex-col gap-1 text-sm">
                {datos.impuesto.placas.map((p) => {
                  const t = textoImpuesto({ estado: "ok", situacion: p.situacion, conDeuda: true, total: p.total });
                  return (
                    <li key={p.placa} className="flex items-center gap-3">
                      <Link className="font-medium underline" href={`/activos/vehiculo/${p.placa}`}>{p.placa}</Link>
                      <StatusBadge tone={t.tono} label={t.texto} />
                      {t.detalle && <span>{t.detalle}</span>}
                    </li>
                  );
                })}
              </ul>
            </div>
          ))}
        </div>
      )}
    </>
  );
}
