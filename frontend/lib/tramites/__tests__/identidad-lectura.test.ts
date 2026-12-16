import { describe, expect, it } from 'vitest';
import {
  estadoDeIdentidad,
  hitosDeIdentidad,
  transcurrido,
  transcurridoEntre,
} from '../identidad-lectura';
import type { BiometricValidation, IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';

/**
 * HU #12186 — la lectura humana de la validación de identidad.
 *
 * Este módulo es la FRONTERA: lo que no sale de aquí no llega a pantalla. Por eso el test que más
 * importa no es ninguno de los de contenido, sino el que barre toda la salida buscando cualquier
 * rastro de servicio externo.
 */
function validacion(parcial: Partial<BiometricValidation> = {}): BiometricValidation {
  return {
    id: 'v1',
    partyRole: 'comprador',
    name: 'Laura Restrepo Ossa',
    documentType: 'CC',
    documentNumber: '1020998455',
    email: 'l.restrepo@correo.com',
    status: 'en_proceso',
    intentos: 0,
    maxIntentos: 3,
    score: null,
    expiresAt: '2026-08-28T11:42:00Z',
    validatedAt: null,
    expired: false,
    provider: 'kyverum',
    captureUrl: null,
    createdAt: '2026-08-27T11:42:00Z',
    ...parcial,
  } as BiometricValidation;
}

function evento(stage: string, occurredAt: string, parcial: Partial<IdentityAuditEvent> = {}): IdentityAuditEvent {
  return {
    occurredAt,
    stage,
    outcome: 'ok',
    httpStatus: 200,
    signaturePresent: null,
    secretPresent: null,
    decryptOk: null,
    providerStatus: null,
    errorType: null,
    message: null,
    ...parcial,
  };
}

describe('estadoDeIdentidad', () => {
  it('aprobada: lo dice y no pide hacer nada', () => {
    const estado = estadoDeIdentidad(validacion({ status: 'aprobado' }));
    expect(estado.label).toBe('Identidad aprobada');
    expect(estado.tono).toBe('ok');
    expect(estado.accion).toBeNull();
  });

  it('rechazada: dice el motivo Y qué hacer', () => {
    // «Rechazado» a secas obliga a llamar a soporte. Con el motivo y la salida, el gestor resuelve.
    const estado = estadoDeIdentidad(
      validacion({ status: 'rechazado', rejectionReason: 'La foto no coincide con el documento' }),
    );
    expect(estado.label).toBe('Identidad rechazada');
    expect(estado.explicacion).toBe('La foto no coincide con el documento');
    expect(estado.accion).toMatch(/enlace nuevo/i);
  });

  it('rechazada sin motivo del backend: no se inventa uno, pero sigue ofreciendo salida', () => {
    const estado = estadoDeIdentidad(validacion({ status: 'rechazado', rejectionReason: null }));
    expect(estado.explicacion).toBe('La validación no se pudo completar.');
    expect(estado.accion).not.toBeNull();
  });

  it('vencida: lo distingue de un rechazo', () => {
    const estado = estadoDeIdentidad(validacion({ expired: true }));
    expect(estado.label).toBe('Enlace vencido');
    expect(estado.tono).toBe('alerta');
  });

  it('pendiente: dice cuánto lleva esperando, no solo que está pendiente', () => {
    const estado = estadoDeIdentidad(
      validacion({ createdAt: '2026-08-25T11:42:00Z' }),
      new Date('2026-08-27T11:42:00Z'),
    );
    expect(estado.label).toBe('A la espera de la persona');
    expect(estado.explicacion).toContain('hace 2 días');
    expect(estado.accion).toMatch(/reenviar/i);
  });

  it('pendiente con un intento fallido: lo cuenta en lenguaje corriente', () => {
    const estado = estadoDeIdentidad(
      validacion({ ultimoIntentoMotivo: 'Rostro no completamente visible' }),
    );
    expect(estado.explicacion).toContain('rostro no completamente visible');
  });
});

describe('hitosDeIdentidad', () => {
  const eventos = [
    evento('send', '2026-08-27T11:42:00Z'),
    evento('send_response', '2026-08-27T11:42:03Z'),
    evento('webhook_received', '2026-08-27T11:51:00Z', { outcome: 'received' }),
    evento('webhook_applied', '2026-08-27T11:51:01Z', { outcome: 'aprobado' }),
  ];

  it('las rondas de reemisión aparecen en el historial con su mensaje', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('ronda_rechazada', '2026-08-27T11:51:00Z', { outcome: 'rechazado', message: 'Ronda 1 cerrada en rechazo: el enlace usó 3 de 3 intentos.' }),
      evento('ronda_reemitida', '2026-08-27T11:51:06Z', { outcome: 'ok', message: 'Ronda 2 abierta: enlace nuevo con 0 de 3 intentos.' }),
    ]);
    const titulos = hitos.map((h) => h.titulo);
    expect(titulos).toContain('Ronda cerrada en rechazo');
    expect(titulos).toContain('Se abrió una ronda nueva con enlace nuevo');
    expect(hitos.find((h) => h.titulo === 'Ronda cerrada en rechazo')?.detalle).toContain('3 de 3 intentos');
  });

  it('HU #14937 — la ronda cerrada en rechazo con resultado de la API se narra como «Identidad rechazada» con acción y tiempo', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('send', '2026-08-27T11:42:00Z'),
      evento('ronda_rechazada', '2026-08-27T11:51:00Z', {
        outcome: 'rechazado',
        resultado: 'rechazado',
        accionSugerida: 'Revisa el motivo con la persona y envía un enlace nuevo.',
      }),
    ]);
    const rechazo = hitos.find((h) => h.titulo === 'Identidad rechazada');
    expect(rechazo).toBeDefined();
    expect(rechazo?.accion).toBe('Acción: Revisa el motivo con la persona y envía un enlace nuevo.');
    expect(rechazo?.despuesDe).toContain('después del envío anterior');
    expect(hitos.map((h) => h.titulo)).not.toContain('Ronda cerrada en rechazo');
  });

  it('el cierre anotado después del reenvío no se lee como otro rechazo', () => {
    const hitos = hitosDeIdentidad(validacion({ status: 'en_proceso' }), [
      evento('send', '2026-08-27T11:42:00Z'),
      evento('ronda_rechazada', '2026-08-27T11:51:00Z', {
        outcome: 'rechazado',
        resultado: 'rechazado',
        rejectionReasonLabel: 'El documento no es un documento de identidad aceptado.',
        accionSugerida: 'El enlace nuevo ya se envió.',
      }),
      evento('ronda_reemitida', '2026-08-27T11:51:06Z', {
        outcome: 'ok',
        message: 'Ronda 2 abierta: enlace nuevo con 0 de 3 intentos.',
      }),
      evento('resend', '2026-08-27T11:51:07Z'),
      evento('webhook_applied', '2026-08-27T11:51:08Z', { outcome: 'rechazado', resultado: null }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual([
      'Se reenvió el enlace',
      'Se abrió una ronda nueva con enlace nuevo',
      'Identidad rechazada',
      'Se envió el enlace',
    ]);
    const rechazo = hitos.find((h) => h.titulo === 'Identidad rechazada');
    expect(rechazo?.detalle).toContain('documento de identidad');
    expect(rechazo?.accion).toBe('Acción: El enlace nuevo ya se envió.');
  });

  it('el aviso tardío del mismo cierre no queda como intento rechazado encima del reenvío', () => {
    const hitos = hitosDeIdentidad(validacion({ status: 'en_proceso', email: 'willyn.londono@flitsas.com' }), [
      evento('send', '2026-12-16T12:58:00Z'),
      evento('ronda_rechazada', '2026-12-16T13:01:00Z', {
        outcome: 'rechazado',
        resultado: 'rechazado',
        rejectionReasonLabel: 'El documento presentado no es un documento de identidad aceptado en Colombia.',
        accionSugerida: 'El enlace nuevo ya se envió.',
      }),
      evento('ronda_reemitida', '2026-12-16T13:01:05Z', {
        outcome: 'ok',
        message: 'Ronda 2 abierta: enlace nuevo con 0 de 3 intentos.',
      }),
      evento('resend', '2026-12-16T13:01:06Z'),
      evento('webhook_received', '2026-12-16T13:01:20Z', {
        outcome: 'pendiente',
        resultado: null,
        rejectionReasonLabel: 'El documento presentado no es un documento de identidad aceptado en Colombia.',
      }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual([
      'Se reenvió el enlace',
      'Se abrió una ronda nueva con enlace nuevo',
      'Identidad rechazada',
      'Se envió el enlace',
    ]);
    const rechazo = hitos.find((h) => h.titulo === 'Identidad rechazada');
    expect(rechazo?.detalle).toContain('documento de identidad');
    expect(rechazo?.accion).toBe('Acción: El enlace nuevo ya se envió.');
    expect(hitos.some((h) => h.titulo === 'Intento rechazado')).toBe(false);
  });

  it('con las rondas agotadas, el rechazo no pide otro enlace', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('send', '2026-08-27T11:42:00Z'),
      evento('webhook_applied', '2026-08-27T11:51:00Z', {
        outcome: 'rechazado',
        resultado: 'rechazado',
        accionSugerida: 'Revisa el motivo con la persona y envía un enlace nuevo.',
      }),
      evento('ronda_agotada', '2026-08-27T11:51:02Z', {
        outcome: 'rechazado',
        message: 'Sin rondas disponibles: el rechazo queda como final.',
      }),
    ]);
    expect(hitos.find((h) => h.titulo === 'Identidad rechazada')?.accion).toBe(
      'Acción: No quedan rondas. El rechazo queda como final.',
    );
    expect(hitos.find((h) => h.titulo === 'Se agotaron las rondas de la persona')).toBeDefined();
  });

  it('HU #14937 — la ronda cerrada en rechazo sin resultado (ya narrada por otro evento) queda informativa', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('ronda_rechazada', '2026-08-27T11:51:00Z', { outcome: 'rechazado', resultado: null }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual(['Ronda cerrada en rechazo']);
  });

  it('la consulta de Kyverum solo aparece cuando cierra la validación', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('reconcile', '2026-08-27T11:50:00Z', { outcome: 'pendiente' }),
      evento('reconcile', '2026-08-27T11:51:00Z', { outcome: 'aprobado' }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual(['Identidad aprobada']);
  });

  it('«llegó una respuesta» (webhook_received) ya no es un hito ni dice «completó»', () => {
    const hitos = hitosDeIdentidad(validacion(), eventos);
    expect(hitos.map((h) => h.titulo)).toEqual(['Identidad aprobada', 'Se envió el enlace']);
    expect(hitos.some((h) => /complet/i.test(h.titulo))).toBe(false);
  });

  it('mide la respuesta contra el envío, no contra hoy', () => {
    const hitos = hitosDeIdentidad(validacion(), eventos);
    expect(hitos[0].despuesDe).toBe('9 minutos después del envío anterior');
  });

  it('el más reciente va primero', () => {
    const hitos = hitosDeIdentidad(validacion({ status: 'aprobado' }), eventos);
    expect(hitos[0].titulo).toBe('Identidad aprobada');
  });

  it('descarta las etapas de integración', () => {
    // `send_response` es una etapa de integración: no cuenta nada que el gestor pueda hacer.
    const hitos = hitosDeIdentidad(validacion(), eventos);
    expect(hitos).toHaveLength(2);
  });

  it('un rechazo lleva su motivo en el hito', () => {
    const hitos = hitosDeIdentidad(
      validacion({ status: 'rechazado', rejectionReason: 'La foto no coincide con el documento' }),
      [evento('webhook_applied', '2026-08-27T11:51:00Z', { outcome: 'rechazado' })],
    );
    expect(hitos[0].titulo).toBe('Identidad rechazada');
    expect(hitos[0].detalle).toBe('La foto no coincide con el documento');
    expect(hitos[0].tono).toBe('alerta');
  });

  it('un fallo de envío se cuenta y sugiere qué mirar', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('send_error', '2026-08-27T11:42:00Z', { outcome: 'error' }),
    ]);
    expect(hitos[0].titulo).toBe('No se pudo enviar el enlace');
    expect(hitos[0].detalle).toMatch(/correo de la persona/i);
  });

  it('el reenvío se distingue del envío', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('resend', '2026-08-27T12:00:00Z'),
      evento('send', '2026-08-27T11:42:00Z'),
    ]);
    expect(hitos[0].titulo).toBe('Se reenvió el enlace');
    expect(hitos[1].titulo).toBe('Se envió el enlace');
  });

  it('sin eventos no lanza', () => {
    expect(hitosDeIdentidad(validacion(), [])).toEqual([]);
  });

  /**
   * El test que gobierna la HU. Barre TODO lo que este módulo produce —estado, explicación, acción
   * y cada hito— buscando cualquier rastro de servicio externo o de vocabulario de integración.
   *
   * Si mañana alguien mapea una etapa nueva y arrastra el nombre del proveedor o un código HTTP,
   * este test lo detiene aquí, que es la frontera, y no en una revisión de pantalla.
   */
  it('nada de lo que sale nombra un servicio externo ni habla de integración', () => {
    const prohibido = [
      'kyverum',
      'proveedor',
      'webhook',
      'http',
      'cifrad',
      'endpoint',
      'api',
      'token',
      'firma de notificación',
      'descifrar',
    ];

    const todasLasEtapas = [
      'send',
      'send_response',
      'send_error',
      'webhook_received',
      'webhook_not_verifiable',
      'webhook_signature_invalid',
      'webhook_applied',
      'reconcile',
      'expired',
      'contact_edited',
      'resend',
    ].map((stage, i) =>
      evento(stage, `2026-08-27T1${i}:00:00Z`, {
        outcome: 'rechazado',
        providerStatus: 'KYVERUM_FAILED',
        errorType: 'decrypt_failed',
        message: 'Kyverum devolvió HTTP 502 al descifrar el webhook',
      }),
    );

    for (const status of ['en_proceso', 'aprobado', 'rechazado'] as const) {
      const v = validacion({ status, expired: status === 'en_proceso' });
      const estado = estadoDeIdentidad(v);
      const hitos = hitosDeIdentidad(v, todasLasEtapas);

      const salida = [
        estado.label,
        estado.explicacion,
        estado.accion,
        ...hitos.flatMap((h) => [h.titulo, h.detalle]),
      ]
        .filter(Boolean)
        .join(' | ')
        .toLowerCase();

      for (const palabra of prohibido) {
        expect(salida, `«${palabra}» no puede llegar a pantalla (estado ${status})`).not.toContain(
          palabra,
        );
      }
    }
  });
});

