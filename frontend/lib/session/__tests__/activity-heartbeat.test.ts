import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ActivityHeartbeat, type HeartbeatResult, type SharedStore } from "../activity-heartbeat";

/** Almacén en memoria que imita varias pestañas: un set en una avisa a las demás, no a sí misma. */
function crearRed() {
  const datos = new Map<string, number>();
  const oyentes: { id: number; fn: () => void }[] = [];
  return (id: number): SharedStore => ({
    get: (k) => datos.get(k) ?? 0,
    set: (k, v) => {
      datos.set(k, v);
      oyentes.filter((o) => o.id !== id).forEach((o) => o.fn());
    },
    subscribe: (fn) => {
      const o = { id, fn };
      oyentes.push(o);
      return () => oyentes.splice(oyentes.indexOf(o), 1);
    },
  });
}

const MIN = 60_000;
type Send = () => Promise<HeartbeatResult>;

describe("ActivityHeartbeat", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-02T10:00:00Z"));
  });
  afterEach(() => vi.useRealTimers());

  it("una actividad registrada (clic o tecla) envía un latido", async () => {
    const send = vi.fn<Send>().mockResolvedValue("ok");
    const hb = new ActivityHeartbeat({ store: crearRed()(1), send });
    hb.registerActivity();
    await vi.advanceTimersByTimeAsync(0);
    expect(send).toHaveBeenCalledTimes(1);
    hb.dispose();
  });

  it("sin actividad (solo mouse: nadie llama a registerActivity) no hay latido", async () => {
    const send = vi.fn<Send>().mockResolvedValue("ok");
    const hb = new ActivityHeartbeat({ store: crearRed()(1), send });
    hb.poke();
    await vi.advanceTimersByTimeAsync(5 * MIN);
    expect(send).not.toHaveBeenCalled();
    hb.dispose();
  });

  it("máximo 1 latido por minuto; la actividad pendiente sale al cumplirse el minuto", async () => {
    const send = vi.fn<Send>().mockResolvedValue("ok");
    const hb = new ActivityHeartbeat({ store: crearRed()(1), send });
    hb.registerActivity();
    await vi.advanceTimersByTimeAsync(0);
    for (let i = 0; i < 20; i++) {
      await vi.advanceTimersByTimeAsync(2_000);
      hb.registerActivity();
    }
    expect(send).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(MIN);
    expect(send).toHaveBeenCalledTimes(2);
    hb.dispose();
  });

  it("dos pestañas con actividad envían entre ambas máximo 1 latido por minuto", async () => {
    const red = crearRed();
    const send = vi.fn<Send>().mockResolvedValue("ok");
    const a = new ActivityHeartbeat({ store: red(1), send });
    const b = new ActivityHeartbeat({ store: red(2), send });
    for (let i = 0; i < 10; i++) {
      a.registerActivity();
      b.registerActivity();
      await vi.advanceTimersByTimeAsync(5_000);
    }
    // 50 s transcurridos: un solo latido en total entre las dos.
    expect(send).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(MIN);
    expect(send).toHaveBeenCalledTimes(2);
    a.dispose();
    b.dispose();
  });

  it("la pestaña que no vio la actividad no envía por la ajena", async () => {
    const red = crearRed();
    const sendA = vi.fn<Send>().mockResolvedValue("ok");
    const sendB = vi.fn<Send>().mockResolvedValue("ok");
    const a = new ActivityHeartbeat({ store: red(1), send: sendA });
    const b = new ActivityHeartbeat({ store: red(2), send: sendB });
    a.registerActivity();
    await vi.advanceTimersByTimeAsync(3 * MIN);
    expect(sendA).toHaveBeenCalledTimes(1);
    expect(sendB).not.toHaveBeenCalled();
    a.dispose();
    b.dispose();
  });

  it("red caída: reintenta 1 min después del intento, sin bucle, y para al recuperarse", async () => {
    const send = vi
      .fn<Send>()
      .mockResolvedValueOnce("retry")
      .mockResolvedValueOnce("retry")
      .mockResolvedValue("ok");
    const hb = new ActivityHeartbeat({ store: crearRed()(1), send });
    hb.registerActivity();
    await vi.advanceTimersByTimeAsync(0);
    expect(send).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(MIN - 1_000);
    expect(send).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1_000);
    expect(send).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(MIN);
    expect(send).toHaveBeenCalledTimes(3);
    await vi.advanceTimersByTimeAsync(10 * MIN);
    expect(send).toHaveBeenCalledTimes(3);
    hb.dispose();
  });

  it("un send que lanza excepción cuenta como red caída", async () => {
    const send = vi.fn<Send>().mockRejectedValueOnce(new Error("net")).mockResolvedValue("ok");
    const hb = new ActivityHeartbeat({ store: crearRed()(1), send });
    hb.registerActivity();
    await vi.advanceTimersByTimeAsync(MIN + 10);
    expect(send).toHaveBeenCalledTimes(2);
    hb.dispose();
  });

  it("stop (modo legacy 409): no reintenta ni con más actividad", async () => {
    const send = vi.fn<Send>().mockResolvedValue("stop");
    const hb = new ActivityHeartbeat({ store: crearRed()(1), send });
    hb.registerActivity();
    await vi.advanceTimersByTimeAsync(0);
    for (let i = 0; i < 5; i++) {
      await vi.advanceTimersByTimeAsync(MIN);
      hb.registerActivity();
    }
    expect(send).toHaveBeenCalledTimes(1);
  });
});
