'use client';

import { useState } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { PasosHorizontal } from '@flit/ui/PasosHorizontal';
import { usePermissions } from '@/hooks/usePermissions';
import { ENVIO_OT_MASIVO_PERMISSION } from '@/lib/tramites/envio-ot-masivo/permisos';
import {
  envioOtMasivoClient,
  errorDeLote,
  esClaveEnUso,
  MENSAJE_CLAVE_EN_USO,
  type VistaPreviaLote,
} from '@/lib/api/envio-ot-masivo-client';
import { PasoPegar } from './PasoPegar';
import { PasoVistaPrevia } from './PasoVistaPrevia';
import { PasoResultado } from './PasoResultado';
import { TARJETA_CLS } from './estilos';

type Paso = 1 | 2 | 3;

function mensajeDeError(e: unknown, fallback: string): string {
  const info = errorDeLote(e);
  const base = e instanceof Error && e.message ? e.message : fallback;
  return info?.linea ? `${base} (línea ${info.linea})` : base;
}

/** HU #14910 — «Cambio masivo a entregado»: pegar → vista previa → resultado. */
export function EnvioOtMasivoFlow() {
  const router = useRouter();
  const params = useSearchParams();
  const { permissions, isSuperAdmin } = usePermissions();
  const puede = isSuperAdmin || permissions.includes(ENVIO_OT_MASIVO_PERMISSION);

  const loteUrl = params?.get('lote') ?? null;
  const [paso, setPaso] = useState<Paso>(loteUrl ? 3 : 1);
  const [batchId, setBatchId] = useState<string | null>(loteUrl);
  const [yaExistia, setYaExistia] = useState(false);
  const [texto, setTexto] = useState('');
  const [vista, setVista] = useState<VistaPreviaLote | null>(null);
  const [cargando, setCargando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const volverATramites = () => router.push('/tramites');

  if (!puede) {
    return (
      <div role="alert" className={TARJETA_CLS}>
        No tienes permiso para el cambio masivo a entregado.
      </div>
    );
  }

  const verVistaPrevia = async () => {
    setCargando(true);
    setError(null);
    try {
      setVista(await envioOtMasivoClient.vistaPrevia(texto));
      setPaso(2);
    } catch (e) {
      setError(mensajeDeError(e, 'No se pudo generar la vista previa.'));
    } finally {
      setCargando(false);
    }
  };

  const aplicar = async () => {
    setCargando(true);
    setError(null);
    try {
      const lote = await envioOtMasivoClient.crearLote(texto);
      setBatchId(lote.batchId);
      setYaExistia(lote.yaExistia);
      setPaso(3);
      router.replace(`/tramites/cambio-masivo-entregado?lote=${encodeURIComponent(lote.batchId)}`);
    } catch (e) {
      setError(esClaveEnUso(e) ? MENSAJE_CLAVE_EN_USO : mensajeDeError(e, 'No se pudo crear el lote.'));
    } finally {
      setCargando(false);
    }
  };

  return (
    <div className="flex flex-col gap-4">
      <PasosHorizontal
        ariaLabel="Pasos del cambio masivo"
        pasos={[
          { etiqueta: 'Pegar lote', estado: paso === 1 ? 'actual' : 'hecho' },
          { etiqueta: 'Vista previa', estado: paso === 2 ? 'actual' : paso > 2 ? 'hecho' : 'pendiente' },
          { etiqueta: 'Resultado', estado: paso === 3 ? 'actual' : 'pendiente' },
        ]}
      />
      {paso === 1 && (
        <PasoPegar
          texto={texto}
          onTextoChange={(t) => {
            setTexto(t);
            setError(null);
          }}
          onCancelar={volverATramites}
          onVistaPrevia={() => void verVistaPrevia()}
          cargando={cargando}
          errorServidor={error}
        />
      )}
      {paso === 2 && vista && (
        <PasoVistaPrevia
          vista={vista}
          onVolver={() => {
            setError(null);
            setPaso(1);
          }}
          onEnviar={() => void aplicar()}
          enviando={cargando}
          esSuperAdmin={isSuperAdmin}
          errorServidor={error}
        />
      )}
      {paso === 3 && batchId && <PasoResultado batchId={batchId} yaExistia={yaExistia} esSuperAdmin={isSuperAdmin} onVolverATramites={volverATramites} />}
    </div>
  );
}
