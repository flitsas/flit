'use client';

import { useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import { tramitesClient, TramitesApiError } from '@/lib/api/tramites-client';
import type {
  EditarPrevalidacionRequest,
  EditarPrevalidacionResult,
  TenantBiometricValidation,
} from '@/lib/api/types/procedure-runtime';
import { buttonClass } from '@flit/ui/Button';
import {
  DIALOGO_FRANJA_CIRCULO,
  DIALOGO_PANEL,
  DIALOGO_PIE,
} from '@/components/operacion/dialogo-propio';
import { MODAL_CABECERA_CLS, MODAL_CERRAR_CLS, MODAL_TITULO_CLS, MODAL_VELO_CLS } from "@flit/ui/Modal";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { admiteCambioDeCorreo } from '@/lib/identity/manual-flow';

/**
 * Formulario de edición de una prevalidación STANDALONE (HU #10944 — Feature #10864, CF-03;
 * CF-01 Feature #11004: solo persona natural — sin representante legal).
 *
 * Solo `nombre` y `correo` del titular son editables (D7). El tipo/número de documento se muestran
 * DESHABILITADOS con la razón visible (definen la identidad) — nunca se envían al backend desde esta
 * pantalla. El correo arranca vacío ("dejar en blanco = no cambiarlo").
 */
export interface PrevalidacionEditFormProps {
  row: TenantBiometricValidation;
  onClose: () => void;
  onSaved: (result: EditarPrevalidacionResult) => void;
  /** HU #10944 AC5 — informa al padre que se detectó un 429 (cooldown/tope) para reflejarlo en la fila. */
  onRateLimited?: (info: RateLimitInfo) => void;
  /** HU #10944 AC4/D9 — informa al padre que la identidad ya está aprobada (409), para ofrecer "Nueva prevalidación". */
  onIdentidadAprobada?: () => void;
}

export interface RateLimitInfo {
  cooldownMinutes?: number;
  maxedOut?: boolean;
}

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/**
 * Extrae del texto de error (ya en español, tal cual lo entrega el backend vía ProblemDetails.detail
 * — D10) los minutos de cooldown restantes o si se agotó el tope de reenvíos. Fuente única del
 * mensaje: el backend; esta función solo detecta la SEÑAL para poder deshabilitar el botón, no
 * reformula el texto mostrado al operador.
 */
export function parseRateLimitDetail(message: string): RateLimitInfo {
  const cooldownMatch = /espera\s+(\d+)\s+minuto/i.exec(message);
  if (cooldownMatch) {
    return { cooldownMinutes: Number(cooldownMatch[1]) };
  }
  if (/agotaron los reenv[ií]os/i.test(message)) {
    return { maxedOut: true };
  }
  return {};
}

export function PrevalidacionEditForm({
  row,
  onClose,
  onSaved,
  onRateLimited,
  onIdentidadAprobada,
}: PrevalidacionEditFormProps) {
  const [name, setName] = useState(row.name);
  const [email, setEmail] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [apiError, setApiError] = useState<string | null>(null);
  const [offerNueva, setOfferNueva] = useState(false);
  useBloqueoScroll(true);
  const correoEditable = admiteCambioDeCorreo(row);

  const emailTrim = email.trim();
  const emailInvalid = emailTrim !== '' && !EMAIL_RE.test(emailTrim);
  const willResend = emailTrim !== '';
  const hasErrors = emailInvalid;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (hasErrors) return;

    setSubmitting(true);
    setApiError(null);
    setOfferNueva(false);
    try {
      const body: EditarPrevalidacionRequest = {};
      const nameTrim = name.trim();
      if (nameTrim !== '' && nameTrim !== row.name) body.name = nameTrim;
      if (emailTrim !== '') body.email = emailTrim;

      const result = await tramitesClient.editPrevalidacion(row.id, body);
      onSaved(result);
    } catch (err) {
      if (err instanceof TramitesApiError) {
        setApiError(err.message);
        if (err.status === 409 && /aprobada/i.test(err.message)) {
          setOfferNueva(true);
          onIdentidadAprobada?.();
        }
        if (err.status === 429) {
          onRateLimited?.(parseRateLimitDetail(err.message));
        }
      } else {
        setApiError(err instanceof Error ? err.message : 'No se pudo guardar la edición.');
      }
    } finally {
      setSubmitting(false);
    }
  };

  const fieldClass =
    'w-full rounded-xl border px-3 py-2 text-sm outline-none transition focus:border-flit-brand focus:ring-2 focus:ring-flit-brand/20 disabled:opacity-60 border-border';

  return (
    <div
      className={`fixed inset-0 z-50 flex items-center justify-center px-4 ${MODAL_VELO_CLS}`}
      role="dialog"
      aria-modal="true"
      aria-labelledby="pv-edit-title"
    >
      <div className={`${DIALOGO_PANEL} w-full max-w-lg`}>
        <div className={MODAL_CABECERA_CLS}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <Icono nombre="lapiz" disco size={52} />
          <h2 id="pv-edit-title" className={MODAL_TITULO_CLS}>
            Editar prevalidación
          </h2>
          <button
            type="button"
            onClick={onClose}
            aria-label="Cerrar formulario de edición"
            className={MODAL_CERRAR_CLS}
          >
            <Icono nombre="cerrar" className="h-5 w-5" />
          </button>
        </div>

        <form onSubmit={(e) => void handleSubmit(e)} noValidate>
          <div className="space-y-4 overflow-y-auto overscroll-contain max-h-[70dvh] px-6 py-5">
            {/* Documento — NO editable (D7) */}
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <div>
                <label htmlFor="pv-edit-docType" className="mb-1 block text-xs font-medium text-foreground">
                  Tipo de documento
                </label>
                <input
                  id="pv-edit-docType"
                  type="text"
                  value={row.documentType}
                  disabled
                  readOnly
                  className={fieldClass}
                  aria-describedby="pv-edit-doc-reason"
                />
              </div>
              <div>
                <label htmlFor="pv-edit-docNum" className="mb-1 block text-xs font-medium text-foreground">
                  Número de documento
                </label>
                <input
                  id="pv-edit-docNum"
                  type="text"
                  value={row.documentNumber}
                  disabled
                  readOnly
                  className={fieldClass}
                  aria-describedby="pv-edit-doc-reason"
                />
              </div>
            </div>
            <p id="pv-edit-doc-reason" className="flex items-start gap-1.5 text-[11px] opacity-70">
              <Icono nombre="candado" className="h-3.5 w-3.5 shrink-0 mt-0.5" />
              El tipo y el número de documento no son editables porque definen la identidad. Para
              corregirlos, anula este registro y crea una prevalidación nueva.
            </p>

            {/* Nombre */}
            <div>
              <label htmlFor="pv-edit-name" className="mb-1 block text-xs font-medium text-foreground">
                Nombre
              </label>
              <input
                id="pv-edit-name"
                type="text"
                value={name}
                onChange={(e) => setName(e.target.value)}
                disabled={submitting}
                className={fieldClass}
              />
            </div>

            {/* Correo */}
            <div>
              <label htmlFor="pv-edit-email" className="mb-1 block text-xs font-medium text-foreground">
                Nuevo correo electrónico
              </label>
              <input
                id="pv-edit-email"
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                disabled={submitting || !correoEditable}
                placeholder="Déjalo en blanco para no cambiarlo"
                autoComplete="off"
                className={fieldClass}
                aria-describedby={emailInvalid ? 'pv-edit-email-err' : 'pv-edit-email-hint'}
                aria-invalid={emailInvalid}
              />
              <p id="pv-edit-email-hint" className="mt-1 text-[11px] opacity-60">
                {correoEditable
                  ? 'El correo actual no se muestra aquí por privacidad. Escribe el nuevo correo completo solo si quieres cambiarlo.'
                  : 'En una validación manual el correo solo se puede cambiar mientras se espera la captura de la persona.'}
              </p>
              {emailInvalid && (
                <p id="pv-edit-email-err" className="mt-1 text-[11px] text-destructive" role="alert">
                  Correo inválido
                </p>
              )}
            </div>

            {/* Aviso de reenvío ANTES de guardar (AC1) */}
            {willResend && (
              <div
                className="flex items-start gap-2 rounded-xl border p-3 text-xs"
                style={{ borderColor: 'var(--color-flit-brand)', background: 'color-mix(in srgb, var(--color-flit-brand) 6%, transparent)', color: 'var(--foreground)' }}
                role="status"
                aria-live="polite"
              >
                <Icono nombre="alerta" className="h-4 w-4 shrink-0 mt-0.5" style={{ color: 'var(--color-flit-brand)' }} />
                <span>
                  {row.provider === 'manual'
                    ? 'Al guardar, se enviará un enlace nuevo de captura al correo nuevo y el enlace anterior dejará de funcionar.'
                    : 'Al guardar, la validación se reenviará al nuevo correo y el enlace anterior dejará de funcionar.'}
                </span>
              </div>
            )}

            {/* Error de API */}
            {apiError && (
              <div
                className="flex items-start gap-2 rounded-xl border p-3 text-xs"
                style={{ borderColor: 'var(--badge-danger-border)', background: 'var(--badge-danger-bg)', color: 'var(--badge-danger-fg)' }}
                role="alert"
                aria-live="assertive"
              >
                <IconoAviso tipo="error" className="h-4 w-4 shrink-0 mt-0.5" />
                <div className="space-y-2">
                  <span>{apiError}</span>
                  {offerNueva && (
                    <p className="opacity-80">
                      Para revalidar a esta persona, cierra este formulario y usa la acción
                      &quot;Nueva prevalidación&quot;.
                    </p>
                  )}
                </div>
              </div>
            )}
          </div>

          <div className={`flex justify-end gap-3 px-6 py-4 ${DIALOGO_PIE}`}>
            <button
              type="button"
              onClick={onClose}
              disabled={submitting}
              className={buttonClass({ variant: 'secondary', size: 'sm' })}
            >
              Cancelar
            </button>
            <button
              type="submit"
              disabled={submitting || hasErrors}
              className={buttonClass({ size: 'sm' })}
            >
              {submitting && <Icono nombre="girador" className="h-4 w-4 animate-spin" />}
              {submitting ? 'Guardando…' : willResend ? 'Guardar y reenviar' : 'Guardar cambios'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

/**
 * Panel de resultado tras un reenvío (automático al editar el correo, o manual) — HU #10944, AC1/AC2.
 * Mismo patrón visual que `PrevalidacionSuccessPanel` (HU #10868), adaptado a la forma de
 * `EditarPrevalidacionResult`/`ReenviarPrevalidacionResult` (contrato real: `{ validation, captureUrl,
 * resent/queued }`, no el shape aplanado que usa el panel de creación). Bug #14674: el enlace de
 * captura nunca se muestra ni se copia; solo se informa el correo al que se envió.
 */
export interface PrevalidacionResendResultPanelProps {
  email: string;
  queued?: boolean;
  /** Rondas tras este reenvío, y el máximo: los mismos números de la columna Rondas. Sin ellos (flujo manual) no se pintan. */
  usados?: number;
  max?: number;
  /** Bug #15314 — `false` = el correo con el enlace manual nuevo no salió y el anterior ya no vale. */
  enlaceManualEnviado?: boolean | null;
  onClose: () => void;
  /**
   * Aviso previo cuando el reenvío nace de intentar crear una prevalidación de un documento que ya
   * tenía validación en el tenant: hay que decir POR QUÉ no se creó una nueva.
   */
  notice?: string;
}

export function PrevalidacionResendResultPanel({
  email,
  queued,
  usados,
  max,
  enlaceManualEnviado,
  onClose,
  notice,
}: PrevalidacionResendResultPanelProps) {
  useBloqueoScroll(true);
  const sinEnviar = enlaceManualEnviado === false;

  return (
    <div
      className={`fixed inset-0 z-50 flex items-center justify-center px-4 ${MODAL_VELO_CLS}`}
      role="dialog"
      aria-modal="true"
      aria-labelledby="pv-resend-title"
    >
      <div className={`${DIALOGO_PANEL} w-full max-w-md`}>
        <div className={MODAL_CABECERA_CLS}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <Icono nombre={sinEnviar ? 'alerta' : 'check'} disco size={52} />
          <h2 id="pv-resend-title" className={MODAL_TITULO_CLS}>
            {sinEnviar ? 'El enlace nuevo no se envió' : 'Validación reenviada'}
          </h2>
        </div>
        <div className="p-8 pt-6 text-center">
        {notice && (
          <p
            className="mt-2 rounded-xl border px-3 py-2 text-xs"
            style={{ borderColor: 'var(--color-flit-brand)', background: 'color-mix(in srgb, var(--color-flit-brand) 8%, transparent)', color: 'var(--color-flit-primary)' }}
          >
            {notice}
          </p>
        )}
        {sinEnviar ? (
          <p className="mt-2 text-sm font-semibold text-destructive" role="alert">
            No se pudo enviar el correo a {email}. El enlace anterior ya no es válido, así que la persona no tiene
            un enlace para validarse: vuelve a enviarlo o pide al Super Admin que lo regenere.
          </p>
        ) : (
          <p className="mt-2 text-sm opacity-70" role="status" aria-live="polite">
            {queued
              ? `El proveedor no respondió en este momento. La validación quedó encolada y se reintentará automáticamente hacia ${email}.`
              : `Se envió un enlace nuevo a ${email}.`}
          </p>
        )}

        {usados != null && max != null ? (
          <p className="mt-4 text-xs opacity-60">
            Rondas: {usados} de {max}.
          </p>
        ) : null}

        <div className="mt-6 flex justify-center">
          <button
            type="button"
            onClick={onClose}
            className={buttonClass({ size: 'sm' })}
          >
            Cerrar
          </button>
        </div>
        </div>
      </div>
    </div>
  );
}
