// Épica #14676 — el resultado de la carga no ofrece enlaces a /tramites/{id} cuando `sinEnlaces` (OT).
import { describe, expect, it } from 'vitest';
import { render } from '@testing-library/react';
import { TablaFaltantes, TablaNoCargados } from '../resultado-carga/TablasResultado';
import type { ArchivoResultado, TramiteResultado } from '@/lib/tramites/carga-documentos/resultado';

const archivo = { archivoId: 'a1', nombre: 'impronta.pdf', instanceId: 'i-1', referencia: 'FT1-1' } as unknown as ArchivoResultado;
const tramite = {
  instanceId: 'i-1', referencia: 'FT1-1', cargados: 1, noCargados: 0, situacion: 'completo', faltantes: [],
} as unknown as TramiteResultado;

describe('Tablas del resultado — enlaces a /tramites/', () => {
  it('por defecto enlazan al trámite', () => {
    const { container } = render(
      <>
        <TablaNoCargados archivos={[archivo]} />
        <TablaFaltantes tramites={[tramite]} />
      </>,
    );
    expect(container.querySelectorAll('a[href^="/tramites/"]').length).toBeGreaterThan(0);
  });

  it('con sinEnlaces no hay ningún enlace a /tramites/', () => {
    const { container } = render(
      <>
        <TablaNoCargados archivos={[archivo]} sinEnlaces />
        <TablaFaltantes tramites={[tramite]} sinEnlaces />
      </>,
    );
    expect(container.querySelectorAll('a[href^="/tramites/"]')).toHaveLength(0);
  });
});
