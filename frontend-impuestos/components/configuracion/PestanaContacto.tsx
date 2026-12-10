"use client";

import { useEffect, useId, useState, type FormEvent } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { AYUDA_CLS, CAMPO_CLS, ETIQUETA_CLS } from "@/components/comun/estilos";
import { guardarContacto, obtenerContacto, type ContactoRespaldo } from "@/lib/configuracion/api";
import { mensajeErrorFijo } from "@/lib/errores";

/**
 * Dirección, correo y teléfono de respaldo de la compañía. Solo completan lo que el RUNT no trae.
 * El departamento no se elige: sale de la secretaría de tránsito.
 */
export function PestanaContacto({ empresa, puedeEditar }: { empresa: string | null; puedeEditar: boolean }) {
  const id = useId();
  const [contacto, setContacto] = useState<ContactoRespaldo>({ direccion: "", correo: "", telefono: "" });
  const [estado, setEstado] = useState<"cargando" | "listo" | "error">("cargando");
  const [aviso, setAviso] = useState<string | null>(null);
  const [guardando, setGuardando] = useState(false);

  useEffect(() => {
    const control = new AbortController();
    obtenerContacto(empresa, control.signal)
      .then((c) => {
        setContacto({ direccion: c.direccion ?? "", correo: c.correo ?? "", telefono: c.telefono ?? "" });
        setEstado("listo");
      })
      .catch((e: unknown) => {
        if (!control.signal.aborted) {
          setEstado("error");
          setAviso(mensajeErrorFijo(e, "No se pudo leer el contacto de respaldo."));
        }
      });
    return () => control.abort();
  }, [empresa]);

  async function guardar(ev: FormEvent) {
    ev.preventDefault();
    setGuardando(true);
    setAviso(null);
    try {
      const guardado = await guardarContacto(
        {
          direccion: contacto.direccion?.trim() || null,
          correo: contacto.correo?.trim() || null,
          telefono: contacto.telefono?.trim() || null,
        },
        empresa,
      );
      setContacto({ direccion: guardado.direccion ?? "", correo: guardado.correo ?? "", telefono: guardado.telefono ?? "" });
      setAviso("Contacto guardado. Solo se usa cuando el RUNT no trae el dato.");
    } catch (e) {
      setAviso(mensajeErrorFijo(e, "No se pudo guardar el contacto."));
    } finally {
      setGuardando(false);
    }
  }

  if (estado === "cargando") return <p className={AYUDA_CLS}>Cargando contacto…</p>;
  return (
    <form onSubmit={(ev) => void guardar(ev)} className="flex max-w-xl flex-col gap-4" aria-label="Contacto de respaldo">
      <p className={AYUDA_CLS}>
        Estos datos completan la liquidación solo si el RUNT no los trae. El departamento se calcula con la secretaría de tránsito.
      </p>
      <label className={ETIQUETA_CLS} htmlFor={`${id}-dir`}>Dirección</label>
      <input id={`${id}-dir`} className={CAMPO_CLS} value={contacto.direccion ?? ""} disabled={!puedeEditar || guardando} onChange={(e) => setContacto({ ...contacto, direccion: e.target.value })} />
      <label className={ETIQUETA_CLS} htmlFor={`${id}-cor`}>Correo</label>
      <input id={`${id}-cor`} type="email" className={CAMPO_CLS} value={contacto.correo ?? ""} disabled={!puedeEditar || guardando} onChange={(e) => setContacto({ ...contacto, correo: e.target.value })} />
      <label className={ETIQUETA_CLS} htmlFor={`${id}-tel`}>Teléfono</label>
      <input id={`${id}-tel`} className={CAMPO_CLS} value={contacto.telefono ?? ""} disabled={!puedeEditar || guardando} onChange={(e) => setContacto({ ...contacto, telefono: e.target.value })} />
      {aviso && <InlineAlert tone={aviso.startsWith("Contacto guardado") ? "success" : "error"}>{aviso}</InlineAlert>}
      {puedeEditar && <Button type="submit" disabled={guardando}>Guardar contacto</Button>}
    </form>
  );
}
