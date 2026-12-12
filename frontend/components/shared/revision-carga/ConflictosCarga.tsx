'use client';

import { useId, useMemo, useState } from 'react';
import { Modal } from '@/components/atom/Modal';
import { Button } from '@flit/ui/Button';
import { InlineAlert } from '@flit/ui/InlineAlert';
import {
  conflictosReemplazables,
  textoAvisoReemplazoMasivo,
  textoConfirmarReemplazoCuerpo,
  textoConfirmarReemplazoTitulo,
  textoConsecuenciaConflicto,
  TEXTO_BOTON_CONSERVAR,
  TEXTO_BOTON_REEMPLAZAR,
  TEXTO_BOTON_REEMPLAZAR_TODOS,
  TEXTO_CANCELAR_REEMPLAZO,
  TEXTO_CONFLICTO_FLITO,
  TEXTO_CONFLICTO_PRIMERO,
  TEXTO_PRENDA_SIGNIFICA,
  TEXTO_TODOS_REEMPLAZADOS,
  type AvisoTramite,
  type ItemRevision,
  type TramiteRevision,
} from '@/lib/tramites/carga-documentos/revision';

/**
 * Épica #14676 · HU 5.6 — conflictos «ya cargado» (opción C: sale desmarcado y el usuario decide) y avisos de prenda.
 * Lo cargado por FLITO nunca se reemplaza y las bolsas («otro», «anexos generales») nunca muestran conflicto: el
 * servidor no manda `conflicto` en esos casos y aquí también se descartan por si acaso.
 */

export interface AvisoReemplazoMasivoProps {
  items: Record<string, ItemRevision>;
  deshabilitado: boolean;
  /** Decide sobre varios archivos a la vez (un solo PATCH agrupado). */
  decidirVarios: (archivoIds: readonly string[], cambio: { incluir?: boolean; reemplazar?: boolean }) => void;
}

/** Aviso de arriba + «Reemplazar en todos» (con confirmación). Solo aparece con más de un conflicto reemplazable. */
export function AvisoReemplazoMasivo({ items, deshabilitado, decidirVarios }: AvisoReemplazoMasivoProps) {
  const [confirmando, setConfirmando] = useState(false);
  const todos = useMemo(() => conflictosReemplazables(items), [items]);
  const pendientes = useMemo(() => todos.filter((i) => !(i.marcado && i.reemplazar)), [todos]);
  const tramites = useMemo(() => new Set(todos.map((i) => i.instanceId ?? i.archivoId)).size, [todos]);

  if (todos.length < 2) return null;

  const aplicar = () => {
    decidirVarios(
      pendientes.map((i) => i.archivoId),
      { reemplazar: true },
    );
    setConfirmando(false);
  };

  return (
    <>
      <InlineAlert
        tone="warning"
        vivo={false}
        action={
          pendientes.length > 0 ? (
            <Button className="max-lg:min-h-11!" size="sm" variant="secondary" disabled={deshabilitado} onClick={() => setConfirmando(true)} data-testid="reemplazar-en-todos">
              {TEXTO_BOTON_REEMPLAZAR_TODOS}
            </Button>
          ) : undefined
        }
      >
        <span data-testid="aviso-reemplazo-masivo">{textoAvisoReemplazoMasivo(todos.length, tramites)}</span>
        {pendientes.length === 0 ? <span className="block text-xs">{TEXTO_TODOS_REEMPLAZADOS}</span> : null}
      </InlineAlert>

      {confirmando ? (
        <Modal
          open
          size="sm"
          icono="alerta"
          title={textoConfirmarReemplazoTitulo(pendientes.length)}
          description={textoConfirmarReemplazoCuerpo(pendientes.length)}
          onClose={() => setConfirmando(false)}
          footer={
            <div className="flex flex-wrap justify-end gap-2">
              <Button className="min-h-11!" variant="ghost" data-autofocus onClick={() => setConfirmando(false)}>
                {TEXTO_CANCELAR_REEMPLAZO}
              </Button>
              <Button className="min-h-11!" variant="alerta" onClick={aplicar}>
                {pendientes.length === 1 ? 'Reemplazar 1 documento' : `Reemplazar ${pendientes.length.toLocaleString('es-CO')} documentos`}
              </Button>
            </div>
          }
        >
          <span className="sr-only">Podrás volver a conservar cada uno antes de cargar.</span>
        </Modal>
      ) : null}
    </>
  );
}

