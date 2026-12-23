"use client";

import { useId, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { BOTON_SECUNDARIO_CLS, ERROR_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { ChipEstado } from "@/components/liquidaciones/ChipEstado";
import { mensajeErrorFijo } from "@/lib/errores";
import { descargarRecibo } from "@/lib/liquidaciones/api";
import { ACLARACIONES_DOCUMENTO, ERRORES_LIQUIDACIONES, PANTALLA, chipRecibo, esDocumentoPortal, motivoRecibo, nombreRecibo } from "@/lib/liquidaciones/estados";
import type { Recibo } from "@/lib/liquidaciones/tipos";

interface Props {
  liquidacionId: string;
  itemId: string;
  recibos: Recibo[];
  empresa: string | null;
  /** impuestos.recibos.descargar: sin él, solo el estado. */
  puedeDescargar: boolean;
  estado?: string | null;
  resultadoStatus?: string | null;
  /** Nivel del título «Documentos del portal»: uno más que el título que contiene la lista (h2 → 3, h4 → 5). */
  nivelTituloDocumentos?: 3 | 4 | 5 | 6;
}

const TITULO_DOCUMENTOS = "Documentos del portal";

const MENSAJE_SIN_RECIBOS = "Esta liquidación no tiene recibos.";
const MENSAJE_AL_DIA_SIN_DOCUMENTO = "Al día. El portal no entregó documento de paz y salvo.";

/**
 * Recibos de la placa (spec-visual §3.6, §1.4). Una fila por recibo con su nombre, el chip del estado y, con GUARDADO y
 * permiso, «Descargar recibo» por el proxy BFF (el PDF nunca viene del proveedor al navegador). Cada botón tiene su
 * estado propio: «Descargando…» con aria-busy y el error debajo con role="alert" y aria-describedby.
 */
export function ListaRecibos({ recibos, estado, resultadoStatus, nivelTituloDocumentos = 3, ...fila }: Props) {
  const idTitulo = useId();
  // 1.8.0: historial de pagos, estado de cuenta, notificación y constancia de consulta van aparte; no son recibos de pago
  // ni paz y salvo, así que no cuentan para «tiene recibos» ni para «al día».
  const pagos = recibos.filter((r) => !esDocumentoPortal(r.tipo));
  const documentos = recibos.filter((r) => esDocumentoPortal(r.tipo));
  const Titulo = `h${nivelTituloDocumentos}` as const;
  const alDia = estado === "EXITOSO" && resultadoStatus === "paz_y_salvo";
  return (
    <>
      {pagos.length === 0 ? (
        <p className="text-sm text-muted-foreground">{alDia ? MENSAJE_AL_DIA_SIN_DOCUMENTO : MENSAJE_SIN_RECIBOS}</p>
      ) : (
        <ul className="flex flex-col divide-y divide-[var(--table-row-border)]">
          {pagos.map((r) => (
            <FilaRecibo key={r.id} recibo={r} {...fila} />
          ))}
        </ul>
      )}
      {documentos.length > 0 ? (
        <section aria-labelledby={idTitulo} className="flex flex-col gap-1 border-t border-[var(--table-row-border)] pt-3">
          <Titulo id={idTitulo} className="text-sm font-semibold text-flit-primary">
            {TITULO_DOCUMENTOS}
          </Titulo>
          <ul className="flex flex-col divide-y divide-[var(--table-row-border)]">
            {documentos.map((r) => (
              <FilaRecibo key={r.id} recibo={r} {...fila} />
            ))}
          </ul>
        </section>
      ) : null}
    </>
  );
}

type PropsFila = Pick<Props, "liquidacionId" | "itemId" | "empresa" | "puedeDescargar"> & { recibo: Recibo };

function FilaRecibo({ recibo, liquidacionId, itemId, empresa, puedeDescargar }: PropsFila) {
  const idError = useId();
  const [descargando, setDescargando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const nombre = nombreRecibo(recibo);
  const motivo = recibo.estado === "GUARDADO" ? null : motivoRecibo(recibo.motivo, recibo.razon);
  const aclaracion = Object.prototype.hasOwnProperty.call(ACLARACIONES_DOCUMENTO, recibo.tipo) ? ACLARACIONES_DOCUMENTO[recibo.tipo] : null;

  async function bajar() {
    if (descargando) return;
    setDescargando(true);
    setError(null);
    try {
      await descargarRecibo(liquidacionId, itemId, recibo.id, empresa);
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se descargó el recibo. Intenta de nuevo.", ERRORES_LIQUIDACIONES));
    } finally {
      setDescargando(false);
    }
  }

  return (
    <li className="flex flex-wrap items-center justify-between gap-3 py-3">
      <div className="flex min-w-0 flex-col gap-1">
        <span className="text-sm font-semibold text-flit-primary">{nombre}</span>
        {aclaracion ? <span className={TEXTO_SECUNDARIO_CLS}>{aclaracion}</span> : null}
        <span className="flex flex-wrap items-center gap-2">
          <ChipEstado chip={chipRecibo(recibo.estado)} />
          {motivo ? <span className={TEXTO_SECUNDARIO_CLS}>{motivo}</span> : null}
        </span>
      </div>
      {recibo.estado === "GUARDADO" && puedeDescargar ? (
        <div className="flex flex-col items-end gap-1">
          <button
            type="button"
            onClick={() => void bajar()}
            aria-label={`${PANTALLA.accionDescargarRecibo}: ${nombre}`}
            aria-busy={descargando ? true : undefined}
            aria-describedby={error ? idError : undefined}
            className={BOTON_SECUNDARIO_CLS}
          >
            <Icono nombre="nube-bajar" size={16} />
            {descargando ? "Descargando…" : PANTALLA.accionDescargarRecibo}
          </button>
          {error ? (
            <p id={idError} role="alert" className={ERROR_CLS}>
              {error}
            </p>
          ) : null}
        </div>
      ) : null}
    </li>
  );
}
