"use client";

import { useId, useState, type FormEvent } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { AYUDA_CLS, CAMPO_CLS, CAMPO_FECHA_CLS, ERROR_CLS, ETIQUETA_CLS } from "@/components/comun/estilos";
import { mensajeErrorFijo } from "@/lib/errores";
import { analizarPagos, confirmarPagos, descargarPlantillaPagos, registrarPago } from "@/lib/flota/api";
import type { VistaPreviaPagos } from "@/lib/flota/tipos";
import { guardarBlob } from "@/lib/guardar-blob";
import { formatoCifra } from "@/lib/liquidaciones/formato";

/** Literales de error de pagos (E8). */
const ERRORES_PAGOS: Readonly<Record<string, string>> = {
  OBLIGACION_NO_ENCONTRADA: "No encontramos esa vigencia para la placa en tu compañía.",
  MONTO_INVALIDO: "El monto debe ser mayor o igual que cero.",
  FECHA_INVALIDA: "La fecha de pago no es válida.",
};

/**
 * E9: «Registrar pago» de una obligación (D1: fuente MANUAL, rotulada «Registrado a mano»). Fecha y monto obligatorios;
 * la referencia es opcional. Al guardar avisa a quien abrió el diálogo para releer el reporte.
 */
export function DialogoRegistrarPago({
  abierto,
  obligacionId,
  placa,
  vigencia,
  empresa,
  onCerrar,
  onGuardado,
}: {
  abierto: boolean;
  /** Obligación (placa y vigencia) de la fila: POST /gerencial/obligaciones/{obligacionId}/pagos (1.4.0). */
  obligacionId: string;
  placa: string;
  vigencia: number;
  empresa: string | null;
  onCerrar: () => void;
  onGuardado: () => void;
}) {
  const id = useId();
  const [fecha, setFecha] = useState("");
  const [monto, setMonto] = useState("");
  const [referencia, setReferencia] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [guardando, setGuardando] = useState(false);

  async function guardar(ev: FormEvent) {
    ev.preventDefault();
    const n = Number(monto);
    if (!fecha) return setError("Escribe la fecha de pago.");
    if (!monto.trim() || !Number.isFinite(n) || n < 0) return setError(ERRORES_PAGOS.MONTO_INVALIDO);
    setError(null);
    setGuardando(true);
    try {
      await registrarPago(obligacionId, { fecha, monto: n, referencia: referencia.trim() || null }, empresa);
      onGuardado();
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se guardó el pago. Intenta de nuevo.", ERRORES_PAGOS));
    } finally {
      setGuardando(false);
    }
  }

  return (
    <Modal open={abierto} onClose={onCerrar} title="Registrar pago" description={`${placa} · vigencia ${vigencia}`} icono="pago" busy={guardando}>
      <form noValidate onSubmit={(ev) => void guardar(ev)} className="flex flex-col gap-3">
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-fecha`} className={ETIQUETA_CLS}>
            Fecha de pago
          </label>
          <input id={`${id}-fecha`} type="date" value={fecha} onChange={(e) => setFecha(e.target.value)} className={CAMPO_FECHA_CLS} />
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-monto`} className={ETIQUETA_CLS}>
            Monto pagado
          </label>
          <input id={`${id}-monto`} type="number" inputMode="decimal" min={0} value={monto} onChange={(e) => setMonto(e.target.value)} className={`${CAMPO_CLS} tabular-nums`} />
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-ref`} className={ETIQUETA_CLS}>
            Referencia (opcional)
          </label>
          <input id={`${id}-ref`} type="text" maxLength={80} value={referencia} onChange={(e) => setReferencia(e.target.value)} className={CAMPO_CLS} />
        </div>
        {error ? (
          <p role="alert" className={ERROR_CLS}>
            {error}
          </p>
        ) : null}
        <div className="flex justify-end gap-2">
          <Button variant="secondary" size="sm" onClick={onCerrar} disabled={guardando}>
            Cancelar
          </Button>
          <Button type="submit" size="sm" cargando={guardando}>
            Guardar pago
          </Button>
        </div>
      </form>
    </Modal>
  );
}

/**
 * E9: «Importar pagos». Descarga de la plantilla, carga del archivo, vista previa con las filas válidas y las rechazadas
 * (con su motivo) y confirmación de solo las válidas.
 */
export function DialogoImportarPagos({ abierto, empresa, onCerrar, onImportado }: { abierto: boolean; empresa: string | null; onCerrar: () => void; onImportado: (n: number) => void }) {
  const id = useId();
  const [archivo, setArchivo] = useState<File | null>(null);
  const [vista, setVista] = useState<VistaPreviaPagos | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [ocupado, setOcupado] = useState(false);

  async function revisar() {
    if (!archivo) return setError("Elige el archivo de pagos.");
    setError(null);
    setOcupado(true);
    try {
      setVista(await analizarPagos(archivo, empresa));
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se pudo revisar el archivo. Intenta de nuevo."));
    } finally {
      setOcupado(false);
    }
  }

  async function confirmar() {
    if (!vista || !archivo) return;
    setOcupado(true);
    try {
      // 1.4.0: se confirma enviando el mismo archivo; el servidor registra solo las filas válidas.
      const r = await confirmarPagos(archivo, empresa);
      onImportado(r.registradas || vista.validas.length);
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se registraron los pagos. Intenta de nuevo."));
    } finally {
      setOcupado(false);
    }
  }

  async function plantilla() {
    try {
      const { blob, filename } = await descargarPlantillaPagos(empresa);
      guardarBlob(blob, filename);
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se descargó la plantilla. Intenta de nuevo."));
    }
  }

  return (
    <Modal open={abierto} onClose={onCerrar} title="Importar pagos" icono="nube-subir" size="lg" busy={ocupado}>
      <div className="flex flex-col gap-3">
        <div>
          <Button variant="secondary" size="sm" onClick={() => void plantilla()}>
            Descargar plantilla
          </Button>
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-archivo`} className={ETIQUETA_CLS}>
            Archivo de pagos
          </label>
          <input
            id={`${id}-archivo`}
            type="file"
            accept=".xlsx,.csv"
            onChange={(e) => {
              setArchivo(e.target.files?.[0] ?? null);
              setVista(null);
            }}
            className={AYUDA_CLS}
          />
        </div>
        {!vista ? (
          <div>
            <Button size="sm" onClick={() => void revisar()} cargando={ocupado} disabled={!archivo}>
              Revisar archivo
            </Button>
          </div>
        ) : (
          <>
            <p className="text-sm font-semibold text-flit-primary">{`${formatoCifra(vista.validas.length)} filas válidas · ${formatoCifra(vista.rechazadas.length)} rechazadas`}</p>
            {vista.rechazadas.length > 0 ? (
              <InlineAlert tone="warning" title="Filas rechazadas" vivo={false}>
                <ul className="flex flex-col gap-1">
                  {vista.rechazadas.map((r) => (
                    <li key={r.fila}>
                      {`Fila ${r.fila} · ${r.placa} · `}
                      <span>{r.motivo}</span>
                    </li>
                  ))}
                </ul>
              </InlineAlert>
            ) : null}
            <div className="flex justify-end">
              <Button size="sm" onClick={() => void confirmar()} cargando={ocupado} disabled={vista.validas.length === 0}>
                {`Confirmar ${formatoCifra(vista.validas.length)} pagos válidos`}
              </Button>
            </div>
          </>
        )}
        {error ? (
          <p role="alert" className={ERROR_CLS}>
            {error}
          </p>
        ) : null}
      </div>
    </Modal>
  );
}
