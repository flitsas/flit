'use client';

import { useState, type FormEvent } from 'react';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { Modal } from '@/components/atom/Modal';
import { WIZARD_BTN_BRAND, WIZARD_BTN_SOLID, WIZARD_INPUT, WIZARD_LABEL } from './wizard-field-styles';

/**
 * Desenlaces de la consulta de persona natural cuando el RUNT no la entrega: falla del proveedor
 * (aviso informativo, sin captura manual) y sin datos (confirmación manual bajo responsabilidad).
 */

/** Tope por campo que acepta el backend. */
const MAX_NAME_LENGTH = 100;

/** Letras (con tildes y ñ), espacios, apóstrofo, guion y punto: lo mismo que acepta el backend. */
const NAME_PATTERN = /^(?=.*\p{L})[\p{L} '.-]+$/u;
const NAME_ERROR = 'Usa solo letras, espacios, apóstrofo, guion y punto.';

/** El teclado del celular cambia el apóstrofo por uno tipográfico. */
const cleanName = (value: string) => value.normalize('NFC').replace(/[\u2018\u2019]/g, "'").trim();

const PRIMARY_BUTTON = `${WIZARD_BTN_BRAND} min-h-11`;

/** En celular la acción baja a su propia línea para no estrechar el texto. */
const ACTION_WRAPS =
  'flex-wrap sm:flex-nowrap max-sm:[&>div:last-child]:flex max-sm:[&>div:last-child]:basis-full max-sm:[&>div:last-child]:justify-end';

/** Solo informa: se quita al volver a consultar con el botón de siempre. */
export function RuntUnavailableAlert() {
  return (
    <InlineAlert tone="error" title="El RUNT no está respondiendo">
      No pudimos consultar este documento. Intenta de nuevo en unos minutos.
    </InlineAlert>
  );
}

/** Se cerró el modal sin confirmar: se reabre sin volver a consultar. */
export function RuntNoDataAlert({ rol, onConfirm }: { rol: string; onConfirm: () => void }) {
  return (
    <InlineAlert
      tone="warning"
      className={ACTION_WRAPS}
      action={
        <button
          type="button"
          onClick={onConfirm}
          className={PRIMARY_BUTTON}
          style={{ backgroundColor: WIZARD_BTN_SOLID }}
        >
          Confirmar datos
        </button>
      }
    >
      El RUNT no entregó datos de este {rol}. Confirma sus nombres y apellidos.
    </InlineAlert>
  );
}

export function RuntManualConfirmationModal({
  rol,
  documento,
  onClose,
  onConfirm,
}: {
  /** Nombre del rol en minúscula: comprador, vendedor, locatario, representante legal. */
  rol: string;
  /** Tipo y número consultados, p. ej. «CC 123». */
  documento: string;
  onClose: () => void;
  onConfirm: (nombres: string, apellidos: string) => Promise<void>;
}) {
  const [nombres, setNombres] = useState('');
  const [apellidos, setApellidos] = useState('');
  const [accepted, setAccepted] = useState(false);
  const [saving, setSaving] = useState(false);
  const [failure, setFailure] = useState<'not_allowed' | 'other' | null>(null);

  const valid = (value: string) => NAME_PATTERN.test(cleanName(value));
  const ready =
    valid(nombres) && valid(apellidos) && accepted && !saving && failure !== 'not_allowed';

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    // El portal no saca el evento del árbol de React: sin esto puede enviar el formulario de actores.
    e.stopPropagation();
    if (!ready) return;
    setSaving(true);
    setFailure(null);
    try {
      await onConfirm(cleanName(nombres), cleanName(apellidos));
    } catch (err) {
      setFailure((err as { status?: unknown } | null)?.status === 409 ? 'not_allowed' : 'other');
      setSaving(false);
    }
  };

  const fields = [
    { id: 'runt-manual-nombres', label: 'Nombres', value: nombres, set: setNombres },
    { id: 'runt-manual-apellidos', label: 'Apellidos', value: apellidos, set: setApellidos },
  ];

  return (
    <Modal
      open
      onClose={onClose}
      title={`El RUNT no entregó datos de este ${rol}`}
      icono="alerta"
      size="md"
      busy={saving}
      // En celular se ancla arriba: centrado, el teclado de iOS tapa campos y botón.
      panelClassName="max-sm:self-start"
      closeOnBackdrop={false}
    >
      <form onSubmit={handleSubmit} className="space-y-4">
        <p className="text-sm leading-relaxed">
          Escribe los nombres y apellidos de <strong>{documento}</strong> tal como aparecen en el documento.
        </p>

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          {fields.map((f) => {
            const invalid = !!f.value.trim() && !valid(f.value);
            return (
              <div key={f.id}>
                <label htmlFor={f.id} className={`${WIZARD_LABEL} mb-1.5`}>
                  {f.label} <span aria-hidden="true">*</span>
                </label>
                <input
                  id={f.id}
                  type="text"
                  required
                  autoComplete="off"
                  autoCorrect="off"
                  spellCheck={false}
                  autoCapitalize="words"
                  enterKeyHint={f.id === 'runt-manual-nombres' ? 'next' : 'done'}
                  maxLength={MAX_NAME_LENGTH}
                  value={f.value}
                  onChange={(e) => f.set(e.target.value)}
                  aria-invalid={invalid}
                  aria-describedby={invalid ? `${f.id}-error` : undefined}
                  className={WIZARD_INPUT}
                />
                {invalid && (
                  <InlineAlert id={`${f.id}-error`} tone="warning" compact className="mt-1">
                    {NAME_ERROR}
                  </InlineAlert>
                )}
              </div>
            );
          })}
        </div>

        <InlineAlert
          tone="pending"
          title="Atención: quedas como responsable de estos datos."
          className="border-2!"
        >
          Este {rol} debe estar inscrito en el RUNT. Si no lo está, el organismo de tránsito no
          aprobará el trámite.
        </InlineAlert>

        <label className="flex cursor-pointer items-start gap-3 text-sm leading-relaxed">
          <input
            type="checkbox"
            checked={accepted}
            onChange={(e) => setAccepted(e.target.checked)}
            className="mt-0.5 h-4 w-4 shrink-0 cursor-pointer accent-flit-brand max-lg:h-6 max-lg:w-6"
          />
          <span>
            Verifiqué los nombres y apellidos y confirmo que la persona está inscrita en el RUNT.
          </span>
        </label>

        {failure && (
          <InlineAlert tone="error">
            {failure === 'not_allowed'
              ? 'Ya no puedes confirmar estos datos. Cierra esta ventana y consulta el documento de nuevo.'
              : 'No pudimos guardar la confirmación. Intenta de nuevo.'}
          </InlineAlert>
        )}

        <div className="flex justify-end">
          <button
            type="submit"
            disabled={!ready}
            className={`${PRIMARY_BUTTON} w-full sm:w-auto`}
            style={{ backgroundColor: WIZARD_BTN_SOLID }}
          >
            {saving ? 'Confirmando…' : 'Confirmar datos'}
          </button>
        </div>
      </form>
    </Modal>
  );
}
