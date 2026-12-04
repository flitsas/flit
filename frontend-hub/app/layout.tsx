import type { Metadata } from "next";
import localFont from "next/font/local";
import { BrandProvider } from "@flit/brand/BrandProvider";
import { BrandStyle } from "@flit/brand/BrandStyle";
import { MaintenancePage } from "@flit/brand/MaintenancePage";
import { isNetworkMaintenance, resolveFreshBrand } from "@flit/brand/resolve-brand.server";
import { THEME_INIT_SCRIPT } from "@flit/shell/theme-script";
import "./globals.css";

// Las fuentes viven en el repo: el build no depende de lo que responda Google Fonts.
const poppins = localFont({
  variable: "--font-poppins",
  src: [
    { path: "./fonts/Poppins-400-latin.woff2", weight: "400", style: "normal" },
    { path: "./fonts/Poppins-500-latin.woff2", weight: "500", style: "normal" },
    { path: "./fonts/Poppins-600-latin.woff2", weight: "600", style: "normal" },
    { path: "./fonts/Poppins-700-latin.woff2", weight: "700", style: "normal" },
  ],
});

// Placa colombiana (UI kit «Diseño Inteligente», HU #14475): local, como Poppins.
const barlowCondensed = localFont({
  variable: "--font-barlow-condensed",
  src: "./fonts/BarlowCondensed-700-latin.woff2",
  weight: "700",
  style: "normal",
});

// La marca sale del host de la petición (Marca Blanca, ADR-0060 §D5): en un host FLIT no se llama a nadie; en el
// dominio de una red, título, favicon y colores son los de la red. Se resuelve en el servidor, sin destello.
export async function generateMetadata(): Promise<Metadata> {
  if (await isNetworkMaintenance()) return { title: "Estamos en mantenimiento" };
  const brand = await resolveFreshBrand();
  return {
    title: brand.platformName,
    description: "Productos de la plataforma en un solo lugar",
    icons: brand.logoUrl ? { icon: brand.logoUrl } : undefined,
  };
}

export default async function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  // Mantenimiento de Marca Blanca: en un dominio de red no se pinta el hub (ver `isNetworkMaintenance`).
  if (await isNetworkMaintenance()) {
    return (
      <html lang="es" className={`${poppins.variable} h-full`}>
        <body className="h-full font-sans antialiased">
          <MaintenancePage />
        </body>
      </html>
    );
  }

  const brand = await resolveFreshBrand();

  return (
    <html lang="es" suppressHydrationWarning className={`${poppins.variable} ${barlowCondensed.variable} h-full scroll-smooth`}>
      <head>
        {/* Tema claro/oscuro antes de pintar, sin destello (la preferencia es la misma que en Trámites). */}
        <script dangerouslySetInnerHTML={{ __html: THEME_INIT_SCRIPT }} />
        <BrandStyle brand={brand} />
      </head>
      <body suppressHydrationWarning className="h-full bg-background font-sans text-foreground antialiased">
        <BrandProvider brand={brand}>{children}</BrandProvider>
      </body>
    </html>
  );
}
