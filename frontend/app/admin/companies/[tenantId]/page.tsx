"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { useParams, useRouter, useSearchParams } from "next/navigation";
import { Icono } from "@flit/ui/Icono";
import Link from "next/link";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { ToastProvider } from "@/components/admin/Toast";
import { CompanyConfigTabs } from "@/components/admin/companies/CompanyConfigTabs";
import { AdminChildContextBanner } from "@/components/admin/companies/AdminChildContextBanner";
import { CompanyChildrenSection } from "@/components/admin/companies/CompanyChildrenSection";
import { BrandingConfigurator } from "@/components/admin/branding/BrandingConfigurator";
import { NetworkDomainsSection } from "@/components/admin/domain/NetworkDomainsSection";
import { WhitelistPanel } from "@/components/admin/companies/panels/WhitelistPanel";
import { OTConfigTablePanel } from "@/components/admin/companies/panels/OTConfigTablePanel";
import { resolveOtConfigPanelMode } from "@/lib/companies/ot-config-mode";
import { AuditLogPanel } from "@/components/admin/companies/panels/AuditLogPanel";
import { RepresentativesAndVaultTab } from "@/components/admin/companies/legal-representatives/RepresentativesAndVaultTab";
import { CompanyMandatariosPanel } from "@/components/admin/companies/mandate-signers/CompanyMandatariosPanel";
import { CompanyUsersPanel } from "@/components/admin/companies/panels/CompanyUsersPanel";
import { ComparendosTab } from "@/components/admin/companies/comparendos/ComparendosTab";
import { ExternalIntegrationsPanel } from "@/components/admin/companies/external-integrations/ExternalIntegrationsPanel";
import { FlitServiceTariffsPanel } from "@/components/admin/companies/flit-service/FlitServiceTariffsPanel";
import { useAvisoSalida } from "@/components/admin/montos-anuales/useAvisoSalida";
import { fetchCompany, fetchCompanyChildren, fetchTenantSettings, updateTenantSettings } from "@/lib/api/admin-companies";
import type { TenantProduct } from "@/lib/api/platform";
import { isHeadTenantType } from "@/lib/api/types";
import type { CompanyListItem, TenantSettings, TenantSettingsUpdate } from "@/lib/api/types";
import { usePermissions } from "@/hooks/usePermissions";
import {
  ADMIN_BACK_LINK_CLS,
  ADMIN_BRAND_OUTLINE_BTN_CLS,
  ADMIN_CONTENT_SURFACE_CLS,
} from "@/components/admin/admin-ui-styles";

export default function AdminCompanyDetailPage() {
  return (
    <ToastProvider>
      <CompanyDetail />
    </ToastProvider>
  );
}

