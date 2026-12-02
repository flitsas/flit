import { describe, expect, it, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ListadoCatalogo } from "@/components/catalogo/ListadoCatalogo";
import { WizardServicio } from "@/components/catalogo/WizardServicio";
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

describe("validarPaso", () => {
  it("el paso 1 exige nombre y categoría", () => {
    expect(Object.keys(validarPaso(0, BORRADOR_VACIO)).sort()).toEqual(["categoria", "nombre"]);
  });
  it("rechaza una URL que no es https", () => {
    expect(validarPaso(2, { ...BORRADOR_VACIO, url: "http://x.co", metodo: "GET" }).url).toBeTruthy();
  });
});

describe("WizardServicio", () => {
  it("un paso incompleto no avanza y marca el campo", () => {
    render(<WizardServicio repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />);
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
    expect(screen.getByLabelText("Nombre del servicio")).toHaveAttribute("aria-invalid", "true");
    expect(screen.getByText("Completa los campos marcados para continuar.")).toBeInTheDocument();
    expect(screen.getByRole("form", { name: /Paso 1 de 5/ })).toBeInTheDocument();
  });

  it("completa los 5 pasos, publica y muestra el modal de éxito", async () => {
    const repo = crearCatalogoDeMuestra(semillaDeMuestra(), 0);
    const publicar = vi.spyOn(repo, "publicar");
    render(<WizardServicio repo={repo} />);

    fireEvent.change(screen.getByLabelText("Nombre del servicio"), { target: { value: "Servicio de prueba" } });
    fireEvent.focus(screen.getByRole("combobox", { name: "Categoría" }));
    fireEvent.click(await screen.findByRole("option", { name: "Notificaciones" }));
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));

    fireEvent.focus(screen.getByRole("combobox", { name: "Proveedor" }));
    fireEvent.click(await screen.findByRole("option", { name: "Proveedor Alfa" }));
    const cred = screen.getByLabelText("Credencial del proveedor");
    expect(cred).toHaveAttribute("type", "password");
    fireEvent.change(cred, { target: { value: "valor-ficticio" } });
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));

    fireEvent.change(screen.getByLabelText("URL del endpoint"), { target: { value: "https://api.ejemplo.test/v1" } });
    elegir("Método", "GET");
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));

    fireEvent.change(screen.getByLabelText("Campo del proveedor"), { target: { value: "placa" } });
    fireEvent.change(screen.getByLabelText("Campo en IRUC"), { target: { value: "placaVehiculo" } });
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));

    expect(screen.queryByText("valor-ficticio")).not.toBeInTheDocument();
    expect(screen.getByText("Configurada")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Confirmar y publicar" }));

    const modal = await screen.findByRole("dialog");
    expect(within(modal).getByText("Servicio publicado")).toBeInTheDocument();
    expect(publicar).toHaveBeenCalledOnce();
  });
});
