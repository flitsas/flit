import { redirect } from "next/navigation";
import { getSession } from "@flit/auth/server";
import { IrucShell } from "@/components/IrucShell";
import { IRUC_PRODUCT } from "@/lib/auth.server";
import { irucConfig } from "@/lib/config.server";

// Todas las pantallas del producto: con sesión de IRUC, dentro de la barra y el dock de la suite.
export const dynamic = "force-dynamic";

export default async function AppLayout({ children }: { children: React.ReactNode }) {
  const user = await getSession(IRUC_PRODUCT);
  if (!user) redirect("/auth/login?returnTo=/");

  const { tramitesUrl } = irucConfig();
  return (
    <IrucShell
      tramitesUrl={tramitesUrl}
      user={{
        email: user.email,
        tenantName: user.tenant.name,
        permissions: user.permissions.map((p) => p.toLowerCase()),
        roles: user.roles.map((r) => r.code),
        isSuperAdmin: user.isSuperAdmin,
      }}
    >
      {children}
    </IrucShell>
  );
}
