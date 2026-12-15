// Pestañas de familia con totales (rediseño de la barra de Trámites, mejora sin HU de la Épica #14676).
import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { FamiliaTabs, formatearTotalFamilia } from '../FamiliaTabs';

describe('FamiliaTabs — totales', () => {
  it('sin totales no hay píldoras ni cambia el nombre accesible', () => {
    render(<FamiliaTabs value="" onChange={vi.fn()} />);
    expect(screen.getAllByRole('tab').map((t) => t.textContent)).toEqual(['Todos', 'Matrículas', 'Traspaso', 'Otros trámites']);
    expect(screen.getByRole('tab', { name: 'Matrículas' })).toBeInTheDocument();
    expect(screen.queryByTestId('familia-tab-total-todos')).toBeNull();
  });

  it('con totales pinta la píldora es-CO y lo dice en el nombre accesible', () => {
    render(
      <FamiliaTabs
        value="MATRICULAS"
        onChange={vi.fn()}
        totales={{ total: 1284, porFamilia: { MATRICULAS: 702, TRASPASO: 1, OTROS: 151 } }}
      />,
    );
    expect(screen.getByTestId('familia-tab-total-todos')).toHaveTextContent('1.284');
    expect(screen.getByRole('tab', { name: 'Todos, 1.284 trámites' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Matrículas, 702 trámites', selected: true })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Traspaso, 1 trámite' })).toBeInTheDocument();
  });

  it('una familia sin clave queda sin píldora', () => {
    render(<FamiliaTabs value="" onChange={vi.fn()} totales={{ total: 5, porFamilia: { MATRICULAS: 5 } }} />);
    expect(screen.getByTestId('familia-tab-total-MATRICULAS')).toBeInTheDocument();
    expect(screen.queryByTestId('familia-tab-total-TRASPASO')).toBeNull();
    expect(screen.getByRole('tab', { name: 'Traspaso' })).toBeInTheDocument();
  });

  it('formatea miles con punto también en cifras de cuatro dígitos', () => {
    expect(formatearTotalFamilia(0)).toBe('0');
    expect(formatearTotalFamilia(999)).toBe('999');
    expect(formatearTotalFamilia(1284)).toBe('1.284');
    expect(formatearTotalFamilia(1234567)).toBe('1.234.567');
  });
});
