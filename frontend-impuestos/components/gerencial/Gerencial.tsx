"use client";

import { useEffect, useId, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { Pestanas } from "@flit/ui/Pestanas";
import { CAMPO_CLS, ETIQUETA_CLS, TARJETA_CLS } from "@/components/comun/estilos";
import { useSesion } from "@/components/ImpuestosShell";
import { useBanderas } from "@/lib/banderas";
import { useEmpresaBackoffice } from "@/lib/backoffice/api";
import { hrefConEmpresa, useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import type { FiltrosGerencial } from "@/lib/flota/tipos";
import { obtenerCatalogosReportes, type Departamento } from "@/lib/reportes/api";
import { GRUPOS_REPORTES } from "@/lib/reportes/catalogo";
import { PERMISOS, tienePermiso, type SesionImpuestos } from "@/lib/sesion";
import { VistaAuditoria, VistaComposicion, VistaDescuentos, VistaProyeccion, VistaResumen } from "./Vistas";

type IdVista = "resumen" | "descuentos" | "composicion" | "auditoria" | "proyeccion";

/** Energía normalizada del RUNT (plan D.2). */
const ENERGIAS: ReadonlyArray<[string, string]> = [
  ["COMBUSTION", "Combustión"],
  ["HIBRIDO", "Híbrido"],
  ["ELECTRICO", "Eléctrico"],
  ["OTRO", "Otro"],
];

const anioActual = () => Number(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota", year: "numeric" }).format(new Date()));

/**
 * Reportes › Gerencial (D13, F2). Guarda propia: sin impuestos.gerencial.ver, «No tienes permiso». El Super Admin sin
 * compañía ve todas («Todas las compañías», F1/11c) y con ?empresa una; el admin de compañía ve toda su compañía (D11),
 * sin selector. Filtros globales compartidos por todas las vistas (F11): año, departamento y energía.
 */
export function Gerencial() {
  const { sesion } = useSesion();
  if (!sesion) return null;
  if (!tienePermiso(sesion, PERMISOS.gerencialVer)) {
    return (
      <>
        <CabeceraModulo titulo="Reportes" icono="reportes" />
        <EstadoVacio nivelTitulo={2} titulo="No tienes permiso" mensaje="El módulo gerencial es solo para el administrador de la compañía y el Super Admin." />
      </>
    );
  }
  return <VistaGerencial sesion={sesion} />;
}

function VistaGerencial({ sesion }: { sesion: SesionImpuestos }) {
  const id = useId();
  const router = useRouter();
  const params = useSearchParams();
  const { empresa: empresaUrl } = useEmpresaSeleccionada();
  const superAdmin = sesion.esSuperAdmin === true;
  const empresa = superAdmin ? empresaUrl : null;
  const elegida = useEmpresaBackoffice(empresa);
  const { atributosFlota } = useBanderas();
  const anio = anioActual();
  const [vista, setVista] = useState<IdVista>(() => {
    const v = params?.get("vista");
    return v === "descuentos" || v === "composicion" || v === "auditoria" || v === "proyeccion" ? v : "resumen";
  });
  const [filtros, setFiltros] = useState<FiltrosGerencial>(() => ({
    anio: Number(params?.get("anio")) || anio,
    departamento: params?.get("departamento") || null,
    energia: params?.get("energia") || null,
  }));
  const [departamentos, setDepartamentos] = useState<Departamento[]>([]);

  useEffect(() => {
    const control = new AbortController();
    obtenerCatalogosReportes(empresa, control.signal).then(
      (c) => {
        if (!control.signal.aborted) setDepartamentos(c.departamentos ?? []);
      },
      () => {
        if (!control.signal.aborted) setDepartamentos([]);
      },
    );
    return () => control.abort();
  }, [empresa]);

  // F11: los filtros y la vista quedan en la URL (enlace compartible) y aplican a todas las vistas.
  function cambiar(siguiente: FiltrosGerencial, v: IdVista = vista) {
    setFiltros(siguiente);
    setVista(v);
    const q = new URLSearchParams(params?.toString() ?? "");
    for (const [k, valor] of Object.entries({ anio: siguiente.anio === anio ? null : String(siguiente.anio), departamento: siguiente.departamento, energia: siguiente.energia, vista: v === "resumen" ? null : v })) {
      if (valor) q.set(k, valor);
      else q.delete(k);
    }
    const s = q.toString();
    router.replace(s ? `/reportes/gerencial?${s}` : "/reportes/gerencial", { scroll: false });
  }

  const descripcion = superAdmin ? (empresa ? (elegida?.nombre ?? "La compañía elegida") : "Todas las compañías") : sesion.empresa.nombre || "Tu compañía";
  const contenido = (
    <div className="flex flex-col gap-4">
      <div className={`${TARJETA_CLS} flex flex-wrap items-end gap-3`} role="group" aria-label="Filtros del módulo gerencial">
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-anio`} className={ETIQUETA_CLS}>
            Año
          </label>
          <select id={`${id}-anio`} value={filtros.anio} onChange={(e) => cambiar({ ...filtros, anio: Number(e.target.value) })} className={`${CAMPO_CLS} w-32`}>
            {[anio, anio - 1].map((a) => (
              <option key={a} value={a}>
                {a}
              </option>
            ))}
          </select>
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-depto`} className={ETIQUETA_CLS}>
            Departamento
          </label>
          <select id={`${id}-depto`} value={filtros.departamento ?? ""} onChange={(e) => cambiar({ ...filtros, departamento: e.target.value || null })} className={`${CAMPO_CLS} w-56`}>
            <option value="">Todos los departamentos</option>
            {departamentos.map((d) => (
              <option key={d.codigo} value={d.codigo}>
                {d.nombre}
              </option>
            ))}
          </select>
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-energia`} className={ETIQUETA_CLS}>
            Energía
          </label>
          <select id={`${id}-energia`} value={filtros.energia ?? ""} onChange={(e) => cambiar({ ...filtros, energia: e.target.value || null })} className={`${CAMPO_CLS} w-44`}>
            <option value="">Todas</option>
            {ENERGIAS.map(([v, t]) => (
              <option key={v} value={v}>
                {t}
              </option>
            ))}
          </select>
        </div>
      </div>
      <Pestanas<IdVista>
        ariaLabel="Vistas gerenciales"
        active={vista}
        onChange={(v) => cambiar(filtros, v)}
        tabs={[
          {
            id: "resumen",
            label: "Resumen",
            content: vista === "resumen" ? <VistaResumen filtros={filtros} empresa={empresa} puedeEditarPresupuesto={tienePermiso(sesion, PERMISOS.presupuestoEditar)} /> : null,
          },
          { id: "descuentos", label: "Descuento y vencimientos", content: vista === "descuentos" ? <VistaDescuentos filtros={filtros} empresa={empresa} /> : null },
          {
            id: "composicion",
            label: "Composición",
            content: vista === "composicion" ? <VistaComposicion filtros={filtros} empresa={empresa} atributosFlota={atributosFlota} /> : null,
          },
          {
            id: "auditoria",
            label: "Auditoría",
            content: vista === "auditoria" ? <VistaAuditoria filtros={filtros} empresa={empresa} puedeExportar={tienePermiso(sesion, PERMISOS.reportesExportar)} /> : null,
          },
          { id: "proyeccion", label: `Proyección ${anio + 1}`, content: vista === "proyeccion" ? <VistaProyeccion anio={anio + 1} empresa={empresa} /> : null },
        ]}
      />
    </div>
  );

  return (
    <>
      <CabeceraModulo titulo="Reportes" icono="reportes" descripcion={descripcion} />
      <Pestanas<string>
        ariaLabel="Grupos de reportes"
        active="gerencial"
        onChange={(g) => {
          if (g !== "gerencial") router.push(hrefConEmpresa(g === "flota" ? "/reportes?grupo=flota" : "/reportes", empresa));
        }}
        tabs={[...GRUPOS_REPORTES.map((g) => ({ id: g.id as string, label: g.nombre, content: null })), { id: "gerencial", label: "Gerencial", content: contenido }]}
      />
    </>
  );
}
