import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { CotejoCoincide, CotejoDifiere, CotejoSalvoUnCaracter, textoCoincide } from '../CotejoLicencia';
import { cotejarPares, cotejarVehiculo } from '@/lib/tramites/cotejo-licencia';

describe('Cotejo placa/VIN compartido', () => {
  it('difiere: lo esperado y lo leído, en texto', () => {
    const c = cotejarVehiculo({ vehiculo_placa: 'XYZ789', vehiculo_vin: 'ABCDEFGH1234' }, { placa: 'ABC123', vin: 'ABCDEFGH1234' });
    expect(c.difiere).toBe(true);
    render(<CotejoDifiere cotejo={c} />);
    expect(screen.getByTestId('cotejo-difiere')).toHaveTextContent('Placa — el trámite es ABC123 y la licencia dice XYZ789');
    expect(screen.getByText('Revisa que sea la licencia de este trámite antes de continuar.')).toBeInTheDocument();
  });
  it('un carácter confundible es aviso suave y no rojo', () => {
    const c = cotejarPares([{ label: 'VIN', leido: 'V0N', esperado: 'VON' }]);
    expect(c.difiere).toBe(false);
    expect(c.dudas).toBe(true);
    render(<><CotejoDifiere cotejo={c} /><CotejoSalvoUnCaracter cotejo={c} /></>);
    expect(screen.queryByTestId('cotejo-difiere')).toBeNull();
    expect(screen.getByTestId('cotejo-duda')).toHaveTextContent('coinciden salvo un carácter');
  });
  it('coincide: una línea con placa y VIN abreviado', () => {
    const c = cotejarPares([
      { label: 'Placa', leido: 'abc-123', esperado: 'ABC123' },
      { label: 'VIN', leido: '9F8HJD49RM640413', esperado: '9F8HJD49RM640413' },
    ]);
    expect(textoCoincide(c)).toBe('Placa ABC123 · VIN …0413 coinciden con el trámite');
    render(<CotejoCoincide cotejo={c} />);
    expect(screen.getByTestId('cotejo-coincide')).toBeInTheDocument();
  });
  it('si falta un lado no se afirma nada', () => {
    expect(cotejarPares([{ label: 'Placa', leido: '', esperado: 'ABC123' }]).campos).toEqual([]);
  });
});