describe('tiempos en relativo', () => {
  it('cuenta la espera desde un momento hasta otro', () => {
    expect(transcurrido('2026-08-27T11:42:00Z', '2026-08-27T11:51:00Z')).toBe('hace 9 minutos');
    expect(transcurrido('2026-08-27T11:42:00Z', '2026-08-27T13:42:00Z')).toBe('hace 2 horas');
    expect(transcurrido('2026-08-25T11:42:00Z', '2026-08-27T11:42:00Z')).toBe('hace 2 días');
  });

  it('el singular no dice «1 minutos»', () => {
    expect(transcurridoEntre('2026-08-27T11:42:00Z', '2026-08-27T11:43:00Z')).toBe(
      '1 minuto después',
    );
    expect(transcurridoEntre('2026-08-27T11:42:00Z', '2026-08-27T12:42:00Z')).toBe('1 hora después');
  });

  it('lo instantáneo no se cuenta en «0 minutos»', () => {
    expect(transcurrido('2026-08-27T11:42:00Z', '2026-08-27T11:42:10Z')).toBe('hace un momento');
  });

  it('una fecha ilegible no rompe la línea', () => {
    expect(transcurridoEntre('no-es-fecha', '2026-08-27T11:42:00Z')).toBe('');
  });
});

describe('avisos repetidos del proveedor', () => {
  // Kyverum notifica varias veces el mismo hecho —reintentos de entrega, un aviso por paso— y cada
  // uno deja fila en la bitácora. En dev se veía «X completó la validación» tres veces con el mismo
  // minuto: para el gestor es UN hito, no tres.

  it('varios avisos seguidos de la misma etapa se cuentan como un solo hito', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('send', '2026-08-27T11:42:00Z'),
      evento('webhook_received', '2026-08-27T11:51:00Z', { outcome: 'pendiente' }),
      evento('webhook_received', '2026-08-27T11:51:00Z', { outcome: 'pendiente' }),
      evento('webhook_received', '2026-08-27T11:51:30Z', { outcome: 'pendiente' }),
    ]);

    expect(hitos.filter((h) => h.titulo === 'Intento rechazado')).toHaveLength(1);
    // El envío no se pierde por el camino.
    expect(hitos.map((h) => h.titulo)).toContain('Se envió el enlace');
  });

  it('dos respuestas separadas por un reenvío SÍ son dos intentos distintos', () => {
    // El colapso es solo de avisos consecutivos: si en medio pasó algo, son hechos distintos y los
    // dos cuentan. Colapsarlos borraría un reintento real de la persona.
    const hitos = hitosDeIdentidad(validacion(), [
      evento('send', '2026-08-27T11:42:00Z'),
      evento('webhook_received', '2026-08-27T11:51:00Z', { outcome: 'pendiente' }),
      evento('resend', '2026-08-27T12:10:00Z'),
      evento('webhook_received', '2026-08-27T12:20:00Z', { outcome: 'pendiente' }),
    ]);

    expect(hitos.filter((h) => h.titulo === 'Intento rechazado')).toHaveLength(2);
    expect(hitos.map((h) => h.titulo)).toContain('Se reenvió el enlace');
  });
});


