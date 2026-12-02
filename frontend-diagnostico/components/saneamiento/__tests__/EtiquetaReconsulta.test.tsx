import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { act, render, screen, within } from "@testing-library/react";
import { EtiquetaReconsulta } from "@/components/saneamiento/EtiquetaReconsulta";
import type { ReconsultaFuente, ReconsultaSaneamiento } from "@/lib/saneamiento/api";
import { ROTULO_MOTIVO_RECONSULTA } from "@/lib/saneamiento/estados";
import { FOCO_CLS } from "@/components/configuracion/estilos";

// Uso de ejemplo (HU #14811, spec-ui F14803 §2): en la columna Dictamen, debajo de la etiqueta del saneamiento:
//   <EtiquetaReconsulta reconsulta={v.saneamiento?.reconsulta ?? null} ahora={ahora} />
// En el panel «Deuda y saneamiento» y en la gestión del backoffice, con el detalle por fuente visible:
//   <EtiquetaReconsulta reconsulta={san.reconsulta ?? null} ahora={ahora} detalle="visible" />
// Prefijo «Reconsulta:» + chip; EN_CURSO vencido con el reloj del FE se pinta «No se pudo confirmar» (nunca «Saneado»).

const AHORA = new Date("2026-12-01T15:05:00Z");
const ANTES = "2026-12-01T15:02:11Z";
const VENCE_DESPUES = "2026-12-01T15:17:11Z";
const VENCE_ANTES = "2026-12-01T15:04:00Z";

const fuente = (f: ReconsultaFuente["fuente"], celda: ReconsultaFuente["celda"], estado: ReconsultaFuente["estado"], motivo: ReconsultaFuente["motivo"] = null): ReconsultaFuente => ({
  fuente: f,
  celda,
  estado,
  motivo,
});

function reconsulta(cambios: Partial<ReconsultaSaneamiento> = {}): ReconsultaSaneamiento {
  return {
    estado: "EN_CURSO",
    iniciada_en: ANTES,
    vence_en: VENCE_DESPUES,
    terminada_en: null,
    fuentes: [fuente("SIMIT_VEHICULO", "SIMIT_VEHICULO", "EN_CURSO")],
    ...cambios,
  };
}

const chip = (texto: string) => screen.getByText(texto, { selector: ".kit-etiqueta" });

