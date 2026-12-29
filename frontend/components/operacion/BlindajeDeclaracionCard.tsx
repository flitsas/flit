'use client';

import { useEffect, useRef, useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import type { ProcedureAttachment } from '@/lib/api/types/procedure-runtime';
import { cn } from '@/lib/utils';
import { tramitesClient } from '@/lib/api/tramites-client';
import {
  BLINDAJE_DOC_TIPO,
  BLINDAJE_FLAG_FIELD_KEY,
  BLINDAJE_NIVEL_FIELD_KEY,
  BLINDAJE_OPCIONES,
  type BlindajeOpcion,
  blindajeCompleto,
  blindajeObservacionFur,
  dejaElVehiculoBlindado,
  esCertificadoDeBlindaje,
  parseBlindajeOpcion,
} from '@/lib/catalogs/blindaje';
import { WIZARD_INPUT, WIZARD_LABEL } from './wizard-field-styles';
import { esMotivoRequerido, useMotivoDocumento } from './use-motivo-documento';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";

interface DocumentoSugerido {
  /** Nombre legible del documento a adjuntar. NO es el nombre de archivo del cargue. */
  titulo: string;
  descripcion: string;
}

/**
 * Nota informativa de qué acredita el certificado de blindaje, según la opción declarada. Los
 * niveles 1 y 2 (blindaje civil) comparten trámite ante la SVSP; el nivel 3 (oficial/militar) lo
 * autoriza la entidad estatal competente, no la SVSP; el desmonte también se acredita —retirar un
 * blindaje se declara igual que instalarlo—.
 */
const NOTA_BLINDAJE_CIVIL: DocumentoSugerido = {
  titulo: 'Resolución SVSP y certificado de blindaje',
  descripcion:
    'Resolución de autorización de blindaje expedida por la Superintendencia de Vigilancia y Seguridad Privada, junto con el certificado de la empresa blindadora autorizada indicando el nivel de blindaje.',
};

const NOTA_BLINDAJE_OFICIAL: DocumentoSugerido = {
  titulo: 'Resolución oficial y certificado de blindaje',
  descripcion:
    'Resolución o autorización oficial de la entidad estatal competente, junto con el certificado de blindaje de la empresa contratada.',
};

const NOTA_DESMONTE_BLINDAJE: DocumentoSugerido = {
  titulo: 'Certificado y resolución de desmonte de blindaje',
  descripcion:
    'Certificado de desmonte expedido por la empresa blindadora autorizada, junto con la resolución de la SVSP que autoriza el retiro del blindaje.',
};

function notaBlindaje(opcion: BlindajeOpcion): DocumentoSugerido {
  switch (opcion) {
    case 'NIVEL_1':
    case 'NIVEL_2':
      return NOTA_BLINDAJE_CIVIL;
    case 'NIVEL_3':
      return NOTA_BLINDAJE_OFICIAL;
    case 'DESMONTE':
      return NOTA_DESMONTE_BLINDAJE;
  }
}

/**
 * Declaración de blindaje del tipo `BLINDAJE` (familia OTROS): qué se hace —instalar un nivel o
 * retirar el blindaje— y el certificado que lo acredita.
 *
 * <p>Antes esto era un párrafo informativo: el trámite afirmaba `blindaje = true` por su cuenta y no
 * preguntaba nada, de modo que un nivel 1, un nivel 3 y un desmonte salían con el FUR idéntico. El
 * nivel no cabe en la casilla del formulario —que es un SÍ/NO— así que viaja en las observaciones,
 * y el desmonte además invierte esa casilla: el vehículo queda SIN blindaje.</p>
 *
 * <p>El certificado se pide aquí, junto a la opción, y no solo en el checklist: es el documento que
 * acredita lo que este control declara, y separarlos obligaba al gestor a recordar la relación.
 * Sigue siendo el MISMO adjunto del checklist (`certificado_blindaje`), no una copia.</p>
 */
export function BlindajeDeclaracionCard({
  instanceId,
  readOnly,
  onCompletenessChange,
  onDocumentsChanged,
}: {
  instanceId: string | null;
  readOnly: boolean;
  /** Notifica si hay opción declarada + certificado adjunto (gate de Continuar). */
  onCompletenessChange?: (complete: boolean) => void;
  onDocumentsChanged?: () => void;
}) {
  const [opcion, setOpcion] = useState<BlindajeOpcion | null>(null);
  const [attachments, setAttachments] = useState<ProcedureAttachment[]>([]);
  const [saving, setSaving] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [deletingId, setDeletingId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const { exigeMotivo, pedirMotivo, dialogoMotivo } = useMotivoDocumento();

  useEffect(() => {
    if (!instanceId) return;
    let active = true;
    void tramitesClient
      .getInstance(instanceId)
      .then((d) => {
        if (!active) return;
        setOpcion(
          parseBlindajeOpcion(
            d?.fieldValues?.find((f) => f.fieldKey === BLINDAJE_NIVEL_FIELD_KEY)?.valueText,
          ),
        );
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [instanceId]);

  useEffect(() => {
    // Sin instancia no se limpia el estado: ya arranca vacío y sin instancia nunca se llenó. El
    // reset explícito sobraba y además encendía react-hooks/set-state-in-effect.
    if (!instanceId) return;
    let active = true;
    void tramitesClient
      .getAttachments(instanceId)
      .then((list) => {
        if (active) setAttachments(list);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [instanceId]);

  useEffect(() => {
    onCompletenessChange?.(blindajeCompleto(opcion, attachments));
  }, [opcion, attachments, onCompletenessChange]);

  const certificado = attachments.find(esCertificadoDeBlindaje);
  const disabled = readOnly || saving;
  const busy = uploading || deletingId !== null;

  const elegir = async (valor: string) => {
    const nueva = parseBlindajeOpcion(valor);
    if (!instanceId || !nueva) return;
    setSaving(true);
    setError(null);
    try {
      // La bandera se escribe DERIVADA de la opción, en el mismo PATCH: son un solo hecho, y
      // dejarlas viajar por separado permitía que un desmonte conservara `blindaje = true` de una
      // elección anterior y el FUR marcara la casilla al revés.
      await tramitesClient.patchFieldValues(instanceId, [
        { formFieldId: null, fieldKey: BLINDAJE_NIVEL_FIELD_KEY, valueText: nueva, valueJson: null },
        {
          formFieldId: null,
          fieldKey: BLINDAJE_FLAG_FIELD_KEY,
          valueText: dejaElVehiculoBlindado(nueva) ? 'true' : 'false',
          valueJson: null,
        },
      ]);
      setOpcion(nueva);
    } catch {
      setError('No se pudo guardar la opción de blindaje. Reintenta.');
    } finally {
      setSaving(false);
    }
  };

  const refrescarAdjuntos = async () => {
    if (!instanceId) return;
    const list = await tramitesClient.getAttachments(instanceId).catch(() => null);
    if (list) setAttachments(list);
    onDocumentsChanged?.();
  };

  // HU #15271 — el Super Admin cambia o borra el certificado dando un motivo.
  const reemplazarConMotivo = (file: File) =>
    pedirMotivo({
      accion: 'reemplazar',
      documento: 'Certificado de blindaje',
      ejecutar: async (motivo) => {
        await tramitesClient.adminCargarDocumento(instanceId!, {
          file,
          tipo: BLINDAJE_DOC_TIPO,
          observacion: motivo,
          ...(certificado ? { attachmentId: certificado.id } : {}),
        });
        await refrescarAdjuntos();
      },
    });

  const borrarConMotivo = (attachmentId: string) =>
    pedirMotivo({
      accion: 'borrar',
      documento: 'Certificado de blindaje',
      ejecutar: async (motivo) => {
        await tramitesClient.deleteAttachment(instanceId!, attachmentId, undefined, motivo);
        await refrescarAdjuntos();
      },
    });

  const subir = async (file: File) => {
    if (!instanceId || readOnly) return;
    setError(null);
    if (exigeMotivo && certificado) {
      await reemplazarConMotivo(file);
      return;
    }
    setUploading(true);
    try {
      await tramitesClient.uploadAttachment(instanceId, BLINDAJE_DOC_TIPO, file);
      await refrescarAdjuntos();
    } catch (err) {
      if (esMotivoRequerido(err)) await reemplazarConMotivo(file);
      else setError('No se pudo adjuntar el certificado. Reintenta.');
    } finally {
      setUploading(false);
    }
  };

  const borrar = async (attachmentId: string) => {
    if (!instanceId || readOnly) return;
    setError(null);
    if (exigeMotivo) {
      await borrarConMotivo(attachmentId);
      return;
    }
    setDeletingId(attachmentId);
    try {
      await tramitesClient.deleteAttachment(instanceId, attachmentId);
      await refrescarAdjuntos();
    } catch (err) {
      if (esMotivoRequerido(err)) await borrarConMotivo(attachmentId);
      else setError('No se pudo eliminar el certificado. Reintenta.');
    } finally {
      setDeletingId(null);
    }
  };

  const listo = opcion !== null && !!certificado;

  return (
    <div className="space-y-4">
      <p className="text-[13px] opacity-70">
        Escoge qué declara el trámite y adjunta el certificado: es lo que el FUR va a imprimir.
      </p>

      {dialogoMotivo}

      {error && (
        <p className="text-xs font-medium" style={{ color: 'var(--destructive)' }} role="alert">
          {error}
        </p>
      )}

      <div
        className={cn(
          'relative flex flex-col rounded-xl bg-card p-4 border border-[color:var(--di-border)] transition hover:border-[color:var(--di-action)] sm:max-w-sm',
          listo ? 'border' : 'border-2 border-dashed hover:border-flit-brand hover:bg-secondary',
        )}
        style={{ borderColor: 'var(--border)' }}
      >
        <span {...etiquetaKit(listo ? 'success' : 'danger', { className: 'absolute right-3 top-3' })}>
          <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
          {listo ? 'Validado' : '* Obligatorio'}
        </span>

        <p className="pr-28 text-[13px] font-semibold leading-tight" style={{ color: 'var(--color-flit-primary)' }}>
          Certificado de blindaje
        </p>
        <p className="mt-1 text-[11px] opacity-70">PDF, JPG hasta 5MB</p>
        {certificado && (
          <p className="mt-1 truncate text-[11px] opacity-60">{certificado.filename}</p>
        )}

        <div className="mt-3 space-y-1.5">
          <label htmlFor="blindaje-opcion" className={WIZARD_LABEL}>
            Opción del trámite *
          </label>
          <select
            id="blindaje-opcion"
            value={opcion ?? ''}
            disabled={disabled}
            onChange={(e) => void elegir(e.target.value)}
            className={`${WIZARD_INPUT} disabled:opacity-60`}
            aria-invalid={opcion === null}
          >
            <option value="">Selecciona una opción…</option>
            {BLINDAJE_OPCIONES.map((o) => (
              <option key={o.codigo} value={o.codigo}>
                {o.label}
              </option>
            ))}
          </select>
          {opcion === null && (
            <p className="text-[11px] font-medium" style={{ color: 'var(--destructive)' }}>
              Escoge el nivel de blindaje o el desmonte.
            </p>
          )}
          {!certificado && (
            <p className="text-[11px] font-medium" style={{ color: 'var(--destructive)' }}>
              Adjunta el certificado obligatorio.
            </p>
          )}
        </div>

        {/* Nota informativa: cuál documento acredita la opción elegida. Sin opción declarada aún
            no hay nada que sugerir —los tres grupos piden documentos distintos—. Pegada al botón
            que activa, es la que responde «qué adjunto aquí». */}
        {opcion && (
          <div
            className="mt-3 rounded-lg px-2.5 py-2 text-[11px] leading-snug"
            style={{ background: 'var(--surface-sunken)' }}
          >
            <p className="font-semibold" style={{ color: 'var(--color-flit-primary)' }}>
              <span className="font-normal opacity-70">Debes adjuntar: </span>
              {notaBlindaje(opcion).titulo}
            </p>
            <p className="mt-0.5 opacity-70">{notaBlindaje(opcion).descripcion}</p>
          </div>
        )}

        <div className="mt-auto flex flex-wrap items-center gap-2 pt-4">
          {instanceId && !readOnly ? (
            <>
              <input
                ref={inputRef}
                type="file"
                accept="application/pdf,image/jpeg,image/png,image/webp"
                className="hidden"
                aria-label="Adjuntar certificado de blindaje"
                onChange={(e) => {
                  const file = e.target.files?.[0];
                  e.target.value = '';
                  if (file) void subir(file);
                }}
              />
              <button
                type="button"
                onClick={() => inputRef.current?.click()}
                disabled={busy || disabled}
                className="inline-flex h-9 items-center gap-1.5 rounded-lg border bg-card px-4 text-[12px] font-semibold transition hover:bg-secondary disabled:cursor-not-allowed disabled:opacity-50 dark:bg-transparent"
                style={{
                  borderColor: certificado ? 'var(--color-flit-brand)' : 'var(--destructive)',
                  color: certificado ? 'var(--color-flit-brand)' : 'var(--destructive)',
                  borderWidth: certificado ? 1 : 2,
                }}
              >
                <Icono nombre="archivo" className="h-3.5 w-3.5" />
                {uploading ? 'Subiendo…' : certificado ? 'Reemplazar archivo' : 'Adjuntar archivo'}
              </button>
              {certificado && (
                <button
                  type="button"
                  onClick={() => void borrar(certificado.id)}
                  disabled={busy || disabled}
                  className="text-xs font-semibold disabled:opacity-50"
                  style={{ color: 'var(--destructive)' }}
                  aria-label="Borrar certificado de blindaje"
                >
                  {deletingId === certificado.id ? 'Borrando…' : 'Borrar'}
                </button>
              )}
            </>
          ) : (
            <p className="text-[11px] opacity-60">
              {certificado
                ? 'Documento adjunto'
                : 'Guarda el trámite para poder adjuntar el certificado.'}
            </p>
          )}
        </div>
      </div>

      <p
        aria-live="polite"
        className={cn('rounded-xl px-3 py-2 text-xs', opcion ? 'font-medium' : 'opacity-70')}
        style={
          opcion ? { background: 'color-mix(in srgb, var(--color-flit-brand) 8%, transparent)', color: 'var(--color-flit-brand)' } : undefined
        }
      >
        {opcion
          ? `Se registrará en el FUR — ${resumenFur(opcion)}`
          : 'Sin opción declarada: el FUR no puede decir qué blindaje se solicita.'}
      </p>
    </div>
  );
}

/**
 * Lo que el FUR va a imprimir, para que el gestor lo vea ANTES de generar el PDF: el texto de
 * observaciones y, junto a él, la casilla «vehículo blindado» —que es donde el desmonte se separa de
 * los tres niveles y donde más fácil sería equivocarse sin verlo.
 */
function resumenFur(opcion: BlindajeOpcion): string {
  const casilla = dejaElVehiculoBlindado(opcion) ? 'BLINDADO: SÍ' : 'BLINDADO: NO';
  return `${blindajeObservacionFur(opcion)} · ${casilla}`;
}
