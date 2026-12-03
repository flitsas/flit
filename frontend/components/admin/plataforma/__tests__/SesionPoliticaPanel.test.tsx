import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { SesionPoliticaPanel } from "@/components/admin/plataforma/SesionPoliticaPanel";
import { getPoliticaSesion, putPoliticaSesion } from "@/lib/api/admin-plataforma-sesion";
import { ApiError } from "@/lib/api/types";

// Uso de ejemplo (HU #14835): <SesionPoliticaPanel /> dentro de /admin/plataforma/sesion.

vi.mock("@/lib/api/admin-plataforma-sesion", async (importOriginal) => {
  const real = await importOriginal<typeof import("@/lib/api/admin-plataforma-sesion")>();
  return { ...real, getPoliticaSesion: vi.fn(), putPoliticaSesion: vi.fn() };
});

const getMock = vi.mocked(getPoliticaSesion);
const putMock = vi.mocked(putPoliticaSesion);

function renderPanel() {
  return render(
    <ToastProvider>
      <SesionPoliticaPanel />
    </ToastProvider>,
  );
}

const CIERRE = "Minutos sin actividad para cerrar la sesión";
const AVISO = "Minutos para avisar antes del cierre";

async function escribir(etiqueta: string, valor: string) {
  const input = screen.getByLabelText(etiqueta);
  await userEvent.clear(input);
  await userEvent.type(input, valor);
}

describe("SesionPoliticaPanel (HU #14835)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    getMock.mockResolvedValue({ idleTimeoutMinutes: 60, warnAfterMinutes: 55 });
  });

  it("muestra el estado cargando y luego 60 y 55", async () => {
    renderPanel();
    expect(screen.getByTestId("sesion-loading")).toBeInTheDocument();
    expect(await screen.findByLabelText(CIERRE)).toHaveValue(60);
    expect(screen.getByLabelText(AVISO)).toHaveValue(55);
  });

  it("estado vacío: sin valores del servidor usa 60 y 55", async () => {
    getMock.mockResolvedValue(null);
    renderPanel();
    expect(await screen.findByLabelText(CIERRE)).toHaveValue(60);
    expect(screen.getByLabelText(AVISO)).toHaveValue(55);
  });

  it("error de carga: muestra el motivo y permite reintentar", async () => {
    getMock.mockRejectedValueOnce(new ApiError(500, "boom"));
    renderPanel();
    expect(
      await screen.findByText("No se pudieron cargar los minutos de sesión"),
    ).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByLabelText(CIERRE)).toHaveValue(60);
  });

  it("guardar 45 y 40 llama al PUT con el cuerpo correcto y confirma", async () => {
    putMock.mockResolvedValue({ idleTimeoutMinutes: 45, warnAfterMinutes: 40 });
    renderPanel();
    await screen.findByLabelText(CIERRE);
    await escribir(CIERRE, "45");
    await escribir(AVISO, "40");
    await userEvent.click(screen.getByRole("button", { name: "Guardar cambios" }));
    await waitFor(() =>
      expect(putMock).toHaveBeenCalledWith({ idleTimeoutMinutes: 45, warnAfterMinutes: 40 }),
    );
    expect(await screen.findByText(/Cambios guardados/)).toBeInTheDocument();
    expect(screen.getByLabelText(CIERRE)).toHaveValue(45);
  });

  it("aviso mayor o igual que el cierre deshabilita guardar y muestra el motivo", async () => {
    renderPanel();
    await screen.findByLabelText(CIERRE);
    await escribir(AVISO, "60");
    expect(screen.getByRole("button", { name: "Guardar cambios" })).toBeDisabled();
    expect(screen.getByTestId("sesion-motivo")).toHaveTextContent(/aviso deben ser menores/);
    expect(putMock).not.toHaveBeenCalled();
  });

  it("error del servidor muestra el mensaje y conserva lo escrito", async () => {
    putMock.mockRejectedValue(
      new ApiError(400, "Bad Request", {
        error: "minutos_invalidos",
        message: "Los minutos deben ser enteros positivos (máximo 10080).",
      }),
    );
    renderPanel();
    await screen.findByLabelText(CIERRE);
    await escribir(CIERRE, "45");
    await escribir(AVISO, "40");
    await userEvent.click(screen.getByRole("button", { name: "Guardar cambios" }));
    expect(await screen.findByTestId("sesion-error-servidor")).toHaveTextContent(
      /enteros positivos/,
    );
    expect(screen.getByLabelText(CIERRE)).toHaveValue(45);
    expect(screen.getByLabelText(AVISO)).toHaveValue(40);
  });
});
