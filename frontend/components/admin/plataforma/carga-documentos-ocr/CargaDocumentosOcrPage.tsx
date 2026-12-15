"use client";

import { type ReactNode, useEffect, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { notFound, useRouter } from "next/navigation";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { ToastProvider } from "@/components/admin/Toast";
import { getToken } from "@/lib/api/client";
import { canManageCargaDocumentosOcr, decodeJwtPayload, type JwtPayload } from "@/lib/auth/jwt";

/**
 * Armazón de Plataforma → Carga masiva (OCR) (HU #15010): volver, título y la guarda del permiso
 * `carga_documentos_ocr.manage`. Mismo patrón que Contingencia RUNT: los claims se leen tras montar y
 * sin el permiso se responde con el not-found del segmento.
 */
export function CargaDocumentosOcrPage({ children }: { children: ReactNode }) {
  const router = useRouter();
  const [claims, setClaims] = useState<JwtPayload | null | undefined>(undefined);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setClaims(decodeJwtPayload(getToken()));
  }, []);

  if (claims === undefined) return null;
  if (!canManageCargaDocumentosOcr(claims)) notFound();

  return (
    <ToastProvider>
      <div className="flex flex-col gap-4 px-4 pt-6 pb-24 md:px-6">
        <button
          type="button"
          onClick={() => router.push("/")}
          className="flex min-h-11 w-fit items-center gap-1.5 text-xs font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          style={{ color: "var(--color-flit-brand)" }}
        >
          <Icono nombre="izquierda" className="h-3.5 w-3.5" />
          Volver al inicio
        </button>

        <ModuleTitle
          title="Carga masiva (OCR)"
          subtitle="Controla la lectura de documentos en la carga masiva y el tamaño del zip. Aplica a todas las compañías."
        />

        <div className="flex flex-col">{children}</div>
      </div>
    </ToastProvider>
  );
}
