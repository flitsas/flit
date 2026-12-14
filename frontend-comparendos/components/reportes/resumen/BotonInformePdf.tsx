"use client";

import { useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { useToast } from "@/components/Toast";
import { controlCls } from "@/components/ui/estilos";
import { apiDownload } from "@/lib/api";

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
      {sinEmpresa && (
        <span id={idAyuda} className="text-xs text-[color:var(--di-text-tertiary)]">
          Elige una empresa para descargar su informe
        </span>
      )}
    </span>
  );
}
