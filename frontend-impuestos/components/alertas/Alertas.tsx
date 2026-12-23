"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Pagination } from "@flit/ui/Pagination";
import { BOTON_REINTENTAR_CLS, TARJETA_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { useSesion } from "@/components/ImpuestosShell";
import { useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";
import { listarAlertas, reprocesarPlacas } from "@/lib/flota/api";
import { ERRORES_FLOTA } from "@/lib/flota/textos";
import type { Alerta, Pagina } from "@/lib/flota/tipos";
import { formatoCifra } from "@/lib/liquidaciones/formato";
import { PERMISOS, tienePermiso } from "@/lib/sesion";

const TAMANO = 20;
type Carga = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; pagina: Pagina<Alerta> };

/**
 * G6 (plan C.x 8): alertas accionables con guarda propia (impuestos.alertas.ver; sin él, «No tienes permiso»). Lista
 * paginada de las alertas abiertas (ventana y umbral de G4) con «Liquidar ahora» sobre sus placas, que pasa por el
 * reproceso unificado (B5): cada placa abre una ejecución nueva en su detalle. Cuatro estados.
 */
export function Alertas() {
  const { sesion } = useSesion();
  if (!sesion) return null;
  if (!tienePermiso(sesion, PERMISOS.alertasVer)) {
    return (
      <>
        <CabeceraModulo titulo="Alertas" icono="campana" />
        <EstadoVacio nivelTitulo={2} titulo="No tienes permiso" mensaje="Las alertas son para el administrador de la compañía y el Super Admin." />
      </>
    );
  }
  return <ListaAlertas puedeLiquidar={tienePermiso(sesion, PERMISOS.liquidacionesCrear)} />;
}

function ListaAlertas({ puedeLiquidar }: { puedeLiquidar: boolean }) {
  const { empresa } = useEmpresaSeleccionada();
  const [page, setPage] = useState(1);
  const [vuelta, setVuelta] = useState(0);
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [aviso, setAviso] = useState<{ tono: "success" | "error"; texto: string } | null>(null);
  const [enviando, setEnviando] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    listarAlertas(page, TAMANO, { empresa, signal: control.signal }).then(
      (pagina) => {
        if (!control.signal.aborted) setCarga({ tipo: "listo", pagina });
      },
      (e: unknown) => {
        if (!control.signal.aborted) setCarga({ tipo: "error", texto: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.") });
      },
    );
    return () => control.abort();
  }, [page, empresa, vuelta]);

  async function liquidar(a: Alerta) {
    setEnviando(a.id);
    setAviso(null);
    try {
      const r = await reprocesarPlacas(a.placas, { empresa });
      const texto = `${formatoCifra(r.aceptadas)} ${r.aceptadas === 1 ? "placa enviada" : "placas enviadas"}`;
      setAviso({ tono: "success", texto: r.rechazadas.length ? `${texto} · ${formatoCifra(r.rechazadas.length)} rechazadas` : texto });
      setVuelta((n) => n + 1);
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se pudieron enviar las placas. Intenta de nuevo.", ERRORES_FLOTA) });
    } finally {
      setEnviando(null);
    }
  }

  let cuerpo;
  if (carga.tipo === "cargando") cuerpo = <VehicleLoader label="Cargando alertas…" />;
  else if (carga.tipo === "error")
    cuerpo = (
      <InlineAlert
        tone="error"
        title="No se pudieron cargar las alertas"
        action={
          <button
            type="button"
            className={BOTON_REINTENTAR_CLS}
            onClick={() => {
              setCarga({ tipo: "cargando" });
              setVuelta((n) => n + 1);
            }}
          >
            Reintentar
          </button>
        }
      >
        {carga.texto}
      </InlineAlert>
    );
  else if (carga.pagina.items.length === 0) cuerpo = <EstadoVacio nivelTitulo={2} titulo="No hay alertas abiertas" mensaje="Cuando una placa necesite atención aparecerá aquí." />;
  else
    cuerpo = (
      <div className="flex flex-col gap-3">
        <ul className="flex flex-col gap-3">
          {carga.pagina.items.map((a) => (
            <li key={a.id} className={`${TARJETA_CLS} flex flex-wrap items-center justify-between gap-3`}>
              <div className="flex flex-col gap-1">
                <h2 className="text-base font-semibold text-flit-primary">{a.titulo}</h2>
                {a.detalle ? <p className={TEXTO_SECUNDARIO_CLS}>{a.detalle}</p> : null}
                <p className={TEXTO_SECUNDARIO_CLS}>{a.placas.slice(0, 10).join(", ") + (a.placas.length > 10 ? ` y ${formatoCifra(a.placas.length - 10)} más` : "")}</p>
              </div>
              {a.accionable && puedeLiquidar ? (
                <Button size="sm" onClick={() => void liquidar(a)} cargando={enviando === a.id} aria-label={`Liquidar ahora: ${a.titulo}`}>
                  Liquidar ahora
                </Button>
              ) : null}
            </li>
          ))}
        </ul>
        <Pagination page={carga.pagina.page} pageSize={carga.pagina.pageSize} totalCount={carga.pagina.total} onPageChange={setPage} ariaLabel="Paginación de alertas" noun="alertas" />
      </div>
    );

  return (
    <>
      <CabeceraModulo titulo="Alertas" icono="campana" descripcion="Reprocesos detenidos, fallas recientes del proveedor y recibos por vencer" />
      <div role="status" aria-live="polite" aria-atomic="true">
        {aviso ? (
          <InlineAlert tone={aviso.tono} vivo={false}>
            {aviso.texto}
          </InlineAlert>
        ) : null}
      </div>
      {cuerpo}
    </>
  );
}
