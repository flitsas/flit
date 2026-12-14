"use client";

// Alcance de clientes de un usuario del OT: «Todos los clientes» (por defecto) o «Clientes específicos»
// (selector múltiple con buscador, mínimo 1). Lo usan «Editar usuario» y «Invitar usuario» del hub OT.

import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import {
  MultiSelectBuscable,
  type OpcionSeleccionable,
} from "@/components/atom/MultiSelectBuscable";
import {
  fetchOtClientCompanies,
  fetchOtUserClientScope,
  setOtUserClientScope,
  type OtClientCompany,
  type OtClientScopeInput,
  type OtClientScopeMode,
  type OtClientScopeSummary,
} from "@/lib/api/admin-ot-security";
import { ApiError } from "@/lib/api/types";
import {
  EditUserModal,
  type EditUserClientScopeSection,
  type EditUserModalProps,
} from "@/components/atom/modules/users/EditUserModal";

export const CLIENT_SCOPE_EMPTY_MESSAGE =
  "Elige al menos un cliente o vuelve a «Todos los clientes».";
export const CLIENT_SCOPE_EMPTY_RESTRICTED_MESSAGE = "Elige al menos un cliente.";
export const CLIENT_SCOPE_EMPTY_HINT = "Elige los clientes que podrá gestionar.";
export const CLIENT_SCOPE_ACTOR_RESTRICTED_NOTE =
  "Solo puedes asignar los clientes que tú gestionas.";
export const CLIENT_SCOPE_EXCEEDS_ACTOR_MESSAGE =
  "Solo puedes asignar clientes dentro de los que tú gestionas. Quita los que no te corresponden e inténtalo de nuevo.";
export const CLIENT_SCOPE_SELF_MESSAGE =
  "No puedes cambiar tu propio alcance de clientes. Pídeselo a otro administrador.";

/** Modos que la UI sabe enviar. Un valor distinto que llegue del servidor NO se asume «todos» (falla cerrado). */
export function isKnownClientScopeMode(mode: unknown): mode is OtClientScopeMode {
  return mode === "todos" || mode === "excepto_reservados" || mode === "especificos";
}

export const CLIENT_SCOPE_SAVED_MESSAGE = "Asignación de clientes guardada.";
export const CLIENT_SCOPE_UNKNOWN_LABEL = "Alcance no reconocido";

export const CLIENT_SCOPE_HELP: Record<OtClientScopeMode, string> = {
  todos: "Verá todos los clientes del organismo, también los reservados y los que se agreguen después.",
  excepto_reservados:
    "Verá los clientes que nadie tiene reservados, incluidos los que se agreguen después.",
  especificos: "Solo verá y gestionará los clientes elegidos: en bandeja, tablero, reportes y demás.",
};

/** Etiqueta corta del listado: «Todos los clientes», «Todos excepto reservados», «1 cliente» o «N clientes».
 *  Sin alcance informado = todos; un modo desconocido NO se muestra como «Todos» (falla cerrado). */
export function clientScopeLabel(scope?: OtClientScopeSummary | null): string {
  if (!scope) return "Todos los clientes";
  if (scope.mode === "todos") return "Todos los clientes";
  if (scope.mode === "excepto_reservados") return "Todos excepto reservados";
  if (scope.mode === "especificos") {
    return scope.clientCount === 1 ? "1 cliente" : `${scope.clientCount} clientes`;
  }
  return CLIENT_SCOPE_UNKNOWN_LABEL;
}

/** «Reservado por Ana» / «Reservado por Ana y 2 más» (+ nombres completos para el nombre accesible). */
export function reservationText(
  reservedBy: OtClientCompany["reservedBy"],
  excludeUserId?: string,
): { visible: string; full: string } | null {
  const others = (reservedBy ?? []).filter((r) => !excludeUserId || r.userId !== excludeUserId);
  if (others.length === 0) return null;
  const names = others.map((r) => r.name?.trim() ?? "").filter(Boolean);
  if (names.length === 0) {
    return { visible: "Reservado por otro usuario", full: "Reservado por otro usuario" };
  }
  const visible =
    others.length === 1
      ? `Reservado por ${names[0]}`
      : `Reservado por ${names[0] ?? "otro usuario"} y ${others.length - 1} más`;
  return { visible, full: `Reservado por ${names.join(", ")}` };
}

