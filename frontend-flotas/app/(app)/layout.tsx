import { redirect } from "next/navigation";
import { getSession } from "@flit/auth/server";
import { FlotasShell } from "@/components/FlotasShell";
import { ToastProvider } from "@/components/Toast";
import { FLOTAS_PRODUCT } from "@/lib/auth.server";
import { flotasConfig } from "@/lib/config.server";

// Todas las pantallas del producto: con sesión de Flotas, dentro de la barra y el dock de la suite.
export const dynamic = "force-dynamic";

export default async function AppLayout({ children }: { children: React.ReactNode }) {
  const user = await getSession(FLOTAS_PRODUCT);
  if (!user) redirect("/auth/login?returnTo=/");

  const { tramitesUrl } = flotasConfig();
  return (
    <FlotasShell
      tramitesUrl={tramitesUrl}
      user={{
        email: user.email,
        tenantId: user.tenant.id,
        tenantName: user.tenant.name,
        entityType: user.tenant.entityType,
        permissions: user.permissions.map((p) => p.toLowerCase()),
        roles: user.roles.map((r) => r.code),
        isSuperAdmin: user.isSuperAdmin,
      }}
    >
      <ToastProvider>{children}</ToastProvider>
    </FlotasShell>
  );
}
