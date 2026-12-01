import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, renderHook } from "@testing-library/react";
import type { AvanceCeldas } from "@/lib/tablero/api";
import { FALLOS_ANTES_DE_DETENER, INTERVALO_REPOSO_MS, INTERVALO_SONDEO_MS } from "@/lib/tablero/useGrillaIncremental";
import { useAvanceCeldas } from "@/lib/tablero/useAvanceCeldas";
import { ID, llamadas, simularApi } from "@/lib/tablero/__tests__/datos";

// Uso de ejemplo (HU #14806, F#14800): const { avance, errorLectura, reintentar } = useAvanceCeldas(id) → lee
// GET /diagnosticos/{id}/avance de inmediato; mientras en_vivo vuelve a leer cada 3 s; con el lote CREADO (celdas null)
// sigue a ritmo de reposo (30 s); al terminar hace una sola lectura y se detiene. Tras N fallos seguidos marca errorLectura
// y conserva el último conteo; `reintentar()` vuelve a leer.

const RUTA = `/diagnosticos/${ID}/avance`;

const EN_CURSO: AvanceCeldas = {
  estado: "EN_PROCESO",
  en_vivo: true,
  terminado: false,
  celdas: { total: 120, realizadas: 80, faltantes: 40, pendientes: 30, en_curso: 10, completadas: 70, error: 8, na: 2 },
};
const TERMINADO: AvanceCeldas = {
  estado: "COMPLETADO",
  en_vivo: false,
  terminado: true,
  celdas: { total: 120, realizadas: 120, faltantes: 0, pendientes: 0, en_curso: 0, completadas: 110, error: 8, na: 2 },
};
const CREADO: AvanceCeldas = { estado: "CREADO", en_vivo: false, terminado: false, celdas: null, estimado: [{ fuente: "RUNT", consultas: 3 }] };

const avanzar = (ms: number) => act(async () => {
  await vi.advanceTimersByTimeAsync(ms);
});

/** Responde en orden; la última se repite. Una entrada `500` responde un error. */
function respuestas(...cuerpos: (AvanceCeldas | 500)[]) {
  let n = 0;
  return simularApi({
    [`GET ${RUTA}`]: () => {
      const c = cuerpos[Math.min(n++, cuerpos.length - 1)];
      return c === 500 ? Response.json({ error: "x" }, { status: 500 }) : Response.json(c);
    },
  });
}
const lecturas = (api: ReturnType<typeof simularApi>) => llamadas(api, "GET", RUTA).length;

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("useAvanceCeldas — HU #14806 AC1: sondeo del contador mientras el lote está en vivo", () => {
  it("lee el avance de inmediato y, mientras en_vivo, cada 3 s", async () => {
    const segundo = { ...EN_CURSO, celdas: { ...EN_CURSO.celdas!, realizadas: 90, faltantes: 30, pendientes: 20 } };
    const api = respuestas(EN_CURSO, segundo);
    const { result } = renderHook(() => useAvanceCeldas(ID));

    await avanzar(0);
    expect(lecturas(api)).toBe(1);
    expect(result.current.avance?.celdas?.realizadas).toBe(80);

    await avanzar(INTERVALO_SONDEO_MS - 1);
    expect(lecturas(api)).toBe(1);
    await avanzar(1);
    expect(lecturas(api)).toBe(2);
    expect(result.current.avance?.celdas?.realizadas).toBe(90);
    expect(result.current.errorLectura).toBe(false);
  });

  it("sin permiso (habilitado=false) no consulta", async () => {
    const api = respuestas(EN_CURSO);
    const { result } = renderHook(() => useAvanceCeldas(ID, { habilitado: false }));
    await avanzar(INTERVALO_REPOSO_MS);
    expect(lecturas(api)).toBe(0);
    expect(result.current.avance).toBeNull();
  });
});

describe("useAvanceCeldas — HU #14806 AC3: al terminar, una lectura final y se detiene", () => {
  it("con terminado=true deja de consultar y conserva el conteo final", async () => {
    const api = respuestas(EN_CURSO, TERMINADO);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    await avanzar(INTERVALO_SONDEO_MS);
    expect(lecturas(api)).toBe(2);
    expect(result.current.avance?.terminado).toBe(true);

    await avanzar(INTERVALO_REPOSO_MS * 3);
    expect(lecturas(api)).toBe(2);
    expect(result.current.avance?.celdas?.error).toBe(8);
  });
});

