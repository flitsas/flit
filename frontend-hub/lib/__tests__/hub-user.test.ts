import { describe, expect, it } from "vitest";
import type { SessionUser } from "@flit/auth/types";
import { toHubUser } from "@/lib/hub-user";

// Épica #14791 (HU #14926): DR. FLIT arma su identidad desde estas props, así que la compañía y su tipo deben llegar.
const sesion: SessionUser = {
  id: "u-1",
  email: "ana@organismo.gov.co",
  product: "plataforma",
  domain: "flit",
  tenant: { id: "t-1", name: "Organismo Prueba", nit: "800", type: "OT", entityType: "TRANSIT_OFFICE", parentId: null, isGroupParent: false },
  roles: [{ id: "r-1", code: "ot_admin" }],
  permissions: ["usuarios.manage"],
  isSuperAdmin: false,
  expiresAt: 0,
};

describe("toHubUser", () => {
  it("lleva correo, compañía (id, nombre y tipo), permisos y códigos de rol", () => {
    expect(toHubUser(sesion)).toEqual({
      email: "ana@organismo.gov.co",
      tenantId: "t-1",
      tenantName: "Organismo Prueba",
      entityType: "TRANSIT_OFFICE",
      permissions: ["usuarios.manage"],
      roles: ["ot_admin"],
      isSuperAdmin: false,
    });
  });
});
