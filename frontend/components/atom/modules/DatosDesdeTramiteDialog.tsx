'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Modal } from '@/components/atom/Modal';
import { InlineAlert } from '@/components/atom/InlineAlert';
import {
  AssociatedProceduresList,
  buildAssociatedProcedures,
  type AssociatedProcedureItem,
} from '@/components/atom/modules/AssociatedProceduresList';
import { useWizardFocusTrap } from '@/components/operacion/use-wizard-focus-trap';
import { tramitesClient } from '@/lib/api/tramites-client';
import type { BiometricValidation, TenantBiometricValidation } from '@/lib/api/types/procedure-runtime';
import { buttonClass } from '@flit/ui/Button';

/**
 * Bug #15314 — los datos de una validación ASOCIADA a un trámite se corrigen desde el trámite: este aviso lo
 * explica y enlaza cada trámite de la identidad. No hay formulario.
 */

/** Todos los trámites de la identidad (una persona puede estar en varios), sin repetir. */
export function tramitesDeValidaciones(
  validaciones: ReadonlyArray<
    Pick<
      BiometricValidation,
      'procedureInstanceId' | 'referenceNumber' | 'modalidad' | 'procedureStatus' | 'linkedProcedures'
    >
  >,
): AssociatedProcedureItem[] {
  const porId = new Map<string, AssociatedProcedureItem>();
  for (const v of validaciones) {
    const items = buildAssociatedProcedures({
      instanceId: v.procedureInstanceId,
      referenceNumber: v.referenceNumber,
      modalidad: v.modalidad,
      status: v.procedureStatus,
      linkedProcedures: v.linkedProcedures,
    });
    for (const item of items) {
      const previo = porId.get(item.instanceId);
      // AB#15144 — el mismo trámite puede llegar primero sin estado o sin tipo: se completa, no se descarta.
      porId.set(item.instanceId, {
        ...item,
        ...previo,
        status: previo?.status ?? item.status,
        modalidad: previo?.modalidad || item.modalidad,
        primary: false,
      });
    }
  }
  return [...porId.values()];
}

export function DatosDesdeTramiteDialog({
  row,
  onClose,
}: {
  row: TenantBiometricValidation;
  onClose: () => void;
}) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const cerrarRef = useRef<HTMLButtonElement | null>(null);
  useWizardFocusTrap(containerRef, { active: true, onEscape: onClose, initialFocusRef: cerrarRef });

  const [otros, setOtros] = useState<AssociatedProcedureItem[]>([]);
  const [cargando, setCargando] = useState(true);
  const [fallo, setFallo] = useState(false);

  const cargar = useCallback(async () => {
    setCargando(true);
    setFallo(false);
    try {
      const res = await tramitesClient.listPersonBiometricValidations(row.documentType, row.documentNumber, {
        page: 1,
        pageSize: 50,
      });
      setOtros(tramitesDeValidaciones(res.validations));
    } catch {
      setFallo(true);
    } finally {
      setCargando(false);
    }
  }, [row.documentType, row.documentNumber]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- fetch async al abrir
    void cargar();
  }, [cargar]);

  // El trámite de la fila se conoce sin consultar: se muestra siempre, aunque la búsqueda falle.
  const delaFila: AssociatedProcedureItem[] = row.instanceId
    ? [{ instanceId: row.instanceId, referenceNumber: row.referenceNumber ?? 'Trámite sin número', modalidad: row.modalidad }]
    : [];
  // El trámite de la fila toma de la consulta lo que la fila no trae (su estado).
  const consultado = otros.find((t) => t.instanceId === row.instanceId);
  const tramites = [
    ...delaFila.map((t) => ({ ...t, status: consultado?.status, modalidad: t.modalidad || consultado?.modalidad })),
    ...otros.filter((t) => t.instanceId !== row.instanceId),
  ];

  return (
    <Modal open onClose={onClose} title="Los datos se corrigen desde el trámite" icono="alerta" size="sm">
      <div ref={containerRef} className="space-y-3 text-xs">
        <p>
          La validación de <span className="font-semibold">{row.name}</span> está asociada a un trámite. Para corregir
          su nombre, correo o teléfono, abre el trámite, edita los datos de esa persona y guarda. Si el trámite ya no
          se puede editar, hay que devolverlo a subsanación.
        </p>

        {cargando ? (
          <p role="status" aria-live="polite" className="opacity-70">
            Buscando los trámites de esta persona…
          </p>
        ) : null}
        {fallo ? (
          <InlineAlert tone="warning" title="No se pudieron consultar los demás trámites.">
            <button type="button" onClick={() => void cargar()} className="font-semibold underline underline-offset-2">
              Reintentar
            </button>
          </InlineAlert>
        ) : null}

        {tramites.length > 0 ? (
          <AssociatedProceduresList
            procedures={tramites}
            ariaLabel="Trámites donde se corrigen los datos"
            tenantId={row.tenantId}
            currentId={row.instanceId}
            defaultOpen
          />
        ) : !cargando ? (
          <p className="opacity-70">No se encontró el trámite de esta validación.</p>
        ) : null}

        <div className="flex justify-end">
          <button ref={cerrarRef} type="button" onClick={onClose} className={buttonClass({ variant: 'secondary', size: 'sm' })}>
            Entendido
          </button>
        </div>
      </div>
    </Modal>
  );
}
