import { describe, expect, it } from "vitest";

import {
  buildTramitesCapabilities,
  TRAMITES_CAPABILITY_IDS,
  TRAMITES_CLIENTE_TRAMITES_ID,
  TRAMITES_CLIENTE_VALIDACIONES_ID,
} from "../capabilities";
import { DR_FLIT_NO_NETWORK } from "../context";

const context = () => ({ role: "gestor" as const, tenantId: null, network: DR_FLIT_NO_NETWORK });

function clienteBranches(canSearchValidaciones: boolean) {
  const caps = buildTramitesCapabilities({ context, historialPlacaEnabled: true, canSearchValidaciones });
  return caps.find((c) => c.id === TRAMITES_CAPABILITY_IDS.cliente)!.branches!.options;
}

// HU #12711 — la API de Validación de Identidad exige el permiso del módulo y rechaza a los
// organismos: Dr. Flit no ofrece esa búsqueda a quien no ve el módulo en el menú.
describe("Búsqueda por cliente — ramas según el módulo (HU #12711)", () => {
  it("con el módulo visible ofrece trámites y validación de identidad", () => {
    expect(clienteBranches(true).map((b) => [b.label, b.capability.id])).toEqual([
      ["Ver trámites", TRAMITES_CLIENTE_TRAMITES_ID],
      ["Ver validación de identidad", TRAMITES_CLIENTE_VALIDACIONES_ID],
    ]);
  });

  it("sin el módulo solo ofrece trámites", () => {
    expect(clienteBranches(false).map((b) => b.label)).toEqual(["Ver trámites"]);
  });
});

describe("Capacidades de Trámites (Épica #14791)", () => {
  it("ids estables y el mismo orden de chips de siempre", () => {
    const caps = buildTramitesCapabilities({ context, historialPlacaEnabled: true, canSearchValidaciones: true });
    expect(caps.map((c) => c.id)).toEqual([
      "tramites.buscar-placa",
      "tramites.buscar-vin",
      "tramites.buscar-radicado",
      "tramites.buscar-cliente",
    ]);
    expect(caps.map((c) => c.label)).toEqual(["Buscar por placa", "Buscar por VIN", "Buscar por trámite", "Buscar por cliente"]);
    expect(caps.map((c) => c.suggestionKey)).toEqual(["placa", "vin", "tramite", "cliente"]);
  });
});
