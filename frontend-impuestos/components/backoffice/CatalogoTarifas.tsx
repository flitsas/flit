"use client";

import { useEffect, useId, useState, type ReactNode } from "react";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { iconoComo } from "@flit/ui/iconoComo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { useSesion } from "@/components/ImpuestosShell";
import {
  AYUDA_CLS,
  BOTON_REINTENTAR_CLS,
  CABECERA_TABLA_CLS,
  CABECERA_TABLA_ESTILO,
  CAMPO_CLS,
  CAMPO_INVALIDO_CLS,
  CELDA_TABLA_CLS,
  CONTENEDOR_TABLA_CLS,
  ETIQUETA_CLS,
  FILA_TABLA_CLS,
  TARJETA_CLS,
  TEXTO_SECUNDARIO_CLS,
} from "@/components/comun/estilos";
import {
  ERRORES_TARIFAS,
  aniosCatalogo,
  guardarCatalogoTarifas,
  obtenerCatalogoTarifas,
  validarCatalogoTarifas,
  type CatalogoTarifas,
  type CatalogoTarifasEntrada,
} from "@/lib/backoffice/tarifas";
import { hrefConEmpresa, useEmpresaSeleccionada } from "@/lib/empresaSeleccionada";
import { mensajeErrorFijo } from "@/lib/errores";
import { formatoFecha } from "@/lib/liquidaciones/formato";
import { PERMISOS, tienePermiso } from "@/lib/sesion";

const IconoTarifas = iconoComo("pesos");

/** Secciones del backoffice del Super Admin: compañías (aprovisionamiento) y catálogo global de tarifas (G1). */
const SECCIONES_BACKOFFICE = [
  { href: "/backoffice/empresas", label: "Compañías" },
  { href: "/backoffice/tarifas", label: "Catálogo de tarifas" },
] as const;

