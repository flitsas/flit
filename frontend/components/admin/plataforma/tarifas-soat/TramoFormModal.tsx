"use client";

import { useEffect, useId, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import type { AvisoError } from "@/components/admin/montos-anuales/textos";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { codigoError } from "@/lib/api/admin-ot-tarifario";
import { actualizarTramoSoat, crearTramoSoat, type SoatBand } from "@/lib/api/admin-plataforma-tarifas-soat";
import { groupThousands } from "@/lib/format/currency";
import { describirCruce, describirErrorTramo, leerCilindraje, TRAMO_CON_TARIFAS, TRAMO_NO_EXISTE } from "./tramos-ui";

type Campo = "codigo" | "nombre" | "desde" | "hasta";
type Valores = Record<Campo, string> & { sinTope: boolean };
type Textos = Partial<Record<Campo, string>>;

const CODIGO = /^[A-Z0-9_]{1,40}$/;
const CODIGO_INVALIDO = "Usa solo mayúsculas, números y guion bajo, máximo 40.";
const NOMBRE_VACIO = "Escribe el nombre.";
const NOMBRE_LARGO = "El nombre admite máximo 80 caracteres.";
const NOMBRE_INVALIDO = "Usa máximo 80 caracteres, sin tabulaciones ni saltos de línea.";
const LIMITE_INVALIDO = "Escribe un número entero de 0 a 99.999, sin puntos ni comas.";
const RANGO_INVERTIDO = "Debe ser igual o mayor que Desde.";

/** Errores del servidor que van junto a su campo. */
const ERRORES_CAMPO = new Map<string, [Campo, string]>([
  ["tramo_duplicado", ["codigo", "Ya existe un tramo con ese código, activo o inactivo."]],
  ["codigo_invalido", ["codigo", CODIGO_INVALIDO]],
  ["nombre_obligatorio", ["nombre", NOMBRE_VACIO]],
  ["nombre_invalido", ["nombre", NOMBRE_INVALIDO]],
  ["rango_invalido", ["hasta", RANGO_INVERTIDO]],
]);

const valoresDe = (tramo?: SoatBand): Valores => ({
  codigo: tramo?.code ?? "",
  nombre: tramo?.name ?? "",
  desde: tramo ? String(tramo.minCc) : "",
  hasta: tramo && tramo.maxCc !== null ? String(tramo.maxCc) : "",
  sinTope: tramo !== undefined && tramo.maxCc === null,
});
const limitesDe = (tramo: SoatBand) => {
  const { desde, hasta, sinTope } = valoresDe(tramo);
  return { desde, hasta, sinTope };
};

/** Lo escrito, con los límites leídos. */
function leer(v: Valores) {
  return {
    code: v.codigo.toUpperCase(),
    name: v.nombre.trim(),
    minCc: leerCilindraje(v.desde),
    maxCc: v.sinTope ? null : leerCilindraje(v.hasta),
  };
}

function validar(v: Valores, edita: boolean, limitesFijos: boolean): Textos {
  const { code, name, minCc, maxCc } = leer(v);
  const errores: Textos = {};
  if (!edita && !code.trim()) errores.codigo = "Escribe el código.";
  else if (!edita && !CODIGO.test(code)) errores.codigo = CODIGO_INVALIDO;
  if (!name) errores.nombre = NOMBRE_VACIO;
  else if (name.length > 80) errores.nombre = NOMBRE_LARGO;
  else if (/\p{Cc}/u.test(name)) errores.nombre = NOMBRE_INVALIDO;
  if (limitesFijos) return errores;
  if (minCc === null) errores.desde = "Escribe desde qué cilindraje aplica.";
  else if (minCc === "invalido") errores.desde = LIMITE_INVALIDO;
  if (v.sinTope) return errores;
  // Vacío no equivale a «Sin tope»: olvidar el dato no debe crear un tramo abierto.
  if (maxCc === null) errores.hasta = "Escribe hasta qué cilindraje aplica o marca Sin tope.";
  else if (maxCc === "invalido") errores.hasta = LIMITE_INVALIDO;
  else if (typeof minCc === "number" && maxCc < minCc) errores.hasta = RANGO_INVERTIDO;
  return errores;
}

/** Alta y edición de un tramo de cilindraje (HU #15300 §5.4). */
export function TramoFormModal({
  tramo,
  tramos,
  onClose,
  onGuardado,
  onRecargar,
  onCerrarYRecargar,
}: {
  tramo?: SoatBand;
  /** Para reconocer con cuál se cruza. */
  tramos: readonly SoatBand[];
  onClose: () => void;
  onGuardado: (guardado: SoatBand) => void;
  /** Vuelve a leer los tramos sin cerrar el modal. */
  onRecargar: () => Promise<SoatBand[]>;
  onCerrarYRecargar: () => void;
}) {
  const id = useId();
  /** Datos guardados con los que se compara; cambian al recargar. */
  const [base, setBase] = useState(tramo);
  const [valores, setValores] = useState<Valores>(() => valoresDe(tramo));
  const [errores, setErrores] = useState<Textos>({});
  const [actuales, setActuales] = useState<Textos>({});
  const [general, setGeneral] = useState<AvisoError | null>(null);
  const [limitesFijos, setLimitesFijos] = useState(tramo?.hasTariffs ?? false);
  const [ocupado, setOcupado] = useState(false);
  const [cerrando, setCerrando] = useState(false);
  const [foco, setFoco] = useState<{ id: string } | null>(null);
  const origenRef = useRef<Element | null>(null);

  useEffect(() => {
    const el = foco && document.getElementById(foco.id);
    el?.focus();
    // `focus` solo asegura el campo: su etiqueta y su mensaje también deben verse.
    el?.parentElement?.scrollIntoView?.({ block: "nearest" });
  }, [foco]);

  const enfocar = (parte: Campo | "principal" | "cancelar" | "seguir") => setFoco({ id: `${id}-${parte}` });
  const inicial = valoresDe(base);
  const conCambios = (Object.keys(inicial) as (keyof Valores)[]).some((c) => inicial[c] !== valores[c]);
  const yaNoExiste = general === TRAMO_NO_EXISTE;
  const debeRecargar = general?.recargar === true && !yaNoExiste;

  function cambiar(cambio: Partial<Valores>) {
    if (ocupado) return;
    setValores((v) => ({ ...v, ...cambio }));
    setErrores((e) => ({
      ...e,
      ...Object.fromEntries(Object.keys(cambio).map((c) => [c === "sinTope" ? "hasta" : c, undefined])),
    }));
    if (!general?.recargar) setGeneral(null);
  }

  function pedirCierre() {
    if (!conCambios) return onClose();
    if (cerrando) return seguir();
    origenRef.current = document.activeElement;
    setCerrando(true);
    enfocar("seguir");
  }

  function seguir() {
    setCerrando(false);
    const origen = origenRef.current;
    // «Cancelar» se desmonta mientras se pregunta: vuelve a enfocarse por su id.
    if (origen instanceof HTMLElement && origen.id !== `${id}-cancelar` && origen.isConnected) origen.focus();
    else enfocar("cancelar");
  }

  function fijarLimites(guardado: SoatBand) {
    setValores((v) => ({ ...v, ...limitesDe(guardado) }));
    setErrores((e) => ({ nombre: e.nombre }));
    setLimitesFijos(true);
    setGeneral(TRAMO_CON_TARIFAS);
  }

  async function guardar(e: FormEvent) {
    e.preventDefault();
    if (ocupado || general?.recargar) return;
    const invalidos = validar(valores, base !== undefined, limitesFijos);
    setErrores(invalidos);
    setGeneral(null);
    const primero = (["codigo", "nombre", "desde", "hasta"] as const).find((c) => invalidos[c]);
    if (primero) return enfocar(primero);
    const { code, name, minCc, maxCc } = leer(valores);
    if (typeof minCc !== "number" || maxCc === "invalido") return;
    if (base && name === base.name && minCc === base.minCc && maxCc === base.maxCc) {
      return setGeneral({ texto: "No hay cambios por guardar." });
    }
    setOcupado(true);
    try {
      onGuardado(
        base
          ? await actualizarTramoSoat(base.id, { name, minCc, maxCc, isActive: base.isActive, rowVersion: base.rowVersion })
          : await crearTramoSoat({ code, name, minCc, maxCc }),
      );
    } catch (err) {
      setOcupado(false);
      const codigo = codigoError(err) ?? "";
      const deCampo = ERRORES_CAMPO.get(codigo);
      if (deCampo) {
        setErrores({ [deCampo[0]]: deCampo[1] });
        enfocar(deCampo[0]);
      } else if (codigo === "tramo_con_tarifas" && base) {
        fijarLimites(base);
      } else if (codigo === "tramo_traslapado") {
        const aviso = describirErrorTramo(err);
        setGeneral({ ...aviso, nota: describirCruce(tramos, { id: base?.id, minCc, maxCc }) });
        enfocar("desde");
      } else {
        const aviso = describirErrorTramo(err);
        setGeneral(aviso.recargar && aviso !== TRAMO_NO_EXISTE ? { ...aviso, nota: "Lo que escribiste se conserva." } : aviso);
      }
    }
  }

  async function recargar() {
    if (!base) return;
    setOcupado(true);
    try {
      const nuevo = (await onRecargar()).find((t) => t.id === base.id);
      if (!nuevo) return setGeneral(TRAMO_NO_EXISTE);
      const antes = valoresDe(base);
      const ahora = valoresDe(nuevo);
      const limitesCambiaron = nuevo.maxCc !== base.maxCc;
      // Lo que no se tocó toma el valor del servidor: guardarlo como estaba desharía el cambio de la otra persona.
      setValores((v) => ({
        codigo: v.codigo,
        nombre: v.nombre === antes.nombre ? ahora.nombre : v.nombre,
        desde: v.desde === antes.desde ? ahora.desde : v.desde,
        ...(v.hasta === antes.hasta && v.sinTope === antes.sinTope
          ? { hasta: ahora.hasta, sinTope: ahora.sinTope }
          : { hasta: v.hasta, sinTope: v.sinTope }),
      }));
      setActuales({
        nombre: nuevo.name === base.name ? undefined : nuevo.name,
        desde: nuevo.minCc === base.minCc ? undefined : groupThousands(ahora.desde),
        hasta: limitesCambiaron ? (nuevo.maxCc === null ? "Sin tope" : groupThousands(ahora.hasta)) : undefined,
      });
      setBase(nuevo);
      if (nuevo.hasTariffs) fijarLimites(nuevo);
      else {
        setLimitesFijos(false);
        setGeneral(null);
      }
      enfocar("principal");
    } catch {
      setGeneral({ texto: "No se pudieron cargar los tramos de cilindraje.", recargar: true });
    } finally {
      setOcupado(false);
    }
  }

  const campo = (nombre: Campo, etiqueta: string, opciones: OpcionesCampo = {}) => (
    <CampoTexto
      id={`${id}-${nombre}`}
      etiqueta={etiqueta}
      valor={valores[nombre]}
      onChange={(texto) => cambiar({ [nombre]: texto })}
      error={errores[nombre]}
      actual={actuales[nombre]}
      soloLectura={ocupado}
      {...opciones}
    />
  );

  return (
    <Modal
      open
      onClose={pedirCierre}
      busy={ocupado}
      size="md"
      title={tramo ? "Editar tramo" : "Nuevo tramo"}
      footer={
        <div className="flex flex-col gap-3">
          {general && <InlineAlert tone="error">{[general.texto, general.nota].filter(Boolean).join(" ")}</InlineAlert>}
          {cerrando ? (
            <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
              <p id={`${id}-pregunta`} className="text-sm font-medium">
                Tienes cambios sin guardar.
              </p>
              <div className="flex flex-wrap justify-end gap-2">
                <Button id={`${id}-seguir`} variant="secondary" aria-describedby={`${id}-pregunta`} onClick={seguir}>
                  Seguir editando
                </Button>
                <Button variant="alerta" onClick={onClose}>
                  Descartar cambios
                </Button>
              </div>
            </div>
          ) : (
            <div className="flex flex-wrap justify-end gap-2">
              <Button id={`${id}-cancelar`} variant="secondary" onClick={pedirCierre} disabled={ocupado}>
                Cancelar
              </Button>
              {/* Un solo botón que cambia de acción: así conserva el foco. */}
              <Button
                id={`${id}-principal`}
                type={general?.recargar ? "button" : "submit"}
                form={`${id}-form`}
                cargando={ocupado}
                onClick={yaNoExiste ? onCerrarYRecargar : debeRecargar ? () => void recargar() : undefined}
              >
                {yaNoExiste ? "Cerrar y recargar" : debeRecargar ? "Recargar" : "Guardar"}
              </Button>
            </div>
          )}
        </div>
      }
    >
      <form id={`${id}-form`} onSubmit={(e) => void guardar(e)} noValidate className="flex flex-col gap-4">
        <p className={HINT_CLS}>Los campos con * son obligatorios.</p>
        {campo("codigo", "Código", {
          obligatorio: true,
          soloLectura: ocupado || tramo !== undefined,
          ayuda: "Mayúsculas, números y guion bajo. No se puede cambiar después.",
          onBlur: () => {
            if (!tramo) setValores((v) => ({ ...v, codigo: v.codigo.toUpperCase() }));
          },
        })}
        {campo("nombre", "Nombre", { obligatorio: true, enfocar: tramo !== undefined })}
        <fieldset className="flex min-w-0 flex-col gap-3" aria-describedby={limitesFijos ? `${id}-fijos` : undefined}>
          <legend className="mb-2 text-sm font-semibold text-[color:var(--di-heading)]">Límites</legend>
          {limitesFijos && general !== TRAMO_CON_TARIFAS && (
            <p id={`${id}-fijos`} className={HINT_CLS}>
              {TRAMO_CON_TARIFAS.texto}
            </p>
          )}
          <div className="grid gap-x-6 gap-y-4 sm:grid-cols-2">
            {campo("desde", "Desde (cc)", {
              obligatorio: true,
              numerico: true,
              soloLectura: ocupado || limitesFijos,
              ayuda: "Los dos límites están incluidos.",
            })}
            {campo("hasta", "Hasta (cc)", {
              numerico: true,
              soloLectura: ocupado || limitesFijos,
              deshabilitado: valores.sinTope,
              valor: valores.sinTope ? "" : valores.hasta,
              ayuda: valores.sinTope ? "No aplica: el tramo no tiene tope." : undefined,
            })}
          </div>
          <div>
            <label className="flex min-h-10 w-fit cursor-pointer items-center gap-2 text-sm">
              <input
                type="checkbox"
                checked={valores.sinTope}
                disabled={limitesFijos}
                onChange={(e) => cambiar({ sinTope: e.target.checked })}
                aria-describedby={`${id}-tope`}
                className="h-4 w-4 accent-[color:var(--color-flit-brand)]"
              />
              Sin tope
            </label>
            <p id={`${id}-tope`} className={HINT_CLS}>
              Cubre desde ese cilindraje en adelante.
            </p>
            <p role="status" className="sr-only">
              {valores.sinTope ? "Hasta no aplica." : ""}
            </p>
          </div>
        </fieldset>
      </form>
    </Modal>
  );
}

interface OpcionesCampo {
  valor?: string;
  obligatorio?: boolean;
  soloLectura?: boolean;
  deshabilitado?: boolean;
  numerico?: boolean;
  /** Recibe el foco al abrir el modal. */
  enfocar?: boolean;
  ayuda?: string;
  onBlur?: () => void;
}

/** Sin `maxLength`: recortaría un pegado sin avisar. */
function CampoTexto({
  id,
  etiqueta,
  valor = "",
  onChange,
  onBlur,
  error,
  actual,
  ayuda,
  obligatorio = false,
  soloLectura = false,
  deshabilitado = false,
  numerico = false,
  enfocar = false,
}: OpcionesCampo & {
  id: string;
  etiqueta: string;
  onChange: (texto: string) => void;
  error?: string;
  /** Valor que tiene ahora el servidor, si cambió. */
  actual?: string;
}) {
  const lineas: [string, ReactNode, string][] = [];
  if (error) lineas.push(["error", error, FIELD_ERROR_CLS]);
  if (actual) lineas.push(["actual", `Valor actual: ${actual}`, HINT_CLS]);
  if (ayuda) lineas.push(["ayuda", ayuda, HINT_CLS]);
  return (
    <div className="min-w-0">
      <label htmlFor={id} className={LABEL_CLS}>
        {etiqueta}
        {obligatorio && <span aria-hidden="true"> *</span>}
      </label>
      <input
        id={id}
        type="text"
        inputMode={numerico ? "numeric" : undefined}
        autoComplete="off"
        value={valor}
        onChange={(e) => onChange(e.target.value)}
        onBlur={onBlur}
        aria-required={obligatorio || undefined}
        readOnly={soloLectura}
        disabled={deshabilitado}
        data-autofocus={enfocar || undefined}
        aria-invalid={Boolean(error)}
        aria-describedby={lineas.map(([parte]) => `${id}-${parte}`).join(" ") || undefined}
        className={`${INPUT_CLS} disabled:cursor-not-allowed disabled:opacity-60 ${error ? INPUT_ERROR_CLS : ""}`}
      />
      {lineas.map(([parte, texto, clase]) => (
        <p key={parte} id={`${id}-${parte}`} role={parte === "error" ? "alert" : undefined} className={`${clase} [overflow-wrap:anywhere]`}>
          {texto}
        </p>
      ))}
    </div>
  );
}
