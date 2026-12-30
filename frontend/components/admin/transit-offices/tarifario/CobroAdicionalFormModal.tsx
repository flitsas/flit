"use client";

import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent, type ReactNode } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import { SelectorSegmentado } from "@flit/ui/SelectorSegmentado";
import {
  etiquetaCanonico,
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { SearchableSelect } from "@/components/atom/SearchableSelect";
import {
  actualizarCobroAdicional,
  codigoError,
  crearCobroAdicional,
  esSinPermiso,
  type AplicaCobro,
  type DatosCobro,
  type OtAdditionalCharge,
  type TipoValorCobro,
} from "@/lib/api/admin-ot-tarifario";
import { listVehicleTariffClasses } from "@/lib/api/admin-plataforma-clases-tarifario";
import { CampoPesos, CampoPorcentaje } from "./CampoPesos";
import { APLICA, errorCobro, TIPO_VALOR, TODAS_LAS_CLASES } from "./columnas-cobros";
import { interpretarPesos } from "./interpretar-pesos";
import { interpretarPorcentaje, textoPorcentaje } from "./interpretar-porcentaje";
import { useCarga } from "./useCarga";

/** Lo escrito en el formulario; el importe y el porcentaje, como texto. */
interface Valores {
  concepto: string;
  aplica: AplicaCobro;
  tramites: string;
  /** Vacío = todas. */
  clase: string;
  tipoValor: TipoValorCobro;
  importe: string;
  porcentaje: string;
  observacion: string;
}
type Campo = keyof Valores;
type Errores = Partial<Record<Campo | "general", string>>;

const MAXIMOS = { concepto: 120, tramites: 300, observacion: 500 };
const CONCEPTO_VACIO = "Escribe el concepto.";
const CLASE_NO_DISPONIBLE = "Esa clase ya no está disponible. Elige otra.";
/** Aún no hay cobro que recargar: basta con volver a enviarlo. */
const CONFLICTO_AL_CREAR = "El tarifario cambió mientras guardabas. Inténtalo de nuevo.";
const AYUDA_VALOR = "Si no lo conoces, déjalo vacío y se mostrará «Valor por confirmar».";

const valoresDe = (cobro: OtAdditionalCharge | null): Valores => ({
  concepto: cobro?.concept ?? "",
  aplica: cobro?.applies ?? "SI",
  tramites: cobro?.proceduresText ?? "",
  clase: cobro?.vehicleTariffClassId ?? "",
  tipoValor: cobro?.valueType ?? "FIJO",
  importe: cobro?.amountCop == null ? "" : String(cobro.amountCop),
  porcentaje: cobro?.rate == null ? "" : textoPorcentaje(cobro.rate),
  observacion: cobro?.observation ?? "",
});

/** Campo donde se escribe el valor; `null` si con lo elegido no se escribe. */
function campoDeValor({ aplica, tipoValor }: Valores): "importe" | "porcentaje" | null {
  if (aplica === "NO_APLICA" || tipoValor === "SEGUN_LIQUIDACION") return null;
  return tipoValor === "PORCENTAJE_AVALUO" ? "porcentaje" : "importe";
}

/** Lee el formulario: los datos que se envían o los errores de cada campo. */
function leer(v: Valores): { datos: DatosCobro } | { errores: Errores } {
  const errores: Errores = {};
  if (!v.concepto.trim()) errores.concepto = CONCEPTO_VACIO;
  for (const campo of ["concepto", "tramites", "observacion"] as const) {
    if (v[campo].trim().length > MAXIMOS[campo]) errores[campo] = `Usa hasta ${MAXIMOS[campo]} caracteres.`;
  }
  const campo = campoDeValor(v);
  const importe = campo === "importe" ? interpretarPesos(v.importe) : null;
  const tasa = campo === "porcentaje" ? interpretarPorcentaje(v.porcentaje) : null;
  if (importe?.tipo === "error") errores.importe = importe.mensaje;
  if (tasa?.tipo === "error") errores.porcentaje = tasa.mensaje;
  if (Object.keys(errores).length > 0) return { errores };
  return {
    datos: {
      concept: v.concepto.trim(),
      applies: v.aplica,
      proceduresText: v.tramites.trim() || null,
      vehicleTariffClassId: v.clase || null,
      valueType: v.tipoValor,
      amountCop: importe?.tipo === "valido" ? importe.valor : null,
      rate: tasa?.tipo === "valido" ? tasa.valor : null,
      observation: v.observacion.trim() || null,
    },
  };
}

/** Errores del servidor que van junto a su campo. */
function erroresDeCampo(codigo: string | null, valores: Valores): Errores | null {
  switch (codigo) {
    case "concepto_obligatorio":
      return { concepto: CONCEPTO_VACIO };
    case "concepto_reservado":
      return { concepto: "La retención en la fuente no se registra aquí: la calcula la cotización." };
    case "aplica_invalido":
      return { aplica: "Indica si el cobro aplica." };
    case "tipo_valor_invalido":
      return { tipoValor: "Elige el tipo de valor." };
    case "clase_desconocida":
      return { clase: CLASE_NO_DISPONIBLE };
    case "valor_invalido": {
      const campo = campoDeValor(valores);
      return campo && { [campo]: "Escribe un valor válido o déjalo vacío." };
    }
    default:
      return null;
  }
}

/** Errores generales que en un archivo se dicen de otra forma. */
const GENERALES = new Map([
  ["texto_demasiado_largo", "Un texto supera el largo permitido."],
  ["cobro_duplicado", "Ya existe un cobro con ese concepto, trámites y clase."],
  ["limite_cobros", "El organismo ya tiene 200 cobros adicionales en este año, que es el máximo."],
]);

function CampoTexto({
  id,
  etiqueta,
  valor,
  onChange,
  ayuda,
  error,
  obligatorio = false,
  soloLectura,
  multilinea = false,
}: {
  id: string;
  etiqueta: string;
  valor: string;
  onChange: (texto: string) => void;
  ayuda?: string;
  error?: string;
  obligatorio?: boolean;
  soloLectura: boolean;
  multilinea?: boolean;
}) {
  const Control = multilinea ? "textarea" : "input";
  return (
    <div>
      <label htmlFor={id} className={LABEL_CLS}>
        {etiqueta}
      </label>
      {obligatorio && <Asterisco />}
      <Control
        id={id}
        rows={multilinea ? 3 : undefined}
        value={valor}
        onChange={(e) => onChange(e.target.value)}
        required={obligatorio}
        readOnly={soloLectura}
        aria-invalid={Boolean(error)}
        aria-describedby={[error && `${id}-error`, ayuda && `${id}-ayuda`].filter(Boolean).join(" ") || undefined}
        className={`${INPUT_CLS} ${error ? INPUT_ERROR_CLS : ""}`}
      />
      <ErrorCampo id={`${id}-error`}>{error}</ErrorCampo>
      {ayuda && (
        <p id={`${id}-ayuda`} className={HINT_CLS}>
          {ayuda}
        </p>
      )}
    </div>
  );
}

/** Fuera de la etiqueta: el campo ya se anuncia como obligatorio. */
const Asterisco = () => (
  <span aria-hidden="true" className={LABEL_CLS}>
    {" *"}
  </span>
);

function ErrorCampo({ id, children }: { id: string; children: ReactNode }) {
  if (!children) return null;
  return (
    <p id={id} role="alert" className={FIELD_ERROR_CLS}>
      {children}
    </p>
  );
}

/** Con la lista de clases abierta, Escape cierra la lista y no llega al modal. */
function soloCierraLaLista(e: KeyboardEvent) {
  if (e.key === "Escape" && (e.target as HTMLElement).getAttribute("aria-expanded") === "true") e.stopPropagation();
}

/** Crea o edita un cobro adicional (HU #15318 AC2). Los textos largos se avisan; nunca se recortan. */
export function CobroAdicionalFormModal({
  transitOfficeId,
  anio,
  cobro,
  onClose,
  onGuardado,
  onRecargar,
  onSinAcceso,
}: {
  transitOfficeId: string;
  anio: number;
  /** `null` para crear. */
  cobro: OtAdditionalCharge | null;
  onClose: () => void;
  onGuardado: (guardado: OtAdditionalCharge) => void;
  /** Cierra y vuelve a leer los cobros. */
  onRecargar: () => void;
  /** Se cerró después de que el servidor negara el permiso. */
  onSinAcceso: () => void;
}) {
  const id = useId();
  const idDe = (campo: Campo) => `${id}-${campo}`;
  const clases = useCarga(listVehicleTariffClasses);
  const [inicial] = useState(() => valoresDe(cobro));
  const [valores, setValores] = useState(inicial);
  const [errores, setErrores] = useState<Errores>({});
  const [obsoleto, setObsoleto] = useState(false);
  const [sinPermiso, setSinPermiso] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [saliendo, setSaliendo] = useState(false);
  const [foco, setFoco] = useState<{ campo: Campo } | null>(null);
  const formRef = useRef<HTMLFormElement>(null);
  const seguirRef = useRef<HTMLButtonElement>(null);
  /** Control que tenía el foco al pedir la salida. */
  const previoRef = useRef<Element | null>(null);

  useEffect(() => {
    if (saliendo) seguirRef.current?.focus();
  }, [saliendo]);

  const cerrar = sinPermiso ? onSinAcceso : onClose;

  // En un efecto: al volver un error del servidor, el campo sigue deshabilitado hasta el siguiente render.
  useEffect(() => {
    if (!foco) return;
    if (foco.campo === "clase") {
      // La lista de clases se abre al enfocarla y taparía su error, que ya se anuncia: basta con dejarlo a la vista.
      document.getElementById(`${id}-clase-error`)?.scrollIntoView?.({ block: "center" });
      return;
    }
    const selector = foco.campo === "aplica" ? '[role="radio"][aria-checked="true"]' : `[id="${id}-${foco.campo}"]`;
    formRef.current?.querySelector<HTMLElement>(selector)?.focus();
  }, [foco, id]);

  const conCambios = (Object.keys(inicial) as Campo[]).some((c) => valores[c] !== inicial[c]);
  const activas = clases.datos?.filter((c) => c.isActive) ?? [];
  const claseInactiva =
    clases.status === "ready" && valores.clase !== "" && !activas.some((c) => c.id === valores.clase);
  const opcionesClase = activas.map((c) => ({ value: c.id, label: etiquetaCanonico(c.code, c.name) }));
  // La clase guardada se ve siempre, aunque el catálogo no haya cargado o ya no la ofrezca.
  if (cobro?.vehicleTariffClassId && !activas.some((c) => c.id === cobro.vehicleTariffClassId)) {
    opcionesClase.push({
      value: cobro.vehicleTariffClassId,
      label: clases.status === "ready" ? `${cobro.vehicleClassCode} · Inactivo` : cobro.vehicleClassCode,
    });
  }
  const campoValor = campoDeValor(valores);

  function cambiar<C extends Campo>(campo: C, valor: Valores[C]) {
    setValores((v) => ({ ...v, [campo]: valor }));
    setErrores((e) => ({ ...e, [campo]: undefined }));
  }

  function mostrar(nuevos: Errores) {
    setErrores(nuevos);
    // El primero en el orden del formulario.
    const campo = (Object.keys(inicial) as Campo[]).find((c) => nuevos[c]);
    if (campo) setFoco({ campo });
  }

  function salir() {
    if (!conCambios || obsoleto) return cerrar();
    if (saliendo) return;
    previoRef.current = document.activeElement;
    setSaliendo(true);
  }

  function seguir() {
    setSaliendo(false);
    const previo = previoRef.current;
    const destino = previo && formRef.current?.contains(previo) ? previo : document.getElementById(idDe("concepto"));
    (destino as HTMLElement | null)?.focus();
  }

  async function guardar(e: FormEvent) {
    e.preventDefault();
    if (guardando || obsoleto || saliendo) return;
    const lectura = leer(valores);
    if ("errores" in lectura) return mostrar(lectura.errores);
    if (claseInactiva) return mostrar({ clase: CLASE_NO_DISPONIBLE });
    setErrores({});
    setGuardando(true);
    try {
      onGuardado(
        cobro
          ? await actualizarCobroAdicional(transitOfficeId, anio, cobro.id, { ...lectura.datos, rowVersion: cobro.rowVersion })
          : await crearCobroAdicional(transitOfficeId, anio, lectura.datos),
      );
    } catch (err) {
      setGuardando(false);
      const codigo = codigoError(err);
      setSinPermiso(esSinPermiso(err));
      const deCampo = erroresDeCampo(codigo, valores);
      if (deCampo) return mostrar(deCampo);
      if (!cobro && codigo === "conflicto_concurrencia") return setErrores({ general: CONFLICTO_AL_CREAR });
      const general = errorCobro(err, "No se pudo guardar el cobro. Inténtalo de nuevo.");
      setObsoleto(general.obsoleto);
      setErrores({ general: GENERALES.get(codigo ?? "") ?? general.mensaje });
    }
  }

  const botones = saliendo ? (
    <>
      <p role="status" className="mr-auto self-center text-sm font-medium">
        Tienes cambios sin guardar.
      </p>
      <button ref={seguirRef} type="button" onClick={seguir} className={buttonClass({ variant: "secondary" })}>
        Seguir editando
      </button>
      <Button variant="alerta" onClick={cerrar}>
        Descartar cambios
      </Button>
    </>
  ) : (
    <>
      <Button variant="secondary" onClick={salir} disabled={guardando}>
        Cancelar
      </Button>
      {obsoleto ? (
        <Button onClick={onRecargar}>Cerrar y recargar</Button>
      ) : (
        <Button type="submit" form={`${id}-form`} cargando={guardando}>
          {cobro ? "Guardar" : "Crear cobro"}
        </Button>
      )}
    </>
  );

  return (
    <Modal
      open
      onClose={salir}
      busy={guardando}
      size="lg"
      title={cobro ? "Editar cobro adicional" : "Nuevo cobro adicional"}
      description="No se incluye en el TOTAL."
      footer={
        <div className="flex flex-col gap-3">
          {errores.general && <InlineAlert tone="error">{errores.general}</InlineAlert>}
          <div className="flex flex-wrap justify-end gap-2">{botones}</div>
        </div>
      }
    >
      <form
        id={`${id}-form`}
        ref={formRef}
        onSubmit={(e) => void guardar(e)}
        noValidate
        className="grid gap-x-6 gap-y-4 sm:grid-cols-2"
      >
        <p className={`${HINT_CLS} sm:col-span-2`}>Los campos con * son obligatorios.</p>
        <div className="sm:col-span-2">
          <CampoTexto
            id={idDe("concepto")}
            etiqueta="Concepto"
            valor={valores.concepto}
            onChange={(t) => cambiar("concepto", t)}
            error={errores.concepto}
            obligatorio
            soloLectura={guardando}
          />
        </div>
        <div className="sm:col-span-2">
          <p id={`${idDe("aplica")}-rotulo`} className={`${LABEL_CLS} mb-1`}>
            ¿Aplica?
            <Asterisco />
          </p>
          <SelectorSegmentado
            etiquetadoPor={`${idDe("aplica")}-rotulo`}
            opciones={(Object.keys(APLICA) as AplicaCobro[]).map((a) => ({ valor: a, label: APLICA[a].label }))}
            valor={valores.aplica}
            onCambio={(a) => cambiar("aplica", a)}
            bloqueado={guardando}
            describedBy={errores.aplica ? `${idDe("aplica")}-error` : undefined}
          />
          <ErrorCampo id={`${idDe("aplica")}-error`}>{errores.aplica}</ErrorCampo>
        </div>
        <div className="sm:col-span-2">
          <CampoTexto
            id={idDe("tramites")}
            etiqueta="Trámites"
            valor={valores.tramites}
            onChange={(t) => cambiar("tramites", t)}
            ayuda="Escríbelo como lo publica el organismo. FLIT no filtra por este texto."
            error={errores.tramites}
            soloLectura={guardando}
          />
        </div>
        <div className="sm:col-span-2">
          {/* El rótulo propio de SearchableSelect mide 10 px: se deja para el lector de pantalla. */}
          <p aria-hidden="true" className={`${LABEL_CLS} mb-1`}>
            Clase
          </p>
          <div onKeyDown={soloCierraLaLista}>
            <SearchableSelect
              label="Clase"
              hideLabel
              options={opcionesClase}
              defaultLabel={TODAS_LAS_CLASES}
              value={valores.clase}
              onChange={(c) => cambiar("clase", c)}
              disabled={guardando}
              noResultsLabel="Ninguna clase coincide"
            />
          </div>
          <ErrorCampo id={`${idDe("clase")}-error`}>{errores.clase}</ErrorCampo>
          {clases.status === "loading" && (
            <p role="status" className={HINT_CLS}>
              Cargando clases…
            </p>
          )}
          {clases.status === "error" && (
            <InlineAlert
              tone="error"
              className="mt-2"
              action={
                <Button size="sm" variant="secondary" onClick={clases.recargar}>
                  Reintentar
                </Button>
              }
            >
              No se pudieron cargar las clases.
            </InlineAlert>
          )}
        </div>
        <div>
          <label htmlFor={idDe("tipoValor")} className={LABEL_CLS}>
            Tipo de valor
          </label>
          <Asterisco />
          <select
            id={idDe("tipoValor")}
            value={valores.tipoValor}
            onChange={(e) => cambiar("tipoValor", e.target.value as TipoValorCobro)}
            required
            disabled={guardando}
            aria-invalid={Boolean(errores.tipoValor)}
            aria-describedby={errores.tipoValor ? `${idDe("tipoValor")}-error` : undefined}
            className={`${INPUT_CLS} ${errores.tipoValor ? INPUT_ERROR_CLS : ""}`}
          >
            {Object.entries(TIPO_VALOR).map(([valor, texto]) => (
              <option key={valor} value={valor}>
                {texto}
              </option>
            ))}
          </select>
          <ErrorCampo id={`${idDe("tipoValor")}-error`}>{errores.tipoValor}</ErrorCampo>
        </div>
        {campoValor === "importe" && (
          <CampoPesos
            id={idDe("importe")}
            etiqueta="Valor (pesos)"
            valor={valores.importe}
            onChange={(t) => cambiar("importe", t)}
            onError={(importe) => setErrores((e) => ({ ...e, importe }))}
            ayuda={AYUDA_VALOR}
            error={errores.importe}
            soloLectura={guardando}
          />
        )}
        {campoValor === "porcentaje" && (
          <CampoPorcentaje
            id={idDe("porcentaje")}
            etiqueta="Porcentaje del avalúo (%)"
            valor={valores.porcentaje}
            onChange={(t) => cambiar("porcentaje", t)}
            onError={(porcentaje) => setErrores((e) => ({ ...e, porcentaje }))}
            ayuda={AYUDA_VALOR}
            error={errores.porcentaje}
            soloLectura={guardando}
          />
        )}
        <div className="sm:col-span-2">
          <CampoTexto
            id={idDe("observacion")}
            etiqueta="Observación"
            valor={valores.observacion}
            onChange={(t) => cambiar("observacion", t)}
            error={errores.observacion}
            soloLectura={guardando}
            multilinea
          />
        </div>
      </form>
    </Modal>
  );
}
