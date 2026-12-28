"use client";

// HU #15266 — compañías del organismo en las que firma el Mandatario de FLIT. Solo lectura.
import { useCallback } from "react";
import { MandatarioValidacionEtiqueta } from "@/components/admin/companies/mandate-signers/MandatarioValidacionEtiqueta";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import {
  fetchCompaniasFlitDelOrganismo,
  type FlitCompaniaDelOrganismo,
} from "@/lib/api/flit-mandatario-lectura";
import { describirFirmaFlit } from "@/lib/plataforma/mandatario-flit-lectura";
import { useConsultaLectura } from "@/lib/plataforma/useConsultaLectura";

const COLUMNAS: DataTableColumn<FlitCompaniaDelOrganismo>[] = [
  { key: "company", header: "Compañía", cellClassName: "font-semibold", render: (r) => r.companyName },
  {
    key: "signer",
    header: "Mandatario",
    render: (r) => (
      <>
        {r.fullName}
        <span className="block text-xs text-muted-foreground">Mandatario de FLIT</span>
      </>
    ),
  },
  {
    key: "validation",
    header: "Validación",
    render: (r) => <MandatarioValidacionEtiqueta signer={{ identityStatus: r.identityStatus ?? "none" }} />,
  },
  { key: "signs", header: "Firma", render: (r) => describirFirmaFlit(r.identityApproved, r.signer) },
  {
    key: "actions",
    header: "Acción",
    align: "right",
    render: () => <span className="text-muted-foreground">Solo lectura</span>,
  },
];

export function OtMandatarioFlitCard({ transitOfficeId }: { transitOfficeId: string }) {
  const consulta = useCallback(
    (signal: AbortSignal) => fetchCompaniasFlitDelOrganismo(transitOfficeId, signal),
    [transitOfficeId],
  );
  const { cargando, error, datos, reintentar } = useConsultaLectura(consulta);

  if (cargando) return <CarLoaderModal label="Cargando Mandatario de FLIT…" />;
  if (error) {
    return (
      <UiStateBoundary
        status="error"
        errorMessage="No se pudo consultar el Mandatario de FLIT."
        onRetry={reintentar}
      />
    );
  }
  if (!datos?.length) return null;

  return (
    <div className="flex flex-col gap-3" data-testid="ot-mandatario-flit">
      <h3 className="text-sm font-semibold text-foreground">Compañías con Mandatario de FLIT</h3>
      <DataTable
        columns={COLUMNAS}
        rows={datos}
        getRowKey={(r) => r.companyTenantId}
        ariaLabel="Compañías con Mandatario de FLIT"
        minWidth={720}
      />
    </div>
  );
}
