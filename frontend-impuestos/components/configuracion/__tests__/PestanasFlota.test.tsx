import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { PestanaAlertas } from "@/components/configuracion/PestanaAlertas";
import { PestanaContactos } from "@/components/configuracion/PestanaContactos";
import { PestanaOperativa } from "@/components/configuracion/PestanaOperativa";
import type { ConfiguracionImpuestos } from "@/lib/configuracion/api";

// Uso de ejemplo: Configuración › Operativa (B14: «Días de aviso de recibo por vencer», 1 a 90), Configuración › Alertas
// (G8: umbral de reproceso detenido y reliquidación después del vencimiento) y Configuración › Contactos (D6: contactos por
// departamento, un departamento en un solo contacto). Datos con placeholders (Ley 1581).

afterEach(() => vi.unstubAllGlobals());

const BASE: ConfiguracionImpuestos = {
  contractual: { maxRegistrosLote: null, departamentosHabilitados: null },
  operativa: {
    maxRegistrosLote: null,
    correosAviso: [],
    ventanaReciboPorVencerDias: 15,
    umbralReprocesoDetenidoMinutos: 15,
    ventanaAlertasHoras: 24,
    reliquidacionProgramada: { activa: false, frecuenciaDias: null },
  },
  departamentosDisponibles: [],
};

function putEco() {
  const cuerpos: Array<Record<string, unknown>> = [];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (_u: RequestInfo | URL, init?: RequestInit) => {
      const cuerpo = JSON.parse(String(init?.body)) as Record<string, unknown>;
      cuerpos.push(cuerpo);
      return Response.json({ ...BASE, operativa: { ...BASE.operativa, ...cuerpo } });
    }),
  );
  return cuerpos;
}

