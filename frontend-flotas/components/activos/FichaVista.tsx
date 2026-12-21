"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { cargarFicha, quitarMantenimiento, quitarSiniestro, type Ficha, type MantenimientoFila, type SiniestroFila } from "@/lib/activos/api";
import { ESTADO_ACTIVO_TEXTO, RECLAMO_TEXTO, TIPO_SINIESTRO_TEXTO } from "@/lib/activos/catalogos";
import { enlaceConstanciaPlaca } from "@/lib/flota/archivos";
import { textoComparendos, textoImpuesto } from "@/lib/flota/pilares";
import { textoVencimiento } from "@/lib/flota/vencimientos";
import { ConciliarModal, DatosActivoModal, LecturaModal, MantenimientoModal, SiniestroModal } from "./FormulariosFicha";
import { BadgeNivel, TONO_NIVEL, fecha, numero, pesos } from "./utiles";

type Modal = "estado" | "datos" | "siniestro" | "mantenimiento" | "lectura" | null;

const Dato = ({ k, v }: { k: string; v: React.ReactNode }) => (
  <div className="flex flex-col"><dt className="text-xs text-[color:var(--di-text-tertiary)]">{k}</dt><dd className="text-sm font-medium">{v ?? "—"}</dd></div>
);

/** Ficha 360° del vehículo: cabecera con Constancia PDF, banner semafórico de riesgo, datos + pilares + costo 12m, hoja de vida editable y km/mes. */
export function FichaVista({ placa, puedeGestionar }: { placa: string; puedeGestionar: boolean }) {
  const toast = useToast();
  const [ficha, setFicha] = useState<Ficha | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const [modal, setModal] = useState<Modal>(null);
  const [editSiniestro, setEditSiniestro] = useState<SiniestroFila | null>(null);
  const [editMant, setEditMant] = useState<MantenimientoFila | null>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarFicha(placa, control.signal)
      .then((f) => { setFicha(f); setError(null); })
      .catch((e: unknown) => { if (!control.signal.aborted) setError(e instanceof ApiError ? e.message : "No se pudo cargar la ficha."); });
    return () => control.abort();
  }, [placa, version]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const cerrar = () => { setModal(null); setEditSiniestro(null); setEditMant(null); };
  const borrar = async (que: "siniestro" | "mantenimiento", id: string) => {
    if (!window.confirm(`¿Quitar este ${que} de la hoja de vida?`)) return;
    try {
      await (que === "siniestro" ? quitarSiniestro(id) : quitarMantenimiento(id));
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo quitar.", "error");
    }
  };

  if (error) return <p role="alert" className="text-sm">{error} <Link className="underline" href="/activos">Volver a Activos</Link></p>;
  if (!ficha) return <p className="text-sm" aria-busy="true">Cargando la ficha 360°…</p>;

  const compTexto = textoComparendos(ficha.comparendos);
  const impTexto = textoImpuesto(ficha.impuesto);

  return (
    <div className="flex flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo={<span className="flex items-center gap-3"><Placa placa={ficha.placa} size="lg" /> {ficha.marca ?? ""} {ficha.linea ?? ""}</span>}
        miga={[{ etiqueta: "Activos", href: "/activos" }, { etiqueta: ficha.placa }]}
        acciones={
          <div className="flex flex-wrap gap-2">
            <a
              className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={enlaceConstanciaPlaca(ficha.placa)}
              target="_blank"
              rel="noreferrer"
            >
              Constancia PDF
            </a>
            <Link
              className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={`/contratos/recobro?q=${encodeURIComponent(ficha.placa)}`}
            >
              Ver en Recobro
            </Link>
            {puedeGestionar && (
              <>
                <Button size="sm" variant="secondary" onClick={() => setModal("estado")}>Conciliar</Button>
                <Button size="sm" variant="secondary" onClick={() => setModal("datos")}>Editar datos</Button>
              </>
            )}
          </div>
        }
      />

      {/* Banner semafórico: Riesgo de hoy */}
      <section
        aria-label="Riesgo de hoy"
        className={`flex flex-col gap-2 rounded-2xl border p-4 ${
          ficha.riesgo.nivel === "alto"
            ? "border-red-300 bg-red-50/60"
            : ficha.riesgo.nivel === "medio"
              ? "border-amber-300 bg-amber-50/60"
              : "border-emerald-300 bg-emerald-50/50"
        }`}
      >
        <div className="flex flex-wrap items-center gap-2">
          <span className="text-sm font-semibold">Riesgo de hoy: Lo que hay que atender</span>
          <BadgeNivel nivel={ficha.riesgo.nivel} />
          <StatusBadge tone="neutral" label={ESTADO_ACTIVO_TEXTO[ficha.estado.clave]} />
          {ficha.otroPropietario && <StatusBadge tone="warning" label="Ya no figura a nombre de la empresa" />}
        </div>
        {ficha.riesgo.motivos.length === 0 ? (
          <p className="text-xs text-[color:var(--di-text-secondary)]">Sin alertas pendientes en documentos, inventario ni siniestros.</p>
        ) : (
          <ul className="flex flex-wrap gap-2 text-xs">
            {ficha.riesgo.motivos.map((m) => (
              <li key={m.clave}>
                <StatusBadge tone={TONO_NIVEL[m.nivel === "alto" ? "alto" : "medio"]} label={m.texto} wrap />
              </li>
            ))}
          </ul>
        )}
      </section>

      {/* Bloques ejecutivos: Datos + Documentos | Comparendos + Impuestos + Costo 12m */}
      <section className="grid gap-4 lg:grid-cols-2">
        <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <h3 className="mb-3 text-sm font-semibold text-[color:var(--di-heading)]">Datos del activo y documentos</h3>
          <dl className="grid grid-cols-2 gap-4">
            <Dato k="VIN o chasis" v={ficha.vin} />
            <Dato k="Entregado / Ingreso" v={fecha(ficha.entregado)} />
            <Dato k="Valor del activo" v={pesos(ficha.valor)} />
            <Dato k="Estado desde" v={fecha(ficha.estado.desde)} />
            <Dato k="SOAT" v={`${textoVencimiento(ficha.soat)} · ${fecha(ficha.soatVence)}`} />
            <Dato k="Revisión técnico-mecánica" v={`${textoVencimiento(ficha.rtm)} · ${fecha(ficha.rtmVence)}`} />
            {ficha.estado.nota && <Dato k="Nota de conciliación" v={ficha.estado.nota} />}
          </dl>
        </div>

        <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <h3 className="mb-3 text-sm font-semibold text-[color:var(--di-heading)]">Obligaciones y Costo 12 meses</h3>
          <dl className="grid grid-cols-2 gap-4">
            <Dato
              k="Comparendos (SIMIT)"
              v={
                <span className="flex flex-col items-start gap-1">
                  <StatusBadge tone={compTexto.tono} label={compTexto.texto} />
                  {compTexto.detalle && <span className="text-xs text-[color:var(--di-text-secondary)]">{compTexto.detalle}</span>}
                </span>
              }
            />
            <Dato
              k="Impuesto vehicular"
              v={
                <span className="flex flex-col items-start gap-1">
                  <StatusBadge tone={impTexto.tono} label={impTexto.texto} />
                  {impTexto.detalle && <span className="text-xs text-[color:var(--di-text-secondary)]">{impTexto.detalle}</span>}
                </span>
              }
            />
            <Dato k="Costo hoja de vida (12m)" v={pesos(ficha.costo12m?.total ?? 0)} />
            <Dato
              k="Desglose 12m"
              v={`Siniestros neto ${pesos(ficha.costo12m?.siniestrosNeto ?? 0)} · Mant. ${pesos(ficha.costo12m?.mantenimiento ?? 0)}`}
            />
            <Dato k="Último odómetro" v={ficha.kilometraje === null ? "Sin lectura" : `${numero(ficha.kilometraje)} km`} />
            <Dato k="Uso estimado" v={ficha.kmMes != null ? `${numero(ficha.kmMes)} km/mes` : "Requiere ≥ 2 lecturas"} />
          </dl>
        </div>
      </section>

      <TarjetaPlegable titulo={`Siniestros (${ficha.siniestros.length})`} abiertaInicial>
        {puedeGestionar && <Button size="sm" onClick={() => setModal("siniestro")}>+ Registrar siniestro</Button>}
        {ficha.siniestros.length === 0 ? <p className="mt-2 text-sm">Sin siniestros registrados.</p> : (
          <ul className="mt-2 flex flex-col gap-2 text-sm">
            {ficha.siniestros.map((s) => (
              <li key={s.id} className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-[color:var(--di-divider)] px-3 py-2">
                <span>
                  {fecha(s.ocurrido)} · <strong>{TIPO_SINIESTRO_TEXTO[s.tipo]}</strong>
                  {s.municipio ? ` · ${s.municipio}` : ""} · {RECLAMO_TEXTO[s.reclamo]}
                  {s.directo ? ` · Costo ${pesos(s.directo)}` : ""}
                  {s.indemnizado ? ` · Indem. ${pesos(s.indemnizado)}` : ""}
                </span>
                {puedeGestionar && (
                  <div className="flex gap-1">
                    <Button size="sm" variant="ghost" onClick={() => setEditSiniestro(s)}>Corregir</Button>
                    <Button size="sm" variant="ghost" onClick={() => void borrar("siniestro", s.id)}>Quitar</Button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
      </TarjetaPlegable>

      <TarjetaPlegable titulo={`Mantenimientos (${ficha.mantenimientos.length})`} abiertaInicial>
        {puedeGestionar && <Button size="sm" onClick={() => setModal("mantenimiento")}>+ Registrar mantenimiento</Button>}
        {ficha.mantenimientos.length === 0 ? <p className="mt-2 text-sm">Sin mantenimientos registrados.</p> : (
          <ul className="mt-2 flex flex-col gap-2 text-sm">
            {ficha.mantenimientos.map((m) => (
              <li key={m.id} className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-[color:var(--di-divider)] px-3 py-2">
                <span>
                  {fecha(m.fecha)} · <strong>{m.tipo === "preventivo" ? "Preventivo" : "Correctivo"}</strong>
                  {m.descripcion ? ` · ${m.descripcion}` : ""}
                  {m.taller ? ` · ${m.taller}` : ""}
                  {m.kilometraje !== null ? ` · ${numero(m.kilometraje)} km` : ""} · {pesos(m.costo)}
                </span>
                {puedeGestionar && (
                  <div className="flex gap-1">
                    <Button size="sm" variant="ghost" onClick={() => setEditMant(m)}>Corregir</Button>
                    <Button size="sm" variant="ghost" onClick={() => void borrar("mantenimiento", m.id)}>Quitar</Button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
      </TarjetaPlegable>

      <TarjetaPlegable titulo={`Odómetro (${ficha.lecturas.length} lecturas${ficha.kmMes != null ? ` · ${numero(ficha.kmMes)} km/mes` : ""})`}>
        {puedeGestionar && <Button size="sm" onClick={() => setModal("lectura")}>+ Registrar kilometraje</Button>}
        <ul className="mt-2 flex flex-col gap-1 text-sm">
          {ficha.lecturas.map((l) => (
            <li key={l.leido}>{fecha(l.leido)} · <strong>{numero(l.kilometraje)} km</strong> <span className="text-xs text-[color:var(--di-text-tertiary)]">({l.origen})</span></li>
          ))}
        </ul>
      </TarjetaPlegable>

      {modal === "estado" && <ConciliarModal ficha={ficha} onClose={cerrar} onHecho={recargar} />}
      {modal === "datos" && <DatosActivoModal ficha={ficha} onClose={cerrar} onHecho={recargar} />}
      {modal === "siniestro" && <SiniestroModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
      {editSiniestro && <SiniestroModal inicial={editSiniestro} onClose={cerrar} onHecho={recargar} />}
      {modal === "mantenimiento" && <MantenimientoModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
      {editMant && <MantenimientoModal inicial={editMant} onClose={cerrar} onHecho={recargar} />}
      {modal === "lectura" && <LecturaModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
    </div>
  );
}
