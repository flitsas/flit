import { describe, expect, it } from 'vitest';
import {
  estadoAdmiteReenvio,
  rondasDeFila,
  modoReenvio,
  motivoReenvioBloqueado,
} from '@/lib/identity/reenvio-validacion';

const base = { expired: false, esTramite: false };

describe('estadoAdmiteReenvio', () => {
  it('admite todo menos aprobado; «en proceso» SÍ (el reenvío invalida el enlace anterior)', () => {
    expect(estadoAdmiteReenvio({ status: 'en_proceso' })).toBe(true);
    expect(estadoAdmiteReenvio({ status: 'enviado' })).toBe(true);
    expect(estadoAdmiteReenvio({ status: 'rechazado' })).toBe(true);
    expect(estadoAdmiteReenvio({ status: 'aprobado' })).toBe(false);
  });
});

describe('modoReenvio', () => {
  it('prevalidación sin trámite en proceso → standalone', () => {
    expect(modoReenvio({ ...base, status: 'en_proceso' }, false)).toBe('standalone');
  });

  it('aprobada → nada, sin importar el permiso', () => {
    expect(modoReenvio({ ...base, status: 'aprobado' }, true)).toBeNull();
    expect(modoReenvio({ ...base, esTramite: true, status: 'aprobado' }, true)).toBeNull();
  });

  it('trámite terminado mal → retry (no requiere el permiso administrativo)', () => {
    expect(modoReenvio({ ...base, esTramite: true, status: 'rechazado' }, false)).toBe('retry');
    expect(modoReenvio({ ...base, esTramite: true, status: 'en_proceso', expired: true }, false)).toBe('retry');
  });

  it('trámite pendiente (incluido en proceso) → admin solo con el permiso', () => {
    expect(modoReenvio({ ...base, esTramite: true, status: 'en_proceso' }, true)).toBe('admin');
    expect(modoReenvio({ ...base, esTramite: true, status: 'en_proceso' }, false)).toBeNull();
  });
});

describe('motivoReenvioBloqueado', () => {
  const now = 1_000_000;

  it('sin tope ni espera → disponible', () => {
    expect(motivoReenvioBloqueado(undefined, now)).toBeNull();
    expect(motivoReenvioBloqueado({ count: 1, cooldownUntil: null }, now)).toBeNull();
  });

  it('tope de 3 reenvíos agotado', () => {
    expect(motivoReenvioBloqueado({ count: 3, cooldownUntil: null }, now)).toBe('Se agotó el tope de 3 reenvíos.');
  });

  it('en espera → minutos restantes (mínimo 1)', () => {
    expect(motivoReenvioBloqueado({ count: 1, cooldownUntil: now + 61_000 }, now)).toBe('Disponible en 2 min.');
    expect(motivoReenvioBloqueado({ count: 1, cooldownUntil: now + 1_000 }, now)).toBe('Disponible en 1 min.');
    expect(motivoReenvioBloqueado({ count: 1, cooldownUntil: now - 1 }, now)).toBeNull();
  });
});

describe('motivoReenvioBloqueado con las rondas del servidor', () => {
  const now = 1_000_000;

  it('el tope sale de las rondas del servidor, no del conteo de la sesión', () => {
    // Recién recargada la pantalla: la sesión cree que hay 0 reenvíos, pero el servidor ya cuenta 3 de 3.
    expect(motivoReenvioBloqueado({ count: 0, cooldownUntil: null }, now, { usadas: 3, max: 3 })).toBe(
      'Ya usó los 3 envíos.',
    );
    expect(motivoReenvioBloqueado(undefined, now, { usadas: 2, max: 3 })).toBeNull();
  });

  it('respeta el máximo de la validación', () => {
    expect(motivoReenvioBloqueado(undefined, now, { usadas: 5, max: 5 })).toBe('Ya usó los 5 envíos.');
    expect(motivoReenvioBloqueado(undefined, now, { usadas: 3, max: 5 })).toBeNull();
  });

  it('una validación nacida sin límite no se bloquea por el número', () => {
    expect(motivoReenvioBloqueado(undefined, now, { usadas: 5, max: 3, limiteActivo: false })).toBeNull();
  });

  it('con rondas disponibles, la espera sigue bloqueando', () => {
    expect(motivoReenvioBloqueado({ count: 1, cooldownUntil: now + 61_000 }, now, { usadas: 2, max: 3 })).toBe(
      'Disponible en 2 min.',
    );
  });
});

describe('rondasDeFila', () => {
  it('toma las rondas del servidor y no los intentos del enlace', () => {
    expect(rondasDeFila({ rondas: 2, rondasMaximas: 3, intentos: 0, maxIntentos: 3 })).toEqual({
      usadas: 2,
      max: 3,
      limiteActivo: true,
    });
    expect(rondasDeFila({ intentos: 2, maxIntentos: 3 })).toBeNull();
    expect(rondasDeFila({ rondas: 2 })).toBeNull();
    expect(rondasDeFila({})).toBeNull();
  });
});
