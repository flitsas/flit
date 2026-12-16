"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { CAMPO, Campo, aNumero, fecha, hoyISO } from "@/components/activos/utiles";
import { guardarConfig, guardarPaso, type PasoPesv, type TableroPesv } from "@/lib/pesv/api";
import {
  APORTE_DEL_SISTEMA, ESTADOS_PASO, ESTADO_PASO_TEXTO, FASE_TEXTO, MISIONALIDAD_TEXTO, NIVEL_PESV_TEXTO, type EstadoPaso,
} from "@/lib/flota/pesv";
import { FormModal, SeccionesPesv, SelectorAnio, useTablero } from "./utiles";

const TONO: Record<EstadoPaso, StatusTone> = { pendiente: "neutral", en_curso: "warning", cumplido: "success", no_aplica: "neutral" };

function ConfigModal({ t, onClose, onHecho }: { t: TableroPesv; onClose: () => void; onHecho: () => void }) {
  const [mision, setMision] = useState<1 | 2>(t.misionalidad);
  const [conductores, setConductores] = useState(String(t.conductores));
  const [colaboradores, setColaboradores] = useState(String(t.colaboradores));
  const [contratistas, setContratistas] = useState(String(t.contratistas));
  const [vehiculos, setVehiculos] = useState(t.vehiculosPropios === null ? "" : String(t.vehiculosPropios));
  const [cargo, setCargo] = useState(t.cargoLider ?? "");
  return (
    <FormModal titulo="Tamaño de la organización" descripcion="Con estos datos se define el nivel del PESV (básico, estándar o avanzado) según la Resolución 40595 de 2022." ok="Configuración guardada." onClose={onClose} onHecho={onHecho}
      guardar={() => guardarConfig({ misionalidad: mision, conductores: aNumero(conductores) ?? 0, colaboradores: aNumero(colaboradores) ?? 0, contratistas: aNumero(contratistas) ?? 0, vehiculos: aNumero(vehiculos), cargoLider: cargo })}>
      <Campo etiqueta="Misionalidad">
        <select className={CAMPO} value={mision} onChange={(e) => setMision(Number(e.target.value) as 1 | 2)}>
          {([1, 2] as const).map((m) => <option key={m} value={m}>{MISIONALIDAD_TEXTO[m]}</option>)}
        </select>
      </Campo>
      <Campo etiqueta="Conductores" ayuda="Si lo dejas en 0 se cuentan los códigos de conductor cargados."><input className={CAMPO} inputMode="numeric" value={conductores} onChange={(e) => setConductores(e.target.value)} /></Campo>
      <Campo etiqueta="Vehículos" ayuda={`Vacío: se cuentan los de la flota en el inventario (${t.vehiculosFlota}).`}><input className={CAMPO} inputMode="numeric" value={vehiculos} onChange={(e) => setVehiculos(e.target.value)} /></Campo>
      <Campo etiqueta="Colaboradores"><input className={CAMPO} inputMode="numeric" value={colaboradores} onChange={(e) => setColaboradores(e.target.value)} /></Campo>
      <Campo etiqueta="Contratistas"><input className={CAMPO} inputMode="numeric" value={contratistas} onChange={(e) => setContratistas(e.target.value)} /></Campo>
      <Campo etiqueta="Cargo del líder del PESV" ayuda="Va el cargo, nunca el nombre de una persona."><input className={CAMPO} maxLength={120} value={cargo} onChange={(e) => setCargo(e.target.value)} /></Campo>
    </FormModal>
  );
}

function PasoModal({ anio, paso, onClose, onHecho }: { anio: number; paso: PasoPesv; onClose: () => void; onHecho: () => void }) {
  const [estado, setEstado] = useState<EstadoPaso>(paso.estado);
  const [evidencia, setEvidencia] = useState(paso.evidencia ?? "");
  const [responsable, setResponsable] = useState(paso.responsable ?? "");
  const [revisado, setRevisado] = useState(paso.revisado ?? "");
  return (
    <FormModal titulo={`Paso ${paso.n}: ${paso.nombre}`} descripcion={APORTE_DEL_SISTEMA[paso.n]} ok="Paso actualizado." onClose={onClose} onHecho={onHecho}
      guardar={() => guardarPaso({ anio, paso: paso.n, estado, evidencia, responsable, revisado: revisado || null })}>
      <Campo etiqueta="Estado">
        <select className={CAMPO} value={estado} onChange={(e) => setEstado(e.target.value as EstadoPaso)}>
          {ESTADOS_PASO.map((v) => <option key={v} value={v}>{ESTADO_PASO_TEXTO[v]}</option>)}
        </select>
      </Campo>
      <Campo etiqueta="Evidencia" ayuda="Qué documento o registro lo respalda. Máximo 600 caracteres."><textarea className={CAMPO} rows={3} maxLength={600} value={evidencia} onChange={(e) => setEvidencia(e.target.value)} /></Campo>
      <Campo etiqueta="Responsable (cargo)" ayuda="Un cargo, no un nombre."><input className={CAMPO} maxLength={120} value={responsable} onChange={(e) => setResponsable(e.target.value)} /></Campo>
      <Campo etiqueta="Última revisión"><input type="date" className={CAMPO} value={revisado} max={hoyISO()} onChange={(e) => setRevisado(e.target.value)} /></Campo>
    </FormModal>
  );
}