describe('Épica #14913 — lectura de rechazos, tiempo y autor', () => {
  it('un rechazo final no dice «completó»: dice «Identidad rechazada» con tono destructivo', () => {
    const hitos = hitosDeIdentidad(validacion({ status: 'rechazado' }), [
      evento('send', '2026-08-27T10:12:00Z'),
      evento('webhook_received', '2026-08-27T10:32:00Z', { outcome: 'received' }),
      evento('webhook_applied', '2026-08-27T10:32:01Z', { outcome: 'rechazado' }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual(['Identidad rechazada', 'Se envió el enlace']);
    expect(hitos[0].tono).toBe('alerta');
  });

  it('el aprobado tiene tono de éxito y no lleva nota de acción', () => {
    const [h] = hitosDeIdentidad(validacion(), [evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'aprobado' })]);
    expect(h).toMatchObject({ titulo: 'Identidad aprobada', tono: 'ok' });
    expect(h.accion).toBeUndefined();
  });

  it('motivo destacado y acción sugerida del backend', () => {
    const [h] = hitosDeIdentidad(validacion(), [
      evento('webhook_applied', '2026-08-27T10:32:00Z', {
        outcome: 'rechazado',
        rejectionReasonLabel: 'La selfie corta la frente.',
        accionSugerida: 'pide que aleje la cámara.',
      }),
    ]);
    expect(h.detalle).toBe('La selfie corta la frente.');
    expect(h.destacado).toBe(true);
    expect(h.accion).toBe('Acción: pide que aleje la cámara.');
  });

  it('sin accionSugerida: «Se puede enviar un enlace nuevo.»', () => {
    const [h] = hitosDeIdentidad(validacion(), [evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'rechazado' })]);
    expect(h.accion).toBe('Se puede enviar un enlace nuevo.');
  });

  it('el tiempo se mide contra el envío inmediatamente anterior', () => {
    const hitos = hitosDeIdentidad(validacion({ status: 'rechazado' }), [
      evento('send', '2026-08-27T10:12:00Z'),
      evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'rechazado' }),
      evento('resend', '2026-08-27T10:42:00Z'),
    ]);
    expect(hitos.find((h) => h.titulo === 'Identidad rechazada')?.despuesDe).toBe('20 minutos después del envío anterior');
  });

  it('sin envío anterior no hay tiempo relativo', () => {
    const [h] = hitosDeIdentidad(validacion(), [evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'aprobado' })]);
    expect(h.despuesDe).toBeNull();
  });

  it('el intento intermedio se distingue del rechazo final', () => {
    const hitos = hitosDeIdentidad(validacion({ status: 'rechazado' }), [
      evento('send', '2026-08-27T10:12:00Z'),
      evento('webhook_received', '2026-08-27T10:20:00Z', { outcome: 'pendiente', rejectionReasonLabel: 'Foto borrosa' }),
      evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'rechazado' }),
    ]);
    const intento = hitos.find((h) => h.titulo === 'Intento rechazado');
    expect(intento).toMatchObject({ tono: 'pendiente', detalle: 'Foto borrosa', despuesDe: '8 minutos después del envío anterior' });
    expect(hitos.map((h) => h.titulo)).toContain('Identidad rechazada');
  });

  it('el resultado del backend manda sobre la derivación', () => {
    const [h] = hitosDeIdentidad(validacion(), [
      evento('webhook_received', '2026-08-27T10:20:00Z', { outcome: 'received', resultado: 'intento_rechazado' }),
    ]);
    expect(h.titulo).toBe('Intento rechazado');
  });

  it('HU #14939 — un resultado null explícito del backend no se vuelve a derivar (ni rechazo falso ni intento de más)', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('send', '2026-08-27T10:00:00Z'),
      // Pendiente con el último intento: el backend lo anula porque el rechazo lo narra el applied siguiente.
      evento('webhook_received', '2026-08-27T10:10:00Z', { outcome: 'pendiente', resultado: null }),
      evento('webhook_applied', '2026-08-27T10:11:00Z', { outcome: 'rechazado', resultado: 'rechazado' }),
      // Aviso repetido de la misma ronda: el backend lo anula; antes el front lo narraba otra vez.
      evento('webhook_applied', '2026-08-27T10:12:00Z', { outcome: 'otro', resultado: null }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual(['Identidad rechazada', 'Se envió el enlace']);
  });

  it('sin el campo resultado (API anterior) se sigue derivando de la etapa', () => {
    const [h] = hitosDeIdentidad(validacion(), [
      evento('webhook_received', '2026-08-27T10:20:00Z', { outcome: 'pendiente' }),
    ]);
    expect(h.titulo).toBe('Intento rechazado');
  });

  it('reenvío con autor: «Reenviado por»; sin autor no se inventa', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('resend', '2026-08-27T10:42:00Z', { autor: 'Ana Gómez' }),
      evento('resend', '2026-08-27T10:50:00Z'),
    ]);
    expect(hitos[1]).toMatchObject({ titulo: 'Se reenvió el enlace', reenviadoPor: 'Reenviado por Ana Gómez' });
    expect(hitos[0].reenviadoPor).toBeUndefined();
  });

  it('nueva validación (validation.reopened) atribuida a la persona, y el reenvío siguiente en orden', () => {
    const hitos = hitosDeIdentidad(validacion(), [
      evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'ok', providerStatus: 'validation.reopened' }),
      evento('resend', '2026-08-27T10:40:00Z'),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual(['Se reenvió el enlace', 'Pidió una nueva validación']);
    expect(hitos[1]).toMatchObject({ tono: 'pendiente', detalle: 'Lo pidió Laura' });
  });

  it('el estado de la cabecera usa la acción sugerida del último rechazo', () => {
    const estado = estadoDeIdentidad(validacion({ status: 'rechazado' }), new Date(), [
      evento('webhook_applied', '2026-08-27T10:32:00Z', { outcome: 'rechazado', accionSugerida: 'pide otra foto.' }),
    ]);
    expect(estado.accion).toBe('pide otra foto.');
  });
});

