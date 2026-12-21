import { beforeEach, describe, expect, it } from "vitest";

import { applySelectCapability, createInitialState, restoreChatState } from "../conversation";
import {
  clearDrFlitSession,
  DR_FLIT_SESSION_STORAGE_KEY,
  readDrFlitSession,
  saveDrFlitSession,
} from "../session-store";
import { byKey, fakeCapabilities } from "./fixtures";

describe("session-store", () => {
  beforeEach(() => {
    clearDrFlitSession();
  });

  it("guarda y recupera open + state", () => {
    const state = applySelectCapability(createInitialState("Ana"), byKey(fakeCapabilities(), "placa"))!.next;
    saveDrFlitSession({ open: true, state });

    const loaded = readDrFlitSession();
    expect(loaded?.open).toBe(true);
    const restored = restoreChatState(loaded?.state);
    expect(restored?.phase).toBe("awaiting_value");
    expect(restored?.messages.some((m) => m.text.includes("placa"))).toBe(true);
  });

  it("clear elimina la clave (la misma de siempre: el logout de las ramas existentes la borra)", () => {
    saveDrFlitSession({ open: false, state: createInitialState() });
    clearDrFlitSession();
    expect(DR_FLIT_SESSION_STORAGE_KEY).toBe("flit.dr-flit.session.v1");
    expect(window.sessionStorage.getItem(DR_FLIT_SESSION_STORAGE_KEY)).toBeNull();
    expect(readDrFlitSession()).toBeNull();
  });
});
