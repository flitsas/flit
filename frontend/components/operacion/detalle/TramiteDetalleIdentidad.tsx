'use client';

import { useEffect, useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import { StatusBadge, type StatusTone } from '@/components/atom/StatusBadge';
import { IdentityValidationTrackingPanel } from '@/components/atom/IdentityValidationTrackingPanel';
import { CapturasIdentidadSuperAdmin } from '@/components/atom/modules/CapturasIdentidadSuperAdmin';
import { tramitesClient } from '@/lib/api/tramites-client';
import { useConsultaMode } from '@/components/operacion/ConsultaModeContext';
import { decodeJwtPayload, isSuperAdmin } from '@/lib/auth/jwt';
import { getToken } from '@/lib/api/client';
import {
  COPY_SECCION_FUERA_DE_ALCANCE,
  describirErrorDeSeccion,
} from '@/lib/tramites/network-scope';
import { formatFechaHora } from '@/lib/format/date';
import type {
  BiometricEstado,
  BiometricParte,
  BiometricValidation,
} from '@/lib/api/types/procedure-runtime';
import {
  SeccionCargando,
  SeccionError,
  SeccionVacia,
  TarjetaDetalle,
  type SeccionDetalleProps,
} from './primitivos';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { MANUAL_ESTADO_META } from '@/lib/identity/manual-flow';
import {
  estadoCertificado,
  TEXTO_CERTIFICADO_EN_PREPARACION,
  type EstadoCertificado,
} from '@/lib/identity/certificado-validacion';

/**
 * Sección «Validación de identidad» del modal de detalle (Frente C).
 *
 * Estado por parte + descarga de certificado + bitácora de identidad (`IdentityValidationTrackingPanel`)
 * cuando hay `validationId`. Firma del baúl: sin tracking de identidad.
 */

const AZUL = 'var(--color-flit-brand)';

const PARTE_LABEL: Record<BiometricParte, string> = {
  vendedor: 'Vendedor',
  comprador: 'Comprador',
};

/** Orden de presentación: saliente antes que entrante (mismo criterio que el resto del detalle). */
const PARTES_TRASPASO: BiometricParte[] = ['vendedor', 'comprador'];
const PARTES_MATRICULA: BiometricParte[] = ['comprador'];

const ESTADO_LABEL: Record<BiometricEstado, string> = {
  enviado: 'Enviado',
  en_proceso: 'En proceso',
  aprobado: 'Aprobado',
  rechazado: 'Rechazado',
  expirado: 'Expirado',
  pendiente_envio: 'Pendiente de envío',
  error_envio: 'Error de envío',
  manual_activo: MANUAL_ESTADO_META.manual_activo.label,
  pendiente_revision_manual: MANUAL_ESTADO_META.pendiente_revision_manual.label,
};

const ESTADO_TONE: Record<BiometricEstado, StatusTone> = {
  enviado: 'info',
  en_proceso: 'warning',
  aprobado: 'success',
  rechazado: 'danger',
  expirado: 'neutral',
  pendiente_envio: 'info',
  error_envio: 'danger',
  manual_activo: MANUAL_ESTADO_META.manual_activo.tone,
  pendiente_revision_manual: MANUAL_ESTADO_META.pendiente_revision_manual.tone,
};

interface FilaIdentidad {
  key: string;
  label: string;
  tone: StatusTone;
  statusText: string;
  timestamp: string | null;
  validationId: string | null;
  certificado: EstadoCertificado;
  /** HU #14952 — solo una validación aprobada tiene certificado con capturas. */
  aprobada?: boolean;
}

/**
 * `null` = caso vacío legítimo: ninguna parte tiene validación ni acreditación por baúl (la
 * modalidad no exige identidad todavía o el trámite no la ha iniciado). Si al menos una parte tiene
 * algo, se pintan TODAS las partes esperadas — la(s) que falte(n) queda(n) como "Sin iniciar", que
 * es información útil, no un hueco mudo.
 */
function construirFilas(
  modalidad: ProcedureFamily,
  validations: BiometricValidation[],
  firmaBaulPartes: string[],
): FilaIdentidad[] | null {
  const partes = modalidad === 'TRASPASO' ? PARTES_TRASPASO : PARTES_MATRICULA;

  const resueltas = partes.map((parte) => {
    const matches = validations.filter((v) =>
      modalidad === 'TRASPASO'
        ? v.partyRole === parte
        : v.partyRole === null || v.partyRole === 'comprador',
    );
    // La última del arreglo es la vigente (mismo criterio que el panel de historial de identidad).
    const ultima = matches.length > 0 ? matches[matches.length - 1]! : null;
    const enBaul = firmaBaulPartes.includes(parte);
    return { parte, ultima, enBaul };
  });

  const tieneAlgo = resueltas.some((r) => r.ultima !== null || r.enBaul);
  if (!tieneAlgo) return null;

  return resueltas.map(({ parte, ultima, enBaul }) => {
    if (ultima) {
      return {
        key: ultima.id,
        label: PARTE_LABEL[parte],
        tone: ESTADO_TONE[ultima.status] ?? 'neutral',
        statusText: ESTADO_LABEL[ultima.status] ?? ultima.status,
        timestamp: ultima.validatedAt ?? ultima.createdAt ?? null,
        validationId: ultima.id,
        certificado: estadoCertificado(ultima),
        aprobada: ultima.status === 'aprobado',
      };
    }
    if (enBaul) {
      return {
        key: `baul-${parte}`,
        label: PARTE_LABEL[parte],
        tone: 'info' as StatusTone,
        statusText: 'Acreditado por firma del baúl',
        timestamp: null,
        validationId: null,
        certificado: 'ninguno' as EstadoCertificado,
      };
    }
    return {
      key: `sin-iniciar-${parte}`,
      label: PARTE_LABEL[parte],
      tone: 'neutral' as StatusTone,
      statusText: 'Sin iniciar',
      timestamp: null,
      validationId: null,
      certificado: 'ninguno' as EstadoCertificado,
    };
  });
}

function FilaValidacion({
  fila,
  tenantId,
  descargando,
  onDescargar,
  sinDescarga = false,
}: {
  fila: FilaIdentidad;
  /** Compañía dueña del trámite: sin ella la bitácora responde 404 para quien mira desde fuera. */
  tenantId?: string | null;
  descargando: boolean;
  onDescargar: (validationId: string, nombre: string) => void;
  /** HU #12362 (AC3) — sin descarga de certificado: solo la ofrece el componente de #12411. */
  sinDescarga?: boolean;
}) {
  // Bug #15224 — el tracking del trámite enviado es solo de FLIT (Super Admin).
  const [esSuperAdmin] = useState(() => isSuperAdmin(decodeJwtPayload(getToken())));
  return (
    <li className="space-y-2">
      <div
        className="flex items-center justify-between gap-2 rounded-xl border px-3 py-2 border-border"
      >
        <span className="min-w-0">
          <span className="block text-xs font-medium text-foreground">{fila.label}</span>
          {fila.timestamp ? (
            <span className="block text-xs text-muted-foreground">
              {formatFechaHora(fila.timestamp)}
            </span>
          ) : null}
        </span>
        <span className="flex shrink-0 items-center gap-2">
          <StatusBadge tone={fila.tone} label={fila.statusText} />
          {fila.certificado === 'en_preparacion' && !sinDescarga ? (
            <span
              className="text-xs text-muted-foreground"
              role="status"
              aria-live="polite"
            >
              {TEXTO_CERTIFICADO_EN_PREPARACION}
            </span>
          ) : null}
          {fila.certificado === 'descargable' && fila.validationId && !sinDescarga ? (
            <button
              type="button"
              onClick={() => onDescargar(fila.validationId as string, fila.label)}
              disabled={descargando}
              aria-label={`Descargar certificado de ${fila.label}`}
              title="Descargar certificado"
              className="shrink-0 rounded-lg border p-1.5 transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 disabled:opacity-40 border-border"
              style={{ color: AZUL }}
            >
              <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
            </button>
          ) : null}
        </span>
      </div>
      {fila.validationId && fila.aprobada ? (
        <CapturasIdentidadSuperAdmin validationId={fila.validationId} tenantId={tenantId} />
      ) : null}
      {fila.validationId && esSuperAdmin ? (
        <IdentityValidationTrackingPanel validationId={fila.validationId} tenantId={tenantId} compacto />
      ) : null}
    </li>
  );
}

export function TramiteDetalleIdentidad({ instanceId, tenantId, item }: SeccionDetalleProps) {
  const [validations, setValidations] = useState<BiometricValidation[]>([]);
  const [firmaBaulPartes, setFirmaBaulPartes] = useState<string[]>([]);
  const [loading, setLoading] = useState(false);
  // HU #12362 — el expediente biométrico (`GET .../biometric/expediente`) no existe para un trámite
  // de un hijo (404 por diseño): en consulta la sección arranca YA en «fuera de tu alcance», sin pedir.
  const consultaMode = useConsultaMode();
  const [error, setError] = useState<string | null>(() =>
    consultaMode ? COPY_SECCION_FUERA_DE_ALCANCE : null,
  );
  const [fueraDeAlcance, setFueraDeAlcance] = useState(consultaMode);
  const [reloadKey, setReloadKey] = useState(0);
  const [descargandoId, setDescargandoId] = useState<string | null>(null);
  const [descargaError, setDescargaError] = useState<string | null>(null);

  useEffect(() => {
    if (consultaMode) return;
    let cancelled = false;
    const load = async () => {
      setLoading(true);
      setError(null);
      setFueraDeAlcance(false);
      try {
        const res = await tramitesClient.listBiometricExpediente(instanceId, tenantId);
        if (!cancelled) {
          setValidations(res.validations);
          setFirmaBaulPartes(res.firmaBaulPartes);
        }
      } catch (e: unknown) {
        if (!cancelled) {
          const d = describirErrorDeSeccion(
            e,
            consultaMode,
            'No se pudo cargar la validación de identidad del trámite.',
          );
          setError(d.mensaje);
          setFueraDeAlcance(d.fueraDeAlcance);
          setValidations([]);
          setFirmaBaulPartes([]);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [instanceId, tenantId, reloadKey, consultaMode]);

  if (loading) {
    return (
      <TarjetaDetalle titulo="Validación de identidad">
        <SeccionCargando etiqueta="Cargando la validación de identidad del trámite" />
      </TarjetaDetalle>
    );
  }

  if (error) {
    return (
      <TarjetaDetalle titulo="Validación de identidad">
        {/* Con contexto: esta sección comparte panel con la cronología y los archivos finales, y
            tres botones «Reintentar» a secas no se distinguen por lista de botones. */}
        <SeccionError
          mensaje={error}
          sinReintento={fueraDeAlcance}
          contexto="la validación de identidad"
          onReintentar={() => setReloadKey((k) => k + 1)}
        />
      </TarjetaDetalle>
    );
  }

  const filas = construirFilas(item.modalidad, validations, firmaBaulPartes);

  if (filas === null) {
    return (
      <TarjetaDetalle titulo="Validación de identidad">
        <SeccionVacia mensaje="Este trámite todavía no tiene validación de identidad iniciada para ninguna de sus partes." />
      </TarjetaDetalle>
    );
  }

  const descargar = async (validationId: string, nombre: string) => {
    setDescargaError(null);
    setDescargandoId(validationId);
    try {
      const { blob, filename } = await tramitesClient.downloadBiometricCertificado(
        instanceId,
        validationId,
        tenantId,
      );
      const objectUrl = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = objectUrl;
      a.download = filename;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(objectUrl);
    } catch (e: unknown) {
      setDescargaError(
        e instanceof Error ? e.message : `No se pudo descargar el certificado de ${nombre}.`,
      );
    } finally {
      setDescargandoId(null);
    }
  };

  return (
    <TarjetaDetalle titulo="Validación de identidad">
      <ul className="flex flex-col gap-2" aria-label="Validación de identidad por parte">
        {filas.map((fila) => (
          <FilaValidacion
            key={fila.key}
            fila={fila}
            tenantId={tenantId}
            descargando={descargandoId === fila.validationId}
            onDescargar={(validationId, nombre) => void descargar(validationId, nombre)}
            sinDescarga={consultaMode}
          />
        ))}
      </ul>
      {descargaError ? (
        <p className="mt-2 text-xs" style={{ color: 'var(--destructive)' }} role="alert">
          {descargaError}
        </p>
      ) : null}
    </TarjetaDetalle>
  );
}