describe("B14 — días de aviso de recibo por vencer", () => {
  it("cambiar de 15 a 30 y guardar: «Configuración guardada» y el campo muestra 30", async () => {
    const cuerpos = putEco();
    render(<PestanaOperativa configuracion={BASE} puedeEditar empresa={null} onGuardado={vi.fn()} />);
    const campo = screen.getByLabelText("Días de aviso de recibo por vencer");
    expect(campo).toHaveValue(15);
    fireEvent.change(campo, { target: { value: "30" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar configuración" }));
    expect(await screen.findByText(/Configuración guardada/)).toBeInTheDocument();
    expect(screen.getByLabelText("Días de aviso de recibo por vencer")).toHaveValue(30);
    expect(cuerpos[0]).toMatchObject({ ventanaReciboPorVencerDias: 30, umbralReprocesoDetenidoMinutos: 15, ventanaAlertasHoras: 24, reliquidacionProgramada: { activa: false, frecuenciaDias: null } });
  });

  it("0 no se guarda: «La ventana debe estar entre 1 y 90 días»", async () => {
    const cuerpos = putEco();
    render(<PestanaOperativa configuracion={BASE} puedeEditar empresa={null} onGuardado={vi.fn()} />);
    fireEvent.change(screen.getByLabelText("Días de aviso de recibo por vencer"), { target: { value: "0" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar configuración" }));
    expect(await screen.findByText("La ventana debe estar entre 1 y 90 días")).toBeInTheDocument();
    expect(screen.getByLabelText("Días de aviso de recibo por vencer")).toHaveAttribute("aria-invalid", "true");
    expect(cuerpos).toHaveLength(0);
  });
});

describe("G8 — alertas y reliquidación programada", () => {
  it("activar la reliquidación cada 7 días: guardada y el aviso de cupo", async () => {
    const cuerpos = putEco();
    render(<PestanaAlertas configuracion={BASE} puedeEditar empresa={null} onGuardado={vi.fn()} />);
    fireEvent.click(screen.getByRole("switch", { name: "Reliquidar después del vencimiento" }));
    fireEvent.change(screen.getByLabelText("Frecuencia"), { target: { value: "7" } });
    expect(screen.getByRole("option", { name: "Cada 7 días" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Guardar configuración" }));
    expect(await screen.findByText(/Configuración guardada/)).toBeInTheDocument();
    expect(screen.getByText("Consume cupo del proveedor")).toBeInTheDocument();
    expect(cuerpos[0]).toMatchObject({ reliquidacionProgramada: { activa: true, frecuenciaDias: 7 }, ventanaReciboPorVencerDias: 15, ventanaAlertasHoras: 24 });
  });

  it("umbral 0: mensaje de valor inválido y no guarda", async () => {
    const cuerpos = putEco();
    render(<PestanaAlertas configuracion={BASE} puedeEditar empresa={null} onGuardado={vi.fn()} />);
    fireEvent.change(screen.getByLabelText("Minutos para considerar detenido un reproceso"), { target: { value: "0" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar configuración" }));
    expect(await screen.findByText("El valor no es válido.")).toBeInTheDocument();
    expect(cuerpos).toHaveLength(0);
  });

  it("sin permiso: ve los valores sin poder editarlos", () => {
    render(<PestanaAlertas configuracion={{ ...BASE, operativa: { ...BASE.operativa, umbralReprocesoDetenidoMinutos: 30 } }} puedeEditar={false} empresa={null} onGuardado={vi.fn()} />);
    expect(screen.getByLabelText("Minutos para considerar detenido un reproceso")).toHaveValue(30);
    expect(screen.getByLabelText("Minutos para considerar detenido un reproceso")).toBeDisabled();
    expect(screen.getByRole("switch", { name: "Reliquidar después del vencimiento" })).toBeDisabled();
    expect(screen.queryByRole("button", { name: "Guardar configuración" })).toBeNull();
  });
});

// ── D6 ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

const DEPTOS = [
  ["05", "Antioquia"],
  ["08", "Atlántico"],
  ["13", "Bolívar"],
  ["11", "Bogotá D.C."],
  ["15", "Boyacá"],
  ["25", "Cundinamarca"],
  ["76", "Valle del Cauca"],
];

function cobertura(contactos: Array<{ id: string; nombre: string; departamentos: string[] }>) {
  const usado = (c: string) => contactos.find((k) => k.departamentos.includes(c)) ?? null;
  return {
    totalDepartamentos: 32,
    conContacto: contactos.reduce((n, k) => n + k.departamentos.length, 0),
    usanGeneral: 0,
    departamentos: DEPTOS.map(([codigo, nombre]) => ({ codigo, nombre, contactoId: usado(codigo)?.id ?? null, contactoNombre: usado(codigo)?.nombre ?? null })),
  };
}

const contacto = (id: string, nombre: string, departamentos: string[]) => ({ id, nombre, aplicaTodos: false, departamentos, direccion: "Calle 1 # 2-3", correo: null, telefono: null });

function apiContactos(inicial: ReturnType<typeof contacto>[], post?: (cuerpo: Record<string, unknown>) => Response) {
  let lista = [...inicial];
  const fetchMock = vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(u), "http://app");
    const metodo = init?.method ?? "GET";
    if (metodo === "GET" && url.pathname.endsWith("/contactos/cobertura")) return Response.json(cobertura(lista));
    if (metodo === "GET" && url.pathname.endsWith("/contactos")) return Response.json(lista);
    if (metodo === "POST") {
      const cuerpo = JSON.parse(String(init?.body)) as Record<string, unknown>;
      if (post) return post(cuerpo);
      const nuevo = { id: `c${lista.length + 1}`, ...cuerpo } as ReturnType<typeof contacto>;
      lista = [...lista, nuevo];
      return Response.json(nuevo, { status: 201 });
    }
    throw new Error(`sin simular ${metodo} ${url.pathname}`);
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

describe("D6 — contactos por departamento", () => {
  it("regla visible y departamento usado por otro contacto deshabilitado con «Usado por: Sede Norte»", async () => {
    apiContactos([contacto("c1", "Sede Norte", ["05"])]);
    render(<PestanaContactos empresa={null} puedeEditar />);
    expect(await screen.findByText("Estos datos se usan solo cuando el RUNT no los trae")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    const antioquia = within(nuevo).getByRole("checkbox", { name: /Antioquia/ });
    expect(antioquia).toBeDisabled();
    expect(within(nuevo).getByText("Usado por: Sede Norte")).toBeInTheDocument();
  });

  it("agregar «Costa» con Bolívar y Atlántico: 3 tarjetas y la cobertura «7 de 32 departamentos con contacto»", async () => {
    apiContactos([contacto("c1", "Sede Norte", ["05", "15", "25"]), contacto("c2", "Sede Centro", ["11", "76"])]);
    render(<PestanaContactos empresa={null} puedeEditar />);
    expect(await screen.findByText("5 de 32 departamentos con contacto")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: "Costa" } });
    fireEvent.change(within(nuevo).getByLabelText("Dirección"), { target: { value: "Carrera 1 # 2-3" } });
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Bolívar/ }));
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Atlántico/ }));
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("7 de 32 departamentos con contacto")).toBeInTheDocument();
    await waitFor(() => expect(screen.getAllByRole("group", { name: /^Contacto / })).toHaveLength(3));
  });

  it("unicidad en el servidor: 409 DEPARTAMENTO_YA_CONFIGURADO → «Antioquia ya tiene un contacto configurado»", async () => {
    apiContactos([], () => Response.json({ code: "DEPARTAMENTO_YA_CONFIGURADO", error: "Uno o más departamentos ya tienen un contacto configurado.", departamentos: ["05"] }, { status: 409 }));
    render(<PestanaContactos empresa={null} puedeEditar />);
    await screen.findByText("0 de 32 departamentos con contacto");
    fireEvent.click(screen.getByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: "Sede Centro" } });
    fireEvent.change(within(nuevo).getByLabelText("Correo"), { target: { value: "contacto@empresa.test" } });
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Antioquia/ }));
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("Antioquia ya tiene un contacto configurado")).toBeInTheDocument();
  });

  it("409 con dos departamentos en conflicto: «Antioquia y Atlántico ya tienen un contacto configurado»; sin lista, el literal del contrato", async () => {
    let n = 0;
    apiContactos([], () =>
      n++ === 0
        ? Response.json({ code: "DEPARTAMENTO_YA_CONFIGURADO", departamentos: ["05", "08"] }, { status: 409 })
        : Response.json({ code: "DEPARTAMENTO_YA_CONFIGURADO" }, { status: 409 }),
    );
    render(<PestanaContactos empresa={null} puedeEditar />);
    await screen.findByText("0 de 32 departamentos con contacto");
    fireEvent.click(screen.getByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: "Sede Centro" } });
    fireEvent.change(within(nuevo).getByLabelText("Correo"), { target: { value: "contacto@empresa.test" } });
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Antioquia/ }));
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Atlántico/ }));
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("Antioquia y Atlántico ya tienen un contacto configurado")).toBeInTheDocument();
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await screen.findByText("Uno o más departamentos ya tienen un contacto configurado.")).toBeInTheDocument();
  });

  it("1.7.0: departamento por selector, celular de hasta 10 dígitos y teléfono de exactamente 7", async () => {
    const cuerpos: Array<Record<string, unknown>> = [];
    apiContactos([], (cuerpo) => {
      cuerpos.push(cuerpo);
      return Response.json({ id: "c1", ...cuerpo }, { status: 201 });
    });
    render(<PestanaContactos empresa={null} puedeEditar />);
    await screen.findByText("0 de 32 departamentos con contacto");
    fireEvent.click(screen.getByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    const depto = within(nuevo).getByLabelText("Departamento de la dirección") as HTMLSelectElement;
    expect(within(depto).getAllByRole("option")).toHaveLength(34);
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: "Sede Centro" } });
    fireEvent.change(depto, { target: { value: "25" } });
    const celular = within(nuevo).getByLabelText("Celular") as HTMLInputElement;
    fireEvent.change(celular, { target: { value: "30a0-123 456789" } });
    expect(celular.value).toBe("3001234567");
    const telefono = within(nuevo).getByLabelText("Teléfono") as HTMLInputElement;
    fireEvent.change(telefono, { target: { value: "601234" } });
    fireEvent.click(within(nuevo).getByRole("checkbox", { name: /Antioquia/ }));
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await within(nuevo).findByText("El teléfono debe tener 7 dígitos.")).toBeInTheDocument();
    expect(telefono).toHaveAttribute("aria-invalid", "true");
    expect(cuerpos).toHaveLength(0);
    fireEvent.change(telefono, { target: { value: "6012345" } });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    await waitFor(() => expect(cuerpos).toHaveLength(1));
    expect(cuerpos[0]).toMatchObject({ departamentoDireccion: "25", celular: "3001234567", telefono: "6012345" });
  });

  it("1.7.0: la tarjeta muestra el departamento de la dirección y el celular", async () => {
    apiContactos([{ ...contacto("c1", "Sede Centro", ["05"]), departamentoDireccion: "25", celular: "3001234567" } as ReturnType<typeof contacto>]);
    render(<PestanaContactos empresa={null} puedeEditar />);
    const tarjeta = await screen.findByRole("group", { name: "Contacto Sede Centro" });
    expect(within(tarjeta).getByText("Cundinamarca")).toBeInTheDocument();
    expect(within(tarjeta).getByText("3001234567")).toBeInTheDocument();
  });

  it("validación local con los literales del contrato (CONTACTO_SIN_DATOS, CONTACTO_SIN_DEPARTAMENTOS)", async () => {
    const fetchMock = apiContactos([]);
    render(<PestanaContactos empresa={null} puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Agregar contacto" }));
    const nuevo = screen.getByRole("group", { name: "Nuevo contacto" });
    fireEvent.change(within(nuevo).getByLabelText("Nombre del contacto"), { target: { value: "Costa" } });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await within(nuevo).findByText("Escribe al menos una dirección, un correo, un teléfono o un celular.")).toBeInTheDocument();
    fireEvent.change(within(nuevo).getByLabelText("Dirección"), { target: { value: "Carrera 1 # 2-3" } });
    fireEvent.click(within(nuevo).getByRole("button", { name: "Guardar contacto" }));
    expect(await within(nuevo).findByText("Elige al menos un departamento o marca «Todos los departamentos».")).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([, i]) => i?.method === "POST")).toBe(false);
  });

  it("sin permiso de editar: ve los contactos sin «Agregar contacto»", async () => {
    apiContactos([contacto("c1", "Sede Norte", ["05"])]);
    render(<PestanaContactos empresa={null} puedeEditar={false} />);
    expect(await screen.findByRole("group", { name: "Contacto Sede Norte" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Agregar contacto" })).toBeNull();
  });
});

describe("D7 — un departamento cubierto solo por el contacto General queda libre", () => {
  const GENERAL = { id: "g1", nombre: "General", aplicaTodos: true, departamentos: [], direccion: "Calle 1 # 2-3", correo: null, telefono: null };
  const NORTE = contacto("c1", "Sede Norte", ["05"]);

  function stub(coberturaRespuesta: unknown) {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (u: RequestInfo | URL) => {
        const url = new URL(String(u), "http://app");
        if (url.pathname.endsWith("/contactos/cobertura")) return Response.json(coberturaRespuesta);
        if (url.pathname.endsWith("/contactos")) return Response.json([GENERAL, NORTE]);
        throw new Error(`sin simular ${url.pathname}`);
      }),
    );
  }

  async function abrirNuevo() {
    render(<PestanaContactos empresa={null} puedeEditar />);
    fireEvent.click(await screen.findByRole("button", { name: "Agregar contacto" }));
    return screen.getByRole("group", { name: "Nuevo contacto" });
  }

  it("contrato 1.4.0 (fuente GENERAL): Atlántico se puede elegir; Antioquia (PROPIO) sigue «Usado por: Sede Norte»", async () => {
    stub({
      habilitados: 32,
      conContacto: 1,
      usanGeneral: 6,
      sinConfiguracion: 0,
      departamentos: DEPTOS.map(([codigo, nombre]) => ({
        departamento: { codigo, nombre },
        contacto: codigo === "05" ? { id: "c1", nombre: "Sede Norte" } : { id: "g1", nombre: "General" },
        fuente: codigo === "05" ? "PROPIO" : "GENERAL",
      })),
    });
    const nuevo = await abrirNuevo();
    expect(within(nuevo).getByRole("checkbox", { name: /Atlántico/ })).toBeEnabled();
    expect(within(nuevo).getByRole("checkbox", { name: /Antioquia/ })).toBeDisabled();
    expect(within(within(nuevo).getByRole("group", { name: "Departamentos" })).queryByText("Usado por: General")).toBeNull();
  });

  it("cobertura que nombra al General en el departamento: igual queda libre (la regla usadoPorOtro ignora al General)", async () => {
    stub({
      totalDepartamentos: 32,
      conContacto: 1,
      usanGeneral: 6,
      departamentos: DEPTOS.map(([codigo, nombre]) => ({
        codigo,
        nombre,
        contactoId: codigo === "05" ? "c1" : "g1",
        contactoNombre: codigo === "05" ? "Sede Norte" : "General",
      })),
    });
    const nuevo = await abrirNuevo();
    expect(within(nuevo).getByRole("checkbox", { name: /Bolívar/ })).toBeEnabled();
    expect(within(within(nuevo).getByRole("group", { name: "Departamentos" })).queryByText("Usado por: General")).toBeNull();
    expect(within(nuevo).getByText("Usado por: Sede Norte")).toBeInTheDocument();
  });
});
