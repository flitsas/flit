// HU #14768 — el formulario de documento monitoreado muestra el nombre de cada tipo y pide los campos que le corresponden.
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { ComparendosNitsSection } from "../comparendos/ComparendosNitsSection";

vi.mock("@/lib/api/admin-comparendos", async (orig) => ({
  ...(await orig<typeof import("@/lib/api/admin-comparendos")>()),
  listComparendosNits: vi.fn().mockResolvedValue([]),
  createComparendosNit: vi.fn().mockResolvedValue({}),
}));
import { createComparendosNit } from "@/lib/api/admin-comparendos";

async function abrir() {
  const ue = userEvent.setup();
  render(
    <ToastProvider>
      <ComparendosNitsSection tenantId="t1" />
    </ToastProvider>,
  );
  await ue.click(await screen.findByRole("button", { name: /agregar documento/i }));
  const dialog = await screen.findByRole("dialog", { name: /agregar documento/i });
  return { ue, dialog };
}

describe("HU14768 formulario por tipo de documento", () => {
  beforeEach(() => vi.clearAllMocks());

  it("el select muestra el nombre completo y envía la sigla", async () => {
    const { ue, dialog } = await abrir();
    const select = within(dialog).getByLabelText(/tipo de documento/i);
    expect(within(select).getByRole("option", { name: "NIT" })).toBeInTheDocument();
    expect(within(select).getByRole("option", { name: "CC — Cédula de ciudadanía" })).toBeInTheDocument();
    expect(within(select).queryByRole("option", { name: /^(CV|RC)/ })).not.toBeInTheDocument();
    expect(within(select).getAllByRole("option")).toHaveLength(6);
    await ue.selectOptions(select, "CE");
    await ue.type(within(dialog).getByLabelText(/número de documento/i), "123");
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));
    expect(createComparendosNit).toHaveBeenCalledWith("t1", { tipoDocumento: "CE", numero: "123", nombreTitular: null });
  });

  it("NIT pide razón social y explica el dígito de verificación", async () => {
    const { dialog } = await abrir();
    expect(within(dialog).getByLabelText(/razón social/i)).toBeInTheDocument();
    expect(within(dialog).getByText(/dígito de verificación es opcional/i)).toBeInTheDocument();
  });

  it("CC pide nombre completo, oculta el dígito y solo admite dígitos; cambiar de tipo conserva el número válido", async () => {
    const { ue, dialog } = await abrir();
    const numero = within(dialog).getByLabelText(/número de documento/i);
    await ue.type(numero, "900.123-4");
    await ue.selectOptions(within(dialog).getByLabelText(/tipo de documento/i), "CC");
    expect(within(dialog).getByLabelText(/nombre completo/i)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText(/razón social/i)).not.toBeInTheDocument();
    expect(within(dialog).queryByText(/dígito de verificación/i)).not.toBeInTheDocument();
    expect(numero).toHaveValue("");
    await ue.type(numero, "12a3");
    expect(numero).toHaveValue("123");
    await ue.selectOptions(within(dialog).getByLabelText(/tipo de documento/i), "PA");
    expect(numero).toHaveValue("123");
    await ue.type(numero, "ab");
    expect(numero).toHaveValue("123ab");
  });
});
