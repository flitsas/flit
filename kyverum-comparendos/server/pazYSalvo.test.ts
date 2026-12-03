import express from "express";
import type { AddressInfo } from "node:net";
import { afterAll, beforeEach, describe, expect, it, vi } from "vitest";

const simit = vi.hoisted(() => ({ consultarPazSalvo: vi.fn(), consultarNit: vi.fn() }));
const runt = vi.hoisted(() => ({ consultarDocumentos: vi.fn(), verificacionConfigurada: vi.fn(() => true) }));
const conectores = vi.hoisted(() => ({ ANTIOQUIA: vi.fn(), CUNDINAMARCA: vi.fn() }));
vi.mock("./simit", async original => ({ ...(await original<typeof import("./simit")>()), consultarPazSalvo: simit.consultarPazSalvo, consultarNit: simit.consultarNit }));
vi.mock("./documentosVehiculo", async original => ({ ...(await original<typeof import("./documentosVehiculo")>()), ...runt }));
vi.mock("./impuestos/consultar", () => ({ CONECTORES: conectores, PRECONDICION: {} }));
vi.mock("./db", async original => ({ ...(await original<typeof import("./db")>()), audit: vi.fn(async () => undefined) }));

const { pazYSalvo, registerServicioPazYSalvo } = await import("./pazYSalvo");
const { PDFDocument } = await import("pdf-lib");
const paginas = async (b64: string) => (await PDFDocument.load(Buffer.from(b64, "base64"))).getPageCount();
// Una foto mínima válida (PNG de 1×1) y un PDF de una página, como recibos aportados.
const PNG_1X1 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";

const ENTRADA: import("./pazYSalvo").EntradaPazYSalvo = {
  placa: "ABC123",
  propietario: { tipo: "C", numero: "1000000001", nombre: "Persona Vendedora" },
  partes: [{ rol: "vendedor", tipo: "C", numero: "1000000001" }, { rol: "comprador", tipo: "C", numero: "1000000002" }],
};
const limpio = { pazSalvo: true, multas: [], huella: "h" };
const vehiculo = (departamento: string, servicio = "Particular") => ({ resultado: "ok", soat: null, rtm: null, vehiculo: { organismo: "STRIA TTOyTTE MCPAL SABANETA", departamento, ciudad: null, servicio, clase: null, modelo: 2020, cilindraje: null, marca: null, linea: null, vin: null } });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["setTimeout"] });
  vi.clearAllMocks();
  simit.consultarPazSalvo.mockResolvedValue(limpio);
  runt.consultarDocumentos.mockResolvedValue(vehiculo("ANTIOQUIA"));
  conectores.ANTIOQUIA.mockResolvedValue({ vigencias: [{ vigencia: 2026, valor: 0, estado: "al_dia" }] });
  conectores.CUNDINAMARCA.mockResolvedValue({ vigencias: [{ vigencia: 2026, valor: 0, estado: "al_dia" }] });
});
const correr = async (datos = ENTRADA) => { const p = pazYSalvo(datos); await vi.runAllTimersAsync(); return p; };

