'use client';

import {
  useCallback,
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type FormEvent,
  type RefObject,
} from 'react';
import { Button } from '@flit/ui/Button';
import { DataTable, type DataTableColumn } from '@flit/ui/DataTable';
import { Icono } from '@flit/ui/Icono';
import { InlineAlert } from '@flit/ui/InlineAlert';
import { ListaDefinicion, type ItemDefinicion } from '@flit/ui/ListaDefinicion';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from '@flit/ui/StatusBadge';
import { FOCO_VISIBLE_CLS, SIN_MOVER_FOCO } from '@/components/admin/montos-anuales/foco';
import { CampoPesos } from '@/components/admin/transit-offices/tarifario/CampoPesos';
import { ACCION_CLS, BLOQUEADO_CLS, desplazarAlAviso } from '@/components/cotizacion/CotizacionTramite';
import { Bloque, SECUNDARIO_CLS } from '@/components/cotizacion/piezas';
import { conSigno } from '@/components/cotizacion/cotizacion-textos';
import { claveCotizacion } from '@/components/cotizacion/useCotizacionTramite';
import { empresaDeLaPeticion } from '@/lib/api/empresa-activa';
import type { ReconciliationHistoryDto, ReconciliationItemDto } from '@/lib/api/tramites-conciliacion';
import { formatCOP } from '@/lib/format/currency';
import { formatFechaHora } from '@/lib/format/date';
import { errorDeFormato, fraseDiferencia, leerFactura, SOLO_APROBADO, textoBloqueo } from './conciliacion-textos';
import { SeccionCargando, SeccionError, TarjetaDetalle } from './primitivos';
import { useConciliacion, vigenteDe, type Foco } from './useConciliacion';

const TITULO = 'Conciliación con el organismo';
const VISIBLES = 5;
/** El servidor no entrega más. */
const MAXIMO = 100;

export interface TramiteDetalleConciliacionProps {
  instanceId: string;
  /** Empresa del trámite, cuando no es la de la sesión. */
  tenantId?: string;
  /** Estado del detalle, más reciente que el de la fila. */
  estado: string | null;
  readOnly: boolean;
  /** La cotización debe volver a leerse. Debe ser estable. */
  onCambio: () => void;
}

function Diferencia({ valor }: { valor: number }) {
  return (
    <>
      <span className="flex items-center gap-1.5 whitespace-nowrap font-semibold tabular-nums">
        <Icono nombre="intercambio" className="shrink-0" />
        {conSigno(valor)}
      </span>
      <span className="block">{fraseDiferencia(valor)}</span>
    </>
  );
}

function Comparacion({
  vigente,
  cotizadoCop,
  tituloRef,
}: {
  vigente: ReconciliationItemDto | null;
  cotizadoCop: number | null;
  tituloRef: RefObject<HTMLHeadingElement | null>;
}) {
  const factura: ItemDefinicion[] = vigente
    ? [{ termino: 'Factura del organismo', valor: formatCOP(vigente.invoiceAmountCop) }]
    : [];
  return (
    <Bloque titulo="Comparación vigente" nivel={5} tituloRef={tituloRef}>
      {!vigente && (
        <>
          <p>Aún no se ha registrado la factura del organismo.</p>
          {cotizadoCop !== null && <p>{`Valor cotizado del organismo: ${formatCOP(cotizadoCop)}`}</p>}
        </>
      )}
      {vigente?.isComparable && (
        <ListaDefinicion
          className="md:grid-cols-3"
          items={[
            ...factura,
            { termino: 'Valor cotizado del organismo', valor: formatCOP(vigente.quotedOrganismAmountCop) },
            { termino: 'Diferencia', valor: <Diferencia valor={vigente.differenceCop} /> },
          ]}
        />
      )}
      {vigente && !vigente.isComparable && (
        <>
          <ListaDefinicion items={factura} />
          <p>La última conciliación corresponde a una cotización anterior.</p>
        </>
      )}
      <p className={SECUNDARIO_CLS}>La conciliación cubre lo que cobra el organismo, no el total.</p>
    </Bloque>
  );
}

