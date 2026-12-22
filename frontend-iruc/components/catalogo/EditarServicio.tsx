"use client";

import { useEffect, useState } from "react";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/api";
import type { CatalogoRepositorio, DetalleServicio } from "@/lib/catalogo/repositorio";
import { WizardServicio } from "./WizardServicio";

/** Carga el servicio y muestra el mismo formulario del alta, precargado. Código y proveedor del alta se conservan. */
export function EditarServicio({ codigo, repo = catalogoPorDefecto }: { codigo: string; repo?: CatalogoRepositorio }) {
  const [detalle, setDetalle] = useState<DetalleServicio | null>(null);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [intento, setIntento] = useState(0);

  useEffect(() => {
    let vigente = true;
    repo
      .obtener(codigo)
      .then((d) => {
        if (!vigente) return;
        setDetalle(d);
        setStatus("ready");
      })
      .catch(() => vigente && setStatus("error"));
    return () => {
      vigente = false;
    };
  }, [repo, codigo, intento]);

  return (
    <UiStateBoundary status={status} errorMessage="No se pudo cargar el servicio." onRetry={() => {
        setStatus("loading");
        setIntento((n) => n + 1);
      }}>
      {detalle ? (
        <WizardServicio
          repo={repo}
          modo="edicion"
          codigo={codigo}
          inicial={detalle.borrador}
          estadoInicial={detalle.estado === "Inactivo" ? "Inactivo" : "Activo"}
          tipoAutenticacionProveedor={detalle.tipoAutenticacionProveedor}
          contratoGuardado={detalle.contrato}
        />
      ) : null}
    </UiStateBoundary>
  );
}
