/**
 * Bug #15224 — primera lectura del detalle de identidad («Resumen»): qué pasa y qué hacer. Sale solo del estado de la
 * validación (no deduce causas) y solo propone las acciones que quien mira tiene disponibles.
 */
import { enlaceVencido, esAprobadaVigente } from "@/lib/identity/manual-flow";
import { formatFechaHora } from "@/lib/format/date";
import type { BiometricValidation } from "@/lib/api/types/procedure-runtime";

export interface AccionesDisponibles {
  enviarEnlace: boolean;
  /** Bug #15279 — identidad vencida con el trámite sin firma: la acción es «Reenviar validación». */
  revalidar?: boolean;
  validacionManual: boolean;
  regenerarEnlace: boolean;
  /** Puede abrir la validación en «Validaciones manuales» para revisarla. */
  revisar: boolean;
}

export interface RespuestaValidacion {
  tono: "success" | "info" | "warning" | "error";
  titulo: string;
  texto: string;
}

function queHacer(a: AccionesDisponibles): string {
  const opciones = [
    a.enviarEnlace ? "envía un enlace nuevo" : null,
    a.validacionManual ? "haz la validación manual" : null,
    a.regenerarEnlace ? "regenera el enlace" : null,
  ].filter(Boolean) as string[];
  if (opciones.length === 0) return "";
  const frase = opciones.join(" o ");
  return `${frase.charAt(0).toUpperCase()}${frase.slice(1)}.`;
}

const unir = (...frases: string[]) => frases.filter(Boolean).join(" ");

export function respuestaDeValidacion(
  v: BiometricValidation,
  a: AccionesDisponibles,
): RespuestaValidacion {
  const manual = v.provider === "manual";
  if (v.status === "aprobado") {
    // Bug #15279 — manda sobre la vigencia calculada aquí: el servidor sabe que venció para el trámite.
    if (a.revalidar) {
      return {
        tono: "warning",
        titulo: "La identidad venció",
        texto: unir(
          "El trámite quedó sin firma.",
          a.validacionManual
            ? "Puedes reenviar la validación o hacer la validación manual."
            : "Puedes reenviar la validación.",
        ),
      };
    }
    if (v.vencidaPorAdminAt) {
      return {
        tono: "warning",
        titulo: "Identidad vencida por un administrador",
        texto: unir("Ya no sirve para trámites nuevos.", queHacer(a)),
      };
    }
    return esAprobadaVigente(v)
      ? { tono: "success", titulo: "La identidad está validada", texto: "No hay nada que hacer." }
      : {
          tono: "warning",
          titulo: "La aprobación ya no está vigente",
          texto: unir("La aprobación tiene más de 30 días.", queHacer(a)),
        };
  }
  if (v.status === "pendiente_revision_manual") {
    return {
      tono: "info",
      titulo: "Falta revisar las fotos",
      texto: unir(
        "La persona ya envió sus fotos y su firma.",
        a.revisar ? "Revísalas en «Validaciones manuales»." : "El equipo FLIT las revisa.",
      ),
    };
  }
  if (v.status === "rechazado") {
    if (manual) {
      return {
        tono: "error",
        titulo: "Rechazada en la revisión",
        texto: enlaceVencido(v)
          ? unir("El enlace para repetir las fotos venció.", queHacer(a))
          : "Falta que la persona envíe de nuevo sus fotos y su firma.",
      };
    }
    return {
      tono: "error",
      titulo: "No pasó la validación",
      texto: queHacer(a) || "No hay nada que hacer desde aquí.",
    };
  }
  if (v.status === "error_envio") {
    return { tono: "error", titulo: "No se pudo enviar la validación", texto: queHacer(a) };
  }
  if (v.status === "manual_activo") {
    return enlaceVencido(v)
      ? { tono: "warning", titulo: "El enlace venció", texto: queHacer(a) }
      : {
          tono: "info",
          titulo: "Esperando las fotos de la persona",
          texto: "No hay nada que hacer por ahora.",
        };
  }
  if (v.status === "expirado" || v.expired) {
    return { tono: "warning", titulo: "El enlace venció o se canceló", texto: queHacer(a) };
  }
  if (v.status === "pendiente_envio") {
    return {
      tono: "info",
      titulo: "La validación está por enviarse",
      texto: "No hay nada que hacer por ahora.",
    };
  }
  return {
    tono: "info",
    titulo: "Esperando a la persona",
    texto: unir(
      "Falta que valide su identidad con el enlace que se le envió.",
      v.expiresAt ? `El enlace vence el ${formatFechaHora(v.expiresAt)}.` : "",
    ),
  };
}
