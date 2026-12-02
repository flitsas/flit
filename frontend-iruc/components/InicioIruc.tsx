import Link from "next/link";

const ENLACES = [
  { href: "/catalogo", texto: "Catálogo de servicios" },
  { href: "/consulta", texto: "Consulta rápida" },
  { href: "/historial", texto: "Historial de consultas" },
  { href: "/avisos", texto: "Plantilla de avisos" },
  { href: "/reportes", texto: "Reportes" },
];

/** Inicio del producto IRUC. Esqueleto: los módulos de negocio se agregan en las HUs de la épica #14780. */
export function InicioIruc() {
  return (
    <section aria-labelledby="titulo-inicio" className="flex flex-col gap-2">
      <h1 id="titulo-inicio" className="text-2xl font-bold">
        IRUC
      </h1>
      <p className="text-sm text-muted-foreground">Bienvenido a IRUC en la FLIT Suite.</p>
      <ul className="flex flex-col gap-1">
        {ENLACES.map((e) => (
          <li key={e.href}>
            <Link href={e.href} className="text-sm font-semibold underline">
              {e.texto}
            </Link>
          </li>
        ))}
      </ul>
    </section>
  );
}
