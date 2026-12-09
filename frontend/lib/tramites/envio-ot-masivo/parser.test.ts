import { describe, expect, it } from 'vitest';
import { abreviarId, parsearLote, resumenCabecera } from './parser';

const G1 = '11111111-1111-1111-1111-111111111111';
const G2 = '22222222-2222-2222-2222-222222222222';
const ok = (n = 2) => `LOTE LT-0001 · destino=entregado · n=${n}\n${G1}\tR-1\n${G2}\tR-2`;

describe('parsearLote — HU #14910', () => {
  it('acepta una cabecera correcta y devuelve las líneas con su número', () => {
    const r = parsearLote(ok());
    expect(r.ok).toBe(true);
    if (!r.ok) return;
    expect(r.clave).toBe('LT-0001');
    expect(r.declarados).toBe(2);
    expect(r.lineas).toEqual([
      { linea: 2, procedureInstanceId: G1, radicado: 'R-1' },
      { linea: 3, procedureInstanceId: G2, radicado: 'R-2' },
    ]);
    expect(resumenCabecera(r)).toBe('Cabecera correcta · Lote LT-0001 · destino entregado · 2 líneas de 2 declaradas');
  });

  it('tolera CRLF y líneas vacías al final', () => {
    const r = parsearLote(ok().replace(/\n/g, '\r\n') + '\r\n\r\n');
    expect(r.ok).toBe(true);
  });

  it('texto vacío', () => {
    const r = parsearLote('  \n');
    expect(!r.ok && r.error.codigo).toBe('vacio');
  });

  it('cabecera inválida', () => {
    const r = parsearLote(`hola\n${G1}\tR-1`);
    expect(!r.ok && r.error.codigo).toBe('cabecera_invalida');
  });

  it('destino distinto de entregado', () => {
    const r = parsearLote(`LOTE LT-1 · destino=asignado · n=1\n${G1}\tR-1`);
    expect(!r.ok && r.error.codigo).toBe('destino_invalido');
  });

  it('conteo que no coincide con las líneas', () => {
    const r = parsearLote(ok(3));
    expect(!r.ok && r.error.codigo).toBe('conteo_no_coincide');
    expect(!r.ok && r.error.mensaje).toContain('declara 3');
  });

  it('línea inválida: informa el número de línea', () => {
    const r = parsearLote(`LOTE LT-1 · destino=entregado · n=2\n${G1}\tR-1\nno-es-guid\tR-2`);
    expect(r.ok).toBe(false);
    if (r.ok) return;
    expect(r.error.codigo).toBe('linea_invalida');
    expect(r.error.linea).toBe(3);
  });

  it('línea sin radicado es inválida', () => {
    const r = parsearLote(`LOTE LT-1 · destino=entregado · n=1\n${G1}\t`);
    expect(!r.ok && r.error.codigo).toBe('linea_invalida');
  });

  it('abreviarId', () => {
    expect(abreviarId(G1)).toBe('11111111…');
  });
});
