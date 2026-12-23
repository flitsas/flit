"use client";

import { useEffect, useId, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { StatusBadge } from "@flit/ui/StatusBadge";
import {
  AYUDA_CLS,
  CABECERA_TABLA_CLS,
  CABECERA_TABLA_ESTILO,
  CAMPO_CLS,
  CAMPO_FECHA_CLS,
  CELDA_TABLA_CLS,
  CONTENEDOR_TABLA_CLS,
  ERROR_CLS,
  ETIQUETA_CLS,
  FILA_TABLA_CLS,
} from "@/components/comun/estilos";
import { mensajeErrorFijo } from "@/lib/errores";
import { ERRORES_PAGOS, analizarPagos, anularPago, confirmarPagos, descargarPlantillaPagos, listarPagosObligacion, registrarPago } from "@/lib/flota/api";
import type { PagoHistorial, VistaPreviaPagos } from "@/lib/flota/tipos";
import { guardarBlob } from "@/lib/guardar-blob";
import { formatoCifra, formatoFechaDia, formatoMonto } from "@/lib/liquidaciones/formato";
import { ETIQUETA_FUENTE_PAGO } from "@/lib/reportes/catalogo";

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
    if (!monto.trim() || !Number.isFinite(n) || n < 0) return setError(ERRORES_PAGOS.PAGO_MONTO_INVALIDO);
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

type CargaHistorial = { tipo: "cargando" } | { tipo: "error"; mensaje: string } | { tipo: "listo"; pagos: PagoHistorial[] };

/** Etiqueta de la fuente de un pago del historial; un origen que la pantalla no conoce se muestra como «Sin clasificar». */
const fuenteDe = (origen: string) => ETIQUETA_FUENTE_PAGO[origen] ?? "Sin clasificar";

/**
 * D21 (E8): historial de pagos de una obligación (GET /gerencial/obligaciones/{obligacionId}/pagos), una fila por pago
 * con fecha, valor, fuente, quién registró y estado. «Anular pago» (impuestos.gerencial.pagos.registrar) en las filas
 * vigentes que no vienen del portal: pide confirmación en un diálogo propio, anula sin cuerpo, recarga el historial y
 * avisa a quien abrió el diálogo para releer los totales. Los cuatro estados: cargando, error, vacío y lleno.
 */
export function DialogoHistorialPagos({
  abierto,
  obligacionId,
  placa,
  vigencia,
  empresa,
  puedeAnular,
  onCerrar,
  onAnulado,
}: {
  abierto: boolean;
  obligacionId: string;
  placa: string;
  vigencia: number;
  empresa: string | null;
  puedeAnular: boolean;
  onCerrar: () => void;
  onAnulado: () => void;
}) {
  const [intento, setIntento] = useState(0);
  const clave = `${obligacionId}|${empresa ?? ""}|${intento}`;
  const [resultado, setResultado] = useState<{ clave: string; carga: CargaHistorial } | null>(null);
  const carga: CargaHistorial = resultado?.clave === clave ? resultado.carga : { tipo: "cargando" };
  const [aAnular, setAAnular] = useState<PagoHistorial | null>(null);
  const [anulando, setAnulando] = useState(false);
  const [errorAnular, setErrorAnular] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const avisoRef = useRef<HTMLParagraphElement>(null);

  useEffect(() => {
    if (!abierto) return;
    const controller = new AbortController();
    listarPagosObligacion(obligacionId, empresa, controller.signal).then(
      (pagos) => {
        if (!controller.signal.aborted) setResultado({ clave, carga: { tipo: "listo", pagos } });
      },
      (e: unknown) => {
        if (!controller.signal.aborted)
          setResultado({ clave, carga: { tipo: "error", mensaje: mensajeErrorFijo(e, "No se pudo cargar el historial de pagos. Intenta de nuevo.", ERRORES_PAGOS) } });
      },
    );
    return () => controller.abort();
  }, [abierto, obligacionId, empresa, clave]);

  // Tras anular, el botón de la fila desaparece: el foco va al aviso para no perderse fuera del diálogo.
  useEffect(() => {
    if (aviso) avisoRef.current?.focus();
  }, [aviso]);

  function cerrarConfirmacion() {
    if (anulando) return;
    setAAnular(null);
    setErrorAnular(null);
  }

  async function confirmarAnulacion() {
    if (!aAnular || anulando) return;
    setAnulando(true);
    setErrorAnular(null);
    try {
      await anularPago(aAnular.id, empresa);
      setAnulando(false);
      setAAnular(null);
      setAviso("Pago anulado.");
      setIntento((n) => n + 1);
      onAnulado();
    } catch (e) {
      setAnulando(false);
      setErrorAnular(mensajeErrorFijo(e, "No se pudo anular el pago. Intenta de nuevo.", ERRORES_PAGOS));
    }
  }

  let cuerpo: ReactNode;
  if (carga.tipo === "cargando")
    cuerpo = (
      <p role="status" className={AYUDA_CLS}>
        Cargando pagos…
      </p>
    );
  else if (carga.tipo === "error")
    cuerpo = (
      <InlineAlert
        tone="error"
        action={
          <Button variant="secondary" size="sm" onClick={() => setIntento((n) => n + 1)}>
            Reintentar
          </Button>
        }
      >
        {carga.mensaje}
      </InlineAlert>
    );
  else if (carga.pagos.length === 0) cuerpo = <p className="text-sm text-flit-primary">Esta vigencia no tiene pagos registrados.</p>;
  else
    cuerpo = (
      <div className={CONTENEDOR_TABLA_CLS}>
        <table className="w-full border-collapse">
          <caption className="sr-only">{`Historial de pagos ${placa} ${vigencia}`}</caption>
          <thead>
            <tr>
              {["Fecha de pago", "Valor", "Fuente", "Registrado por", "Estado"].map((c) => (
                <th key={c} scope="col" className={`${CABECERA_TABLA_CLS}${c === "Valor" ? " text-right" : ""}`} style={CABECERA_TABLA_ESTILO}>
                  {c}
                </th>
              ))}
              {puedeAnular ? (
                <th scope="col" className={CABECERA_TABLA_CLS} style={CABECERA_TABLA_ESTILO}>
                  <span className="sr-only">Acciones</span>
                </th>
              ) : null}
            </tr>
          </thead>
          <tbody>
            {carga.pagos.map((p) => (
              <tr key={p.id} className={FILA_TABLA_CLS}>
                <td className={`${CELDA_TABLA_CLS} tabular-nums`}>{formatoFechaDia(p.fecha)}</td>
                <td className={`${CELDA_TABLA_CLS} text-right tabular-nums`}>{formatoMonto(p.monto)}</td>
                <td className={CELDA_TABLA_CLS}>{fuenteDe(p.origen)}</td>
                <td className={CELDA_TABLA_CLS}>{p.registradoPor ?? "Sin dato"}</td>
                <td className={CELDA_TABLA_CLS}>{p.anulado ? <StatusBadge tone="danger" label="Anulado" /> : <StatusBadge tone="success" label="Vigente" />}</td>
                {puedeAnular ? (
                  <td className={`${CELDA_TABLA_CLS} text-right`}>
                    {!p.anulado && p.origen !== "PORTAL" ? (
                      <Button
                        variant="secondary"
                        size="sm"
                        aria-label={`Anular pago del ${formatoFechaDia(p.fecha)}`}
                        onClick={() => {
                          setAviso(null);
                          setAAnular(p);
                        }}
                      >
                        Anular pago
                      </Button>
                    ) : null}
                  </td>
                ) : null}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    );

  return (
    <Modal open={abierto} onClose={onCerrar} title="Historial de pagos" description={`${placa} · vigencia ${vigencia}`} icono="pago" size="lg" busy={anulando}>
      <div className="flex flex-col gap-3">
        <div role="status" aria-live="polite" aria-atomic="true">
          {aviso ? (
            <p ref={avisoRef} tabIndex={-1} className="text-sm font-semibold text-flit-primary">
              {aviso}
            </p>
          ) : null}
        </div>
        {cuerpo}
      </div>
      {aAnular ? (
        <Modal
          open
          onClose={cerrarConfirmacion}
          title="Anular pago"
          icono="alerta"
          size="md"
          zClassName="z-[110]"
          closeOnBackdrop={false}
          busy={anulando}
          footer={
            <div className="flex flex-wrap justify-end gap-2">
              <Button variant="secondary" onClick={cerrarConfirmacion} disabled={anulando} data-autofocus>
                Cancelar
              </Button>
              <Button variant="alerta" cargando={anulando} onClick={() => void confirmarAnulacion()}>
                Anular pago
              </Button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <p className="text-sm text-flit-primary">
              {`Se anulará el pago de ${formatoMonto(aAnular.monto)} del ${formatoFechaDia(aAnular.fecha)} (${placa} · vigencia ${vigencia}). La vigencia vuelve al estado que tenía antes del pago.`}
            </p>
            {errorAnular ? (
              <p role="alert" className={ERROR_CLS}>
                {errorAnular}
              </p>
            ) : null}
          </div>
        </Modal>
      ) : null}
    </Modal>
  );
}
