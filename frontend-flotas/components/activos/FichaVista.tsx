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
import { cargarFicha, quitarMantenimiento, quitarSiniestro, type Ficha } from "@/lib/activos/api";
import { ESTADO_ACTIVO_TEXTO, RECLAMO_TEXTO, TIPO_SINIESTRO_TEXTO } from "@/lib/activos/catalogos";
import { textoVencimiento } from "@/lib/flota/vencimientos";
import { ConciliarModal, DatosActivoModal, LecturaModal, MantenimientoModal, SiniestroModal } from "./FormulariosFicha";
import { BadgeNivel, TONO_NIVEL, fecha, numero, pesos } from "./utiles";

type Modal = "estado" | "datos" | "siniestro" | "mantenimiento" | "lectura" | null;

const Dato = ({ k, v }: { k: string; v: React.ReactNode }) => (
  <div className="flex flex-col"><dt className="text-xs text-[color:var(--di-text-tertiary)]">{k}</dt><dd className="text-sm">{v ?? "—"}</dd></div>
);

/** Ficha del vehículo: riesgo y sus motivos, datos del activo, documentos y la hoja de vida (siniestros, mantenimientos, odómetro). */
export function FichaVista({ placa, puedeGestionar }: { placa: string; puedeGestionar: boolean }) {
  const toast = useToast();
  const [ficha, setFicha] = useState<Ficha | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const [modal, setModal] = useState<Modal>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarFicha(placa, control.signal)
      .then((f) => { setFicha(f); setError(null); })
      .catch((e: unknown) => { if (!control.signal.aborted) setError(e instanceof ApiError ? e.message : "No se pudo cargar la ficha."); });
    return () => control.abort();
  }, [placa, version]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const cerrar = () => setModal(null);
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
  if (!ficha) return <p className="text-sm" aria-busy="true">Cargando la ficha…</p>;

  return (
    <>
      <CabeceraModulo
        titulo={<span className="flex items-center gap-3"><Placa placa={ficha.placa} size="lg" /> {ficha.marca ?? ""} {ficha.linea ?? ""}</span>}
        miga={[{ etiqueta: "Activos", href: "/activos" }, { etiqueta: ficha.placa }]}
        acciones={puedeGestionar ? (
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" onClick={() => setModal("estado")}>Estado</Button>
            <Button variant="secondary" onClick={() => setModal("datos")}>Datos</Button>
          </div>
        ) : undefined}
      />
      <section aria-label="Riesgo" className="flex flex-col gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <BadgeNivel nivel={ficha.riesgo.nivel} />
          <StatusBadge tone="neutral" label={ESTADO_ACTIVO_TEXTO[ficha.estado.clave]} />
        </div>
        {ficha.riesgo.motivos.length > 0 && (
          <ul className="flex flex-col gap-1 text-sm">
            {ficha.riesgo.motivos.map((m) => <li key={m.clave}><StatusBadge tone={TONO_NIVEL[m.nivel === "alto" ? "alto" : "medio"]} label={m.texto} wrap /></li>)}
          </ul>
        )}
      </section>
      <dl className="grid grid-cols-[repeat(auto-fit,minmax(180px,1fr))] gap-4">
        <Dato k="VIN o chasis" v={ficha.vin} />
        <Dato k="Entregado" v={fecha(ficha.entregado)} />
        <Dato k="Valor del activo" v={pesos(ficha.valor)} />
        <Dato k="Kilometraje" v={ficha.kilometraje === null ? "Sin lectura" : `${numero(ficha.kilometraje)} km`} />
        <Dato k="SOAT" v={`${textoVencimiento(ficha.soat)} · ${fecha(ficha.soatVence)}`} />
        <Dato k="Revisión técnico-mecánica" v={`${textoVencimiento(ficha.rtm)} · ${fecha(ficha.rtmVence)}`} />
        {ficha.estado.nota && <Dato k="Nota del estado" v={ficha.estado.nota} />}
      </dl>

      <TarjetaPlegable titulo={`Siniestros (${ficha.siniestros.length})`} abiertaInicial>
        {puedeGestionar && <Button size="sm" onClick={() => setModal("siniestro")}>Registrar siniestro</Button>}
        {ficha.siniestros.length === 0 ? <p className="text-sm">Sin siniestros registrados.</p> : (
          <ul className="flex flex-col gap-2 text-sm">
            {ficha.siniestros.map((s) => (
              <li key={s.id} className="flex flex-wrap items-center justify-between gap-2">
                <span>{fecha(s.ocurrido)} · {TIPO_SINIESTRO_TEXTO[s.tipo]}{s.municipio ? ` · ${s.municipio}` : ""} · {RECLAMO_TEXTO[s.reclamo]}</span>
                {puedeGestionar && <Button size="sm" variant="ghost" onClick={() => void borrar("siniestro", s.id)}>Quitar</Button>}
              </li>
            ))}
          </ul>
        )}
      </TarjetaPlegable>
      <TarjetaPlegable titulo={`Mantenimientos (${ficha.mantenimientos.length})`} abiertaInicial>
        {puedeGestionar && <Button size="sm" onClick={() => setModal("mantenimiento")}>Registrar mantenimiento</Button>}
        {ficha.mantenimientos.length === 0 ? <p className="text-sm">Sin mantenimientos registrados.</p> : (
          <ul className="flex flex-col gap-2 text-sm">
            {ficha.mantenimientos.map((m) => (
              <li key={m.id} className="flex flex-wrap items-center justify-between gap-2">
                <span>{fecha(m.fecha)} · {m.tipo === "preventivo" ? "Preventivo" : "Correctivo"}{m.descripcion ? ` · ${m.descripcion}` : ""}{m.kilometraje !== null ? ` · ${numero(m.kilometraje)} km` : ""} · {pesos(m.costo)}</span>
                {puedeGestionar && <Button size="sm" variant="ghost" onClick={() => void borrar("mantenimiento", m.id)}>Quitar</Button>}
              </li>
            ))}
          </ul>
        )}
      </TarjetaPlegable>
      <TarjetaPlegable titulo={`Odómetro (${ficha.lecturas.length} lecturas)`}>
        {puedeGestionar && <Button size="sm" onClick={() => setModal("lectura")}>Registrar kilometraje</Button>}
        <ul className="text-sm">{ficha.lecturas.map((l) => <li key={l.leido}>{fecha(l.leido)} · {numero(l.kilometraje)} km</li>)}</ul>
      </TarjetaPlegable>

      {modal === "estado" && <ConciliarModal ficha={ficha} onClose={cerrar} onHecho={recargar} />}
      {modal === "datos" && <DatosActivoModal ficha={ficha} onClose={cerrar} onHecho={recargar} />}
      {modal === "siniestro" && <SiniestroModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
      {modal === "mantenimiento" && <MantenimientoModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
      {modal === "lectura" && <LecturaModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
    </>
  );
}
