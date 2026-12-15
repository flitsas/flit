"use client";

import { useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { useSesion } from "@/components/ComparendosShell";
import { useToast } from "@/components/Toast";
import { ProgramarInforme } from "@/components/reportes/resumen/ProgramarInforme";
import { controlCls } from "@/components/ui/estilos";
import { apiDownload, apiFetch } from "@/lib/api";
import { P } from "@/lib/nav";
import { tienePermiso } from "@/lib/sesion";
import type { EmpresaResumen } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

/**
 * «Informe gerencial (PDF)» junto a «Descargar Excel» (Epic #14971): el informe del periodo y el NIT ya aplicados. Es de
 * una sola empresa: el SuperAdmin sin empresa lo ve desactivado y con la razón a la vista (no solo en un tooltip, que en
 * pantallas táctiles no existe).
 */
export function BotonInformePdf({
  empresa,
  nit,
  desde,
  hasta,
  sinEmpresa,
  deshabilitado = false,
}: {
  empresa: string | null;
  nit: string | null;
  desde: string;
  hasta: string;
  /** SuperAdmin sin empresa elegida: la API respondería 400 EMPRESA_REQUERIDA. */
  sinEmpresa: boolean;
  deshabilitado?: boolean;
}) {
  const toast = useToast();
  const [ocupado, setOcupado] = useState(false);
  const generar = async () => {
    setOcupado(true);
    try {
      await apiDownload("/reportes/informe-gerencial.pdf", `informe-gerencial-${desde}-${hasta}.pdf`, { empresa, nit, desde, hasta });
      toast.show("Informe gerencial descargado.", "success");
    } catch (e) {
      toast.show(e instanceof Error && e.message ? e.message : "No se pudo generar el informe gerencial. Intenta de nuevo en unos minutos.", "error");
    } finally {
      setOcupado(false);
    }
  };
  const { sesion } = useSesion();
  // Las rutas piden los dos permisos (contrato F6).
  const puedeProgramar = tienePermiso(sesion, P.reportesProgramar) && tienePermiso(sesion, P.reportesVer);
  const idAyuda = "ayuda-informe-pdf";
  return (
    <span className="inline-flex flex-wrap items-center gap-x-2 gap-y-1">
      <button
        type="button"
        className={controlCls(false)}
        onClick={generar}
        disabled={sinEmpresa || deshabilitado || ocupado}
        aria-busy={ocupado}
        aria-describedby={sinEmpresa ? idAyuda : undefined}
        data-testid="informe-pdf"
      >
        <Icono nombre={ocupado ? "girador" : "documento"} className={`h-3.5 w-3.5 ${ocupado ? "animate-spin" : ""}`} />
        {ocupado ? "Generando informe…" : "Informe gerencial (PDF)"}
      </button>
      {puedeProgramar && (
        // Ni el rango de fechas ni el NIT viajan a la programación: `deshabilitado` (rango inválido) no la apaga.
        <ProgramarBoton empresa={sesion?.usuario.esSuperAdmin ? empresa : null} sinEmpresa={sinEmpresa} />
      )}
      {sinEmpresa && (
        <span id={idAyuda} className="text-xs text-[color:var(--di-text-tertiary)]">
          Elige una empresa para descargar su informe
        </span>
      )}
    </span>
  );
}

/** «Programar informe» (Frente 6), junto al PDF. */
function ProgramarBoton({ empresa, sinEmpresa }: { empresa: string | null; sinEmpresa: boolean }) {
  const { sesion } = useSesion();
  // El diálogo recuerda para qué empresa se abrió. Si la empresa cambia, se cierra y se descarta lo escrito: nada se
  // guarda ni se envía con la empresa vieja, ni se reabre solo al volver a ella.
  const [abierto, setAbierto] = useState<{ empresa: string | null } | null>(null);
  if (abierto && abierto.empresa !== empresa) setAbierto(null);
  const visible = !!abierto && abierto.empresa === empresa;
  // El nombre de la empresa del SuperAdmin solo se pide con el diálogo abierto; si no llega, se muestra el id.
  const empresas = useCarga(visible && empresa ? "empresas-programar-informe" : null, (signal) => apiFetch<EmpresaResumen[]>("/admin/empresas", { signal }));
  const lista = Array.isArray(empresas.datos) ? empresas.datos : [];
  const nombre = sesion?.usuario.esSuperAdmin ? (lista.find((e) => e.id === empresa)?.nombre ?? empresa) : (sesion?.empresa?.nombre ?? null);
  return (
    <>
      <button type="button" className={controlCls(false)} onClick={() => setAbierto({ empresa })} aria-haspopup="dialog" data-testid="informe-programar">
        <Icono nombre="calendario" className="h-3.5 w-3.5" />
        Programar informe
      </button>
      {visible && <ProgramarInforme key={empresa ?? "propia"} empresa={empresa} empresaNombre={nombre} sinEmpresa={sinEmpresa} onCerrar={() => setAbierto(null)} />}
    </>
  );
}
