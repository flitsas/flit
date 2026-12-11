import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { PestanaContactosImpuesto } from "@/components/configuracion/PestanaContactosImpuesto";

// Uso de ejemplo: Configuración › Contactos de impuesto en Diagnóstico (D7, D8=a). Los contactos viven en core-impuestos y
// el BFF de Diagnóstico los lee y escribe por gRPC. Mismo comportamiento que en Impuestos (D6). Datos con placeholders.

const DEPTOS = [
  ["05", "Antioquia"],
  ["08", "Atlántico"],
  ["13", "Bolívar"],
];

type Contacto = { id: string; nombre: string; aplicaTodos: boolean; departamentos: string[]; direccion: string | null; correo: string | null; telefono: string | null };

function api(inicial: Contacto[]) {
  let lista = [...inicial];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(u), "http://app");
      const metodo = init?.method ?? "GET";
      if (metodo === "GET" && url.pathname === "/api/v1/diagnostico/configuracion/contactos-impuesto/cobertura") {
        const general = lista.some((c) => c.aplicaTodos);
        const usado = (c: string) => lista.find((k) => k.departamentos.includes(c)) ?? null;
        return Response.json({
          totalDepartamentos: 32,
          conContacto: general ? 32 : lista.reduce((n, k) => n + k.departamentos.length, 0),
          usanGeneral: 0,
          departamentos: DEPTOS.map(([codigo, nombre]) => ({ codigo, nombre, contactoId: usado(codigo)?.id ?? null, contactoNombre: usado(codigo)?.nombre ?? null })),
        });
      }
      if (metodo === "GET" && url.pathname === "/api/v1/diagnostico/configuracion/contactos-impuesto") return Response.json(lista);
      if (metodo === "POST" && url.pathname === "/api/v1/diagnostico/configuracion/contactos-impuesto") {
        const nuevo = { id: `c${lista.length + 1}`, ...(JSON.parse(String(init?.body)) as Omit<Contacto, "id">) };
        lista = [...lista, nuevo];
        return Response.json(nuevo, { status: 201 });
      }
      throw new Error(`sin simular ${metodo} ${url.pathname}`);
    }),
  );
}

afterEach(() => vi.unstubAllGlobals());

describe("D7 — contactos de impuesto desde Diagnóstico", () => {
  it("crear «General» con «Todos los departamentos»: la tarjeta y «32 de 32 departamentos con contacto»", async () => {
    api([]);
    render(<PestanaContactosImpuesto puedeEditar />);
    expect(await screen.findByText("0 de 32 departamentos con contacto")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: "General" } });
    fireEvent.change(within(nuevo).getByLabelText("Correo"), { target: { value: "contacto@empresa.test" } });
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Todos los departamentos/ }));
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("32 de 32 departamentos con contacto")).toBeInTheDocument();
    expect(await screen.findByRole("group", { name: "Contacto General" })).toBeInTheDocument();
  });

  it("un departamento ya usado está deshabilitado con «Usado por: X»", async () => {
    api([{ id: "c1", nombre: "Sede Norte", aplicaTodos: false, departamentos: ["05"], direccion: "Calle 1", correo: null, telefono: null }]);
    render(<PestanaContactosImpuesto puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    expect(within(nuevo).getByRole("checkbox", { name: /Antioquia/ })).toBeDisabled();
    expect(within(nuevo).getByText("Usado por: Sede Norte")).toBeInTheDocument();
  });

  it("sin permiso de editar la configuración: ve los contactos sin poder editarlos", async () => {
    api([{ id: "c1", nombre: "Sede Norte", aplicaTodos: false, departamentos: ["05"], direccion: "Calle 1", correo: null, telefono: null }]);
    render(<PestanaContactosImpuesto puedeEditar={false} />);
    expect(await screen.findByRole("group", { name: "Contacto Sede Norte" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Agregar contacto" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Editar" })).toBeNull();
  });
});
