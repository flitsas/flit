"use client";

import { Fragment, useEffect, useId, useRef, useState, type ReactNode } from "react";
import { AYUDA_CLS, BOTON_SECUNDARIO_CLS, ENLACE_ACCION_CLS } from "@/components/configuracion/estilos";
import { RegionDesplazable } from "@/components/comun/RegionDesplazable";
import { PaginadorLocal, usePaginacionLocal } from "@/components/comun/PaginacionLocal";
import {
  descargarLiquidacionImpuesto,
  mensajeDescargaLiquidacion,
  type VigenciaLiquidacion,
} from "@/lib/reportes/api";
import {
  ACLARACION_ESTADO_CUENTA,
  AYUDA_VALOR_POR_CONFIRMAR,
  documentosPortalDe,
  etiquetaDocumentoPortal,
  FRASE_PDF_NO_DISPONIBLE,
  TEXTO_CONSTANCIA_CONSULTA,
  tieneConstanciaConsulta,
  TITULO_DOCUMENTOS_PORTAL,
  type DocumentoPortalLeido,
  fechaCorta,
  formatearPesos,
  FRASE_AL_DIA_SIN_DOCUMENTO,
  FRASE_VALOR_POR_CONFIRMAR,
  procesosFiscalesDe,
  textoMetaProcesoFiscal,
  valorPorConfirmar,
  type ProcesoFiscalImpuesto,
  type ResultadoImpuestoDetalle,
  type VigenciaImpuestoDetalle,
} from "@/lib/tablero/detalle";
import { iconoComo } from "@flit/ui/iconoComo";
import { CABECERA_TABLA_CLS, CABECERA_TABLA_ESTILO, CELDA_TABLA_CLS, Etiqueta, FILA_TABLA_CLS, TEXTO_SECUNDARIO_CLS, Vacio } from "./comun";

const ICONO_NUBE_BAJAR = iconoComo("nube-bajar");
const TITULO_CLS = "text-sm font-semibold text-flit-primary";
/** Procesos visibles antes de «Ver N más». */
const PROCESOS_VISIBLES = 3;

function textoDescarga(vigencia: VigenciaLiquidacion, descargando: boolean, documento?: DocumentoPortalLeido): string {
  if (vigencia === "paz-y-salvo") return descargando ? "Descargando paz y salvo…" : "Descargar paz y salvo";
  if (vigencia === "constancia") return descargando ? "Descargando constancia de consulta…" : "Descargar constancia de consulta";
  if (documento) {
    const nombre = etiquetaDocumentoPortal(documento).toLowerCase();
    return descargando ? `Descargando ${nombre}…` : `Descargar ${nombre}`;
  }
  return descargando ? `Descargando liquidación ${vigencia}…` : `Descargar liquidación ${vigencia}`;
}

export interface LiquidacionesImpuestoProps {
  diagnosticoId: string;
  vehiculoId: string;
  /** Placa (o VIN) del vehículo: va en el nombre del archivo. */
  identificador: string;
  resultado: ResultadoImpuestoDetalle;
  /** Capacidad `descargarReportes` de la sesión de la compañía; sin ella no hay botones (la API vuelve a exigirla). */
  puedeDescargar: boolean;
}

/**
 * Botón de descarga de una liquidación con su propio estado (cargando y error). Bajo demanda: pide vehículo + año (o
 * «consolidada»), nunca el id del archivo. El error queda bajo el botón y se enlaza con `aria-describedby` solo cuando existe.
 */
