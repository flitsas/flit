import type { ReactNode } from "react";
import localFont from "next/font/local";
import "./verificacion.css";

// Inter auto-hospedada (como Poppins en el layout raíz): el build no depende de Google Fonts. Solo se aplica a
// este segmento (página pública de verificación, que replica a Kyverum por decisión del PO, Épica #13202).
const inter = localFont({
  variable: "--font-inter",
  src: "../fonts/Inter-variable-latin.woff2",
  weight: "100 900",
  style: "normal",
});

export default function VerificacionLayout({ children }: { children: ReactNode }) {
  return <div className={`${inter.variable} kyv`}>{children}</div>;
}
