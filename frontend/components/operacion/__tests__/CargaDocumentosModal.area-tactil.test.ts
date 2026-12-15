import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

/**
 * Épica #14416 · D2: `globals.css` fija `button { min-height: 1.5rem }` SIN capa, y lo que no está en capa gana a las
 * utilidades de Tailwind (que sí la tienen). Por eso `min-h-11` en un botón medía 24 px. Las piezas de la carga de
 * documentos usan el modificador importante (`min-h-11!`). Esta guarda falla si alguien lo quita.
 */
const ARCHIVOS = [
  'components/operacion/CargaDocumentosModal.tsx',
  'components/operacion/BotonCargarDocumentos.tsx',
  'components/operacion/carga-documentos/PestanaZip.tsx',
  'components/operacion/carga-documentos/ZonaSueltaTramite.tsx',
  'components/operacion/carga-documentos/FaltantesTramite.tsx',
  'components/operacion/carga-documentos/AvisoLoteActivo.tsx',
  'components/shared/RevisionCargaModal.tsx',
  'components/shared/ResultadoCargaModal.tsx',
  'components/shared/CargaDocumentosAlertCard.tsx',
  'components/shared/CargaDocumentosTracker.tsx',
  'components/shared/revision-carga/ConflictosCarga.tsx',
  'components/shared/revision-carga/GrupoRevision.tsx',
];

describe('área táctil de las ventanas de carga de documentos', () => {
  it.each(ARCHIVOS)('%s: todo min-h-11 de un botón es importante (!)', (ruta) => {
    const src = readFileSync(resolve(__dirname, '../../../', ruta), 'utf8');
    const sueltos = [...src.matchAll(/(?:max-lg:)?min-h-11(?![\w!-])/g)].map((m) => m.index!);
    // Los contenedores (div) y enlaces (a) no están afectados por la regla global de `button`.
    const enBoton = sueltos.filter((i) => {
      const abre = src.lastIndexOf('<', i);
      return /^<(button|Button)\b/.test(src.slice(abre, abre + 10));
    });
    expect(enBoton).toEqual([]);
  });

  it('todo <Button> de las ventanas nuevas declara un min-h-11! (sm: por debajo de lg)', () => {
    for (const ruta of ['components/shared/RevisionCargaModal.tsx', 'components/shared/ResultadoCargaModal.tsx']) {
      const src = readFileSync(resolve(__dirname, '../../../', ruta), 'utf8');
      const botones = src.match(/<Button\b[^>]*?>/g) ?? [];
      expect(botones.length).toBeGreaterThan(0);
      for (const b of botones) expect(b).toMatch(/min-h-11!/);
    }
  });
});
