"use client";

import { useEffect, useId, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { ListaDefinicion } from "@flit/ui/ListaDefinicion";
import { etiquetaCanonico, HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import type { SearchableSelectOption } from "@/components/atom/SearchableSelect";
import {
  actualizarFilaTarifario,
  codigoError,
  crearFilaTarifario,
  type DatosFila,
  type OpcionesTarifario,
  type OtTariffRow,
} from "@/lib/api/admin-ot-tarifario";
import { AvisosOpciones } from "./AvisosOpciones";
import { CampoSelector, CampoTexto } from "./campos-formulario";
import { CampoPesos } from "./CampoPesos";
import { COLUMNAS_TARIFARIO, nombreFila, SIN_TIPO_ACTIVO, VARIANTE } from "./columnas-tarifario";
import { CONFLICTO_AL_CREAR, errorFila } from "./error-registro";
import { interpretarPesos } from "./interpretar-pesos";
import type { useCarga } from "./useCarga";
import { useSalidaConCambios } from "./useSalidaConCambios";

type Campo = keyof DatosFila;
/** Lo escrito en el formulario; los importes, como texto. */
type Valores = Record<Campo, string>;
type Errores = Partial<Record<Campo | "general", string>>;

const CONCEPTOS = [
  "organismRightsCop",
  "ministryRightsCop",
  "runtRightsCop",
  "cuplCop",
  "licenseOrPlateCop",
  "plateSpeciesCop",
  "plateIssueCop",
  "provisionalPermitCop",
  "taxiStickersCop",
  "operationCardCop",
] as const satisfies readonly Campo[];
/** En el orden del formulario: el foco va al primero con error. */
const CAMPOS: readonly Campo[] = [
  "templateProcedureCode",
  "procedureName",
  "vehicleTariffClassId",
  "variant",
  "flitTypeRaw",
  ...CONCEPTOS,
  "totalCop",
  "documentName",
  "sourcePage",
  "observation",
];
const SELECTORES: readonly Campo[] = ["templateProcedureCode", "vehicleTariffClassId", "flitTypeRaw"];
const MAXIMOS = { procedureName: 150, variant: 120, documentName: 200, sourcePage: 40, observation: 500 };

const ENCABEZADO = new Map<string, string>(COLUMNAS_TARIFARIO.map((c) => [c.id, c.encabezado]));
const encabezado = (campo: Campo): string => (campo === "vehicleTariffClassId" ? "CLASE" : (ENCABEZADO.get(campo) ?? ""));
const CALCULADOS = COLUMNAS_TARIFARIO.filter((c) => c.id === "conceptsSumCop" || c.id === "controlStatus");

const CODIGO_VACIO = "Elige el código del trámite.";
const CODIGO_NO_DISPONIBLE = "Ese código de trámite ya no está disponible. Elige otro.";
const CLASE_VACIA = "Elige la clase.";
const CLASE_NO_DISPONIBLE = "Esa clase ya no está disponible. Elige otra.";
const TIPO_VACIO = "Elige el tipo en FLIT.";
const SIN_CAMBIOS = "No hay cambios por guardar.";

/** Por qué están vacías las listas; con las opciones leídas, por la búsqueda. */
const LISTA_VACIA = {
  loading: "Cargando opciones…",
  error: "No se pudieron cargar las opciones.",
  ready: undefined,
};

/** Errores del servidor que van junto a su campo. */
const ERRORES_CAMPO = new Map<string, Errores>([
  ["codigo_tramite_obligatorio", { templateProcedureCode: CODIGO_VACIO }],
  ["codigo_tramite_desconocido", { templateProcedureCode: CODIGO_NO_DISPONIBLE }],
  ["clase_obligatoria", { vehicleTariffClassId: CLASE_VACIA }],
  ["clase_desconocida", { vehicleTariffClassId: CLASE_NO_DISPONIBLE }],
  ["tipo_flit_obligatorio", { flitTypeRaw: TIPO_VACIO }],
  ["tipo_flit_invalido", { flitTypeRaw: "Ese tipo en FLIT no es válido para esta fila." }],
  ["total_invalido", { totalCop: "El TOTAL debe ser un número entero de 0 en adelante." }],
]);
/** Errores generales que en un archivo se dicen de otra forma. */
const GENERALES = new Map([
  ["concepto_invalido", "Un concepto no es válido. Usa pesos enteros o déjalo vacío."],
  ["texto_demasiado_largo", "Un texto supera el largo permitido."],
  ["grano_duplicado", "Ya existe una fila vigente con ese trámite, variante y clase."],
  ["tipo_flit_duplicado", "Ya hay otra fila base con ese tipo en FLIT y esa clase. Solo una puede dar el precio."],
  ["limite_filas", "El tarifario ya tiene 2.000 filas, que es el máximo."],
]);

function valoresDe(fila: OtTariffRow | null): Valores {
  const valores = Object.fromEntries(CAMPOS.map((c) => [c, String(fila?.[c] ?? "")])) as Valores;
  // Lo pone la variante, no quien edita: al borrarla hay que elegir un tipo.
  if (valores.flitTypeRaw === VARIANTE) valores.flitTypeRaw = "";
  return valores;
}

/** Lee el formulario: los datos que se envían o los errores de cada campo. Un vacío viaja como `null`; un 0, como 0. */
function leer(v: Valores): { datos: DatosFila } | { errores: Errores } {
  const errores: Errores = {};
  const texto = (campo: keyof typeof MAXIMOS) => {
    const limpio = v[campo].trim();
    if (limpio.length > MAXIMOS[campo]) errores[campo] = `Usa hasta ${MAXIMOS[campo]} caracteres.`;
    return limpio || null;
  };
  const pesos = (campo: (typeof CONCEPTOS)[number] | "totalCop") => {
    const leido = interpretarPesos(v[campo]);
    if (leido.tipo === "error") errores[campo] = leido.mensaje;
    return leido.tipo === "valido" ? leido.valor : null;
  };
  const variant = texto("variant");
  const datos: DatosFila = {
    templateProcedureCode: v.templateProcedureCode,
    procedureName: texto("procedureName"),
    variant,
    vehicleTariffClassId: v.vehicleTariffClassId,
    documentName: texto("documentName"),
    flitTypeRaw: variant ? VARIANTE : v.flitTypeRaw,
    ...(Object.fromEntries(CONCEPTOS.map((c) => [c, pesos(c)])) as Record<(typeof CONCEPTOS)[number], number | null>),
    totalCop: pesos("totalCop"),
    sourcePage: texto("sourcePage"),
    observation: texto("observation"),
  };
  if (!datos.templateProcedureCode) errores.templateProcedureCode = CODIGO_VACIO;
  if (!datos.vehicleTariffClassId) errores.vehicleTariffClassId = CLASE_VACIA;
  if (!datos.flitTypeRaw) errores.flitTypeRaw = TIPO_VACIO;
  return Object.keys(errores).length > 0 ? { errores } : { datos };
}

/** Un código o una clase que ya no se ofrecen: hay que elegir otro. */
function noDisponibles(datos: DatosFila, opciones: OpcionesTarifario): Errores | null {
  const errores: Errores = {};
  if (!opciones.procedureCodes.some((o) => o.code === datos.templateProcedureCode)) {
    errores.templateProcedureCode = CODIGO_NO_DISPONIBLE;
  }
  if (!opciones.vehicleClasses.some((o) => o.id === datos.vehicleTariffClassId)) {
    errores.vehicleTariffClassId = CLASE_NO_DISPONIBLE;
  }
  return Object.keys(errores).length > 0 ? errores : null;
}

const hayCambios = (inicial: Valores, datos: DatosFila): boolean => {
  const antes = leer(inicial);
  return "errores" in antes || CAMPOS.some((c) => antes.datos[c] !== datos[c]);
};

/** El valor guardado se ve siempre, aunque el catálogo no haya cargado o ya no lo ofrezca. */
function conGuardado(
  opciones: SearchableSelectOption[] | undefined,
  value: string,
  texto: string,
  marca: string,
): SearchableSelectOption[] {
  if (!value || opciones?.some((o) => o.value === value)) return opciones ?? [];
  return [...(opciones ?? []), { value, label: opciones ? `${texto} · ${marca}` : texto }];
}

function Seccion({ titulo, ayuda, children }: { titulo: string; ayuda?: string; children: ReactNode }) {
  const idAyuda = useId();
  return (
    <fieldset className="min-w-0" aria-describedby={ayuda ? idAyuda : undefined}>
      <legend className="text-sm font-semibold text-[color:var(--di-heading)]">{titulo}</legend>
      {ayuda && (
        <p id={idAyuda} className={HINT_CLS}>
          {ayuda}
        </p>
      )}
      <div className="mt-2 grid gap-x-6 gap-y-4 sm:grid-cols-2">{children}</div>
    </fieldset>
  );
}

/**
 * Crea o edita una fila del tarifario (HU #15319 AC1 y AC4). Se envía la fila completa. La SUMA DE CONCEPTOS y el CONTROL los
 * calcula el servidor: aquí no se escriben ni se adelantan.
 */
export function FilaTarifarioFormModal({
  transitOfficeId,
  anio,
  fila,
  opciones,
  onClose,
  onGuardada,
  onError,
  onSinAcceso,
}: {
  transitOfficeId: string;
  anio: number;
  /** `null` para crear. */
  fila: OtTariffRow | null;
  opciones: Pick<ReturnType<typeof useCarga<OpcionesTarifario>>, "status" | "datos" | "recargar">;
  /** Quien lo abre vuelve a leer las filas si un error mostró que cambiaron. */
  onClose: () => void;
  onGuardada: (guardada: OtTariffRow) => void;
  /** El servidor rechazó el cambio. */
  onError: (err: unknown) => void;
  /** Se cerró después de que el servidor negara el permiso. */
  onSinAcceso: () => void;
}) {
  const id = useId();
  const idDe = (campo: Campo) => `${id}-${campo}`;
  const idAyuda = `${id}-obligatorios`;
  const [inicial] = useState(() => valoresDe(fila));
  const [valores, setValores] = useState(inicial);
  const [errores, setErrores] = useState<Errores>({});
  const [obsoleta, setObsoleta] = useState(false);
  const [sinPermiso, setSinPermiso] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [foco, setFoco] = useState<{ campo: Campo | "general" } | null>(null);
  const formRef = useRef<HTMLFormElement>(null);
  const avisoRef = useRef<HTMLDivElement>(null);

  const { salir, pie } = useSalidaConCambios({
    conCambios: !obsoleta && CAMPOS.some((c) => valores[c] !== inicial[c]),
    onCerrar: sinPermiso ? onSinAcceso : onClose,
    formRef,
    idAlSeguir: idAyuda,
  });

  // En un efecto: el aviso y los errores se montan en el mismo render que lo pide.
  useEffect(() => {
    if (!foco) return;
    if (foco.campo === "general") return avisoRef.current?.focus();
    const idCampo = `${id}-${foco.campo}`;
    // El selector abre su lista al enfocarlo y taparía su error, que ya se anuncia: basta con dejarlo a la vista.
    if (SELECTORES.includes(foco.campo)) {
      return document.getElementById(`${idCampo}-error`)?.scrollIntoView?.({ block: "center" });
    }
    const control = document.getElementById(idCampo);
    control?.focus();
    // El error va debajo del campo: se dejan los dos a la vista.
    control?.parentElement?.scrollIntoView?.({ block: "nearest" });
  }, [foco, id]);

  const catalogo = opciones.datos;
  const sinCatalogo = catalogo !== null && (catalogo.procedureCodes.length === 0 || catalogo.vehicleClasses.length === 0);
  const puedeGuardar = catalogo !== null && !sinCatalogo;
  const conVariante = valores.variant.trim() !== "";

  const codigos = conGuardado(
    catalogo?.procedureCodes.map((o) => ({ value: o.code, label: etiquetaCanonico(o.code, o.name) })),
    inicial.templateProcedureCode,
    inicial.templateProcedureCode,
    "Inactivo",
  );
  const clases = conGuardado(
    catalogo?.vehicleClasses.map((o) => ({ value: o.id, label: etiquetaCanonico(o.code, o.name) })),
    inicial.vehicleTariffClassId,
    fila?.vehicleClassCode ?? "",
    "Inactivo",
  );
  const tipos = conGuardado(
    catalogo?.flitTypes
      .filter((o) => o.code !== VARIANTE)
      .map((o) => ({ value: o.code, label: o.name === o.code ? o.code : etiquetaCanonico(o.code, o.name) })),
    inicial.flitTypeRaw,
    inicial.flitTypeRaw,
    "No reconocido",
  );
  const tipoNoReconocido =
    catalogo !== null && valores.flitTypeRaw !== "" && !catalogo.flitTypes.some((o) => o.code === valores.flitTypeRaw);
  /** Por su variante o su tipo, la fila no se usa al cotizar, tenga o no TOTAL. */
  const noCotiza = conVariante || valores.flitTypeRaw === SIN_TIPO_ACTIVO || tipoNoReconocido;
  const ayudaTipo = conVariante
    ? "Las filas con variante usan siempre VARIANTE."
    : tipoNoReconocido
      ? "FLIT no reconoce este tipo. La fila no se usa al cotizar."
      : undefined;

  function cambiar(campo: Campo, valor: string) {
    setValores((v) => ({ ...v, [campo]: valor }));
    // Escribir una variante también resuelve el tipo.
    setErrores((e) => ({ ...e, [campo]: undefined, ...(campo === "variant" && { flitTypeRaw: undefined }) }));
  }

  /** TRÁMITE sigue al código mientras sea el nombre del catálogo; si se escribió a mano, se conserva. */
  function cambiarCodigo(codigo: string) {
    const nombre = (c: string) => catalogo?.procedureCodes.find((o) => o.code === c)?.name ?? "";
    const anterior = nombre(valores.templateProcedureCode);
    const eraDelCatalogo = anterior !== "" && valores.procedureName.trim() === anterior;
    cambiar("templateProcedureCode", codigo);
    if (eraDelCatalogo) cambiar("procedureName", nombre(codigo));
  }

  function mostrar(nuevos: Errores) {
    setErrores(nuevos);
    setFoco({ campo: CAMPOS.find((c) => nuevos[c]) ?? "general" });
  }

  async function guardar(e: FormEvent) {
    e.preventDefault();
    if (guardando || obsoleta || pie || !catalogo || !puedeGuardar) return;
    const lectura = leer(valores);
    if ("errores" in lectura) return mostrar(lectura.errores);
    const { datos } = lectura;
    const inactivos = noDisponibles(datos, catalogo);
    if (inactivos) return mostrar(inactivos);
    if (fila && !hayCambios(inicial, datos)) return mostrar({ general: SIN_CAMBIOS });
    setErrores({});
    setGuardando(true);
    try {
      onGuardada(
        fila
          ? await actualizarFilaTarifario(transitOfficeId, anio, fila.id, { ...datos, rowVersion: fila.rowVersion })
          : await crearFilaTarifario(transitOfficeId, anio, datos),
      );
    } catch (err) {
      setGuardando(false);
      onError(err);
      const codigo = codigoError(err) ?? "";
      const general = errorFila(err, "No se pudo guardar la fila. Inténtalo de nuevo.");
      setSinPermiso(general.sinPermiso);
      const deCampo = ERRORES_CAMPO.get(codigo);
      if (deCampo) return mostrar(deCampo);
      if (!fila && codigo === "conflicto_concurrencia") return mostrar({ general: CONFLICTO_AL_CREAR });
      setObsoleta(general.obsoleto);
      mostrar({ general: GENERALES.get(codigo) ?? general.mensaje });
    }
  }

  const comunes = (campo: Campo) => ({
    id: idDe(campo),
    etiqueta: encabezado(campo),
    valor: valores[campo],
    onChange: (valor: string) => cambiar(campo, valor),
    error: errores[campo],
  });
  const selector = (campo: Campo) => ({
    ...comunes(campo),
    obligatorio: true,
    sinResultados: LISTA_VACIA[opciones.status],
  });
  const texto = (campo: keyof typeof MAXIMOS, ayuda?: string, multilinea = false) => (
    <CampoTexto {...comunes(campo)} ayuda={ayuda} soloLectura={guardando} multilinea={multilinea} />
  );
  const pesos = (campo: (typeof CONCEPTOS)[number] | "totalCop") => ({
    ...comunes(campo),
    onError: (mensaje: string) => setErrores((e) => ({ ...e, [campo]: mensaje })),
    soloLectura: guardando,
  });

  return (
    <Modal
      open
      onClose={salir}
      busy={guardando}
      size="xl"
      title={fila ? "Editar fila" : "Nueva fila"}
      description={fila ? <span className="[overflow-wrap:anywhere]">{nombreFila(fila)}</span> : undefined}
      footer={
        <div className="flex flex-col gap-3">
          {errores.general && (
            <div
              ref={avisoRef}
              tabIndex={-1}
              className="rounded-[9px] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
            >
              <InlineAlert tone={errores.general === SIN_CAMBIOS ? "info" : "error"}>{errores.general}</InlineAlert>
            </div>
          )}
          <div className="flex flex-wrap justify-end gap-2">
            {pie ?? (
              <>
                <Button variant="secondary" onClick={salir} disabled={guardando}>
                  Cancelar
                </Button>
                {obsoleta ? (
                  <Button onClick={onClose}>Cerrar y recargar</Button>
                ) : (
                  <Button type="submit" form={`${id}-form`} cargando={guardando} disabled={!puedeGuardar}>
                    {fila ? "Guardar" : "Crear fila"}
                  </Button>
                )}
              </>
            )}
          </div>
        </div>
      }
    >
      <form
        id={`${id}-form`}
        ref={formRef}
        onSubmit={(e) => void guardar(e)}
        noValidate
        className="flex flex-col gap-6"
      >
        <div className="flex flex-col gap-3">
          {/* Foco inicial: el primer campo es un selector y abriría su lista sobre el formulario. */}
          <p
            id={idAyuda}
            tabIndex={-1}
            data-autofocus
            className={`${HINT_CLS} rounded-[9px] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]`}
          >
            Los campos con * son obligatorios.
          </p>
          <AvisosOpciones
            status={opciones.status}
            sinCatalogo={sinCatalogo}
            onReintentar={() => {
              // El botón desaparece al pulsarlo.
              document.getElementById(idAyuda)?.focus();
              opciones.recargar();
            }}
          />
        </div>
        <Seccion titulo="Identificación">
          <CampoSelector
            {...selector("templateProcedureCode")}
            onChange={cambiarCodigo}
            opciones={codigos}
            deshabilitado={guardando}
          />
          {texto("procedureName", "Si lo dejas vacío se usa el nombre del catálogo.")}
          <CampoSelector {...selector("vehicleTariffClassId")} opciones={clases} deshabilitado={guardando} />
          {texto("variant", "Vacía es la fila base. Las variantes no se cotizan.")}
          <CampoSelector
            {...selector("flitTypeRaw")}
            valor={conVariante ? VARIANTE : valores.flitTypeRaw}
            opciones={conVariante ? [{ value: VARIANTE, label: VARIANTE }] : tipos}
            ayuda={ayudaTipo}
            deshabilitado={guardando || conVariante}
          />
        </Seccion>
        <Seccion titulo="Conceptos" ayuda="Pesos enteros. Vacío significa NO APLICA; 0 es un valor de cero pesos.">
          {CONCEPTOS.map((c) => (
            <CampoPesos key={c} {...pesos(c)} />
          ))}
        </Seccion>
        <Seccion titulo="Total y control">
          {fila && noCotiza && (
            <InlineAlert tone="info" vivo={false} className="sm:col-span-2">
              Puedes corregir el TOTAL, pero esta fila no se usa al cotizar.
            </InlineAlert>
          )}
          <CampoPesos {...pesos("totalCop")} etiqueta="TOTAL (pesos)" ayuda="Vacío o 0 deja la tarifa No disponible." />
          <div>
            <ListaDefinicion
              columnas={2}
              vacio="—"
              items={CALCULADOS.map((c) => ({ termino: c.encabezado, valor: fila && c.texto(fila) }))}
            />
            <p className={HINT_CLS}>{fila ? "El servidor los calcula al guardar." : "Se calculan al guardar."}</p>
          </div>
        </Seccion>
        <Seccion titulo="Documento">
          {texto("documentName")}
          {texto("sourcePage")}
          <div className="sm:col-span-2">{texto("observation", undefined, true)}</div>
        </Seccion>
      </form>
    </Modal>
  );
}
