"use client";

import { Suspense, useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { DataTable, EstadoVacio, VehicleLoader, type DataTableColumn } from "@flit/ui";
import { AvisoDesactualizado } from "@/components/cartas/AvisoDesactualizado";
import { FiltrosDeCartas, TarjetasCartas } from "@/components/cartas/FiltrosCartas";
import { useSesion } from "@/components/ComparendosShell";
import { rutaCarta } from "@/components/detalle/ruta";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { Chip } from "@/components/ui/Chip";
import { BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { cartasDp, type CartaFila } from "@/lib/cartasDp";
import { textoValor } from "@/lib/armarCarta";
import { enCurso, hayFiltros, LISTA_POR_DEFECTO, listaAFiltros, listaAParams, listaDeParams, plazoDeFila, respuestasDe, type EstadoListaCartas } from "@/lib/cartasVista";
import { ESTADO_CARTA, MEDIO_RADICACION } from "@/lib/etiquetas";
import { formatoFecha } from "@/lib/format/date";
import { P } from "@/lib/nav";
import { crearUrlPropia } from "@/lib/urlPropia";
import { useCarga } from "@/lib/useCarga";
import { useSondeo } from "@/lib/useSondeo";
import { useUltimaBuena } from "@/lib/useUltimaBuena";

// Los filtros y la página viven en la URL: al volver de una carta la bandeja queda igual.
const UrlCartas = crearUrlPropia();

const SUAVE_CLS = "text-xs text-muted-foreground";
/** Una cosa debajo de otra; por debajo de lg la celda se lee a la derecha de su nombre. */
const PILAS_CLS = "flex flex-col items-start gap-1 max-lg:items-end";

function columnas(ruta: (id: string) => string, conEmpresa: boolean): DataTableColumn<CartaFila>[] {
  return [
    {
      key: "carta",
      header: "Carta",
      render: (c) => (
        <span className="flex flex-col gap-0.5">
          {/* El enlace da la entrada por teclado y «abrir en otra pestaña»; el clic no repite el de la fila. */}
          <Link href={ruta(c.id)} prefetch={false} className="self-start whitespace-nowrap font-mono max-lg:self-end text-sm font-semibold text-flit-brand-ink hover:underline" onClick={(e) => e.stopPropagation()}>
            {c.radicado}
          </Link>
          <span className={SUAVE_CLS}>
            {c.fechaRadicacion ? `Enviada el ${formatoFecha(c.fechaRadicacion)}` : `Creada el ${formatoFecha(c.creadaEn)}`}
            {c.envioAutomatico && " · Envío automático"}
          </span>
        </span>
      ),
    },
    ...(conEmpresa ? [{ key: "empresa", header: "Empresa", render: (c: CartaFila) => c.empresa ?? "—" }] : []),
    {
      key: "organismo",
      header: "Organismo",
      render: (c) => (
        <span className="flex min-w-40 flex-col gap-0.5">
          <span className="font-semibold">{c.organismo}</span>
          <span className={SUAVE_CLS}>{MEDIO_RADICACION[c.canal] ?? c.canal}</span>
        </span>
      ),
    },
    {
      key: "propietario",
      header: "Propietario",
      render: (c) => (
        <span className="flex min-w-32 flex-col gap-0.5">
          <span>{c.propietarioNombre ?? c.propietarioDocumento}</span>
          {c.propietarioNombre && <span className={SUAVE_CLS}>{c.propietarioDocumento}</span>}
        </span>
      ),
    },
    {
      key: "comparendos",
      header: "Comparendos",
      render: (c) => (
        <span className="flex flex-col gap-0.5 whitespace-nowrap tabular-nums">
          <span className="font-semibold">{c.total.toLocaleString("es-CO")}</span>
          <span className={SUAVE_CLS}>{textoValor({ valor: c.valorTotal, sinValor: c.sinValor, total: c.total })}</span>
        </span>
      ),
    },
    {
      key: "estado",
      header: "Estado",
      render: (c) => (
        <span className={PILAS_CLS}>
          <Chip e={ESTADO_CARTA[c.estado] ?? { texto: c.estado, tono: "neutral" }} />
          {c.porConfirmar ? (
            <Chip e={{ texto: "Respuesta por registrar", tono: "warning" }} />
          ) : (
            c.correoPorLeer && <Chip e={{ texto: "Correo por leer", tono: "warning" }} />
          )}
        </span>
      ),
    },
    {
      key: "respuesta",
      header: "Con respuesta",
      render: (c) => {
        if (c.estado !== "Enviada") return "—";
        const r = respuestasDe(c);
        return (
          <span className="flex flex-col gap-0.5">
            <span className="whitespace-nowrap tabular-nums">
              {r.contestados.toLocaleString("es-CO")} de {c.total.toLocaleString("es-CO")}
            </span>
            {r.detalle.length > 0 && <span className={SUAVE_CLS}>{r.detalle.join(" · ")}</span>}
          </span>
        );
      },
    },
    {
      key: "plazo",
      header: "Plazo para responder",
      render: (c) => {
        const plazo = plazoDeFila(c);
        if (!plazo) return "—";
        return (
          <span className={PILAS_CLS}>
            {plazo.etiqueta && <Chip e={plazo.etiqueta} />}
            {plazo.texto && <span className={plazo.etiqueta ? SUAVE_CLS : ""}>{plazo.texto}</span>}
          </span>
        );
      },
    },
  ];
}

function CartasConUrl() {
  const version = UrlCartas.useVersion(useSearchParams().toString());
  return <Lista key={version} />;
}

function Lista() {
  const { sesion, cargando: cargandoSesion } = useSesion();
  const superAdmin = !!sesion?.usuario.esSuperAdmin;
  const router = useRouter();
  const params = useSearchParams();
  const [propio, setE] = useState<EstadoListaCartas>(() => listaDeParams(params));
  // La empresa solo la elige el SuperAdmin: una ?empresa= puesta a mano no viaja para nadie más.
  const e = superAdmin ? propio : { ...propio, empresa: null };

  const query = listaAParams(e).toString();
  useEffect(() => {
    // Mientras carga la sesión no se sabe si es SuperAdmin: no se escribe, para no borrar la empresa elegida.
    if (cargandoSesion) return;
    UrlCartas.registrar(query);
    if (query === new URLSearchParams(window.location.search).toString()) return;
    router.replace(query ? `/cartas?${query}` : "/cartas", { scroll: false });
  }, [cargandoSesion, query, router]);

  const clave = `cartas:${query}`;
  const lista = useCarga(clave, (signal) => cartasDp.listar(listaAFiltros(e), e.pagina, e.tamano, signal));
  const resumen = useCarga(`cartas-resumen:${e.empresa ?? ""}`, (signal) => cartasDp.resumen(e.empresa ?? undefined, signal));
  // Al refrescar la misma búsqueda se deja lo que ya se ve; el esqueleto es para una búsqueda distinta.
  const { datos: buenas, desactualizada } = useUltimaBuena(clave, lista);
  const datos = buenas ?? lista.datos;
  const filas = datos?.items ?? [];
  const total = datos?.total ?? 0;
  // Una página que ya no existe (se quitaron cartas, un enlace viejo) lleva a la última.
  if (lista.estado === "ready" && filas.length === 0 && total > 0 && e.pagina > 1) setE({ ...e, pagina: Math.max(1, Math.min(e.pagina - 1, Math.ceil(total / e.tamano))) });

  const { recargar: recargarLista } = lista;
  const { recargar: recargarResumen } = resumen;
  const recargar = useCallback(() => {
    recargarLista();
    recargarResumen();
  }, [recargarLista, recargarResumen]);
  useSondeo(lista.estado !== "loading" && resumen.estado !== "loading" && filas.some((c) => enCurso(c.estado)), recargar, 6000);

  const ruta = (id: string) => rutaCarta(id, query ? `/cartas?${query}` : null);
  const filtrada = hayFiltros(e);

  return (
    <section className="flex flex-col gap-4">
      <Encabezado
        titulo="Cartas a organismos"
        ilustracion="generacion-documental"
        descripcion="Los derechos de petición que le has enviado a cada organismo de tránsito, con sus comparendos y sus respuestas."
        acciones={
          !superAdmin && (
            <Link href="/bandeja" className={BOTON_PRIMARIO_CLS}>
              Armar cartas desde la bandeja
            </Link>
          )
        }
      />
      {superAdmin && <SelectorEmpresa etiquetaArriba textoVacio="Todas las empresas" valor={e.empresa} onCambio={(empresa) => setE({ ...e, empresa, pagina: 1 })} />}
      <TarjetasCartas resumen={resumen.datos} estado={e} onCambio={setE} />
      <FiltrosDeCartas estado={e} onCambio={setE} />
      {desactualizada && <AvisoDesactualizado texto="No se pudo actualizar la lista: lo que ves puede haber cambiado." onActualizar={recargar} />}
      <DataTable
        ariaLabel="Cartas a organismos"
        rows={filas}
        getRowKey={(c) => c.id}
        status={buenas ? "ready" : lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        onRowClick={(c) => router.push(ruta(c.id))}
        minWidth={1100}
        emptyContent={
          filtrada ? (
            <EstadoVacio
              className="border-0"
              titulo="Ninguna carta coincide"
              mensaje="Prueba con otra búsqueda o quita los filtros."
              acciones={[
                <button key="q" type="button" className={controlCls(false)} onClick={() => setE({ ...LISTA_POR_DEFECTO, empresa: e.empresa, tamano: e.tamano })}>
                  Ver todas las cartas
                </button>,
              ]}
            />
          ) : (
            <EstadoVacio
              className="border-0"
              titulo="Todavía no hay cartas"
              mensaje={superAdmin ? "Aparecen aquí cuando la empresa arma la primera." : "Elige comparendos en la bandeja y arma la primera: FLIT los junta por organismo."}
            />
          )
        }
        columns={columnas(ruta, superAdmin && !e.empresa)}
        pagination={{
          page: e.pagina,
          pageSize: e.tamano,
          totalCount: total,
          onPageChange: (pagina) => setE({ ...e, pagina }),
          onPageSizeChange: (tamano) => setE({ ...e, tamano, pagina: 1 }),
        }}
      />
    </section>
  );
}

/** DP 2.0 (S4.2): todas las cartas de la empresa, lo que pide atención primero. */
export default function Cartas() {
  return (
    <Requiere permiso={P.bandejaVer}>
      <Suspense fallback={<VehicleLoader label="Cargando…" />}>
        <CartasConUrl />
      </Suspense>
    </Requiere>
  );
}
