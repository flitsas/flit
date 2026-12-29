import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { DialogoAprobar } from "@/components/documentos/DialogoAprobar";

const base = { titulo: "Aprobar el texto", aviso: "Las cartas nuevas saldrán con este texto.", accion: "Aprobar texto", accionOcupada: "Aprobando…", onCerrar: () => {} };

describe("DialogoAprobar", () => {
  it("no deja aprobar lo que no se ha visto, y dice por qué", () => {
    render(<DialogoAprobar {...base} bloqueo="Espera a que cargue la vista previa." onAprobar={vi.fn()} />);
    expect(screen.getByRole("button", { name: "Aprobar texto" })).toBeDisabled();
    expect(screen.getByText("Espera a que cargue la vista previa.")).toBeInTheDocument();
  });

  it("pide la nota y la entrega sin espacios sobrantes", async () => {
    const onAprobar = vi.fn().mockResolvedValue(undefined);
    render(<DialogoAprobar {...base} pideNota onAprobar={onAprobar} />);
    const boton = screen.getByRole("button", { name: "Aprobar texto" });
    expect(boton).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Nota de la revisión"), { target: { value: "  Revisado  " } });
    fireEvent.click(boton);
    await waitFor(() => expect(onAprobar).toHaveBeenCalledWith("Revisado"));
  });

  it("si falla, muestra el mensaje y deja volver a intentar", async () => {
    render(<DialogoAprobar {...base} onAprobar={vi.fn().mockRejectedValue(new Error("Otra persona ya lo aprobó."))} />);
    fireEvent.click(screen.getByRole("button", { name: "Aprobar texto" }));
    expect(await screen.findByText("Otra persona ya lo aprobó.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Aprobar texto" })).toBeEnabled();
  });
});
