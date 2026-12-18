import { act, cleanup, renderHook } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ProveedorUsuarioTablas } from "@/lib/tablas/UsuarioTablas";
import { claveColumnas, olvidarColumnasEnMemoria, resolverColumnasVisibles, useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";

const HISTORIAL = ["fecha", "servicio", "usuario", "origen", "resultado"];
const envoltura = (usuarioId: string) =>
  function Envoltura({ children }: { children: ReactNode }) {
    return <ProveedorUsuarioTablas usuarioId={usuarioId}>{children}</ProveedorUsuarioTablas>;
  };

beforeEach(() => {
  localStorage.clear();
  olvidarColumnasEnMemoria();
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

describe("useColumnasVisibles (HU #15190)", () => {
  it("sin elección guardada muestra todas las columnas por defecto", () => {
    const { result } = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    expect(result.current.visibles).toEqual(HISTORIAL);
  });

  it("Se recuerda: lo oculto sigue oculto al volver a montar (recargar)", () => {
    const a = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    act(() => a.result.current.setVisibles(HISTORIAL.filter((c) => c !== "servicio")));
    expect(a.result.current.esVisible("servicio")).toBe(false);
    a.unmount();
    const b = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    expect(b.result.current.visibles).toEqual(["fecha", "usuario", "origen", "resultado"]);
  });

  it("la clave incluye versión, usuario y tabla", () => {
    expect(claveColumnas("u1", "historial")).toBe("flit.iruc.columnas.v1.u1.historial");
    const { result } = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    act(() => result.current.setVisibles(["fecha"]));
    expect(localStorage.getItem("flit.iruc.columnas.v1.u1.historial")).toContain('"visibles":["fecha"]');
  });

  it("Cada tabla aparte: elegir en una no cambia la otra", () => {
    const cat = renderHook(() => useColumnasVisibles("catalogo", ["nombre", "categoria"]), { wrapper: envoltura("u1") });
    act(() => cat.result.current.setVisibles(["nombre"]));
    const cli = renderHook(() => useColumnasVisibles("habilitaciones", ["cliente", "servicio", "estado"]), { wrapper: envoltura("u1") });
    expect(cli.result.current.visibles).toEqual(["cliente", "servicio", "estado"]);
    expect(cat.result.current.visibles).toEqual(["nombre"]);
  });

  it("cada usuario tiene su propia elección en la misma tabla", () => {
    const a = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    act(() => a.result.current.setVisibles(["fecha", "servicio"]));
    const b = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u2") });
    expect(b.result.current.visibles).toEqual(HISTORIAL);
  });

  it("Mínimo uno: una elección vacía no cambia nada", () => {
    const { result } = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    act(() => result.current.setVisibles(["fecha"]));
    act(() => result.current.setVisibles([]));
    expect(result.current.visibles).toEqual(["fecha"]);
  });

  it("avisa qué columnas se acaban de ocultar", () => {
    const onOcultar = vi.fn();
    const { result } = renderHook(() => useColumnasVisibles("historial", HISTORIAL, undefined, onOcultar), { wrapper: envoltura("u1") });
    act(() => result.current.setVisibles(["fecha", "servicio", "usuario"]));
    expect(onOcultar).toHaveBeenCalledWith(["origen", "resultado"]);
  });

  it("si el almacenamiento falla, sigue en memoria", () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new Error("lleno");
    });
    const { result } = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    act(() => result.current.setVisibles(["fecha", "resultado"]));
    expect(result.current.visibles).toEqual(["fecha", "resultado"]);
  });

  it("si el almacenamiento no se puede leer, usa las de por defecto", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new Error("bloqueado");
    });
    const { result } = renderHook(() => useColumnasVisibles("historial", HISTORIAL), { wrapper: envoltura("u1") });
    expect(result.current.visibles).toEqual(HISTORIAL);
  });
});

describe("resolverColumnasVisibles", () => {
  const guardado = (visibles: string[], conocidas: string[], v = 1) => JSON.stringify({ v, visibles, conocidas });

  it("Valor inválido: JSON roto, otra versión o forma distinta dan las de por defecto", () => {
    expect(resolverColumnasVisibles("{no", HISTORIAL, HISTORIAL)).toEqual(HISTORIAL);
    expect(resolverColumnasVisibles(guardado(["fecha"], HISTORIAL, 99), HISTORIAL, HISTORIAL)).toEqual(HISTORIAL);
    expect(resolverColumnasVisibles('{"v":1,"visibles":"x"}', HISTORIAL, HISTORIAL)).toEqual(HISTORIAL);
    expect(resolverColumnasVisibles("null", HISTORIAL, HISTORIAL)).toEqual(HISTORIAL);
  });

  it("Columnas retiradas: se ignoran las que ya no existen", () => {
    expect(resolverColumnasVisibles(guardado(["fecha", "vieja"], [...HISTORIAL, "vieja"]), HISTORIAL, HISTORIAL)).toEqual(["fecha"]);
  });

  it("si no queda ninguna existente, se muestran las de por defecto", () => {
    expect(resolverColumnasVisibles(guardado(["vieja"], ["vieja"]), HISTORIAL, ["fecha", "servicio"])).toEqual(["fecha", "servicio"]);
  });

  it("Columnas nuevas: se muestran las que no existían al guardar; las ocultas a propósito siguen ocultas", () => {
    const g = guardado(["fecha", "servicio"], ["fecha", "servicio", "usuario"]);
    expect(resolverColumnasVisibles(g, [...HISTORIAL], HISTORIAL)).toEqual(["fecha", "servicio", "origen", "resultado"]);
  });

  it("una columna nueva que no es de por defecto no se muestra sola", () => {
    const g = guardado(["fecha"], ["fecha"]);
    expect(resolverColumnasVisibles(g, ["fecha", "extra"], ["fecha"])).toEqual(["fecha"]);
  });

  it("respeta el orden de las columnas disponibles", () => {
    expect(resolverColumnasVisibles(guardado(["resultado", "fecha"], HISTORIAL), HISTORIAL, HISTORIAL)).toEqual(["fecha", "resultado"]);
  });
});
