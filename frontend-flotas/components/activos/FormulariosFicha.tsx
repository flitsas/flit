"use client";

import { useState, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import {
  cambiarEstado, corregirMantenimiento, corregirSiniestro, guardarDatos, registrarLectura, registrarMantenimiento, registrarSiniestro,
  type Ficha, type MantenimientoFila, type SiniestroFila,
} from "@/lib/activos/api";
import {
  ESTADOS_ACTIVO, ESTADO_ACTIVO_TEXTO, ORIGENES_SINIESTRO, ORIGEN_SINIESTRO_TEXTO, RECLAMOS, RECLAMO_TEXTO, TIPOS_MANTENIMIENTO, TIPOS_SINIESTRO, TIPO_SINIESTRO_TEXTO,
  type EstadoActivo, type OrigenSiniestro, type Reclamo, type TipoMantenimiento, type TipoSiniestro,
} from "@/lib/activos/catalogos";
import { CAMPO, Campo, aNumero, hoyISO } from "./utiles";

/** Envoltorio común: modal con guardar/cancelar, aviso de éxito y de error. */
function FormularioModal({
  titulo, descripcion, ok, onClose, onHecho, guardar, children,
}: { titulo: string; descripcion?: string; ok: string; onClose: () => void; onHecho: () => void; guardar: () => Promise<unknown>; children: ReactNode }) {
  const toast = useToast();
  const [enviando, setEnviando] = useState(false);
  const enviar = async () => {
    setEnviando(true);
    try {
      await guardar();
      toast.show(ok);
      onHecho();
      onClose();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo guardar.", "error");
    } finally {
      setEnviando(false);
    }
  };
  return (
    <Modal
      open onClose={() => { if (!enviando) onClose(); }} title={titulo} description={descripcion} size="md" busy={enviando}
      footer={<div className="flex justify-end gap-2"><Button variant="ghost" onClick={onClose} disabled={enviando}>Cancelar</Button><Button onClick={() => void enviar()} cargando={enviando}>Guardar</Button></div>}
    >
      <div className="flex flex-col gap-3">{children}</div>
    </Modal>
  );
}

interface Props { ficha: Ficha; onClose: () => void; onHecho: () => void }

/** Concilia el vehículo en el inventario de la empresa. */
export function ConciliarModal({ ficha, onClose, onHecho }: Props) {
  const [estado, setEstado] = useState<EstadoActivo>(ficha.estado.clave);
  const [nota, setNota] = useState(ficha.estado.nota ?? "");
  const [desde, setDesde] = useState(ficha.estado.desde ?? "");
  return (
    <FormularioModal titulo={`Estado de ${ficha.placa}`} descripcion="Marca si el vehículo sigue en la flota o ya salió del inventario." ok="Estado actualizado." onClose={onClose} onHecho={onHecho}
      guardar={() => cambiarEstado(ficha.placa, { estado, nota, desde: desde || null })}>
      <Campo etiqueta="Estado">
        <select className={CAMPO} value={estado} onChange={(e) => setEstado(e.target.value as EstadoActivo)}>
          {ESTADOS_ACTIVO.map((v) => <option key={v} value={v}>{ESTADO_ACTIVO_TEXTO[v]}</option>)}
        </select>
      </Campo>
      <Campo etiqueta="Desde"><input type="date" className={CAMPO} value={desde} max={hoyISO()} onChange={(e) => setDesde(e.target.value)} /></Campo>
      <Campo etiqueta="Nota" ayuda="Máximo 300 caracteres. No escribas nombres ni documentos de personas.">
        <textarea className={CAMPO} rows={3} maxLength={300} value={nota} onChange={(e) => setNota(e.target.value)} />
      </Campo>
    </FormularioModal>
  );
}

/** Datos del activo: marca, línea, VIN, entrega y valor. Un campo vacío borra el dato. */
export function DatosActivoModal({ ficha, onClose, onHecho }: Props) {
  const [marca, setMarca] = useState(ficha.marca ?? "");
  const [linea, setLinea] = useState(ficha.linea ?? "");
  const [vin, setVin] = useState(ficha.vin ?? "");
  const [entregado, setEntregado] = useState(ficha.entregado ?? "");
  const [valor, setValor] = useState(ficha.valor === null ? "" : String(ficha.valor));
  return (
    <FormularioModal titulo={`Datos de ${ficha.placa}`} descripcion="Un campo vacío borra el dato." ok="Datos guardados." onClose={onClose} onHecho={onHecho}
      guardar={() => guardarDatos(ficha.placa, { marca, linea, vin, entregado: entregado || null, valor: aNumero(valor) })}>
      <Campo etiqueta="Marca"><input className={CAMPO} maxLength={40} value={marca} onChange={(e) => setMarca(e.target.value)} /></Campo>
      <Campo etiqueta="Línea"><input className={CAMPO} maxLength={60} value={linea} onChange={(e) => setLinea(e.target.value)} /></Campo>
      <Campo etiqueta="VIN o chasis" ayuda="17 caracteres, sin I, O ni Q."><input className={CAMPO} maxLength={20} value={vin} onChange={(e) => setVin(e.target.value.toUpperCase())} /></Campo>
      <Campo etiqueta="Fecha de entrega"><input type="date" className={CAMPO} value={entregado} onChange={(e) => setEntregado(e.target.value)} /></Campo>
      <Campo etiqueta="Valor del activo (COP)"><input inputMode="numeric" className={CAMPO} value={valor} onChange={(e) => setValor(e.target.value)} /></Campo>
    </FormularioModal>
  );
}

/** Registro o corrección de un siniestro. Solo se cuentan heridos y fallecidos; el conductor va por su código interno. */
export function SiniestroModal({
  placa: placaInicial = "",
  inicial,
  onClose,
  onHecho,
}: {
  placa?: string;
  inicial?: SiniestroFila | null;
  onClose: () => void;
  onHecho: () => void;
}) {
  const [placa, setPlaca] = useState(inicial?.placa ?? placaInicial);
  const [ocurrido, setOcurrido] = useState(inicial?.ocurrido ?? hoyISO());
  const [tipo, setTipo] = useState<TipoSiniestro>(inicial?.tipo ?? "solo_danos");
  const [heridos, setHeridos] = useState(String(inicial?.heridos ?? 0));
  const [fallecidos, setFallecidos] = useState(String(inicial?.fallecidos ?? 0));
  const [municipio, setMunicipio] = useState(inicial?.municipio ?? "");
  const [conductor, setConductor] = useState(inicial?.conductor ?? "");
  const [costo, setCosto] = useState(inicial?.directo != null ? String(inicial.directo) : "");
  const [indemnizado, setIndemnizado] = useState(inicial?.indemnizado != null ? String(inicial.indemnizado) : "");
  const [reclamo, setReclamo] = useState<Reclamo>(inicial?.reclamo ?? "sin_reclamo");
  const [origen, setOrigen] = useState<OrigenSiniestro>(inicial?.origen ?? "empresa");
  const [nota, setNota] = useState(inicial?.nota ?? "");
  const esEdicion = Boolean(inicial);
  const payload = () => ({
    placa: placa.trim().toUpperCase(),
    ocurrido,
    tipo,
    heridos: Number(heridos) || 0,
    fallecidos: Number(fallecidos) || 0,
    municipio,
    conductor,
    costoDirecto: aNumero(costo),
    indemnizado: aNumero(indemnizado),
    reclamo,
    origen,
    nota,
  });
  return (
    <FormularioModal
      titulo={esEdicion ? `Corregir siniestro de ${placa}` : placaInicial ? `Registrar siniestro de ${placaInicial}` : "Registrar siniestro"}
      ok={esEdicion ? "Siniestro actualizado." : "Siniestro registrado."}
      onClose={onClose}
      onHecho={onHecho}
      guardar={() => (inicial ? corregirSiniestro(inicial.id, payload()) : registrarSiniestro(payload()))}
    >
      {!placaInicial && !esEdicion && (
        <Campo etiqueta="Placa"><input className={CAMPO} maxLength={10} placeholder="ABC123" value={placa} onChange={(e) => setPlaca(e.target.value.toUpperCase())} /></Campo>
      )}
      <Campo etiqueta="Fecha"><input type="date" className={CAMPO} value={ocurrido} max={hoyISO()} onChange={(e) => setOcurrido(e.target.value)} /></Campo>
      <Campo etiqueta="Tipo">
        <select className={CAMPO} value={tipo} onChange={(e) => setTipo(e.target.value as TipoSiniestro)}>{TIPOS_SINIESTRO.map((v) => <option key={v} value={v}>{TIPO_SINIESTRO_TEXTO[v]}</option>)}</select>
      </Campo>
      <div className="grid grid-cols-2 gap-3">
        <Campo etiqueta="Heridos"><input type="number" min={0} max={500} className={CAMPO} value={heridos} onChange={(e) => setHeridos(e.target.value)} /></Campo>
        <Campo etiqueta="Fallecidos"><input type="number" min={0} max={500} className={CAMPO} value={fallecidos} onChange={(e) => setFallecidos(e.target.value)} /></Campo>
      </div>
      <Campo etiqueta="Municipio"><input className={CAMPO} maxLength={80} value={municipio} onChange={(e) => setMunicipio(e.target.value)} /></Campo>
      <Campo etiqueta="Conductor (código interno)" ayuda="Nunca el nombre ni la cédula. Ejemplo: COND-07."><input className={CAMPO} maxLength={20} value={conductor} onChange={(e) => setConductor(e.target.value)} /></Campo>
      <div className="grid grid-cols-2 gap-3">
        <Campo etiqueta="Costo directo (COP)"><input inputMode="numeric" className={CAMPO} value={costo} onChange={(e) => setCosto(e.target.value)} /></Campo>
        <Campo etiqueta="Indemnizado (COP)"><input inputMode="numeric" className={CAMPO} value={indemnizado} onChange={(e) => setIndemnizado(e.target.value)} /></Campo>
      </div>
      <Campo etiqueta="Reclamación">
        <select className={CAMPO} value={reclamo} onChange={(e) => setReclamo(e.target.value as Reclamo)}>{RECLAMOS.map((v) => <option key={v} value={v}>{RECLAMO_TEXTO[v]}</option>)}</select>
      </Campo>
      <Campo etiqueta="Quién lo reportó">
        <select className={CAMPO} value={origen} onChange={(e) => setOrigen(e.target.value as OrigenSiniestro)}>{ORIGENES_SINIESTRO.map((v) => <option key={v} value={v}>{ORIGEN_SINIESTRO_TEXTO[v]}</option>)}</select>
      </Campo>
      <Campo etiqueta="Nota"><textarea className={CAMPO} rows={2} maxLength={300} value={nota} onChange={(e) => setNota(e.target.value)} /></Campo>
    </FormularioModal>
  );
}

/** Registro o corrección de un mantenimiento; con kilometraje, también queda como lectura del odómetro. */
export function MantenimientoModal({
  placa: placaInicial = "",
  inicial,
  onClose,
  onHecho,
}: {
  placa?: string;
  inicial?: MantenimientoFila | null;
  onClose: () => void;
  onHecho: () => void;
}) {
  const [placa, setPlaca] = useState(inicial?.placa ?? placaInicial);
  const [fecha, setFecha] = useState(inicial?.fecha ?? hoyISO());
  const [tipo, setTipo] = useState<TipoMantenimiento>(inicial?.tipo ?? "preventivo");
  const [km, setKm] = useState(inicial?.kilometraje != null ? String(inicial.kilometraje) : "");
  const [descripcion, setDescripcion] = useState(inicial?.descripcion ?? "");
  const [taller, setTaller] = useState(inicial?.taller ?? "");
  const [costo, setCosto] = useState(inicial?.costo != null ? String(inicial.costo) : "");
  const esEdicion = Boolean(inicial);
  const payload = () => ({ placa: placa.trim().toUpperCase(), fecha, tipo, kilometraje: aNumero(km), descripcion, taller, costo: aNumero(costo) });
  return (
    <FormularioModal
      titulo={esEdicion ? `Corregir mantenimiento de ${placa}` : placaInicial ? `Registrar mantenimiento de ${placaInicial}` : "Registrar mantenimiento"}
      ok={esEdicion ? "Mantenimiento actualizado." : "Mantenimiento registrado."}
      onClose={onClose}
      onHecho={onHecho}
      guardar={() => (inicial ? corregirMantenimiento(inicial.id, payload()) : registrarMantenimiento(payload()))}
    >
      {!placaInicial && !esEdicion && (
        <Campo etiqueta="Placa"><input className={CAMPO} maxLength={10} placeholder="ABC123" value={placa} onChange={(e) => setPlaca(e.target.value.toUpperCase())} /></Campo>
      )}
      <Campo etiqueta="Fecha"><input type="date" className={CAMPO} value={fecha} max={hoyISO()} onChange={(e) => setFecha(e.target.value)} /></Campo>
      <Campo etiqueta="Tipo">
        <select className={CAMPO} value={tipo} onChange={(e) => setTipo(e.target.value as TipoMantenimiento)}>{TIPOS_MANTENIMIENTO.map((v) => <option key={v} value={v}>{v === "preventivo" ? "Preventivo" : "Correctivo"}</option>)}</select>
      </Campo>
      <Campo etiqueta="Kilometraje"><input inputMode="numeric" className={CAMPO} value={km} onChange={(e) => setKm(e.target.value)} /></Campo>
      <Campo etiqueta="Trabajo realizado"><input className={CAMPO} maxLength={300} value={descripcion} onChange={(e) => setDescripcion(e.target.value)} /></Campo>
      <Campo etiqueta="Taller"><input className={CAMPO} maxLength={80} value={taller} onChange={(e) => setTaller(e.target.value)} /></Campo>
      <Campo etiqueta="Costo (COP)"><input inputMode="numeric" className={CAMPO} value={costo} onChange={(e) => setCosto(e.target.value)} /></Campo>
    </FormularioModal>
  );
}

/** Lectura del odómetro: no puede ser menor que una anterior. */
export function LecturaModal({ placa, onClose, onHecho }: { placa: string; onClose: () => void; onHecho: () => void }) {
  const [leido, setLeido] = useState(hoyISO());
  const [km, setKm] = useState("");
  return (
    <FormularioModal titulo={`Kilometraje de ${placa}`} descripcion="El odómetro no retrocede: la lectura no puede ser menor que una anterior." ok="Lectura registrada." onClose={onClose} onHecho={onHecho}
      guardar={() => registrarLectura({ placa, leido, kilometraje: aNumero(km) ?? -1 })}>
      <Campo etiqueta="Fecha de la lectura"><input type="date" className={CAMPO} value={leido} max={hoyISO()} onChange={(e) => setLeido(e.target.value)} /></Campo>
      <Campo etiqueta="Kilometraje"><input inputMode="numeric" className={CAMPO} value={km} onChange={(e) => setKm(e.target.value)} /></Campo>
    </FormularioModal>
  );
}
