"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { EncabezadoFiltrable } from "@/components/atom/FiltroColumna";
import { TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { useToast } from "@/components/admin/Toast";
import {
  parseAndValidateEmailsInput,
  procedureMessagesApi,
  ProcedureMessagesApiError,
  type ProcedureMessageSettingsSnapshot,
  type TransitOfficeMessageRecipientItem,
} from "@/lib/api/procedure-messages";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

const COLUMNAS_ORGANISMOS: ColumnaFiltro[] = [
  { id: "codigo", label: "Código", tipo: "texto" },
  { id: "nombre", label: "Organismo", tipo: "texto" },
  { id: "ubicacion", label: "Ciudad / Departamento", tipo: "texto" },
  {
    id: "estadoCorreos",
    label: "Estado",
    tipo: "seleccion",
    opciones: [
      { value: "CONFIGURADO", label: "Con correos" },
      { value: "SIN_CORREO", label: "Sin correo" },
    ],
  },
];

const PAGE_SIZE = 15;

function ubicacionDe(o: TransitOfficeMessageRecipientItem): string {
  return [o.cityName, o.departmentName].filter(Boolean).join(" · ") || "—";
}

function formatEmailsList(emails: string[]): string {
  return emails.join(", ");
}

/**
 * Épica #14775 (HU 1.3) — Pantalla de administración global del muro de mensajes por trámite.
 * Permite al SuperAdmin configurar:
 * - Correos de notificación del SuperAdmin (separados por coma)
 * - Límite global de caracteres por mensaje (1..5000)
 * - Correos de notificación por cada organismo de tránsito (con filtros por columna estándar FLIT)
 */
export function ConfiguracionMensajesView() {
  const { show } = useToast();

  const [snapshot, setSnapshot] = useState<ProcedureMessageSettingsSnapshot | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveMessage, setSaveMessage] = useState<string | null>(null);

  // Estado editable preservado al filtrar/paginar
  const [superAdminEmailsInput, setSuperAdminEmailsInput] = useState("");
  const [maxCharactersInput, setMaxCharactersInput] = useState("1000");
  const [officeDrafts, setOfficeDrafts] = useState<Record<string, string>>({});
  const [page, setPage] = useState(1);

  const filtros = useTablaFiltros({
    columnas: COLUMNAS_ORGANISMOS,
    onCambio: () => setPage(1),
  });

  const [reloadKey, setReloadKey] = useState(0);

  const hydrateFromSnapshot = useCallback((data: ProcedureMessageSettingsSnapshot) => {
    setSnapshot(data);
    setSuperAdminEmailsInput(formatEmailsList(data.superAdminEmails));
    setMaxCharactersInput(String(data.maxCharacters));
    const drafts: Record<string, string> = {};
    for (const office of data.transitOffices) {
      drafts[office.transitOfficeId] = formatEmailsList(office.emails);
    }
    setOfficeDrafts(drafts);
  }, []);

  const cargar = useCallback(() => {
    setLoading(true);
    setError(null);
    setSaveMessage(null);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let cancelled = false;
    const run = async () => {
      try {
        const data = await procedureMessagesApi.getSettings();
        if (!cancelled) hydrateFromSnapshot(data);
      } catch (e) {
        if (!cancelled) {
          setError(
            e instanceof Error
              ? e.message
              : "No se pudo cargar la configuración de mensajes.",
          );
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void run();
    return () => {
      cancelled = true;
    };
  }, [hydrateFromSnapshot, reloadKey]);

  // Validación cliente en vivo
  const superAdminParsed = useMemo(
    () => parseAndValidateEmailsInput(superAdminEmailsInput),
    [superAdminEmailsInput],
  );

  const maxCharsNum = Number(maxCharactersInput.trim());
  const maxCharsValid =
    maxCharactersInput.trim() !== "" &&
    Number.isInteger(maxCharsNum) &&
    maxCharsNum >= 1 &&
    maxCharsNum <= 5000;

  const officeValidations = useMemo(() => {
    const map: Record<string, { emails: string[]; invalid: string[] }> = {};
    for (const [officeId, raw] of Object.entries(officeDrafts)) {
      map[officeId] = parseAndValidateEmailsInput(raw);
    }
    return map;
  }, [officeDrafts]);

  const totalInvalidOffices = useMemo(
    () =>
      Object.values(officeValidations).filter((v) => v.invalid.length > 0).length,
    [officeValidations],
  );

  const hasValidationErrors =
    superAdminParsed.invalid.length > 0 || !maxCharsValid || totalInvalidOffices > 0;

  // Organismos filtrados con estándar FLIT (AND entre buscador y encabezados filtrables)
  const offices = useMemo(() => snapshot?.transitOffices ?? [], [snapshot]);

  const filteredOffices = useMemo(
    () =>
      filtrarFilas(offices, filtros.condicionesTotales, filtros.busqueda, {
        columnas: {
          codigo: (o) => o.code,
          nombre: (o) => o.name,
          ubicacion: (o) => ubicacionDe(o),
          estadoCorreos: (o) => {
            const parsed = officeValidations[o.transitOfficeId];
            return (parsed?.emails.length ?? o.emails.length) > 0
              ? "CONFIGURADO"
              : "SIN_CORREO";
          },
        },
        busqueda: (o) => [
          o.code,
          o.name,
          o.cityName ?? "",
          o.departmentName ?? "",
          officeDrafts[o.transitOfficeId] ?? "",
        ],
      }),
    [offices, filtros.condicionesTotales, filtros.busqueda, officeValidations, officeDrafts],
  );

  const totalPages = Math.max(1, Math.ceil(filteredOffices.length / PAGE_SIZE));
  const currentPage = Math.min(page, totalPages);
  const pageOffices = useMemo(
    () =>
      filteredOffices.slice(
        (currentPage - 1) * PAGE_SIZE,
        currentPage * PAGE_SIZE,
      ),
    [filteredOffices, currentPage],
  );

  const officesConfiguredCount = useMemo(
    () =>
      offices.filter(
        (o) => (officeValidations[o.transitOfficeId]?.emails.length ?? 0) > 0,
      ).length,
    [offices, officeValidations],
  );

  const isDirty = useMemo(() => {
    if (!snapshot) return false;
    if (maxCharactersInput.trim() !== String(snapshot.maxCharacters)) return true;
    const baseSa = formatEmailsList(snapshot.superAdminEmails);
    if (superAdminEmailsInput.trim() !== baseSa.trim()) return true;
    for (const o of snapshot.transitOffices) {
      const current = (officeDrafts[o.transitOfficeId] ?? "").trim();
      const original = formatEmailsList(o.emails).trim();
      if (current !== original) return true;
    }
    return false;
  }, [snapshot, maxCharactersInput, superAdminEmailsInput, officeDrafts]);

  const handleDiscard = () => {
    if (!snapshot) return;
    hydrateFromSnapshot(snapshot);
    setSaveMessage(null);
  };

  const handleSave = async () => {
    if (!snapshot || hasValidationErrors || saving) return;

    setSaving(true);
    setSaveMessage(null);

    try {
      const changedOffices = snapshot.transitOffices
        .filter((o) => {
          const current = (officeDrafts[o.transitOfficeId] ?? "").trim();
          const original = formatEmailsList(o.emails).trim();
          return current !== original;
        })
        .map((o) => ({
          transitOfficeId: o.transitOfficeId,
          emails: officeValidations[o.transitOfficeId]?.emails ?? [],
        }));

      const updated = await procedureMessagesApi.updateSettings({
        superAdminEmails: superAdminParsed.emails,
        maxCharacters: maxCharsNum,
        transitOffices: changedOffices,
        rowVersion: snapshot.rowVersion,
      });

      hydrateFromSnapshot(updated);
      const okText = "Configuración de mensajes guardada correctamente.";
      setSaveMessage(okText);
      show(okText, "success");
    } catch (e) {
      const msg =
        e instanceof ProcedureMessagesApiError && e.details.length > 0
          ? e.details.join(" ")
          : e instanceof Error
            ? e.message
            : "No se pudo guardar la configuración.";
      setSaveMessage(msg);
      show(msg, "error");
    } finally {
      setSaving(false);
    }
  };

  // Estado 1: Cargando
  if (loading) {
    return (
      <div
        className="space-y-4"
        role="status"
        aria-live="polite"
        data-testid="config-mensajes-loading"
      >
        <div className="h-44 animate-pulse rounded-2xl border border-border bg-card p-6" />
        <div className="h-72 animate-pulse rounded-2xl border border-border bg-card p-6" />
        <span className="sr-only">Cargando configuración de mensajes…</span>
      </div>
    );
  }

  // Estado 2: Error
  if (error) {
    return (
      <div
        className="rounded-2xl border border-red-200 bg-red-50/70 p-6 text-sm text-red-900"
        role="alert"
        data-testid="config-mensajes-error"
      >
        <p className="font-semibold">No se pudo cargar la configuración de mensajes</p>
        <p className="mt-1 text-xs opacity-90">{error}</p>
        <button
          type="button"
          onClick={() => void cargar()}
          className="mt-4 inline-flex items-center gap-1.5 rounded-xl bg-[#162744] px-4 py-2 text-xs font-semibold text-white transition hover:bg-[#1e355c] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
        >
          Reintentar
        </button>
      </div>
    );
  }

  return (
    <div className="space-y-6" data-testid="config-mensajes-view">
      {/* Banner explicativo */}
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-[#DFE5ED] bg-[#EEF5FF] px-4 py-3 text-xs text-[#162744]">
        <div className="flex items-start gap-2.5">
          <Icono nombre="correo" className="mt-0.5 h-4 w-4 shrink-0 text-[#557EFF]" />
          <p className="m-0 leading-relaxed">
            Esta configuración aplica a <strong>todos los trámites radicados</strong> con muro de
            mensajes entre Organismos de Tránsito y Super Administrador. Si una contraparte no tiene
            correos configurados, los mensajes se publican normalmente en el muro sin enviar correo.
          </p>
        </div>
        <div className="flex items-center gap-2 text-[11px] font-semibold">
          <span className="rounded-full bg-white px-2.5 py-1 text-[#162744] shadow-xs">
            SuperAdmin: {superAdminParsed.emails.length} correo(s)
          </span>
          <span className="rounded-full bg-white px-2.5 py-1 text-[#162744] shadow-xs">
            Organismos con correo: {officesConfiguredCount}/{offices.length}
          </span>
        </div>
      </div>

      {/* Tarjeta 1: Parámetros globales */}
      <section
        aria-labelledby="config-mensajes-general-title"
        className="rounded-2xl border border-border bg-card p-5 shadow-xs"
      >
        <h2
          id="config-mensajes-general-title"
          className="text-sm font-bold text-[#162744]"
        >
          Parámetros globales del muro
        </h2>
        <p className="mt-1 text-xs text-muted-foreground">
          Define los buzones del equipo SuperAdmin que reciben aviso cuando un organismo publica un
          mensaje y el máximo de caracteres permitido por publicación.
        </p>

        <div className="mt-4 grid gap-4 md:grid-cols-3">
          <div className="md:col-span-2">
            <label
              htmlFor="superadmin-emails-input"
              className="block text-xs font-semibold text-[#162744]"
            >
              Correos de notificación del Super Administrador
            </label>
            <input
              id="superadmin-emails-input"
              type="text"
              value={superAdminEmailsInput}
              onChange={(e) => setSuperAdminEmailsInput(e.target.value)}
              placeholder="operaciones@flit.co, soporte@flit.co"
              aria-invalid={superAdminParsed.invalid.length > 0}
              aria-describedby="superadmin-emails-help"
              className="mt-1.5 w-full rounded-xl border border-border bg-background px-3 py-2 text-sm text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
            />
            <p id="superadmin-emails-help" className="mt-1 text-[11px] text-muted-foreground">
              Separa múltiples correos con coma (,). Todos los destinatarios se envían juntos en el
              encabezado Para.
            </p>
            {superAdminParsed.invalid.length > 0 ? (
              <p role="alert" className="mt-1 text-xs font-medium text-red-700">
                Correo(s) con formato inválido: {superAdminParsed.invalid.join(", ")}
              </p>
            ) : null}
          </div>

          <div>
            <label
              htmlFor="max-characters-input"
              className="block text-xs font-semibold text-[#162744]"
            >
              Límite de caracteres por mensaje
            </label>
            <input
              id="max-characters-input"
              type="number"
              min={1}
              max={5000}
              step={1}
              value={maxCharactersInput}
              onChange={(e) => setMaxCharactersInput(e.target.value)}
              aria-invalid={!maxCharsValid}
              aria-describedby="max-characters-help"
              className="mt-1.5 w-full rounded-xl border border-border bg-background px-3 py-2 text-sm text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
            />
            <p id="max-characters-help" className="mt-1 text-[11px] text-muted-foreground">
              Entero entre 1 y 5000 (por defecto 1000).
            </p>
            {!maxCharsValid ? (
              <p role="alert" className="mt-1 text-xs font-medium text-red-700">
                Debe ser un número entero entre 1 y 5000.
              </p>
            ) : null}
          </div>
        </div>
      </section>

      {/* Tarjeta 2: Correos por organismo de tránsito */}
      <section
        aria-labelledby="config-mensajes-ot-title"
        className="rounded-2xl border border-border bg-card p-5 shadow-xs"
      >
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <h2
              id="config-mensajes-ot-title"
              className="text-sm font-bold text-[#162744]"
            >
              Correos de notificación por Organismo de Tránsito
            </h2>
            <p className="mt-1 text-xs text-muted-foreground">
              Cuando el Super Administrador publique un mensaje en un trámite, se enviará correo a
              las direcciones configuradas para ese organismo.
            </p>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <label htmlFor="ot-search-input" className="sr-only">
              Buscar organismo de tránsito
            </label>
            <input
              id="ot-search-input"
              type="search"
              value={filtros.busqueda}
              onChange={(e) => {
                filtros.setBusqueda(e.target.value);
                setPage(1);
              }}
              placeholder="Buscar por código, organismo, ciudad o correo…"
              className="w-72 rounded-xl border border-border bg-background px-3 py-1.5 text-xs text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
            />
            {filtros.hayFiltros ? (
              <button
                type="button"
                onClick={filtros.limpiar}
                className="rounded-xl border border-border px-3 py-1.5 text-xs font-semibold text-[#162744] transition hover:bg-secondary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
              >
                Limpiar filtros
              </button>
            ) : null}
          </div>
        </div>

        {/* Estado 3: Vacío sin organismos */}
        {offices.length === 0 ? (
          <div
            className="mt-4 rounded-xl border border-dashed border-border p-8 text-center text-xs text-muted-foreground"
            data-testid="config-mensajes-empty"
          >
            No hay organismos de tránsito activos en el catálogo.
          </div>
        ) : filteredOffices.length === 0 && filtros.hayFiltros ? (
          <div className="mt-4">
            <TablaFiltrosVacio onLimpiar={filtros.limpiar} />
          </div>
        ) : (
          <div className="mt-4 overflow-x-auto rounded-xl border border-border">
            <table className="w-full border-collapse text-left text-xs">
              <thead>
                <tr className="border-b border-border bg-secondary/70 text-[11px] font-semibold uppercase tracking-wide text-[#475467]">
                  <th className="px-3 py-2.5">
                    <EncabezadoFiltrable filtros={filtros} columnaId="codigo">
                      Código
                    </EncabezadoFiltrable>
                  </th>
                  <th className="px-3 py-2.5">
                    <EncabezadoFiltrable filtros={filtros} columnaId="nombre">
                      Organismo
                    </EncabezadoFiltrable>
                  </th>
                  <th className="px-3 py-2.5">
                    <EncabezadoFiltrable filtros={filtros} columnaId="ubicacion">
                      Ciudad / Depto
                    </EncabezadoFiltrable>
                  </th>
                  <th className="px-3 py-2.5">
                    <EncabezadoFiltrable filtros={filtros} columnaId="estadoCorreos">
                      Estado
                    </EncabezadoFiltrable>
                  </th>
                  <th className="px-3 py-2.5">Correos de notificación (separados por coma)</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border">
                {pageOffices.map((office) => {
                  const raw = officeDrafts[office.transitOfficeId] ?? "";
                  const validation = officeValidations[office.transitOfficeId] ?? {
                    emails: [],
                    invalid: [],
                  };
                  const hasInvalid = validation.invalid.length > 0;
                  const count = validation.emails.length;
                  const inputId = `ot-emails-${office.transitOfficeId}`;

                  return (
                    <tr
                      key={office.transitOfficeId}
                      className="align-top transition hover:bg-secondary/30"
                    >
                      <td className="whitespace-nowrap px-3 py-2.5 font-mono text-[11px] font-semibold text-[#162744]">
                        {office.code}
                      </td>
                      <td className="px-3 py-2.5 font-medium text-[#162744]">
                        {office.name}
                      </td>
                      <td className="px-3 py-2.5 text-muted-foreground">
                        {ubicacionDe(office)}
                      </td>
                      <td className="whitespace-nowrap px-3 py-2.5">
                        {count > 0 ? (
                          <span className="inline-flex items-center rounded-full bg-[#EBF7DC] px-2 py-0.5 text-[11px] font-semibold text-[#2E5B12]">
                            {count} correo{count === 1 ? "" : "s"}
                          </span>
                        ) : (
                          <span className="inline-flex items-center rounded-full bg-secondary px-2 py-0.5 text-[11px] font-medium text-muted-foreground">
                            Sin correo
                          </span>
                        )}
                      </td>
                      <td className="min-w-[280px] px-3 py-2">
                        <label htmlFor={inputId} className="sr-only">
                          Correos para {office.name}
                        </label>
                        <input
                          id={inputId}
                          type="text"
                          value={raw}
                          onChange={(e) =>
                            setOfficeDrafts((prev) => ({
                              ...prev,
                              [office.transitOfficeId]: e.target.value,
                            }))
                          }
                          placeholder="radicacion@organismo.gov.co, lider@organismo.gov.co"
                          aria-invalid={hasInvalid}
                          className={`w-full rounded-lg border bg-background px-2.5 py-1.5 text-xs text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF] ${
                            hasInvalid ? "border-red-400" : "border-border"
                          }`}
                        />
                        {hasInvalid ? (
                          <p role="alert" className="mt-1 text-[11px] font-medium text-red-700">
                            Inválido: {validation.invalid.join(", ")}
                          </p>
                        ) : null}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}

        {/* Paginación cliente */}
        {filteredOffices.length > PAGE_SIZE ? (
          <div className="mt-3 flex items-center justify-between text-xs text-muted-foreground">
            <span>
              Mostrando {(currentPage - 1) * PAGE_SIZE + 1}–
              {Math.min(currentPage * PAGE_SIZE, filteredOffices.length)} de{" "}
              {filteredOffices.length} organismos
            </span>
            <div className="flex items-center gap-2">
              <button
                type="button"
                disabled={currentPage <= 1}
                onClick={() => setPage((p) => Math.max(1, p - 1))}
                className="rounded-lg border border-border px-2.5 py-1 text-xs font-semibold text-[#162744] disabled:opacity-40"
              >
                Anterior
              </button>
              <span className="font-semibold text-[#162744]">
                Página {currentPage} / {totalPages}
              </span>
              <button
                type="button"
                disabled={currentPage >= totalPages}
                onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                className="rounded-lg border border-border px-2.5 py-1 text-xs font-semibold text-[#162744] disabled:opacity-40"
              >
                Siguiente
              </button>
            </div>
          </div>
        ) : null}
      </section>

      {/* Barra de guardado */}
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-card px-5 py-3.5 shadow-xs">
        <div className="text-xs text-muted-foreground" aria-live="polite">
          {saveMessage ? (
            <span className="font-semibold text-[#162744]">{saveMessage}</span>
          ) : isDirty ? (
            <span>Tienes cambios pendientes por guardar.</span>
          ) : (
            <span>Sin cambios pendientes.</span>
          )}
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={handleDiscard}
            disabled={!isDirty || saving}
            className="rounded-xl border border-border px-4 py-2 text-xs font-semibold text-[#162744] transition hover:bg-secondary disabled:cursor-not-allowed disabled:opacity-45 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
          >
            Descartar cambios
          </button>
          <button
            type="button"
            onClick={() => void handleSave()}
            disabled={!isDirty || hasValidationErrors || saving}
            className="inline-flex items-center gap-1.5 rounded-xl bg-[#557EFF] px-4 py-2 text-xs font-semibold text-white transition hover:bg-[#3f68eb] disabled:cursor-not-allowed disabled:opacity-45 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#162744]"
          >
            {saving ? "Guardando…" : "Guardar cambios"}
          </button>
        </div>
      </div>
    </div>
  );
}