describe("EtiquetaReconsulta — HU #14811 (spec-ui F14803 §2–§3)", () => {
  it("sin reconsulta (null) no pinta nada", () => {
    expect(render(<EtiquetaReconsulta reconsulta={null} ahora={AHORA} />).container.innerHTML).toBe("");
  });

  it("AC1 EN_CURSO: «Reconsulta:» + «Reconsultando…» (info, punto que pulsa solo con motion-safe) y «Puede tardar unos minutos.»", () => {
    const { container } = render(<EtiquetaReconsulta reconsulta={reconsulta()} ahora={AHORA} />);
    expect(screen.getByText("Reconsulta:")).toBeInTheDocument();
    const etiqueta = chip("Reconsultando…");
    expect(etiqueta.style.getPropertyValue("--c")).toBe("var(--badge-info-border)");
    const punto = etiqueta.querySelector(".kit-etiqueta__punto");
    expect(punto).toHaveClass("motion-safe:animate-pulse");
    expect(punto).toHaveAttribute("aria-hidden", "true");
    expect(screen.getByText("Puede tardar unos minutos.")).toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Reconsulta: Reconsultando…" })).toBeInTheDocument();
    // El chip no es región viva (el anuncio lo hace la región única de la pantalla).
    expect(container.querySelector("[role='status'], [aria-live]")).toBeNull();
  });

  it.each([
    ["SANEADO", "Saneado", "success"],
    ["NO_SANEADO", "No saneado", "warning"],
  ] as const)("AC1 %s: chip «%s» con tono %s y sin texto secundario", (estado, texto, tono) => {
    render(<EtiquetaReconsulta reconsulta={reconsulta({ estado, terminada_en: "2026-12-01T15:04:00Z", fuentes: [fuente("SIMIT_VEHICULO", "SIMIT_VEHICULO", estado)] })} ahora={AHORA} />);
    expect(chip(texto).style.getPropertyValue("--c")).toBe(`var(--badge-${tono}-border)`);
    expect(chip(texto).querySelector(".kit-etiqueta__punto")).not.toHaveClass("motion-safe:animate-pulse");
    expect(screen.queryByText("Puede tardar unos minutos.")).toBeNull();
  });

  it("AC2 EN_CURSO vencido por el reloj del FE: «No se pudo confirmar» y «Tiempo agotado», nunca «Saneado» ni «Reconsultando…»", () => {
    render(<EtiquetaReconsulta reconsulta={reconsulta({ vence_en: VENCE_ANTES })} ahora={AHORA} />);
    expect(chip("No se pudo confirmar").style.getPropertyValue("--c")).toBe("var(--badge-neutral-border)");
    expect(screen.getByText("Tiempo agotado")).toBeInTheDocument();
    expect(screen.queryByText("Saneado")).toBeNull();
    expect(screen.queryByText("Reconsultando…")).toBeNull();
    expect(screen.getByRole("group", { name: "Reconsulta: No se pudo confirmar, Tiempo agotado" })).toBeInTheDocument();
  });

  it("AC2 NO_CONFIRMADO con el mismo motivo en todas sus fuentes: el motivo corto como texto secundario", () => {
    render(
      <EtiquetaReconsulta
        reconsulta={reconsulta({
          estado: "NO_CONFIRMADO",
          terminada_en: "2026-12-01T15:04:00Z",
          fuentes: [fuente("SOAT", "RUNT", "NO_CONFIRMADO", "REINTENTOS_AGOTADOS"), fuente("RTM", "RUNT", "NO_CONFIRMADO", "REINTENTOS_AGOTADOS")],
        })}
        ahora={AHORA}
      />,
    );
    expect(chip("No se pudo confirmar")).toBeInTheDocument();
    expect(screen.getByText("Sin respuesta")).toBeInTheDocument();
    expect(screen.queryByText("Saneado")).toBeNull();
  });

  it("AC2 NO_CONFIRMADO con motivos distintos: sin motivo corto (el detalle por fuente lo explica)", () => {
    render(
      <EtiquetaReconsulta
        reconsulta={reconsulta({
          estado: "NO_CONFIRMADO",
          fuentes: [fuente("SOAT", "RUNT", "NO_CONFIRMADO", "ERROR_DEFINITIVO"), fuente("IMPUESTO", "IMPUESTO_DEPARTAMENTAL", "NO_CONFIRMADO", "DESDE_CACHE")],
        })}
        ahora={AHORA}
      />,
    );
    expect(screen.getByRole("group", { name: "Reconsulta: No se pudo confirmar" })).toBeInTheDocument();
    expect(screen.queryByText("Error de la fuente")).toBeNull();
    expect(screen.queryByText("Dato no actualizado")).toBeNull();
  });

  it("tooltip: el grupo es una sola parada de Tab y al enfocarlo muestra el detalle por fuente (SOAT y RTM en la misma celda RUNT)", () => {
    render(
      <EtiquetaReconsulta
        reconsulta={reconsulta({
          estado: "NO_CONFIRMADO",
          fuentes: [fuente("SOAT", "RUNT", "NO_SANEADO"), fuente("RTM", "RUNT", "NO_CONFIRMADO", "REINTENTOS_AGOTADOS")],
        })}
        ahora={AHORA}
      />,
    );
    const grupo = screen.getByRole("group", { name: /^Reconsulta: No se pudo confirmar/ });
    expect(grupo).toHaveAttribute("tabindex", "0");
    // Corrección de la épica #14776: el grupo enfocable lleva el anillo de foco del kit (FOCO_CLS), no el del navegador.
    for (const cls of FOCO_CLS.split(" ")) expect(grupo).toHaveClass(cls);
    expect(screen.queryByRole("tooltip")).toBeNull();
    // Cerrado no apunta a un id que no existe.
    expect(grupo).not.toHaveAttribute("aria-describedby");
    act(() => grupo.focus());
    const tip = screen.getByRole("tooltip");
    expect(grupo.getAttribute("aria-describedby") ?? "").toContain(tip.id);
    expect(tip).toHaveTextContent("SOAT: No saneado");
    expect(tip).toHaveTextContent("Revisión técnico-mecánica: No se pudo confirmar — La fuente no respondió después de varios intentos.");
  });

  it("tooltip vencido: cada fuente EN_CURSO pasa a «No se pudo confirmar — La reconsulta no terminó en el tiempo previsto.»", () => {
    render(<EtiquetaReconsulta reconsulta={reconsulta({ vence_en: VENCE_ANTES, fuentes: [fuente("SOAT", "RUNT", "SANEADO"), fuente("RTM", "RUNT", "EN_CURSO")] })} ahora={AHORA} />);
    act(() => screen.getByRole("group").focus());
    const tip = screen.getByRole("tooltip");
    expect(tip).toHaveTextContent("SOAT: Saneado");
    expect(tip).toHaveTextContent("Revisión técnico-mecánica: No se pudo confirmar — La reconsulta no terminó en el tiempo previsto.");
  });

  it("detalle visible (panel y backoffice): lista por fuente, sin tooltip ni parada de Tab extra; CANCELADA con su literal", () => {
    render(
      <EtiquetaReconsulta
        reconsulta={reconsulta({
          estado: "NO_CONFIRMADO",
          fuentes: [fuente("SIMIT_PROPIETARIO", "SIMIT_PROPIETARIO", "NO_CONFIRMADO", "CANCELADA"), fuente("IMPUESTO", "IMPUESTO_DEPARTAMENTAL", "NO_CONFIRMADO", "CANCELADA")],
        })}
        ahora={AHORA}
        detalle="visible"
      />,
    );
    expect(screen.getByText("Cancelada")).toBeInTheDocument();
    const grupo = screen.getByRole("group", { name: "Reconsulta: No se pudo confirmar, Cancelada" });
    expect(grupo).not.toHaveAttribute("tabindex");
    const lista = screen.getByRole("list", { name: "Reconsulta por fuente" });
    const items = within(lista).getAllByRole("listitem").map((li) => li.textContent);
    expect(items).toEqual([
      "SIMIT del propietario: No se pudo confirmar — Se quitó la solicitud de saneamiento antes de terminar.",
      "Impuesto vehicular: No se pudo confirmar — Se quitó la solicitud de saneamiento antes de terminar.",
    ]);
    expect(screen.queryByRole("tooltip")).toBeNull();
  });

  it.each([
    ["DESDE_CACHE", "Dato no actualizado", "La fuente entregó un dato guardado, no uno nuevo."],
    ["ERROR_DEFINITIVO", "Error de la fuente", "La fuente devolvió un error y no se pudo verificar."],
  ] as const)("motivo %s: «%s» y su detalle", (motivo, corto, detalleTexto) => {
    render(<EtiquetaReconsulta reconsulta={reconsulta({ estado: "NO_CONFIRMADO", fuentes: [fuente("SOAT", "RUNT", "NO_CONFIRMADO", motivo)] })} ahora={AHORA} detalle="visible" />);
    expect(screen.getByText(corto)).toBeInTheDocument();
    expect(screen.getByRole("listitem")).toHaveTextContent(`SOAT: No se pudo confirmar — ${detalleTexto}`);
  });

  it("D1 del PO (sin límites): no hay motivo LIMITE ni ningún literal que hable de límites", () => {
    expect(Object.keys(ROTULO_MOTIVO_RECONSULTA).sort()).toEqual(["CANCELADA", "DESDE_CACHE", "ERROR_DEFINITIVO", "REINTENTOS_AGOTADOS", "VENCIDA"]);
    for (const { corto, detalle } of Object.values(ROTULO_MOTIVO_RECONSULTA)) expect(`${corto} ${detalle}`).not.toMatch(/l[ií]mite|m[aá]ximo/i);
  });

  it("un estado desconocido no se pinta: nunca se muestra el código", () => {
    const { container } = render(<EtiquetaReconsulta reconsulta={reconsulta({ estado: "OTRO" as never })} ahora={AHORA} />);
    expect(container.innerHTML).toBe("");
  });

  it("el archivo no tiene colores sueltos (solo tokens)", () => {
    const fuenteTsx = readFileSync(join(__dirname, "..", "EtiquetaReconsulta.tsx"), "utf8");
    expect(fuenteTsx).not.toMatch(/#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\b/);
    expect(fuenteTsx).not.toMatch(/rgba?\(/);
  });
});
