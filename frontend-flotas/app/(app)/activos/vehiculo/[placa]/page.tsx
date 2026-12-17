import { FichaVista } from "@/components/activos/FichaVista";
import { puedeGestionarActivos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /activos/vehiculo/ABC123 : ficha y hoja de vida del vehículo. */
export default async function PaginaFicha({ params }: { params: Promise<{ placa: string }> }) {
  const { placa } = await params;
  return <FichaVista placa={decodeURIComponent(placa).toUpperCase()} puedeGestionar={await puedeGestionarActivos()} />;
}
