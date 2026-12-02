// Épica #14781 — guardar-blob crea el enlace de descarga y libera el objectURL.
import { describe, it, expect, vi, afterEach, beforeEach } from 'vitest';
import { guardarBlob } from '../guardar-blob';

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe('guardarBlob', () => {
  it('descarga con el nombre dado, retira el enlace y libera el objectURL', () => {
    const liberar = vi.fn();
    Object.assign(URL, { createObjectURL: vi.fn().mockReturnValue('blob:abc'), revokeObjectURL: liberar });
    let descarga = '';
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      descarga = `${this.download}|${this.href}`;
    });
    guardarBlob(new Blob(['x']), 'tracking-FT1-1.pdf');
    expect(descarga).toBe('tracking-FT1-1.pdf|blob:abc');
    expect(document.querySelector('a[download]')).toBeNull();
    expect(liberar).not.toHaveBeenCalled();
    vi.advanceTimersByTime(999);
    expect(liberar).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1);
    expect(liberar).toHaveBeenCalledWith('blob:abc');
  });

  it('libera el objectURL y retira el enlace aunque el clic lance (ruta de error)', () => {
    const liberar = vi.fn();
    Object.assign(URL, { createObjectURL: vi.fn().mockReturnValue('blob:err'), revokeObjectURL: liberar });
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {
      throw new Error('bloqueado');
    });
    expect(() => guardarBlob(new Blob(['x']), 'a.pdf')).toThrow('bloqueado');
    expect(document.querySelector('a[download]')).toBeNull();
    expect(liberar).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1000);
    expect(liberar).toHaveBeenCalledWith('blob:err');
  });
});
