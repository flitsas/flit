// Barra del listado de Trámites rediseñada (propuesta A, mejora sin HU de la Épica #14676).
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { TramitesListToolbar } from '../TramitesListToolbar';
import { TramitesFiltrosChips } from '../TramitesFiltrosBar';

const base = {
  modalidad: '' as const,
  onModalidadChange: vi.fn(),
  onRefresh: vi.fn(),
  hasActiveFilters: false,
  soloPrioritarios: false,
  onPrioritariosChange: vi.fn(),
};

describe('TramitesListToolbar', () => {
  it('«Acciones» ofrece los ítems con sus data-testid y los ejecuta', async () => {
    const onCarga = vi.fn();
    render(
      <TramitesListToolbar
        {...base}
        accionesItems={[
          { key: 'a', label: 'Cambio masivo a entregado', onSelect: vi.fn(), testId: 'tramites-cambio-masivo-entregado' },
          { key: 'b', label: 'Carga masiva', onSelect: onCarga, testId: 'tramites-carga-masiva' },
        ]}
      />,
    );
    await userEvent.click(screen.getByRole('button', { name: 'Acciones masivas de trámites' }));
    expect(screen.getByTestId('tramites-cambio-masivo-entregado')).toBeInTheDocument();
    await userEvent.click(screen.getByTestId('tramites-carga-masiva'));
    expect(onCarga).toHaveBeenCalledTimes(1);
  });

  it('sin ninguna acción masiva, «Acciones» no existe', () => {
    render(<TramitesListToolbar {...base} accionesItems={[]} />);
    expect(screen.queryByRole('button', { name: 'Acciones masivas de trámites' })).toBeNull();
    render(<TramitesListToolbar {...base} />);
    expect(screen.queryByRole('button', { name: 'Acciones masivas de trámites' })).toBeNull();
  });

  it('Prioritarios es un botón con texto y aria-pressed que conmuta', async () => {
    const onPrioritariosChange = vi.fn();
    const { rerender } = render(<TramitesListToolbar {...base} onPrioritariosChange={onPrioritariosChange} />);
    const boton = screen.getByRole('button', { name: 'Mostrar solo trámites prioritarios' });
    expect(boton).toHaveTextContent('Prioritarios');
    expect(boton).toHaveAttribute('aria-pressed', 'false');
    await userEvent.click(boton);
    expect(onPrioritariosChange).toHaveBeenCalledWith(true);
    rerender(<TramitesListToolbar {...base} soloPrioritarios onPrioritariosChange={onPrioritariosChange} />);
    expect(screen.getByRole('button', { name: 'Mostrar solo trámites prioritarios' })).toHaveAttribute('aria-pressed', 'true');
  });

  it('«Actualizar» es un icono con nombre accesible y se deshabilita al cargar', async () => {
    const onRefresh = vi.fn();
    const { rerender } = render(<TramitesListToolbar {...base} onRefresh={onRefresh} />);
    const boton = screen.getByRole('button', { name: 'Actualizar listado de trámites' });
    expect(boton).not.toHaveTextContent('Actualizar');
    await userEvent.click(boton);
    expect(onRefresh).toHaveBeenCalledTimes(1);
    rerender(<TramitesListToolbar {...base} onRefresh={onRefresh} loading />);
    expect(screen.getByRole('button', { name: 'Actualizar listado de trámites' })).toBeDisabled();
  });

  it('las pestañas llevan los totales que recibe', () => {
    render(<TramitesListToolbar {...base} totales={{ total: 10, porFamilia: { MATRICULAS: 4 } }} />);
    expect(screen.getByRole('tab', { name: 'Todos, 10 trámites' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Matrículas, 4 trámites' })).toBeInTheDocument();
  });
});

describe('TramitesFiltrosChips', () => {
  it('no pinta nada sin filtros y con filtros muestra el periodo y «Limpiar todo»', async () => {
    const onLimpiar = vi.fn();
    const props = { onQuitarPeriodo: vi.fn(), condiciones: [], fields: [], onQuitarCondicion: vi.fn(), onLimpiarTodo: onLimpiar };
    const { container, rerender } = render(<TramitesFiltrosChips {...props} periodo="Sin periodo" />);
    expect(container).toBeEmptyDOMElement();
    rerender(<TramitesFiltrosChips {...props} periodo="Hoy" />);
    expect(screen.getByText('Hoy')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Limpiar todo' }));
    expect(onLimpiar).toHaveBeenCalledTimes(1);
  });
});
