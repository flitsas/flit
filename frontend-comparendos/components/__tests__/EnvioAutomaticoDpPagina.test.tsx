import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Pagina from "@/app/(app)/admin/envio-automatico-dp/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { estadoTextos, resumenTexto } from "@/lib/__tests__/textos-ejemplo";
import type { EstadoTextos } from "@/lib/textosDp";

// El SuperAdmin enciende el envío automático de cartas de una empresa (HU #14614; en cartas desde DP 2.0). La API se simula y guarda.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a), apiGetBlob: async () => new Blob(["%PDF"], { type: "application/pdf" }) }));
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: { usuario: { esSuperAdmin: true } }, cargando: false, error: null }) }));
URL.createObjectURL = () => "blob:vista";
URL.revokeObjectURL = () => {};

let config: { hasRightPetitionModule: boolean; dpAutomaticoActivo: boolean; dpAutomaticoTopeDiario: number; dpInsistenciaAutomaticaActiva: boolean };
let textos: EstadoTextos;
let alGuardar: () => void;
/** La configuración de la segunda empresa se demora hasta que se llama. */
let llegaLaDos: () => void;
beforeEach(() => {
  config = { hasRightPetitionModule: true, dpAutomaticoActivo: false, dpAutomaticoTopeDiario: 50, dpInsistenciaAutomaticaActiva: false };
  textos = estadoTextos();
  alGuardar = () => {};
  apiFetch.mockImplementation(async (ruta: string, op?: { method?: string; body?: { activo?: boolean; insistenciaActiva?: boolean; topeDiario?: number } }) => {
    if (ruta === "/admin/empresas") return [{ id: "e1", nombre: "Empresa Uno" }, { id: "e2", nombre: "Empresa Dos" }];
    if (ruta === "/admin/empresas/e2/configuracion") return new Promise((responder) => (llegaLaDos = () => responder({ empresaId: "e2", hasRightPetitionModule: true, dpAutomaticoActivo: false, dpAutomaticoTopeDiario: 7 })));
    if (ruta === "/admin/empresas/e1/configuracion") return { empresaId: "e1", ...config };
    if (ruta === "/textos-dp") return textos;
    if (ruta === "/admin/empresas/e1/envio-automatico-dp") {
      alGuardar();
      const { activo = config.dpAutomaticoActivo, topeDiario = config.dpAutomaticoTopeDiario, insistenciaActiva = config.dpInsistenciaAutomaticaActiva } = op!.body!;
      config = { ...config, dpAutomaticoActivo: activo, dpAutomaticoTopeDiario: topeDiario, dpInsistenciaAutomaticaActiva: insistenciaActiva };
      return { empresaId: "e1", ...config };
    }
    throw new Error(`sin simular ${ruta}`);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

const abrir = async () => {
  await act(async () => void render(<ToastProvider><Pagina /></ToastProvider>));
  await act(async () => void fireEvent.change(screen.getByLabelText("Empresa"), { target: { value: "e1" } }));
};
const interruptor = () => screen.getByRole("switch", { name: "Enviar las cartas sin que nadie las revise" }) as HTMLButtonElement;
const deInsistir = () => screen.getByRole("switch", { name: "Insistir cuando el organismo no contesta" }) as HTMLButtonElement;
const encendido = () => interruptor().getAttribute("aria-checked");
const tope = () => screen.getByLabelText("Tope diario") as HTMLInputElement;
const guardar = () => screen.getByRole("button", { name: "Guardar" }) as HTMLButtonElement;
const tocar = (e: HTMLElement) => act(async () => void fireEvent.click(e));
const puts = () => apiFetch.mock.calls.filter(([, op]) => op?.method === "PUT").map(([ruta, op]) => [ruta, op.body]);
const dialogo = () => within(screen.getByRole("dialog"));

describe("envío automático de cartas", () => {
  it("empieza apagado y pide el texto de esa empresa", async () => {
    await abrir();
    expect(encendido()).toBe("false");
    expect(tope().value).toBe("50");
    expect(guardar().disabled).toBe(true);
    expect(apiFetch.mock.calls.find(([r]) => r === "/textos-dp")![1].query).toMatchObject({ empresa: "e1" });
    expect(screen.getByText(/texto de FLIT, versión 1/i)).toBeInTheDocument();
  });

  it("encenderlo se confirma: salen correos sin que nadie los mire", async () => {
    await abrir();
    await tocar(interruptor());
    expect(puts()).toHaveLength(0);
    expect(dialogo().getByText(/hasta 50 cartas por día/)).toBeInTheDocument();
    await tocar(dialogo().getByRole("button", { name: "Volver" }));
    expect(encendido()).toBe("false");
    await tocar(interruptor());
    await tocar(dialogo().getByRole("button", { name: "Encender" }));
    expect(puts()).toEqual([["/admin/empresas/e1/envio-automatico-dp", { activo: true, topeDiario: 50 }]]);
    expect(encendido()).toBe("true");
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("al elegir otra empresa no quedan a la vista los datos ni los botones de la anterior", async () => {
    config.dpAutomaticoActivo = true;
    await abrir();
    expect(encendido()).toBe("true");
    await act(async () => void fireEvent.change(screen.getByLabelText("Empresa"), { target: { value: "e2" } }));
    expect(screen.queryByRole("switch")).toBeNull();
    expect(screen.queryByRole("button", { name: "Guardar" })).toBeNull();
    expect(screen.queryByText(/texto de FLIT, versión 1/i)).toBeNull();
    await act(async () => llegaLaDos());
    expect([encendido(), tope().value]).toEqual(["false", "7"]);
  });

  it("apagarlo es inmediato", async () => {
    config.dpAutomaticoActivo = true;
    await abrir();
    await tocar(interruptor());
    expect(puts()[0][1]).toEqual({ activo: false });
    expect(encendido()).toBe("false");
  });

  it("si no se pudo encender, lo dice en el diálogo y sigue apagado", async () => {
    alGuardar = () => {
      throw new ApiError(409, "texto de la API", "CAPACIDAD_DP_INACTIVA");
    };
    await abrir();
    await tocar(interruptor());
    await tocar(dialogo().getByRole("button", { name: "Encender" }));
    expect(dialogo().getByText(/no tiene el módulo de derechos de petición/)).toBeInTheDocument();
    expect(encendido()).toBe("false");
  });

  it("sin un texto aprobado dice que no sale nada, también al encender", async () => {
    textos = estadoTextos({ vigente: null, flit: null });
    await abrir();
    expect(screen.getByRole("link", { name: "Ir al texto de FLIT" })).toHaveAttribute("href", "/admin/textos-dp");
    await tocar(interruptor());
    expect(dialogo().getByText(/no sale ninguna carta ni insistencia\. Empezarán a salir el día en que se apruebe uno/)).toBeInTheDocument();
  });

  it("dice quién aprobó el texto propio y deja ver la carta", async () => {
    textos = estadoTextos({ vigente: resumenTexto({ numero: 4, esDeFlit: false, aprobadaPor: "abogado@uno.test", nota: "Ajuste." }) });
    await abrir();
    expect(screen.getByText(/texto propio, versión 4/i)).toBeInTheDocument();
    expect(screen.getByText(/por abogado@uno\.test\. «Ajuste\.»/)).toBeInTheDocument();
    await tocar(screen.getByRole("button", { name: "Ver la carta" }));
    expect(dialogo().getByText("Versión 4")).toBeInTheDocument();
  });

  it("sin el módulo no se puede encender y se explica", async () => {
    config.hasRightPetitionModule = false;
    await abrir();
    expect(interruptor().disabled).toBe(true);
    expect(guardar().disabled).toBe(true);
    expect(screen.getByText(/no tiene el módulo de derechos de petición/)).toBeInTheDocument();
  });

  it("un tope fuera de 1 a 500 no se envía; uno válido viaja solo, sin el encendido", async () => {
    config.dpAutomaticoActivo = true;
    await abrir();
    for (const malo of ["0", "501", ""]) {
      fireEvent.change(tope(), { target: { value: malo } });
      expect(screen.getByText(/entre 1 y 500/)).toBeInTheDocument();
      expect(guardar().disabled).toBe(true);
    }
    fireEvent.change(tope(), { target: { value: "20" } });
    await tocar(guardar());
    expect(puts()).toEqual([["/admin/empresas/e1/envio-automatico-dp", { topeDiario: 20 }]]);
    expect([encendido(), tope().value]).toEqual(["true", "20"]);
  });

  it("si otra persona lo apagó mientras tanto, guardar el tope no lo enciende y la pantalla lo muestra apagado", async () => {
    config.dpAutomaticoActivo = true;
    await abrir();
    config.dpAutomaticoActivo = false;
    fireEvent.change(tope(), { target: { value: "20" } });
    await tocar(guardar());
    expect(config).toMatchObject({ dpAutomaticoActivo: false, dpAutomaticoTopeDiario: 20 });
    expect([encendido(), tope().value]).toEqual(["false", "20"]);
  });

  it("la insistencia tiene su propio interruptor: se confirma y no toca el de las cartas", async () => {
    await abrir();
    expect(screen.getByText("Apagado")).toBeInTheDocument();
    await tocar(deInsistir());
    expect(puts()).toHaveLength(0);
    expect(dialogo().getByText("¿Encender la insistencia automática?")).toBeInTheDocument();
    expect(dialogo().getByText(/También insiste en las cartas que ya están vencidas/)).toBeInTheDocument();
    await tocar(dialogo().getByRole("button", { name: "Encender" }));
    expect(puts()).toEqual([["/admin/empresas/e1/envio-automatico-dp", { insistenciaActiva: true, topeDiario: 50 }]]);
    expect([deInsistir().getAttribute("aria-checked"), encendido()]).toEqual(["true", "false"]);
    expect(screen.getByText("Solo insistencias")).toBeInTheDocument();
    await tocar(deInsistir());
    expect(puts()[1][1]).toEqual({ insistenciaActiva: false });
    expect(screen.getByText("Apagado")).toBeInTheDocument();
  });

  it("si los organismos contestan donde FLIT no lee, el diálogo dice por qué no se enciende", async () => {
    alGuardar = () => {
      throw new ApiError(409, "Los organismos le contestan a esta empresa en un correo que FLIT no lee.", "RESPUESTAS_FUERA_DE_FLIT");
    };
    await abrir();
    await tocar(deInsistir());
    await tocar(dialogo().getByRole("button", { name: "Encender" }));
    expect(dialogo().getByText(/un correo que FLIT no lee/)).toBeInTheDocument();
    expect(deInsistir().getAttribute("aria-checked")).toBe("false");
  });

  it("como guarda al instante, tocar su título o su ayuda no lo enciende", async () => {
    await abrir();
    await tocar(screen.getByText("Enviar las cartas sin que nadie las revise"));
    await tocar(screen.getByText(/Quedó apagado en todas/));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(puts()).toHaveLength(0);
  });
});
