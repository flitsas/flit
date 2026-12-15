import { describe, expect, it } from 'vitest';
import {
  ErrorCargaDocumentos,
  TEXTO_LOTE_ACTIVO,
  TEXTO_PLANTILLA_FALLA,
  TEXTO_PLANTILLA_SIN_ELEGIBLES,
  TEXTO_ZIP_NO_SE_ABRE,
  TEXTO_ZIP_RED,
  TEXTO_ZIP_SIN_CARPETAS,
  arbolPlantilla,
  mensajeErrorPlantilla,
  mensajeErrorSubidaZip,
  nombreCarpetaPlantilla,
  validarZip,
  zipListoDesdeRespuesta,
} from '../zip';

const zip = (nombre: string, bytes: number) => new File([new Uint8Array(bytes)], nombre, { type: 'application/zip' });
const MB = 1024 * 1024;

describe('validarZip (HU 5.3)', () => {
  it('acepta un .zip dentro del límite', () => {
    expect(validarZip(zip('plantilla-carga.ZIP', 5 * MB), 200)).toBeNull();
  });
  it('rechaza lo que no es zip con el nombre', () => {
    expect(validarZip(zip('datos.pdf', 10), 200)).toBe('datos.pdf no es un zip. Sube el archivo .zip que armaste con la plantilla.');
  });
  it('rechaza el vacío', () => {
    expect(validarZip(zip('a.zip', 0), 200)).toMatch(/está vacío/);
  });
  it('rechaza lo que supera el límite vigente y lo nombra', () => {
    expect(validarZip(zip('a.zip', 201 * MB), 200)).toBe('El zip pesa más de 200 MB. Divídelo en dos y súbelos en dos cargas.');
    expect(validarZip(zip('a.zip', 51 * MB), 50)).toMatch(/más de 50 MB/);
  });
});

describe('mensajes de error', () => {
  it('plantilla: 422 sin elegibles tiene texto propio; el resto, el genérico', () => {
    expect(mensajeErrorPlantilla(new ErrorCargaDocumentos(422, 'sin_tramites_elegibles', 'x'))).toBe(TEXTO_PLANTILLA_SIN_ELEGIBLES);
    expect(mensajeErrorPlantilla(new ErrorCargaDocumentos(500, null, 'x'))).toBe(TEXTO_PLANTILLA_FALLA);
    expect(mensajeErrorPlantilla(new TypeError('Failed to fetch'))).toBe(TEXTO_PLANTILLA_FALLA);
  });
  it('subida: códigos del servidor y red', () => {
    const e = (s: number, c: string | null) => new ErrorCargaDocumentos(s, c, 'x');
    expect(mensajeErrorSubidaZip(e(400, 'zip_invalido'), 200)).toBe(TEXTO_ZIP_NO_SE_ABRE);
    expect(mensajeErrorSubidaZip(e(413, 'archivo_muy_grande'), 150)).toMatch(/más de 150 MB/);
    expect(mensajeErrorSubidaZip(e(409, 'lote_activo'), 200)).toBe(TEXTO_LOTE_ACTIVO);
    expect(mensajeErrorSubidaZip(e(0, null), 200)).toBe(TEXTO_ZIP_RED);
    expect(mensajeErrorSubidaZip(e(503, null), 200)).toBe(TEXTO_ZIP_RED);
    expect(mensajeErrorSubidaZip(new TypeError('x'), 200)).toBe(TEXTO_ZIP_RED);
    expect(mensajeErrorSubidaZip(e(422, 'sin_carpetas_con_id'), 200)).toBe(TEXTO_ZIP_SIN_CARPETAS);
  });
});

describe('plantilla y respuesta', () => {
  it('nombre de carpeta como el servidor: A-Z0-9-, sin placa ID_SINPLACA', () => {
    expect(nombreCarpetaPlantilla('ft1-0000101', 'aaa 123')).toBe('FT1-0000101_AAA123');
    expect(nombreCarpetaPlantilla('FT1-2', null)).toBe('FT1-2_SINPLACA');
  });
  it('árbol: primeras 3 carpetas y el resto resumido', () => {
    const t = Array.from({ length: 5 }, (_, i) => ({ referenceNumber: `FT1-${i}`, placa: i === 0 ? 'ABC123' : null }));
    const arbol = arbolPlantilla(t);
    expect(arbol).toContain('FT1-0_ABC123/');
    expect(arbol).toContain('FT1-1_SINPLACA/');
    expect(arbol).toContain('… y 2 carpetas más');
    expect(arbol.match(/faltantes\.txt/g)).toHaveLength(3);
  });
  it('zip sin ningún archivo asignado: error «sin carpetas con ID»', () => {
    const f = zip('a.zip', 10);
    expect(() => zipListoDesdeRespuesta('l1', f, { archivos: [{ instanceId: null }], rechazados: [], totalArchivos: 1 })).toThrow(
      TEXTO_ZIP_SIN_CARPETAS,
    );
    const ok = zipListoDesdeRespuesta('l1', f, {
      archivos: [{ instanceId: 'a' }, { instanceId: null }],
      rechazados: [{ nombre: 'x', codigo: 'ruta_insegura', motivo: 'm' }],
      totalArchivos: 2,
    });
    expect(ok).toMatchObject({ loteId: 'l1', nombre: 'a.zip', asignados: 1, rechazados: 1, totalArchivos: 2 });
  });
});
