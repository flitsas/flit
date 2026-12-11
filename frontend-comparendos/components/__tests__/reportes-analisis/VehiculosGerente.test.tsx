import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import VehiculosPage from "@/app/(app)/reportes/vehiculos/page";
import { normalizarPlaca, textoConductor } from "@/components/reportes/vehiculos/VehiculosReporte";
import { ApiError } from "@/lib/api";
import { P } from "@/lib/nav";

// Epic #14971, HU #14982: Reportes › Vehículos. API, sesión y navegación simuladas: nada sale a la red.
// Uso de ejemplo: el gerente abre /reportes/vehiculos, ve las placas por valor, abre la ficha de GZL987 y los conductores.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
let sesion: unknown = null;
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion, cargando: false, error: null }) }));
let busqueda = "";
const push = vi.fn();
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(busqueda),
  useRouter: () => ({ replace: vi.fn(), push }),
  usePathname: () => "/reportes/vehiculos",
}));
const abrir = vi.fn();
vi.mock("@/components/detalle/useAbrirDetalle", () => ({ useAbrirDetalle: () => abrir }));
vi.mock("@/components/Toast", () => ({ useToast: () => ({ show: vi.fn() }) }));

const gestora = {
  usuario: { id: "u1", email: "g@x.test", esSuperAdmin: false },
  permisos: [P.bandejaVer, P.reportesVer],
  empresa: { id: "e1", nombre: "Gestora Uno", capacidades: { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: true } },
};
const superAdmin = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };

const vehiculos = {
  placas: [
    { placa: "GZL987", cantidad: 33, organismos: 2, valor: 31_500_000 },
    { placa: "LLX518", cantidad: 23, organismos: 1, valor: 15_500_000 },
  ],
  total: 45,
  pagina: 1,
};
const ficha = {
  placa: "GZL987",
  pendientes: { cantidad: 33, valor: 31_500_000 },
  resueltos: 6,
  conDp: 4,
  favorables: 2,
  coactivo: { cantidad: 3, valor: 2_800_000 },
  organismos: 2,
  primera: "2024-02-03",
  ultima: "2026-11-21",
  comparendos: [
    { id: "c1", numero: "11001000000053578888", organismo: "Bogotá D.C.", codigo: "C29", fechaImposicion: "2026-11-21", estadoLegal: "Vencido", tieneDp: false, activo: true, valor: 633_105 },
    { id: "c2", numero: "25175000000041876220", organismo: "Chía", codigo: "C29", fechaImposicion: "2025-06-14", estadoLegal: "Pagado", tieneDp: true, activo: true, valor: 604_054 },
  ],
  pagina: 1,
  total: 39,
};
const conductores = {
  sinConductor: 1204,
  conductores: [{ ref: "3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11", tipoDocumento: "CC", documentoEnmascarado: "···4521", nombreCorto: "Juan P. R.", cantidad: 7, valor: 4_200_000, codigoFrecuente: "C29" }],
};
const gestion = {
  alcance: { empresa: null, nit: null, desde: null, hasta: null },
  gestion: { conPeriodo: false, operacion: { evitables: { soat: { cantidad: 434, valor: 542_800_000 }, tecnicoMecanica: { cantidad: 392, valor: 245_900_000 } } }, topOrganismos: [] },
};