/** Pregunta dentro de la tarjeta: un segundo diálogo compartiría Escape con el del detalle y cerraría los dos. */
function Confirmacion({
  factura,
  onConfirmar,
  onCancelar,
}: {
  factura: number;
  onConfirmar: () => void;
  onCancelar: () => void;
}) {
  const id = useId();
  const raiz = useRef<HTMLDivElement>(null);
  const pregunta = useRef<HTMLParagraphElement>(null);
  const cancelar = useRef(onCancelar);
  useEffect(() => {
    cancelar.current = onCancelar;
  }, [onCancelar]);

  useEffect(() => {
    pregunta.current?.focus();
    // En captura: se atiende antes que el Escape del detalle, aunque el foco haya salido de la pregunta.
    const alPulsar = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      const otroDialogo = e.target instanceof Element ? e.target.closest('[role="dialog"]') : null;
      if (otroDialogo && !otroDialogo.contains(raiz.current)) return;
      e.stopPropagation();
      cancelar.current();
    };
    document.addEventListener('keydown', alPulsar, true);
    return () => document.removeEventListener('keydown', alPulsar, true);
  }, []);

  return (
    <div ref={raiz} role="group" aria-labelledby={id} className="flex flex-col gap-2">
      <p id={id} ref={pregunta} tabIndex={-1} className={`rounded-[4px] ${FOCO_VISIBLE_CLS}`}>
        {`¿Registrar ${formatCOP(factura)} como la nueva factura? La conciliación anterior quedará en el historial.`}
      </p>
      <div className="flex flex-wrap gap-2">
        <Button size="sm" className={ACCION_CLS} onClick={onConfirmar}>
          Registrar y reemplazar
        </Button>
        <Button size="sm" variant="secondary" className={ACCION_CLS} onClick={onCancelar}>
          Cancelar
        </Button>
      </div>
    </div>
  );
}

function Formulario({
  texto,
  error,
  hayVigente,
  ocupado,
  bloqueado,
  campoRef,
  onEscribir,
  onError,
  onRegistrar,
}: {
  texto: string;
  error: { mensaje: string; anunciar: boolean; n: number } | null;
  hayVigente: boolean;
  ocupado: boolean;
  bloqueado: boolean;
  campoRef: RefObject<HTMLInputElement | null>;
  onEscribir: (texto: string) => void;
  onError: (mensaje: string, anunciar: boolean) => void;
  onRegistrar: () => void;
}) {
  const id = useId();
  const boton = useRef<HTMLDivElement>(null);
  const [porConfirmar, setPorConfirmar] = useState<number | null>(null);
  /** La confirmación se cerró: el botón que la abrió vuelve a existir y recupera el foco. */
  const volver = useRef(false);
  useEffect(() => {
    if (porConfirmar !== null || !volver.current) return;
    volver.current = false;
    boton.current?.querySelector('button')?.focus();
  }, [porConfirmar]);
  const cerrar = () => {
    volver.current = true;
    setPorConfirmar(null);
  };

  function enviar(e: FormEvent) {
    e.preventDefault();
    if (ocupado || bloqueado || porConfirmar !== null) return;
    const leido = leerFactura(texto);
    if (leido.tipo === 'error') {
      // Si el foco llega al campo, su descripción ya se lee; si estaba ahí, hay que anunciarla.
      onError(leido.mensaje, document.activeElement === campoRef.current);
      campoRef.current?.focus();
      return;
    }
    if (hayVigente) setPorConfirmar(leido.valor);
    else onRegistrar();
  }

  return (
    <form noValidate onSubmit={enviar} className="flex flex-col gap-3">
      <div className="flex flex-col gap-3 md:flex-row md:items-start">
        <div className="relative w-full md:max-w-[320px]">
          <CampoPesos
            id={id}
            etiqueta="Valor de la factura del organismo"
            ayuda="Pesos enteros, sin centavos."
            valor={texto}
            onChange={onEscribir}
            onError={(mensaje) => {
              const corto = errorDeFormato(mensaje);
              // Salir del campo con el error que ya se ve no lo repite.
              if (corto !== error?.mensaje) onError(corto, true);
            }}
            error={error?.mensaje}
            anunciarError={false}
            obligatorio
            soloLectura={ocupado || bloqueado || porConfirmar !== null}
            campoRef={campoRef}
          />
          {/* Nodo nuevo en cada envío: el mismo error se vuelve a anunciar. */}
          {error?.anunciar && (
            <p key={error.n} role="alert" className="sr-only">
              {error.mensaje}
            </p>
          )}
        </div>
        {porConfirmar === null && (
          // En la misma línea del campo, debajo de la altura de su etiqueta.
          <div ref={boton} className="flex flex-col md:pt-6">
            <Button
              type="submit"
              size="sm"
              className={`${ACCION_CLS} ${BLOQUEADO_CLS}`}
              cargando={ocupado}
              aria-disabled={bloqueado || undefined}
              onMouseDown={SIN_MOVER_FOCO}
            >
              {ocupado ? 'Registrando…' : 'Registrar factura'}
            </Button>
          </div>
        )}
      </div>
      {porConfirmar !== null && (
        <Confirmacion
          factura={porConfirmar}
          onCancelar={cerrar}
          onConfirmar={() => {
            onRegistrar();
            cerrar();
          }}
        />
      )}
    </form>
  );
}

