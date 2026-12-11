'use client';

import { useEffect, useMemo, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { getToken } from '@/lib/api/client';
import { getProviderImage } from '@/lib/api/manual-review-client';
import { tramitesClient } from '@/lib/api/tramites-client';
import { decodeJwtPayload, isSuperAdmin } from '@/lib/auth/jwt';
import { MANUAL_IMAGE_KINDS } from '@/lib/api/types/manual-review';
import type { IdentityImagesStatus } from '@/lib/api/types/procedure-runtime';
import { ManualImageGallery, type ImageSource } from './ManualImageGallery';
import { MANUAL_AVISO, MANUAL_AVISO_BASE } from './manual-field-styles';

/**
 * HU #14952 (Feature #14943) — capturas del certificado de identidad (rostro, anverso, reverso y firma)
 * en prevalidación, validación y detalle del trámite. SOLO Super Administrador: para el resto de roles no
 * renderiza nada (el endpoint también responde 403). Reutiliza el visor de la validación manual.
 *
 * Con `imagenes` (el detalle ya cargado) no pide nada; sin ellas abre el detalle de la validación, que
 * además dispara el backfill de capturas en el backend.
 */

const origenProveedor: ImageSource = { getManualImage: getProviderImage };

export const TEXTO_CAPTURA_NO_DEVUELTA = 'El certificado no trae esta captura.';
export const TEXTO_SIN_CAPTURAS = 'El proveedor respondió y no devolvió las capturas.';

export function CapturasIdentidadSuperAdmin({
  validationId,
  imagenes,
  tenantId,
}: {
  validationId: string;
  /** Estado de las capturas del detalle ya cargado; ausente = se consulta el detalle aquí. */
  imagenes?: IdentityImagesStatus | null;
  tenantId?: string | null;
}) {
  const [esSuperAdmin] = useState(() => isSuperAdmin(decodeJwtPayload(getToken())));
  if (!esSuperAdmin) return null;
  return <Capturas validationId={validationId} imagenes={imagenes} tenantId={tenantId} />;
}

function Capturas({
  validationId,
  imagenes,
  tenantId,
}: {
  validationId: string;
  imagenes?: IdentityImagesStatus | null;
  tenantId?: string | null;
}) {
  const [propias, setPropias] = useState<IdentityImagesStatus | null>(null);
  const [fallo, setFallo] = useState(false);
  const [intento, setIntento] = useState(0);
  const necesitaDetalle = imagenes === undefined;

  useEffect(() => {
    if (!necesitaDetalle) return;
    let activo = true;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- reinicio al cambiar de validación + carga asíncrona
    setPropias(null);
    setFallo(false);
    tramitesClient
      .getPrevalidacionDetail(validationId, tenantId ?? undefined)
      .then((d) => {
        if (activo) setPropias(d.imagenes ?? null);
      })
      .catch(() => {
        if (activo) setFallo(true);
      });
    return () => {
      activo = false;
    };
  }, [validationId, tenantId, necesitaDetalle, intento]);

  const estado = necesitaDetalle ? propias : imagenes;
  const images = useMemo(
    () => MANUAL_IMAGE_KINDS.map((kind) => ({ kind, available: estado?.[kind] === 'disponible' })),
    [estado],
  );
  const sinCapturas = estado != null && images.every((i) => !i.available);

  let cuerpo;
  if (fallo) {
    cuerpo = (
      <div role="alert" className="flex items-center gap-2">
        <p className="text-xs font-medium">No se pudo cargar la imagen.</p>
        <button
          type="button"
          onClick={() => setIntento((n) => n + 1)}
          className="inline-flex items-center gap-1 rounded-full border border-border bg-card px-3 py-1 text-xs font-semibold text-foreground"
        >
          <Icono nombre="reintento" className="h-3.5 w-3.5" /> Reintentar
        </button>
      </div>
    );
  } else if (necesitaDetalle && !propias) {
    cuerpo = (
      <div role="status" aria-busy="true" className="space-y-2">
        <span className="sr-only">Cargando capturas…</span>
        <div className="h-24 w-full animate-pulse rounded-xl bg-secondary" />
      </div>
    );
  } else if (estado == null || sinCapturas) {
    cuerpo = (
      <p role="status" className={`${MANUAL_AVISO_BASE} ${MANUAL_AVISO.info}`}>
        {TEXTO_SIN_CAPTURAS}
      </p>
    );
  } else {
    cuerpo = (
      <ManualImageGallery
        client={origenProveedor}
        id={validationId}
        images={images}
        unavailableText={TEXTO_CAPTURA_NO_DEVUELTA}
      />
    );
  }

  return (
    <section className="rounded-xl border p-3" aria-label="Capturas del certificado de identidad">
      <p className="mb-2 text-[11px] font-semibold text-foreground">Capturas del certificado</p>
      {cuerpo}
    </section>
  );
}