describe('flujo manual', () => {
  it('manual_activo espera las fotos y la firma, sin hablar de reenvío de terceros', () => {
    const e = estadoDeIdentidad(validacion({ status: 'manual_activo', provider: 'manual' }));
    expect(e.label).toBe('A la espera de la persona');
    expect(e.explicacion).toMatch(/fotos y su firma/);
  });

  it('pendiente_revision_manual dice que falta la decisión de FLIT', () => {
    const e = estadoDeIdentidad(validacion({ status: 'pendiente_revision_manual', provider: 'manual' }));
    expect(e.label).toBe('Pendiente de revisión');
    expect(e.tono).toBe('pendiente');
    expect(e.explicacion).toMatch(/decisión de FLIT/);
  });

  it('cuenta el recorrido manual con la persona como sujeto', () => {
    const v = validacion({ provider: 'manual', status: 'aprobado' });
    const hitos = hitosDeIdentidad(v, [
      evento('manual_activado', '2026-08-27T11:42:00Z'),
      evento('manual_consentimiento', '2026-08-27T11:45:00Z'),
      evento('manual_captura_recibida', '2026-08-27T11:51:00Z'),
      evento('manual_imagenes_consultadas', '2026-08-27T11:55:00Z'),
      evento('manual_aprobado', '2026-08-27T12:00:00Z', { outcome: 'aprobado' }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual([
      'Identidad aprobada',
      'Laura envió sus fotos y su firma',
      'Se envió el enlace',
    ]);
    expect(hitos[0].tono).toBe('ok');
    expect(hitos[2].detalle).toBe('A l.restrepo@correo.com');
    expect(hitos[1].despuesDe).toBe('9 minutos después del envío anterior');
  });

  it('un rechazo manual lleva el motivo y el enlace regenerado se lee como reenvío', () => {
    const v = validacion({ provider: 'manual', rejectionReason: 'Firma ilegible' });
    const hitos = hitosDeIdentidad(v, [
      evento('manual_rechazado', '2026-08-27T12:00:00Z', { outcome: 'rechazado' }),
      evento('manual_enlace_regenerado', '2026-08-27T12:01:00Z'),
      evento('manual_enlace_copiado', '2026-08-27T12:02:00Z'),
      evento('manual_correo_fallido', '2026-08-27T12:03:00Z', { outcome: 'error' }),
    ]);
    expect(hitos.map((h) => h.titulo)).toEqual([
      'No se pudo enviar el enlace',
      'Se reenvió el enlace',
      'Identidad rechazada',
    ]);
    expect(hitos[2].detalle).toBe('Firma ilegible');
    expect(hitos[2].tono).toBe('alerta');
  });

  it('Bug #14634 — un rechazo manual YA reintentado conserva su motivo en el hito histórico', () => {
    // La validación VIGENTE ya se volvió a capturar y se aprobó: rejectionReason quedó en null (lo
    // borra RegistrarCapturaManual). El motivo de ESE rechazo puntual debe salir del propio evento
    // (rejectionReasonLabel), fijo en la bitácora, no de v.rejectionReason.
    const v = validacion({ provider: 'manual', status: 'aprobado', rejectionReason: null });
    const hitos = hitosDeIdentidad(v, [
      evento('manual_rechazado', '2026-08-27T12:00:00Z', {
        outcome: 'rechazado',
        rejectionReasonLabel: 'Documento ilegible o incompleto',
      }),
      evento('manual_aprobado', '2026-08-27T12:10:00Z', { outcome: 'aprobado' }),
    ]);

    const rechazo = hitos.find((h) => h.titulo === 'Identidad rechazada');
    expect(rechazo?.detalle).toBe('Documento ilegible o incompleto');
  });

  it('con revisor: «Revisado por nombre (correo, rol)» aparte del motivo', () => {
    const v = validacion({ provider: 'manual', status: 'rechazado' });
    const hitos = hitosDeIdentidad(v, [
      evento('manual_rechazado', '2026-08-27T12:00:00Z', {
        outcome: 'rechazado',
        rejectionReasonLabel: 'Firma ilegible',
        revisor: { name: 'Ana Pérez', email: 'ana@flit.co', role: 'Super Admin' },
      }),
      evento('manual_aprobado', '2026-08-27T12:10:00Z', {
        outcome: 'aprobado',
        revisor: { name: 'Luis Gómez', email: null, role: 'Super Admin' },
      }),
    ]);
    const [aprobado, rechazado] = hitos;
    expect(aprobado.revisadoPor).toBe('Revisado por Luis Gómez (Super Admin)');
    expect(rechazado.detalle).toBe('Firma ilegible');
    expect(rechazado.revisadoPor).toBe('Revisado por Ana Pérez (ana@flit.co, Super Admin)');
    expect(`${aprobado.revisadoPor} ${rechazado.revisadoPor}`).not.toMatch(/null|undefined/);
  });

  it('con activador: «Flujo manual activado por …» en el hito de activación; sin él no hay línea', () => {
    const v = validacion({ provider: 'manual', status: 'manual_activo' });
    const [con, sin] = hitosDeIdentidad(v, [
      evento('manual_activado', '2026-08-27T11:00:00Z', {
        revisor: { name: 'Ana Pérez', email: 'ana@flit.co', role: 'Super Admin' },
      }),
      evento('manual_activado', '2026-08-27T10:00:00Z'),
    ]);
    expect(con.activadoPor).toBe('Flujo manual activado por Ana Pérez (ana@flit.co, Super Admin)');
    expect(sin.activadoPor).toBeUndefined();
  });

  it('sin revisor (o vacío) no agrega la línea', () => {
    const v = validacion({ provider: 'manual', status: 'aprobado' });
    const hitos = hitosDeIdentidad(v, [
      evento('manual_aprobado', '2026-08-27T12:00:00Z', { outcome: 'aprobado' }),
      evento('manual_aprobado', '2026-08-27T12:05:00Z', {
        outcome: 'aprobado',
        revisor: { name: null, email: ' ', role: null },
      }),
    ]);
    for (const h of hitos) expect(h.revisadoPor).toBeUndefined();
  });
});
