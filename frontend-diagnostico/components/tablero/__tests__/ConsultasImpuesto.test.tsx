import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ConsultasImpuesto } from "@/components/tablero/vistasDetalle/ConsultasImpuesto";

// Uso de ejemplo: en el detalle de la celda de impuesto (B10, D10.1): cada consulta de impuesto de la placa en su acordeón
// con fecha, marca de resultado y total; «Verificar pago» (con permiso) publica una consulta nueva que ignora la regla del
// mismo día; si una consulta con deuda es seguida por una en paz y salvo, entre las dos va «Pasó a paz y salvo».

const CONSULTAS = /^GET \/api\/v1\/diagnostico\/diagnosticos\/D1\/vehiculos\/V1\/impuesto\/consultas/;
const VERIFICAR = /^POST \/api\/v1\/diagnostico\/diagnosticos\/D1\/vehiculos\/V1\/impuesto\/verificar-pago/;

const consulta = (id: string, fecha: string, estado: string, tieneDeuda: boolean | null, monto: number | null) => ({ id, fecha, estado, tiene_deuda: tieneDeuda, monto_total: monto });

function api(reglas: Array<[RegExp, () => Response]>) {
  const fetchMock = vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(u), "http://app");
    const clave = `${init?.method ?? "GET"} ${url.pathname}`;
    const regla = reglas.find(([r]) => r.test(clave));
    if (!regla) throw new Error(`sin simular ${clave}`);
    return regla[1]();
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

afterEach(() => vi.unstubAllGlobals());