// Por debajo de 1024 px cada fila es una tarjeta: Estado hace de título y le sigue Factura.
const TITULO_MOVIL_CLS =
  'max-lg:order-1 max-lg:mb-1 max-lg:py-2.5! max-lg:shadow-[inset_0_-1px_0_var(--di-divider)]';
const PRIMERA_COMO_LAS_DEMAS_CLS =
  'max-lg:mb-0! max-lg:py-[5px]! max-lg:text-[0.8125rem]! max-lg:font-normal! max-lg:shadow-none!';
const RESTO_CLS = 'max-lg:order-3';

const COLUMNAS: DataTableColumn<ReconciliationItemDto>[] = [
  {
    key: 'fecha',
    header: 'Fecha',
    cellClassName: `${RESTO_CLS} ${PRIMERA_COMO_LAS_DEMAS_CLS}`,
    render: (c) => formatFechaHora(c.reconciledAt),
  },
  {
    key: 'factura',
    header: 'Factura',
    align: 'right',
    cellClassName: 'tabular-nums max-lg:order-2',
    render: (c) => formatCOP(c.invoiceAmountCop),
  },
  {
    key: 'cotizado',
    header: 'Cotizado',
    align: 'right',
    cellClassName: `tabular-nums ${RESTO_CLS}`,
    render: (c) => formatCOP(c.quotedOrganismAmountCop),
  },
  {
    key: 'diferencia',
    header: 'Diferencia',
    align: 'right',
    cellClassName: `whitespace-nowrap tabular-nums ${RESTO_CLS}`,
    render: (c) => conSigno(c.differenceCop),
  },
  {
    key: 'autor',
    header: 'Registrada por',
    cellClassName: `[overflow-wrap:anywhere] ${RESTO_CLS}`,
    render: (c) => c.reconciledByName ?? 'Sin dato',
  },
  {
    key: 'estado',
    header: 'Estado',
    cellClassName: TITULO_MOVIL_CLS,
    render: (c) => (
      <span className="inline-flex flex-col gap-1 max-lg:items-end">
        {/* No es StatusBadge: su role="status" haría de cada fila una región viva. */}
        <span {...etiquetaKit(c.isCurrent ? 'info' : 'neutral')}>
          <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
          {c.isCurrent ? 'Vigente' : 'Anterior'}
        </span>
        {!c.isComparable && <span className={SECUNDARIO_CLS}>De otra cotización</span>}
      </span>
    ),
  },
];

function Historial({ items }: { items: ReconciliationItemDto[] }) {
  const [todas, setTodas] = useState(false);
  const titulo = `Historial de conciliaciones (${items.length})`;
  return (
    <Bloque titulo={titulo} nivel={5}>
      {/* `relative`: el encabezado solo para lectores no se escapa y ensancha el modal. */}
      <div className="relative min-w-0 [&_tbody_tr]:max-lg:flex [&_tbody_tr]:max-lg:flex-col">
        <DataTable
          columns={COLUMNAS}
          rows={todas ? items : items.slice(0, VISIBLES)}
          getRowKey={(c) => c.id}
          ariaLabel="Historial de conciliaciones"
          tarjeta={false}
        />
      </div>
      {items.length >= MAXIMO && <p className={SECUNDARIO_CLS}>Se muestran las 100 más recientes.</p>}
      {items.length > VISIBLES && (
        <Button size="sm" variant="ghost" className={ACCION_CLS} aria-expanded={todas} onClick={() => setTodas(!todas)}>
          {todas ? 'Ver menos' : `Ver todas (${items.length})`}
        </Button>
      )}
    </Bloque>
  );
}

