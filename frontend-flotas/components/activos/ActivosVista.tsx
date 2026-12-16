"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { cargarIndicadores, type Indicadores } from "@/lib/contratos/api";
import { pesos } from "./utiles";
import { cargarDatosActivos, cargarResumenActivos, listarActivos, type ActivoFila, type ListadoActivos, type ResumenActivos } from "@/lib/activos/api";
import { ESTADOS_ACTIVO, ESTADO_ACTIVO_TEXTO } from "@/lib/activos/catalogos";
import { activosDeTabla } from "@/lib/activos/lectura";
import { CargaArchivoModal } from "./CargaArchivoModal";
import { BadgeNivel, CAMPO } from "./utiles";

const TAMANO = 50;

/** Activos: riesgo de cada vehículo para la empresa propietaria, con filtros por nivel y estado y carga de datos del activo. */
export function ActivosVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const router = useRouter();
  const [resumen, setResumen] = useState<ResumenActivos | null>(null);
  const [resultado, setResultado] = useState<{ clave: string; listado?: ListadoActivos; error?: boolean } | null>(null);
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [nivel, setNivel] = useState("");
  const [estado, setEstado] = useState("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [carga, setCarga] = useState(false);
  const [ind, setInd] = useState<Indicadores | null>(null);
  useEffect(() => { void cargarIndicadores().then(setInd).catch(() => undefined); }, []);

  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);

  const clave = JSON.stringify([busqueda, nivel, estado, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    Promise.all([cargarResumenActivos(), listarActivos({ q: busqueda, nivel, estado, pagina, tamano: TAMANO }, control.signal)])
      .then(([r, l]) => { setResumen(r); setResultado({ clave, listado: l }); })
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, busqueda, nivel, estado, pagina]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const listado = resultado?.listado ?? null;
  const status: UiStatus = resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const columnas: DataTableColumn<ActivoFila>[] = [
    { key: "placa", header: "Placa", render: (a) => <Placa placa={a.placa} /> },
    { key: "vehiculo", header: "Vehículo", render: (a) => [a.marca, a.linea].filter(Boolean).join(" ") || "—" },
    { key: "estado", header: "Estado", render: (a) => ESTADO_ACTIVO_TEXTO[a.estado] },
    { key: "riesgo", header: "Riesgo", render: (a) => <BadgeNivel nivel={a.nivel} /> },
    { key: "motivos", header: "Por qué", render: (a) => (a.motivos.length ? a.motivos.map((m) => m.texto).join(" · ") : "—") },
  ];
  const filtrarNivel = (n: string) => (s: boolean) => { setNivel(s ? n : ""); setPagina(1); };

  return (
    <>
      <CabeceraModulo
        titulo="Activos"
        descripcion="El riesgo de cada vehículo para la empresa propietaria: documentos, siniestros y su situación en el inventario."
        acciones={
          <div className="flex flex-wrap gap-2">
            <Button variant="ghost" onClick={() => router.push("/activos/siniestros")}>Siniestros</Button>
            <Button variant="ghost" onClick={() => router.push("/activos/mantenimientos")}>Mantenimientos</Button>
            {puedeGestionar && <Button onClick={() => setCarga(true)}>Cargar datos del activo</Button>}
          </div>
        }
      />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Vehículos" cifra={resumen?.total ?? "—"} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Riesgo alto" cifra={resumen?.alto ?? "—"} colorCifra="var(--kit-rojo)" activa={nivel === "alto"} onAlternar={filtrarNivel("alto")} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Riesgo medio" cifra={resumen?.medio ?? "—"} activa={nivel === "medio"} onAlternar={filtrarNivel("medio")} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Sin alertas" cifra={resumen?.bajo ?? "—"} activa={nivel === "bajo"} onAlternar={filtrarNivel("bajo")} pendiente={!resumen} />
      </div>
      {ind && (
        <section aria-label="Indicadores de gerencia" className={METRICAS_GRID_CLS}>
          <TarjetaMetrica etiqueta="Exposición por comparendos" cifra={pesos(ind.exposicion.valor)} pie={`${ind.exposicion.vehiculos} de ${ind.exposicion.base} vehículos`} />
          <TarjetaMetrica etiqueta="Por cobrar al cliente" cifra={pesos(ind.recobro.porCobrar)} pie={`Cobrado ${pesos(ind.recobro.cobrado)} · Recuperado ${pesos(ind.recobro.recuperado)}`} />
          <TarjetaMetrica etiqueta="Siniestros (12 meses)" cifra={ind.siniestralidad.siniestros} pie={`${ind.siniestralidad.base} vehículos en inventario`} />
          <TarjetaMetrica etiqueta="Con documentos vencidos" cifra={ind.documentos.vencidos} pie={`de ${ind.documentos.base} vehículos`} />
          <TarjetaMetrica etiqueta="Sin control del inventario" cifra={ind.sinControl.vehiculos} pie="Por conciliar o por aclarar" />
          <TarjetaMetrica etiqueta="Contratos en causal" cifra={ind.contratosEnCausal} pie={`de ${ind.contratos} contratos`} />
        </section>
      )}
      <div className="flex flex-wrap items-center gap-3">
        <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Buscar placa" aria-label="Buscar placa" className={`${CAMPO} !w-60`} />
        <select value={estado} onChange={(e) => { setEstado(e.target.value); setPagina(1); }} aria-label="Filtrar por estado" className={`${CAMPO} !w-auto`}>
          <option value="">Todos los estados</option>
          {ESTADOS_ACTIVO.map((v) => <option key={v} value={v}>{ESTADO_ACTIVO_TEXTO[v]}</option>)}
        </select>
      </div>
      <DataTable
        ariaLabel="Activos de la flota" columns={columnas} rows={listado?.filas ?? []} getRowKey={(a) => a.id}
        onRowClick={(a) => router.push(`/activos/vehiculo/${a.placa}`)}
        status={status} emptyMessage={nivel || estado || busqueda ? "Ningún vehículo coincide con el filtro." : "Aún no hay vehículos. Agrégalos en Flota."}
        errorMessage="No se pudieron cargar los activos." onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />
      <CargaArchivoModal
        open={carga} onClose={() => setCarga(false)} onHecho={recargar}
        titulo="Cargar datos del activo"
        descripcion="Sube un CSV con la placa y, si los tienes, marca, línea, VIN, fecha de entrega, valor y kilometraje. Un dato vacío no borra el que ya estaba."
        leer={(t) => {
          const r = activosDeTabla(t);
          const avisos: string[] = [];
          if (!r.conTitulos) avisos.push("No se encontró la fila de títulos con la columna «Placa».");
          if (r.incompletas) avisos.push(`${r.incompletas} filas sin placa válida o sin ningún dato se omiten.`);
          if (r.vinInvalidos) avisos.push(`${r.vinInvalidos} VIN no son válidos y se descartan.`);
          return { filas: r.filas, avisos };
        }}
        enviar={async (filas) => {
          const r = await cargarDatosActivos(filas);
          return `Datos actualizados en ${r.actualizados.toLocaleString("es-CO")} vehículos${r.fueraDeFlota ? `; ${r.fueraDeFlota} placas no están en la flota` : ""}${r.kmDescartados ? `; ${r.kmDescartados} kilometrajes incoherentes se descartaron` : ""}.`;
        }}
      />
    </>
  );
}