/** Pestañas por ruta del backoffice (forma `PESTANAS_LISTA_CLS` + `pestanaClass` del kit): enlaces con aria-current. */
export function PestanasBackoffice() {
  const pathname = usePathname() ?? "";
  const { empresa } = useEmpresaSeleccionada();
  return (
    <nav aria-label="Secciones del backoffice">
      <ul className={PESTANAS_LISTA_CLS}>
        {SECCIONES_BACKOFFICE.map((s) => {
          const activa = pathname === s.href || pathname.startsWith(`${s.href}/`);
          return (
            <li key={s.href}>
              <Link href={hrefConEmpresa(s.href, empresa)} aria-current={activa ? "page" : undefined} className={pestanaClass(activa)}>
                {s.label}
              </Link>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}

// El borrador guarda lo digitado como texto: un número a medio escribir no se pierde ni se convierte en 0.
interface BorradorTramo {
  clave: number;
  avaluoDesde: string;
  avaluoHasta: string;
  tarifaMilaje: string;
  fuente: string;
}
interface BorradorBeneficio {
  clave: number;
  codigo: string;
  descripcion: string;
  porcentaje: string;
  fuente: string;
}
interface Borrador {
  tarifas: BorradorTramo[];
  beneficios: BorradorBeneficio[];
  ipc: { optimista: string; base: string; conservador: string };
  depreciacion: string;
}

let siguienteClave = 1;
const nuevaClave = () => siguienteClave++;
const texto = (n: number | null | undefined) => (typeof n === "number" && Number.isFinite(n) ? String(n) : "");

function borradorDe(c: CatalogoTarifas): Borrador {
  return {
    tarifas: (c.tarifas ?? []).map((t) => ({
      clave: nuevaClave(),
      avaluoDesde: texto(t.avaluoDesde),
      avaluoHasta: texto(t.avaluoHasta),
      tarifaMilaje: texto(t.tarifaMilaje),
      fuente: t.fuente ?? "",
    })),
    beneficios: (c.beneficios ?? []).map((b) => ({
      clave: nuevaClave(),
      codigo: b.codigo ?? "",
      descripcion: b.descripcion ?? "",
      porcentaje: texto(b.porcentaje),
      fuente: b.fuente ?? "",
    })),
    ipc: { optimista: texto(c.ipc?.optimista), base: texto(c.ipc?.base), conservador: texto(c.ipc?.conservador) },
    depreciacion: texto(c.depreciacion),
  };
}

/** Número del borrador: null si está vacío, no es finito o sale de [minimo, maximo] (null = sin límite). */
function numero(v: string, minimo: number | null = 0, maximo: number | null = null): number | null {
  if (!v.trim()) return null;
  const n = Number(v);
  if (!Number.isFinite(n)) return null;
  if (minimo !== null && n < minimo) return null;
  if (maximo !== null && n > maximo) return null;
  return n;
}

/**
 * Valida el borrador antes del PUT. Primero los números de los tramos (TARIFA_INVALIDA), luego la fuente de tramos y
 * beneficios (FUENTE_REQUERIDA) y por último los demás valores (VALOR_INVALIDO). Devuelve los campos inválidos para
 * marcarlos con aria-invalid; el servidor vuelve a validar todo.
 */
function validarBorrador(b: Borrador): { entrada: CatalogoTarifasEntrada } | { codigo: string; campos: Set<string> } {
  const tarifaMala = new Set<string>();
  const sinFuente = new Set<string>();
  const otroMalo = new Set<string>();
  const tarifas = b.tarifas.map((t, i) => {
    const desde = numero(t.avaluoDesde);
    const hasta = t.avaluoHasta.trim() ? numero(t.avaluoHasta) : null;
    const milaje = numero(t.tarifaMilaje);
    if (desde === null) tarifaMala.add(`tramo-${i}-desde`);
    if (t.avaluoHasta.trim() && (hasta === null || (desde !== null && hasta <= desde))) tarifaMala.add(`tramo-${i}-hasta`);
    if (milaje === null) tarifaMala.add(`tramo-${i}-milaje`);
    if (!t.fuente.trim()) sinFuente.add(`tramo-${i}-fuente`);
    return { avaluoDesde: desde ?? 0, avaluoHasta: hasta, tarifaMilaje: milaje ?? 0, fuente: t.fuente.trim() };
  });
  const beneficios = b.beneficios.map((x, i) => {
    const porcentaje = numero(x.porcentaje, 0, 100);
    if (!x.codigo.trim()) otroMalo.add(`beneficio-${i}-codigo`);
    if (!x.descripcion.trim()) otroMalo.add(`beneficio-${i}-descripcion`);
    if (porcentaje === null) otroMalo.add(`beneficio-${i}-porcentaje`);
    if (!x.fuente.trim()) sinFuente.add(`beneficio-${i}-fuente`);
    return { codigo: x.codigo.trim(), descripcion: x.descripcion.trim(), porcentaje: porcentaje ?? 0, fuente: x.fuente.trim() };
  });
  const ipc = {
    optimista: numero(b.ipc.optimista, null),
    base: numero(b.ipc.base, null),
    conservador: numero(b.ipc.conservador, null),
  };
  (["optimista", "base", "conservador"] as const).forEach((k) => {
    if (ipc[k] === null) otroMalo.add(`ipc-${k}`);
  });
  const depreciacion = numero(b.depreciacion, 0, 1);
  if (depreciacion === null) otroMalo.add("depreciacion");

  if (tarifaMala.size) return { codigo: "TARIFA_INVALIDA", campos: tarifaMala };
  if (sinFuente.size) return { codigo: "FUENTE_REQUERIDA", campos: sinFuente };
  if (otroMalo.size) return { codigo: "VALOR_INVALIDO", campos: otroMalo };
  return {
    entrada: {
      tarifas,
      beneficios,
      ipc: { optimista: ipc.optimista ?? 0, base: ipc.base ?? 0, conservador: ipc.conservador ?? 0 },
      depreciacion: depreciacion ?? 0,
    },
  };
}

type Carga = { tipo: "cargando" } | { tipo: "error"; mensaje: string } | { tipo: "listo"; catalogo: CatalogoTarifas };
type Aviso = { tono: "success" | "error"; texto: string } | null;

const CELDA_CAMPO_CLS = `${CAMPO_CLS} ${CAMPO_INVALIDO_CLS} h-9 min-w-[8rem] text-sm`;

/**
 * /backoffice/tarifas (G1, contrato impuestos.v1.yaml 1.4.0): catálogo global de tarifas y beneficios de una vigencia,
 * solo Super Admin. Selector de año; tabla editable de tramos (avalúo desde/hasta, tarifa por mil, fuente) y de
 * beneficios; IPC por escenario y depreciación. «Guardar» (PUT) deja el catálogo sin validar; «Validar» (POST …/validar)
 * lo marca validado y pinta el resultado. Cuatro estados: cargando, error con Reintentar, vacío (literal CATALOGO_VACIO
 * con «Agregar tramo») y lleno.
 */
export function CatalogoTarifasBackoffice() {
  const router = useRouter();
  const { sesion } = useSesion();
  const puede = tienePermiso(sesion, PERMISOS.backofficeVer) && sesion?.esSuperAdmin === true;
  const sinAcceso = sesion !== null && !puede;
  const id = useId();
  const [anios] = useState(() => aniosCatalogo(new Date().getFullYear()));
  const [anio, setAnio] = useState(() => new Date().getFullYear() + 1);
  const [intento, setIntento] = useState(0);
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [borrador, setBorrador] = useState<Borrador | null>(null);
  const [sucio, setSucio] = useState(false);
  const [invalidos, setInvalidos] = useState<Set<string>>(new Set());
  const [aviso, setAviso] = useState<Aviso>(null);
  const [ocupado, setOcupado] = useState<"guardar" | "validar" | null>(null);

  useEffect(() => {
    if (sinAcceso) router.replace("/403?code=SIN_PERMISO");
  }, [sinAcceso, router]);

  useEffect(() => {
    if (!puede) return;
    const controller = new AbortController();
    obtenerCatalogoTarifas(anio, controller.signal).then(
      (catalogo) => {
        if (controller.signal.aborted) return;
        setCarga({ tipo: "listo", catalogo });
        setBorrador(borradorDe(catalogo));
        setSucio(false);
        setInvalidos(new Set());
      },
      (e: unknown) => {
        if (!controller.signal.aborted) setCarga({ tipo: "error", mensaje: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.", ERRORES_TARIFAS) });
      },
    );
    return () => controller.abort();
  }, [puede, anio, intento]);

  if (!sesion || !puede) return null;

  const releer = () => {
    setCarga({ tipo: "cargando" });
    setAviso(null);
    setIntento((n) => n + 1);
  };

  const editar = (cambio: (b: Borrador) => Borrador) => {
    setBorrador((b) => (b ? cambio(b) : b));
    setSucio(true);
    setAviso(null);
  };

  const errorId = `${id}-error`;
  const ayudaValidarId = `${id}-ayuda-validar`;
  // aria-describedby solo mientras el mensaje existe: nunca apunta a un id ausente.
  const propsCampo = (campo: string) =>
    invalidos.has(campo) ? { "aria-invalid": true as const, ...(aviso?.tono === "error" ? { "aria-describedby": errorId } : {}) } : { "aria-invalid": false as const };

  async function guardar() {
    if (!borrador || ocupado) return;
    const r = validarBorrador(borrador);
    if ("codigo" in r) {
      setInvalidos(r.campos);
      setAviso({ tono: "error", texto: ERRORES_TARIFAS[r.codigo] });
      return;
    }
    setInvalidos(new Set());
    setAviso(null);
    setOcupado("guardar");
    try {
      const catalogo = await guardarCatalogoTarifas(anio, r.entrada);
      setCarga({ tipo: "listo", catalogo });
      setBorrador(borradorDe(catalogo));
      setSucio(false);
      setAviso({ tono: "success", texto: `Catálogo ${anio} guardado. Queda sin validar.` });
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se guardó el catálogo. Intenta de nuevo.", ERRORES_TARIFAS) });
    } finally {
      setOcupado(null);
    }
  }

  async function validar() {
    if (sucio || ocupado) return;
    setAviso(null);
    setOcupado("validar");
    try {
      const catalogo = await validarCatalogoTarifas(anio);
      setCarga({ tipo: "listo", catalogo });
      setBorrador(borradorDe(catalogo));
      setAviso({ tono: "success", texto: `Catálogo ${anio} validado.` });
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se validó el catálogo. Intenta de nuevo.", ERRORES_TARIFAS) });
    } finally {
      setOcupado(null);
    }
  }

  const agregarTramo = () =>
    editar((b) => ({ ...b, tarifas: [...b.tarifas, { clave: nuevaClave(), avaluoDesde: "", avaluoHasta: "", tarifaMilaje: "", fuente: "" }] }));
  const agregarBeneficio = () =>
    editar((b) => ({ ...b, beneficios: [...b.beneficios, { clave: nuevaClave(), codigo: "", descripcion: "", porcentaje: "", fuente: "" }] }));

  let contenido: ReactNode;
  if (carga.tipo === "cargando" || (carga.tipo === "listo" && !borrador)) contenido = <VehicleLoader label="Cargando catálogo de tarifas…" />;
  else if (carga.tipo === "error")
    contenido = (
      <InlineAlert
        tone="error"
        title="No se pudo cargar el catálogo"
        action={
          <button type="button" className={BOTON_REINTENTAR_CLS} onClick={releer}>
            Reintentar
          </button>
        }
      >
        {carga.mensaje}
      </InlineAlert>
    );
  else {
    const { catalogo } = carga;
    const b = borrador as Borrador;
    const tramo = (i: number, cambio: Partial<BorradorTramo>) =>
      editar((x) => ({ ...x, tarifas: x.tarifas.map((t, j) => (j === i ? { ...t, ...cambio } : t)) }));
    const beneficio = (i: number, cambio: Partial<BorradorBeneficio>) =>
      editar((x) => ({ ...x, beneficios: x.beneficios.map((t, j) => (j === i ? { ...t, ...cambio } : t)) }));

    contenido = (
      <div className="flex flex-col gap-5">
        <div className="flex flex-wrap items-center gap-2">
          <span {...etiquetaKit(catalogo.validado ? "success" : "warning")}>
            <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
            {catalogo.validado ? "Validado" : "Sin validar"}
          </span>
          {catalogo.validado && (catalogo.validadoPor || catalogo.validadoEn) ? (
            <span className={TEXTO_SECUNDARIO_CLS}>
              {[catalogo.validadoPor ? `Por ${catalogo.validadoPor}` : null, catalogo.validadoEn ? formatoFecha(catalogo.validadoEn) : null].filter(Boolean).join(" · ")}
            </span>
          ) : null}
        </div>

        <section aria-labelledby={`${id}-tramos`} className="flex flex-col gap-3">
          <h3 id={`${id}-tramos`} className="text-sm font-semibold text-flit-primary">
            Tramos por rango de avalúo
          </h3>
          {b.tarifas.length === 0 ? (
            <EstadoVacio
              nivelTitulo={4}
              icono={<IconoTarifas className="h-7 w-7" aria-hidden="true" strokeWidth={1.5} />}
              titulo={ERRORES_TARIFAS.CATALOGO_VACIO}
              acciones={[
                <Button key="agregar" variant="secondary" size="sm" onClick={agregarTramo}>
                  Agregar tramo
                </Button>,
              ]}
            />
          ) : (
            <>
              <div className={CONTENEDOR_TABLA_CLS}>
                <table aria-label={`Tramos de tarifa ${anio}`} className="w-full min-w-[760px] border-collapse text-sm">
                  <thead>
                    <tr>
                      {["Avalúo desde", "Avalúo hasta", "Tarifa por mil", "Fuente", "Acción"].map((t) => (
                        <th key={t} scope="col" className={CABECERA_TABLA_CLS} style={CABECERA_TABLA_ESTILO}>
                          {t}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {b.tarifas.map((t, i) => (
                      <tr key={t.clave} className={FILA_TABLA_CLS}>
                        <td className={CELDA_TABLA_CLS}>
                          <input
                            type="number"
                            inputMode="decimal"
                            min={0}
                            aria-label={`Avalúo desde del tramo ${i + 1}`}
                            value={t.avaluoDesde}
                            onChange={(e) => tramo(i, { avaluoDesde: e.target.value })}
                            className={`${CELDA_CAMPO_CLS} tabular-nums`}
                            {...propsCampo(`tramo-${i}-desde`)}
                          />
                        </td>
                        <td className={CELDA_TABLA_CLS}>
                          <input
                            type="number"
                            inputMode="decimal"
                            min={0}
                            aria-label={`Avalúo hasta del tramo ${i + 1}`}
                            placeholder="Sin tope"
                            value={t.avaluoHasta}
                            onChange={(e) => tramo(i, { avaluoHasta: e.target.value })}
                            className={`${CELDA_CAMPO_CLS} tabular-nums`}
                            {...propsCampo(`tramo-${i}-hasta`)}
                          />
                        </td>
                        <td className={CELDA_TABLA_CLS}>
                          <input
                            type="number"
                            inputMode="decimal"
                            min={0}
                            step="any"
                            aria-label={`Tarifa por mil del tramo ${i + 1}`}
                            value={t.tarifaMilaje}
                            onChange={(e) => tramo(i, { tarifaMilaje: e.target.value })}
                            className={`${CELDA_CAMPO_CLS} tabular-nums`}
                            {...propsCampo(`tramo-${i}-milaje`)}
                          />
                        </td>
                        <td className={CELDA_TABLA_CLS}>
                          <input
                            type="text"
                            maxLength={200}
                            aria-label={`Fuente del tramo ${i + 1}`}
                            value={t.fuente}
                            onChange={(e) => tramo(i, { fuente: e.target.value })}
                            className={CELDA_CAMPO_CLS}
                            {...propsCampo(`tramo-${i}-fuente`)}
                          />
                        </td>
                        <td className={CELDA_TABLA_CLS}>
                          <Button
                            variant="ghost"
                            size="sm"
                            aria-label={`Quitar tramo ${i + 1}`}
                            onClick={() => editar((x) => ({ ...x, tarifas: x.tarifas.filter((_, j) => j !== i) }))}
                          >
                            Quitar
                          </Button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className={AYUDA_CLS}>«Avalúo hasta» vacío significa sin tope. La tarifa es por mil del avalúo.</p>
              <div>
                <Button variant="secondary" size="sm" onClick={agregarTramo}>
                  Agregar tramo
                </Button>
              </div>
            </>
          )}
        </section>

        <section aria-labelledby={`${id}-beneficios`} className="flex flex-col gap-3">
          <h3 id={`${id}-beneficios`} className="text-sm font-semibold text-flit-primary">
            Beneficios
          </h3>
          {b.beneficios.length === 0 ? (
            <p className={TEXTO_SECUNDARIO_CLS}>Sin beneficios para {anio}.</p>
          ) : (
            <div className={CONTENEDOR_TABLA_CLS}>
              <table aria-label={`Beneficios ${anio}`} className="w-full min-w-[760px] border-collapse text-sm">
                <thead>
                  <tr>
                    {["Código", "Descripción", "Porcentaje", "Fuente", "Acción"].map((t) => (
                      <th key={t} scope="col" className={CABECERA_TABLA_CLS} style={CABECERA_TABLA_ESTILO}>
                        {t}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {b.beneficios.map((x, i) => (
                    <tr key={x.clave} className={FILA_TABLA_CLS}>
                      <td className={CELDA_TABLA_CLS}>
                        <input
                          type="text"
                          maxLength={40}
                          aria-label={`Código del beneficio ${i + 1}`}
                          value={x.codigo}
                          onChange={(e) => beneficio(i, { codigo: e.target.value })}
                          className={CELDA_CAMPO_CLS}
                          {...propsCampo(`beneficio-${i}-codigo`)}
                        />
                      </td>
                      <td className={CELDA_TABLA_CLS}>
                        <input
                          type="text"
                          maxLength={200}
                          aria-label={`Descripción del beneficio ${i + 1}`}
                          value={x.descripcion}
                          onChange={(e) => beneficio(i, { descripcion: e.target.value })}
                          className={CELDA_CAMPO_CLS}
                          {...propsCampo(`beneficio-${i}-descripcion`)}
                        />
                      </td>
                      <td className={CELDA_TABLA_CLS}>
                        <input
                          type="number"
                          inputMode="decimal"
                          min={0}
                          max={100}
                          step="any"
                          aria-label={`Porcentaje del beneficio ${i + 1}`}
                          value={x.porcentaje}
                          onChange={(e) => beneficio(i, { porcentaje: e.target.value })}
                          className={`${CELDA_CAMPO_CLS} tabular-nums`}
                          {...propsCampo(`beneficio-${i}-porcentaje`)}
                        />
                      </td>
                      <td className={CELDA_TABLA_CLS}>
                        <input
                          type="text"
                          maxLength={200}
                          aria-label={`Fuente del beneficio ${i + 1}`}
                          value={x.fuente}
                          onChange={(e) => beneficio(i, { fuente: e.target.value })}
                          className={CELDA_CAMPO_CLS}
                          {...propsCampo(`beneficio-${i}-fuente`)}
                        />
                      </td>
                      <td className={CELDA_TABLA_CLS}>
                        <Button
                          variant="ghost"
                          size="sm"
                          aria-label={`Quitar beneficio ${i + 1}`}
                          onClick={() => editar((y) => ({ ...y, beneficios: y.beneficios.filter((_, j) => j !== i) }))}
                        >
                          Quitar
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <div>
            <Button variant="secondary" size="sm" onClick={agregarBeneficio}>
              Agregar beneficio
            </Button>
          </div>
        </section>

        <fieldset className="flex flex-col gap-3">
          <legend className="mb-2 text-sm font-semibold text-flit-primary">Supuestos de la proyección</legend>
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            {(
              [
                ["optimista", "IPC escenario optimista"],
                ["base", "IPC escenario base"],
                ["conservador", "IPC escenario conservador"],
              ] as const
            ).map(([k, etiqueta]) => (
              <div key={k} className="flex flex-col gap-1">
                <label htmlFor={`${id}-ipc-${k}`} className={ETIQUETA_CLS}>
                  {etiqueta}
                </label>
                <input
                  id={`${id}-ipc-${k}`}
                  type="number"
                  inputMode="decimal"
                  step="any"
                  value={b.ipc[k]}
                  onChange={(e) => editar((x) => ({ ...x, ipc: { ...x.ipc, [k]: e.target.value } }))}
                  className={`${CAMPO_CLS} ${CAMPO_INVALIDO_CLS} tabular-nums`}
                  {...propsCampo(`ipc-${k}`)}
                />
              </div>
            ))}
            <div className="flex flex-col gap-1">
              <label htmlFor={`${id}-depreciacion`} className={ETIQUETA_CLS}>
                Depreciación anual del avalúo
              </label>
              <input
                id={`${id}-depreciacion`}
                type="number"
                inputMode="decimal"
                min={0}
                max={1}
                step="any"
                value={b.depreciacion}
                onChange={(e) => editar((x) => ({ ...x, depreciacion: e.target.value }))}
                className={`${CAMPO_CLS} ${CAMPO_INVALIDO_CLS} tabular-nums`}
                {...propsCampo("depreciacion")}
              />
            </div>
          </div>
          <p className={AYUDA_CLS}>IPC y depreciación van como fracción, p. ej. 0.08.</p>
        </fieldset>

        <div className="flex flex-wrap items-center justify-end gap-2">
          {sucio ? (
            <p id={ayudaValidarId} className={AYUDA_CLS}>
              Guarda los cambios antes de validar.
            </p>
          ) : null}
          <Button
            variant="secondary"
            size="sm"
            onClick={() => void validar()}
            disabled={sucio || ocupado === "guardar"}
            cargando={ocupado === "validar"}
            aria-describedby={sucio ? ayudaValidarId : undefined}
          >
            Validar
          </Button>
          <Button size="sm" onClick={() => void guardar()} disabled={ocupado === "validar"} cargando={ocupado === "guardar"}>
            Guardar
          </Button>
        </div>
      </div>
    );
  }

  return (
    <>
      <CabeceraModulo titulo="Catálogo de tarifas" icono="pesos" descripcion="Tarifas y beneficios por vigencia que usa la proyección del impuesto" />
      <PestanasBackoffice />
      <section aria-label="Catálogo de tarifas" className={`${TARJETA_CLS} flex flex-col gap-4`}>
        <div className="flex flex-col gap-1 sm:max-w-[12rem]">
          <label htmlFor={`${id}-anio`} className={ETIQUETA_CLS}>
            Año
          </label>
          <select
            id={`${id}-anio`}
            value={anio}
            onChange={(e) => {
              setAnio(Number(e.target.value));
              setBorrador(null);
              releer();
            }}
            className={CAMPO_CLS}
          >
            {anios.map((a) => (
              <option key={a} value={a}>
                {a}
              </option>
            ))}
          </select>
        </div>
        {aviso ? (
          <div id={aviso.tono === "error" ? errorId : undefined}>
            <InlineAlert tone={aviso.tono}>{aviso.texto}</InlineAlert>
          </div>
        ) : null}
        <div>{contenido}</div>
      </section>
    </>
  );
}
