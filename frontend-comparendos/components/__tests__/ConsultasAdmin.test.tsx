import { fireEvent, render, screen, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ConsultasAdmin } from "@/components/consultas/ConsultasAdmin";
import { ToastProvider } from "@/components/Toast";
import { ApiError, apiFetch } from "@/lib/api";
import type { CanalConsulta, ConfiguracionConsultasVista, ProveedorConsulta } from "@/lib/consultas";

vi.mock("@/lib/api", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/lib/api")>()),
  apiFetch: vi.fn(),
}));

const ruta = "/admin/empresas/e1/consultas";
const canalesSimit = [
  { canal: "SimitPlaca", etiqueta: "SIMIT por placa" },
  { canal: "SimitNit", etiqueta: "SIMIT por NIT o documento" },
];
const fcm: ProveedorConsulta = {
  clave: "fcm_simit",
  nombre: "SIMIT (FCM)",
  canales: ["SimitPlaca", "SimitNit"],
  conectado: false,
  motivo: "La fuente no está conectada en este ambiente",
};
const canalSinConfigurar: Omit<CanalConsulta, "canal" | "etiqueta"> = {
  configurado: false,
  encendido: false,
  modo: "HorasFijas",
  horas: [],
  intervaloMinutos: null,
  desde: null,
  hasta: null,
  soloDiasHabiles: false,
  descripcion: null,
  ultimaConsulta: null,
  ultimoResultado: null,
  proximaConsulta: null,
  proveedor: null,
};

function abrir(canales: CanalConsulta[], errorActivacion?: ApiError) {
  const vista: ConfiguracionConsultasVista = {
    estado: "Borrador",
    activadaEn: null,
    productoHabilitado: true,
    canales,
    proveedores: [fcm],
  };
  vi.mocked(apiFetch).mockImplementation(async (path, options) => {
    if (path === ruta && !options?.method) return vista;
    if (errorActivacion && path === `${ruta}/activar` && options?.method === "POST") throw errorActivacion;
    throw new Error(`Solicitud no simulada: ${options?.method} ${path}`);
  });
  render(
    <ToastProvider>
      <ConsultasAdmin empresaId="e1" />
    </ToastProvider>,
  );
}

async function controlesDe(etiqueta: string) {
  const grupo = (await screen.findByText(etiqueta, { selector: "legend" })).closest("fieldset")!;
  return within(grupo);
}

describe("ConsultasAdmin con SIMIT (FCM) desconectado", () => {
  beforeEach(() => {
    vi.mocked(apiFetch).mockReset();
  });

  it("muestra la opción deshabilitada y el motivo en placa y NIT sin configurar", async () => {
    abrir(canalesSimit.map((canal) => ({ ...canalSinConfigurar, ...canal })));

    for (const { etiqueta } of canalesSimit) {
      const controles = await controlesDe(etiqueta);
      const opcion = controles.getByRole("option", { name: "SIMIT (FCM) (no conectado)" });
      expect(opcion).toHaveValue("fcm_simit");
      expect(opcion).toBeDisabled();
      expect(controles.getByText("SIMIT (FCM): La fuente no está conectada en este ambiente")).toBeVisible();
    }
  });

  it.each(canalesSimit)("bloquea guardar encendido y activar con FCM guardado apagado en $etiqueta", async (canal) => {
    abrir([{ ...canalSinConfigurar, ...canal, configurado: true, proveedor: fcm.clave, horas: ["07:00"] }]);

    const controles = await controlesDe(canal.etiqueta);
    fireEvent.click(controles.getByRole("switch", { name: "Consultar este canal" }));

    expect(controles.getByText("SIMIT (FCM) no está conectado: no se puede encender.")).toBeVisible();
    const guardar = controles.getByRole("button", { name: "Guardar canal" });
    const activar = screen.getByRole("button", { name: "Activar" });
    expect(guardar).toBeDisabled();
    expect(activar).toBeDisabled();
    fireEvent.click(guardar);
    fireEvent.click(activar);
    expect(apiFetch).toHaveBeenCalledTimes(1);
  });

  it("muestra el rechazo de la API al activar con canales guardados encendidos", async () => {
    const mensaje = "El proveedor no está conectado para: SIMIT por placa, SIMIT por NIT o documento.";
    abrir(
      canalesSimit.map((canal) => ({ ...canalSinConfigurar, ...canal, configurado: true, encendido: true, proveedor: fcm.clave, horas: ["07:00"] })),
      new ApiError(422, mensaje, "PROVEEDOR_NO_CONECTADO"),
    );

    fireEvent.click(await screen.findByRole("button", { name: "Activar" }));
    const dialogo = within(await screen.findByRole("dialog"));
    fireEvent.click(dialogo.getByRole("button", { name: "Sí, activar" }));

    expect(await dialogo.findByText(mensaje)).toBeVisible();
    expect(apiFetch).toHaveBeenCalledWith(`${ruta}/activar`, { method: "POST" });
    expect(screen.getByText("Sin activar")).toBeVisible();
  });
});
