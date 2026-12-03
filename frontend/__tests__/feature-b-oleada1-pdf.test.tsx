// Feature B, Oleada 1 — botón «Descargar PDF» en LOG QX, en el detalle de un intento de Confirmación RUNT y en el
// historial por placa. La API está simulada; se renderizan los componentes reales.
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";

const m = vi.hoisted(() => ({
  fetchLogQxHitos: vi.fn(),
  descargarLogQxPdf: vi.fn(),
  getRuntConfirmationAttempt: vi.fn(),
  getRuntConfirmationAttemptRaw: vi.fn(),
  descargarIntentoRuntPdf: vi.fn(),
  listPlateHistory: vi.fn(),
  downloadPlateHistoryPdf: vi.fn(),
  guardarBlob: vi.fn(),
}));

vi.mock("next/link", () => ({
  default: (p: { href: string; children: ReactNode; className?: string }) => <a href={p.href} className={p.className}>{p.children}</a>,
}));
vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }), usePathname: () => "/", useSearchParams: () => new URLSearchParams() }));
vi.mock("@/lib/guardar-blob", () => ({ guardarBlob: m.guardarBlob }));
vi.mock("@/lib/api/admin-log-qx", async (orig) => ({
  ...(await orig<typeof import("@/lib/api/admin-log-qx")>()),
  fetchLogQxHitos: m.fetchLogQxHitos,
  descargarLogQxPdf: m.descargarLogQxPdf,
}));
vi.mock("@/lib/api/admin-runt-confirmation", async (orig) => ({
  ...(await orig<typeof import("@/lib/api/admin-runt-confirmation")>()),
  getRuntConfirmationAttempt: m.getRuntConfirmationAttempt,
  getRuntConfirmationAttemptRaw: m.getRuntConfirmationAttemptRaw,
  descargarIntentoRuntPdf: m.descargarIntentoRuntPdf,
}));
vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: { listPlateHistory: m.listPlateHistory, downloadPlateHistoryPdf: m.downloadPlateHistoryPdf },
}));

import { TrazabilidadScreen } from "@/components/logqx/TrazabilidadScreen";
import { IntentoDetalle } from "@/components/admin/plataforma/confirmacion-runt/IntentoDetalle";
import { HistorialPlaca } from "@/components/atom/modules/HistorialPlaca";
import { ToastProvider } from "@/components/admin/Toast";
import { RESERVA_BOTON_PDF_CLS } from "@/components/atom/BotonDescargarPdf";
import type { LogQxHitosResult } from "@/lib/api/admin-log-qx";
import type { RuntConfirmationAttemptRow } from "@/lib/api/admin-runt-confirmation";

const boton = () => screen.queryByRole("button", { name: /descargar pdf/i });
const pdf = (filename: string) => ({ blob: new Blob(["%PDF"]), filename });

afterEach(() => cleanup());
beforeEach(() => vi.clearAllMocks());

// ---------------------------------------------------------------------------------------- LOG QX
const SUB = "11111111-1111-1111-1111-111111111111";
const logqx = (): LogQxHitosResult =>
  ({
    radicacion: {
      id: SUB, procedureInstanceId: "inst", referenceNumber: "TRM-2026-000271", plate: "ABC123", procedureTypeName: "Matrícula inicial",
      clientTenantId: "t", clientTenantName: "AutoFlota", transitOfficeName: "Ibagué", divipoCode: "17001", documentoQx: "DOC",
      status: "registrado", attempts: 1, pollCount: 3, qxRegisterCode: 81, qxProcedureCode: null, rejectionReason: null,
      createdAt: "2026-08-18T17:40:00Z", registeredAt: null, lastPolledAt: null, completedAt: null, updatedAt: "2026-08-18T17:40:00Z",
      esperandoDesde: null, horasEsperando: null, intento: 1, totalIntentos: 1, hermanas: [{ id: SUB, intento: 1, status: "registrado", createdAt: "2026-08-18T17:40:00Z" }],
    },
    hitos: [],
  }) as unknown as LogQxHitosResult;

