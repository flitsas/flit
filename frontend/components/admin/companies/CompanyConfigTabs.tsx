"use client";

import { createContext, useContext, useEffect, useId, useMemo, useRef, useState, type ComponentType, type KeyboardEvent, type ReactNode } from "react";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { StatusBadge } from "@/components/atom/StatusBadge";
import type { TenantSettings, TenantSettingsUpdate } from "@/lib/api/types";
import type { TenantProduct } from "@/lib/api/platform";
import { diffSettings, formFromSettings, formToUpdate, type SettingsForm } from "./settingsForm";
import { SaveConfigDialog, type SaveConfigPhase } from "./SaveConfigDialog";
import { TramitesTab } from "./tabs/TramitesTab";
import { ConfiguracionEmpresaTab } from "./tabs/ConfiguracionEmpresaTab";
import { ProductosTab } from "./tabs/ProductosTab";

// Contenedor multi-pestaña de configuración (HU #10194, AC2). Mantiene un único
// estado de formulario para las pestañas de config y persiste todo con un solo PUT
// atómico. "Guardar todo" NO guarda directo: detecta los cambios realizados y abre una
// ventana de confirmación (SaveConfigDialog) que los lista y pide confirmar; el resultado
// se muestra en esa misma ventana (sin banner de éxito que quede fijo en la vista).
// Whitelist (AC3), matriz OT (AC4) e historial (AC5) se inyectan como slots.
// Matrícula Inicial y Traspaso viven juntos en la pestaña «Trámites» (por tipo de trámite).

type TabId =
  | "productos"
  | "tramites"
  | "config"
  | "representantes"
  | "mandatarios"
  | "usuarios"
  | "integraciones"
  | "servicio-flit"
  | "comparendos"
  | "hijos"
  | "marca"
  | "historial";

/**
 * Navegación auxiliar hacia el Baúl de Firmas (legado HU #10929).
 * La pestaña de representantes ya no muestra un baúl suelto; la firma se asocia
 * desde la ficha del representante. Se conserva el contexto por compatibilidad.
 */
export interface CompanyTabsNav {
  goToBaul: () => void;
  baulVisible: boolean;
}

export const CompanyTabsNavContext = createContext<CompanyTabsNav | null>(null);

/** Hook para que los slots naveguen entre pestañas. Fuera del proveedor devuelve no-ops seguros. */
export function useCompanyTabsNav(): CompanyTabsNav {
  return useContext(CompanyTabsNavContext) ?? { goToBaul: () => {}, baulVisible: false };
}

interface TabDef {
  id: TabId;
  label: string;
  icon: ComponentType<{ className?: string }>;
  isConfig: boolean;
}

