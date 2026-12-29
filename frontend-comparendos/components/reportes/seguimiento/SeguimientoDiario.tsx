"use client";

import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { InlineAlert } from "@flit/ui";
import { Cargador } from "@flit/ui/Loader";
import { METRICAS_GRID_CLS, TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { Encabezado } from "@/components/Pantalla";
import { apiFetch } from "@/lib/api";
import { diaColombia } from "@/lib/format/date";
import { useCarga } from "@/lib/useCarga";
import { FiltrosSeguimiento, type FiltrosDeSeguimiento } from "./FiltrosSeguimiento";
import { MensajeDelDia } from "./MensajeDelDia";
import { TablaConsultas, TablaDescuentos, TablaMovimientos } from "./Tablas";
import { aCampoFechaHora, pieActivos, pieConsultas, pieDescuentos, pieMovimientos } from "./textos";
import type { Seguimiento } from "./tipos";

const n = (x: number) => x.toLocaleString("es-CO");
// Parámetros propios: el «desde» de las otras pestañas es un día suelto y aquí lleva hora. Solo se comparte la empresa.
const DESDE = "corteDesde";
const HASTA = "corteHasta";

/**
 * Pestaña «Seguimiento diario» (épica #15278, solo SuperAdmin): cómo salieron las consultas de una empresa, qué comparendos entraron y
 * salieron, qué descuentos vencen y el mensaje del día listo para copiar.
 */
export function SeguimientoDiario() {
  const params = useSearchParams();
  const router = useRouter();
  const ruta = usePathname();
  const filtros: FiltrosDeSeguimiento = { empresa: params.get("empresa"), desde: params.get(DESDE), hasta: params.get(HASTA) };
  const clave = JSON.stringify(filtros);
  const datos = useCarga(filtros.empresa ? `seguimiento:${clave}` : null, (signal) => apiFetch<Seguimiento>("/admin/reportes/seguimiento", { signal, query: { ...filtros } }));
  const s = filtros.empresa && datos.estado === "ready" ? datos.datos : null;

  function aplicar(f: FiltrosDeSeguimiento) {
    if (JSON.stringify(f) === clave) return datos.recargar();
    const q = new URLSearchParams(params.toString());
    for (const [k, v] of [["empresa", f.empresa], [DESDE, f.desde], [HASTA, f.hasta]] as const) {
      if (v) q.set(k, v);
      else q.delete(k);
    }
    router.replace(`${ruta}?${q.toString()}`, { scroll: false });
  }

  const desdeVigente = s ? aCampoFechaHora(s.periodo.desde) : (filtros.desde ?? "");
  const hoy = s && !s.periodo.hastaAhora ? (filtros.hasta ?? diaColombia()) : diaColombia();
  const volver = `${ruta}?${params.toString()}`;
  const conProblemas = !!s && (s.consultas.sinFallas < s.consultas.corrieron || s.consultas.noCorrieron > 0);

  return (
    <section className="flex flex-col gap-6">
      <Encabezado titulo="Seguimiento diario" ilustracion="reportes" descripcion="Cómo salieron las consultas, qué comparendos entraron y salieron, y qué descuentos están por vencer." />
      {/* La dirección manda: con otra empresa u otro periodo, los campos vuelven a leerla. */}
      <FiltrosSeguimiento key={clave} valor={filtros} desdeVigente={desdeVigente} onAplicar={aplicar} />

      {!filtros.empresa && (
        <InlineAlert tone="info" compact>
          Elige una empresa para ver su seguimiento.
        </InlineAlert>
      )}
      {filtros.empresa && datos.estado === "loading" && <Cargador />}
      {filtros.empresa && datos.estado === "error" && (
        <InlineAlert tone="error" title="No se pudo cargar el seguimiento">
          {datos.error}{" "}
          <button type="button" className="font-semibold underline" onClick={datos.recargar}>
            Reintentar
          </button>
        </InlineAlert>
      )}

      {s && (
        <>
          <MensajeDelDia mensaje={s.mensaje} empresa={s.empresa} />
          <div className={METRICAS_GRID_CLS} data-testid="seguimiento-cifras">
            <TarjetaMetrica
              etiqueta="Consultas sin fallas"
              cifra={`${n(s.consultas.sinFallas)} de ${n(s.consultas.corrieron)}`}
              colorCifra={conProblemas ? "var(--badge-danger-fg)" : undefined}
              pie={pieConsultas(s.consultas)}
            />
            <TarjetaMetrica etiqueta="Activos" cifra={n(s.activos)} pie={pieActivos(s)} />
            <TarjetaMetrica etiqueta="Entraron" cifra={n(s.entraron.length)} pie={pieMovimientos(s.entraron)} />
            <TarjetaMetrica etiqueta="Salieron" cifra={n(s.salieron.length)} pie={pieMovimientos(s.salieron)} />
            <TarjetaMetrica etiqueta="Descuentos por vencer" cifra={n(s.descuentos.length)} pie={pieDescuentos(s.descuentos, hoy)} />
          </div>
          {s.enRevision > 0 && (
            <InlineAlert tone="warning" compact>
              {s.enRevision === 1
                ? "1 comparendo dejó de aparecer y está en revisión. Sigue activo hasta que se confirme."
                : `${n(s.enRevision)} comparendos dejaron de aparecer al mismo tiempo y están en revisión. Siguen activos hasta que se confirme.`}
            </InlineAlert>
          )}
          <TablaConsultas filas={s.rondas} />
          {/* Con filas, dos tablas de cuatro columnas solo caben lado a lado en pantallas grandes. */}
          <div className={`grid grid-cols-1 gap-6 ${s.entraron.length + s.salieron.length === 0 ? "md:grid-cols-2" : "2xl:grid-cols-2"}`}>
            <TablaMovimientos tipo="entraron" filas={s.entraron} volver={volver} />
            <TablaMovimientos tipo="salieron" filas={s.salieron} volver={volver} />
          </div>
          <TablaDescuentos filas={s.descuentos} hoy={hoy} volver={volver} />
        </>
      )}
    </section>
  );
}
