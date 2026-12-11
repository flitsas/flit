// HU #14948 — zona para arrastrar el PDF de la licencia de tránsito.
import { describe, expect, it, vi } from "vitest";
import { useState } from "react";
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { LtPdfDropzone } from "../LtPdfDropzone";

const pdf = (n = "LT-123.pdf") => new File(["%PDF-1"], n, { type: "application/pdf" });
const png = () => new File(["x"], "foto.png", { type: "image/png" });

function Harness({ onChange }: { onChange?: (f: File | null) => void }) {
  const [file, setFile] = useState<File | null>(null);
  return (
    <LtPdfDropzone
      file={file}
      ariaLabel="Archivo de la Licencia de Tránsito"
      onFile={(f) => {
        setFile(f);
        onChange?.(f);
      }}
    />
  );
}

const soltar = (zona: Element, f: File) => fireEvent.drop(zona, { dataTransfer: { files: [f] } });

describe("HU #14948 — LtPdfDropzone", () => {
  it("AC1 — estado vacío con el copy y solo PDF en el selector", () => {
    render(<Harness />);
    expect(screen.getByText("Arrastra el PDF de la licencia de tránsito")).toBeInTheDocument();
    expect(screen.getByText("o elige un archivo · Solo PDF")).toBeInTheDocument();
    const input = screen.getByLabelText("Archivo de la Licencia de Tránsito") as HTMLInputElement;
    expect(input.accept).toBe("application/pdf,.pdf");
  });

  it("AC2 — arrastrando encima: «Suelta el PDF aquí»", () => {
    render(<Harness />);
    const zona = screen.getByTestId("lt-dropzone").firstElementChild!;
    fireEvent.dragEnter(zona, { dataTransfer: { files: [] } });
    expect(screen.getByText("Suelta el PDF aquí")).toBeInTheDocument();
    fireEvent.dragLeave(zona);
    expect(screen.getByText("Arrastra el PDF de la licencia de tránsito")).toBeInTheDocument();
  });

  it("AC3 — soltar un PDF lo deja listo con su nombre y «Quitar»", async () => {
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    const f = pdf();
    soltar(screen.getByTestId("lt-dropzone").firstElementChild!, f);
    expect(onChange).toHaveBeenCalledWith(f);
    expect(screen.getByTestId("lt-dropzone-nombre")).toHaveTextContent("LT-123.pdf");
    expect(screen.getByText("PDF listo para adjuntar al aprobar")).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole("button", { name: "Quitar" }));
    expect(onChange).toHaveBeenLastCalledWith(null);
    expect(screen.getByText("o elige un archivo · Solo PDF")).toBeInTheDocument();
  });

  it("AC3 — también se elige con el selector de archivo (teclado)", async () => {
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    const f = pdf("LT-9.pdf");
    await userEvent.setup().upload(screen.getByLabelText("Archivo de la Licencia de Tránsito"), f);
    expect(onChange).toHaveBeenCalledWith(f);
  });

  it("AC4 — un no-PDF muestra el error y no se entrega", () => {
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    soltar(screen.getByTestId("lt-dropzone").firstElementChild!, png());
    expect(onChange).not.toHaveBeenCalled();
    expect(screen.getByText("Este archivo no es un PDF.")).toBeInTheDocument();
    expect(screen.getByText("La zona solo acepta PDF.")).toBeInTheDocument();
  });

  it("AC5 — un no-PDF NO reemplaza un PDF ya listo", () => {
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    const zona = screen.getByTestId("lt-dropzone").firstElementChild!;
    soltar(zona, pdf());
    soltar(zona, png());
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(screen.getByTestId("lt-dropzone-nombre")).toHaveTextContent("LT-123.pdf");
    expect(screen.getByRole("alert")).toHaveTextContent("Este archivo no es un PDF.");
  });

  it("AC5 — acepta .pdf por extensión aunque el navegador no informe el tipo", () => {
    const onChange = vi.fn();
    render(<Harness onChange={onChange} />);
    const f = new File(["%PDF"], "LT.PDF", { type: "" });
    soltar(screen.getByTestId("lt-dropzone").firstElementChild!, f);
    expect(onChange).toHaveBeenCalledWith(f);
  });
});
