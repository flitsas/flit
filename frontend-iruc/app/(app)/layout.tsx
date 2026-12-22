import { redirect } from "next/navigation";
import { getSession } from "@flit/auth/server";
import { IrucShell } from "@/components/IrucShell";
import { ToastProvider } from "@/components/Toast";
import { IRUC_PRODUCT } from "@/lib/auth.server";
import { ProveedorUrlsIruc } from "@/components/integracion/UrlsPublicasIruc";
import { ProveedorUsuarioTablas } from "@/lib/tablas/UsuarioTablas";
import { irucConfig, irucUrlsPublicas } from "@/lib/config.server";

// Todas las pantallas del producto: con sesión de IRUC, dentro de la barra y el dock de la suite.
export const dynamic = "force-dynamic";

export default async function AppLayout({ children }: { children: React.ReactNode }) {
  const user = await getSession(IRUC_PRODUCT);
  if (!user) redirect("/auth/login?returnTo=/");

  const { tramitesUrl } = irucConfig();
  const urls = irucUrlsPublicas();
  return (
    <ProveedorUrlsIruc api={urls.api} identidad={urls.identidad}>
    <ProveedorUsuarioTablas usuarioId={user.id}>
    <IrucShell
      tramitesUrl={tramitesUrl}
      user={{
        email: user.email,
        tenantId: user.tenant.id,
        tenantName: user.tenant.name,
        entityType: user.tenant.entityType,
        // El admin de IRUC ve «Integración API» en solo lectura de su compañía (Épica #14780).
        permissions: [
          ...user.permissions.map((p) => p.toLowerCase()),
          ...(user.roles.some((r) => r.code === "admin_iruc") ? ["iruc.integracion.ver"] : []),
        ],
        roles: user.roles.map((r) => r.code),
        isSuperAdmin: user.isSuperAdmin,
      }}
    >
      {/* Aquí para que un aviso («Habilitación guardada…») siga visible al pasar a otra pantalla. */}
      <ToastProvider>{children}</ToastProvider>
    </IrucShell>
    </ProveedorUsuarioTablas>
    </ProveedorUrlsIruc>
  );
}
