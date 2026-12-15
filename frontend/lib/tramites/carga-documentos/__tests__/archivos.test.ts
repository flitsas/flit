import { describe, expect, it } from 'vitest';
import { clasificarArchivos, formatearTamano, totalArchivos } from '../archivos';

const archivo = (nombre: string, bytes: number, type = '') => {
  const f = new File(['x'], nombre, { type });
  Object.defineProperty(f, 'size', { value: bytes });
  return f;
};

describe('clasificarArchivos (HU 5.2)', () => {
  it('acepta PDF, JPG, PNG y WEBP', () => {
    const r = clasificarArchivos(
      [archivo('a.pdf', 10), archivo('b.JPG', 10), archivo('c.png', 10), archivo('d.webp', 10)],
      [],
      20,
    );
    expect(r.aceptados).toHaveLength(4);
    expect(r.errores).toEqual([]);
  });

  it('rechaza formato no admitido, vacío, de más de 20 MB y duplicado, y deja pasar el resto', () => {
    const existente = archivo('soat.pdf', 100);
    const r = clasificarArchivos(
      [
        archivo('virus.exe', 100),
        archivo('vacio.pdf', 0),
        archivo('grande.pdf', 21 * 1024 * 1024),
        archivo('soat.pdf', 100),
        archivo('ok.png', 100),
      ],
      [existente],
      20,
    );
    expect(r.aceptados.map((f) => f.name)).toEqual(['ok.png']);
    expect(r.errores).toEqual([
      'virus.exe: formato no admitido. Usa PDF, JPG, PNG o WEBP.',
      'vacio.pdf: el archivo está vacío. Elige otro.',
      'grande.pdf: pesa más de 20 MB. Reduce el archivo y vuélvelo a subir.',
      'soat.pdf: ya está en este trámite.',
    ]);
  });

  it('un archivo de exactamente 20 MB pasa; repetido dentro de la misma tanda se rechaza', () => {
    const r = clasificarArchivos([archivo('a.pdf', 20 * 1024 * 1024), archivo('A.pdf', 20 * 1024 * 1024)], [], 20);
    expect(r.aceptados).toHaveLength(1);
    expect(r.errores).toEqual(['A.pdf: ya está en este trámite.']);
  });

  it('sin extensión decide el tipo MIME', () => {
    const r = clasificarArchivos([archivo('scan', 10, 'application/pdf'), archivo('nota', 10, 'text/plain')], [], 20);
    expect(r.aceptados.map((f) => f.name)).toEqual(['scan']);
    expect(r.errores).toHaveLength(1);
  });
});

describe('utilidades', () => {
  it('formatearTamano y totalArchivos', () => {
    expect(formatearTamano(500)).toBe('1 KB');
    expect(formatearTamano(2048)).toBe('2 KB');
    expect(formatearTamano(2 * 1024 * 1024)).toMatch(/^2 MB$/);
    expect(totalArchivos({ a: [archivo('a.pdf', 1)], b: [archivo('b.pdf', 1), archivo('c.pdf', 1)] })).toBe(3);
  });
});
