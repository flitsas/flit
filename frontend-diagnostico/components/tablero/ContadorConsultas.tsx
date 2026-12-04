"use client";

import { useId, useState } from "react";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { EstimadoConsultas } from "@/components/carga/EstimadoConsultas";
import { AYUDA_CLS, BOTON_REINTENTAR_CLS } from "@/components/configuracion/estilos";
import type { AvanceCeldas, ConteoCeldas } from "@/lib/tablero/api";

interface ContadorConsultasProps {
  avance: AvanceCeldas | null;
  /** El sondeo del avance falló de forma repetida: se conserva el último conteo. */
  errorLectura: boolean;
  onReintentar: () => void;
  /** En la columna de 22 rem del tablero el estimado queda debajo, no al lado. */
  compacto?: boolean;
}

const plural = (n: number, uno: string, varios: string) => `${n} ${n === 1 ? uno : varios}`;

/** «{realizadas} de {total} consultas realizadas · faltan {faltantes}»; terminado, «{total} de {total} … · {error} con error». */
export function textoPrincipal(celdas: ConteoCeldas, terminado: boolean): string {
  const consultas = celdas.total === 1 ? "consulta realizada" : "consultas realizadas";
  if (terminado) {
    const base = `${celdas.total} de ${celdas.total} ${consultas}`;
    return celdas.error > 0 ? `${base} · ${celdas.error} con error` : base;
  }
  const faltan = celdas.faltantes === 1 ? "falta 1" : `faltan ${celdas.faltantes}`;
  return `${celdas.realizadas} de ${celdas.total} ${consultas} · ${faltan}`;
}

/** Tramo de 10 % del avance: el texto vivo solo cambia al cruzar un tramo o al terminar (no se anuncia cada sondeo). */
function tramo(celdas: ConteoCeldas): number {
  return celdas.total === 0 ? 0 : Math.floor((celdas.realizadas * 10) / celdas.total);
}

/**
 * Contador de consultas del diagnóstico (HU #14806, F#14800), debajo del estado global del tablero: realizadas de total,
 * faltantes, la barra del kit y el desglose por estado. Al terminar, chip «Completado» o «Completado con errores» (el texto
 * lo dice, no solo el color). Con errorLectura conserva el último conteo y avisa con «Reintentar». Si el lote se lanzó con
 * estimado ANTES_DE_LANZAR, el estimado sigue a la vista al lado con <EstimadoConsultas> (AC2). Sin conteo (lote CREADO)
 * no hay contador; si hay estimado, solo el estimado. Si las lecturas fallan antes del primer conteo, alerta de error con
 * «Reintentar».
 */
export function ContadorConsultas({ avance, errorLectura, onReintentar, compacto = false }: ContadorConsultasProps) {
  const tituloId = useId();
  const celdas = avance?.celdas ?? null;
  const terminado = avance?.terminado ?? false;
  const principal = celdas ? textoPrincipal(celdas, terminado) : "";

  // Texto anunciado: se reemplaza solo al cambiar de estado o de tramo de 10 %; el visible se actualiza siempre.
  const clave = celdas ? `${avance?.estado}|${terminado ? "fin" : tramo(celdas)}` : "";
  const [anuncio, setAnuncio] = useState({ clave, texto: principal });
  if (anuncio.clave !== clave) setAnuncio({ clave, texto: principal });

  const estimado = avance?.estimado;
  const hayEstimado = (estimado?.length ?? 0) > 0;
  // Sin conteo previo que conservar (las primeras lecturas fallaron), el error se ve igual: si no, el contador no pintaría nada.
  const errorSinConteo = errorLectura && !celdas;
  if (!celdas && !hayEstimado && !errorSinConteo) return null;

  const conError = celdas != null && celdas.error > 0;
  const chip = terminado ? (conError ? "Completado con errores" : "Completado") : null;

  return (
    <div className={`grid gap-4${celdas && hayEstimado && !compacto ? " sm:grid-cols-2" : ""}`}>
      {celdas && (
        <section aria-labelledby={tituloId} className="flex flex-col gap-2">
          <h3 id={tituloId} className="text-sm font-semibold text-flit-primary">
            Consultas del diagnóstico
          </h3>
          <div className="flex flex-wrap items-center gap-3">
            {chip && (
              <span role="status" aria-label={`Consultas: ${chip}`} {...etiquetaKit(conError ? "warning" : "success")}>
                <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                {chip}
              </span>
            )}
            <p className="text-sm font-medium text-flit-primary">{principal}</p>
          </div>
          <p className="sr-only" aria-live="polite" aria-atomic="true">
            {anuncio.texto}
          </p>
          <BarraProgreso
            etiqueta="Consultas realizadas"
            valor={terminado ? celdas.total : celdas.realizadas}
            maximo={celdas.total}
            textoValor={principal}
          />
          <p className={AYUDA_CLS}>
            {plural(celdas.completadas, "completada", "completadas")} ·{" "}
            <span className={conError ? "font-semibold text-flit-primary" : undefined}>{celdas.error} con error</span> ·{" "}
            {plural(celdas.na, "no aplica", "no aplican")}
            {!terminado && ` · ${celdas.en_curso} en curso · ${plural(celdas.pendientes, "pendiente", "pendientes")}`}
          </p>
          {errorLectura && (
            <InlineAlert
              tone="warning"
              title="Se detuvo la actualización del contador"
              action={
                <button type="button" onClick={onReintentar} className={BOTON_REINTENTAR_CLS}>
                  Reintentar
                </button>
              }
            >
              No se pudo leer el avance de las consultas. Lo que ves es la última lectura.
            </InlineAlert>
          )}
        </section>
      )}
      {errorSinConteo && (
        <InlineAlert
          tone="error"
          title="No se pudo leer el contador de consultas"
          action={
            <button type="button" onClick={onReintentar} className={BOTON_REINTENTAR_CLS}>
              Reintentar
            </button>
          }
        >
          No se pudo leer el avance de las consultas. Vuelve a intentarlo.
        </InlineAlert>
      )}
      <EstimadoConsultas estimado={estimado} />
    </div>
  );
}
