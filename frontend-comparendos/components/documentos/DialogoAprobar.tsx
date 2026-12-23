"use client";

import { useState, type ReactNode } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { BOTON_PRIMARIO_CLS, ETIQUETA_CLS, INPUT_CLS, controlCls } from "@/components/ui/estilos";

/**
 * Aprobar o publicar algo que cambia lo que sale hacia afuera (el texto legal, el membrete): muestra lo que se aprueba,
 * dice qué cambia y desde cuándo, y pide una nota. El botón queda bloqueado con su razón a la vista: nadie aprueba lo que
 * no ha podido ver.
 */
export function DialogoAprobar({ titulo, descripcion, aviso, accion, accionOcupada, bloqueo, pideNota = false, onAprobar, onCerrar, children }: {
  titulo: string;
  descripcion?: string;
  /** Qué cambia al aprobar y para quién. */
  aviso: ReactNode;
  /** El verbo del botón: «Aprobar texto», «Publicar membrete». */
  accion: string;
  accionOcupada: string;
  /** Por qué todavía no se puede (la vista previa no ha cargado…). Vacío = sí se puede. */
  bloqueo?: string | null;
  pideNota?: boolean;
  /** Si falla, lanza: el mensaje queda en el diálogo y se puede volver a intentar. */
  onAprobar: (nota: string) => Promise<void>;
  onCerrar: () => void;
  /** Lo que se aprueba: la vista previa. */
  children?: ReactNode;
}) {
  const [nota, setNota] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [ocupado, setOcupado] = useState(false);
  const razon = bloqueo ?? (pideNota && !nota.trim() ? "Escribe la nota de la revisión." : null);

  const aprobar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await onAprobar(nota.trim());
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo completar. Vuelve a intentar.");
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      busy={ocupado}
      size={children ? "2xl" : "md"}
      title={titulo}
      description={descripcion}
      footer={
        <div className="flex flex-col gap-2">
          {razon && <p className="text-right text-xs text-muted-foreground" id="razon-aprobar">{razon}</p>}
          <div className="flex flex-wrap justify-end gap-2">
            <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
              Cancelar
            </button>
            <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado || razon !== null} aria-describedby={razon ? "razon-aprobar" : undefined} onClick={aprobar}>
              {ocupado ? accionOcupada : accion}
            </button>
          </div>
        </div>
      }
    >
      <div className="flex min-w-0 flex-col gap-4">
        {/* Se empieza por leer qué cambia: sin esto el foco va a la nota y el diálogo abre desplazado hasta ella. */}
        <div data-autofocus tabIndex={-1} className="outline-none">
          <InlineAlert tone="info" compact>{aviso}</InlineAlert>
        </div>
        {children}
        {pideNota && (
          <label className={ETIQUETA_CLS}>
            Nota de la revisión
            <textarea className={INPUT_CLS} rows={3} maxLength={500} value={nota} onChange={(e) => setNota(e.target.value)} />
          </label>
        )}
        {error && <InlineAlert tone="error" compact>{error}</InlineAlert>}
      </div>
    </Modal>
  );
}
