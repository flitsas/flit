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

type Contacto = {
  id: string;
  nombre: string;
  aplicaTodos: boolean;
  departamentos: string[];
  direccion: string | null;
  departamentoDireccion?: string | null;
  correo: string | null;
  telefono: string | null;
  celular?: string | null;
};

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

// Diagnóstico 1.10.0 (D7/D8): rutas, códigos y cuerpos de error del contrato de /configuracion/contactos-impuesto.
type Simulada = (metodo: string, ruta: string, cuerpo: unknown) => Response | undefined;
const BASE = "/api/v1/diagnostico/configuracion/contactos-impuesto";
const SEDE: Contacto = { id: "c1", nombre: "Sede Norte", aplicaTodos: false, departamentos: ["05"], direccion: "Calle 1", correo: null, telefono: null };
const GENERAL: Contacto = { id: "g1", nombre: "General", aplicaTodos: true, departamentos: [], direccion: null, correo: "general@empresa.test", telefono: null };

function apiContrato(lista: Contacto[], simulada: Simulada = () => undefined) {
  const llamadas: string[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
      const ruta = new URL(String(u), "http://app").pathname;
      const metodo = init?.method ?? "GET";
      llamadas.push(`${metodo} ${ruta}`);
      const propia = simulada(metodo, ruta, init?.body ? JSON.parse(String(init.body)) : undefined);
      if (propia) return propia;
      if (metodo === "GET" && ruta === `${BASE}/cobertura`) {
        const general = lista.find((c) => c.aplicaTodos) ?? null;
        const de = (cod: string) => lista.find((k) => k.departamentos.includes(cod)) ?? general;
        return Response.json({
          totalDepartamentos: 32,
          conContacto: general ? 32 : lista.reduce((n, k) => n + k.departamentos.length, 0),
          usanGeneral: general ? 32 - lista.reduce((n, k) => n + k.departamentos.length, 0) : 0,
          departamentos: DEPTOS.map(([codigo, nombre]) => ({ codigo, nombre, contactoId: de(codigo)?.id ?? null, contactoNombre: de(codigo)?.nombre ?? null })),
        });
      }
      if (metodo === "GET" && ruta === BASE) return Response.json(lista);
      throw new Error(`sin simular ${metodo} ${ruta}`);
    }),
  );
  return llamadas;
}

async function nuevoContacto(nombre: string, cambios: () => void = () => {}) {
  fireEvent.click(await screen.findByRole("button", { name: "Agregar contacto" }));
  const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
  fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: nombre } });
  fireEvent.change(within(nuevo).getByLabelText("Correo"), { target: { value: "sede@empresa.test" } });
  cambios();
  return nuevo;
}