let respuestas: Record<string, () => unknown>;
beforeEach(() => {
  sesion = gestora;
  busqueda = "";
  respuestas = {
    "/reportes/vehiculos": () => vehiculos,
    "/reportes/vehiculos/GZL987": () => ficha,
    "/reportes/vehiculos/XYZ999": () => Promise.reject(new ApiError(404, "No se encontró el recurso.")),
    "/reportes/conductores": () => conductores,
    "/reportes/gestion": () => gestion,
    "/monitoreo/nits": () => [],
    "/admin/empresas": () => [],
  };
  apiFetch.mockImplementation(async (r: string) => {
    const f = respuestas[r];
    if (!f) throw new Error(`ruta sin simular: ${r}`);
    return f();
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  push.mockReset();
  abrir.mockReset();
});

const llamada = (r: string) => apiFetch.mock.calls.find(([x]) => x === r)?.[1];

describe("Reportes › Vehículos (Epic #14971, HU #14982)", () => {
  it("AC1: las placas por valor, 20 por página; «Ver en la bandeja» abre sus pendientes y la placa abre la ficha", async () => {
    render(<VehiculosPage />);
    const ranking = await screen.findByTestId("placas-ranking");
    await within(ranking).findByRole("link", { name: /^GZL987: 33 comparendos pendientes ante 2 organismos por \$\s31\.500\.000\. Ver en la bandeja$/ });
    expect(within(ranking).getByRole("link", { name: /^GZL987/ }).getAttribute("href")).toBe("/bandeja?placas=GZL987&pagado=false&origen=reportes");
    // Sin fechas, lo pendiente a hoy: no se manda periodo.
    expect(llamada("/reportes/vehiculos").query).toMatchObject({ desde: null, hasta: null, pagina: 1 });
    expect(screen.getByTestId("vehiculos-alcance").textContent).toMatch(/Placas: lo pendiente a hoy/);
    fireEvent.click(within(ranking).getByRole("button", { name: "Ver la ficha de GZL987" }));
    // BREGUET: la placa entra con push, así «atrás» cierra la ficha.
    expect(push).toHaveBeenCalledWith("/reportes/vehiculos?placa=GZL987", { scroll: false });
    // 45 placas: hay paginación con la página siguiente.
    fireEvent.click(within(ranking).getByRole("button", { name: /siguiente/i }));
    expect(apiFetch.mock.calls.filter(([r]) => r === "/reportes/vehiculos").at(-1)![1].query.pagina).toBe(2);
  });

  it("AC1 (REX): al cambiar empresa, NIT o periodo, el ranking vuelve a la página 1", async () => {
    const vista = render(<VehiculosPage />);
    const ranking = await screen.findByTestId("placas-ranking");
    await within(ranking).findByRole("link", { name: /^GZL987/ });
    fireEvent.click(within(ranking).getByRole("button", { name: /siguiente/i }));
    expect(apiFetch.mock.calls.filter(([r]) => r === "/reportes/vehiculos").at(-1)![1].query.pagina).toBe(2);
    busqueda = "nit=n1";
    vista.rerender(<VehiculosPage />);
    await within(screen.getByTestId("placas-ranking")).findByRole("link", { name: /^GZL987/ });
    const ultima = apiFetch.mock.calls.filter(([r]) => r === "/reportes/vehiculos").at(-1)![1].query;
    expect(ultima).toMatchObject({ nit: "n1", pagina: 1 });
  });

  it("AC2: la ficha muestra pendientes, resueltos, DP, coactivo, fechas y su tabla; «Abrir en la bandeja» trae toda la historia", async () => {
    busqueda = "placa=gzl-987";
    render(<VehiculosPage />);
    const f = await screen.findByTestId("ficha-placa");
    await within(f).findByText(/Infracciones entre el .+ y el .+ · ante 2 organismos/);
    expect(llamada("/reportes/vehiculos/GZL987").query).toMatchObject({ pagina: 1 });
    for (const t of ["Pendientes", "Resueltos", "Con DP", "En cobro coactivo"]) expect(within(f).getByText(t)).toBeTruthy();
    expect(within(f).getByText("Vencido")).toBeTruthy();
    expect(within(f).getByText("Pagado")).toBeTruthy();
    expect(within(f).getByRole("link", { name: "Abrir los 39 comparendos en la bandeja" }).getAttribute("href")).toBe("/bandeja?placas=GZL987&activos=todos&origen=reportes");
    fireEvent.click(within(f).getByText("11001000000053578888"));
    expect(abrir).toHaveBeenCalledWith("c1");
    fireEvent.click(within(f).getByRole("button", { name: "Cerrar ficha" }));
    expect(push).toHaveBeenLastCalledWith("/reportes/vehiculos", { scroll: false });
  });

  it("AC2: buscar escribe la placa normalizada", async () => {
    render(<VehiculosPage />);
    await screen.findByTestId("placas-ranking");
    fireEvent.change(screen.getByLabelText("Placa"), { target: { value: " gzl 987 " } });
    fireEvent.click(screen.getByRole("button", { name: "Ver ficha" }));
    expect(push).toHaveBeenCalledWith("/reportes/vehiculos?placa=GZL987", { scroll: false });
  });

  it("AC3: una placa sin comparendos dice que no los tiene, sin error técnico", async () => {
    busqueda = "placa=XYZ999";
    render(<VehiculosPage />);
    expect(await screen.findByText("La placa XYZ999 no tiene comparendos en esta empresa.")).toBeTruthy();
    expect(screen.queryByText(/No se pudo cargar la ficha/)).toBeNull();
  });

  it("AC4: conductores con documento enmascarado y nombre abreviado; el enlace no lleva el documento", async () => {
    busqueda = "desde=2026-11-01&hasta=2026-11-30";
    render(<VehiculosPage />);
    const c = await screen.findByTestId("conductores");
    const enlace = await within(c).findByRole("link", { name: /^CC ···4521 · Juan P\. R\.: 7 comparendos/ });
    expect(enlace.textContent).toBe("CC ···4521 · Juan P. R.");
    expect(enlace.getAttribute("href")).toBe(
      "/bandeja?mismoConductorQue=3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11&activos=todos&imposicionDesde=2026-11-01&imposicionHasta=2026-11-30&origen=reportes",
    );
    expect(enlace.getAttribute("href")).not.toMatch(/4521/);
    expect(within(c).getByText(/1\.204 comparendos sin conductor identificado no entran\./)).toBeTruthy();
    expect(llamada("/reportes/conductores").query).toMatchObject({ desde: "2026-11-01", hasta: "2026-11-30" });
  });

  it("AC4: el SuperAdmin sin empresa ve el ranking, pero la ficha y los conductores quedan desactivados con la razón a la vista", async () => {
    sesion = superAdmin;
    busqueda = "placa=GZL987";
    render(<VehiculosPage />);
    await screen.findByTestId("placas-ranking");
    expect(screen.getAllByText(/Elige una empresa para ver la ficha y los conductores/).length).toBeGreaterThan(0);
    expect((screen.getByLabelText("Placa") as HTMLInputElement).disabled).toBe(true);
    expect(screen.queryByTestId("ficha-placa")).toBeNull();
    expect(apiFetch.mock.calls.some(([r]) => r === "/reportes/conductores" || r === "/reportes/vehiculos/GZL987")).toBe(false);
    expect(apiFetch.mock.calls.some(([r]) => r === "/reportes/vehiculos")).toBe(true);
  });

  it("AC5: «Lo que se pudo evitar» también aquí, con el mismo enlace que en Gestión", async () => {
    render(<VehiculosPage />);
    const ev = await screen.findByTestId("vehiculos-evitables");
    expect((await within(ev).findByRole("link", { name: /^SOAT vencido \(D02\): 434 comparendos/ })).getAttribute("href")).toBe(
      "/bandeja?codigoInfraccion=D02&pagado=false&origen=reportes",
    );
  });

  it("AC6: si el ranking falla, avisa y ofrece reintentar sin tumbar lo demás", async () => {
    respuestas["/reportes/vehiculos"] = () => Promise.reject(new Error("Error del servidor."));
    render(<VehiculosPage />);
    const ranking = await screen.findByTestId("placas-ranking");
    expect(await within(ranking).findByText(/Error del servidor/)).toBeTruthy();
    expect(await screen.findByTestId("vehiculos-evitables")).toBeTruthy();
    expect(screen.getByTestId("conductores")).toBeTruthy();
  });

  it("REX (2.ª vuelta): con «todas las empresas», cada fila dice su empresa y abre la bandeja de esa empresa", async () => {
    sesion = superAdmin;
    respuestas["/reportes/vehiculos"] = () => ({
      placas: [
        { placa: "GZL987", cantidad: 3, organismos: 1, valor: 2_000_000, empresaId: "e1", empresa: "Renting" },
        { placa: "GZL987", cantidad: 2, organismos: 1, valor: 1_000_000, empresaId: "e2", empresa: "Bancolombia" },
      ],
      total: 2,
      pagina: 1,
    });
    render(<VehiculosPage />);
    const ranking = await screen.findByTestId("placas-ranking");
    const renting = await within(ranking).findByRole("link", { name: /^GZL987 de Renting: 3 comparendos/ });
    expect(renting.getAttribute("href")).toBe("/bandeja?placas=GZL987&pagado=false&empresa=e1&origen=reportes");
    expect(within(ranking).getByRole("link", { name: /^GZL987 de Bancolombia: 2 comparendos/ }).getAttribute("href")).toBe(
      "/bandeja?placas=GZL987&pagado=false&empresa=e2&origen=reportes",
    );
    expect(within(ranking).getByText("Renting")).toBeTruthy();
    expect(within(ranking).getByText("Bancolombia")).toBeTruthy();
  });

  it("HU #14990: «Descargar Excel» trae placas, conductores enmascarados y la ficha abierta, con su base en «Notas»", async () => {
    busqueda = "placa=GZL987";
    render(<VehiculosPage />);
    await screen.findByText("11001000000053578888");
    await within(screen.getByTestId("conductores")).findByRole("link", { name: /^CC ···4521/ });
    let blob: Blob | null = null;
    let nombre = "";
    const crear = vi.spyOn(URL, "createObjectURL").mockImplementation((b) => {
      blob = b as Blob;
      return "blob:prueba";
    });
    const revocar = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
    const clic = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      nombre = this.download;
    });
    const boton = screen.getByTestId("descargar-excel");
    expect((boton as HTMLButtonElement).disabled).toBe(false);
    fireEvent.click(boton);
    await waitFor(() => expect(nombre).not.toBe(""));
    const bytes = await new Promise<ArrayBuffer>((ok) => {
      const r = new FileReader();
      r.onload = () => ok(r.result as ArrayBuffer);
      r.readAsArrayBuffer(blob!);
    });
    crear.mockRestore();
    revocar.mockRestore();
    clic.mockRestore();
    const xml = new TextDecoder().decode(bytes);
    expect(nombre).toBe("reporte-vehiculos-gestora-uno-sin-periodo_hoy.xlsx");
    for (const t of ["Placas", "Conductores", "Ficha GZL987", "CC ···4521", "Juan P. R.", "11001000000053578888", "con el documento enmascarado"]) expect(xml).toContain(t);
    // El documento completo nunca está (no llega), y la referencia interna del conductor tampoco viaja al archivo.
    expect(xml).not.toContain("3f2c1a9e");
  });

  it("textos del conductor y de la placa", () => {
    expect(normalizarPlaca(" abc-12 3 ")).toBe("ABC123");
    expect(textoConductor({ tipoDocumento: "CE", documentoEnmascarado: "···0187", nombreCorto: "Diana M. G." })).toBe("CE ···0187 · Diana M. G.");
    expect(textoConductor({ tipoDocumento: null, documentoEnmascarado: "", nombreCorto: "Luis F. C." })).toBe("Luis F. C.");
  });
});
