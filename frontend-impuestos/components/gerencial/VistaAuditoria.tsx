"use client";

import { useId, useState, type ReactNode } from "react";
import Link from "next/link";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { VehicleLoader } from "@flit/ui/Loader";
import { Pagination } from "@flit/ui/Pagination";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge, type StatusBadgeTone } from "@flit/ui/StatusBadge";
import { CAMPO_CLS, CELDA_TABLA_CLS, ETIQUETA_CLS, FILA_TABLA_CLS, FOCO_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { SECCION_CLS, TITULO_SECCION_CLS } from "@/components/estadisticas/Figura";
import { BotonesExportar } from "@/components/reportes/BotonesExportar";
import { ApiError } from "@/lib/api";
import { hrefConEmpresa } from "@/lib/empresaSeleccionada";
import { formatoFechaHora, formatoMonto, MONTO_SIN_DATO } from "@/lib/estadisticas/formato";
import { obtenerAuditoria, urlExportarAuditoria } from "@/lib/flota/api";
import { formatoCantidad } from "@/lib/flota/formatoGerencial";
import type { FilaAuditoria } from "@/lib/flota/tipos";
import { descargarArchivo, mensajeExportacion } from "@/lib/reportes/api";
import { ETIQUETA_ESTADO_OBLIGACION, ETIQUETA_FUENTE_PAGO, TEXTO_TOPE_PDF_FLOTA, type FormatoExportacion } from "@/lib/reportes/catalogo";
import { ANTIGUEDADES, ENERGIAS, ESTADOS_PAGO, Fallo, SERVICIOS, Tabla, etiqueta, monto, useCarga, useRetrasado, type VistaProps } from "./comun";
import { HistoriaVista, textoCorte } from "./Narrativa";

const REGLAS_CIERRE: Readonly<Record<string, string>> = {
  PAZ_Y_SALVO: "Paz y salvo",
  DESAPARECE_CON_DEUDA: "Desapareció con deuda de otras vigencias",
  SIN_OBLIGACION: "Sin obligación",
  PRESCRIPCION_PROBABLE: "Prescripción probable",
  TRASLADO: "Traslado",
  PAGO_MANUAL: "Pago registrado a mano",
  PAGO_PORTAL: "Pago informado por el portal",
};

const TONO_ESTADO: Readonly<Record<string, StatusBadgeTone>> = {
  PAGADA: "success",
  PAGADA_CON_DESCUENTO: "success",
  PAGADA_CON_MORA: "danger",
  ABIERTA: "warning",
  PENDIENTE: "warning",
  PENDIENTE_EN_VENTANA: "warning",
  NO_LIQUIDABLE: "danger",
  DEUDA_SIN_CUANTIFICAR: "danger",
};

/** Espera del buscador instantáneo antes de pedir al servidor. */
const ESPERA_BUSQUEDA_MS = 300;
const TAMANO_INICIAL = 20;

function Diferencia({ f }: { f: FilaAuditoria }) {
  if (typeof f.diferencia !== "number") return <span className="text-[color:var(--di-text-tertiary)]">{MONTO_SIN_DATO}</span>;
  if (f.tipoDiferencia === "AHORRO") return <span className="font-bold text-[color:var(--kit-azul-texto)]">{`Ahorro ${formatoMonto(Math.abs(f.diferencia))}`}</span>;
  if (f.tipoDiferencia === "MORA") return <span className="font-bold text-[color:var(--badge-danger-fg)]">{`Mora +${formatoMonto(Math.abs(f.diferencia))}`}</span>;
  return <span className="tabular-nums text-[color:var(--di-text-secondary)]">{formatoMonto(f.diferencia)}</span>;
}

const edad = (v: string | null | undefined) => (v ? (etiqueta(ANTIGUEDADES, v) === v ? `${v} años` : etiqueta(ANTIGUEDADES, v)) : MONTO_SIN_DATO);

/**
 * Vista 4 · Auditoría por placa (F10, D-2, D-3, D-9, D-14): listado completo paginado al entrar, buscador instantáneo
 * (placa, departamento o servicio), impuesto pleno frente a pagado real con la diferencia coloreada (ahorro o mora),
 * estado con StatusBadge y enlace al detalle de la placa con la ejecución que la cerró. La exportación está siempre a
 * la vista y usa los mismos filtros y la búsqueda (Excel o .zip por encima de 50.000 filas, D15; PDF hasta 1.000).
 */
export function VistaAuditoria({ filtros, empresa, puedeExportar }: VistaProps & { puedeExportar: boolean }) {
  const id = useId();
  const [texto, setTexto] = useState("");
  const q = useRetrasado(texto.trim(), ESPERA_BUSQUEDA_MS);
  const claveFiltro = JSON.stringify([filtros, empresa, q]);
  const [paginacion, setPaginacion] = useState({ clave: claveFiltro, page: 1, pageSize: TAMANO_INICIAL });
  const page = paginacion.clave === claveFiltro ? paginacion.page : 1;
  const pageSize = paginacion.pageSize;
  const [carga, recargar] = useCarga(JSON.stringify([claveFiltro, page, pageSize]), (signal) => obtenerAuditoria(filtros, q, page, pageSize, { empresa, signal }));
  const [ultimoTotal, setUltimoTotal] = useState<number | null>(null);
  if (carga.tipo === "listo" && carga.dato.total !== ultimoTotal) setUltimoTotal(carga.dato.total);
  const [enVuelo, setEnVuelo] = useState<Record<FormatoExportacion, boolean>>({ excel: false, pdf: false });
  const [errorExportar, setErrorExportar] = useState<string | null>(null);

  function exportar(formato: FormatoExportacion) {
    setErrorExportar(null);
    setEnVuelo((e) => ({ ...e, [formato]: true }));
    descargarArchivo(urlExportarAuditoria(formato, filtros, q, empresa), `auditoria-gerencial.${formato === "excel" ? "xlsx" : "pdf"}`)
      .catch((e: unknown) => setErrorExportar(mensajeExportacion(e, formato)))
      .finally(() => setEnVuelo((e) => ({ ...e, [formato]: false })));
  }

  let cuerpo: ReactNode;
  if (carga.tipo === "cargando") cuerpo = <VehicleLoader label="Cargando obligaciones…" />;
  else if (carga.tipo === "error")
    cuerpo = carga.error instanceof ApiError && carga.error.status === 404 ? <EstadoVacio nivelTitulo={4} titulo="Sin resultados" /> : <Fallo error={carga.error} onReintentar={recargar} />;
  else if (carga.dato.items.length === 0) cuerpo = <EstadoVacio nivelTitulo={4} titulo="Sin resultados" mensaje="Prueba con otra placa, departamento o servicio, o limpia los filtros." />;
  else
    cuerpo = (
      <>
        <Tabla
          titulo="Detalle auditable de obligaciones"
          columnas={["Placa", "Departamento", "Servicio · energía", "Edad", "Avalúo", "Impuesto pleno", "Pagado real", "Diferencia", "Estado", "Trazabilidad"]}
          derecha={["Avalúo", "Impuesto pleno", "Pagado real", "Diferencia"]}
          minimo="min-w-[1080px]"
        >
          {carga.dato.items.map((f) => (
            <tr key={f.obligacionId} className={FILA_TABLA_CLS}>
              <td className={CELDA_TABLA_CLS}>
                <Placa placa={f.placa} />
              </td>
              <td className={CELDA_TABLA_CLS}>{f.departamento ?? MONTO_SIN_DATO}</td>
              <td className={CELDA_TABLA_CLS}>
                <strong>{etiqueta(SERVICIOS, f.servicio) ?? MONTO_SIN_DATO}</strong>
                <span className={TEXTO_SECUNDARIO_CLS}>{` · ${etiqueta(ENERGIAS, f.energia) ?? MONTO_SIN_DATO}`}</span>
              </td>
              <td className={CELDA_TABLA_CLS}>{edad(f.antiguedad)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(f.avaluo)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(f.impuestoPleno)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right font-semibold`}>{monto(f.valorPagado)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>
                <Diferencia f={f} />
              </td>
              <td className={CELDA_TABLA_CLS}>
                <StatusBadge
                  tone={TONO_ESTADO[f.estado] ?? "neutral"}
                  label={ETIQUETA_ESTADO_OBLIGACION[f.estado] ?? etiqueta(ESTADOS_PAGO, f.estado) ?? "Sin clasificar"}
                />
              </td>
              <td className={CELDA_TABLA_CLS}>
                <span className="flex flex-col gap-0.5">
                  <Link
                    href={hrefConEmpresa(
                      `/liquidaciones/placas/${encodeURIComponent(f.placa)}${f.ejecucionCierreId ? `?ejecucion=${encodeURIComponent(f.ejecucionCierreId)}` : ""}`,
                      empresa,
                    )}
                    aria-label={`Ver detalle de ${f.placa}, vigencia ${f.vigencia}`}
                    className={`font-semibold text-[var(--flit-brand-ink)] underline underline-offset-2 ${FOCO_CLS}`}
                  >
                    Ver detalle
                  </Link>
                  <span className={TEXTO_SECUNDARIO_CLS}>{`Vigencia ${f.vigencia}${f.fuentePago ? ` · ${ETIQUETA_FUENTE_PAGO[f.fuentePago]}` : ""}`}</span>
                  {f.reglaCierre ? (
                    <>
                      <span className={TEXTO_SECUNDARIO_CLS}>{REGLAS_CIERRE[f.reglaCierre] ?? "Sin clasificar"}</span>
                      <span className={TEXTO_SECUNDARIO_CLS}>{f.ejecucionesCierre.map((e) => formatoFechaHora(e.fecha)).join(" → ")}</span>
                    </>
                  ) : null}
                </span>
              </td>
            </tr>
          ))}
        </Tabla>
        <Pagination
          page={page}
          pageSize={pageSize}
          totalCount={carga.dato.total}
          onPageChange={(p) => setPaginacion({ clave: claveFiltro, page: p, pageSize })}
          onPageSizeChange={(s) => setPaginacion({ clave: claveFiltro, page: 1, pageSize: s })}
          ariaLabel="Paginación de la auditoría"
          noun="obligaciones"
        />
      </>
    );

  return (
    <div className="flex flex-col gap-4">
      <HistoriaVista
        numero={4}
        contexto="Trazabilidad e historial de auditoría"
        corte={carga.tipo === "listo" ? [textoCorte(carga.dato.fechaCorte, null), `${formatoCantidad(carga.dato.total)} obligaciones en el filtro`].filter(Boolean).join(" · ") : undefined}
        titulo="Liquidación inicial vs pago real: control placa por placa"
      >
        Los portales departamentales solo muestran el estado del día (si ya se pagó, solo dicen <strong>«Paz y salvo»</strong>). Esta tabla conserva el{" "}
        <strong>impuesto pleno liquidado al inicio</strong> junto al <strong>valor realmente pagado</strong>, para verificar cuánto se ahorró o cuánto se pagó de más en cada
        vehículo. Abre <strong>«Ver detalle»</strong> en una fila para ver sus ejecuciones.
      </HistoriaVista>

      <section aria-label="Detalle auditable de obligaciones" className={SECCION_CLS}>
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div className="flex flex-col gap-0.5">
            <h3 className={TITULO_SECCION_CLS}>{`Detalle auditable de obligaciones (vigencia ${filtros.anio})`}</h3>
            <p aria-live="polite" aria-atomic="true" className={TEXTO_SECUNDARIO_CLS}>
              {carga.tipo === "listo" ? `Mostrando ${formatoCantidad(carga.dato.items.length)} de ${formatoCantidad(carga.dato.total)} obligaciones` : " "}
            </p>
          </div>
          <div className="flex flex-wrap items-end gap-3">
            <div className="flex flex-col gap-1">
              <label htmlFor={`${id}-buscar`} className={ETIQUETA_CLS}>
                Buscar por placa, departamento o servicio
              </label>
              <input id={`${id}-buscar`} type="search" maxLength={60} value={texto} onChange={(e) => setTexto(e.target.value)} className={`${CAMPO_CLS} w-72`} />
            </div>
            {puedeExportar ? (
              <BotonesExportar
                total={ultimoTotal}
                cargando={ultimoTotal === null}
                avisoId={`${id}-aviso`}
                enVuelo={enVuelo}
                error={errorExportar}
                onExportar={exportar}
                topes={{ excel: null, pdf: 1000 }}
                textoTope={{ pdf: TEXTO_TOPE_PDF_FLOTA }}
              />
            ) : null}
          </div>
        </div>
        <p id={`${id}-aviso`} className="sr-only">
          Cada descarga queda registrada con tu usuario.
        </p>
        {cuerpo}
      </section>
    </div>
  );
}
