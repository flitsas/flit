import { useState, type FormEvent } from "react";
import { Search } from "lucide-react";
import { contratosDeTabla, ejemploContratosCsv, type ContratosLeidos } from "@shared/contratos";
import { Confirmar, Modal, Notice } from "../../components/ui";
import { tablaDeArchivo } from "../../lib/tablaDeArchivo";
import { cuenta, formatDate, formatMoney, formatNumber, formatPlainDay, trpc } from "../../lib/trpc";
import { useEnCurso } from "../../lib/enCurso";

/** Baja el archivo de ejemplo de la carga, armado en el navegador: no pide nada al servidor. */
function bajarEjemplo() {
  const url = URL.createObjectURL(new Blob([ejemploContratosCsv()], { type: "text/csv;charset=utf-8" }));
  const enlace = document.createElement("a");
  enlace.href = url; enlace.download = "ejemplo-contratos.csv";
  document.body.appendChild(enlace); enlace.click(); enlace.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** Carga los contratos desde un archivo de la empresa: se lee en el navegador, se muestra qué se encontró y se confirma. */
export function CargarContratos({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [leido, setLeido] = useState<ContratosLeidos | null>(null);
  const [agregar, setAgregar] = useState(false);
  const [pendiente, setPendiente] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const cargar = trpc.contratos.cargar.useMutation();
  const leer = async (file: File | undefined) => {
    if (!file) return;
    setNotice(null); setLeido(null);
    try {
      const resultado = contratosDeTabla(await tablaDeArchivo(file));
      if (!resultado.conTitulos || !resultado.columnas.referencia) throw new Error("El archivo debe tener una fila de títulos con la placa y el número del contrato (por ejemplo «Placa» y «No. Contrato»). Sin ella la plataforma no adivina columnas, para no tomar por error un nombre o un documento.");
      if (resultado.filas.length === 0) throw new Error(resultado.finAntes ? `En ${cuenta(resultado.finAntes, "fila", "filas")} la fecha de fin es anterior a la de inicio, y no hay otras filas para cargar.` : "No se encontraron filas con placa, número de contrato y fecha de inicio.");
      setLeido(resultado);
    } catch (failure) { setNotice({ tone: "error", text: (failure as Error).message }); }
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!leido) return;
    setNotice(null); setPendiente(true);
    let nuevos = 0, actualizados = 0;
    const fuera = new Set<string>();
    try {
      for (let i = 0; i < leido.filas.length; i += 2000) {
        const result = await cargar.mutateAsync({ filas: leido.filas.slice(i, i + 2000), agregar });
        nuevos += result.nuevos; actualizados += result.actualizados;
        for (const placa of result.fueraDeFlota) fuera.add(placa);
      }
      await Promise.all([utils.contratos.invalidate(), utils.flota.invalidate()]);
      setLeido(null);
      const placas = [...fuera];
      const cargados = [nuevos ? cuenta(nuevos, "contrato nuevo", "contratos nuevos") : "", actualizados ? `${cuenta(actualizados, "contrato que ya estaba", "contratos que ya estaban")} con sus fechas al día` : ""].filter(Boolean).join(" y ");
      setNotice({
        tone: "ok",
        text: `${cargados ? `Quedaron cargados ${cargados}.` : "No había contratos para cargar."}${placas.length ? ` ${placas.length === 1 ? "La placa" : `Estas ${formatNumber(placas.length)} placas`} no ${placas.length === 1 ? "está" : "están"} en la flota y no se ${placas.length === 1 ? "cuenta" : "cuentan"} como ${placas.length === 1 ? "vehículo" : "vehículos"}: ${placas.slice(0, 15).join(", ")}${placas.length > 15 ? " y otras" : ""}. Agrégalas a la flota si son de la empresa.` : ""}`,
      });
    } catch (failure) {
      await utils.contratos.invalidate();
      setNotice({ tone: "error", text: `${(failure as Error).message}${nuevos + actualizados ? ` Alcanzaron a cargarse ${formatNumber(nuevos + actualizados)} contratos.` : ""}` });
    } finally { setPendiente(false); }
  };
  const abiertos = leido?.filas.filter(item => !item.hasta).length ?? 0;
  return (
    <Modal title="Cargar contratos" lead="Sube un archivo de Excel o CSV con la placa, el número del contrato y sus fechas de inicio y de fin. Un contrato sin fecha de fin se toma como vigente." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void leer(event.target.files?.[0])} />
          <small>El archivo se lee en tu equipo. A la plataforma solo viajan la placa, el número del contrato y las fechas: los nombres y documentos de los clientes no salen de tu equipo.</small>
          <small><button className="link" type="button" onClick={bajarEjemplo}>Descargar un archivo de ejemplo</button> con los títulos que la plataforma reconoce: placa, número del contrato, fecha de inicio y fecha de fin.</small>
        </label>
        {leido && (
          <dl className="facts">
            <div><dt>Contratos en el archivo</dt><dd>{formatNumber(leido.filas.length)}<small>{abiertos ? `${formatNumber(abiertos)} sin fecha de fin` : "Todos con fecha de fin"}</small></dd></div>
            <div><dt>Número del contrato</dt><dd>{leido.filas[0].referencia}<small>{leido.columnas.referencia ? `Tomado de: ${leido.columnas.referencia}` : "No se encontró la columna"}</small></dd></div>
            <div><dt>Fechas</dt><dd>{formatPlainDay(leido.filas[0].desde)}<small>{[leido.columnas.desde ? `Inicio: ${leido.columnas.desde}` : "", leido.columnas.hasta ? `Fin: ${leido.columnas.hasta}` : "Sin columna de fin"].filter(Boolean).join(". ")}</small></dd></div>
            {leido.incompletas > 0 && <div><dt>Filas incompletas</dt><dd>{formatNumber(leido.incompletas)}<small>Sin contrato o sin inicio: no se cargan</small></dd></div>}
            {leido.finAntes > 0 && <div><dt>Fechas que no cuadran</dt><dd>{formatNumber(leido.finAntes)}<small>La fecha de fin es anterior a la de inicio: no se cargan</small></dd></div>}
            {leido.repetidas > 0 && <div><dt>Filas repetidas</dt><dd>{formatNumber(leido.repetidas)}<small>Misma placa y mismo contrato: se toma la última fila</small></dd></div>}
          </dl>
        )}
        {leido && (
          <label className="check">
            <input type="checkbox" checked={agregar} onChange={event => setAgregar(event.target.checked)} />
            <span>Agregar a la flota las placas del archivo que aún no estén</span>
          </label>
        )}
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={pendiente || !leido}>{pendiente ? "Cargando" : leido ? `Cargar ${cuenta(leido.filas.length, "contrato", "contratos")}` : "Cargar"}</button>
        </div>
      </form>
    </Modal>
  );
}