const TABS: TabDef[] = [
  // HU #12967 — productos de la suite encendidos para la compañía (estado real, al instante, sin «Guardar todo»).
  { id: "productos", label: "Productos", icon: iconoComo("rejilla"), isConfig: false },
  { id: "tramites", label: "Trámites", icon: iconoComo("tramites"), isConfig: true },
  { id: "config", label: "Configuración Empresa", icon: iconoComo("empresas"), isConfig: true },
  // HU #10904 (Feature #10852) — directorio de representantes legales de las compañías representadas.
  // Escrituras y firma/identidad se gestionan desde la ficha de cada representante (no hay baúl
  // suelto ni sección hermana de escrituras en esta pestaña).
  { id: "representantes", label: "Representantes legales", icon: iconoComo("usuarios"), isConfig: false },
  // HU #11202 (Feature #11190) — los mandatarios los registra la COMPAÑÍA y elige en cuáles de sus
  // organismos aplican. Antes vivían en el perfil de cada organismo de tránsito, que era quien elegía
  // compañías: el mandatario es de la empresa, no del organismo.
  { id: "mandatarios", label: "Mandatarios", icon: iconoComo("persona"), isConfig: false },
  // Gestión de usuarios del tenant compañía (SuperAdmin); invite force AdminCompany.
  { id: "usuarios", label: "Usuarios", icon: iconoComo("usuarios"), isConfig: false },
  // HU #14068 (Épica #14021) — integraciones externas de la compañía (Persona Natural); solo SuperAdmin: la ficha
  // inyecta el slot solo para él, y sin slot la pestaña no aparece.
  { id: "integraciones", label: "Integraciones externas", icon: iconoComo("integraciones"), isConfig: false },
  // HU #15299 (Épica #15203) — lo que FLIT cobra a la compañía por tipo de trámite y año; solo SuperAdmin, por slot.
  { id: "servicio-flit", label: "Servicio FLIT", icon: iconoComo("pesos"), isConfig: false },
  // HU #14768 (Feature #14766) — NITs monitoreados y frecuencia de consulta de Comparendos; solo SuperAdmin y con el
  // producto encendido: la ficha inyecta el slot solo entonces, y sin slot la pestaña no aparece.
  { id: "comparendos", label: "Comparendos", icon: iconoComo("consulta"), isConfig: false },
  // Cabeza Marca Blanca: la tabla de clientes y la identidad de marca (con su dominio) eran cajas
  // apiladas bajo las pestañas, visibles en cualquiera; ahora son pestañas propias (solo con slot).
  { id: "hijos", label: "Clientes hijos", icon: iconoComo("integraciones"), isConfig: false },
  { id: "marca", label: "Identidad de marca", icon: iconoComo("destello"), isConfig: false },
  { id: "historial", label: "Historial de Cambios", icon: iconoComo("reloj"), isConfig: false },
];

export interface CompanyConfigTabsProps {
  settings: TenantSettings;
  /** Persiste la configuración. Debe lanzar ApiValidationError (con `errors[]`) en 422. */
  onSaveSettings: (update: TenantSettingsUpdate) => Promise<void>;
  whitelistSlot?: ReactNode;
  /** Tabla consolidada de Organismos de Tránsito: grant + bloqueos + restricciones de
   *  consulta scoped por OT (HU #10194 — consolidación; endpoints propios, fuera del PUT
   *  atómico de settings). */
  otSlot?: ReactNode;
  auditSlot?: ReactNode;
  /**
   * HU #10904 — pestaña de representantes legales (directorio). Firma e identidad
   * viven en la ficha de cada persona; las escrituras bajo cada NIT del acordeón.
   */
  legalRepresentativesSlot?: ReactNode;
  /** HU #11202 — mandatarios de la compañía y los organismos donde aplican. */
  mandatariosSlot?: ReactNode;
  /** Tab Usuarios scoped al tenant de la ficha (SuperAdmin). */
  usuariosSlot?: ReactNode;
  /** HU #14068 — integraciones externas de la compañía (solo SuperAdmin). Sin slot, la pestaña no aparece. */
  integracionesSlot?: ReactNode;
  /**
   * HU #15299 — valores del servicio FLIT (solo SuperAdmin). Sin slot, la pestaña no aparece. Se monta en la primera visita
   * y después se oculta sin desmontarse, para conservar lo que no se ha guardado.
   */
  servicioFlitSlot?: ReactNode;
  /** HU #14768 — NITs y frecuencia de consulta de Comparendos (SuperAdmin con el producto encendido). Sin slot, no aparece. */
  comparendosSlot?: ReactNode;
  /** HU #14768 — avisa los productos de la compañía cada vez que la pestaña Productos los lee o los cambia. */
  onProductsChange?: (products: TenantProduct[]) => void;
  /** Avisa la pestaña visible (para que la página oculte avisos que solo aplican a las pestañas con «Guardar todo»). */
  onTabChange?: (tabId: string) => void;
  /** Cabeza Marca Blanca: tabla de clientes hijos. Sin slot, la pestaña no aparece. */
  childrenSlot?: ReactNode;
  /** Cabeza Marca Blanca: identidad de marca y dominio de la red, en una misma vista. Sin slot, no aparece. */
  brandingSlot?: ReactNode;
  /**
   * HU #11062 — compañía que se está configurando. Se rotula por ENCIMA de la barra de pestañas para
   * que sobreviva al cambio de pestaña, y se repite en la confirmación de guardado. `null` mientras
   * se resuelve (o si la identidad no se pudo cargar): la pantalla sigue funcionando sin el rótulo.
   */
  company?: { razonSocial: string; nit: string } | null;
  /**
   * HU #12710 — Administrador de Compañía (también el de una cabeza de red): solo Representantes
   * legales y Mandatarios, y abre en Representantes. El resto de secciones es del SuperAdmin; la API
   * también las rechaza, esto solo evita ofrecer pestañas que responderían 403. Si el consumidor
   * inyecta `usuariosSlot` (la cabeza administrando una hija), Usuarios se conserva.
   */
  restrictedToRepresentatives?: boolean;
  /**
   * HU #13401 (Feature #13398) — muestra el interruptor «Generación de improntas» en la pestaña
   * Trámites. Solo el Super Admin lo recibe en `true`; por defecto queda oculto.
   */
  canConfigureImprontas?: boolean;
}

