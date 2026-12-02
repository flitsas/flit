import Link from "next/link";

/** Inicio del producto IRUC. Esqueleto: los módulos de negocio se agregan en las HUs de la épica #14780. */
export function InicioIruc() {
  return (
    <section aria-labelledby="titulo-inicio" className="flex flex-col gap-2">
      <h1 id="titulo-inicio" className="text-2xl font-bold">
        IRUC
      </h1>
      <p className="text-sm text-muted-foreground">Bienvenido a IRUC en la FLIT Suite.</p>
      <Link href="/catalogo" className="text-sm font-semibold underline">
        Catálogo de servicios
      </Link>
    </section>
  );
}
