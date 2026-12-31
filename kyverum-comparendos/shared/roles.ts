export const ROLES = ["superadmin", "admin", "usuario"] as const;
export type Role = (typeof ROLES)[number];

export const ROLE_LABEL: Record<Role, string> = {
  superadmin: "Superusuario",
  admin: "Administrador",
  usuario: "Usuario",
};

/** Quién administra cuentas: el superusuario, todas; el administrador, solo las de rol usuario. */
export function canManageRole(actor: Role, target: Role): boolean {
  if (actor === "superadmin") return true;
  return actor === "admin" && target === "usuario";
}

export const canManageUsers = (role: Role) => role === "superadmin" || role === "admin";

/** Roles que una persona puede asignar al crear o editar una cuenta. */
export const assignableRoles = (actor: Role): Role[] => ROLES.filter(role => canManageRole(actor, role));

export const PASSWORD_RULES = "Mínimo 10 caracteres, con al menos una letra y un número.";