describe("paz y salvo para el traspaso", () => {
  it("todo al día en Antioquia: paz y salvo con constancia PDF", async () => {
    const r = await correr();
    expect(r.estado).toBe("paz_y_salvo");
    expect(r.impuesto).toMatchObject({ aplica: true, estado: "al_dia", departamento: "ANTIOQUIA" });
    // Placa y los dos documentos; el del vendedor no se repite aunque venga como propietario y como parte.
    expect(simit.consultarPazSalvo.mock.calls.map(c => c[0])).toEqual(["ABC123", "1000000001", "1000000002"]);
    expect(Buffer.from(r.constancia!, "base64").subarray(0, 5).toString()).toBe("%PDF-");
    expect(conectores.ANTIOQUIA).toHaveBeenCalledWith("ABC123", "1000000001", expect.objectContaining({ propietario: "Persona Vendedora", modelo: 2020 }), "C");
  });

  it("por placa cuenta lo pendiente, no la marca del SIMIT (que es de personas y llega en false sin multas)", async () => {
    simit.consultarPazSalvo.mockImplementation(async (f: string) => (f === "ABC123" ? { pazSalvo: false, multas: [], huella: "p" } : limpio));
    expect((await correr()).estado).toBe("paz_y_salvo");
    simit.consultarPazSalvo.mockImplementation(async (f: string) => (f === "ABC123" ? { pazSalvo: true, multas: [{ valorPagar: 300_000 }], huella: "p" } : limpio));
    const r = await correr();
    expect(r.estado).toBe("con_pendientes");
    expect(r.simit[0]).toMatchObject({ consulta: "placa", pazSalvo: false, pendientes: 1 });
  });

  it("el impuesto se valida en cualquier departamento con conector, con el documento y su tipo", async () => {
    runt.consultarDocumentos.mockResolvedValue(vehiculo("CUNDINAMARCA"));
    const certDepto = await PDFDocument.create(); certDepto.addPage();
    conectores.CUNDINAMARCA.mockResolvedValueOnce({ vigencias: [{ vigencia: 2026, valor: 0, estado: "al_dia" }], certificadoPdf: Buffer.from(await certDepto.save()) });
    const r = await correr();
    expect(r).toMatchObject({ estado: "paz_y_salvo", impuesto: { aplica: true, estado: "al_dia", departamento: "CUNDINAMARCA" } });
    expect(conectores.CUNDINAMARCA).toHaveBeenCalledWith("ABC123", "1000000001", expect.any(Object), "C");
    expect(conectores.ANTIOQUIA).not.toHaveBeenCalled();
    // La constancia une primero el PDF del certificado departamental de impuestos y luego la consulta SIMIT.
    expect(await paginas(r.constancia!)).toBe(2);
  });

  it("sin consulta en línea en el departamento se pide el recibo; con el recibo, la constancia lo trae al final", async () => {
    runt.consultarDocumentos.mockResolvedValue(vehiculo("CHOCO"));
    const sinRecibo = await correr();
    expect(sinRecibo).toMatchObject({ estado: "requiere_recibo", impuesto: { estado: "requiere_recibo", departamento: "CHOCO", admiteRecibo: true } });
    expect(sinRecibo.constancia).toBeUndefined();
    const conFoto = await correr({ ...ENTRADA, recibo: { tipo: "image/png", base64: PNG_1X1 } });
    expect(conFoto).toMatchObject({ estado: "paz_y_salvo", impuesto: { estado: "recibo_aportado" } });
    const sola = await paginas((await correr({ ...ENTRADA, placa: "ABC124" }).then(async () => { runt.consultarDocumentos.mockResolvedValue(vehiculo("ANTIOQUIA")); return correr(); })).constancia!);
    expect(await paginas(conFoto.constancia!)).toBe(sola + 1);
    // Un PDF aportado entra con todas sus páginas.
    runt.consultarDocumentos.mockResolvedValue(vehiculo("CHOCO"));
    const recibo = await PDFDocument.create(); recibo.addPage(); recibo.addPage();
    const conPdf = await correr({ ...ENTRADA, recibo: { tipo: "application/pdf", base64: Buffer.from(await recibo.save()).toString("base64") } });
    expect(await paginas(conPdf.constancia!)).toBe(sola + 2);
  });

  it("si el portal del departamento falla, no es paz y salvo, pero admite el recibo de la persona", async () => {
    conectores.ANTIOQUIA.mockRejectedValue(new Error("portal 500"));
    expect((await correr()).impuesto).toMatchObject({ estado: "no_disponible", admiteRecibo: true });
    expect((await correr({ ...ENTRADA, recibo: { tipo: "image/png", base64: PNG_1X1 } })).estado).toBe("paz_y_salvo");
  });

  it("servicio público en Antioquia: no es sujeto del impuesto departamental", async () => {
    runt.consultarDocumentos.mockResolvedValue(vehiculo("ANTIOQUIA", "Público"));
    expect((await correr()).impuesto.estado).toBe("no_aplica");
  });

  it("un comparendo pendiente del comprador deja el trámite con pendientes y sin constancia", async () => {
    simit.consultarPazSalvo.mockImplementation(async (f: string) => (f === "1000000002" ? { pazSalvo: false, multas: [{ valorPagar: 604_000 }], huella: "x" } : limpio));
    const r = await correr();
    expect(r.estado).toBe("con_pendientes");
    expect(r.constancia).toBeUndefined();
    expect(r.simit.find(f => f.consulta === "comprador")).toMatchObject({ pazSalvo: false, pendientes: 1, valor: 604_000 });
  });

  it("una empresa que vende se consulta por NIT en la consulta de infractor, no en el campo general", async () => {
    simit.consultarNit.mockResolvedValue({ multas: [{ valorPagar: 1_200_000 }], huella: "n" });
    const r = await correr({ ...ENTRADA, propietario: { tipo: "N", numero: "890903938", nombre: "Empresa Vendedora SAS" }, partes: [{ rol: "vendedor", tipo: "N", numero: "890903938" }, ENTRADA.partes[1]] });
    expect(simit.consultarNit).toHaveBeenCalledWith("890903938");
    expect(simit.consultarPazSalvo.mock.calls.map(c => c[0])).toEqual(["ABC123", "1000000002"]);
    expect(r.simit.find(f => f.consulta === "vendedor")).toMatchObject({ pazSalvo: false, pendientes: 1 });
    expect(r.estado).toBe("con_pendientes");
  });

  it("deuda del impuesto: con pendientes, con las vigencias", async () => {
    conectores.ANTIOQUIA.mockResolvedValue({ vigencias: [{ vigencia: 2025, valor: 380_000, estado: "en_mora" }, { vigencia: 2026, valor: 0, estado: "al_dia" }] });
    const r = await correr();
    expect(r.estado).toBe("con_pendientes");
    expect(r.impuesto.vigencias).toEqual([{ vigencia: 2025, valor: 380_000, estado: "en_mora" }]);
  });

  it("una fuente caída nunca se lee como paz y salvo", async () => {
    simit.consultarPazSalvo.mockImplementation(async (f: string) => { if (f === "ABC123") throw new Error("la consulta respondió 503"); return limpio; });
    expect((await correr()).estado).toBe("no_disponible");
    simit.consultarPazSalvo.mockResolvedValue(limpio);
    conectores.ANTIOQUIA.mockRejectedValue(new Error("Antioquia: cuestionario 500/sin código"));
    expect((await correr()).estado).toBe("no_disponible");
    conectores.ANTIOQUIA.mockResolvedValue({ vigencias: [] });
    expect((await correr()).impuesto).toMatchObject({ estado: "no_disponible", motivo: "el portal del impuesto de Antioquia no encontró el vehículo con el documento de quien vende" });
  });

  it("el vehículo a nombre de otro en el RUNT: impuesto sin dato", async () => {
    runt.consultarDocumentos.mockResolvedValue({ resultado: "otro_propietario", soat: null, rtm: null });
    const r = await correr();
    expect(r).toMatchObject({ estado: "no_disponible", impuesto: { estado: "no_disponible", motivo: expect.stringMatching(/no figura a nombre del vendedor/) } });
  });
});

