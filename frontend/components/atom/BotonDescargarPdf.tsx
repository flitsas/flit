'use client';

import { useEffect, useRef, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { Button } from '@flit/ui/Button';

/**
 * Épica #14781 — botón «Descargar PDF» del tracking (línea de tiempo del trámite y trazabilidad de
 * identidad). Mismo patrón de estados que `_reportes/ExportButtons` y `CertificadoIdentidadAccion`:
 * «Generando…» mientras el servidor arma el archivo, aviso de éxito y error en `role="alert"` sin
 * bloquear el resto de la pantalla. El mensaje de error es el del servidor tal cual (ya viene redactado
 * para el usuario); un fallo nunca se presenta como éxito.
 */

/**
 * Hueco fijo para el botón y su aviso (Feature B): ancho de 20rem y alto para el botón + 2 líneas de aviso (3 en móvil,
 * donde el aviso parte en más líneas). Envolver
 * el botón con esta clase evita que «Ver trámite», las pestañas o la tabla se muevan cuando aparece o cambia el aviso.
 */
export const RESERVA_BOTON_PDF_CLS = 'flex w-[20rem] max-w-full min-h-[4.75rem] max-sm:min-h-[5.75rem] items-start justify-end';

/**
 * Celda con el ancho y el alto del aviso YA reservados, para el botón con `aviso="izquierda"` en una fila o pie que ya
 * existe: botón + 18rem de aviso, 3 líneas de alto (en móvil el aviso va debajo y se reserva su alto). Que la celda
 * parta línea depende del ancho de la pantalla, nunca de que aparezca el aviso.
 */
export const CELDA_BOTON_PDF_AL_LADO_CLS =
  'ml-auto flex min-h-10 min-w-0 max-w-full items-center justify-end max-sm:min-h-[5.75rem] max-sm:w-full max-sm:items-start sm:min-h-12 sm:w-[29.5rem]';

/**
 * Corte de red de `fetch`: TypeError con el texto del navegador (Chrome «Failed to fetch», Safari «Load failed»,
 * Firefox «NetworkError…»). Un TypeError de programación (`undefined.x`) NO es un corte: no se disfraza.
 */
function esErrorDeRed(e: unknown): boolean {
  return e instanceof TypeError && /failed to fetch|load failed|networkerror/i.test(e.message);
}

/**
 * 403 SIN texto del servidor (p. ej. el middleware de permisos responde `{code, message}`): el texto genérico de los
 * clientes («Revisa los datos…») confunde, así que el botón dice que falta permiso. Un 403 CON `detail`/`title`/`error`
 * (alcance de tenant, familia, compañía) se muestra tal cual: lo redactó el servidor. Vale para `ApiError` (`body`) y
 * `TramitesApiError` (`problem`).
 */
function esSinPermisoSinTexto(e: unknown): boolean {
  if (typeof e !== 'object' || e === null || (e as { status?: unknown }).status !== 403) return false;
  const cuerpo = ((e as { body?: unknown }).body ?? (e as { problem?: unknown }).problem) as Record<string, unknown> | null | undefined;
  const tieneTexto = (v: unknown) => typeof v === 'string' && v.trim() !== '';
  // `error` cuenta solo si es una frase: ICT responde `{"error":"forbidden"}` y un código suelto no es texto para nadie.
  const esFrase = (v: unknown) => tieneTexto(v) && /\s/.test((v as string).trim());
  return !(cuerpo && (tieneTexto(cuerpo.detail) || tieneTexto(cuerpo.title) || esFrase(cuerpo.error)));
}

export function BotonDescargarPdf({
  onDescargar,
  etiqueta = 'Descargar PDF',
  ariaLabel,
  objeto = 'del tracking',
  aviso = 'debajo',
  nota,
  discreto = false,
}: {
  /** Acción secundaria compacta (contorno, sin relleno oscuro) para cabeceras de bloque. Por defecto, el botón oscuro de siempre. */
  discreto?: boolean;
  /** Pide el PDF y dispara la descarga; puede devolver el nombre del archivo para el aviso de éxito. */
  onDescargar: () => Promise<string | void>;
  etiqueta?: string;
  ariaLabel?: string;
  /** Qué se descarga, para los textos de estado y error: «del tracking», «de la trazabilidad», «del historial»… */
  objeto?: string;
  /**
   * Dónde va el aviso: `debajo` del botón (por defecto, como en Trámites) o a su `izquierda`, en la misma fila, para
   * meter el botón en una fila que ya existe sin alargarla (historial por placa). Al lado mide como mucho 18rem: quien lo
   * usa reserva ese ancho en la celda (botón + 18rem) para que el aviso no la ensanche. En móvil, sin ancho al lado, va debajo.
   */
  aviso?: 'debajo' | 'izquierda';
  /**
   * Texto discreto en el sitio del aviso mientras no hay otro (reposo): ocupa el hueco ya reservado, así que aparecer o
   * irse no mueve nada. Lo tapan «Generando…», el éxito y el error.
   */
  nota?: string;
}) {
  const [estado, setEstado] = useState<'idle' | 'generando' | 'ok' | 'error'>('idle');
  const [mensaje, setMensaje] = useState<string | null>(null);
  const vivo = useRef(true);
  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);

  // Mientras genera, la espera es la del kit (`cargando` de @flit/ui/Button: gris, girador, aria-disabled sin soltar el
  // foco y clic ignorado). Esta guarda cubre además el instante antes de que el estado se pinte (doble clic rápido).
  const enCurso = useRef(false);
  const descargar = async () => {
    if (enCurso.current) return;
    enCurso.current = true;
    setEstado('generando');
    setMensaje(null);
    try {
      const nombre = await onDescargar();
      if (!vivo.current) return;
      setMensaje(typeof nombre === 'string' && nombre ? `Descarga iniciada: ${nombre}` : 'Descarga iniciada.');
      setEstado('ok');
    } catch (e: unknown) {
      if (!vivo.current) return;
      // Un corte de red llega como TypeError («Failed to fetch», «Load failed»…): texto técnico en inglés que
      // no se le muestra a nadie. El detail del servidor (H-1/H-2) sí sale tal cual.
      setMensaje(
        esErrorDeRed(e)
          ? `No se pudo generar el PDF ${objeto}: no hay conexión con el servidor.`
          : esSinPermisoSinTexto(e)
            ? 'No tienes permiso para descargar este PDF.'
          : e instanceof Error && e.message
            ? e.message
            : `No se pudo generar el PDF ${objeto}: fallo al armar el archivo.`,
      );
      setEstado('error');
    } finally {
      enCurso.current = false;
    }
  };

  const generando = estado === 'generando';
  const alLado = aviso === 'izquierda';
  return (
    <div
      className={
        alLado
          ? 'ml-auto flex min-w-0 max-w-full flex-row-reverse items-center gap-3 self-stretch max-sm:flex-col max-sm:items-end max-sm:gap-1.5'
          : 'ml-auto flex min-w-0 max-w-full flex-col items-end gap-1.5'
      }
    >
      <Button
        variant={discreto ? 'ghost' : 'navy'}
        size="sm"
        onClick={() => void descargar()}
        cargando={generando}
        aria-label={ariaLabel}
        className={
          discreto
            ? 'shrink-0 rounded-full border border-[color:var(--border)] px-3.5 no-underline'
            : 'shrink-0 rounded-full'
        }
      >
        {/* Con `cargando` el kit pone su girador delante del texto: sin la nube, para no mostrar dos íconos. */}
        {generando ? null : <Icono nombre="nube-bajar" className="h-3.5 w-3.5 shrink-0" />}
        {etiqueta}
      </Button>
      {generando ? (
        <div role="status" aria-live="polite" className={alLado ? 'min-w-0 w-[12rem] max-w-full' : 'w-full min-w-[12rem] max-w-[20rem]'}>
          <p className="text-right text-xs text-muted-foreground">Generando PDF {objeto}…</p>
          <div className="mt-1 h-1 w-full overflow-hidden rounded-full bg-muted">
            <div className="h-full w-1/3 animate-pulse rounded-full bg-flit-brand" />
          </div>
        </div>
      ) : null}
      {estado === 'idle' && nota ? (
        <p className={`${alLado ? 'min-w-0 max-w-[18rem]' : 'max-w-[20rem]'} break-words text-right text-xs text-muted-foreground`} data-testid="nota-pdf">
          {nota}
        </p>
      ) : null}
      {estado === 'ok' && mensaje ? (
        // En móvil, un nombre de archivo muy largo partiría en más líneas de las reservadas: el aviso de éxito se recorta a 3
        // líneas en pantalla; el texto entero sigue en `title` y en la región viva.
        <p
          className={`${alLado ? 'min-w-0 max-w-[18rem]' : 'max-w-[20rem]'} break-words text-right text-xs max-sm:line-clamp-3`}
          style={{ color: 'var(--flit-success-ink)' }}
          role="status"
          aria-live="polite"
          title={mensaje}
        >
          {mensaje}
        </p>
      ) : null}
      {estado === 'error' && mensaje ? (
        <p className={`${alLado ? 'min-w-0 max-w-[18rem]' : 'max-w-[20rem]'} break-words text-right text-xs text-destructive`} role="alert">
          {mensaje}
        </p>
      ) : null}
    </div>
  );
}

/**
 * Feature B (oleada 2) — fila con la celda de tamaño reservado y el botón (aviso al lado) dentro, solo cuando `listo`
 * (datos cargados). La fila existe desde el principio: ni la carga ni el aviso mueven nada. Para pies de modal y filas
 * de acciones.
 */
export function PieBotonPdf({
  listo,
  ...boton
}: { listo: boolean } & Omit<Parameters<typeof BotonDescargarPdf>[0], 'aviso'>) {
  return (
    <div className="flex justify-end">
      <div className={CELDA_BOTON_PDF_AL_LADO_CLS}>{listo ? <BotonDescargarPdf aviso="izquierda" {...boton} /> : null}</div>
    </div>
  );
}