/** HU #12710 — pestañas que conserva el Administrador de Compañía. */
export const REPRESENTATIVE_TABS: readonly TabId[] = ["representantes", "mandatarios"];

export function CompanyConfigTabs({
  settings,
  onSaveSettings,
  whitelistSlot,
  otSlot,
  auditSlot,
  legalRepresentativesSlot,
  mandatariosSlot,
  usuariosSlot,
  integracionesSlot,
  servicioFlitSlot,
  comparendosSlot,
  onProductsChange,
  onTabChange,
  childrenSlot,
  brandingSlot,
  company,
  restrictedToRepresentatives = false,
  canConfigureImprontas = false,
}: CompanyConfigTabsProps) {
  const [tab, setTab] = useState<TabId>(restrictedToRepresentatives ? "representantes" : "productos");
  // Usuarios solo si el consumidor inyecta el slot (SuperAdmin en ficha compañía).
  // HU #12710 — restringido: solo Representantes y Mandatarios (una pestaña fuera de la lista, aunque
  // se fije por estado, recae en la primera visible).
  const visibleTabs = useMemo(
    () =>
      TABS.filter((t) =>
        restrictedToRepresentatives
          ? REPRESENTATIVE_TABS.includes(t.id) || (t.id === "usuarios" && Boolean(usuariosSlot))
          : (t.id !== "usuarios" || Boolean(usuariosSlot)) &&
            (t.id !== "integraciones" || Boolean(integracionesSlot)) &&
            (t.id !== "servicio-flit" || Boolean(servicioFlitSlot)) &&
            (t.id !== "comparendos" || Boolean(comparendosSlot)) &&
            (t.id !== "hijos" || Boolean(childrenSlot)) &&
            (t.id !== "marca" || Boolean(brandingSlot)),
      ),
    [restrictedToRepresentatives, usuariosSlot, integracionesSlot, servicioFlitSlot, comparendosSlot, childrenSlot, brandingSlot],
  );
  const [form, setForm] = useState<SettingsForm>(() => formFromSettings(settings));
  // Línea base (última configuración guardada) para detectar cambios; se actualiza al guardar.
  const [initialForm, setInitialForm] = useState<SettingsForm>(() => formFromSettings(settings));
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [errorBanner, setErrorBanner] = useState<string | null>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [confirmPhase, setConfirmPhase] = useState<SaveConfigPhase>("confirm");
  const [confirmError, setConfirmError] = useState<string | null>(null);

  const baseId = useId();
  const tabRefs = useRef<Array<HTMLButtonElement | null>>([]);

  const patch = (p: Partial<SettingsForm>) => setForm((f) => ({ ...f, ...p }));

  const changes = useMemo(() => diffSettings(initialForm, form), [initialForm, form]);
  const pendingChangeCount = useMemo(
    () => changes.reduce((n, g) => n + g.items.length, 0),
    [changes],
  );

  // "Guardar todo" no persiste directo: abre la confirmación con el resumen de cambios.
  const openConfirm = () => {
    setConfirmError(null);
    setConfirmPhase("confirm");
    setConfirmOpen(true);
  };

  const closeConfirm = () => setConfirmOpen(false);

  // Persiste tras la confirmación. El guardado es atómico: un único PUT con todos los campos.
  const doSave = async () => {
    setConfirmError(null);
    setConfirmPhase("saving");
    setErrorBanner(null);
    setFieldErrors({});
    try {
      await onSaveSettings(formToUpdate(form));
      setInitialForm(form); // nueva línea base: ya no quedan cambios pendientes
      setConfirmPhase("success");
    } catch (error) {
      const errors = (error as { errors?: { field: string; message: string }[] })?.errors;
      if (Array.isArray(errors) && errors.length > 0) {
        const mapped: Record<string, string> = {};
        for (const e of errors) {
          mapped[e.field] = e.message;
          if (e.field === "destinatariosNotificacion.extraEmail") {
            mapped.extraEmail = e.message;
          }
        }
        setFieldErrors(mapped);
        setErrorBanner("Revisa los campos marcados: hay valores inválidos.");
        // Cierra la confirmación para revelar los campos marcados bajo las pestañas.
        setConfirmOpen(false);
        setConfirmPhase("confirm");
      } else {
        setConfirmPhase("confirm");
        setConfirmError("No se pudo guardar la configuración. Intenta de nuevo.");
      }
    }
  };

  // Si la pestaña activa deja de existir (p. ej. Usuarios sin slot inyectado), recae en la primera.
  const currentTab = visibleTabs.find((t) => t.id === tab) ?? visibleTabs[0];
  const activeTabId = currentTab.id;
  const [servicioFlitVisitado, setServicioFlitVisitado] = useState(false);
  if (activeTabId === "servicio-flit" && !servicioFlitVisitado) setServicioFlitVisitado(true);
  useEffect(() => {
    onTabChange?.(activeTabId);
  }, [activeTabId, onTabChange]);

  // Navegación por teclado del tablist (patrón APG): ←/→ recorren con vuelta, Inicio/Fin saltan a los extremos.
  const onTabKeyDown = (e: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const last = visibleTabs.length - 1;
    const next =
      e.key === "ArrowRight" ? (index === last ? 0 : index + 1)
      : e.key === "ArrowLeft" ? (index === 0 ? last : index - 1)
      : e.key === "Home" ? 0
      : e.key === "End" ? last
      : null;
    if (next === null) return;
    e.preventDefault();
    setTab(visibleTabs[next].id);
    tabRefs.current[next]?.focus();
  };

  return (
    <div className="flex flex-1 flex-col gap-4">
      {/* Identidad de compañía + «Guardar todo» a la derecha (PUT atómico de settings). */}
      {(company || currentTab?.isConfig) && (
        <header
          className={`flex flex-wrap items-center justify-between gap-x-4 gap-y-2 rounded-[14px] border border-border bg-card px-4 py-3 shadow-[var(--shadow-card)] ${
            currentTab?.isConfig ? "sticky top-0 z-20" : ""
          }`}
          aria-label="Compañía en configuración"
        >
          <div className="flex min-w-0 flex-wrap items-baseline gap-x-3 gap-y-1">
            {company ? (
              <>
                <span className="text-xs font-semibold uppercase tracking-wider opacity-70">
                  Configurando
                </span>
                <span className="text-sm font-bold text-flit-primary">
                  {company.razonSocial}
                </span>
                <span className="text-xs opacity-70">NIT {company.nit}</span>
              </>
            ) : (
              <span className="text-xs opacity-60">Configuración de compañía</span>
            )}
          </div>

          {currentTab?.isConfig && (
            <div className="flex shrink-0 flex-wrap items-center gap-3">
              {pendingChangeCount > 0 && (
                <>
                  <StatusBadge
                    tone="warning"
                    ariaLabel={`Cambios sin guardar: ${pendingChangeCount}`}
                    label={
                      <span className="inline-flex items-center gap-1">
                        <Icono nombre="alerta" className="h-3.5 w-3.5" />
                        Cambios sin guardar
                      </span>
                    }
                  />
                  <span className="hidden text-xs font-medium opacity-70 sm:inline">
                    {pendingChangeCount} cambio{pendingChangeCount === 1 ? "" : "s"} pendiente
                    {pendingChangeCount === 1 ? "" : "s"}
                  </span>
                </>
              )}
              <button
                type="button"
                onClick={openConfirm}
                disabled={confirmOpen}
                aria-describedby={pendingChangeCount === 0 ? `${baseId}-sin-cambios` : undefined}
                title={pendingChangeCount === 0 ? "No hay cambios por guardar" : undefined}
                className={`flex items-center gap-2 rounded-full px-5 py-2 text-sm font-semibold text-white transition focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand disabled:opacity-60 ${
                  pendingChangeCount === 0 ? "opacity-60" : ""
                }`}
                style={{ background: "var(--gradient-action)" }}
              >
                Guardar todo
              </button>
              {pendingChangeCount === 0 && (
                <span id={`${baseId}-sin-cambios`} className="sr-only">
                  No hay cambios por guardar
                </span>
              )}
            </div>
          )}
        </header>
      )}

      <div
        className={PESTANAS_LISTA_CLS}
        role="tablist"
        aria-label="Secciones de la compañía"
      >
        {visibleTabs.map((t, i) => {
          const Icon = t.icon;
          const active = activeTabId === t.id;
          return (
            <button
              key={t.id}
              ref={(el) => {
                tabRefs.current[i] = el;
              }}
              id={`${baseId}-tab-${t.id}`}
              type="button"
              role="tab"
              aria-selected={active}
              aria-controls={`${baseId}-panel`}
              tabIndex={active ? 0 : -1}
              onClick={() => setTab(t.id)}
              onKeyDown={(e) => onTabKeyDown(e, i)}
              className={pestanaClass(active, "relative shrink-0 gap-2")}
            >
              <Icon className="h-3.5 w-3.5" aria-hidden />
              {t.label}
            </button>
          );
        })}
      </div>

      {errorBanner && (
        <div
          role="alert"
          aria-live="polite"
          className="rounded-xl border px-4 py-3 text-xs font-medium"
          style={{ borderColor: "var(--destructive)", color: "var(--destructive)" }}
        >
          {errorBanner}
        </div>
      )}

      <div
        role="tabpanel"
        id={`${baseId}-panel`}
        aria-labelledby={`${baseId}-tab-${activeTabId}`}
        className="flex-1"
      >
        {activeTabId === "productos" && <ProductosTab tenantId={settings.tenantId} onProductsChange={onProductsChange} />}
        {activeTabId === "tramites" && (
          <TramitesTab
            form={form}
            onChange={patch}
            fieldErrors={fieldErrors}
            whitelistSlot={whitelistSlot}
            showImprontas={canConfigureImprontas && !restrictedToRepresentatives}
          />
        )}
        {activeTabId === "config" && (
          <ConfiguracionEmpresaTab
            form={form}
            onChange={patch}
            otSlot={otSlot}
            fieldErrors={fieldErrors}
          />
        )}
        {activeTabId === "representantes" && legalRepresentativesSlot}
        {activeTabId === "mandatarios" && mandatariosSlot}
        {activeTabId === "usuarios" && usuariosSlot}
        {activeTabId === "integraciones" && integracionesSlot}
        {servicioFlitVisitado && servicioFlitSlot && (
          <div hidden={activeTabId !== "servicio-flit"}>{servicioFlitSlot}</div>
        )}
        {activeTabId === "comparendos" && comparendosSlot}
        {activeTabId === "hijos" && childrenSlot}
        {activeTabId === "marca" && brandingSlot}
        {activeTabId === "historial" && auditSlot}
      </div>

      {confirmOpen && (
        <SaveConfigDialog
          changes={changes}
          phase={confirmPhase}
          error={confirmError}
          company={company}
          onConfirm={doSave}
          onCancel={closeConfirm}
          onClose={closeConfirm}
        />
      )}
    </div>
  );
}