export function TableroVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const { anio, setAnio, recargar, cargando, error, datos: t } = useTablero();
  const [config, setConfig] = useState(false);
  const [editando, setEditando] = useState<PasoPesv | null>(null);

  const columnas: DataTableColumn<PasoPesv>[] = [
    { key: "n", header: "N.º", render: (p) => p.n },
    { key: "nombre", header: "Paso", render: (p) => <span className={p.aplica ? "" : "text-[color:var(--di-text-tertiary)]"}>{p.nombre}{APORTE_DEL_SISTEMA[p.n] && <span className="block text-xs text-[color:var(--di-text-tertiary)]">{APORTE_DEL_SISTEMA[p.n]}</span>}</span> },
    { key: "fase", header: "Fase", render: (p) => FASE_TEXTO[p.fase] ?? p.fase },
    { key: "estado", header: "Estado", render: (p) => <StatusBadge tone={TONO[p.estado]} label={p.aplica ? ESTADO_PASO_TEXTO[p.estado] : "No aplica a tu nivel"} /> },
    { key: "resp", header: "Responsable", render: (p) => p.responsable ?? "—" },
    { key: "rev", header: "Revisado", render: (p) => fecha(p.revisado) },
  ];
  if (puedeGestionar) columnas.push({ key: "acc", header: "", align: "right", render: (p) => <Button size="sm" variant="ghost" onClick={() => setEditando(p)}>Actualizar</Button> });

  return (
    <>
      <CabeceraModulo
        titulo="Plan Estratégico de Seguridad Vial" descripcion="Avance de los 24 pasos de la Resolución 40595 de 2022 del Ministerio de Transporte. El nivel depende del tamaño de la organización."
        acciones={<div className="flex items-center gap-2"><SelectorAnio anio={anio} onChange={setAnio} />{puedeGestionar && <Button onClick={() => setConfig(true)}>Tamaño y nivel</Button>}</div>}
      />
      <SeccionesPesv actual="/pesv" />
      {error && <p role="alert">No se pudo cargar el plan. <Button size="sm" variant="ghost" onClick={recargar}>Reintentar</Button></p>}
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Nivel del PESV" cifra={t ? (t.nivel ? NIVEL_PESV_TEXTO[t.nivel] : "Sin obligación") : "—"}
          pie={t ? `${t.vehiculos} vehículos · ${t.conductores} conductores${t.configurado ? "" : " · sin configurar"}` : undefined} pendiente={!t} />
        <TarjetaMetrica etiqueta="Pasos cumplidos" cifra={t ? `${t.avance.cumplidos} de ${t.avance.aplicables}` : "—"} pie={t ? `${t.avance.enCurso} en curso` : undefined} pendiente={!t} />
        <TarjetaMetrica etiqueta="Actividades atrasadas" cifra={t?.atrasadas ?? "—"} pie="Programadas y sin ejecutar" pendiente={!t} />
        <TarjetaMetrica etiqueta="Hallazgos abiertos" cifra={t?.hallazgosAbiertos ?? "—"} pie={t ? `${t.hallazgosVencidos} vencidos` : undefined} pendiente={!t} />
      </div>
      {t && !t.configurado && <p role="status" className="text-sm">Aún no has indicado el tamaño de la organización: el nivel se calcula con los vehículos de la flota y los conductores cargados.</p>}
      {t && t.cargoLider && <p className="text-sm">Líder del PESV: {t.cargoLider}.</p>}
      <DataTable ariaLabel="Los 24 pasos del PESV" columns={columnas} rows={t?.pasos ?? []} getRowKey={(p) => String(p.n)}
        status={cargando ? "loading" : error ? "error" : "ready"} emptyMessage="Sin pasos." errorMessage="No se pudo cargar el plan." onRetry={recargar} />
      {config && t && <ConfigModal t={t} onClose={() => setConfig(false)} onHecho={recargar} />}
      {editando && <PasoModal anio={anio} paso={editando} onClose={() => setEditando(null)} onHecho={recargar} />}
    </>
  );
}
