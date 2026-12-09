'use client';

import { buttonClass } from '@flit/ui/Button';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { formatDateOnly } from '@/lib/format/date-only';
import { tramitesClient, type VehicleStateBlockInfo } from '@/lib/api/tramites-client';
import { resolveNuevoTramiteCode } from '@/lib/tramites/nuevo-tramite-resolver';
import { WizardModal } from './WizardModal';

/**
 * El bloqueo es de "ya matriculado" (RUNT ACTIVO o matrícula APROBADA en FLIT) o es forzable. Para
 * DESCONOCIDO (RUNT sin dato) y organismo no habilitado se mantiene el banner de siempre.
 */
export function esVehiculoYaMatriculado(block: VehicleStateBlockInfo): boolean {
  return (
    block.canForce === true ||
    block.vehicleStatus === 'ACTIVO' ||
    block.vehicleStatus === 'APROBADO_FLIT'
  );
}

/**
 * Paridad FLIT 1 — aviso cuando el vehículo ya figura matriculado. Todos los roles ven el modal con
 * «Ir a traspaso»; «Forzar matrícula» solo aparece si el backend marcó el bloqueo como forzable
 * (`canForce`, Admin FLIT). Cancelar deja el bloqueo de siempre visible.
 */
export function ForzarMatriculaModal({
  block,
  busy,
  error,
  onForzar,
  onTraspaso,
  onCancel,
}: {
  block: VehicleStateBlockInfo;
  /** Hay una acción en curso (forzar o resolver la ruta de traspaso): bloquea los botones. */
  busy: boolean;
  error: string | null;
  onForzar: () => void;
  onTraspaso: () => void;
  onCancel: () => void;
}) {
  const fecha = block.registrationDate ? formatDateOnly(block.registrationDate) : '';
  const organismo = block.transitOfficeName?.trim() ?? '';
  const puedeForzar = block.canForce === true;
  return (
    <WizardModal title="Vehículo ya matriculado" onClose={busy ? () => {} : onCancel}>
      <div className="space-y-4" aria-busy={busy}>
        <InlineAlert tone="warning">
          {puedeForzar
            ? 'Este vehículo ya cuenta con una matrícula registrada. Puedes iniciar un traspaso o, si corresponde, forzar la matrícula.'
            : 'Este vehículo ya cuenta con una matrícula registrada. Para continuar, inicia un traspaso.'}
        </InlineAlert>

        {(organismo || fecha) && (
          <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
            {organismo && (
              <>
                <dt className="font-semibold">Organismo de tránsito</dt>
                <dd>{organismo}</dd>
              </>
            )}
            {fecha && (
              <>
                <dt className="font-semibold">Fecha de registro</dt>
                <dd>{fecha}</dd>
              </>
            )}
          </dl>
        )}

        {error && <InlineAlert tone="error">{error}</InlineAlert>}

        {/* Pie de diálogo en una sola fila: Cancelar como acción ligera a la izquierda y las dos
            salidas reales a la derecha, en tamaño compacto (.btn.sm) para que no se partan. */}
        <div className="flex items-center justify-between gap-2 pt-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className={buttonClass({ variant: 'ghost', size: 'sm' })}
          >
            Cancelar
          </button>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={onTraspaso}
              disabled={busy}
              className={buttonClass({
                variant: puedeForzar ? 'secondary' : 'primary',
                size: 'sm',
                className: 'whitespace-nowrap',
              })}
            >
              Ir a traspaso
            </button>
            {puedeForzar && (
              <button
                type="button"
                onClick={onForzar}
                disabled={busy}
                className={buttonClass({ variant: 'primary', size: 'sm', className: 'whitespace-nowrap' })}
              >
                {busy ? 'Procesando…' : 'Forzar matrícula'}
              </button>
            )}
          </div>
        </div>
      </div>
    </WizardModal>
  );
}

/**
 * Ruta del asistente para un traspaso NUEVO, sin sembrar VIN ni placa: el trámite arranca desde
 * cero. El `code` sale del catálogo publicado (mismo resolvedor que el selector de «Nuevo trámite»);
 * si el catálogo no responde se cae al selector, que siempre es válido.
 */
export async function rutaTraspasoNuevo(): Promise<string> {
  try {
    const tipos = await tramitesClient.listPublishedProcedureTypes();
    const r = resolveNuevoTramiteCode({ tipo: 'TRASPASO', modalidadTraspaso: 'bilateral' }, tipos);
    if (r.ok) return `/tramites/nuevo/${encodeURIComponent(r.procedureTypeCode)}`;
  } catch {
    // Sin catálogo: se deja elegir en el selector.
  }
  return '/tramites/nuevo';
}

/** Mensaje claro para los errores del endpoint de forzar (403/422/409). */
export function mensajeErrorForzar(err: unknown): string {
  const { status, problem } = (err ?? {}) as { status?: unknown; problem?: unknown };
  const title =
    problem && typeof problem === 'object' ? (problem as { title?: unknown }).title : undefined;
  if (status === 403 || title === 'FORZAR_MATRICULA_SOLO_SUPERADMIN')
    return 'Solo el Admin FLIT puede forzar la matrícula.';
  if (title === 'FORZAR_MATRICULA_NO_APLICA')
    return 'Este trámite no admite forzar la matrícula.';
  if (status === 422) {
    const detail =
      problem && typeof problem === 'object' ? (problem as { detail?: unknown }).detail : undefined;
    if (typeof detail === 'string' && detail.trim()) return detail;
    return 'No se pudo forzar la matrícula. Reintenta.';
  }
  if (title === 'DUPLICATE_ACTIVE_PROCEDURE')
    return 'Ya existe un trámite activo para este vehículo. Retómalo desde el listado.';
  if (status === 409)
    return 'El trámite ya no es un borrador, por lo que no se puede forzar la matrícula.';
  return err instanceof Error && err.message ? err.message : 'No se pudo forzar la matrícula. Reintenta.';
}