/**
 * Enlaces de solo lectura para el cliente de un contrato. Quien tenga el enlace ve los comparendos atribuidos a ese
 * contrato, en qué va su cobro y la carpeta PESV del vehículo; no ve nada más de la empresa. El enlace completo se muestra una sola vez.
 */
function EnlacesLocatario({ referencia, puede, onClose }: { referencia: string; puede: boolean; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [dias, setDias] = useState(90);
  const [nuevo, setNuevo] = useState<{ url: string; vence: string } | null>(null);
  const [copiado, setCopiado] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const enlaces = trpc.locatario.enlaces.useQuery({ referencia });
  const crear = trpc.locatario.crear.useMutation({
    onSuccess: async result => { setNuevo({ url: `${window.location.origin}${result.ruta}`, vence: String(result.vence) }); setCopiado(false); await utils.locatario.enlaces.invalidate({ referencia }); },
    onError: failure => setNotice({ tone: "error", text: failure.message }),
  });
  const revocando = useEnCurso((v: { id: number }) => v.id);
  const revocar = trpc.locatario.revocar.useMutation({
    onMutate: revocando.empezar, onSettled: revocando.terminar,
    onSuccess: async () => { setNotice({ tone: "ok", text: "El enlace quedó revocado: ya no abre." }); await utils.locatario.enlaces.invalidate({ referencia }); },
    onError: failure => setNotice({ tone: "error", text: failure.message }),
  });
  const copiar = async () => { if (!nuevo) return; try { await navigator.clipboard.writeText(nuevo.url); setCopiado(true); } catch { setCopiado(false); } };
  const vigentes = (enlaces.data ?? []).filter(item => item.vigente);
  return (
    <Modal title={`Enlace para el cliente del contrato ${referencia}`} lead="Con el enlace, el cliente ve en solo lectura los comparendos atribuidos a este contrato, en qué va su cobro y la carpeta del vehículo para su Plan Estratégico de Seguridad Vial: documentos, impuesto, siniestros, mantenimiento e infracciones por código. No ve costos ni nada más de la empresa, ni necesita cuenta." onClose={onClose}>
      <div className="modal__form">
        {nuevo && (
          <div className="field">
            <span>Enlace nuevo</span>
            <code className="enlace__url">{nuevo.url}</code>
            <small>Cópialo ahora: por seguridad la plataforma no lo vuelve a mostrar. Compártelo solo con el cliente de este contrato. Vence el {formatDate(nuevo.vence)}</small>
            <div className="modal__actions"><button className="button button--primary button--small" type="button" onClick={() => void copiar()}>{copiado ? "Copiado" : "Copiar el enlace"}</button></div>
          </div>
        )}
        {puede && !nuevo && (
          <form className="toolbar" onSubmit={event => { event.preventDefault(); setNotice(null); crear.mutate({ referencia, dias }); }}>
            <label className="field">
              <span>Vigencia</span>
              <select value={dias} onChange={event => setDias(Number(event.target.value))}>
                <option value={30}>30 días</option>
                <option value={90}>90 días</option>
                <option value={180}>180 días</option>
              </select>
            </label>
            <button className="button button--primary" type="submit" disabled={crear.isPending}>{crear.isPending ? "Creando" : "Crear enlace"}</button>
          </form>
        )}
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        {enlaces.data && enlaces.data.length > 0 && (
          <ul className="approvals">
            {enlaces.data.map(item => (
              <li key={item.id}>
                <div className="approvals__main">
                  <strong className="mono">{item.prefijo}</strong>
                  <span>{item.vigente ? `Vigente hasta el ${formatDate(item.vence)}` : item.revocado ? `Revocado el ${formatDate(item.revocado)}` : `Venció el ${formatDate(item.vence)}`}</span>
                  <small>Creado el {formatDate(item.creado)} · {item.usos === 0 ? "Aún no se ha abierto" : `${cuenta(item.usos, "apertura", "aperturas")}; la última, el ${formatDate(item.ultimoUso)}`}</small>
                </div>
                {puede && item.vigente && (
                  <div className="approvals__actions">
                    <Confirmar peligro pregunta="¿Revocar este enlace? El cliente ya no podrá abrirlo." si="Revocar" disabled={revocando.esta(item.id)} onConfirm={() => { setNotice(null); revocar.mutate({ id: item.id }); }}>Revocar</Confirmar>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
        {enlaces.data && enlaces.data.length === 0 && !nuevo && <p className="modal__note">Este contrato aún no tiene enlaces.</p>}
        {vigentes.length > 0 && <p className="modal__note">{cuenta(vigentes.length, "enlace vigente", "enlaces vigentes")}. Un enlace revocado o vencido deja de abrir en el acto.</p>}
        <div className="modal__actions"><button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button></div>
      </div>
    </Modal>
  );
}

/** Los contratos cargados, de mayor a menor valor en comparendos. Tocar uno muestra sus comparendos. */
export function ListaContratos({ onPick, puede }: { onPick: (referencia: string) => void; puede: boolean }) {
  const utils = trpc.useUtils();
  const [q, setQ] = useState("");
  const [pagina, setPagina] = useState(1);
  const [error, setError] = useState("");
  const [porQuitar, setPorQuitar] = useState<number | null>(null);
  const [enlace, setEnlace] = useState<string | null>(null);
  const lista = trpc.contratos.lista.useQuery({ q, pagina }, { placeholderData: previous => previous });
  const quitar = trpc.contratos.quitar.useMutation({ onSuccess: () => { setPorQuitar(null); return utils.contratos.invalidate(); }, onError: failure => setError(failure.message) });
  if (!lista.data) return null;
  const pages = Math.max(1, Math.ceil(lista.data.total / lista.data.porPagina));
  return (
    <section className="panel" id="contratos">
      <div className="panel__head">
        <div>
          <p className="eyebrow">Contratos</p>
          <h2>{lista.data.total === 1 ? "1 contrato" : `${formatNumber(lista.data.total)} contratos`}{q ? " con esa búsqueda" : " cargados"}</h2>
        </div>
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={q} onChange={event => { setQ(event.target.value); setPagina(1); }} placeholder="Placa o contrato" aria-label="Buscar por placa o número de contrato" maxLength={40} />
        </label>
      </div>
      {error && <Notice tone="error">{error}</Notice>}
      <ul className="approvals approvals--wide">
        {lista.data.contratos.map(item => (
          <li key={item.id}>
            <div className="approvals__main">
              <strong className="mono">{item.referencia}</strong>
              <span>Placa {item.placa} · {item.vigente ? "Vigente" : item.hasta ? "Terminado" : "Aún no empieza"}</span>
              <small>Desde el {formatPlainDay(item.desde)}{item.hasta ? ` hasta el ${formatPlainDay(item.hasta)}` : ", sin fecha de fin"}</small>
            </div>
            <p className="approvals__figure"><strong>{item.comparendos === 0 ? "Sin comparendos" : formatMoney(item.valor)}</strong>{item.comparendos > 0 && <span>{item.comparendos === 1 ? "1 comparendo" : `${formatNumber(item.comparendos)} comparendos`}</span>}</p>
            <div className="approvals__actions">
              {porQuitar === item.id ? (
                <>
                  <small className="approvals__note">{item.comparendos > 0 ? "Sus comparendos quedan sin contrato." : "¿Quitar este contrato?"}</small>
                  <button className="button button--ghost button--small" type="button" onClick={() => setPorQuitar(null)}>Cancelar</button>
                  <button className="button button--danger button--small" type="button" disabled={quitar.isPending} onClick={() => { setError(""); quitar.mutate({ id: item.id }); }}>Sí, quitar</button>
                </>
              ) : (
                <>
                  {item.comparendos > 0 && <button className="button button--ghost button--small" type="button" onClick={() => onPick(item.referencia)}>Ver comparendos</button>}
                  <button className="button button--ghost button--small" type="button" onClick={() => setEnlace(item.referencia)}>Enlace para el cliente</button>
                  {puede && <button className="button button--ghost button--small" type="button" onClick={() => { setError(""); setPorQuitar(item.id); }}>Quitar</button>}
                </>
              )}
            </div>
          </li>
        ))}
      </ul>
      {pages > 1 && (
        <nav className="pager" aria-label="Páginas de contratos">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => setPagina(pagina - 1)}>Anterior</button>
          <span>Página {pagina} de {formatNumber(pages)}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => setPagina(pagina + 1)}>Siguiente</button>
        </nav>
      )}
      {enlace && <EnlacesLocatario referencia={enlace} puede={puede} onClose={() => setEnlace(null)} />}
    </section>
  );
}