describe("ruta del servicio", () => {
  // Como en server/index.ts: la ruta del servicio se registra antes del lector JSON general.
  const app = express();
  registerServicioPazYSalvo(app);
  app.use(express.json());
  const server = app.listen(0, "127.0.0.1");
  const url = () => `http://127.0.0.1:${(server.address() as AddressInfo).port}/api/servicio/paz-y-salvo`;
  afterAll(() => { server.close(); });
  const post = (body: unknown, clave?: string) => fetch(url(), { method: "POST", headers: { "content-type": "application/json", ...(clave ? { authorization: `Bearer ${clave}` } : {}) }, body: JSON.stringify(body) });

  it("sin la clave del servicio responde 401, también si la clave configurada es corta", async () => {
    vi.useRealTimers();
    process.env.SERVICIO_SOPORTE_KEY = "x".repeat(40);
    expect((await post(ENTRADA)).status).toBe(401);
    expect((await post(ENTRADA, "otra-clave-que-no-es")).status).toBe(401);
    // Sin clave no se lee el cuerpo: un JSON roto no llega al lector (sería 400).
    expect((await fetch(url(), { method: "POST", headers: { "content-type": "application/json" }, body: "{roto" })).status).toBe(401);
    process.env.SERVICIO_SOPORTE_KEY = "corta";
    expect((await post(ENTRADA, "corta")).status).toBe(401);
  });

  it("datos inválidos: 400 con los campos", async () => {
    vi.useRealTimers();
    process.env.SERVICIO_SOPORTE_KEY = "k".repeat(40);
    const r = await post({ ...ENTRADA, placa: "ABC-1234X" }, "k".repeat(40));
    expect(r.status).toBe(400);
    expect((await r.json()).campos).toContain("placa");
  });
});
