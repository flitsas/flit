"use client";

import { useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { SelectorSegmentado, type OpcionSegmentada } from "@flit/ui/SelectorSegmentado";
import { sinEjemplo } from "@/components/admin/montos-anuales/useMontosEditables";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { CampoPesos } from "@/components/admin/transit-offices/tarifario/CampoPesos";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { SearchableSelect, type SearchableSelectOption } from "@/components/atom/SearchableSelect";
import { familiaLabel } from "@/lib/api/types/familia-labels";
import type { ProcedureTypeSummary } from "@/lib/api/types/procedure-parametrization";
import type { CompanyListItem } from "@/lib/api/types";
import {
  AYUDA_NIT,
  ERROR_NIT,
  NOTA_SIMULACION,
  REQUIERE_PLACA,
  SIN_DATOS_DE_FAMILIA,
  TIPOS_DOCUMENTO,
  vendedorEfectivo,
  type CampoSimulador,
  type DocumentoEscrito,
  type EleccionVendedor,
  type ErroresSimulador,
  type ValoresSimulador,
} from "./simulador-textos";

export const ID_SIMULAR = "sim-simular";
/** Aviso general, bajo los botones. */
export const ID_AVISO = "sim-aviso";
const idDe = (campo: CampoSimulador) => `sim-${campo}`;

/**
 * Lleva el foco a un campo; en Vendedor, a la opción marcada. `false` si el foco no se movió porque ya estaba ahí o el
 * control no lo admite: el lector no lee entonces la descripción del campo.
 */
export function enfocarCampo(campo: CampoSimulador): boolean {
  const control = document.getElementById(idDe(campo));
  const antes = document.activeElement;
  (control?.querySelector<HTMLElement>('[role="radio"][aria-checked="true"]') ?? control)?.focus();
  return document.activeElement !== antes;
}

interface Lista<T> {
  status: "loading" | "error" | "ready";
  datos: T[] | null;
  recargar: () => void;
}
export interface ListasSimulador {
  tipos: Lista<ProcedureTypeSummary>;
  gestoras: Lista<CompanyListItem>;
}

const VENDEDOR: OpcionSegmentada<EleccionVendedor>[] = [
  { valor: "natural", label: "Persona natural" },
  { valor: "juridica", label: "Persona jurídica" },
  { valor: "no_se", label: "No lo sé" },
];
const SIN_ELEGIR = "Sin elegir";
const DOCUMENTO_PROPIETARIO =
  "En algunas gestoras el RUNT pide el documento del propietario. Sin él, no se podrá simular.";
/** Como `disabled`, pero sin soltar el foco. */
const BLOQUEADO_CLS =
  "max-sm:w-full aria-disabled:cursor-not-allowed aria-disabled:bg-[color:var(--kit-gris)] aria-disabled:text-white aria-disabled:hover:brightness-100";

interface MarcoProps {
  campo: CampoSimulador;
  etiqueta: string;
  error?: string;
  ayuda?: string;
}

const describe = ({ campo, error, ayuda }: MarcoProps) =>
  [error && `${idDe(campo)}-error`, ayuda && `${idDe(campo)}-ayuda`].filter(Boolean).join(" ") || undefined;

/** El error no es una alerta: al enviar, el foco va al campo y el lector lo lee como su descripción. */
function Textos({ campo, error, ayuda }: MarcoProps) {
  return (
    <>
      {error && (
        <p id={`${idDe(campo)}-error`} className={FIELD_ERROR_CLS}>
          {error}
        </p>
      )}
      {ayuda && (
        <p id={`${idDe(campo)}-ayuda`} className={HINT_CLS}>
          {ayuda}
        </p>
      )}
    </>
  );
}

function Rotulo({ campo, etiqueta, obligatorio }: MarcoProps & { obligatorio?: boolean }) {
  return (
    <>
      <label htmlFor={idDe(campo)} className={LABEL_CLS}>
        {etiqueta}
      </label>
      {obligatorio && (
        <span aria-hidden="true" className={LABEL_CLS}>
          {" *"}
        </span>
      )}
    </>
  );
}

function CampoTexto({
  valor,
  onChange,
  soloLectura,
  obligatorio = false,
  mayusculas = false,
  ...marco
}: MarcoProps & {
  valor: string;
  onChange?: (valor: string) => void;
  soloLectura: boolean;
  obligatorio?: boolean;
  mayusculas?: boolean;
}) {
  return (
    <div className="min-w-0">
      <Rotulo {...marco} obligatorio={obligatorio} />
      <input
        id={idDe(marco.campo)}
        type="text"
        autoComplete="off"
        autoCapitalize={mayusculas ? "characters" : undefined}
        spellCheck={false}
        value={valor}
        onChange={(e) => onChange?.(e.target.value)}
        required={obligatorio}
        readOnly={soloLectura}
        aria-invalid={Boolean(marco.error)}
        aria-describedby={describe(marco)}
        className={`${INPUT_CLS} ${marco.error ? INPUT_ERROR_CLS : ""}`}
      />
      <Textos {...marco} />
    </div>
  );
}

function CampoLista<T>({
  lista,
  opcion,
  valor,
  onChange,
  textoError,
  textoVacio,
  ...marco
}: MarcoProps & {
  lista: Lista<T>;
  opcion: (dato: T) => SearchableSelectOption;
  valor: string;
  onChange: (valor: string) => void;
  textoError: string;
  textoVacio: string;
}) {
  const { status, datos, recargar } = lista;
  const id = idDe(marco.campo);
  const [reintentando, setReintentando] = useState(false);
  // El botón sigue ahí mientras se vuelve a leer, para no soltar el foco.
  const ofrecerReintento = status === "error" || (status === "loading" && reintentando);

  // SearchableSelect no tiene propiedad para anunciarse como obligatorio.
  useEffect(() => document.getElementById(id)?.setAttribute("aria-required", "true"), [id]);

  if (status === "ready" && reintentando) setReintentando(false);
  // Al cargar, el botón pulsado desaparece y el foco pasa al selector.
  const teniaBoton = useRef(false);
  useEffect(() => {
    if (teniaBoton.current && !ofrecerReintento && document.activeElement === document.body) {
      document.getElementById(id)?.focus();
    }
    teniaBoton.current = ofrecerReintento;
  }, [ofrecerReintento, id]);

  return (
    <div className="min-w-0">
      {/* El rótulo propio de SearchableSelect mide 10 px: se deja para el lector de pantalla. */}
      <p aria-hidden="true" className={`${LABEL_CLS} mb-1 leading-6`}>
        {marco.etiqueta} *
      </p>
      <SearchableSelect
        id={id}
        label={marco.etiqueta}
        hideLabel
        options={(datos ?? []).map(opcion)}
        value={valor}
        onChange={onChange}
        disabled={!datos?.length}
        placeholder={status === "loading" && !datos ? "Cargando…" : undefined}
        invalid={Boolean(marco.error)}
        describedBy={describe(marco)}
        // Al enviar, el foco va al primer error: la lista abierta lo taparía.
        abrirAlEnfocar={false}
      />
      {status === "error" && (
        <p role="alert" className={FIELD_ERROR_CLS}>
          {textoError}
        </p>
      )}
      {ofrecerReintento && (
        <Button
          variant="ghost"
          size="sm"
          className="-ml-3 max-lg:min-h-11"
          cargando={status === "loading"}
          onClick={() => {
            setReintentando(true);
            recargar();
          }}
        >
          Reintentar
        </Button>
      )}
      {datos?.length === 0 && <p className={HINT_CLS}>{textoVacio}</p>}
      <Textos {...marco} />
    </div>
  );
}

function CampoVendedor({
  valor,
  onCambio,
  bloqueado,
  ...marco
}: MarcoProps & { valor: EleccionVendedor; onCambio: (valor: EleccionVendedor) => void; bloqueado: boolean }) {
  const id = idDe(marco.campo);
  const invalido = Boolean(marco.error);
  // SelectorSegmentado no tiene propiedad para el error.
  useEffect(() => {
    document.getElementById(id)?.querySelector('[role="radiogroup"]')?.setAttribute("aria-invalid", String(invalido));
  }, [id, invalido]);
  return (
    <div id={id} className="min-w-0">
      <p id={`${id}-rotulo`} className={`${LABEL_CLS} mb-1 leading-6`}>
        {marco.etiqueta}
      </p>
      <SelectorSegmentado
        etiquetadoPor={`${id}-rotulo`}
        opciones={VENDEDOR}
        valor={valor}
        onCambio={onCambio}
        bloqueado={bloqueado}
        describedBy={describe(marco)}
        className="max-sm:w-full max-sm:flex-col max-sm:rounded-[22px]"
      />
      <Textos {...marco} />
    </div>
  );
}

function GrupoDocumento({
  titulo,
  campos,
  valor,
  onChange,
  errores,
  soloLectura,
  nota,
}: {
  titulo: string;
  campos: { tipo: CampoSimulador; numero: CampoSimulador };
  valor: DocumentoEscrito;
  onChange: (valor: DocumentoEscrito) => void;
  errores: ErroresSimulador;
  soloLectura: boolean;
  nota?: string;
}) {
  const tipo = { campo: campos.tipo, etiqueta: "Tipo de documento", error: errores[campos.tipo] };
  const idNota = `${idDe(campos.tipo)}-nota`;
  return (
    <fieldset className="min-w-0" aria-describedby={nota ? idNota : undefined}>
      <legend className="mb-2 text-sm font-semibold text-[color:var(--di-heading)]">{titulo}</legend>
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4 sm:grid-cols-2">
        {soloLectura ? (
          <CampoTexto {...tipo} valor={valor.tipo || SIN_ELEGIR} soloLectura />
        ) : (
          <div className="min-w-0">
            <Rotulo {...tipo} />
            <select
              id={idDe(campos.tipo)}
              autoComplete="off"
              value={valor.tipo}
              onChange={(e) => onChange({ ...valor, tipo: e.target.value })}
              aria-invalid={Boolean(tipo.error)}
              aria-describedby={describe(tipo)}
              className={`${INPUT_CLS} ${tipo.error ? INPUT_ERROR_CLS : ""}`}
            >
              <option value="">{SIN_ELEGIR}</option>
              {TIPOS_DOCUMENTO.map((t) => (
                <option key={t}>{t}</option>
              ))}
            </select>
            <Textos {...tipo} />
          </div>
        )}
        <CampoTexto
          campo={campos.numero}
          etiqueta="Número de documento"
          valor={valor.numero}
          onChange={(numero) => onChange({ ...valor, numero })}
          error={errores[campos.numero]}
          ayuda={valor.tipo === "NIT" && errores[campos.numero] !== ERROR_NIT ? AYUDA_NIT : undefined}
          soloLectura={soloLectura}
        />
      </div>
      {nota && (
        <p id={idNota} className={HINT_CLS}>
          {nota}
        </p>
      )}
    </fieldset>
  );
}

export interface SimuladorFormProps {
  valores: ValoresSimulador;
  errores: ErroresSimulador;
  listas: ListasSimulador;
  /** Hay una simulación en curso: los campos quedan en solo lectura. */
  enEspera: boolean;
  /** Límite de simulaciones: `Simular` espera. */
  bloqueado: boolean;
  /** Cambio y los campos cuyo error ya no vale. */
  onValores: (cambio: Partial<ValoresSimulador>, campos: CampoSimulador[]) => void;
  onError: (campo: CampoSimulador, mensaje: string) => void;
  onEnviar: (e: FormEvent) => void;
  onLimpiar: () => void;
  aviso: ReactNode;
}

/** Formulario del simulador. Los campos de Traspaso solo existen en esa familia, y ninguno pide el VIN. */
export function SimuladorForm({
  valores,
  errores,
  listas: { tipos, gestoras },
  enEspera,
  bloqueado,
  onValores,
  onError,
  onEnviar,
  onLimpiar,
  aviso,
}: SimuladorFormProps) {
  const [quitados, setQuitados] = useState(false);
  // El error de la venta al salir del campo se anuncia; el del envío lo lee el foco.
  const [anunciarVenta, setAnunciarVenta] = useState(false);
  const traspaso = valores.familia === "TRASPASO";
  const vendedor = vendedorEfectivo(valores);
  const sinOpciones = tipos.datos?.length === 0 || gestoras.datos?.length === 0;

  function elegirTipo(tipoId: string) {
    const familia = tipos.datos?.find((t) => t.id === tipoId)?.family ?? null;
    if (traspaso === (familia === "TRASPASO")) {
      setQuitados(false);
      return onValores({ tipoId, familia }, ["tipo"]);
    }
    const { venta, vendedor: eleccion, docVendedor, docPropietario } = valores;
    setQuitados(
      Boolean(venta || docVendedor.tipo || docVendedor.numero || docPropietario.tipo || docPropietario.numero) ||
        eleccion !== "no_se",
    );
    onValores({ tipoId, familia, ...SIN_DATOS_DE_FAMILIA }, [
      "tipo",
      "venta",
      "vendedor",
      "docVendedorTipo",
      "docVendedorNumero",
      "docPropietarioTipo",
      "docPropietarioNumero",
    ]);
  }

  const ayudaPlaca =
    valores.familia === "MATRICULAS"
      ? "Solo se puede simular una matrícula si el vehículo ya tiene placa."
      : REQUIERE_PLACA;
  const tipoElegido = tipos.datos?.find((t) => t.id === valores.tipoId);
  const gestoraElegida = gestoras.datos?.find((g) => g.id === valores.gestoraId);
  const tipo = { campo: "tipo", etiqueta: "Tipo de trámite", error: errores.tipo } as const;
  const gestora = { campo: "gestora", etiqueta: "Gestora", error: errores.gestora } as const;

  return (
    <form
      noValidate
      autoComplete="off"
      aria-label="Datos de la simulación"
      onSubmit={(e) => {
        setAnunciarVenta(false);
        setQuitados(false);
        onEnviar(e);
      }}
      className="flex flex-col gap-5 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 md:p-5"
    >
      <InlineAlert tone="info" vivo={false}>
        {NOTA_SIMULACION}
      </InlineAlert>

      <div className="grid grid-cols-[minmax(0,1fr)] items-start gap-4 md:grid-cols-2 xl:grid-cols-3">
        <CampoTexto
          campo="placa"
          etiqueta="Placa"
          valor={valores.placa}
          onChange={(placa) => onValores({ placa }, ["placa"])}
          error={errores.placa}
          // El mismo texto como error y como ayuda se leería dos veces.
          ayuda={errores.placa === ayudaPlaca ? undefined : ayudaPlaca}
          soloLectura={enEspera}
          obligatorio
          mayusculas
        />
        {/* SearchableSelect solo se puede deshabilitar, y eso suelta el foco: en la espera, un campo de solo lectura. */}
        {enEspera ? (
          <CampoTexto {...tipo} valor={tipoElegido?.name ?? ""} soloLectura obligatorio />
        ) : (
          <CampoLista
            {...tipo}
            lista={tipos}
            opcion={(t) => ({ value: t.id, label: t.name, hint: familiaLabel(t.family) })}
            valor={valores.tipoId}
            onChange={elegirTipo}
            textoError="No pudimos cargar los tipos de trámite."
            textoVacio="No hay tipos de trámite activos."
          />
        )}
        {enEspera ? (
          <CampoTexto {...gestora} valor={gestoraElegida?.razonSocial ?? ""} soloLectura obligatorio />
        ) : (
          <CampoLista
            {...gestora}
            lista={gestoras}
            opcion={(g) => ({ value: g.id, label: g.razonSocial, hint: g.nit })}
            valor={valores.gestoraId}
            onChange={(gestoraId) => onValores({ gestoraId }, ["gestora"])}
            textoError="No pudimos cargar las gestoras."
            textoVacio="No hay gestoras activas."
          />
        )}
        {traspaso && (
          <>
            <CampoPesos
              id={idDe("venta")}
              etiqueta="Valor de venta"
              valor={valores.venta}
              onChange={(venta) => onValores({ venta }, ["venta"])}
              onError={(mensaje) => {
                const texto = sinEjemplo(mensaje);
                // Salir del campo sin corregirlo no repite el anuncio.
                if (texto === errores.venta) return;
                setAnunciarVenta(true);
                onError("venta", texto);
              }}
              ayuda="Se usa para calcular la retención."
              error={errores.venta}
              anunciarError={anunciarVenta}
              soloLectura={enEspera}
            />
            <div className="min-w-0 md:col-span-2">
              <CampoVendedor
                campo="vendedor"
                etiqueta="Vendedor"
                valor={vendedor.valor}
                onCambio={(eleccion) => onValores({ vendedor: eleccion }, ["vendedor"])}
                bloqueado={vendedor.fijado || enEspera}
                error={errores.vendedor}
                ayuda={
                  vendedor.fijado
                    ? "Se toma del tipo de documento."
                    : vendedor.valor === "no_se"
                      ? "Sin este dato, la retención queda como No disponible."
                      : undefined
                }
              />
            </div>
          </>
        )}
      </div>
      <p role="status" className="text-sm text-[color:var(--di-text-primary)] empty:hidden">
        {quitados && "Quitamos los datos que no corresponden a este trámite. Revisa el formulario antes de simular."}
      </p>

      <div className="flex flex-col gap-3">
        <p className="text-sm text-[color:var(--di-text-secondary)]">
          Los documentos se usan para consultar comparendos. Escríbelos solo si cuentas con autorización de la persona.
        </p>
        <div className="grid grid-cols-[minmax(0,1fr)] items-start gap-5 md:grid-cols-2">
          {traspaso && (
            <GrupoDocumento
              titulo="Documento del vendedor"
              campos={{ tipo: "docVendedorTipo", numero: "docVendedorNumero" }}
              valor={valores.docVendedor}
              onChange={(docVendedor) =>
                onValores({ docVendedor }, ["docVendedorTipo", "docVendedorNumero", "vendedor"])
              }
              errores={errores}
              soloLectura={enEspera}
              nota={DOCUMENTO_PROPIETARIO}
            />
          )}
          <GrupoDocumento
            titulo={traspaso ? "Documento del comprador" : "Documento del propietario"}
            campos={{ tipo: "docPropietarioTipo", numero: "docPropietarioNumero" }}
            valor={valores.docPropietario}
            onChange={(docPropietario) =>
              onValores({ docPropietario }, ["docPropietarioTipo", "docPropietarioNumero"])
            }
            errores={errores}
            soloLectura={enEspera}
            nota={traspaso ? undefined : DOCUMENTO_PROPIETARIO}
          />
        </div>
      </div>

      <div className="flex flex-col gap-3 sm:flex-row">
        <Button
          id={ID_SIMULAR}
          type="submit"
          cargando={enEspera}
          disabled={sinOpciones}
          aria-disabled={bloqueado || undefined}
          aria-describedby={bloqueado ? ID_AVISO : undefined}
          className={BLOQUEADO_CLS}
        >
          {enEspera ? "Simulando…" : "Simular"}
        </Button>
        <Button
          variant="secondary"
          aria-disabled={enEspera || undefined}
          className={BLOQUEADO_CLS}
          onClick={() => {
            if (!enEspera) onLimpiar();
          }}
        >
          Limpiar
        </Button>
      </div>
      {aviso}
    </form>
  );
}
