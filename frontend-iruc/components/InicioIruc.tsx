"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearFechaHora } from "@/lib/formato";
import { cargarInicio, diaColombia, diasEntre, listarCompanias, moverDia, sumarFilas, type CompaniaInicio, type DatosInicio, type OpcionesInicio } from "@/lib/inicio/api";
import {
  agruparPorCompania,
  agruparPorServicio,
  companiasSinConsultar,
  consultasPorDia,
  construirPendientes,
  diaDelMes,
  diasQueAlcanza,
  textoAlcanza,
  diasQueAlcanzaServicios,
  placasRepetidas,
  textoVariacion,
  ultimaConsultaPorCompania,
} from "@/lib/inicio/analisis";
import { useBloque } from "@/lib/inicio/useBloque";
import { OPCIONES_PERIODO_RESUMEN, errorDeRango, rangoDePeriodoResumen, type PeriodoResumen } from "@/lib/reportes/periodo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { PorUsuario } from "@/components/reportes/PorUsuario";
import { PeriodoTextoProvider, textoDePeriodo } from "@/components/inicio/PeriodoTexto";
import { WIZARD_INPUT, WIZARD_LABEL } from "@/components/catalogo/wizard-field-styles";
import { alcanzanPoco, fuenteInicio, porVencer, promedioDiarioFallos, type FuenteInicio } from "@/lib/inicio/fallos";
import { FallosCliente, ProveedoresAdmin, ProveedoresChips, TarjetasFallos } from "@/components/inicio/BloquesFallos";
import { AvisosEnviados, CuposPorVencer, EnviosProgramados, EnviosProgramadosFallidos, RecargasRecientesSuper } from "@/components/inicio/BloquesEnvios";
import { consulta as consultaPorDefecto } from "@/lib/consulta/api";
import { miCupo as miCupoPorDefecto, type MiCupoRepositorio } from "@/lib/habilitaciones/mi-cupo";
import { reportes as reportesPorDefecto } from "@/lib/reportes/api";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import { ReportesTabBar } from "@/components/reportes/ReportesTabBar";
import { FranjaParaAtender } from "@/components/inicio/FranjaParaAtender";
import {
  CompaniasActivas,
  CuposPorCompania,
  FilaFinanciera,
  IngresoCostoSemana,
  MargenPorServicio,
  QueSeConsulta,
  TablaCompanias,
  TopCompanias,
  type FilaCompaniaTabla,
} from "@/components/inicio/BloquesAdmin";
import { ComparacionMes, ConsultasPorDia, CupoPorServicio, GastoPorServicio, PlacasRepetidas, RecargasRecientes, TablaPorServicio, TopUsuarios, TuCupo } from "@/components/inicio/BloquesCliente";
import type { RegistroHistorial, ResultadoConsulta } from "@/lib/consulta/tipos";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

/** Mismo borde y fondo que las tarjetas de cifra de la plataforma (TarjetaMetrica). */
const PANEL = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";

const TONO: Record<ResultadoConsulta, StatusTone> = { Exitosa: "success", Fallida: "danger" };

const MONEDA = new Intl.NumberFormat("es-CO", {
  style: "currency",
  currency: "COP",
  maximumFractionDigits: 0,
});

// Columnas filtrables de «Últimas consultas»: el filtro actúa sobre todo el mes y luego se recortan las últimas.
const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "fecha", label: "Fecha", tipo: "fecha" },
  { id: "servicio", label: "Servicio", tipo: "texto" },
  { id: "usuario", label: "Consultado por", tipo: "texto" },
  {
    id: "resultado",
    label: "Resultado",
    tipo: "seleccion",
    opciones: (["Exitosa", "Fallida"] as const).map((v) => ({ value: v, label: v })),
  },
];
const ACCESORES = {
  columnas: {
    fecha: (r: RegistroHistorial) => r.fecha,
    servicio: (r: RegistroHistorial) => r.servicio,
    usuario: (r: RegistroHistorial) => r.nombreUsuario || "Usuario de la compañía",
    resultado: (r: RegistroHistorial) => r.resultado,
  },
  busqueda: (r: RegistroHistorial) => [r.servicio, r.nombreUsuario],
};

/** Periodos del Inicio: los atajos de Reportes, sin «Últimos 90 días» (el historial de ese tramo se recortaría). */
const OPCIONES_PERIODO_INICIO = OPCIONES_PERIODO_RESUMEN.filter((o) => o.value !== "90dias");

interface PeriodoElegido {
  periodo: PeriodoResumen;
  desde: string;
  hasta: string;
}
/** El Inicio abre en el mes en curso, como siempre. */
const PERIODO_INICIAL: PeriodoElegido = { periodo: "esteMes", desde: "", hasta: "" };

/** Cuántas consultas mostrar en el inicio. El historial completo está en «Historial». */
const ULTIMAS = 5;

const TEXTO_COLUMNA: Record<string, string> = {
  fecha: "Fecha",
  servicio: "Servicio",
  compania: "Compañía",
  usuario: "Consultado por",
  resultado: "Resultado",
  cobro: "Cobro",
};

export type VistaInicio = "resumen" | "consumo" | "fallos" | "companias" | "proveedores" | "cupo";