describe("LOG QX — trazabilidad de una radicación", () => {
  it("con la radicación cargada ofrece el botón en la cabecera y descarga con el nombre del servidor", async () => {
    m.fetchLogQxHitos.mockResolvedValue(logqx());
    m.descargarLogQxPdf.mockResolvedValue(pdf("logqx-TRM-2026-000271.pdf"));
    render(<TrazabilidadScreen submissionId={SUB} volverHref="/log-qx" />);
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    expect(within(screen.getByRole("banner")).getByRole("button", { name: /descargar pdf/i })).toBe(b);
    fireEvent.click(b);
    expect(await screen.findByText("Descarga iniciada: logqx-TRM-2026-000271.pdf")).toBeInTheDocument();
    expect(m.descargarLogQxPdf).toHaveBeenCalledWith(SUB, "TRM-2026-000271");
    expect(m.guardarBlob).toHaveBeenCalledWith(expect.any(Blob), "logqx-TRM-2026-000271.pdf");
  });

  it("sin botón si la radicación no cargó; el H-1 del servidor sale tal cual en alerta", async () => {
    m.fetchLogQxHitos.mockRejectedValueOnce(new Error("No se encontró"));
    render(<TrazabilidadScreen submissionId={SUB} volverHref="/log-qx" />);
    await screen.findByText(/No se encontró|No se pudo cargar/);
    expect(boton()).toBeNull();
    cleanup();

    m.fetchLogQxHitos.mockResolvedValue(logqx());
    m.descargarLogQxPdf.mockRejectedValue(new Error("No se pudo generar el PDF del LOG QX: fallo al armar el archivo."));
    render(<TrazabilidadScreen submissionId={SUB} volverHref="/log-qx" />);
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo generar el PDF del LOG QX: fallo al armar el archivo.");
    expect(m.guardarBlob).not.toHaveBeenCalled();
  });

  it("al cambiar de radicación (tira de intentos) no queda el aviso de la anterior ni se ofrece mientras carga", async () => {
    const OTRA = "99999999-9999-9999-9999-999999999999";
    const base = logqx();
    const dos = { ...base, radicacion: { ...base.radicacion, totalIntentos: 2, hermanas: [
      { id: SUB, intento: 1, status: "rechazado", createdAt: "2026-08-18T17:40:00Z" },
      { id: OTRA, intento: 2, status: "registrado", createdAt: "2026-08-20T17:40:00Z" },
    ] } } as LogQxHitosResult;
    let soltar: () => void = () => {};
    m.fetchLogQxHitos.mockImplementation((id: string) =>
      id === SUB ? Promise.resolve(dos) : new Promise((r) => (soltar = () => r({ ...dos, radicacion: { ...dos.radicacion, id: OTRA, referenceNumber: "TRM-2026-000999" } }))),
    );
    m.descargarLogQxPdf.mockResolvedValue(pdf("logqx-TRM-2026-000271.pdf"));
    render(<TrazabilidadScreen submissionId={SUB} volverHref="/log-qx" />);
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: logqx-TRM-2026-000271.pdf")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Intento 2/ }));
    expect(boton()).toBeNull(); // la nueva aún carga: no se ofrece la anterior
    soltar();
    expect(await screen.findByRole("button", { name: /descargar pdf.*TRM-2026-000999/i })).toBeInTheDocument();
    expect(screen.queryByText(/Descarga iniciada/)).toBeNull();
  });

  it("un corte de red sale en español y con el objeto de la pantalla", async () => {
    m.fetchLogQxHitos.mockResolvedValue(logqx());
    m.descargarLogQxPdf.mockRejectedValue(new TypeError("Failed to fetch"));
    render(<TrazabilidadScreen submissionId={SUB} volverHref="/log-qx" />);
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo generar el PDF del LOG QX: no hay conexión con el servidor.");
  });
});

// ----------------------------------------------------------------------------- Confirmación RUNT
const fila = {
  id: "a-1", queriedAt: "2026-09-10T15:32:18Z", procedureInstanceId: "inst-1", referenceNumber: "7", procedureTypeCode: "MATRICULA_NUEVA",
  procedureTypeName: "Matrícula inicial", family: "MATRICULAS", plate: "QYS575", vin: "VIN", tenantId: "t-1", tenantName: "FLIT SAS",
  providerKey: "kyverum_runt", queryKind: "vin", attemptNo: 2, verdict: "confirmed", reasonText: "Solicitud AUTORIZADA.", ruleVersion: "v1",
  runId: "run-1", requestedBy: null, flagApplied: null, hasRaw: false,
} as unknown as RuntConfirmationAttemptRow;
const detalle = { row: fila, rawPayloadId: null, sellerRawPayloadId: null, reevaluatedFromAttemptId: null, procedureStatus: "aprobado", runtConfirmedAt: null, runtAttempts: 1, runtFlag: null };
const intento = () => render(<ToastProvider><IntentoDetalle row={fila} onNuevoIntento={vi.fn()} onVerTramite={vi.fn()} /></ToastProvider>);

