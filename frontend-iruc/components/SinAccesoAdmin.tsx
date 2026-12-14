import { EstadoVacio } from "@flit/ui/EstadoVacio";

/**
 * Pantalla para quien no puede usar una sección. Explica en lenguaje normal, sin errores técnicos, quién la administra
 * o por qué no aparece.
 */
export function SinAccesoAdmin({
  titulo = "Esta sección la administra FLIT",
  mensaje = "Para ampliar tu cupo o cambiar un servicio, comunícate con el equipo de operaciones de FLIT.",
}: {
  titulo?: string;
  mensaje?: string;
}) {
  return (
    <section aria-labelledby="titulo-sin-acceso" className="flex min-w-0 flex-col gap-4 pb-28">
      <h1 id="titulo-sin-acceso" className="sr-only">
        {titulo}
      </h1>
      <EstadoVacio titulo={titulo} mensaje={mensaje} />
    </section>
  );
}
