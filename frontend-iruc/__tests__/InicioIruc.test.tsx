import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { InicioIruc } from "@/components/InicioIruc";

describe("InicioIruc", () => {
  it("muestra el título del producto", () => {
    render(<InicioIruc />);
    expect(screen.getByRole("heading", { level: 1, name: "IRUC" })).toBeInTheDocument();
  });
});