function codeOf(body: unknown): string | undefined {
  if (body && typeof body === "object") {
    const b = body as { error?: unknown; code?: unknown };
    if (typeof b.error === "string") return b.error;
    if (typeof b.code === "string") return b.code;
  }
  return undefined;
}

/** Mensaje claro para los errores del PUT de alcance. */
export function clientScopeErrorMessage(err: unknown): string {
  if (err instanceof ApiError) {
    const code = codeOf(err.body);
    if (code === "CLIENT_SCOPE_EMPTY") return CLIENT_SCOPE_EMPTY_MESSAGE;
    if (code === "CLIENT_SCOPE_INVALID_CLIENT") {
      return "Alguno de los clientes elegidos ya no pertenece a este organismo. Actualiza la lista e inténtalo de nuevo.";
    }
    if (code === "CLIENT_SCOPE_EXCEEDS_ACTOR") return CLIENT_SCOPE_EXCEEDS_ACTOR_MESSAGE;
    if (code === "CLIENT_SCOPE_SELF") return CLIENT_SCOPE_SELF_MESSAGE;
    if (err.status === 403) return "No tienes permiso para cambiar el alcance de clientes.";
  }
  return "No se pudo guardar el alcance de clientes. Inténtalo de nuevo.";
}

interface CompaniesState {
  options: OpcionSeleccionable[];
  loading: boolean;
  error: boolean;
  actorRestricted: boolean;
  /** Tipo de restricción del actor (solo con `actorRestricted`): sin dato = «especificos», el caso más restrictivo. */
  actorMode: OtClientScopeMode;
  reload: () => void;
}

function useOtClientCompanies(transitOfficeId: string, excludeUserId?: string): CompaniesState {
  const [options, setOptions] = useState<OpcionSeleccionable[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const [actorRestricted, setActorRestricted] = useState(false);
  const [actorMode, setActorMode] = useState<OtClientScopeMode>("especificos");
  const [tick, setTick] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial con AbortController
    setLoading(true);
    setError(false);
    fetchOtClientCompanies({ transitOfficeId }, controller.signal, excludeUserId)
      .then((res) => {
        if (controller.signal.aborted) return;
        setOptions(
          (res.items ?? []).map((c: OtClientCompany) => {
            const detalle = c.nit ? `NIT ${c.nit}` : undefined;
            const reserva = reservationText(c.reservedBy, excludeUserId);
            const base = detalle ? `${c.name} (${detalle})` : c.name;
            return {
              id: c.tenantId,
              label: c.name,
              detalle,
              codigo: c.nit ?? undefined,
              // «Reservado por» solo informa: nunca deshabilita la opción. Va en texto, no solo en color.
              nota: reserva?.visible,
              ariaLabel: reserva ? `${base}, ${reserva.full.charAt(0).toLowerCase()}${reserva.full.slice(1)}` : undefined,
            };
          }),
        );
        setActorRestricted(res.actorRestricted === true);
        setActorMode(res.actorScopeMode === "excepto_reservados" ? "excepto_reservados" : "especificos");
        setLoading(false);
      })
      .catch(() => {
        if (controller.signal.aborted) return;
        setError(true);
        setLoading(false);
      });
    return () => controller.abort();
  }, [transitOfficeId, excludeUserId, tick]);

  const reload = useCallback(() => setTick((t) => t + 1), []);
  return { options, loading, error, actorRestricted, actorMode, reload };
}

export interface ClientScopeValue {
  mode: OtClientScopeMode;
  selection: OpcionSeleccionable[];
}