function BotonLiquidacion({
  diagnosticoId,
  vehiculoId,
  identificador,
  vigencia,
  documento,
}: {
  diagnosticoId: string;
  vehiculoId: string;
  identificador: string;
  vigencia: VigenciaLiquidacion;
  documento?: DocumentoPortalLeido;
}) {
  const idError = useId();
  const [descargando, setDescargando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const montado = useRef(true);
  useEffect(() => {
    montado.current = true;
    return () => {
      montado.current = false;
    };
  }, []);

  function descargar() {
    if (descargando) return;
    setDescargando(true);
    setError(null);
    descargarLiquidacionImpuesto(diagnosticoId, vehiculoId, vigencia, identificador, documento)
      .catch((e: unknown) => {
        if (montado.current) setError(mensajeDescargaLiquidacion(e));
      })
      .finally(() => {
        if (montado.current) setDescargando(false);
      });
  }

  return (
    <div className="flex flex-col items-start gap-1">
      <button
        type="button"
        onClick={descargar}
        disabled={descargando}
        aria-busy={descargando || undefined}
        aria-describedby={error ? idError : undefined}
        className={BOTON_SECUNDARIO_CLS}
      >
        <ICONO_NUBE_BAJAR className="h-4 w-4" aria-hidden="true" />
        {textoDescarga(vigencia, descargando, documento)}
      </button>
      {error && (
        <p id={idError} role="alert" className="max-w-[16rem] text-xs font-semibold" style={{ color: "var(--badge-danger-fg)" }}>
          {error}
        </p>
      )}
    </div>
  );
}

/** Valor de la vigencia: en pesos, o «Por confirmar» con su ayuda cuando el portal no informó el monto (nunca $ 0). */
function ValorVigencia({ vigencia }: { vigencia: VigenciaImpuestoDetalle }) {
  if (!valorPorConfirmar(vigencia)) return <>{formatearPesos(vigencia.valor)}</>;
  return (
    <span className="flex flex-col gap-0.5">
      <span className="font-semibold">{FRASE_VALOR_POR_CONFIRMAR}</span>
      <span className={AYUDA_CLS}>{AYUDA_VALOR_POR_CONFIRMAR}</span>
    </span>
  );
}

/**
 * Procesos fiscales o de cobro coactivo de una vigencia: descripción y, en tinta secundaria, «Estado · Resolución · Código»
 * (solo lo que exista). Pasados 3, «Ver N más» despliega el resto (`aria-expanded`). Texto del portal: siempre como texto.
 */
function ProcesosFiscales({ anio, procesos }: { anio: number; procesos: ProcesoFiscalImpuesto[] }) {
  const idLista = useId();
  const [abierto, setAbierto] = useState(false);
  const ocultos = procesos.length - PROCESOS_VISIBLES;
  const visibles = abierto || ocultos <= 0 ? procesos : procesos.slice(0, PROCESOS_VISIBLES);
  return (
    <div className="flex flex-col items-start gap-1">
      <ul id={idLista} aria-label={`Procesos fiscales de la vigencia ${anio}`} className="flex flex-col gap-1.5">
        {visibles.map((p, i) => {
          const meta = textoMetaProcesoFiscal(p);
          return (
            <li key={i} className="flex flex-col gap-0.5">
              <span className="font-medium">{p.descripcion?.trim() || "Proceso sin descripción"}</span>
              {meta && <span className={TEXTO_SECUNDARIO_CLS}>{meta}</span>}
            </li>
          );
        })}
      </ul>
      {ocultos > 0 && (
        <button type="button" aria-expanded={abierto} aria-controls={idLista} onClick={() => setAbierto((a) => !a)} className={ENLACE_ACCION_CLS}>
          {abierto ? "Ver menos" : `Ver ${ocultos} más`}
        </button>
      )}
    </div>
  );
}

/** «Número: X · Fecha: dd/mm/aaaa» con solo lo que exista; vacío si ninguno. */
function metaDocumento(documento: DocumentoPortalLeido): string {
  const partes: string[] = [];
  if (documento.numero?.trim()) partes.push(`Número: ${documento.numero.trim()}`);
  if (documento.fecha) partes.push(`Fecha: ${fechaCorta(documento.fecha)}`);
  return partes.join(" · ");
}

/**
 * «Documentos del portal» (contrato 1.13.0, hoy Bolívar): una fila por documento con su etiqueta, número y fecha si vienen, y
 * «Descargar <documento>» con el permiso (pide `documento-<n>`, nunca el id). Sin archivo: «PDF no disponible». El estado de
 * cuenta aclara que no es paz y salvo. Texto del portal: siempre como texto.
 */
function DocumentosPortal({ documentos, boton }: { documentos: DocumentoPortalLeido[]; boton: (vigencia: VigenciaLiquidacion, documento?: DocumentoPortalLeido) => ReactNode }) {
  const idTitulo = useId();
  return (
    <section aria-labelledby={idTitulo} className="flex flex-col gap-2">
      <h4 id={idTitulo} className={TITULO_CLS}>
        {TITULO_DOCUMENTOS_PORTAL}
      </h4>
      <ul className="flex flex-col gap-2">
        {documentos.map((d) => {
          const meta = metaDocumento(d);
          return (
            <li key={d.posicion} className="flex flex-wrap items-start justify-between gap-2 text-sm">
              <span className="flex flex-col gap-0.5">
                <span className="font-medium">{etiquetaDocumentoPortal(d)}</span>
                {meta && <span className={TEXTO_SECUNDARIO_CLS}>{meta}</span>}
                {d.tipo === "ESTADO_CUENTA" && <span className={AYUDA_CLS}>{ACLARACION_ESTADO_CUENTA}</span>}
              </span>
              {d.tiene_archivo ? boton(`documento-${d.posicion}`, d) : <span className={AYUDA_CLS}>{FRASE_PDF_NO_DISPONIBLE}</span>}
            </li>
          );
        })}
      </ul>
    </section>
  );
}

/**
 * «Liquidaciones del impuesto» (ola impuesto-fuente-real, diseno.md §5.2): tabla «Vigencias pendientes» (año, valor,
 * vencimiento y referencia de pago) y, con el permiso de descarga, «Descargar liquidación <año>» por vigencia con archivo y
 * «Descargar liquidación consolidada» si la fuente la dejó. Vacío: sin vigencias pendientes lo dice.
 */
export function LiquidacionesImpuesto({ diagnosticoId, vehiculoId, identificador, resultado, puedeDescargar }: LiquidacionesImpuestoProps) {
  const idTitulo = useId();
  const pendientes = (resultado.vigencias ?? []).filter((v) => !v.pagada);
  const alDia = resultado.tiene_deuda === false;
  const tienePazYSalvo = resultado.tiene_paz_y_salvo === true;
  // HU #14807: las vigencias pendientes se paginan en el cliente.
  const paginacion = usePaginacionLocal(pendientes, "diagnostico.detalle.vigencias");
  const conBotones = puedeDescargar && pendientes.some((v) => v.tiene_liquidacion);
  const columnas = ["Año", "Valor", "Vencimiento", "Referencia de pago", ...(conBotones ? ["Liquidación"] : [])];
  const boton = (vigencia: VigenciaLiquidacion, documento?: DocumentoPortalLeido) => (
    <BotonLiquidacion diagnosticoId={diagnosticoId} vehiculoId={vehiculoId} identificador={identificador} vigencia={vigencia} documento={documento} />
  );
  const documentos = documentosPortalDe(resultado);
  const conConstancia = tieneConstanciaConsulta(resultado);

  return (
    <section aria-labelledby={idTitulo} className="flex flex-col gap-3">
      <h3 id={idTitulo} className={TITULO_CLS}>
        Liquidaciones del impuesto
      </h3>
      {pendientes.length === 0 ? (
        alDia && tienePazYSalvo ? null : (
          <Vacio>{alDia ? FRASE_AL_DIA_SIN_DOCUMENTO : "No hay vigencias pendientes de pago."}</Vacio>
        )
      ) : (
        <>
          <RegionDesplazable nombre="Vigencias pendientes">
            <table aria-label="Vigencias pendientes" className="w-full text-sm">
              <thead className={CABECERA_TABLA_CLS} style={CABECERA_TABLA_ESTILO}>
                <tr>
                  {columnas.map((c) => (
                    <th key={c} scope="col" className={CELDA_TABLA_CLS}>
                      {c}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {paginacion.visibles.map((v) => {
                  const procesos = procesosFiscalesDe(v);
                  return (
                    <Fragment key={v.anio}>
                      <tr className={FILA_TABLA_CLS}>
                        <td className={CELDA_TABLA_CLS}>
                          <span className="flex flex-col items-start gap-1">
                            {v.anio}
                            {procesos.length > 0 && <Etiqueta tono="danger">Proceso fiscal</Etiqueta>}
                          </span>
                        </td>
                        <td className={CELDA_TABLA_CLS}>
                          <ValorVigencia vigencia={v} />
                        </td>
                        <td className={CELDA_TABLA_CLS}>{fechaCorta(v.fecha_vencimiento ?? null)}</td>
                        <td className={`${CELDA_TABLA_CLS} break-all`}>{v.referencia_pago || "—"}</td>
                        {conBotones && <td className={CELDA_TABLA_CLS}>{v.tiene_liquidacion ? boton(v.anio) : <span className={AYUDA_CLS}>Sin archivo</span>}</td>}
                      </tr>
                      {procesos.length > 0 && (
                        <tr>
                          <td colSpan={columnas.length} className={`${CELDA_TABLA_CLS} pt-0 break-words`}>
                            <ProcesosFiscales anio={v.anio} procesos={procesos} />
                          </td>
                        </tr>
                      )}
                    </Fragment>
                  );
                })}
              </tbody>
            </table>
          </RegionDesplazable>
          <PaginadorLocal paginacion={paginacion} nombre="Vigencias pendientes" />
        </>
      )}
      {puedeDescargar && tienePazYSalvo && boton("paz-y-salvo")}
      {puedeDescargar && resultado.tiene_liquidacion_consolidada === true && boton("consolidada")}
      {conConstancia && (
        <div className="flex flex-col items-start gap-1">
          <p className="text-sm font-medium">{TEXTO_CONSTANCIA_CONSULTA}</p>
          {puedeDescargar && boton("constancia")}
        </div>
      )}
      {documentos.length > 0 && <DocumentosPortal documentos={documentos} boton={(v, d) => (puedeDescargar ? boton(v, d) : null)} />}
    </section>
  );
}
