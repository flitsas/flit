'use client';

import { useId, useState } from 'react';
import { Modal } from '@/components/atom/Modal';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { CARGA_DOC_OBSERVACION_MAX, mensajeErrorCargaDocumento } from './AdminCargarDocumentoModal';
import { WIZARD_CTA_GRADIENT } from './wizard-field-styles';

export type AccionMotivo = 'reemplazar' | 'borrar';

const TEXTOS: Record<AccionMotivo, { titulo: string; confirmar: string; aviso: string; pregunta: string }> = {
  reemplazar: {
    titulo: 'Reemplazar documento',
    confirmar: 'Reemplazar archivo',
    aviso: 'El documento actual quedará como versión anterior. Solo la verá el Super Admin.',
    pregunta: '¿Por qué cambias este documento?',
  },
  borrar: {
    titulo: 'Borrar documento',
    confirmar: 'Borrar documento',
    aviso: 'El documento se retira del trámite y su versión se conserva. Solo la verá el Super Admin.',
    pregunta: '¿Por qué borras este documento?',
  },
};

interface Props {
  accion: AccionMotivo;
  /** Nombre del documento afectado. */
  documento: string;
  /** Aclaración adicional, cuando cancelar tiene una consecuencia que conviene decir. */
  nota?: string;
  onCancel: () => void;
  /** Guarda el cambio. Si lanza, la ventana queda abierta con el error para reintentar. */
  onConfirm: (motivo: string) => Promise<void>;
}

/**
 * HU #15271 — el asistente pide el motivo cuando el Super Admin reemplaza o borra un documento. Se
 * monta solo mientras hay una petición pendiente, así que cada apertura arranca vacía.
 */
export function MotivoDocumentoModal({ accion, documento, nota, onCancel, onConfirm }: Props) {
  const id = useId();
  const [motivo, setMotivo] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const textos = TEXTOS[accion];
  const puedeConfirmar = motivo.trim().length > 0 && !busy;

  const confirmar = async () => {
    if (!puedeConfirmar) return;
    setBusy(true);
    setError(null);
    try {
      await onConfirm(motivo.trim());
    } catch (e) {
      setError(mensajeErrorCargaDocumento(e));
      setBusy(false);
    }
  };

  return (
    <Modal
      open
      onClose={onCancel}
      title={textos.titulo}
      titleClassName="text-base font-bold text-flit-brand"
      icono="archivo"
      description={documento}
      size="sm"
      busy={busy}
    >
      {/* El modal se porta a body: se corta el burbujeo de React hacia la casilla que lo abrió. */}
      <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
        <p className="text-xs text-muted-foreground">{textos.aviso}</p>
        {nota ? <p className="text-xs text-muted-foreground">{nota}</p> : null}
        <div className="space-y-1">
          <label className="block text-xs font-semibold text-foreground" htmlFor={id}>
            Motivo
          </label>
          <textarea
            id={id}
            value={motivo}
            onChange={(e) => setMotivo(e.target.value)}
            disabled={busy}
            rows={3}
            maxLength={CARGA_DOC_OBSERVACION_MAX}
            required
            aria-required="true"
            placeholder={textos.pregunta}
            className="w-full resize-none rounded-xl border px-3 py-2 text-sm text-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-flit-brand dark:bg-transparent"
            style={{ borderColor: 'var(--border)' }}
          />
          <p className="text-right text-[11px] text-muted-foreground">
            {motivo.length}/{CARGA_DOC_OBSERVACION_MAX}
          </p>
        </div>

        {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}

        <div className="flex flex-col-reverse gap-3 pt-1 sm:flex-row">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="flex-1 rounded-xl border py-2.5 text-sm font-medium text-foreground transition hover:bg-secondary disabled:cursor-not-allowed disabled:opacity-60"
            style={{ borderColor: 'var(--border)' }}
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={() => void confirmar()}
            disabled={!puedeConfirmar}
            className="flex-1 rounded-xl py-2.5 text-sm font-semibold text-white transition disabled:cursor-not-allowed disabled:opacity-60"
            style={{ background: WIZARD_CTA_GRADIENT }}
          >
            {busy ? 'Guardando…' : textos.confirmar}
          </button>
        </div>
      </div>
    </Modal>
  );
}