export const CLIENT_SCOPE_DEFAULT: ClientScopeValue = { mode: "todos", selection: [] };

export function toClientScopeInput(value: ClientScopeValue): OtClientScopeInput {
  // HU #14967 AC2 — solo «especificos» lleva ids; «todos» y «excepto_reservados» omiten el campo
  // (no un arreglo vacío): el contrato pide no enviar clientes con esos modos.
  return value.mode === "especificos"
    ? { mode: value.mode, clientTenantIds: value.selection.map((s) => s.id) }
    : { mode: value.mode };
}

export function isClientScopeValid(value: ClientScopeValue): boolean {
  if (!isKnownClientScopeMode(value.mode)) return false;
  return value.mode !== "especificos" || value.selection.length > 0;
}

const SCOPE_RADIOS: { mode: OtClientScopeMode; label: string }[] = [
  { mode: "todos", label: "Todos los clientes" },
  { mode: "excepto_reservados", label: "Todos excepto reservados" },
  { mode: "especificos", label: "Clientes específicos" },
];

/** Radios + selector. Controlado: el estado vive en quien lo usa. */
export function ClientScopeFields({
  transitOfficeId,
  value,
  onChange,
  disabled = false,
  idPrefix,
  preferSpecificWhenRestricted = false,
  excludeUserId,
}: {
  transitOfficeId: string;
  value: ClientScopeValue;
  onChange: (next: ClientScopeValue) => void;
  disabled?: boolean;
  idPrefix: string;
  /** Invitar: si el actor es restringido, el valor por defecto pasa a «Clientes específicos». */
  preferSpecificWhenRestricted?: boolean;
  /** Editar: el usuario editado no se nombra como reservante de sus propios clientes. */
  excludeUserId?: string;
}) {
  const companies = useOtClientCompanies(transitOfficeId, excludeUserId);
  const name = `${idPrefix}-mode-${useId()}`;
  const restricted = companies.actorRestricted;
  const actorExceptReserved = restricted && companies.actorMode === "excepto_reservados";
  // Actor con lista: no entrega «Todos» ni «Todos excepto reservados». Actor «excepto reservados»: no entrega «Todos».
  const todosDisabled = restricted;
  const exceptoDisabled = restricted && !actorExceptReserved;
  const noteId = `${idPrefix}-restricted-note`;
  const helpId = `${idPrefix}-help`;

  const [touched, setTouched] = useState(false);
  const preselected = useRef(false);

  useEffect(() => {
    if (!preferSpecificWhenRestricted || !restricted) return;
    if (value.mode === "todos" || (exceptoDisabled && value.mode === "excepto_reservados")) {
      onChange({
        mode: actorExceptReserved ? "excepto_reservados" : "especificos",
        selection: value.selection,
      });
      return;
    }
    // Una sola compañía disponible: se preselecciona (una vez; la persona puede quitarla).
    if (
      !preselected.current &&
      !companies.loading &&
      companies.options.length === 1 &&
      value.selection.length === 0
    ) {
      preselected.current = true;
      onChange({ mode: "especificos", selection: [companies.options[0]] });
    }
  }, [
    preferSpecificWhenRestricted,
    restricted,
    actorExceptReserved,
    exceptoDisabled,
    value.mode,
    value.selection,
    onChange,
    companies.loading,
    companies.options,
  ]);
  const showEmpty = value.mode === "especificos" && value.selection.length === 0;

  return (
    <fieldset
      className="space-y-2"
      disabled={disabled}
      aria-describedby={isKnownClientScopeMode(value.mode) ? helpId : undefined}
    >
      <legend className="mb-1 block text-xs font-semibold">Clientes que gestiona</legend>
      <div className="flex flex-col gap-y-1 sm:flex-row sm:flex-wrap sm:gap-x-5 sm:gap-y-1.5">
        {SCOPE_RADIOS.map((r) => {
          const radioDisabled =
            r.mode === "todos" ? todosDisabled : r.mode === "excepto_reservados" ? exceptoDisabled : false;
          return (
            <label
              key={r.mode}
              className={`flex min-h-11 items-center gap-2 text-xs sm:min-h-0 ${radioDisabled ? "cursor-not-allowed opacity-70" : "cursor-pointer"}`}
            >
              <input
                type="radio"
                name={name}
                checked={value.mode === r.mode}
                disabled={radioDisabled}
                aria-describedby={radioDisabled ? noteId : undefined}
                onChange={() => {
                  setTouched(true);
                  onChange({ mode: r.mode, selection: value.selection });
                }}
                className="h-3.5 w-3.5 accent-flit-brand"
              />
              {r.label}
            </label>
          );
        })}
      </div>
      {restricted && (
        <p
          id={noteId}
          className="text-[10px] opacity-70"
          data-testid="client-scope-restricted-note"
        >
          {CLIENT_SCOPE_ACTOR_RESTRICTED_NOTE}
        </p>
      )}
      {value.mode === "especificos" && (
        <div className="space-y-1.5">
          <MultiSelectBuscable
            testId={`${idPrefix}-clientes`}
            grupo="Clientes"
            genero="m"
            opciones={companies.options}
            seleccion={value.selection}
            onChange={(selection) => {
              setTouched(true);
              onChange({ mode: "especificos", selection });
            }}
            buscarLabel="Buscar cliente por nombre o NIT"
            loading={companies.loading}
            error={companies.error}
            onRetry={companies.reload}
            textoVacio="Este organismo aún no tiene compañías cliente."
            textoCargando="Cargando clientes…"
            textoError="No se pudo cargar la lista de clientes."
            disabled={disabled}
            listaClassName="max-h-44"
            esqueletoCls="h-56"
          />
          {showEmpty && touched && !companies.loading && !companies.error && (
            <p
              role="alert"
              className="text-[10px] font-medium"
              style={{ color: "var(--destructive)" }}
            >
              {restricted ? CLIENT_SCOPE_EMPTY_RESTRICTED_MESSAGE : CLIENT_SCOPE_EMPTY_MESSAGE}
            </p>
          )}
          {showEmpty && !touched && !companies.loading && !companies.error && (
            <p className="text-[10px] opacity-70" data-testid="client-scope-empty-hint">
              {CLIENT_SCOPE_EMPTY_HINT}
            </p>
          )}
        </div>
      )}
      {isKnownClientScopeMode(value.mode) && (
        <p id={helpId} aria-live="polite" className="text-[10px] opacity-60" data-testid="client-scope-help">
          {CLIENT_SCOPE_HELP[value.mode]}
        </p>
      )}
    </fieldset>
  );
}