describe("useAvanceCeldas — HU #14806 AC2: lote CREADO (sin lanzar)", () => {
  it("con celdas null sigue leyendo a ritmo de reposo y pasa a 3 s cuando el lote arranca", async () => {
    const api = respuestas(CREADO, EN_CURSO);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    expect(result.current.avance?.celdas).toBeNull();
    expect(result.current.avance?.estimado).toEqual([{ fuente: "RUNT", consultas: 3 }]);

    await avanzar(INTERVALO_SONDEO_MS);
    expect(lecturas(api)).toBe(1);
    await avanzar(INTERVALO_REPOSO_MS - INTERVALO_SONDEO_MS);
    expect(lecturas(api)).toBe(2);
    expect(result.current.avance?.en_vivo).toBe(true);

    await avanzar(INTERVALO_SONDEO_MS);
    expect(lecturas(api)).toBe(3);
  });
});

describe("useAvanceCeldas — error de lectura", () => {
  it("un fallo aislado se reintenta a los 3 s sin marcar error", async () => {
    const api = respuestas(EN_CURSO, 500, EN_CURSO);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    await avanzar(INTERVALO_SONDEO_MS);
    expect(result.current.errorLectura).toBe(false);
    await avanzar(INTERVALO_SONDEO_MS);
    expect(lecturas(api)).toBe(3);
    expect(result.current.errorLectura).toBe(false);
  });

  it("tras N fallos seguidos marca errorLectura, conserva el último conteo y se detiene; reintentar vuelve a leer", async () => {
    const fallos = Array.from({ length: FALLOS_ANTES_DE_DETENER }, () => 500 as const);
    const api = respuestas(EN_CURSO, ...fallos, TERMINADO);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    for (let i = 0; i < FALLOS_ANTES_DE_DETENER; i++) await avanzar(INTERVALO_SONDEO_MS);

    expect(result.current.errorLectura).toBe(true);
    expect(result.current.avance?.celdas?.realizadas).toBe(80);
    const tras = lecturas(api);
    await avanzar(INTERVALO_REPOSO_MS);
    expect(lecturas(api)).toBe(tras);

    act(() => result.current.reintentar());
    await avanzar(0);
    expect(lecturas(api)).toBe(tras + 1);
    expect(result.current.errorLectura).toBe(false);
    expect(result.current.avance?.terminado).toBe(true);
  });
});

// Contrato nuevo de la épica #14776: GET /avance trae `estimado` solo con ?estimado=true. El hook lo pide en la primera lectura
// (y de nuevo solo si esa falló), conserva el último recibido y no lo vuelve a pedir en los sondeos.
describe("useAvanceCeldas — estimado solo en la primera lectura", () => {
  const conEstimado = (api: ReturnType<typeof simularApi>) =>
    llamadas(api, "GET", RUTA).map(([entrada]) => new URL(String(entrada), "http://localhost").searchParams.get("estimado"));
  const ESTIMADO = [{ fuente: "RUNT" as const, consultas: 3 }];

  it("la 1.ª URL lleva estimado=true, las siguientes no, y el estimado se sigue mostrando", async () => {
    const segundo = { ...EN_CURSO, celdas: { ...EN_CURSO.celdas!, realizadas: 90, faltantes: 30, pendientes: 20 } };
    const api = respuestas({ ...EN_CURSO, estimado: ESTIMADO }, segundo);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    expect(result.current.avance?.estimado).toEqual(ESTIMADO);
    await avanzar(INTERVALO_SONDEO_MS);
    await avanzar(INTERVALO_SONDEO_MS);
    expect(conEstimado(api)).toEqual(["true", null, null]);
    expect(result.current.avance?.celdas?.realizadas).toBe(90);
    expect(result.current.avance?.estimado).toEqual(ESTIMADO);
  });

  it("si la primera lectura falla por red, la siguiente vuelve a pedir el estimado; después ya no", async () => {
    const api = respuestas(500, { ...EN_CURSO, estimado: ESTIMADO }, EN_CURSO);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    await avanzar(INTERVALO_SONDEO_MS);
    await avanzar(INTERVALO_SONDEO_MS);
    expect(conEstimado(api)).toEqual(["true", "true", null]);
    expect(result.current.avance?.estimado).toEqual(ESTIMADO);
  });

  it("tras un error de lectura, «reintentar» no vuelve a pedir el estimado si ya hubo una lectura buena", async () => {
    const fallos = Array.from({ length: FALLOS_ANTES_DE_DETENER }, () => 500 as const);
    const api = respuestas({ ...EN_CURSO, estimado: ESTIMADO }, ...fallos, EN_CURSO);
    const { result } = renderHook(() => useAvanceCeldas(ID));
    await avanzar(0);
    for (let i = 0; i < FALLOS_ANTES_DE_DETENER; i++) await avanzar(INTERVALO_SONDEO_MS);
    expect(result.current.errorLectura).toBe(true);
    act(() => result.current.reintentar());
    await avanzar(0);
    expect(conEstimado(api).at(-1)).toBeNull();
    expect(conEstimado(api).filter((v) => v === "true")).toHaveLength(1);
    expect(result.current.avance?.estimado).toEqual(ESTIMADO);
  });
});
