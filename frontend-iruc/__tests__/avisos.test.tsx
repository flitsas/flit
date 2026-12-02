import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { PlantillaAvisos } from "@/components/avisos/PlantillaAvisos";
import { crearAvisosDeMuestra, plantillaDeMuestra } from "@/lib/avisos/muestra";
import type { AvisosRepositorio } from "@/lib/avisos/repositorio";
import { reemplazarConMuestra, validarPlantilla, variablesDesconocidas } from "@/lib/avisos/validacion";

function repoEspia(): AvisosRepositorio & { guardar: ReturnType<typeof vi.fn> } {
  const base = crearAvisosDeMuestra(plantillaDeMuestra(), 0);
  return { obtener: base.obtener, guardar: vi.fn(base.guardar) };
}

describe("validación de la plantilla (HU #14852)", () => {
  it("detecta las variables desconocidas sin repetirlas", () => {
    expect(variablesDesconocidas("{{compania}} {{foo}} {{ foo }} {{bar}}")).toEqual(["foo", "bar"]);
  });

  it("reemplaza las variables conocidas con datos de muestra", () => {
    expect(reemplazarConMuestra("{{compania}} usó {{porcentaje}}%")).toBe("Compañía Demo usó 80%");
  });

  it("la plantilla de muestra es válida y la vacía exige destinatario, asunto y cuerpo", () => {
    expect(validarPlantilla(plantillaDeMuestra())).toEqual({});
    expect(Object.keys(validarPlantilla()).sort()).toEqual(["asunto", "cuerpo", "destinatarios"]);
  });

  it("rechaza correos con formato inválido en destinatarios y CC", () => {
    const e = validarPlantilla({ ...plantillaDeMuestra(), destinatarios: "no-es-correo", cc: "x@y" });
    expect(e.destinatarios).toBeDefined();
    expect(e.cc).toBeDefined();
  });
});

describe("PlantillaAvisos", () => {
  it("una variable desconocida no se guarda y se indica la variable", async () => {
    const repo = repoEspia();
    render(<PlantillaAvisos repo={repo} />);
    const asunto = await screen.findByLabelText("Asunto");
    fireEvent.change(asunto, { target: { value: "Aviso {{inventada}}" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar plantilla" }));
    expect(await screen.findByText(/Variable desconocida: \{\{inventada\}\}/)).toBeInTheDocument();
    expect(screen.getByText("No se guardó la plantilla")).toBeInTheDocument();
    expect(repo.guardar).not.toHaveBeenCalled();
  });

  it("la vista previa reemplaza las variables por datos de muestra", async () => {
    render(<PlantillaAvisos repo={repoEspia()} />);
    await screen.findByLabelText("Asunto");
    fireEvent.click(screen.getByRole("button", { name: "Vista previa" }));
    expect(screen.getByTestId("previa-asunto")).toHaveTextContent("Aviso de cupo: 80% consumido en Compañía Demo");
    expect(screen.getByTestId("previa-cuerpo")).not.toHaveTextContent("{{");
    expect(screen.getByText("operaciones@ejemplo.com")).toBeInTheDocument();
  });

  it("una plantilla válida se guarda y lo confirma", async () => {
    const repo = repoEspia();
    render(<PlantillaAvisos repo={repo} />);
    fireEvent.change(await screen.findByLabelText("Con copia (CC)"), { target: { value: "copia@ejemplo.com" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar plantilla" }));
    expect(await screen.findByText("La plantilla de avisos se guardó.")).toBeInTheDocument();
    expect(repo.guardar).toHaveBeenCalledWith(expect.objectContaining({ cc: "copia@ejemplo.com" }));
  });

  it("muestra el error si no se puede guardar", async () => {
    const base = crearAvisosDeMuestra(plantillaDeMuestra(), 0);
    render(<PlantillaAvisos repo={{ obtener: base.obtener, guardar: () => Promise.reject(new Error("x")) }} />);
    await screen.findByLabelText("Asunto");
    fireEvent.click(screen.getByRole("button", { name: "Guardar plantilla" }));
    expect(await screen.findByText("No se pudo guardar la plantilla. Intenta de nuevo.")).toBeInTheDocument();
  });

  it("muestra cargando y luego el error con reintento", async () => {
    const base = crearAvisosDeMuestra(plantillaDeMuestra(), 0);
    const obtener = vi.fn().mockRejectedValueOnce(new Error("x")).mockImplementation(base.obtener);
    render(<PlantillaAvisos repo={{ obtener, guardar: base.guardar }} />);
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("No se pudo cargar la plantilla de avisos.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    await waitFor(() => expect(screen.getByLabelText("Asunto")).toBeInTheDocument());
  });
});
