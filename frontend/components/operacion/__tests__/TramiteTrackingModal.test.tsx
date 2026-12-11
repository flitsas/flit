'use client';

import { describe, expect, it, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import { TramiteTrackingModal } from '@/components/operacion/TramiteTrackingModal';
import type { InstanceSummary } from '@/lib/api/types/procedure-runtime';

const getStatusHistory = vi.fn();
const getInstance = vi.fn();

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    getStatusHistory: (...args: unknown[]) => getStatusHistory(...args),
    getInstance: (...args: unknown[]) => getInstance(...args),
  },
}));

/**
 * HU #12185 — el panel del trámite, abierto desde el indicador de estado del listado.
 *
 * Lo que se fija aquí es que el panel responde las DOS preguntas: «qué trámite es» (la ficha, que
 * se arma con lo que ya viaja en la fila) y «por dónde va» (el historial, con quién movió cada
 * paso y desde qué compañía).
 */
function fila(parcial: Partial<InstanceSummary> = {}): InstanceSummary {
  return {
    id: 'inst-1',
    referenceNumber: 'FT1-0000018',
    modalidad: 'TRASPASO',
    estado: 'entregado',
    placa: 'KYU631',
    vin: 'LRWYGCEK7TC769623',
    vehiculoMarca: 'Renault',
    vehiculoLinea: 'Duster',
    compradorNombre: 'Laura Restrepo Ossa',
    compradorDocumento: '1020998455',
    vendedorNombre: 'Comercializadora del Norte S.A.S',
    vendedorDocumento: '900412887',
    organismoTransito: 'Tránsito de Funza',
    companiaNombre: 'Renting Colombia S.A.S',
    tipoNombre: 'Traspaso',
    pasoActual: 6,
    totalPasos: 6,
    pasoNombre: 'Entrega al organismo',
    createdAt: '2026-08-27T11:41:00Z',
    ...parcial,
  } as InstanceSummary;
}

