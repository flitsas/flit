import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ListadoCatalogo } from "@/components/catalogo/ListadoCatalogo";
import { WizardServicio } from "@/components/catalogo/WizardServicio";
import { categoriaCanonica } from "@/lib/catalogo/categorias";
import { crearCatalogoDeMuestra, semillaDeMuestra } from "@/lib/catalogo/muestra";
import { BORRADOR_VACIO } from "@/lib/catalogo/tipos";
import { validarPaso } from "@/lib/catalogo/validacion";

const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }) }));

beforeEach(() => {
  sessionStorage.clear();
  push.mockClear();
});

function elegir(label: string, opcion: string) {
  const combo = screen.getByRole("combobox", { name: label });
  fireEvent.focus(combo);
  fireEvent.click(screen.getByRole("option", { name: opcion }));
}

describe("ListadoCatalogo", () => {
  it("el filtro por categoría muestra solo esa categoría", async () => {
    render(<ListadoCatalogo repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    await screen.findByText("Consulta de ficha técnica");
    await waitFor(() => expect(screen.getByRole("combobox", { name: "Categoría" })).toBeInTheDocument());
    await screen.findByText("Aviso por correo");
    fireEvent.focus(screen.getByRole("combobox", { name: "Categoría" }));
    await screen.findByRole("option", { name: "Notificaciones" });
    fireEvent.click(screen.getByRole("option", { name: "Notificaciones" }));
    await waitFor(() => expect(screen.queryByText("Consulta de ficha técnica")).not.toBeInTheDocument());
    expect(await screen.findByText("Aviso por correo")).toBeInTheDocument();
    expect(screen.queryByText("Estado de cuenta")).not.toBeInTheDocument();
  });

  it("sin resultados muestra el estado vacío", async () => {
    render(<ListadoCatalogo repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    await screen.findByText("Consulta de ficha técnica");
    fireEvent.focus(screen.getByRole("combobox", { name: "Categoría" }));
    await screen.findByRole("option", { name: "Notificaciones" });
    fireEvent.click(screen.getByRole("option", { name: "Notificaciones" }));
    elegir("Estado", "Inactivo");
    expect(await screen.findByText("No hay servicios para mostrar")).toBeInTheDocument();
  });
});

describe("categoriaCanonica", () => {
  const existentes = ["Consulta vehicular", "Notificaciones"];
  it("reutiliza la categoría existente sin importar mayúsculas ni espacios", () => {
    expect(categoriaCanonica("  consulta   VEHICULAR ", existentes)).toBe("Consulta vehicular");
  });
  it("guarda una categoría nueva limpia", () => {
    expect(categoriaCanonica("  Pagos   en línea ", existentes)).toBe("Pagos en línea");
  });
  it("vacío devuelve vacío", () => {
    expect(categoriaCanonica("   ", existentes)).toBe("");
  });
});

describe("validarPaso", () => {
  it("el paso Servicio exige nombre, categoría y proveedor", () => {
    expect(Object.keys(validarPaso(0, BORRADOR_VACIO)).sort()).toEqual(["categoria", "nombre", "proveedor"]);
  });
});

describe("dirección del endpoint", () => {
  it("exige http:// o https:// y no admite usuario ni clave en la dirección", () => {
    const base = { ...BORRADOR_VACIO, parametros: [{ nombre: "placa", origen: "usuario" as const, etiqueta: "Placa", valorFijo: "", ubicacion: "url" as const }], metodo: "GET" as const };
    expect(validarPaso(1, { ...base, url: "ftp://x.test" }).url).toBeTruthy();
    expect(validarPaso(1, { ...base, url: "https://usuario:clave@x.test" }).url).toBeTruthy();
    expect(validarPaso(1, { ...base, url: "https://x.test/v1" }).url).toBeUndefined();
  });
});

describe("mapeo de la respuesta", () => {
  it("una fila a medias no se guarda y el dato del proveedor tiene formato de ruta", () => {
    expect(validarPaso(2, { ...BORRADOR_VACIO, vistaDatos: "elegidos", mapeo: [{ campoProveedor: "placa", campoIruc: "" }] }).mapeo).toBeTruthy();
    expect(validarPaso(2, { ...BORRADOR_VACIO, vistaDatos: "elegidos", mapeo: [{ campoProveedor: "placa;x", campoIruc: "Placa" }] }).mapeo).toBeTruthy();
  });
  it("hay que elegir qué se muestra; toda la respuesta es válida sin campos", () => {
    expect(validarPaso(2, { ...BORRADOR_VACIO, mapeo: [] }).mapeo).toBeTruthy();
    expect(validarPaso(2, { ...BORRADOR_VACIO, vistaDatos: "elegidos" }).mapeo).toBe("Elige al menos un dato.");
    expect(validarPaso(2, { ...BORRADOR_VACIO, vistaDatos: "todo" }).mapeo).toBeUndefined();
  });
});

describe("parámetros de consulta", () => {
  it("exige al menos un parámetro en el paso Parámetros", () => {
    expect(validarPaso(1, { ...BORRADOR_VACIO, parametros: [] }).parametros).toBeTruthy();
  });
  it("un parámetro de usuario necesita su etiqueta; uno fijo necesita su valor", () => {
    const sinEtiqueta = { ...BORRADOR_VACIO, parametros: [{ nombre: "placa", origen: "usuario" as const, etiqueta: "", valorFijo: "", ubicacion: "url" as const }] };
    const sinValor = { ...BORRADOR_VACIO, parametros: [{ nombre: "tipo", origen: "fijo" as const, etiqueta: "", valorFijo: "", ubicacion: "url" as const }] };
    expect(validarPaso(1, sinEtiqueta).parametros).toBeTruthy();
    expect(validarPaso(1, sinValor).parametros).toBeTruthy();
  });
  it("no permite repetir el nombre de un parámetro", () => {
    const fila = { nombre: "placa", origen: "usuario" as const, etiqueta: "Placa", valorFijo: "", ubicacion: "url" as const };
    expect(validarPaso(1, { ...BORRADOR_VACIO, parametros: [fila, { ...fila }] }).parametros).toMatch(/repitas/);
  });
  it("agregar y quitar parámetros en el wizard", async () => {
    render(<WizardServicio repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    fireEvent.change(screen.getByLabelText("Nombre del servicio"), { target: { value: "Servicio de prueba" } });
    fireEvent.change(screen.getByLabelText("Categoría"), { target: { value: "Consulta vehicular" } });
    fireEvent.focus(screen.getByRole("combobox", { name: "Proveedor" }));
    fireEvent.click(await screen.findByRole("option", { name: "Proveedor Alfa" }));
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
    fireEvent.click(screen.getByRole("button", { name: "Agregar dato" }));
    expect(screen.getByLabelText("Nombre del campo en el proveedor")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Quitar dato" }));
    expect(screen.queryByLabelText("Nombre del campo en el proveedor")).not.toBeInTheDocument();
  });
});

describe("WizardServicio", () => {
  it("son tres pasos: Servicio, Conexión y Mapeo", () => {
    render(<WizardServicio repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    expect(screen.getByRole("form", { name: /Paso 1 de 3/ })).toBeInTheDocument();
  });

  it("un paso incompleto no avanza y marca el campo", () => {
    render(<WizardServicio repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
    expect(screen.getByLabelText("Nombre del servicio")).toHaveAttribute("aria-invalid", "true");
    expect(screen.getByText("Completa los campos marcados para continuar.")).toBeInTheDocument();
  });

  it("no pide la credencial: cada empresa la registra para el proveedor", () => {
    render(<WizardServicio repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    expect(screen.queryByLabelText("Credencial del proveedor")).not.toBeInTheDocument();
    expect(screen.queryByText("Aún no se guardan estos datos")).not.toBeInTheDocument();
  });

  it("publica con una categoría escrita a mano que ya existe, sin duplicarla", async () => {
    const repo = crearCatalogoDeMuestra(semillaDeMuestra(), 0);
    const publicar = vi.spyOn(repo, "publicar");
    render(<WizardServicio repo={repo} />);

    fireEvent.change(screen.getByLabelText("Nombre del servicio"), { target: { value: "Servicio de prueba" } });
    const categoria = screen.getByLabelText("Categoría");
    fireEvent.change(categoria, { target: { value: "notificaciones" } });
    fireEvent.blur(categoria);
    fireEvent.focus(screen.getByRole("combobox", { name: "Proveedor" }));
    fireEvent.click(await screen.findByRole("option", { name: "Proveedor Alfa" }));
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));

    fireEvent.change(screen.getByLabelText("Dirección del servicio"), { target: { value: "https://api.ejemplo.test/v1/placa" } });
    elegir("Método (GET o POST)", "GET");
    fireEvent.click(screen.getByRole("button", { name: "Agregar dato" }));
    fireEvent.change(screen.getByLabelText("Nombre del campo en el proveedor"), { target: { value: "placa" } });
    fireEvent.change(screen.getByLabelText("Nombre del campo que ve quien consulta"), { target: { value: "Placa" } });
    expect(screen.getByText(/Quien consulta escribe «Placa»/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));

    fireEvent.click(screen.getByRole("radio", { name: "Solo los datos que elijas" }));
    fireEvent.click(screen.getByRole("button", { name: "Agregar dato" }));
    fireEvent.change(screen.getByLabelText("Nombre del dato en la respuesta"), { target: { value: "vehiculo.placa" } });
    fireEvent.change(screen.getByLabelText("Cómo se muestra al usuario"), { target: { value: "Placa" } });
    fireEvent.click(screen.getByRole("button", { name: "Confirmar y publicar" }));

    const modal = await screen.findByRole("dialog");
    expect(within(modal).getByText("Servicio publicado")).toBeInTheDocument();
    expect(publicar).toHaveBeenCalledWith(
      expect.objectContaining({
        categoria: "Notificaciones",
        url: "https://api.ejemplo.test/v1/placa",
        metodo: "GET",
        mapeo: [{ campoProveedor: "vehiculo.placa", campoIruc: "Placa" }],
      }),
      undefined,
    );
  });
});

describe("editar y eliminar servicio", () => {
  it("Editar lleva a la pantalla de edición del servicio, con los mismos datos del alta", async () => {
    render(<ListadoCatalogo repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    await screen.findByText("Consulta de ficha técnica");
    push.mockClear();
    fireEvent.click(screen.getAllByRole("button", { name: /Acciones para Consulta de ficha técnica/ })[0]);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Editar" }));
    expect(push).toHaveBeenCalledWith("/catalogo/CONSULTA-FICHA/editar");
  });

  it("el formulario de edición viene precargado y guarda todos los datos con el estado", async () => {
    const repo = crearCatalogoDeMuestra(semillaDeMuestra(), 0);
    const actualizar = vi.spyOn(repo, "actualizar");
    render(
      <WizardServicio
        repo={repo}
        modo="edicion"
        codigo="CONSULTA-FICHA"
        estadoInicial="Activo"
        inicial={{
          nombre: "Consulta de ficha técnica",
          categoria: "Consulta vehicular",
          proveedor: "Proveedor Alfa",
          url: "https://api.ejemplo.test/ficha",
          metodo: "GET",
          parametros: [{ nombre: "placa", origen: "usuario", etiqueta: "Placa", valorFijo: "", ubicacion: "url" }],
          mapeo: [{ campoProveedor: "vehiculo.placa", campoIruc: "Placa" }],
        }}
      />,
    );
    expect(screen.getByDisplayValue("Consulta de ficha técnica")).toBeInTheDocument();
    expect(screen.getByRole("form", { name: /Paso 1 de 3/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
    expect(screen.getByDisplayValue("https://api.ejemplo.test/ficha")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
    expect(screen.getByDisplayValue("vehiculo.placa")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Guardar cambios" }));

    const modal = await screen.findByRole("dialog");
    expect(within(modal).getByText("Servicio actualizado")).toBeInTheDocument();
    expect(actualizar).toHaveBeenCalledWith(
      "CONSULTA-FICHA",
      expect.objectContaining({ url: "https://api.ejemplo.test/ficha", metodo: "GET", mapeo: [{ campoProveedor: "vehiculo.placa", campoIruc: "Placa" }] }),
      "Activo",
      undefined, // sin prueba con el proveedor no viaja comprobante
    );
  });

  it("eliminar quita el servicio del listado tras confirmar", async () => {
    const repo = crearCatalogoDeMuestra(semillaDeMuestra(), 0);
    render(<ListadoCatalogo repo={repo} />);
    await screen.findByText("Aviso por correo");
    fireEvent.click(screen.getAllByRole("button", { name: /Acciones para Aviso por correo/ })[0]);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Eliminar" }));
    const modal = await screen.findByRole("dialog");
    fireEvent.click(within(modal).getByRole("button", { name: "Eliminar servicio" }));
    await waitFor(() => expect(screen.queryByText("Aviso por correo")).not.toBeInTheDocument());
  });
});