export interface AccionConflictoFilaProps {
  item: ItemRevision;
  tramite: TramiteRevision | null;
  deshabilitado?: boolean;
  /** Marca o desmarca el archivo (en un «ya cargado» reemplazable, marcar es reemplazar). */
  onMarcar?: (archivoId: string, incluir: boolean) => void;
}

/** Interacción propia de la fila con conflicto: qué hay cargado, qué pasará y la acción para decidir. */
export function AccionConflictoFila({ item, tramite, deshabilitado = false, onMarcar }: AccionConflictoFilaProps) {
  const uid = useId();
  const c = item.conflicto;
  if (!c) return null;
  const esBolsa = !!tramite?.opcionesTipo.find((o) => o.docTipo === item.docTipo)?.esBolsa;
  if (esBolsa) return null;

  const actual = c.nombreArchivo || 'el documento actual';
  const reemplazable = c.reemplazable && !c.esFlito && item.motivoCodigo !== 'ya_cargado_flito';

  if (!reemplazable) {
    return (
      <div data-testid="conflicto-fila" className="mt-1.5 text-xs text-[color:var(--di-text-secondary,var(--di-text-tertiary))] [overflow-wrap:anywhere]">
        <p className="m-0">
          <span className="font-semibold">Ya cargado:</span> {actual}
        </p>
        <p className="m-0">{c.esFlito ? TEXTO_CONFLICTO_FLITO : TEXTO_CONFLICTO_PRIMERO}</p>
      </div>
    );
  }

  const reemplazando = item.marcado && item.reemplazar;
  const consecuenciaId = `${uid}-cons`;
  return (
    <div data-testid="conflicto-fila" className="mt-1.5 text-xs text-[color:var(--di-text-secondary,var(--di-text-tertiary))] [overflow-wrap:anywhere]">
      <p className="m-0">
        <span className="font-semibold">Ya cargado:</span> {actual}
      </p>
      <p className="m-0">
        <span className="font-semibold">Nuevo:</span> {item.nombre}
      </p>
      <p id={consecuenciaId} role="status" aria-live="polite" aria-atomic="true" className="m-0 mt-0.5 font-medium text-[color:var(--di-text-primary)]">
        {textoConsecuenciaConflicto(reemplazando, actual)}
      </p>
      {onMarcar ? (
        <Button
          size="sm"
          variant={reemplazando ? 'secondary' : 'primary'}
          className="mt-1.5 min-h-11!"
          disabled={deshabilitado}
          aria-describedby={consecuenciaId}
          onClick={() => onMarcar(item.archivoId, !reemplazando)}
        >
          {reemplazando ? TEXTO_BOTON_CONSERVAR : TEXTO_BOTON_REEMPLAZAR}
          <span className="sr-only"> {reemplazando ? `${actual}` : `${actual} con ${item.nombre}`}</span>
        </Button>
      ) : null}
    </div>
  );
}

/** Aviso del grupo del trámite. El de prenda lleva, además del texto del servidor, lo que significa para la carga. */
export function AvisoDeTramite({ aviso }: { aviso: AvisoTramite }) {
  return (
    <InlineAlert tone="warning" compact vivo={false}>
      {aviso.mensaje}
      {aviso.codigo === 'prenda_sin_decision' ? (
        <span className="block text-xs" data-testid="aviso-prenda-significa">
          {TEXTO_PRENDA_SIGNIFICA}
        </span>
      ) : null}
    </InlineAlert>
  );
}