function CompanyDetail() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const params = useParams<{ tenantId: string }>();
  const tenantId = params.tenantId;
  const networkHeadId = searchParams.get("networkHead");
  const { isAdminCompany, isSuperAdmin, isGroupParent, tenantId: callerTenantId } = usePermissions();

  const [status, setStatus] = useState<UiStatus>("loading");
  const [settings, setSettings] = useState<TenantSettings | null>(null);
  const [isNew, setIsNew] = useState(false);
  const [company, setCompany] = useState<CompanyListItem | null>(null);
  const [activeChildrenCount, setActiveChildrenCount] = useState(0);
  const [parentCompany, setParentCompany] = useState<CompanyListItem | null>(null);
  const [accessChecked, setAccessChecked] = useState(false);
  // HU #14768 — la pestaña «Comparendos» solo aparece con el producto encendido; lo avisa la pestaña Productos.
  const [tieneComparendos, setTieneComparendos] = useState(false);
  const [pestana, setPestana] = useState("");
  const handleProductsChange = useCallback(
    (products: TenantProduct[]) => setTieneComparendos(products.some((p) => p.productCode === "comparendos" && p.enabled)),
    [],
  );

  // HU #15299 — cambios sin guardar de la pestaña Servicio FLIT: salir de la ficha pregunta antes de perderlos.
  const [servicioFlit, setServicioFlit] = useState({ pendientes: 0, guardando: false });
  const { pedirSalida, modal: avisoSalida } = useAvisoSalida(servicioFlit);
  const handleServicioFlit = useCallback(
    (pendientes: number, guardando: boolean) => setServicioFlit({ pendientes, guardando }),
    [],
  );

  const managingChild =
    Boolean(networkHeadId) &&
    isAdminCompany &&
    !isSuperAdmin &&
    callerTenantId === networkHeadId &&
    tenantId !== callerTenantId;

  // HU #12710 (Epic #12685) — el Administrador de Compañía, también el de una cabeza de red y sobre
  // su propia compañía o una hija, solo gestiona Representantes legales y Mandatarios; el resto de
  // secciones es del SuperAdmin. Misma regla que aplica la API (SuperAdminPolicy en las reservadas).
  // Administrando una hija conserva además Usuarios: las invitaciones son del Panel de red.
  const restrictedToRepresentatives = isAdminCompany && !isSuperAdmin;

  const otPanelMode = resolveOtConfigPanelMode({
    company,
    parentTenantType: parentCompany?.tenantType ?? null,
    isSuperAdmin,
    isAdminCompany,
  });

  const blocksTenantId =
    company?.parentTenantId && parentCompany?.tenantType === "MARCA_BLANCA"
      ? parentCompany.id
      : tenantId;

  const showChildrenSection = isSuperAdmin && company && isHeadTenantType(company.tenantType);
  // Cabeza Marca Blanca (SuperAdmin): clientes hijos e identidad de marca + dominio van en pestañas
  // propias de la ficha, no apilados debajo. La Concesión conserva su tabla de hijos como antes.
  const marcaBlancaHeadTabs = Boolean(isSuperAdmin && company?.tenantType === "MARCA_BLANCA");

  const showNetworkLink =
    (isGroupParent && callerTenantId === tenantId && isAdminCompany && !isSuperAdmin) ||
    (isSuperAdmin && company && isHeadTenantType(company.tenantType));

  useEffect(() => {
    let cancelled = false;

    async function verifyAccess() {
      if (isSuperAdmin) {
        setAccessChecked(true);
        return;
      }
      if (!isAdminCompany || !callerTenantId) {
        router.replace("/403");
        return;
      }
      if (tenantId === callerTenantId) {
        setAccessChecked(true);
        return;
      }
      if (networkHeadId === callerTenantId) {
        try {
          const child = await fetchCompany(tenantId, undefined, networkHeadId);
          if (cancelled) return;
          if (child) {
            setAccessChecked(true);
            return;
          }
        } catch {
          /* fallthrough */
        }
      }
      router.replace(`/admin/companies/${callerTenantId}`);
    }

    void verifyAccess();
    return () => {
      cancelled = true;
    };
  }, [isAdminCompany, isSuperAdmin, callerTenantId, tenantId, networkHeadId, router]);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      if (!accessChecked) return;
      setStatus("loading");
      try {
        const childScope =
          networkHeadId && tenantId !== callerTenantId && networkHeadId === callerTenantId
            ? networkHeadId
            : null;
        // HU #12710 — el rol restringido no pide la configuración: la API se la niega (403) y sus
        // dos pestañas no la usan. La ficha arranca con valores por defecto que nadie muestra.
        const [data, identity] = await Promise.all([
          restrictedToRepresentatives
            ? Promise.resolve(defaultSettings(tenantId))
            : fetchTenantSettings(tenantId, signal, childScope),
          fetchCompany(tenantId, signal, childScope),
        ]);
        if (signal?.aborted) {
          return;
        }
        setCompany(identity);
        setIsNew(data === null);
        setSettings(data ?? defaultSettings(tenantId));

        if (identity?.parentTenantId) {
          const parent = await fetchCompany(identity.parentTenantId, signal);
          if (!signal?.aborted) {
            setParentCompany(parent);
          }
        } else if (!signal?.aborted) {
          setParentCompany(null);
        }

        if (identity && isSuperAdmin && isHeadTenantType(identity.tenantType)) {
          try {
            const children = await fetchCompanyChildren(identity.id, signal);
            if (!signal?.aborted) {
              setActiveChildrenCount(children.filter((c) => c.estadoActivo).length);
            }
          } catch {
            if (!signal?.aborted) setActiveChildrenCount(0);
          }
        }

        setStatus("ready");
      } catch {
        if (!signal?.aborted) {
          setStatus("error");
        }
      }
    },
    [tenantId, accessChecked, isSuperAdmin, networkHeadId, callerTenantId, restrictedToRepresentatives],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const handleSaveSettings = async (update: TenantSettingsUpdate) => {
    const updated = await updateTenantSettings(
      tenantId,
      update,
      managingChild ? networkHeadId : undefined,
    );
    setSettings(updated);
    setIsNew(false);
  };

  const backHref = useMemo(() => {
    if (managingChild && networkHeadId) {
      return `/admin/companies/${networkHeadId}/children`;
    }
    if (isAdminCompany && !isSuperAdmin) {
      return isGroupParent ? `/admin/companies/${callerTenantId}/children` : "/";
    }
    return "/admin/companies";
  }, [managingChild, networkHeadId, isAdminCompany, isSuperAdmin, isGroupParent, callerTenantId]);

  const backLabel = managingChild
    ? "Volver al panel de red"
    : isAdminCompany && !isSuperAdmin
      ? "Volver al inicio"
      : "Volver al listado";

  if (!accessChecked) {
    return null;
  }

  return (
    <main className="app-bg flex min-h-screen flex-col gap-4 px-4 py-6 lg:px-6">
      <button type="button" onClick={() => pedirSalida(() => router.push(backHref))} className={ADMIN_BACK_LINK_CLS}>
        <Icono nombre="izquierda" className="h-3.5 w-3.5" /> {backLabel}
      </button>

      {managingChild && company && <AdminChildContextBanner childName={company.razonSocial} />}

      <ModuleTitle
        title="Configuración de compañía"
        subtitle={
          restrictedToRepresentatives
            ? managingChild
              ? "Gestiona los representantes legales, los mandatarios y los usuarios de esta compañía de tu red."
              : "Gestiona los representantes legales y los mandatarios de tu compañía."
            : "Edita las políticas operativas y revisa el historial de cambios."
        }
        action={
          showNetworkLink ? (
            <Link href={`/admin/companies/${tenantId}/children`} className={ADMIN_BRAND_OUTLINE_BTN_CLS}>
              <Icono nombre="integraciones" className="h-3.5 w-3.5" />
              Panel de red
            </Link>
          ) : undefined
        }
      />

      <div className={ADMIN_CONTENT_SURFACE_CLS}>
        <UiStateBoundary
          status={status}
          onRetry={() => void load()}
          errorMessage="No se pudo cargar la configuración de la compañía."
        >
          {settings && (
            <>
              {isNew && pestana !== "comparendos" && pestana !== "servicio-flit" && (
                <div
                  className="mb-3 rounded-xl border px-3 py-2 text-xs"
                  style={{ borderColor: "var(--badge-warning-border)", background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)" }}
                  role="status"
                >
                  Esta compañía aún no tiene configuración. Define los valores y pulsa
                  &nbsp;<strong>Guardar todo</strong>&nbsp;para crearla.
                </div>
              )}
              <CompanyConfigTabs
                settings={settings}
                onTabChange={setPestana}
                company={company}
                restrictedToRepresentatives={restrictedToRepresentatives}
                canConfigureImprontas={isSuperAdmin}
                onSaveSettings={handleSaveSettings}
                whitelistSlot={<WhitelistPanel tenantId={tenantId} networkHeadId={managingChild ? networkHeadId : null} />}
                otSlot={
                  // SuperAdmin sobre una cabeza MB: la misma tabla que una compañía normal
                  // (modo superadmin-marca-blanca: habilitar = desbloquear para la red).
                  <OTConfigTablePanel
                    tenantId={tenantId}
                    mode={otPanelMode}
                    grantScopeWarningCount={
                      otPanelMode === "superadmin-concession" || otPanelMode === "superadmin-marca-blanca"
                        ? activeChildrenCount
                        : 0
                    }
                    blocksTenantId={blocksTenantId}
                    grantsTenantId={
                      managingChild && networkHeadId ? networkHeadId : tenantId
                    }
                  />
                }
                auditSlot={<AuditLogPanel tenantId={tenantId} networkHeadId={managingChild ? networkHeadId : null} />}
                legalRepresentativesSlot={
                  <RepresentativesAndVaultTab
                    tenantId={tenantId}
                    networkHeadId={managingChild ? networkHeadId : null}
                  />
                }
                mandatariosSlot={
                  <CompanyMandatariosPanel
                    tenantId={tenantId}
                    networkHeadId={managingChild ? networkHeadId : null}
                  />
                }
                // HU #14068 — integraciones externas de la compañía: solo SuperAdmin (la API también lo exige).
                integracionesSlot={isSuperAdmin ? <ExternalIntegrationsPanel companyId={tenantId} /> : undefined}
                // HU #15299 — servicio FLIT: solo SuperAdmin. La clave evita mostrar valores de otra compañía.
                servicioFlitSlot={
                  isSuperAdmin ? (
                    <FlitServiceTariffsPanel
                      key={tenantId}
                      tenantId={tenantId}
                      visible={pestana === "servicio-flit"}
                      onEstado={handleServicioFlit}
                    />
                  ) : undefined
                }
                // HU #14768 — NITs y frecuencia de Comparendos: solo SuperAdmin y con el producto encendido.
                comparendosSlot={isSuperAdmin && tieneComparendos ? <ComparendosTab tenantId={tenantId} /> : undefined}
                onProductsChange={handleProductsChange}
                childrenSlot={
                  marcaBlancaHeadTabs && company ? <CompanyChildrenSection company={company} /> : undefined
                }
                brandingSlot={
                  marcaBlancaHeadTabs ? (
                    <div className="flex flex-col gap-6">
                      <BrandingConfigurator source="admin" tenantId={tenantId} />
                      <NetworkDomainsSection tenantId={tenantId} />
                    </div>
                  ) : undefined
                }
                usuariosSlot={
                  isSuperAdmin || managingChild ? (
                    <CompanyUsersPanel
                      tenantId={tenantId}
                      networkHeadId={managingChild ? networkHeadId : null}
                    />
                  ) : undefined
                }
              />
            </>
          )}
        </UiStateBoundary>
      </div>

      {showChildrenSection && company && !marcaBlancaHeadTabs && <CompanyChildrenSection company={company} />}
      {avisoSalida}
    </main>
  );
}

function defaultSettings(tenantId: string): TenantSettings {
  return {
    tenantId,
    switchesMatricula: {
      allowInitialRegistration: false,
      allowMiscNewVehicles: false,
      onlyOwnVehicles: false,
      onlyOwnVehiclesByFamily: { matriculas: false, traspaso: false, otros: false },
      blockProcedureFamily: { matriculas: true, traspaso: false, otros: false },
    },
    baulFirmasActivo: false,
    preasignacionPlacaActiva: false,
    enrutamientoSMTP: "FLIT_SMTP",
    avisosAprobacionActivos: true,
    avisosRechazoActivos: true,
    destinatariosNotificacion: {
      comprador: true,
      vendedorOPropietario: true,
      radicador: true,
      extraEmail: null,
    },
    metodosRecaudo: [],
    generacionImprontas: true,
  };
}