describe("B10 — consultas de impuesto en acordeones y «Verificar pago»", () => {
  it("3 consultas: 3 acordeones con fecha, marca y total", async () => {
    api([
      [
        CONSULTAS,
        () =>
          Response.json({
            items: [
              consulta("C3", "2026-12-10T15:00:00Z", "COMPLETADO", true, 884000),
              consulta("C2", "2026-12-05T15:00:00Z", "ERROR", null, null),
              consulta("C1", "2026-12-01T15:00:00Z", "COMPLETADO", false, 0),
            ],
          }),
      ],
    ]);
    render(<ConsultasImpuesto diagnosticoId="D1" vehiculoId="V1" puedeVerificar />);
    const botones = await screen.findAllByRole("button", { name: /Consulta del/ });
    expect(botones).toHaveLength(3);
    expect(within(botones[0]).getByText("Con deuda")).toBeInTheDocument();
    expect(within(botones[0]).getByText(/884\.000/)).toBeInTheDocument();
    expect(within(botones[1]).getByText("Con error")).toBeInTheDocument();
    expect(within(botones[1]).queryByText("Sin dato")).toBeNull();
    expect(within(botones[2]).getByText("Paz y salvo")).toBeInTheDocument();
    expect(within(botones[2]).getByText(/\$\s*0/)).toBeInTheDocument();
    expect(within(botones[0]).getByText(/10\/12\/2026/)).toBeInTheDocument();
  });

  it("el total solo aparece con un monto ≥ 0 y la consulta no terminó en error", async () => {
    api([
      [
        CONSULTAS,
        () =>
          Response.json({
            items: [
              consulta("sin-monto", "2026-12-17T15:59:00Z", "COMPLETADO", false, null),
              consulta("error-con-monto", "2026-12-16T15:59:00Z", "ERROR", null, 120000),
              consulta("negativo", "2026-12-15T15:59:00Z", "COMPLETADO", true, -1),
              consulta("deuda", "2026-12-14T15:59:00Z", "COMPLETADO", true, 50000),
            ],
          }),
      ],
    ]);
    render(<ConsultasImpuesto diagnosticoId="D1" vehiculoId="V1" puedeVerificar={false} />);
    const botones = await screen.findAllByRole("button", { name: /Consulta del/ });
    expect(within(botones[0]).getByText("Paz y salvo")).toBeInTheDocument();
    expect(within(botones[0]).queryByText("Sin dato")).toBeNull();
    expect(within(botones[0]).queryByText(/\$/)).toBeNull();
    expect(within(botones[1]).getByText("Con error")).toBeInTheDocument();
    expect(within(botones[1]).queryByText(/120\.000/)).toBeNull();
    expect(within(botones[2]).queryByText(/\$/)).toBeNull();
    expect(within(botones[3]).getByText(/50\.000/)).toBeInTheDocument();
    fireEvent.click(botones[2]);
    expect(await screen.findByText("La fuente informó deuda.")).toBeInTheDocument();
    expect(screen.queryByText(/valor sin dato/)).toBeNull();
  });

  it("verificar y ver el cambio: consulta nueva «En curso» y luego el rótulo «Pasó a paz y salvo»", async () => {
    let fase = 0;
    api([
      [
        CONSULTAS,
        () =>
          Response.json({
            items:
              fase === 0
                ? [consulta("C1", "2026-12-10T14:00:00Z", "COMPLETADO", true, 884000)]
                : fase === 1
                  ? [consulta("C2", "2026-12-10T16:00:00Z", "EN_CURSO", null, null), consulta("C1", "2026-12-10T14:00:00Z", "COMPLETADO", true, 884000)]
                  : [consulta("C2", "2026-12-10T16:00:00Z", "COMPLETADO", false, 0), consulta("C1", "2026-12-10T14:00:00Z", "COMPLETADO", true, 884000)],
          }),
      ],
      [
        VERIFICAR,
        () => {
          fase = 1;
          return Response.json({ id: "C2" }, { status: 202 });
        },
      ],
    ]);
    render(<ConsultasImpuesto diagnosticoId="D1" vehiculoId="V1" puedeVerificar intervaloSondeoMs={10} />);
    fireEvent.click(await screen.findByRole("button", { name: "Verificar pago" }));
    await waitFor(() => expect(within(screen.getAllByRole("button", { name: /Consulta del/ })[0]).getByText("En curso")).toBeInTheDocument());
    fase = 2;
    expect(await screen.findByText("Pasó a paz y salvo")).toBeInTheDocument();
  });

  it("sin permiso de consultar no ve «Verificar pago»", async () => {
    api([[CONSULTAS, () => Response.json({ items: [consulta("C1", "2026-12-10T14:00:00Z", "COMPLETADO", true, 884000)] })]]);
    render(<ConsultasImpuesto diagnosticoId="D1" vehiculoId="V1" puedeVerificar={false} />);
    await screen.findAllByRole("button", { name: /Consulta del/ });
    expect(screen.queryByRole("button", { name: "Verificar pago" })).toBeNull();
  });

  it("error con Reintentar y vacío", async () => {
    let n = 0;
    api([[CONSULTAS, () => (n++ === 0 ? Response.json({}, { status: 500 }) : Response.json({ items: [] }))]]);
    render(<ConsultasImpuesto diagnosticoId="D1" vehiculoId="V1" puedeVerificar />);
    fireEvent.click(await screen.findByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("Aún no hay consultas de impuesto de esta placa.")).toBeInTheDocument();
  });

  it("la consulta en vuelo cambia de id (trabajo → intento) al terminar: su acordeón no se reabre ni salta", async () => {
    let fase = 0;
    api([
      [
        CONSULTAS,
        () =>
          Response.json({
            items:
              fase === 0
                ? [consulta("T-trabajo", "2026-12-10T16:00:00Z", "EN_CURSO", null, null), consulta("A1", "2026-12-10T14:00:00Z", "COMPLETADO", true, 884000)]
                : [consulta("A2-intento", "2026-12-10T16:00:01Z", "COMPLETADO", false, 0), consulta("A1", "2026-12-10T14:00:00Z", "COMPLETADO", true, 884000)],
          }),
      ],
    ]);
    render(<ConsultasImpuesto diagnosticoId="D1" vehiculoId="V1" puedeVerificar={false} intervaloSondeoMs={10} />);
    const [enVuelo] = await screen.findAllByRole("button", { name: /Consulta del/ });
    expect(enVuelo).toHaveAttribute("aria-expanded", "true");
    fireEvent.click(enVuelo); // el usuario la pliega
    expect(enVuelo).toHaveAttribute("aria-expanded", "false");
    fase = 1;
    await waitFor(() => expect(within(screen.getAllByRole("button", { name: /Consulta del/ })[0]).getByText("Paz y salvo")).toBeInTheDocument());
    expect(screen.getAllByRole("button", { name: /Consulta del/ })[0]).toHaveAttribute("aria-expanded", "false");
  });
});