describe("Confirmación RUNT — detalle de un intento", () => {
  it("con el detalle cargado ofrece el botón y pide el PDF de ESE intento (sin la respuesta cruda)", async () => {
    m.getRuntConfirmationAttempt.mockResolvedValue(detalle);
    m.descargarIntentoRuntPdf.mockResolvedValue(pdf("confirmacion-runt-7-intento-2.pdf"));
    intento();
    const caja = screen.getByTestId("intento-detalle");
    fireEvent.click(await within(caja).findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: confirmacion-runt-7-intento-2.pdf")).toBeInTheDocument();
    expect(m.descargarIntentoRuntPdf).toHaveBeenCalledWith("a-1", "7", 2);
    expect(m.getRuntConfirmationAttemptRaw).not.toHaveBeenCalled();
  });

  it("sin botón mientras carga ni si el detalle falló; el H-2 sale en alerta", async () => {
    m.getRuntConfirmationAttempt.mockReturnValueOnce(new Promise(() => {}));
    intento();
    expect(boton()).toBeNull();
    cleanup();

    m.getRuntConfirmationAttempt.mockRejectedValueOnce(new Error("x"));
    intento();
    await screen.findByText(/No se pudo cargar el estado actual del trámite/);
    expect(boton()).toBeNull();
    cleanup();

    m.getRuntConfirmationAttempt.mockResolvedValue(detalle);
    m.descargarIntentoRuntPdf.mockRejectedValue(new Error("No puedes descargar este intento de confirmación RUNT: está fuera de tu alcance."));
    intento();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No puedes descargar este intento de confirmación RUNT: está fuera de tu alcance.");
  });

  it("las pestañas siguen ahí y se pueden usar con el botón presente", async () => {
    m.getRuntConfirmationAttempt.mockResolvedValue(detalle);
    intento();
    await screen.findByRole("button", { name: /descargar pdf/i });
    expect(screen.getAllByRole("tab").length).toBeGreaterThan(1);
    expect(screen.getByRole("tablist")).toBeInTheDocument();
  });
});

// ---------------------------------------------------------------------------- Historial por placa
const instancia = (i: number) => ({ id: `i-${i}`, referenceNumber: `RAD-${i}`, modalidad: "TRASPASO", estado: "aprobado", placa: "ABC123", createdAt: "2026-08-01T10:00:00Z", tenantId: "t", companiaNombre: "Alfa", gestorNombre: "Gestora" });
async function consultar(placa = "  abc123 ") {
  fireEvent.change(screen.getByTestId("historial-placa-input"), { target: { value: placa } });
  fireEvent.click(screen.getByTestId("historial-placa-search-btn"));
}

describe("Historial por placa", () => {
  it("tras consultar ofrece el botón y pide el PDF de la placa normalizada (todos sus trámites)", async () => {
    m.listPlateHistory.mockResolvedValue({ items: [instancia(1)], total: 30 });
    m.downloadPlateHistoryPdf.mockResolvedValue({ ...pdf("historial-placa-20261203.pdf"), mimetype: "application/pdf" });
    render(<HistorialPlaca />);
    expect(boton()).toBeNull(); // nada consultado aún
    await consultar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: historial-placa-20261203.pdf")).toBeInTheDocument();
    expect(m.downloadPlateHistoryPdf).toHaveBeenCalledWith("ABC123");
  });

  it("con la placa sin trámites también se ofrece (el PDF dice «Sin registros»); con la consulta fallida, no", async () => {
    m.listPlateHistory.mockResolvedValueOnce({ items: [], total: 0 });
    render(<HistorialPlaca />);
    await consultar();
    expect(await screen.findByRole("button", { name: /descargar pdf/i })).toBeInTheDocument();
    cleanup();

    m.listPlateHistory.mockRejectedValueOnce(new Error("falló la consulta"));
    render(<HistorialPlaca />);
    await consultar();
    await screen.findAllByText(/falló la consulta/);
    expect(boton()).toBeNull();
  });

  it("un error del servidor sale tal cual en alerta y no guarda nada", async () => {
    m.listPlateHistory.mockResolvedValue({ items: [instancia(1)], total: 1 });
    m.downloadPlateHistoryPdf.mockRejectedValue(new Error("No se pudo generar el PDF del historial de la placa: fallo al armar el archivo."));
    render(<HistorialPlaca />);
    await consultar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo generar el PDF del historial de la placa: fallo al armar el archivo.");
    expect(m.guardarBlob).not.toHaveBeenCalled();
  });
});

// ------------------------------------------------------------------ Sin saltos al aparecer el aviso (CLS)
// jsdom no mide; se fija la estructura que en el navegador dio 0 px de movimiento (medido a 1440/360, claro y oscuro):
// el botón vive dentro del hueco fijo `RESERVA_BOTON_PDF_CLS` en las tres pantallas.
const enHueco = (b: HTMLElement) => b.closest(`[class="${RESERVA_BOTON_PDF_CLS}"]`);

describe("hueco fijo del botón (sin saltos de diseño)", () => {
  it("LOG QX y RUNT ponen el botón dentro del hueco fijo; en placa va en la fila del formulario, no sobre la tabla", async () => {
    m.fetchLogQxHitos.mockResolvedValue(logqx());
    render(<TrazabilidadScreen submissionId={SUB} volverHref="/log-qx" />);
    expect(enHueco(await screen.findByRole("button", { name: /descargar pdf/i }))).not.toBeNull();
    cleanup();

    m.getRuntConfirmationAttempt.mockResolvedValue(detalle);
    intento();
    expect(enHueco(await screen.findByRole("button", { name: /descargar pdf/i }))).not.toBeNull();
    cleanup();

    m.listPlateHistory.mockResolvedValue({ items: [instancia(1)], total: 1 });
    render(<HistorialPlaca />);
    await consultar();
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    // En la fila de la consulta (no añade una fila sobre la tabla) y con el aviso al lado del botón.
    expect(b.closest("form")).toBe(screen.getByRole("form", { name: /consultar historial/i }));
    expect(enHueco(b)).toBeNull();
  });
});

