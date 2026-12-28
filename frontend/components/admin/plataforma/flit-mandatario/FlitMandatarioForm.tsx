"use client";

import { useState, type FormEvent, type ReactNode } from "react";
import { buttonClass } from "@flit/ui/Button";
import { Modal } from "@/components/atom/Modal";
import { FechaCalendario } from "@/components/admin/companies/mandate-signers/FechaCalendario";
import {
  createFlitMandateSigner,
  updateFlitMandateSigner,
  type FlitMandateSigner,
  type FlitMandateSignerBody,
} from "@/lib/api/admin-flit-mandate-signers";
import { ApiError, ApiValidationError } from "@/lib/api/types";
import { codigoDeError, SIN_PLATAFORMA } from "@/lib/plataforma/mandatario-flit";

const DOC_TYPES = ["CC", "CE", "PA", "PPT"];
const CORREO = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const INPUT_CLS =
  "w-full rounded-xl border bg-card px-3 py-2 text-xs outline-none focus:border-flit-brand focus-visible:ring-2 focus-visible:ring-flit-brand/30";
const FORM_ID = "flit-mandatario-form";

type Campo = "fullName" | "documentNumber" | "email" | "validFrom" | "validTo";

export function FlitMandatarioForm({
  editing,
  onSaved,
  onClose,
}: {
  editing: FlitMandateSigner | null;
  onSaved: (signer: FlitMandateSigner) => void;
  onClose: () => void;
}) {
  const [fullName, setFullName] = useState(editing?.fullName ?? "");
  const [documentType, setDocumentType] = useState(editing?.documentType ?? "CC");
  const [documentNumber, setDocumentNumber] = useState(editing?.documentNumber ?? "");
  const [email, setEmail] = useState(editing?.email ?? "");
  const [porRango, setPorRango] = useState(editing?.validityKind === "range");
  const [validFrom, setValidFrom] = useState(editing?.validFrom ?? "");
  const [validTo, setValidTo] = useState(editing?.validTo ?? "");
  const [errores, setErrores] = useState<Partial<Record<Campo, string>>>({});
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const limpiar = (campo: Campo) => setErrores((prev) => ({ ...prev, [campo]: undefined }));

  const validar = () => {
    const next: Partial<Record<Campo, string>> = {};
    if (!fullName.trim()) next.fullName = "Escribe el nombre completo.";
    if (!documentNumber.trim()) next.documentNumber = "Escribe el número de documento.";
    if (!CORREO.test(email.trim())) next.email = "Escribe un correo válido.";
    if (porRango && !validFrom) next.validFrom = "Elige la fecha de inicio.";
    if (porRango && !validTo) next.validTo = "Elige la fecha de fin.";
    else if (porRango && validFrom && validTo < validFrom) {
      next.validTo = "La fecha de fin no puede ser anterior a la de inicio.";
    }
    setErrores(next);
    return Object.keys(next).length === 0;
  };

  const guardar = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    setError(null);
    if (!validar()) return;
    const body: FlitMandateSignerBody = {
      fullName: fullName.trim(),
      documentType,
      documentNumber: documentNumber.trim(),
      email: email.trim(),
      signerModel: "natural",
      signatureMethod: "biometria",
      validityKind: porRango ? "range" : "fixed",
      validFrom: porRango ? validFrom : null,
      validTo: porRango ? validTo : null,
    };
    setSaving(true);
    try {
      onSaved(editing ? await updateFlitMandateSigner(editing.id, body) : await createFlitMandateSigner(body));
    } catch (err) {
      if (err instanceof ApiValidationError && err.errors.length > 0) {
        setErrores(Object.fromEntries(err.errors.map((e) => [e.field, e.message])));
        setError(err.errors.map((e) => e.message).join(" "));
      } else if (codigoDeError(err) === "mandatario_flit_duplicado") {
        setError("Ya existe un Mandatario de FLIT con esa identificación. No se creó otra ficha.");
      } else if (codigoDeError(err) === "plataforma_sin_compania") {
        setError(SIN_PLATAFORMA);
      } else if (err instanceof ApiError && err.status === 403) {
        setError("No tienes permiso para administrar el Mandatario de FLIT.");
      } else {
        setError("No se pudo guardar. Inténtalo de nuevo.");
      }
    } finally {
      setSaving(false);
    }
  };

  const campo = (id: Campo, label: string, control: (props: object) => ReactNode) => (
    <div>
      <label htmlFor={`flit-${id}`} className="mb-1.5 block text-xs font-semibold">
        {label}
      </label>
      {control({
        id: `flit-${id}`,
        className: INPUT_CLS,
        "aria-invalid": errores[id] ? true : undefined,
        "aria-describedby": errores[id] ? `flit-${id}-error` : undefined,
      })}
      <ErrorCampo id={`flit-${id}-error`} mensaje={errores[id]} />
    </div>
  );

  return (
    <Modal
      open
      icono="persona"
      title={editing ? "Editar Mandatario de FLIT" : "Crear Mandatario de FLIT"}
      onClose={onClose}
      busy={saving}
      size="md"
      footer={
        <div className="space-y-2">
          {error && (
            <p className="text-xs leading-tight text-destructive" role="alert">
              {error}
            </p>
          )}
          <div className="flex flex-wrap items-center justify-end gap-2">
            <button
              type="button"
              onClick={onClose}
              disabled={saving}
              className={buttonClass({ variant: "secondary", size: "sm" })}
            >
              Cancelar
            </button>
            <button type="submit" form={FORM_ID} disabled={saving} className={buttonClass({ size: "sm" })}>
              {saving ? "Guardando…" : "Guardar"}
            </button>
          </div>
        </div>
      }
    >
      <form id={FORM_ID} noValidate onSubmit={(e) => void guardar(e)} className="space-y-3">
        <p className="text-xs leading-tight text-muted-foreground">
          Persona natural que pertenece a FLIT. Firma con validación de identidad.
        </p>
        {campo("fullName", "Nombre completo", (props) => (
          <input
            {...props}
            type="text"
            maxLength={200}
            value={fullName}
            onChange={(e) => {
              setFullName(e.target.value);
              limpiar("fullName");
            }}
          />
        ))}
        <div className="grid gap-3 sm:grid-cols-[10rem_1fr]">
          <div>
            <label htmlFor="flit-documentType" className="mb-1.5 block text-xs font-semibold">
              Tipo de documento
            </label>
            <select
              id="flit-documentType"
              value={documentType}
              onChange={(e) => setDocumentType(e.target.value)}
              className={INPUT_CLS}
            >
              {DOC_TYPES.map((t) => (
                <option key={t} value={t}>
                  {t}
                </option>
              ))}
            </select>
          </div>
          {campo("documentNumber", "Número de documento", (props) => (
            <input
              {...props}
              type="text"
              maxLength={50}
              value={documentNumber}
              onChange={(e) => {
                setDocumentNumber(e.target.value);
                limpiar("documentNumber");
              }}
            />
          ))}
        </div>
        {campo("email", "Correo (obligatorio)", (props) => (
          <input
            {...props}
            type="email"
            maxLength={200}
            value={email}
            onChange={(e) => {
              setEmail(e.target.value);
              limpiar("email");
            }}
          />
        ))}
        <fieldset className="space-y-2">
          <legend className="mb-1.5 text-xs font-semibold">Vigencia</legend>
          <div className="flex flex-wrap gap-4 text-xs">
            {[
              { rango: false, label: "Fija" },
              { rango: true, label: "Rango de fechas" },
            ].map((opcion) => (
              <label key={opcion.label} className="flex min-h-8 items-center gap-1.5">
                <input
                  type="radio"
                  name="flit-vigencia"
                  checked={porRango === opcion.rango}
                  onChange={() => setPorRango(opcion.rango)}
                />
                {opcion.label}
              </label>
            ))}
          </div>
          {porRango && (
            <div className="grid min-w-0 gap-3 sm:grid-cols-2">
              <div>
                <FechaCalendario
                  id="flit-validFrom"
                  label="Fecha de inicio"
                  value={validFrom}
                  invalid={!!errores.validFrom}
                  describedBy={errores.validFrom ? "flit-validFrom-error" : undefined}
                  onChange={(iso) => {
                    setValidFrom(iso);
                    limpiar("validFrom");
                  }}
                />
                <ErrorCampo id="flit-validFrom-error" mensaje={errores.validFrom} />
              </div>
              <div>
                <FechaCalendario
                  id="flit-validTo"
                  label="Fecha de fin"
                  value={validTo}
                  invalid={!!errores.validTo}
                  describedBy={errores.validTo ? "flit-validTo-error" : undefined}
                  onChange={(iso) => {
                    setValidTo(iso);
                    limpiar("validTo");
                  }}
                />
                <ErrorCampo id="flit-validTo-error" mensaje={errores.validTo} />
              </div>
            </div>
          )}
        </fieldset>
      </form>
    </Modal>
  );
}

function ErrorCampo({ id, mensaje }: { id: string; mensaje?: string }) {
  if (!mensaje) return null;
  return (
    <p id={id} className="mt-1 text-xs leading-tight text-destructive">
      {mensaje}
    </p>
  );
}
