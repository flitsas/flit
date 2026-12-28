"use client";

import { useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { buttonClass } from "@flit/ui/Button";
import { Modal } from "@/components/atom/Modal";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  getFlitMandateSigner,
  resendFlitMandateSignerIdentity,
  type FlitMandateSigner,
} from "@/lib/api/admin-flit-mandate-signers";
import {
  alcanceDeValidacion,
  codigoDeError,
  mensajeErrorReenvioFlit,
  mensajeReenvioFlit,
  presentarValidacionFlit,
} from "@/lib/plataforma/mandatario-flit";
import { FlitMandatarioCompanias } from "./FlitMandatarioCompanias";
import { vigenciaFlit } from "./vigencia";

export function FlitMandatarioFicha({
  signer,
  onChange,
  onClose,
}: {
  signer: FlitMandateSigner;
  /** La ficha trae datos más recientes (consulta al abrir o reenvío). */
  onChange: (signer: FlitMandateSigner) => void;
  onClose: () => void;
}) {
  const [sending, setSending] = useState(false);
  const [aviso, setAviso] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  // Si ya se reenvió, la consulta inicial (más vieja) no debe pisar el estado nuevo.
  const reenviado = useRef(false);
  const inicial = useRef({ id: signer.id, onChange });

  useEffect(() => {
    let vigente = true;
    const { id, onChange: publicar } = inicial.current;
    getFlitMandateSigner(id)
      .then((actual) => {
        if (vigente && !reenviado.current) publicar(actual);
      })
      // Sin aviso: quedan los datos de la lista.
      .catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, []);

  const vista = presentarValidacionFlit(signer.identityStatus, signer.identityValidUntil);
  const alcance = alcanceDeValidacion(signer.identityStatus);
  const puedeReenviar = signer.isActive && signer.identityStatus !== "valid";

  const reenviar = async () => {
    if (sending) return;
    setSending(true);
    setAviso(null);
    setError(null);
    try {
      const result = await resendFlitMandateSignerIdentity(signer.id);
      reenviado.current = true;
      setAviso(mensajeReenvioFlit(result, signer.email));
      onChange({ ...signer, identityStatus: result.identityStatus });
    } catch (err) {
      setError(mensajeErrorReenvioFlit(err));
      if (codigoDeError(err) === "identidad_ya_aprobada") {
        onChange({ ...signer, identityStatus: "valid" });
      }
    } finally {
      setSending(false);
    }
  };

  const datos = [
    { etiqueta: "Documento", valor: `${signer.documentType} ${signer.documentNumber ?? ""}`.trim() },
    { etiqueta: "Correo", valor: signer.email || "—" },
    { etiqueta: "Vigencia", valor: vigenciaFlit(signer) },
  ];

  return (
    <Modal open icono="persona" title={signer.fullName} onClose={onClose} busy={sending} size="lg">
      <div className="space-y-3 text-xs" data-testid="flit-mandatario-ficha">
        <div className="flex flex-wrap items-center gap-2">
          <StatusBadge tone="info" label="Mandatario de FLIT" />
          {!signer.isActive && <StatusBadge tone="neutral" label="Inactivo" />}
        </div>
        <dl className="grid gap-2 sm:grid-cols-2">
          {datos.map((d) => (
            <div key={d.etiqueta} className="min-w-0">
              <dt className="font-semibold">{d.etiqueta}</dt>
              <dd className="break-words text-muted-foreground">{d.valor}</dd>
            </div>
          ))}
        </dl>

        <section className="rounded-xl border p-3" aria-label="Validación de identidad" data-testid="flit-identidad">
          <h3 className="mb-1.5 text-xs font-semibold">Validación de identidad</h3>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span data-testid="flit-validacion-estado" data-estado={vista.estado}>
              <StatusBadge tone={vista.tone} label={vista.texto} ariaLabel={`Validación: ${vista.texto}`} />
            </span>
            {puedeReenviar && (
              <button
                type="button"
                onClick={() => void reenviar()}
                disabled={sending}
                className={buttonClass({ variant: "secondary", size: "sm" })}
              >
                <Icono nombre="radicacion" className="h-3.5 w-3.5" />
                {sending ? "Enviando…" : "Reenviar validación"}
              </button>
            )}
          </div>
          <p className="mt-1.5 leading-tight text-muted-foreground">{vista.detalle}</p>
          {alcance && <p className="mt-1 leading-tight text-muted-foreground">{alcance}</p>}
          {aviso && (
            <p className="mt-1.5 leading-tight" style={{ color: "var(--flit-success-ink)" }} role="status">
              {aviso}
            </p>
          )}
          {error && (
            <p className="mt-1.5 leading-tight text-destructive" role="alert">
              {error}
            </p>
          )}
        </section>

        <FlitMandatarioCompanias signer={signer} />
      </div>
    </Modal>
  );
}
