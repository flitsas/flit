"use client";

import { Fragment, useState, type ReactNode } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { EnlaceFlotas } from "@flit/shell/EnlaceFlotas";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import {
  AYUDA_CLS,
  BOTON_REINTENTAR_CLS,
  CABECERA_TABLA_CLS,
  CABECERA_TABLA_ESTILO,
  CELDA_TABLA_CLS,
  CONTENEDOR_TABLA_CLS,
  ENLACE_ACCION_CLS,
  FILA_TABLA_CLS,
  TARJETA_CLS,
  TEXTO_SECUNDARIO_CLS,
} from "@/components/comun/estilos";
import { CapaError } from "@/components/liquidaciones/CapaError";
import { Marca } from "@/components/liquidaciones/ChipEstado";
import { ListaRecibos } from "@/components/liquidaciones/ListaRecibos";
import { ProcesosFiscales, hayProcesoFiscal, vacioTotal } from "@/components/liquidaciones/ProcesosFiscales";
import { Monto } from "@/components/liquidaciones/TablaVigencias";
import { VisorRunt } from "@/components/liquidaciones/VisorRunt";
import { ApiError } from "@/lib/api";
import { useBanderas } from "@/lib/banderas";
import { hrefConEmpresa, useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";
import { listarEjecucionesHasta, liquidarAhora } from "@/lib/flota/api";
import {
  DISPAROS,
  ORIGENES_CONTACTO,
  TEXTO_CAMBIO_PROPIETARIO,
  chipSenal,
  marcaEjecucion,
  resumenSenales,
  TEXTOS_VIGENCIA,
  textoOmision,
  textoResultado,
} from "@/lib/flota/textos";
import type { Ejecucion, PaginaEjecuciones, Senal } from "@/lib/flota/tipos";
import { useCargaConSondeo } from "@/lib/liquidaciones/api";
import { ERRORES_LIQUIDACIONES, itemEnCurso } from "@/lib/liquidaciones/estados";
import { formatoFecha, formatoFechaDia } from "@/lib/liquidaciones/formato";

export const TAMANO_PAGINA_EJECUCIONES = 20;
export const TEXTO_PLACA_AJENA = "No encontramos esta placa en tu compañía";

interface Props {
  placa: string;
  /** impuestos.liquidaciones.crear: «Liquidar ahora» / «Verificar pago» (B7). */
  puedeLiquidar: boolean;
  /** Quien ya ve al propietario en el detalle (impuestos.liquidaciones.ver, D14): «Ver respuesta RUNT completa». */
  puedeVerPropietario: boolean;
  /** impuestos.recibos.descargar. */
  puedeDescargar: boolean;
  /** El código, el status y la frase del portal solo se ofrecen a este rol. */
  esSuperAdmin?: boolean;
}

const CELDA = CELDA_TABLA_CLS;
const COLUMNAS_VIGENCIA = ["Vigencia", "Avalúo", "Impuesto", "Sanción", "Intereses", "Descuentos", "Total", "Fecha límite del recibo", "Alertas"] as const;

/**
 * B6/B7/B13/C8: detalle de la placa (D9). Cabecera con la placa, el departamento, el resumen de señales (B13) y «Liquidar
 * ahora», que se rotula «Verificar pago» si la última ejecución quedó con deuda (D10.1). Un acordeón por ejecución, de la
 * más reciente a la más antigua, con su fecha, disparo, marca (Exitosa, Fallida, En curso, Omitida) y total; solo el más
 * reciente abre expandido, o el de `?ejecucion=` (drill-down de Auditoría, F10). Entre dos ejecuciones con cambio de
 * propietario va la franja «Cambió el propietario», sin datos del propietario. Se sondea mientras alguna está en curso.
 * Cuatro estados: cargando, error con Reintentar (404 = placa de otra compañía), vacío y lleno; «Ver más» pagina de a 20.
 */
export function DetallePlaca({ placa, puedeLiquidar, puedeVerPropietario, puedeDescargar, esSuperAdmin = false }: Props) {
  const { empresa } = useEmpresaSeleccionada();
  const { visorRunt } = useBanderas();
  const enfocada = useSearchParams().get("ejecucion");
  const [paginas, setPaginas] = useState(1);
  const [vuelta, setVuelta] = useState(0);
  const [aviso, setAviso] = useState<{ tono: "success" | "error"; texto: string } | null>(null);
  const [enviando, setEnviando] = useState(false);
  const [runt, setRunt] = useState<Ejecucion | null>(null);

  const { carga, reintentar } = useCargaConSondeo<PaginaEjecuciones>(
    [placa, empresa ?? "", paginas, vuelta].join("|"),
    (signal) => listarEjecucionesHasta(placa, TAMANO_PAGINA_EJECUCIONES * paginas, { empresa, signal }),
    (p) => p.items.some((e) => itemEnCurso(e.estado)),
  );

  async function liquidar() {
    setEnviando(true);
    setAviso(null);
    try {
      await liquidarAhora(placa, { empresa });
      setAviso({ tono: "success", texto: "Liquidación iniciada" });
      setVuelta((n) => n + 1);
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se pudo iniciar la liquidación. Intenta de nuevo.", ERRORES_LIQUIDACIONES) });
    } finally {
      setEnviando(false);
    }
  }

  const miga = [{ etiqueta: "Liquidaciones", href: hrefConEmpresa("/liquidaciones", empresa) }, { etiqueta: placa }];

  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando la placa…" />;
  if (carga.tipo === "error") {
    const ajena = carga.error instanceof ApiError && carga.error.status === 404;
    return (
      <>
        <CabeceraModulo titulo={placa} icono="placa" miga={miga} />
        {ajena ? (
          <EstadoVacio nivelTitulo={2} titulo={TEXTO_PLACA_AJENA} mensaje="Revisa la placa o elige otra compañía." />
        ) : (
          <InlineAlert
            tone="error"
            title="No se pudo cargar la placa"
            action={
              <button type="button" onClick={reintentar} className={BOTON_REINTENTAR_CLS}>
                Reintentar
              </button>
            }
          >
            {mensajeErrorFijo(carga.error, "Revisa tu conexión e intenta de nuevo.")}
          </InlineAlert>
        )}
      </>
    );
  }

  const { items, total } = carga.dato;
  const ultima = items[0] ?? null;
  const conDeuda = ultima?.estado === "EXITOSO" && ultima.resultadoStatus === "con_deuda";
  const ultimaExitosa = items.find((e) => e.estado === "EXITOSO");
  const resumen = ultimaExitosa ? resumenSenales(ultimaExitosa.vigencias.flatMap((v) => v.senales ?? [])) : null;
  const departamento = carga.dato.departamento?.nombre ?? ultima?.departamento?.nombre ?? null;
  // F10: ?ejecucion= trae el ejecucionId estable o el ítem que cerró la vigencia (ObligacionAuditoria.cierreItemId); el
  // ejecucionId exacto manda sobre el ítem, que pueden compartir varias ejecuciones (reprocesos).
  const enfoque = enfocada ? (items.find((e) => e.id === enfocada) ?? items.find((e) => e.itemId === enfocada)) : undefined;
  const abiertaPorDefecto = enfoque?.id ?? ultima?.id ?? null;

  const accion = (
    <>
      <EnlaceFlotas placa={placa} className={ENLACE_ACCION_CLS} />
      {puedeLiquidar && ultima ? (
        <Button size="sm" onClick={() => void liquidar()} cargando={enviando}>
          {conDeuda ? "Verificar pago" : "Liquidar ahora"}
        </Button>
      ) : null}
    </>
  );

  return (
    <div className="flex flex-col gap-4">
      <CabeceraModulo
        titulo={<span className="uppercase tracking-[0.08em]">{placa}</span>}
        icono="placa"
        miga={miga}
        descripcion={
          <span className="flex flex-col gap-1">
            <span>{[departamento, ultima ? `Última ejecución: ${formatoFecha(ultima.iniciadoEn)}` : null].filter(Boolean).join(" · ")}</span>
            {resumen ? <span className="font-semibold text-[var(--badge-danger-fg)]">{resumen}</span> : null}
          </span>
        }
        acciones={accion}
      />
      <div role="status" aria-live="polite" aria-atomic="true">
        {aviso ? (
          <InlineAlert tone={aviso.tono} vivo={false}>
            {aviso.texto}
          </InlineAlert>
        ) : null}
      </div>
      {items.length === 0 ? (
        <EstadoVacio nivelTitulo={2} titulo="Esta placa aún no tiene ejecuciones" mensaje="Cuando se liquide, cada ejecución aparecerá aquí." />
      ) : (
        <section aria-label="Ejecuciones de la placa" className="flex flex-col gap-2">
          {items.map((e, i) => (
            <Fragment key={e.id}>
              {i > 0 && items[i - 1].cambioPropietario ? <FranjaCambioPropietario /> : null}
              <AcordeonEjecucion
                ejecucion={e}
                abierta={e.id === abiertaPorDefecto}
                empresa={empresa}
                puedeDescargar={puedeDescargar}
                esSuperAdmin={esSuperAdmin}
                verRunt={visorRunt && puedeVerPropietario && e.tieneRunt ? () => setRunt(e) : null}
              />
            </Fragment>
          ))}
          {items.length < total ? (
            <div className="flex justify-center">
              <Button variant="secondary" size="sm" onClick={() => setPaginas((n) => n + 1)}>
                Ver más
              </Button>
            </div>
          ) : null}
        </section>
      )}
      {runt ? <VisorRunt abierto onCerrar={() => setRunt(null)} liquidacionId={runt.liquidacion.id} itemId={runt.itemId} empresa={empresa} /> : null}
    </div>
  );
}

function FranjaCambioPropietario() {
  return (
    <p role="note" className="rounded-[9px] border border-[var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-3 py-2 text-xs font-semibold text-[var(--badge-warning-fg)]">
      {TEXTO_CAMBIO_PROPIETARIO}
    </p>
  );
}

function AcordeonEjecucion({
  ejecucion: e,
  abierta,
  empresa,
  puedeDescargar,
  esSuperAdmin,
  verRunt,
}: {
  ejecucion: Ejecucion;
  abierta: boolean;
  empresa: string | null;
  puedeDescargar: boolean;
  esSuperAdmin: boolean;
  verRunt: (() => void) | null;
}) {
  const marca = marcaEjecucion(e);
  const resultado = e.estado === "EXITOSO" ? textoResultado(e.resultadoStatus, e.statusMotivo) : null;
  const titulo = (
    <span className="flex w-full flex-wrap items-center gap-2">
      <span className="sr-only">Ejecución del </span>
      <time dateTime={e.iniciadoEn} className="tabular-nums">
        {formatoFecha(e.iniciadoEn)}
      </time>
      <Marca tono="tinta">{DISPAROS[e.disparo] ?? e.disparo}</Marca>
      <Marca tono={marca.tono}>{marca.texto}</Marca>
      <span className="ml-auto flex items-center gap-2 text-right text-sm">
        {resultado ? (
          <Marca tono={e.resultadoStatus === "con_deuda" ? "warning" : e.resultadoStatus === "paz_y_salvo" ? "success" : "neutral"}>
            {resultado}
          </Marca>
        ) : null}
        <Monto valor={e.total} />
      </span>
    </span>
  );
  const detalleTecnico = [e.errorDetalle, e.errorMensaje].map((t) => t?.trim()).find(Boolean) ?? null;
  const hayTecnico = Boolean(e.errorCodigo || e.errorHttpStatus || detalleTecnico);
  const omision = textoOmision(e);
  return (
    <TarjetaPlegable titulo={titulo} abiertaInicial={abierta} nivelTitulo={3}>
      <div className="flex flex-col gap-3">
        {marca.aviso ? (
          <InlineAlert tone="warning" vivo={false}>
            {marca.aviso}
          </InlineAlert>
        ) : null}
        {omision ? <p className="text-sm">{omision}</p> : null}
        {marca.texto === "Fallida" ? (
          <div className="text-sm">
            <CapaError fuente={e} />
          </div>
        ) : null}
        {marca.texto === "Fallida" && !esSuperAdmin ? (
          <p className="text-sm text-muted-foreground">Ver detalle técnico no está para este rol. El código y la frase del portal quedan ocultos.</p>
        ) : null}
        {marca.texto === "Fallida" && esSuperAdmin && hayTecnico ? (
          <details className="text-xs">
            <summary className={ENLACE_ACCION_CLS}>Ver detalle técnico</summary>
            <p className="mt-1 break-all text-muted-foreground">{[e.errorCodigo, e.errorHttpStatus, detalleTecnico].filter((v) => v !== null && v !== undefined && v !== "").join(" · ")}</p>
          </details>
        ) : null}
        {e.vigencias.length > 0 ? <TablaVigenciasEjecucion ejecucion={e} /> : null}
        {e.estado === "EXITOSO" || e.recibos.length > 0 ? (
          <div className={`${TARJETA_CLS} px-4 pb-4`}>
            <h4 className="mb-2 text-sm font-semibold text-flit-primary">Recibos</h4>
            <ListaRecibos
              liquidacionId={e.liquidacion.id}
              itemId={e.itemId}
              recibos={e.recibos}
              empresa={empresa}
              puedeDescargar={puedeDescargar}
              estado={e.estado}
              resultadoStatus={e.resultadoStatus}
              nivelTituloDocumentos={5}
            />
          </div>
        ) : null}
        <ul className={`${TEXTO_SECUNDARIO_CLS} flex flex-col gap-1`}>
          {e.ultimoPago && (e.ultimoPago.monto !== null || e.ultimoPago.fecha) ? (
            <li>
              Último pago informado por el portal: vigencia {e.ultimoPago.vigencia ?? "sin dato"}, {formatoFechaDia(e.ultimoPago.fecha)}, <Monto valor={e.ultimoPago.monto} className="inline" />
            </li>
          ) : null}
          {e.origenDireccion ? <li>{`Dirección: ${origen(e.origenDireccion, e.contactoNombre)}`}</li> : null}
          {e.origenCorreo ? <li>{`Correo: ${origen(e.origenCorreo, e.contactoNombre)}`}</li> : null}
          {e.origenTelefono ? <li>{`Teléfono: ${origen(e.origenTelefono, e.contactoNombre)}`}</li> : null}
          {e.iniciadoPor ? <li>{`Ejecutada por ${e.iniciadoPor}`}</li> : null}
        </ul>
        <div className="flex flex-wrap items-center gap-3">
          {verRunt ? (
            <Button variant="secondary" size="sm" onClick={verRunt}>
              Ver respuesta RUNT completa
            </Button>
          ) : null}
          <Link
            href={hrefConEmpresa(`/liquidaciones/${encodeURIComponent(e.liquidacion.id)}/items/${encodeURIComponent(e.itemId)}`, empresa)}
            className={ENLACE_ACCION_CLS}
          >
            Ver la ejecución en su liquidación
          </Link>
        </div>
      </div>
    </TarjetaPlegable>
  );
}

function origen(codigo: string, contacto: string | null | undefined): string {
  const base = ORIGENES_CONTACTO[codigo] ?? "Sin dato";
  return codigo === "CONFIGURACION" && contacto ? `${base} (${contacto})` : base;
}

function Senales({ senales }: { senales: readonly Senal[] }): ReactNode {
  const chips = senales.map(chipSenal).filter((c): c is NonNullable<typeof c> => c !== null);
  if (chips.length === 0) return <span className={AYUDA_CLS}>—</span>;
  return (
    <span className="flex flex-col items-start gap-1">
      {chips.map((c) => (
        <Marca key={c.texto} tono={c.tono}>
          {c.texto}
        </Marca>
      ))}
    </span>
  );
}

function TablaVigenciasEjecucion({ ejecucion: e }: { ejecucion: Ejecucion }) {
  // 1.6.0: «Proceso fiscal» si alguna vigencia trae procesos fiscales o el motivo del portal; sin total, «Por confirmar» si no se liquida o tiene procesos.
  const conMotivo = hayProcesoFiscal(e.vigencias);
  const columnas = conMotivo ? [...COLUMNAS_VIGENCIA, TEXTOS_VIGENCIA.procesoFiscal] : COLUMNAS_VIGENCIA;
  return (
    <div className={CONTENEDOR_TABLA_CLS}>
      <table aria-label={`Vigencias de la ejecución del ${formatoFecha(e.iniciadoEn)}`} className="w-full min-w-[960px] border-collapse text-sm">
        <thead>
          <tr>
            {columnas.map((t, i) => (
              <th key={t} scope="col" className={`${CABECERA_TABLA_CLS} ${i > 0 && i < 7 ? "text-right" : ""}`} style={CABECERA_TABLA_ESTILO}>
                {t}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {e.vigencias.map((v) => (
            <tr key={v.periodo} className={FILA_TABLA_CLS}>
              <th scope="row" className={`${CELDA} text-left font-semibold`}>
                {v.periodo}
              </th>
              <td className={`${CELDA} text-right`}>
                <Monto valor={v.avaluo} />
              </td>
              <td className={`${CELDA} text-right`}>
                <Monto valor={v.impuesto} />
              </td>
              <td className={`${CELDA} text-right`}>
                <Monto valor={v.sancion} />
              </td>
              <td className={`${CELDA} text-right`}>
                <Monto valor={v.intereses} />
              </td>
              <td className={`${CELDA} text-right`}>
                <Monto valor={v.descuentos} />
              </td>
              <td className={`${CELDA} text-right font-semibold`}>
                <Monto valor={v.totalAPagar} vacio={vacioTotal(v)} />
              </td>
              <td className={CELDA}>{v.vencimiento ? <time dateTime={v.vencimiento}>{formatoFechaDia(v.vencimiento)}</time> : <Monto valor={null} />}</td>
              <td className={CELDA}>
                <Senales senales={v.senales ?? []} />
              </td>
              {conMotivo ? (
                <td className={CELDA}>
                  <ProcesosFiscales vigencia={v} />
                </td>
              ) : null}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