/** Estado + contenido de la sección «Clientes que gestiona» para «Editar usuario». */
export function useOtEditClientScope({
  userId,
  transitOfficeId,
  isSelf,
  enabled,
  onScopeSaved,
}: {
  userId: string;
  transitOfficeId: string;
  isSelf: boolean;
  enabled: boolean;
  /** Se llama cuando el alcance realmente se guardó (había cambios). */
  onScopeSaved?: () => void;
}): EditUserClientScopeSection {
  const [initial, setInitial] = useState<ClientScopeValue | null>(null);
  const [value, setValue] = useState<ClientScopeValue>(CLIENT_SCOPE_DEFAULT);
  const [loadError, setLoadError] = useState(false);
  const [tick, setTick] = useState(0);
  const uid = useId();

  useEffect(() => {
    if (isSelf || !enabled) return;
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial con AbortController
    setLoadError(false);
    setInitial(null);
    fetchOtUserClientScope(userId, { transitOfficeId }, controller.signal)
      .then((res) => {
        if (controller.signal.aborted) return;
        // Un modo que esta versión no conoce NO se asume «Todos»: se trata como error de carga (no se edita ni se envía).
        if (!isKnownClientScopeMode(res.mode)) {
          setLoadError(true);
          return;
        }
        const loaded: ClientScopeValue = {
          mode: res.mode,
          selection: (res.clients ?? []).map((c) => ({ id: c.tenantId, label: c.name })),
        };
        setInitial(loaded);
        setValue(loaded);
      })
      .catch(() => {
        if (!controller.signal.aborted) setLoadError(true);
      });
    return () => controller.abort();
  }, [userId, transitOfficeId, isSelf, enabled, tick]);

  const dirty = useMemo(() => {
    if (!initial) return false;
    if (initial.mode !== value.mode) return true;
    if (value.mode !== "especificos") return false;
    const a = new Set(initial.selection.map((s) => s.id));
    return a.size !== value.selection.length || value.selection.some((s) => !a.has(s.id));
  }, [initial, value]);

  const content = isSelf ? (
    <div className="space-y-1" data-testid="client-scope-self">
      <p className="text-xs font-semibold">Clientes que gestiona</p>
      <p className="text-[10px] opacity-60">{CLIENT_SCOPE_SELF_MESSAGE}</p>
    </div>
  ) : loadError ? (
    <div className="space-y-1" data-testid="client-scope-error">
      <p className="text-xs font-semibold">Clientes que gestiona</p>
      <div role="alert" className="flex items-center justify-between gap-2 text-xs">
        <span style={{ color: "var(--badge-danger-fg)" }}>
          No se pudo cargar el alcance de clientes.
        </span>
        <button
          type="button"
          className="rounded-full border px-3 py-1 font-semibold"
          onClick={() => setTick((t) => t + 1)}
        >
          Reintentar
        </button>
      </div>
    </div>
  ) : !initial ? (
    <div className="space-y-1" data-testid="client-scope-loading">
      <p className="text-xs font-semibold">Clientes que gestiona</p>
      <div role="status" className="h-20 animate-pulse rounded-xl border bg-secondary">
        <span className="sr-only">Cargando alcance de clientes…</span>
      </div>
    </div>
  ) : (
    <ClientScopeFields
      transitOfficeId={transitOfficeId}
      value={value}
      onChange={setValue}
      idPrefix={`eu-scope-${uid}`}
      excludeUserId={userId}
    />
  );

  return {
    content,
    canSave: isSelf || !dirty || isClientScopeValid(value),
    onSave: async () => {
      if (isSelf || !dirty) return;
      try {
        await setOtUserClientScope(userId, toClientScopeInput(value), { transitOfficeId });
        setInitial(value);
        onScopeSaved?.();
      } catch (err) {
        throw new Error(clientScopeErrorMessage(err));
      }
    },
  };
}

/**
 * «Editar usuario» del hub OT con la sección «Clientes que gestiona». Solo la ven Admin OT y Super Admin
 * (`canEditClientScope`); el Gestor OT con «Usuarios» delegado no. En la fila propia se explica por qué no se edita.
 */
export function OtEditUserModal({
  transitOfficeId,
  canEditClientScope,
  isSelf,
  onSaved,
  ...modalProps
}: Omit<EditUserModalProps, "clientScopeSection" | "onSaved"> & {
  transitOfficeId: string;
  canEditClientScope: boolean;
  isSelf: boolean;
  /** `scopeSaved`: en esta edición el alcance de clientes sí cambió (para elegir un único toast). */
  onSaved: (info: { scopeSaved: boolean }) => void;
}) {
  const scopeSaved = useRef(false);
  const section = useOtEditClientScope({
    userId: modalProps.user.id,
    transitOfficeId,
    isSelf,
    enabled: canEditClientScope,
    onScopeSaved: () => {
      scopeSaved.current = true;
    },
  });
  return (
    <EditUserModal
      {...modalProps}
      onSaved={() => onSaved({ scopeSaved: scopeSaved.current })}
      clientScopeSection={canEditClientScope ? section : undefined}
    />
  );
}