describe("D7 — contrato de contactos de impuesto (Diagnóstico 1.10.0)", () => {
  it("409 DEPARTAMENTO_YA_CONFIGURADO nombra los departamentos en conflicto con la cobertura", async () => {
    apiContrato([], (m, r) =>
      m === "POST" && r === BASE
        ? Response.json({ code: "DEPARTAMENTO_YA_CONFIGURADO", error: "Un departamento elegido ya tiene un contacto configurado.", departamentos: ["05", "08"] }, { status: 409 })
        : undefined,
    );
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await nuevoContacto("Sede Centro", () => {
      fireEvent.click(within(screen.getByRole("group", { name: "Nuevo contacto" })).getByRole("checkbox", { name: /Antioquia/ }));
    });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await within(nuevo).findByRole("alert")).toHaveTextContent("Antioquia y Atlántico ya tienen un contacto configurado");
  });

  it("409 CONTACTO_GENERAL_EXISTE muestra su literal", async () => {
    apiContrato([], (m, r) =>
      m === "POST" && r === BASE ? Response.json({ code: "CONTACTO_GENERAL_EXISTE", error: "Ya hay un contacto para todos los departamentos." }, { status: 409 }) : undefined,
    );
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await nuevoContacto("Otro general", () => {
      fireEvent.click(within(screen.getByRole("group", { name: "Nuevo contacto" })).getByRole("checkbox", { name: /Todos los departamentos/ }));
    });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await within(nuevo).findByRole("alert")).toHaveTextContent("Ya hay un contacto para todos los departamentos.");
  });

  it("422 con campo marca el campo (aria-invalid y descripción del error)", async () => {
    apiContrato([], (m, r) =>
      m === "POST" && r === BASE ? Response.json({ code: "CORREO_INVALIDO", error: "El correo no es válido.", campo: "correo" }, { status: 422 }) : undefined,
    );
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await nuevoContacto("Sede Centro", () => {
      fireEvent.click(within(screen.getByRole("group", { name: "Nuevo contacto" })).getByRole("checkbox", { name: /Bolívar/ }));
    });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    const alerta = await within(nuevo).findByRole("alert");
    expect(alerta).toHaveTextContent("El correo no es válido.");
    const correo = within(nuevo).getByLabelText("Correo");
    expect(correo).toHaveAttribute("aria-invalid", "true");
    expect(correo.getAttribute("aria-describedby")).toBe(alerta.id);
    expect(within(nuevo).getByLabelText("Nombre del contacto")).not.toHaveAttribute("aria-invalid");
  });

  it("503 IMPUESTOS_NO_DISPONIBLE al cargar: literal de configuración no disponible con Reintentar", async () => {
    apiContrato([], (m, r) =>
      m === "GET" && r === BASE ? Response.json({ code: "IMPUESTOS_NO_DISPONIBLE", error: "x" }, { status: 503 }) : undefined,
    );
    render(<PestanaContactosImpuesto puedeEditar />);
    expect(await screen.findByText("La configuración de contactos no está disponible en este momento. Intenta más tarde.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
  });

  it("404 CONTACTO_NO_ENCONTRADO al eliminar: literal y recarga la lista", async () => {
    const llamadas = apiContrato([SEDE], (m, r) =>
      m === "DELETE" && r === `${BASE}/c1` ? Response.json({ code: "CONTACTO_NO_ENCONTRADO", error: "El contacto no existe." }, { status: 404 }) : undefined,
    );
    render(<PestanaContactosImpuesto puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Eliminar" }));
    expect(await screen.findByText("El contacto no existe.")).toBeInTheDocument();
    await vi.waitFor(() => expect(llamadas.filter((l) => l === `GET ${BASE}`)).toHaveLength(2));
  });

  it("PUT /{id} responde 200 y DELETE /{id} 204: rutas y métodos del contrato", async () => {
    const llamadas = apiContrato([SEDE], (m, r, cuerpo) => {
      if (m === "PUT" && r === `${BASE}/c1`) return Response.json({ ...SEDE, ...(cuerpo as object) }, { status: 200 });
      if (m === "DELETE" && r === `${BASE}/c1`) return new Response(null, { status: 204 });
      return undefined;
    });
    render(<PestanaContactosImpuesto puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Editar" }));
    fireEvent.click(screen.getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("Contacto «Sede Norte» guardado.")).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Eliminar" }));
    expect(await screen.findByText("Contacto «Sede Norte» eliminado.")).toBeInTheDocument();
    expect(llamadas).toEqual(expect.arrayContaining([`PUT ${BASE}/c1`, `DELETE ${BASE}/c1`]));
  });

  it("un departamento cubierto solo por el contacto general se puede marcar en un contacto nuevo", async () => {
    apiContrato([GENERAL, SEDE]);
    render(<PestanaContactosImpuesto puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    expect(within(nuevo).getByRole("checkbox", { name: /Bolívar/ })).toBeEnabled();
    expect(within(nuevo).getByRole("checkbox", { name: /Antioquia/ })).toBeDisabled();
    expect(within(nuevo).getByText("Usado por: Sede Norte")).toBeInTheDocument();
  });
});

// Diagnóstico 1.12.0: departamento de la dirección (código DANE de la lista estática), celular (1..10 dígitos) y teléfono
// fijo de 7 dígitos. Las reglas se validan en el cliente antes de llamar al BFF.
describe("contacto de liquidación con departamento de la dirección y celular (1.12.0)", () => {
  function capturarPost() {
    const cuerpos: unknown[] = [];
    apiContrato([], (m, r, cuerpo) => {
      if (m === "POST" && r === BASE) {
        cuerpos.push(cuerpo);
        return Response.json({ id: "n1", ...(cuerpo as object) }, { status: 201 });
      }
      return undefined;
    });
    return cuerpos;
  }

  async function abrirNuevo(nombre: string) {
    fireEvent.click(await screen.findByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: nombre } });
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Bolívar/ }));
    return nuevo;
  }

  it("el select de departamento de la dirección lista los 33 DANE en orden alfabético y envía el código", async () => {
    const cuerpos = capturarPost();
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await abrirNuevo("Sede Centro");
    fireEvent.change(within(nuevo).getByLabelText("Dirección"), { target: { value: "Calle 10 # 5-20" } });
    const select = within(nuevo).getByRole("combobox", { name: "Departamento de la dirección" });
    const opciones = within(select).getAllByRole("option");
    expect(opciones[0]).toHaveTextContent("Selecciona el departamento");
    expect(opciones[0]).toHaveValue("");
    const nombres = opciones.slice(1).map((o) => o.textContent ?? "");
    expect(nombres).toHaveLength(33);
    expect(nombres).toEqual([...nombres].sort((a, b) => a.localeCompare(b, "es")));
    fireEvent.change(select, { target: { value: "05" } });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("Contacto «Sede Centro» guardado.")).toBeInTheDocument();
    expect(cuerpos[0]).toMatchObject({ direccion: "Calle 10 # 5-20", departamentoDireccion: "05", celular: null, telefono: null });
  });

  it("teléfono: filtra lo que no es dígito y con 6 dígitos bloquea con «El teléfono debe tener 7 dígitos.»", async () => {
    const cuerpos = capturarPost();
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await abrirNuevo("Sede Centro");
    const telefono = within(nuevo).getByLabelText("Teléfono");
    expect(telefono).toHaveAttribute("maxLength", "7");
    expect(within(nuevo).getByText("7 dígitos")).toBeInTheDocument();
    fireEvent.change(telefono, { target: { value: "60-12 34a" } });
    expect(telefono).toHaveValue("601234");
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    const alerta = await within(nuevo).findByRole("alert");
    expect(alerta).toHaveTextContent("El teléfono debe tener 7 dígitos.");
    expect(telefono).toHaveAttribute("aria-invalid", "true");
    expect(telefono.getAttribute("aria-describedby")).toContain(alerta.id);
    expect(cuerpos).toHaveLength(0);
  });

  it("celular: tel numérico, filtra letras y corta en 10 dígitos", async () => {
    capturarPost();
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await abrirNuevo("Sede Centro");
    const celular = within(nuevo).getByLabelText("Celular");
    expect(celular).toHaveAttribute("type", "tel");
    expect(celular).toHaveAttribute("inputMode", "numeric");
    expect(celular).toHaveAttribute("maxLength", "10");
    expect(within(nuevo).getByText("Máximo 10 dígitos")).toBeInTheDocument();
    fireEvent.change(celular, { target: { value: "30a0-123 45678999" } });
    expect(celular).toHaveValue("3001234567");
  });

  it("solo el celular basta como dato del contacto", async () => {
    const cuerpos = capturarPost();
    render(<PestanaContactosImpuesto puedeEditar />);
    const nuevo = await abrirNuevo("Solo celular");
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await within(nuevo).findByRole("alert")).toHaveTextContent("Escribe al menos la dirección, el correo, el teléfono o el celular.");
    expect(cuerpos).toHaveLength(0);
    fireEvent.change(within(nuevo).getByLabelText("Celular"), { target: { value: "3001234567" } });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("Contacto «Solo celular» guardado.")).toBeInTheDocument();
    expect(cuerpos[0]).toMatchObject({ celular: "3001234567", direccion: null, correo: null, telefono: null, departamentoDireccion: null });
  });

  it("la tarjeta muestra el departamento (nombre) y el celular, o «Sin dato»", async () => {
    apiContrato([
      { ...SEDE, departamentoDireccion: "76", telefono: "6012345", celular: "3001234567" },
      { id: "c2", nombre: "Sede Sur", aplicaTodos: false, departamentos: ["08"], direccion: "Calle 2", departamentoDireccion: null, correo: null, telefono: null, celular: null },
    ]);
    render(<PestanaContactosImpuesto puedeEditar={false} />);
    const norte = await screen.findByRole("group", { name: "Contacto Sede Norte" });
    expect(within(norte).getByText("Departamento")).toBeInTheDocument();
    expect(within(norte).getByText("Valle del Cauca")).toBeInTheDocument();
    expect(within(norte).getByText("Celular")).toBeInTheDocument();
    expect(within(norte).getByText("3001234567")).toBeInTheDocument();
    const sur = screen.getByRole("group", { name: "Contacto Sede Sur" });
    expect(within(sur).getAllByText("Sin dato")).toHaveLength(4);
  });

  it("editar un contacto precarga el departamento de la dirección y el celular", async () => {
    apiContrato([{ ...SEDE, departamentoDireccion: "11", celular: "3109876543" }]);
    render(<PestanaContactosImpuesto puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Editar" }));
    const form = screen.getByRole("group", { name: "Editar Sede Norte" });
    expect(within(form).getByRole("combobox", { name: "Departamento de la dirección" })).toHaveValue("11");
    expect(within(form).getByLabelText("Celular")).toHaveValue("3109876543");
  });
});
