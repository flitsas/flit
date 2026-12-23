"use client";

import { useCallback, useEffect, useState, type ReactNode } from "react";
import { buttonClass } from "@flit/ui/Button";
import { CarLoader } from "@/components/atom/CarLoader";
import { SectionTabs, type SectionTab } from "@/components/atom/SectionTabs";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import { tramitesClient } from "@/lib/api/tramites-client";
import type { TenantBiometricPerson } from "@/lib/api/types/procedure-runtime";

/** Una pestaña por tipo de incidencia que se puede consultar por estado. */
const TIPOS = [
  { id: "revisar", label: "Por revisar", status: "pendiente_revision_manual", filtro: "Pendiente de revisión" },
  { id: "rechazadas", label: "Rechazadas", status: "rechazado", filtro: "Rechazado" },
  { id: "envio", label: "Error de envío", status: "error_envio", filtro: "Error de envío" },
  { id: "vencidos", label: "Enlaces vencidos", status: "expirado", filtro: "Expirado" },
] as const;
type Tipo = (typeof TIPOS)[number]["id"];
type Pestana = Tipo | "atascadas";
type Lista = { personas: TenantBiometricPerson[]; total: number };
const MAXIMO = 20;

export function novedadDe(p: TenantBiometricPerson): { titulo: string; tono: StatusTone; que: string } {
  if (p.status === "rechazado") {
    const agotadas = Boolean(p.rondasMaximas) && (p.rondas ?? 0) >= (p.rondasMaximas ?? 0);
    return agotadas
      ? { titulo: "Rondas agotadas", tono: "danger", que: "Sin más envíos. Evalúa la validación manual." }
      : { titulo: "Rechazada", tono: "danger", que: "Envía un enlace nuevo o haz la validación manual." };
  }
  if (p.status === "error_envio") {
    return { titulo: "Error de envío", tono: "danger", que: "Corrige el correo y reenvía." };
  }
  if (p.status === "pendiente_revision_manual") {
    return { titulo: "Por revisar", tono: "info", que: "Revisa sus fotos en «Validaciones manuales»." };
  }
  return { titulo: "Enlace vencido", tono: "warning", que: "Envía un enlace nuevo." };
}

/** Bug #15224 — incidencias de identidad por tipo: las personas que necesitan una acción y los procesos atascados. */
export function NovedadesValidaciones({
  tenantId,
  companyName,
  onVer,
  atascadas,
}: {
  tenantId?: string;
  /** Solo cuando se miran todas las compañías. */
  companyName?: (p: TenantBiometricPerson) => string;
  onVer: (p: TenantBiometricPerson) => void;
  /** La cola técnica que no se pudo procesar (la ventana ya la tiene cargada). */
  atascadas?: { total: number; pendiente: boolean; content: ReactNode };
}) {
  const [listas, setListas] = useState<Record<Tipo, Lista> | null>(null);
  const [error, setError] = useState(false);
  const [intento, setIntento] = useState(0);
  const [elegida, setElegida] = useState<Pestana | null>(null);

  const consultar = useCallback(
    () =>
      Promise.all(
        TIPOS.map((t) =>
          tramitesClient.listTenantBiometricPersons({ status: t.status, page: 1, pageSize: MAXIMO }, tenantId),
        ),
      ),
    [tenantId],
  );

  useEffect(() => {
    let cancelado = false;
    consultar().then(
      (res) => {
        if (cancelado) return;
        setListas(
          Object.fromEntries(
            TIPOS.map((t, i) => [t.id, { personas: res[i].persons, total: res[i].total }]),
          ) as Record<Tipo, Lista>,
        );
        setError(false);
      },
      () => {
        if (!cancelado) setError(true);
      },
    );
    return () => {
      cancelado = true;
    };
  }, [consultar, intento]);

  const panel = ({ id: tipo, filtro }: (typeof TIPOS)[number]): ReactNode => {
    const lista = listas?.[tipo];
    if (!lista) return null;
    return (
      <div className="space-y-2">
        <ul className="space-y-2" aria-label="Validaciones con novedades">
          {lista.personas.map((p) => {
            const n = novedadDe(p);
            return (
              <li key={`${p.tenantId ?? ""}-${p.latestValidationId}`} className="flex flex-wrap items-center gap-x-3 gap-y-2 rounded-xl border border-border bg-card px-3 py-2.5 text-xs">
                <div className="min-w-0 flex-1 basis-56">
                  <p className="break-words font-semibold text-foreground">{p.name}</p>
                  <p className="break-words text-muted-foreground">
                    {[`${p.documentType} ${p.documentNumber}`, companyName?.(p), p.referenceNumber].filter(Boolean).join(" · ")}
                  </p>
                  <p className="mt-0.5 text-foreground">{n.que}</p>
                </div>
                {/* Solo cuando dice algo que la pestaña no dice. */}
                {n.titulo === "Rondas agotadas" ? (
                  <StatusBadge label={n.titulo} tone={n.tono} ariaLabel={`Novedad: ${n.titulo}`} />
                ) : null}
                <button type="button" onClick={() => onVer(p)} className={buttonClass({ variant: "secondary", size: "sm", className: "max-sm:min-h-11 max-sm:w-full" })} aria-label={`Ver la validación de ${p.name}`}>
                  Ver
                </button>
              </li>
            );
          })}
        </ul>
        {lista.total > lista.personas.length ? (
          <p className="text-[11px] text-muted-foreground">
            Se muestran {lista.personas.length} de {lista.total}. Para ver todas, cierra y filtra Estado: {filtro}.
          </p>
        ) : null}
      </div>
    );
  };

  // Solo las pestañas con algo dentro: las que están en cero no se muestran.
  const conTecnicas = atascadas && (atascadas.total > 0 || atascadas.pendiente);
  const pestanas: SectionTab<Pestana>[] = [
    ...TIPOS.filter((t) => listas?.[t.id].total).map((t) => ({ id: t.id, label: t.label, count: listas?.[t.id].total, content: panel(t) })),
    ...(conTecnicas ? [{ id: "atascadas" as const, label: "Sin procesar", count: atascadas.total, content: atascadas.content }] : []),
  ];
  // Sin elegir: lo técnico primero si lo hay; si no, la primera con algo por hacer.
  const preferida = elegida ?? (conTecnicas ? "atascadas" : pestanas[0]?.id);
  const activa = pestanas.find((t) => t.id === preferida)?.id ?? pestanas[0]?.id;

  return (
    <div className="space-y-3">
      {error ? (
        <div role="alert" className="text-xs">
          <p>No se pudieron cargar las novedades.</p>
          <button type="button" onClick={() => setIntento((n) => n + 1)} className={buttonClass({ variant: "secondary", size: "sm", className: "mt-2" })}>
            Reintentar
          </button>
        </div>
      ) : null}
      {!error && !listas ? (
        <div className="grid min-h-[24rem] place-items-center">
          <CarLoader grande label="Cargando novedades…" />
        </div>
      ) : null}
      {activa ? <SectionTabs tabs={pestanas} active={activa} onChange={setElegida} ariaLabel="Tipo de incidencia" /> : null}
      {!error && listas && !activa ? (
        <p role="status" className="text-sm text-muted-foreground">
          No hay incidencias en las validaciones.
        </p>
      ) : null}
    </div>
  );
}
