import { describe, expect, it } from 'vitest';
import { canCargarDocumentosMasivo } from '../permisos';
import {
  MAX_TRAMITES_CARGA,
  etiquetaBoton,
  resolverSeleccionParaCarga,
  textoNoElegibles,
  tituloVentana,
} from '../seleccion';
import type { TramiteMarcado } from '../tipos';

const t = (i: number, estado = 'borrador', tenantId: string | null = 'A'): TramiteMarcado => ({
  id: `i-${i}`,
  referenceNumber: `TR-${i}`,
  placa: null,
  estado,
  tenantId,
  companiaNombre: null,
  tipoNombre: null,
});

describe('carga de documentos · selección (HU 5.1)', () => {
  it('solo entran borrador y subsanación; el resto se cuenta aparte', () => {
    const r = resolverSeleccionParaCarga([t(1), t(2, 'preparado'), t(3, 'subsanacion'), t(4, 'aprobado')]);
    expect(r.entran.map((x) => x.id)).toEqual(['i-1', 'i-3']);
    expect(r.noElegibles).toBe(2);
    expect(r.excedidos).toBe(0);
  });

  it('101 elegibles: entran los primeros 100 y sobra 1', () => {
    const r = resolverSeleccionParaCarga(Array.from({ length: 101 }, (_, i) => t(i)));
    expect(r.entran).toHaveLength(MAX_TRAMITES_CARGA);
    expect(r.entran[0].id).toBe('i-0');
    expect(r.excedidos).toBe(1);
  });

  it('reporta las compañías distintas de los que entran', () => {
    expect(resolverSeleccionParaCarga([t(1, 'borrador', 'A'), t(2, 'borrador', 'B')]).tenants.sort()).toEqual(['A', 'B']);
  });

  it('textos: singular y plural', () => {
    expect(tituloVentana(1)).toBe('Cargar documentos · 1 trámite');
    expect(tituloVentana(4)).toBe('Cargar documentos · 4 trámites');
    expect(textoNoElegibles(1)).toContain('1 trámite no admite carga');
    expect(textoNoElegibles(3)).toContain('3 trámites no admiten carga');
    expect(etiquetaBoton(2, 2)).toBe('Cargar documentos');
    expect(etiquetaBoton(2, 5)).toBe('Cargar documentos (2)');
  });
});

describe('carga de documentos · permiso (HU 5.1)', () => {
  it('Super Admin y quien puede adjuntar sí; quien solo lee, no', () => {
    expect(canCargarDocumentosMasivo({ role: 'SuperAdmin' } as never)).toBe(true);
    expect(canCargarDocumentosMasivo({ permissions: ['tramites.create'] } as never)).toBe(true);
    expect(canCargarDocumentosMasivo({ permissions: ['tramites.read'] } as never)).toBe(false);
    // Igual que el backend (HU #14993): un permiso de familia sin tramites.create no basta.
    expect(canCargarDocumentosMasivo({ permissions: ['matriculas.create'] } as never)).toBe(false);
    expect(canCargarDocumentosMasivo(null)).toBe(false);
  });
});