function Conciliacion({ instanceId, tenantId, estado, readOnly, onCambio }: TramiteDetalleConciliacionProps) {
  const raiz = useRef<HTMLDivElement>(null);
  const titulo = useRef<HTMLHeadingElement>(null);
  const zonaAviso = useRef<HTMLDivElement>(null);
  const campo = useRef<HTMLInputElement>(null);
  const mirarFoco = useCallback((): Foco => {
    const activo = document.activeElement;
    return {
      dentro: raiz.current?.contains(activo) ?? false,
      perdido: activo === null || activo === document.body,
      enCampo: activo !== null && activo === campo.current,
      enAviso: zonaAviso.current?.contains(activo) ?? false,
    };
  }, []);
  const { vista, escribir, marcarError, registrar, comprobarDeNuevo, reintentarLectura } = useConciliacion({
    instanceId,
    tenantId,
    estado,
    mirarFoco,
    onCambio,
  });
  const { historial, errorLectura, aviso, espera, exito, foco } = vista;

  useEffect(() => {
    if (aviso && zonaAviso.current) desplazarAlAviso(zonaAviso.current);
  }, [aviso]);
  // Antes de pintar: el foco no pasa por `body`.
  useLayoutEffect(() => {
    if (!foco) return;
    const destino = { titulo, aviso: zonaAviso, campo }[foco.destino].current;
    (destino ?? raiz.current)?.focus();
  }, [foco]);

  // El servidor puede saber antes que la pantalla que el trámite dejó de estar aprobado.
  const aprobado = estado === 'aprobado' && historial?.blockedReason !== SOLO_APROBADO;
  const items = historial?.items ?? [];
  if (!aprobado && items.length === 0 && !errorLectura && !aviso && !vista.pedida) return null;

  const vigente = vigenteDe(historial);
  const conCampo = aprobado && !readOnly && !vista.retirado && Boolean(historial?.canReconcile && historial.quote);
  const motivo = historial ? motivoSinCampo(historial, aprobado) : null;

  return (
    <TarjetaDetalle titulo={TITULO} className="h-auto!">
      <div
        ref={raiz}
        tabIndex={-1}
        role="group"
        aria-label={TITULO}
        className="flex min-w-0 flex-col gap-4 text-sm text-[color:var(--di-text-primary)] focus:outline-none"
      >
        {errorLectura && (
          <SeccionError
            mensaje={errorLectura.mensaje}
            contexto="la conciliación"
            sinReintento={!errorLectura.reintentar}
            onReintentar={() => {
              // El botón desaparece.
              raiz.current?.focus();
              reintentarLectura();
            }}
          />
        )}
        {!historial && !errorLectura && <SeccionCargando etiqueta="Cargando la conciliación" />}
        {/* Si el error quitó el campo, su aviso ya dice por qué. */}
        {motivo && !(aviso && vista.retirado) && <p>{motivo}</p>}
        {historial && (vigente || !motivo) && (
          <Comparacion vigente={vigente} cotizadoCop={historial.quote?.organismAmountCop ?? null} tituloRef={titulo} />
        )}
        {(conCampo || aviso) && (
          <Bloque titulo="Registro de factura" nivel={5}>
            {conCampo && (
              <Formulario
                texto={vista.texto}
                error={vista.errorCampo}
                hayVigente={vigente !== null}
                ocupado={espera !== null}
                bloqueado={vista.sinComprobar !== null}
                campoRef={campo}
                onEscribir={escribir}
                onError={marcarError}
                onRegistrar={registrar}
              />
            )}
            <div ref={zonaAviso} tabIndex={-1} className={`rounded-[9px] empty:hidden ${FOCO_VISIBLE_CLS}`}>
              {aviso && (
                <InlineAlert key={aviso.n} tone="error" vivo={aviso.anunciar}>
                  <p>{aviso.mensaje}</p>
                  {vista.sinComprobar && (
                    <Button
                      size="sm"
                      variant="secondary"
                      className={`mt-2 ${ACCION_CLS}`}
                      cargando={vista.comprobando}
                      onClick={comprobarDeNuevo}
                    >
                      Comprobar de nuevo
                    </Button>
                  )}
                </InlineAlert>
              )}
            </div>
          </Bloque>
        )}
        {/* Siempre montada: una región que aparece junto con su texto puede no anunciarse. */}
        <div role="status" aria-atomic="true" className={espera?.larga || exito ? undefined : 'sr-only'}>
          {espera?.larga && <p>Sigue en proceso.</p>}
          {exito && <p>Factura registrada.</p>}
        </div>
        {items.length > 0 && !vista.prohibido && <Historial items={items} />}
      </div>
    </TarjetaDetalle>
  );
}

/** Texto que ocupa el lugar del campo; `null` si el servidor deja registrar. */
function motivoSinCampo(historial: ReconciliationHistoryDto, aprobado: boolean): string | null {
  if (!aprobado) return textoBloqueo(SOLO_APROBADO);
  return historial.canReconcile ? null : textoBloqueo(historial.blockedReason);
}

/**
 * Conciliación de la factura del organismo contra el rubro cotizado (HU #15313). Quien la monta decide quién la ve: la
 * ruta es solo de Super Admin. No cambia el total ni la venta.
 */
export function TramiteDetalleConciliacion(props: TramiteDetalleConciliacionProps) {
  const tenantId = empresaDeLaPeticion(props.tenantId);
  return <Conciliacion {...props} tenantId={tenantId} key={claveCotizacion(props.instanceId, tenantId)} />;
}