describe('TramiteTrackingModal', () => {
  beforeEach(() => {
    getStatusHistory.mockReset();
    getStatusHistory.mockResolvedValue({
      items: [
        {
          id: 'h2',
          fromStatus: 'borrador',
          toStatus: 'preparado',
          changedAt: '2026-08-27T15:49:00Z',
          changedByUserId: 'u1',
          changedByName: 'Laura Restrepo',
          changedByCompania: 'Renting Colombia S.A.S',
          reason: null,
        },
        {
          id: 'h1',
          fromStatus: null,
          toStatus: 'borrador',
          changedAt: '2026-08-27T11:41:00Z',
          changedByUserId: 'u2',
          changedByName: 'Usuario Demo',
          changedByCompania: 'Renting Colombia S.A.S',
          reason: null,
        },
      ],
      total: 2,
      page: 1,
      pageSize: 50,
    });

    getInstance.mockReset();
    getInstance.mockResolvedValue({ events: [] });
  });

  // ── La ficha ─────────────────────────────────────────────────────────────────────────────

  it('la ficha identifica el trámite sin volver a la fila', async () => {
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const ficha = await screen.findByRole('region', { name: 'Resumen del trámite' });
    expect(within(ficha).getByText('KYU631')).toBeInTheDocument();
    expect(within(ficha).getByText('LRWYGCEK7TC769623')).toBeInTheDocument();
    expect(within(ficha).getByText('Renault Duster')).toBeInTheDocument();
    expect(within(ficha).getByText('Tránsito de Funza')).toBeInTheDocument();
    expect(within(ficha).getByText('Renting Colombia S.A.S')).toBeInTheDocument();
    expect(within(ficha).getByText('6 de 6 · Entrega al organismo')).toBeInTheDocument();
  });

  it('la ficha no cuesta ninguna consulta: solo se piden el historial y los eventos administrativos', async () => {
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    await screen.findByRole('region', { name: 'Resumen del trámite' });
    await waitFor(() => expect(getStatusHistory).toHaveBeenCalledTimes(1));
    expect(getStatusHistory).toHaveBeenCalledWith('inst-1', 1, 50, undefined);
    await waitFor(() => expect(getInstance).toHaveBeenCalledTimes(1));
    expect(getInstance).toHaveBeenCalledWith('inst-1', undefined);
  });

  it('en traspaso nombra vendedor y comprador, con su documento', async () => {
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const ficha = await screen.findByRole('region', { name: 'Resumen del trámite' });
    expect(within(ficha).getByText('Vendedor')).toBeInTheDocument();
    expect(
      within(ficha).getByText('Comercializadora del Norte S.A.S · 900412887'),
    ).toBeInTheDocument();
    expect(within(ficha).getByText('Laura Restrepo Ossa · 1020998455')).toBeInTheDocument();
  });

  it('en matrícula inicial la parte es el PROPIETARIO y no hay vendedor', async () => {
    // Llamarlo «comprador» en una matrícula es un error de vocabulario, y una fila «Vendedor: sin
    // asignar» sugeriría un dato pendiente de capturar cuando en ese trámite no existe.
    render(
      <TramiteTrackingModal
        open
        item={fila({ modalidad: 'MATRICULAS', vendedorNombre: null, vendedorDocumento: null })}
        onClose={() => undefined}
      />,
    );

    const ficha = await screen.findByRole('region', { name: 'Resumen del trámite' });
    expect(within(ficha).getByText('Propietario')).toBeInTheDocument();
    expect(within(ficha).queryByText('Vendedor')).not.toBeInTheDocument();
    expect(within(ficha).queryByText('Comprador')).not.toBeInTheDocument();
  });

  it('un dato ausente se dice, no se deja en blanco', async () => {
    render(
      <TramiteTrackingModal open item={fila({ placa: null })} onClose={() => undefined} />,
    );

    const ficha = await screen.findByRole('region', { name: 'Resumen del trámite' });
    expect(within(ficha).getAllByText('Sin asignar').length).toBeGreaterThan(0);
  });

  // ── El historial ─────────────────────────────────────────────────────────────────────────

  it('cada movimiento dice estado, quién y desde qué compañía', async () => {
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText(/Preparado desde Borrador/)).toBeInTheDocument();
    expect(
      within(historial).getByText('Renting Colombia S.A.S · Laura Restrepo'),
    ).toBeInTheDocument();
  });

  it('el movimiento vigente va primero', async () => {
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    const items = within(historial).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent(/Preparado/);
  });

  it('un movimiento automático, sin usuario ni compañía, no rompe la línea', async () => {
    getStatusHistory.mockResolvedValue({
      items: [
        {
          id: 'h1',
          fromStatus: null,
          toStatus: 'borrador',
          changedAt: '2026-08-27T11:41:00Z',
          changedByUserId: null,
          changedByName: null,
          changedByCompania: null,
          reason: null,
        },
      ],
      total: 1,
      page: 1,
      pageSize: 50,
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText(/Borrador/)).toBeInTheDocument();
  });

  it('sin movimientos lo dice en vez de dejar el hueco', async () => {
    getStatusHistory.mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 50 });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    expect(await screen.findByText('Todavía no hay movimientos registrados.')).toBeInTheDocument();
  });

  it('si el historial falla, la ficha se sigue leyendo', async () => {
    // El resumen no depende del servidor: perderlo por un fallo de red dejaría el panel inútil.
    getStatusHistory.mockRejectedValue(new Error('sin red'));
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    expect(await screen.findByRole('region', { name: 'Resumen del trámite' })).toBeInTheDocument();
    expect(await screen.findByText(/sin red/)).toBeInTheDocument();
  });

  it('si los eventos administrativos fallan, el historial de estados se sigue pintando', async () => {
    // getInstance solo alimenta los eventos administrativos: si falla, degrada a [] sin tocar el
    // historial de estados, que tiene su propio manejo de error independiente.
    getInstance.mockRejectedValue(new Error('sin red'));
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText(/Preparado desde Borrador/)).toBeInTheDocument();
    expect(within(historial).getByText('Borrador')).toBeInTheDocument();
    // No debe quedar visible el error de historial (ese solo aplica si falla getStatusHistory).
    expect(screen.queryByText(/sin red/)).not.toBeInTheDocument();
  });

  it('un evento de reasignación de gestor aparece mezclado en el historial', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'reasignar_gestor_admin',
          createdAt: '2026-08-27T16:10:00Z',
          createdByName: 'Carlos Admin',
          previousAssignedToName: 'Laura Restrepo',
          newAssignedToName: 'Mario Gómez',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Reasignación de gestor')).toBeInTheDocument();
    expect(within(historial).getByText('Ejecutado por Carlos Admin')).toBeInTheDocument();
    expect(within(historial).getByText('De Laura Restrepo a Mario Gómez')).toBeInTheDocument();
  });

  it('un evento de reenvío de validación aparece con el correo enmascarado', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'reenvio_validacion_admin',
          createdAt: '2026-08-27T16:20:00Z',
          createdByName: 'Carlos Admin',
          partyRole: 'comprador',
          emailActualizado: true,
          correoDestino: 'laura.gomez@example.com',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Reenvío de validación · Comprador')).toBeInTheDocument();
    expect(within(historial).getByText('Ejecutado por Carlos Admin')).toBeInTheDocument();
    expect(
      within(historial).getByText('Correo: laura.gomez@example.com · Reenviado a un correo distinto del registrado'),
    ).toBeInTheDocument();
  });

  // HU #12575 (Feature #12565, AC2) — la solicitud de revocatoria aparece mezclada en el historial,
  // sin caer en el default de "reenvío de validación" (el bug que este branch explícito evita).
  it('un evento de solicitud de revocatoria aparece mezclado en el historial', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'revocatoria_solicitada',
          createdAt: '2026-08-27T16:30:00Z',
          createdByName: 'Ana Administradora',
          createdByEmail: 'ana.administradora@renting.com',
          revocationAttemptNumber: 1,
          revocationReason: 'Placa entregada con datos incorrectos',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Solicitud de revocatoria · Intento 1')).toBeInTheDocument();
    expect(within(historial).getByText('Solicitado por Ana Administradora')).toBeInTheDocument();
    expect(within(historial).getByText('Placa entregada con datos incorrectos')).toBeInTheDocument();
  });

  // HU #12577 (Feature #12565) — la decisión del OT (aprobar o rechazar) deja su propio evento en el
  // historial, distinto del de "Solicitud de revocatoria" (ese intento nunca cambia de estado).
  it('un evento de revocatoria aprobada aparece mezclado en el historial', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'revocatoria_aprobada',
          createdAt: '2026-08-27T16:40:00Z',
          createdByName: 'Administrador OT Sabaneta',
          createdByEmail: 'otsabaneta@flit.local',
          revocationAttemptNumber: 1,
          revocationDecisionReason: 'Soporte válido, se aprueba la revocatoria',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Revocatoria aprobada · Intento 1')).toBeInTheDocument();
    expect(within(historial).getByText('Aprobada por Administrador OT Sabaneta')).toBeInTheDocument();
    expect(within(historial).getByText('Soporte válido, se aprueba la revocatoria')).toBeInTheDocument();
  });

  it('un evento de revocatoria rechazada aparece mezclado en el historial', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'revocatoria_rechazada',
          createdAt: '2026-08-27T16:45:00Z',
          createdByName: 'Administrador OT Sabaneta',
          createdByEmail: 'otsabaneta@flit.local',
          revocationAttemptNumber: 2,
          revocationDecisionReason: 'Falta soporte suficiente para revocar.',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Revocatoria rechazada · Intento 2')).toBeInTheDocument();
    expect(within(historial).getByText('Rechazada por Administrador OT Sabaneta')).toBeInTheDocument();
    expect(within(historial).getByText('Falta soporte suficiente para revocar.')).toBeInTheDocument();
  });

  // Bug #14634 — el rechazo no puede caer en el default de reenvío: es otra acción y trae su motivo.
  it('un rechazo de identidad aparece con su motivo y no como reenvío', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'identidad_manual_rechazada',
          createdAt: '2026-11-19T16:00:00Z',
          createdByName: 'Willyn Londoño',
          partyRole: 'vendedor',
          rejectionReasonLabel: 'Imagen borrosa',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Validación de identidad rechazada · Vendedor')).toBeInTheDocument();
    expect(within(historial).getByText('Revisado por Willyn Londoño')).toBeInTheDocument();
    expect(within(historial).getByText('Imagen borrosa')).toBeInTheDocument();
    expect(within(historial).queryByText(/Reenvío de validación/)).not.toBeInTheDocument();
    expect(within(historial).queryByText(/manual/i)).not.toBeInTheDocument();
  });

  // Épica #14777 — quién pidió la validación de identidad.
  it('una validación de identidad solicitada muestra parte, quién y su rol/compañía', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'identidad_solicitada',
          createdAt: '2026-12-01T15:00:00Z',
          createdByName: 'Laura Restrepo',
          requestedByRole: 'Gestor',
          requestedByCompany: 'Renting Colombia S.A.S',
          partyRole: 'comprador',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Validación de identidad solicitada · Comprador')).toBeInTheDocument();
    expect(
      within(historial).getByText('Solicitada por Laura Restrepo (Gestor · Renting Colombia S.A.S)'),
    ).toBeInTheDocument();
    expect(within(historial).queryByText(/Reenvío de validación/)).not.toBeInTheDocument();
  });

  it('identidad solicitada omite lo que falte (sin compañía)', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'identidad_solicitada',
          createdAt: '2026-12-01T15:00:00Z',
          createdByName: 'Laura Restrepo',
          requestedByRole: 'Gestor',
          requestedByCompany: null,
          partyRole: 'vendedor',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Solicitada por Laura Restrepo (Gestor)')).toBeInTheDocument();
  });

  it('la ayuda solicitada por el cliente muestra el caso y la novedad', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'identidad_ayuda_solicitada',
          createdAt: '2026-12-01T16:00:00Z',
          createdByName: null,
          partyRole: 'vendedor',
          helpNovedad: 'No me abre la cámara',
          helpPaso: 'rostro',
          helpTicketId: '14999',
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('El cliente solicitó ayuda · Vendedor')).toBeInTheDocument();
    expect(within(historial).getByText('Caso #14999')).toBeInTheDocument();
    expect(within(historial).getByText('No me abre la cámara')).toBeInTheDocument();
    expect(within(historial).queryByText(/Reenvío de validación/)).not.toBeInTheDocument();
  });

  it('la ayuda sin ticket dice «Caso en radicación»', async () => {
    getInstance.mockResolvedValue({
      events: [
        {
          tipo: 'identidad_ayuda_solicitada',
          createdAt: '2026-12-01T16:00:00Z',
          createdByName: null,
          partyRole: 'comprador',
          helpNovedad: 'Error al firmar',
          helpTicketId: null,
        },
      ],
    });
    render(<TramiteTrackingModal open item={fila()} onClose={() => undefined} />);

    const historial = await screen.findByRole('list', { name: 'Historial de estados del trámite' });
    expect(within(historial).getByText('Caso en radicación')).toBeInTheDocument();
  });

  it('cerrado no consulta nada', async () => {
    render(<TramiteTrackingModal open={false} item={fila()} onClose={() => undefined} />);
    await waitFor(() => expect(getStatusHistory).not.toHaveBeenCalled());
    expect(getInstance).not.toHaveBeenCalled();
  });

  it('sin fila no pinta nada', () => {
    const { container } = render(
      <TramiteTrackingModal open item={null} onClose={() => undefined} />,
    );
    expect(container).toBeEmptyDOMElement();
  });
});
