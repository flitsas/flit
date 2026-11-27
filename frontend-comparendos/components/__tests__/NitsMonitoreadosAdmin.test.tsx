import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { NitsMonitoreadosAdmin } from "@/components/admin/NitsMonitoreadosAdmin";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";

// HU #14768: el SuperAdmin administra los NITs monitoreados de una empresa en Admin > Empresas.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
}));

const BASE = "/admin/empresas/e1/monitoreo/nits";
const nit = (id: string, numero: string, nombreTitular: string | null, activo = true) => ({
  id,
  tipoDocumento: "NIT",
  numeroBase: numero.split("-")[0],
  digitoVerificacion: 7,
  numero,
  nombreTitular,
  activo,
  creadoEn: "2026-11-01T10:00:00Z",
  comparendosActivos: 0,
  consultaContratoApi: false,
  consultaAutomatica: false,
});

let datos: ReturnType<typeof nit>[] = [];
const montar = () =>
  render(
    <ToastProvider>
      <NitsMonitoreadosAdmin empresaId="e1" />
    </ToastProvider>,
  );

beforeEach(() => {
  datos = [nit("n1", "900123456-7", "Renting SAS"), nit("n2", "800111222-3", null, false)];
  apiFetch.mockReset();
  apiFetch.mockImplementation(async (ruta: string, opciones?: { method?: string }) => {
    if (ruta === BASE && !opciones?.method) return datos;
    return undefined;
  });
});
afterEach(cleanup);

describe("HU14768 NITs monitoreados de una empresa", () => {
  it("HU14768 AC1 lista razón social, tipo y número de documento", async () => {
    montar();
    const tabla = await screen.findByRole("table", { name: "NITs monitoreados de la empresa" });
    expect(within(tabla).getByText("Renting SAS")).toBeTruthy();
    expect(within(tabla).getByText("900123456-7")).toBeTruthy();
    expect(within(tabla).getAllByText("NIT").length).toBeGreaterThan(0);
    for (const h of ["Razón social", "Tipo", "Número"])
      expect(within(tabla).getByText(h)).toBeTruthy();
    expect(apiFetch).toHaveBeenCalledWith(BASE, expect.anything());
  });

  it("HU14768 AC2 agrega un NIT válido y lo muestra con confirmación", async () => {
    montar();
    await screen.findByText("Renting SAS");
    fireEvent.click(screen.getByRole("button", { name: /Agregar NIT/ }));
    fireEvent.change(screen.getByLabelText("Número de documento"), {
      target: { value: "900.555.666-1" },
    });
    fireEvent.change(screen.getByLabelText(/Razón social/), { target: { value: "Nueva SAS" } });
    datos = [...datos, nit("n3", "900555666-1", "Nueva SAS")];
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    await screen.findByText("Nueva SAS");
    expect(apiFetch).toHaveBeenCalledWith(BASE, {
      method: "POST",
      body: { tipoDocumento: "NIT", numero: "900.555.666-1", nombreTitular: "Nueva SAS" },
    });
    expect(screen.getByText("NIT agregado.")).toBeTruthy();
  });

  it("HU14768 AC2 muestra un mensaje claro si el NIT ya está monitoreado", async () => {
    montar();
    await screen.findByText("Renting SAS");
    apiFetch.mockImplementation(async (ruta: string, opciones?: { method?: string }) => {
      if (opciones?.method === "POST") throw new ApiError(409, "conflicto", "YA_MONITOREADO");
      return datos;
    });
    fireEvent.click(screen.getByRole("button", { name: /Agregar NIT/ }));
    fireEvent.change(screen.getByLabelText("Número de documento"), {
      target: { value: "900123456-7" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    expect(await screen.findByText("Ese NIT ya está monitoreado en esta empresa.")).toBeTruthy();
  });

  it("HU14768 AC2 edita la razón social y el estado sin tocar el número", async () => {
    montar();
    await screen.findByText("Renting SAS");
    fireEvent.click(screen.getByRole("button", { name: "Acciones de 900123456-7" }));
    fireEvent.click(await screen.findByRole("menuitem", { name: /Editar/ }));
    expect(screen.queryByLabelText("Número de documento")).toBeNull();
    fireEvent.change(screen.getByLabelText(/Razón social/), {
      target: { value: "Renting Colombia" },
    });
    fireEvent.click(screen.getByRole("checkbox", { name: /Activo/ }));
    datos = [nit("n1", "900123456-7", "Renting Colombia", false), datos[1]];
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    await screen.findByText("Renting Colombia");
    expect(apiFetch).toHaveBeenCalledWith(`${BASE}/n1`, {
      method: "PATCH",
      body: { activo: false, nombreTitular: "Renting Colombia" },
    });
    expect(screen.getByText("NIT actualizado.")).toBeTruthy();
  });

  it("HU14768 AC3 elimina un NIT tras confirmar y desaparece de la tabla", async () => {
    montar();
    await screen.findByText("Renting SAS");
    fireEvent.click(screen.getByRole("button", { name: "Acciones de 900123456-7" }));
    fireEvent.click(await screen.findByRole("menuitem", { name: /Eliminar/ }));
    expect(apiFetch).not.toHaveBeenCalledWith(`${BASE}/n1`, expect.anything());
    datos = [datos[1]];
    fireEvent.click(await screen.findByRole("button", { name: "Eliminar" }));
    await waitFor(() => expect(screen.queryByText("Renting SAS")).toBeNull());
    expect(apiFetch).toHaveBeenCalledWith(`${BASE}/n1`, { method: "DELETE" });
  });

  it("HU14768 AC3 cancelar la confirmación no elimina", async () => {
    montar();
    await screen.findByText("Renting SAS");
    fireEvent.click(screen.getByRole("button", { name: "Acciones de 900123456-7" }));
    fireEvent.click(await screen.findByRole("menuitem", { name: /Eliminar/ }));
    fireEvent.click(await screen.findByRole("button", { name: "Cancelar" }));
    expect(apiFetch).not.toHaveBeenCalledWith(`${BASE}/n1`, { method: "DELETE" });
    expect(screen.getByText("Renting SAS")).toBeTruthy();
  });

  it("HU14768 AC4 muestra el mensaje vacío cuando la empresa no tiene NITs", async () => {
    datos = [];
    montar();
    expect(await screen.findByText("Esta empresa no tiene NITs monitoreados.")).toBeTruthy();
  });

  it("HU14768 AC4 muestra el error con Reintentar y se recupera", async () => {
    let falla = true;
    apiFetch.mockImplementation(async () => {
      if (falla) throw new Error("No se pudo cargar.");
      return datos;
    });
    montar();
    expect(await screen.findByText("No se pudo cargar.")).toBeTruthy();
    falla = false;
    fireEvent.click(screen.getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText("Renting SAS")).toBeTruthy();
  });

  it("HU14768 AC4 muestra el estado de carga mientras responde", async () => {
    apiFetch.mockImplementation(() => new Promise(() => {}));
    montar();
    expect(await screen.findByText("Cargando…")).toBeTruthy();
  });
});