const TABS_CLIENTE = [
  { id: "resumen", label: "Resumen" },
  { id: "consumo", label: "Consumo" },
  { id: "fallos", label: "Fallos" },
];
const TABS_ADMIN_COMPANIA = [...TABS_CLIENTE, { id: "cupo", label: "Cupo y recargas" }];
const TABS_SUPER = [
  { id: "resumen", label: "Resumen" },
  { id: "companias", label: "Compañías" },
  { id: "proveedores", label: "Proveedores" },
  { id: "cupo", label: "Cupo y recargas" },
];

/**
 * Inicio de IRUC: cupo del ciclo, consultas de hoy, gasto del mes, fallidas, últimas consultas, consumo por servicio y
 * servicios disponibles. Todo sale de core-iruc: el cupo de `/servicios`, el historial y el reporte del cliente.
 */
export function InicioIruc({
  cargar = cargarInicio,
  companias = listarCompanias,
  superAdmin = false,
  verDinero = superAdmin,
  vistaInicial,
  miCupoRepo = miCupoPorDefecto,
  reportesRepo = reportesPorDefecto,
  historialRepo = consultaPorDefecto,
  fuente = fuenteInicio,
}: {
  cargar?: (companiaId?: string, opciones?: OpcionesInicio) => Promise<DatosInicio>;
  companias?: () => Promise<CompaniaInicio[]>;
  /** Solo el Super Admin ve todas las compañías y elige una en el selector. */
  superAdmin?: boolean;
  /** Quien ve dinero (administrador de la compañía y Super Admin): precios, saldo, recargas y consumo por usuario. */
  verDinero?: boolean;
  /** Pestaña con la que abre (`?vista=` de la URL). */
  vistaInicial?: string;
  miCupoRepo?: MiCupoRepositorio;
  reportesRepo?: Pick<ReportesRepositorio, "porUsuario">;
  historialRepo?: Pick<ConsultaRepositorio, "historial">;
  /** Fallos, envíos programados, avisos enviados y vencimientos (contratos nuevos de core-iruc). */
  fuente?: FuenteInicio;
}) {
  const router = useRouter();
  // «Mi cupo» es de la compañía de quien entra: el Super Admin no tiene una propia.
  const verMiCupo = verDinero && !superAdmin;
  const pestanas = superAdmin ? TABS_SUPER : verMiCupo ? TABS_ADMIN_COMPANIA : TABS_CLIENTE;
  const [vista, setVista] = useState<VistaInicio>(() => (pestanas.some((t) => t.id === vistaInicial) ? (vistaInicial as VistaInicio) : "resumen"));
  // Consumo carga el historial de 30 días: solo cuando la persona abre la pestaña (y se conserva después).
  const [consumoAbierto, setConsumoAbierto] = useState(vista === "consumo");
  // «Cupo y recargas» trae envíos y avisos: solo se piden al abrirla.
  const [cupoAbierto, setCupoAbierto] = useState(vista === "cupo");
  const cambiarVista = (id: string) => {
    setVista(id as VistaInicio);
    if (id === "consumo") setConsumoAbierto(true);
    if (id === "cupo") setCupoAbierto(true);
    const url = new URL(window.location.href);
    if (id === "resumen") url.searchParams.delete("vista");
    else url.searchParams.set("vista", id);
    window.history.replaceState(null, "", `${url.pathname}${url.search}${url.hash}`);
  };
  const [intento, setIntento] = useState(0);
  // Periodo del Inicio: `elegido` es lo que se edita; `aplicado` es lo que ya se pidió al servidor (solo cambia con un rango válido).
  const [elegido, setElegido] = useState<PeriodoElegido>(PERIODO_INICIAL);
  const [aplicado, setAplicado] = useState<PeriodoElegido>(PERIODO_INICIAL);
  const idPeriodo = useId();
  const esMesActual = aplicado.periodo === "esteMes";
  const rango = useMemo(() => {
    if (aplicado.periodo === "esteMes") return undefined;
    return aplicado.periodo === "propio" ? { desde: aplicado.desde, hasta: aplicado.hasta } : rangoDePeriodoResumen(aplicado.periodo);
  }, [aplicado]);
  const claveRango = rango ? `${rango.desde}_${rango.hasta}` : "mes";
  const tp = (texto: string) => textoDePeriodo(texto, esMesActual);
  const errorElegido = elegido.periodo === "propio" ? errorDeRango(elegido.desde, elegido.hasta) : "";
  const cambiarPeriodo = (siguiente: PeriodoElegido) => {
    setElegido(siguiente);
    if (siguiente.periodo !== "propio" || (siguiente.desde && siguiente.hasta && !errorDeRango(siguiente.desde, siguiente.hasta))) setAplicado(siguiente);
  };
  const elegirPeriodo = (periodo: PeriodoResumen) => {
    // Al pasar a «Personalizado» se parte del rango que ya se estaba viendo.
    if (periodo === "propio") cambiarPeriodo({ periodo, ...(rango ?? rangoDePeriodoResumen("esteMes")) });
    else cambiarPeriodo({ periodo, desde: "", hasta: "" });
  };
  // Compañía elegida en el selector del Super Admin; vacío = todas. Cambiarla vuelve a cargar el inicio.
  const [compania, setCompania] = useState("");
  const [opciones, setOpciones] = useState<CompaniaInicio[]>([]);
  const clave = `${intento}|${compania}|${claveRango}`;
  const [estado, setEstado] = useState<{ clave: string; datos: DatosInicio | null } | null>(null);

  useEffect(() => {
    let vigente = true;
    cargar(compania || undefined, {
      mesAnterior: true,
      actividadReciente: superAdmin,
      ...(rango ? { rango } : {}),
    })
      .then((datos) => vigente && setEstado({ clave, datos }))
      .catch(() => vigente && setEstado({ clave, datos: null }));
    return () => {
      vigente = false;
    };
  }, [cargar, clave, compania, verDinero, superAdmin, rango]);

  useEffect(() => {
    if (!superAdmin) return;
    let vigente = true;
    companias().then((lista) => vigente && setOpciones(lista));
    return () => {
      vigente = false;
    };
  }, [companias, superAdmin]);

  // Una compañía puede tener filas de habilitación con nombres distintos (cada una guarda el suyo). El nombre oficial
  // sale de la lista de compañías de Identidad, por tenant; si la compañía no está en esa lista, queda el guardado.
  const nombreOficial = useMemo(() => new Map(opciones.map((c) => [c.id, c.nombre])), [opciones]);
  const etiquetaCompania = (companiaId?: string, guardado?: string) => (companiaId && nombreOficial.get(companiaId)) || guardado;

  const actual = estado?.clave === clave ? estado : null;
  const datos = actual?.datos ?? null;
  const status: UiStatus = !actual ? "loading" : datos === null ? "error" : "ready";
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO });
  const delMes = useMemo(() => datos?.consultasDelMes ?? [], [datos]);
  const ultimas = useMemo(() => filtrarFilas(delMes, filtros.condiciones, filtros.busqueda, ACCESORES).slice(0, ULTIMAS), [delMes, filtros.condiciones, filtros.busqueda]);
  const columnasTabla: DataTableColumn<RegistroHistorial>[] = [
    {
      key: "fecha",
      header: encabezadoFiltrable(COLUMNAS_FILTRO, "fecha", filtros),
      render: (r) => formatearFechaHora(r.fecha),
    },
    {
      key: "servicio",
      header: encabezadoFiltrable(COLUMNAS_FILTRO, "servicio", filtros),
      render: (r) => <span className="font-semibold">{r.servicio}</span>,
    },
    // Solo el Super Admin ve de qué compañía es cada consulta; el resto solo ve la suya.
    ...(superAdmin
      ? [
          {
            key: "compania",
            header: "Compañía",
            render: (r: RegistroHistorial) => etiquetaCompania(r.companiaId, r.compania) ?? "—",
          },
        ]
      : []),
    {
      key: "usuario",
      header: encabezadoFiltrable(COLUMNAS_FILTRO, "usuario", filtros),
      render: (r) => r.nombreUsuario || "Usuario de la compañía",
    },
    {
      key: "resultado",
      header: encabezadoFiltrable(COLUMNAS_FILTRO, "resultado", filtros),
      render: (r) => <StatusBadge label={r.resultado} tone={TONO[r.resultado]} />,
    },
    {
      key: "cobro",
      header: "Cobro",
      render: (r) => (r.resultado === "Exitosa" ? "Descontada" : "No descontada"),
    },
  ];

  // Columnas elegibles de «Últimas consultas»; «Compañía» solo existe para el Super Admin.
  const opcionesColumnas = useMemo(
    () => columnasTabla.map((c) => ({ clave: c.key, texto: TEXTO_COLUMNA[c.key] })),
    // eslint-disable-next-line react-hooks/exhaustive-deps -- depende solo de si hay columna Compañía
    [superAdmin],
  );
  const clavesColumnas = useMemo(() => opcionesColumnas.map((c) => c.clave), [opcionesColumnas]);
  const columnasVisibles = useColumnasVisibles("inicio-ultimas", clavesColumnas, undefined, (ocultas) => ocultas.forEach((c) => filtros.quitarColumna(c)));
  const columnas = columnasTabla.filter((c) => columnasVisibles.esVisible(c.key));

  const cupo = useMemo(() => {
    if (!datos) return { total: 0, usado: 0 };
    return {
      total: datos.habilitaciones.reduce((s, h) => s + h.total, 0),
      usado: datos.habilitaciones.reduce((s, h) => s + h.usado, 0),
    };
  }, [datos]);

  const quedan = cupo.total - cupo.usado;
  const hoy = datos?.hoy ?? "";
  const primerDia = rango?.desde ?? (hoy ? `${hoy.slice(0, 8)}01` : "");
  const ultimoDia = rango?.hasta ?? hoy;
  // Días del periodo para el ritmo de consumo: el día del mes si es el mes en curso.
  const diasDelPeriodo = rango ? diasEntre(rango.desde, rango.hasta) : diaDelMes(hoy);

  // ---- Datos que ya llegan en la carga del inicio ----
  const filasMes = useMemo(() => datos?.filasMes ?? [], [datos]);
  const nombresServicio = useMemo(() => new Map((datos?.habilitaciones ?? []).map((h) => [h.id, h.nombre])), [datos]);
  const porServicio = useMemo(() => agruparPorServicio(filasMes, nombresServicio), [filasMes, nombresServicio]);
  const totalMes = useMemo(() => sumarFilas(filasMes), [filasMes]);
  const exitosasMes = useMemo(() => delMes.filter((r) => r.resultado === "Exitosa").length, [delMes]);

  const ayer = useMemo(() => {
    if (!datos || diaDelMes(hoy) <= 1) return null;
    const dia = moverDia(hoy, -1);
    // Si el periodo elegido no cubre ayer, no hay cifra que mostrar.
    if (dia < primerDia || dia > ultimoDia) return null;
    return delMes.filter((r) => diaColombia(r.fecha) === dia).length;
  }, [datos, delMes, hoy, primerDia, ultimoDia]);

  // ---- Bloques que cargan por su cuenta: si uno falla, los demás siguen ----
  const cargarCupo = useCallback(() => miCupoRepo.cupo().then((c) => c.servicios), [miCupoRepo]);
  const cargarRecargas = useCallback(() => miCupoRepo.recargas({ pagina: 1, tamano: 5 }).then((r) => r.filas), [miCupoRepo]);
  const cargarUsuarios = useCallback(() => reportesRepo.porUsuario({ desde: primerDia, hasta: ultimoDia }), [reportesRepo, primerDia, ultimoDia]);
  const cargarUltimos30 = useCallback(
    () =>
      historialRepo.historial({
        desde: moverDia(hoy, -29),
        hasta: hoy,
        companiaId: compania || undefined,
      }),
    [historialRepo, hoy, compania],
  );
  const cargarFallos = useCallback(() => fuente.fallos({ desde: moverDia(hoy, -29), hasta: hoy, tenantId: compania || undefined }, superAdmin), [fuente, hoy, compania, superAdmin]);
  const cargarEnvios = useCallback(() => fuente.envios(), [fuente]);
  const cargarAvisos = useCallback(() => fuente.avisos({ desde: moverDia(hoy, -89), hasta: hoy }), [fuente, hoy]);
  const cargarVence = useCallback(() => fuente.vencimientos(), [fuente]);
  const cupoB = useBloque(cargarCupo, "cupo", verMiCupo);
  // Fallos de los últimos 30 días: alimenta la pestaña «Fallos» o «Proveedores» y la base de «lo normal» de «Para atender».
  const fallosB = useBloque(cargarFallos, `fallos|${hoy}|${compania}`, Boolean(datos));
  const enviosB = useBloque(cargarEnvios, "envios", verMiCupo && cupoAbierto);
  const avisosB = useBloque(cargarAvisos, `avisos|${hoy}`, verMiCupo && cupoAbierto && Boolean(datos));
  const venceB = useBloque(cargarVence, "vencimientos", superAdmin && Boolean(datos));
  const cargarRecargasSuper = useCallback(
    () =>
      fuente.recargasRecientes({
        desde: moverDia(hoy, -29),
        hasta: hoy,
        tenantId: compania || undefined,
      }),
    [fuente, hoy, compania],
  );
  const cargarFallidos = useCallback(() => fuente.enviosFallidos({ desde: moverDia(hoy, -6), hasta: hoy }), [fuente, hoy]);
  const recargasSuperB = useBloque(cargarRecargasSuper, `recargas-super|${hoy}|${compania}`, superAdmin && cupoAbierto && Boolean(datos));
  const fallidosB = useBloque(cargarFallidos, `envios-fallidos|${hoy}`, superAdmin && cupoAbierto && Boolean(datos));
  // Una sola fuente por persona para «te alcanza»: quien ve «Mi cupo» usa el `alcanzaDias` del servidor (el mismo de
  // «Cupo por servicio»); quien no lo ve, el ritmo del mes. Así ninguna pantalla se contradice.
  const diasAlcanza = !datos ? null : verMiCupo ? (cupoB.datos ? diasQueAlcanzaServicios(cupoB.datos) : null) : diasQueAlcanza(quedan, exitosasMes, diasDelPeriodo);
  const recargasB = useBloque(cargarRecargas, "recargas", verMiCupo);
  const usuariosB = useBloque(cargarUsuarios, `usuarios|${hoy}|${claveRango}`, verMiCupo && Boolean(datos));
  const ultimos30B = useBloque(cargarUltimos30, `30|${hoy}|${compania}`, consumoAbierto && Boolean(datos));

  const puntosPorDia = useMemo(() => (ultimos30B.datos ? consultasPorDia(ultimos30B.datos, hoy, diaColombia) : null), [ultimos30B.datos, hoy]);
  const repetidas = useMemo(() => (ultimos30B.datos ? placasRepetidas(ultimos30B.datos) : null), [ultimos30B.datos]);

  // ---- Fallos de hoy y lo normal ----
  const fallosDeHoy = useMemo(() => (datos ? (datos.fallidasHoy ?? delMes.filter((r) => r.resultado === "Fallida" && diaColombia(r.fecha) === hoy).length) : 0), [datos, delMes, hoy]);
  const normalFallos = fallosB.datos && datos ? promedioDiarioFallos(fallosB.datos.totales, fallosDeHoy, datos.consultasHoy) : null;
  const fallidasRecientes = useMemo(() => delMes.filter((r) => r.resultado === "Fallida").slice(0, 10), [delMes]);
  const porVencerSuper = useMemo(() => (venceB.datos ? porVencer(venceB.datos.filas, hoy, compania || undefined) : []), [venceB.datos, hoy, compania]);

  // ---- Para atender ----
  const pendientes = useMemo(
    () =>
      datos
        ? construirPendientes({
            hoy,
            habilitaciones: datos.habilitaciones,
            cupoServicios: cupoB.datos,
            porCompania: superAdmin && !compania,
            nombreCompania: etiquetaCompania,
            puedeVerCupo: verMiCupo || superAdmin,
            superAdmin,
            // Sin la base de «lo normal» todavía cargando no se avisa: evita mostrar un aviso que luego cambia.
            fallosHoy: fallosB.status === "loading" ? null : { hoy: fallosDeHoy, normal: normalFallos },
            proveedores: superAdmin ? (fallosB.datos?.porProveedor ?? null) : null,
            vencenCompania: superAdmin
              ? porVencerSuper
                  .filter((v) => v.dias !== null && v.fin)
                  .map((v) => ({
                    id: v.id,
                    compania: etiquetaCompania(v.tenantId, v.cliente) ?? v.cliente,
                    servicio: v.servicioNombre,
                    dias: v.dias as number,
                    fin: v.fin!,
                  }))
              : null,
            alcanzanCompania:
              superAdmin && venceB.datos
                ? alcanzanPoco(venceB.datos.filas, compania || undefined).map((a) => ({
                    tenantId: a.tenantId,
                    compania: etiquetaCompania(a.tenantId, a.cliente) ?? a.cliente,
                    dias: a.dias,
                  }))
                : null,
          })
        : [],
    // eslint-disable-next-line react-hooks/exhaustive-deps -- etiquetaCompania depende de nombreOficial
    [datos, hoy, cupoB.datos, superAdmin, compania, verMiCupo, nombreOficial, fallosB.status, fallosB.datos, fallosDeHoy, normalFallos, porVencerSuper, venceB.datos],
  );

  // ---- Super Admin ----
  const porCompania = useMemo(() => agruparPorCompania(filasMes), [filasMes]);
  // Sin costo configurado (todo en 0 o sin dato) el margen sería igual al ingreso: no se pinta.
  const hayCosto = filasMes.reduce((suma, f) => suma + (f.costo ?? 0), 0) > 0;
  const cargarSerie = useCallback(
    () =>
      fuente.serieSemanal({
        desde: moverDia(hoy, -83),
        hasta: hoy,
        tenantId: compania || undefined,
      }),
    [fuente, hoy, compania],
  );
  const serieB = useBloque(cargarSerie, `serie|${hoy}|${compania}`, superAdmin && Boolean(datos) && hayCosto);
  const conocidas = useMemo(() => [...new Set([...opciones.map((c) => c.id), ...porCompania.map((c) => c.id)])], [opciones, porCompania]);
  const sinConsultarIds = useMemo(() => companiasSinConsultar(conocidas, datos?.activasUltimos14), [conocidas, datos]);
  const ultimaPorCompania = useMemo(() => ultimaConsultaPorCompania(delMes, diaColombia), [delMes]);
  const filasCompanias = useMemo<FilaCompaniaTabla[]>(() => {
    const con = new Map(porCompania.map((c) => [c.id, c]));
    const todas = compania
      ? porCompania
      : conocidas.map(
          (id) =>
            con.get(id) ?? {
              id,
              nombre: nombreOficial.get(id) ?? "Compañía",
              consultas: 0,
              exitosas: 0,
              fallidas: 0,
              ingreso: 0,
              costo: null,
              margen: null,
            },
        );
    return todas
      .map((c) => ({
        ...c,
        ultimo: ultimaPorCompania.get(c.id),
        sinConsultar: sinConsultarIds ? sinConsultarIds.includes(c.id) : null,
      }))
      .sort((a, b) => b.ingreso - a.ingreso || a.nombre.localeCompare(b.nombre, "es"));
  }, [porCompania, conocidas, compania, ultimaPorCompania, sinConsultarIds, nombreOficial]);
  const etiquetaFila = (f: { id: string; nombre: string }) => etiquetaCompania(f.id, f.nombre) ?? f.nombre;

  const irACupo = () => cambiarVista("cupo");
  // No hay detalle por compañía: «Ver compañía» la elige en el selector y lleva a su Resumen.
  const verCompania = (id: string) => {
    setCompania(id);
    cambiarVista("resumen");
  };
  const irAReportes = () => router.push("/reportes");

  const listaHabilitaciones = datos?.habilitaciones ?? [];
  const ultimasConsultas = (
    <section aria-labelledby="titulo-ultimas" className={PANEL}>
      <h2 id="titulo-ultimas" className="mb-1 text-base font-semibold">
        Últimas consultas
      </h2>
      <p className="mb-3 text-sm text-[color:var(--di-text-tertiary)]">Las fallidas quedan registradas, pero no se cobran.</p>
      <div className="mb-3 flex justify-end">
        <SelectorColumnas columnas={opcionesColumnas} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
      </div>
      {delMes.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">{tp("Todavía no hay consultas este mes.")}</p>
      ) : ultimas.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">Ninguna consulta coincide con los filtros elegidos.</p>
      ) : (
        <DataTable ariaLabel="Últimas consultas" columns={columnas} rows={ultimas} getRowKey={(r) => r.id} />
      )}
      <div className="mt-3">
        <Button variant="secondary" onClick={() => router.push("/historial")}>
          Ver historial completo
        </Button>
      </div>
    </section>
  );
  const consumoPorServicio = (
    <section aria-labelledby="titulo-consumo" className={PANEL}>
      <h2 id="titulo-consumo" className="mb-3 text-base font-semibold">
        Consumo por servicio
      </h2>
      {listaHabilitaciones.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">No hay servicios habilitados.</p>
      ) : (
        <ul className="flex flex-col gap-4">
          {listaHabilitaciones.map((h, i) => {
            const pct = h.total > 0 ? Math.round((h.usado / h.total) * 100) : 0;
            const agotado = h.total > 0 && h.usado >= h.total;
            return (
              <li key={`${h.id}-${i}`} className="flex min-w-0 flex-col gap-1.5">
                <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-0.5">
                  <span className="min-w-0 break-words text-sm font-semibold text-[color:var(--di-text-primary)]">
                    {h.nombre}
                    {superAdmin && etiquetaCompania(h.companiaId, h.cliente) && (
                      <span className="ml-2 font-normal text-[color:var(--di-text-secondary)]">· {etiquetaCompania(h.companiaId, h.cliente)}</span>
                    )}
                  </span>
                  <span className="text-sm text-[color:var(--di-text-secondary)]">
                    <strong className="text-[color:var(--di-text-primary)]">{h.usado}</strong> de {h.total} · {Math.min(100, pct)} % usado
                  </span>
                </div>
                <BarraProgreso etiqueta={h.nombre} valor={h.usado} maximo={h.total} textoValor={`${h.usado} de ${h.total}`} />
                <span className="text-xs text-[color:var(--di-text-tertiary)]">
                  {agotado ? "Cupo agotado: las consultas se rechazan hasta la recarga." : `Quedan ${h.total - h.usado} consultas de este servicio.`}
                </span>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
  const serviciosDisponibles = (
    <section aria-labelledby="titulo-servicios" className={`${PANEL} self-start`}>
      <h2 id="titulo-servicios" className="mb-3 text-base font-semibold">
        Servicios disponibles
      </h2>
      {listaHabilitaciones.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">Tu compañía no tiene servicios habilitados.</p>
      ) : (
        <ul className="flex flex-col gap-1">
          {listaHabilitaciones.map((h, i) => {
            const agotado = h.total > 0 && h.usado >= h.total;
            return (
              <li key={`${h.id}-${i}`} className="flex min-w-0 items-start gap-3 rounded-[7px] px-2 py-2.5 hover:bg-[color:var(--di-surface-sunken)]">
                <span aria-hidden="true" className={`mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full ${agotado ? "bg-[color:var(--di-danger)]" : "bg-[color:var(--di-success)]"}`} />
                <div className="flex min-w-0 flex-col">
                  <span className="break-words text-sm font-semibold leading-snug text-[color:var(--di-text-primary)]">{h.nombre}</span>
                  {superAdmin && etiquetaCompania(h.companiaId, h.cliente) && (
                    <span className="break-words text-xs text-[color:var(--di-text-secondary)]">{etiquetaCompania(h.companiaId, h.cliente)}</span>
                  )}
                  <span className="text-xs text-[color:var(--di-text-tertiary)]">{agotado ? "Cupo agotado" : `${h.total - h.usado} consultas disponibles`}</span>
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );

  return (
    <section aria-labelledby="titulo-inicio" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-inicio"
        aria-labelledby="titulo-inicio"
        titulo="Inicio de IRUC"
        descripcion={tp("Cupo del ciclo, consultas del mes y servicios disponibles")}
        icono="consulta-placa"
        acciones={
          <div className="flex flex-wrap items-end justify-end gap-3">
            {superAdmin && opciones.length > 0 && (
              <div className="w-64">
                <SearchableSelect
                  label="Compañía"
                  options={opciones.map((c) => ({ value: c.id, label: c.nombre }))}
                  value={compania}
                  defaultLabel="Todas las compañías"
                  onChange={(v) => setCompania(v)}
                />
              </div>
            )}
            <Button onClick={() => router.push("/consulta")} disabled={status !== "ready"}>
              Nueva consulta
            </Button>
          </div>
        }
      />

      <form aria-label="Periodo del inicio" className="flex flex-wrap items-end gap-3" onSubmit={(e) => e.preventDefault()}>
        <div className="flex w-56 flex-col gap-1">
          <span className={WIZARD_LABEL}>Periodo</span>
          <SearchableSelect label="Periodo" hideLabel options={OPCIONES_PERIODO_INICIO} value={elegido.periodo} onChange={(v) => elegirPeriodo(v as PeriodoResumen)} />
        </div>
        {elegido.periodo === "propio" && (
          <>
            <div className="flex flex-col gap-1">
              <label htmlFor={`${idPeriodo}-desde`} className={WIZARD_LABEL}>
                Desde
              </label>
              <input
                id={`${idPeriodo}-desde`}
                type="date"
                className={WIZARD_INPUT}
                value={elegido.desde}
                max={elegido.hasta || undefined}
                onChange={(e) => cambiarPeriodo({ ...elegido, desde: e.target.value })}
              />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor={`${idPeriodo}-hasta`} className={WIZARD_LABEL}>
                Hasta
              </label>
              <input
                id={`${idPeriodo}-hasta`}
                type="date"
                className={WIZARD_INPUT}
                value={elegido.hasta}
                min={elegido.desde || undefined}
                onChange={(e) => cambiarPeriodo({ ...elegido, hasta: e.target.value })}
              />
            </div>
          </>
        )}
        {errorElegido ? (
          <div className="basis-full">
            <InlineAlert tone="error">{errorElegido}</InlineAlert>
          </div>
        ) : null}
      </form>

      <PeriodoTextoProvider esMesActual={esMesActual}>
        <UiStateBoundary status={status} errorMessage="No se pudo cargar el inicio." onRetry={() => setIntento((n) => n + 1)}>
          {datos && (
            <>
              <FranjaParaAtender
                titulo={superAdmin ? "Para llamar hoy" : "Para atender"}
                pendientes={pendientes}
                onAccion={(p) => (p.accion?.destino === "compania" && p.accion.companiaId ? verCompania(p.accion.companiaId) : p.accion && cambiarVista(p.accion.destino))}
              />

              <ReportesTabBar tabs={pestanas} activeId={vista} onChange={cambiarVista} ariaLabel="Secciones del inicio" />

              <div role="tabpanel" aria-label={pestanas.find((t) => t.id === vista)?.label} className="flex flex-col gap-4">
                {vista === "resumen" && (
                  <>
                    <div className={METRICAS_GRID_CLS}>
                      <TarjetaMetrica
                        etiqueta="Cupo usado"
                        cifra={`${cupo.usado} de ${cupo.total}`}
                        icono="consulta-placa"
                        pie={diasAlcanza ? `Quedan ${quedan} · ${textoAlcanza(diasAlcanza)}` : `Quedan ${quedan} consultas del ciclo`}
                      />
                      <TarjetaMetrica etiqueta="Consultas hoy" cifra={datos.consultasHoy} icono="rapido" pie={ayer === null ? "Exitosas y fallidas" : `Ayer fueron ${ayer}`} />
                      <TarjetaMetrica
                        etiqueta={tp("Gasto del mes")}
                        cifra={MONEDA.format(datos.gastoDelMes)}
                        icono="reportes"
                        pie={
                          (verDinero && tp(textoVariacion(datos.gastoDelMes, datos.mesAnterior?.ingreso) ?? "")) ||
                          (superAdmin && !compania ? "Lo que pagan las compañías" : "Lo que paga la compañía en consultas")
                        }
                      />
                      <TarjetaMetrica
                        etiqueta={tp("Fallidas del mes")}
                        cifra={datos.fallidasDelMes}
                        icono="historial-placa"
                        pie="Quedan registradas; no se cobran"
                        pendiente={datos.fallidasDelMes > 0}
                      />
                    </div>

                    {superAdmin && filasMes.length > 0 && (
                      <>
                        <FilaFinanciera filas={porServicio} total={totalMes} anterior={datos.mesAnterior} hayCosto={hayCosto} />
                        <div className="grid gap-4 lg:grid-cols-2">
                          <TopCompanias companias={porCompania} etiqueta={etiquetaFila} />
                          <QueSeConsulta filas={porServicio} />
                        </div>
                        <ProveedoresChips status={fallosB.status} datos={fallosB.datos} prohibido={fallosB.prohibido} onReintentar={fallosB.reintentar} />
                        {!compania && (
                          <CompaniasActivas
                            activas={porCompania.filter((c) => c.consultas > 0).length}
                            totales={opciones.length > 0 ? conocidas.length : null}
                            sinConsultar={sinConsultarIds ? sinConsultarIds.length : null}
                            onVer={() => cambiarVista("companias")}
                          />
                        )}
                      </>
                    )}

                    {verMiCupo && (
                      <div className="grid gap-4 lg:grid-cols-2">
                        <GastoPorServicio filas={porServicio} />
                        <TuCupo
                          global={{ quedan, total: cupo.total, dias: diasAlcanza, hoy }}
                          cupo={{
                            status: cupoB.status,
                            servicios: cupoB.datos ?? [],
                            reintentar: cupoB.reintentar,
                            prohibido: cupoB.prohibido,
                          }}
                          recargas={recargasB.datos}
                          onVer={irACupo}
                        />
                      </div>
                    )}

                    <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
                      <div className="flex min-w-0 flex-col gap-4">
                        {ultimasConsultas}
                        {consumoPorServicio}
                        {verMiCupo && <TopUsuarios status={usuariosB.status} datos={usuariosB.datos} limite={3} onReintentar={usuariosB.reintentar} onVerTodos={() => cambiarVista("consumo")} />}
                      </div>
                      {serviciosDisponibles}
                    </div>
                  </>
                )}

                {vista === "consumo" && (
                  <>
                    <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
                      <ConsultasPorDia status={ultimos30B.status} puntos={puntosPorDia} recortado={Boolean(ultimos30B.datos?.recortado)} onReintentar={ultimos30B.reintentar} />
                      <ComparacionMes actual={totalMes} anterior={datos.mesAnterior} verDinero={verDinero} />
                    </div>
                    <TablaPorServicio filas={porServicio} verDinero={verDinero} />
                    {verMiCupo && (
                      <div className="grid gap-4 lg:grid-cols-2">
                        <TopUsuarios status={usuariosB.status} datos={usuariosB.datos} limite={5} conOtros onReintentar={usuariosB.reintentar} />
                        <PlacasRepetidas status={ultimos30B.status} repetidas={repetidas} onReintentar={ultimos30B.reintentar} />
                      </div>
                    )}
                    {/* El detalle de cada persona vive aquí: antes estaba en el Resumen de Reportes. */}
                    {verMiCupo && <PorUsuario repo={reportesRepo} rango={{ desde: primerDia, hasta: ultimoDia }} />}
                    <div>
                      <Button variant="secondary" onClick={irAReportes}>
                        Ver en Reportes
                      </Button>
                    </div>
                  </>
                )}

                {vista === "fallos" && !superAdmin && (
                  <>
                    <TarjetasFallos fallidasDelMes={datos.fallidasDelMes} total={totalMes} anterior={datos.mesAnterior} fallosHoy={fallosDeHoy} normal={normalFallos} />
                    <FallosCliente
                      status={fallosB.status}
                      datos={fallosB.datos}
                      prohibido={fallosB.prohibido}
                      onReintentar={fallosB.reintentar}
                      nombreServicio={(codigo) => nombresServicio.get(codigo) ?? codigo}
                      recientes={fallidasRecientes}
                      onVerHistorial={() => router.push("/historial")}
                    />
                  </>
                )}

                {vista === "proveedores" && superAdmin && <ProveedoresAdmin status={fallosB.status} datos={fallosB.datos} prohibido={fallosB.prohibido} onReintentar={fallosB.reintentar} />}

                {vista === "companias" && superAdmin && (
                  <>
                    <TablaCompanias filas={filasCompanias} hoy={hoy} etiqueta={etiquetaFila} hayCosto={hayCosto} />
                    {hayCosto && <MargenPorServicio filas={porServicio} />}
                    {hayCosto && <IngresoCostoSemana status={serieB.status} datos={serieB.datos} onReintentar={serieB.reintentar} hoy={hoy} />}
                  </>
                )}

                {vista === "cupo" && verMiCupo && (
                  <>
                    <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)]">
                      <TuCupo
                        global={{ quedan, total: cupo.total, dias: diasAlcanza, hoy }}
                        cupo={{
                          status: cupoB.status,
                          servicios: cupoB.datos ?? [],
                          reintentar: cupoB.reintentar,
                          prohibido: cupoB.prohibido,
                        }}
                        recargas={recargasB.datos}
                        onVer={irACupo}
                      />
                      <CupoPorServicio status={cupoB.status} servicios={cupoB.datos ?? []} hoy={hoy} onReintentar={cupoB.reintentar} prohibido={cupoB.prohibido} />
                    </div>
                    <RecargasRecientes status={recargasB.status} recargas={recargasB.datos ?? []} onReintentar={recargasB.reintentar} prohibido={recargasB.prohibido} onVerTodas={irAReportes} />
                    <EnviosProgramados
                      status={enviosB.status}
                      datos={enviosB.datos?.programaciones ?? []}
                      prohibido={enviosB.prohibido}
                      onReintentar={enviosB.reintentar}
                      onAdministrar={irAReportes}
                    />
                    <AvisosEnviados status={avisosB.status} datos={avisosB.datos} prohibido={avisosB.prohibido} onReintentar={avisosB.reintentar} />
                  </>
                )}

                {vista === "cupo" && superAdmin && (
                  <>
                    <CuposPorVencer
                      onVerCompania={verCompania}
                      status={venceB.status}
                      filas={porVencerSuper}
                      truncado={Boolean(venceB.datos?.truncado)}
                      prohibido={venceB.prohibido}
                      onReintentar={venceB.reintentar}
                      etiqueta={(f) => etiquetaCompania(f.tenantId, f.cliente) ?? f.cliente}
                    />
                    <RecargasRecientesSuper
                      status={recargasSuperB.status}
                      datos={recargasSuperB.datos}
                      prohibido={recargasSuperB.prohibido}
                      onReintentar={recargasSuperB.reintentar}
                      etiqueta={(id, cliente) => etiquetaCompania(id, cliente) ?? cliente}
                    />
                    <EnviosProgramadosFallidos
                      status={fallidosB.status}
                      datos={
                        compania && fallidosB.datos
                          ? {
                              ...fallidosB.datos,
                              programaciones: fallidosB.datos.programaciones.filter((e) => e.tenantId === compania),
                              total: fallidosB.datos.programaciones.filter((e) => e.tenantId === compania).length,
                            }
                          : fallidosB.datos
                      }
                      prohibido={fallidosB.prohibido}
                      onReintentar={fallidosB.reintentar}
                      etiqueta={(id, cliente) => etiquetaCompania(id, cliente) ?? cliente}
                      onVerCompania={verCompania}
                    />
                  </>
                )}

                {vista === "cupo" && superAdmin && <CuposPorCompania habilitaciones={datos.habilitaciones} etiqueta={(h) => etiquetaCompania(h.companiaId, h.cliente) ?? h.cliente ?? "—"} />}
              </div>
            </>
          )}
        </UiStateBoundary>
      </PeriodoTextoProvider>
    </section>
  );
}
