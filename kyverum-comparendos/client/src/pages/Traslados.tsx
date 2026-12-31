import { useState, type CSSProperties, type FormEvent } from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { TRASLADO, type EstadoTraslado } from "@shared/traslado";
import { Confirmar, Modal, Notice } from "../components/ui";
import { descarga, formatDay, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";
import { PanelSede, Radicar } from "./traslados/Sede";

const VISTAS = ["con50", "con25", "sin_descuento", "tramite", "trasladados", "rechazados"] as const;
type Vista = (typeof VISTAS)[number];
const TITULO: Record<Vista, string> = { con50: "Con 50 % de descuento", con25: "Con 25 % de descuento", sin_descuento: "Ya sin descuento", tramite: "En trámite", trasladados: "Trasladados", rechazados: "Rechazados" };
const ELEGIBLES: Vista[] = ["con50", "con25", "sin_descuento"];
const plural = (n: number, uno: string, varios: string) => `${formatNumber(n)} ${n === 1 ? uno : varios}`;

const cartaGuardada = (id: number) => descarga(`/api/traslados/carta/${id}.pdf`);

/**
 * Datos del conductor para armar la carta. La carta queda guardada (cifrada) y unida al trámite de cada comparendo, y
 * el conductor queda registrado (cifrado) para la placa. Al terminar, el mismo diálogo ofrece registrar o radicar.
 */
function Carta({ numeros, enLinea, registrando, onRegistrar, onRadicar, onClose }: {
  numeros: string[]; enLinea: boolean; registrando: boolean; onRegistrar: () => void; onRadicar: (documento: string) => void; onClose: () => void;
}) {
  const utils = trpc.useUtils();
  const [estado, setEstado] = useState<"datos" | "generando" | "lista">("datos");
  const [error, setError] = useState("");
  const [guardada, setGuardada] = useState<number | null>(null);
  const [documento, setDocumento] = useState("");
  const generar = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const datos = new URLSearchParams([...new FormData(event.currentTarget)].map(([clave, valor]) => [clave, String(valor)]));
    // La pestaña se abre en el clic para que el navegador no la bloquee; el PDF llega después.
    const ventana = window.open("", "_blank");
    setEstado("generando"); setError("");
    try {
      const respuesta = await fetch(descarga("/api/traslados/carta.pdf"), { method: "POST", body: datos, credentials: "same-origin" });
      if (!respuesta.ok) throw new Error((await respuesta.text()) || "No fue posible generar la carta.");
      const url = URL.createObjectURL(await respuesta.blob());
      if (ventana) ventana.location.href = url;
      else { const enlace = document.createElement("a"); enlace.href = url; enlace.download = "cambio-de-infractor.pdf"; enlace.click(); }
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
      setGuardada(Number(respuesta.headers.get("X-Carta")) || null);
      setDocumento(datos.get("documento") ?? "");
      setEstado("lista");
      void Promise.all([utils.traslados.invalidate(), utils.sede.invalidate()]);
    } catch (failure) {
      ventana?.close();
      setError((failure as Error).message);
      setEstado("datos");
    }
  };
  if (estado === "lista") {
    return (
      <Modal title="Carta de cambio de infractor" lead={`La carta de ${plural(numeros.length, "comparendo", "comparendos")} se abrió en otra pestaña.`} onClose={onClose}>
        <div className="modal__form">
          {guardada
            ? <Notice tone="ok">La carta quedó guardada con el trámite. La puedes abrir de nuevo desde la lista de cambio de infractor o aquí.</Notice>
            : <Notice tone="error">La carta se generó, pero no quedó guardada en la plataforma. Descárgala desde la otra pestaña antes de cerrarla.</Notice>}
          <p className="panel__lead">El siguiente paso es {enLinea ? "radicar la solicitud en la sede electrónica" : "registrar la solicitud"}: la carta queda unida a {numeros.length === 1 ? "su trámite" : "cada trámite"}.</p>
          <div className="modal__actions">
            <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
            {guardada && <a className="button button--ghost" href={cartaGuardada(guardada)} target="_blank" rel="noopener">Abrir la carta</a>}
            {enLinea
              ? <button className="button button--primary" type="button" onClick={() => onRadicar(documento)}>Radicar la solicitud</button>
              : <button className="button button--primary" type="button" disabled={registrando} onClick={onRegistrar}>{registrando ? "Registrando" : "Registrar la solicitud"}</button>}
          </div>
        </div>
      </Modal>
    );
  }
  return (
    <Modal title="Carta de cambio de infractor" lead={`Solicitud de la empresa y aceptación del conductor para ${plural(numeros.length, "comparendo", "comparendos")}. Sale una carta por autoridad, con el membrete y la firma de la plantilla.`} onClose={onClose}>
      <form className="modal__form" onSubmit={event => void generar(event)}>
        <input type="hidden" name="numeros" value={numeros.join(",")} />
        <label className="field"><span>Nombre completo del conductor</span><input name="nombre" type="text" required minLength={5} maxLength={120} autoComplete="off" /></label>
        <div className="modal__pair">
          <label className="field"><span>Tipo de documento</span>
            <select name="tipo" defaultValue="CC"><option value="CC">Cédula de ciudadanía</option><option value="CE">Cédula de extranjería</option><option value="PPT">Permiso por protección temporal</option><option value="PA">Pasaporte</option></select>
          </label>
          <label className="field"><span>Número de documento</span><input name="documento" type="text" required pattern="[A-Za-z0-9]{4,20}" maxLength={20} autoComplete="off" inputMode="numeric" /></label>
        </div>
        <div className="modal__pair">
          <label className="field"><span>Licencia de conducción</span><input name="licencia" type="text" required minLength={3} maxLength={30} autoComplete="off" /></label>
          <label className="field"><span>Categoría</span><input name="categoria" type="text" maxLength={6} autoComplete="off" placeholder="B1" /></label>
        </div>
        <div className="modal__pair">
          <label className="field"><span>Correo del conductor</span><input name="correo" type="email" maxLength={160} autoComplete="off" /></label>
          <label className="field"><span>Teléfono</span><input name="telefono" type="tel" maxLength={30} autoComplete="off" /></label>
        </div>
        <label className="field"><span>Dirección de notificación</span><input name="direccion" type="text" maxLength={160} autoComplete="off" /><small>La carta queda guardada con el trámite y el conductor queda registrado para esta placa, cifrado: así el sistema prepara la radicación sin volver a pedirlo.</small></label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={estado === "generando"}>{estado === "generando" ? "Generando la carta" : "Generar la carta en PDF"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Cambio de infractor: comparendos de cámara que el conductor puede asumir, con el descuento que queda y su trámite. */
export function Traslados() {
  const utils = trpc.useUtils();
  const [, navigate] = useLocation();
  const search = new URLSearchParams(useSearch());
  const ver: Vista = VISTAS.find(item => item === search.get("ver")) ?? "con50";
  const q = (search.get("q") ?? "").slice(0, 40);
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const go = (changes: Record<string, string>) => {
    const next = new URLSearchParams(search);
    next.delete("pagina");
    for (const [key, value] of Object.entries(changes)) { if (value) next.set(key, value); else next.delete(key); }
    setElegidos([]);
    navigate(`/cambio-de-infractor${next.size ? `?${next}` : ""}`, { replace: "q" in changes });
  };
  const lista = trpc.traslados.lista.useQuery({ ver, q, pagina }, { placeholderData: previous => previous, refetchInterval: 120_000 });
  const puede = usePuedeGestionar();
  const [elegidos, setElegidos] = useState<string[]>([]);
  const [carta, setCarta] = useState<string[] | null>(null);
  const [radicar, setRadicar] = useState<{ numeros: string[]; documento?: string } | null>(null);
  const me = trpc.auth.me.useQuery(undefined, { staleTime: 60_000 });
  const sede = trpc.sede.estado.useQuery(undefined, { refetchInterval: 60_000 });
  const enLinea = Boolean(sede.data?.conectada);
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const HECHO: Record<EstadoTraslado | "quitar", string> = { solicitado: "con la solicitud registrada", aceptado: "con la aceptación del conductor", aprobado: "como aprobado por la autoridad", rechazado: "como rechazado", quitar: "sin registro de trámite" };
  const registrando = useEnCurso((v: { numeros: string[] }) => v.numeros);
  const registrar = trpc.traslados.registrar.useMutation({
    onMutate: registrando.empezar, onSettled: registrando.terminar,
    onSuccess: async (result, input) => { await Promise.all([utils.traslados.invalidate(), utils.flota.detalle.invalidate(), utils.tareas.invalidate()]); setElegidos([]); setAviso({ tone: "ok", text: `${result.cambiados === 1 ? "1 comparendo quedó" : `${formatNumber(result.cambiados)} comparendos quedaron`} ${HECHO[input.estado]}.` }); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  const marcar = (numeros: string[], estado: EstadoTraslado | "quitar") => { setAviso(null); registrar.mutate({ numeros, estado }); };

  if (lista.isLoading) return <p className="panel" role="status">Cargando los comparendos</p>;
  if (lista.isError && !lista.data) return <p className="panel" role="alert">No fue posible cargar los comparendos. {lista.error.message}</p>;
  const data = lista.data!;
  const elegible = ELEGIBLES.includes(ver);
  const pages = Math.max(1, Math.ceil(data.total / data.porPagina));
  const base = descarga("/api/exportar/traslados.xlsx");
  const conDescuento = data.cifras.con50.n + data.cifras.con25.n;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/contraventor.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Comparendos de cámara</p>
          <h1>Cambio de infractor</h1>
        </div>
        <div className="admin__actions">
          <a className="button button--ghost" href={`${base}${base.includes("?") ? "&" : "?"}${new URLSearchParams({ ver })}`}>Descargar Excel</a>
          <a className="button button--primary" href="https://www.runt.gov.co" target="_blank" rel="noopener noreferrer">Ir a la sede electrónica</a>
        </div>
        <p className="admin__count">
          {conDescuento === 0 ? "Hoy ningún comparendo de cámara está dentro de los plazos de descuento." : <><strong>{plural(conDescuento, "comparendo", "comparendos")}</strong> todavía {conDescuento === 1 ? "puede" : "pueden"} pasar al conductor con descuento.</>} El conductor que lo asume paga con descuento si hace el curso a tiempo: la mitad hasta el día 11 hábil y el 75 % hasta el 26.
        </p>
      </div>

      <details className="panel steps">
        <summary>Cómo se hace el cambio de infractor</summary>
        <ol>
          <li><strong>La empresa radica la solicitud.</strong> En la sede electrónica del RUNT, menú «Infracciones foto multa», opción «Cambio de infractor de foto multa». Se entra con el NIT de la empresa y se indican el número del comparendo y el documento del conductor. No pide documentos adjuntos.</li>
          <li><strong>El conductor acepta.</strong> Entra a la misma sede con su propio usuario y acepta bajo juramento. Debe ser mayor de edad, estar inscrito y activo en el RUNT y tener un correo registrado.</li>
          <li><strong>La autoridad de tránsito aprueba.</strong> Cuando el cambio queda en firme, el conductor hace el curso y paga con descuento, y el comparendo deja de estar a nombre de la empresa.</li>
        </ol>
        <p>Solo aplica a comparendos de cámara que sigan pendientes, sin resolución. No aplica a los de seguro obligatorio ni revisión técnico-mecánica. Los descuentos exigen el curso y corren desde que la empresa recibe el comparendo: 50 % hasta el día 11 hábil y 25 % hasta el día 26 hábil. Ninguna norma dice que el plazo vuelva a empezar para el conductor, así que por prudencia se cuenta el de la empresa. Algunas autoridades piden además una carta de la empresa con la aceptación firmada del conductor: se genera desde aquí.</p>
      </details>

      {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}

      <PanelSede nit={me.data?.empresa?.nit ?? ""} onAviso={setAviso} />

      <section className="panel">
        <div className="panel__head">
          <div>
            <p className="eyebrow">{TITULO[ver]}</p>
            <h2>{plural(data.total, "comparendo", "comparendos")} por {formatMoney(data.valor)}{elegible && data.ahorro > 0 ? `; el conductor ahorra ${formatMoney(data.ahorro)}` : ""}</h2>
          </div>
          <label className="toolbar__search">
            <Search size={18} aria-hidden="true" />
            <input type="search" value={q} onChange={event => go({ q: event.target.value })} placeholder="Placa, contrato, número o autoridad" aria-label="Buscar por placa, contrato, número de comparendo o autoridad" maxLength={40} />
          </label>
        </div>
        <div className="quick" role="group" aria-label="Filtrar por situación">
          {VISTAS.filter(item => data.cifras[item].n > 0 || item === ver || item === "con50").map(item => (
            <button key={item} type="button" className="filter" aria-pressed={ver === item} onClick={() => { setAviso(null); go({ ver: item === "con50" ? "" : item }); }}>{TITULO[item]} <b>{formatNumber(data.cifras[item].n)}</b></button>
          ))}
        </div>
        {ver === "sin_descuento" && <p className="panel__lead">Ya pasaron los plazos de descuento. La solicitud todavía se puede intentar mientras el comparendo siga pendiente, pero puede ser rechazada por fecha.</p>}
        {ver === "trasladados" && <p className="panel__lead">Comparendos con cambio aprobado o que dejaron de figurar a nombre de la empresa después de la solicitud.</p>}

        {elegible && puede && elegidos.length > 0 && (
          <p className="batch">
            <span>{plural(elegidos.length, "comparendo elegido", "comparendos elegidos")}. Para una misma carta, elige los de un mismo conductor.</span>
            <span className="batch__actions">
              <button className="button button--ghost button--small" type="button" onClick={() => void navigator.clipboard?.writeText(elegidos.join("\n")).then(() => setAviso({ tone: "ok", text: "Números copiados." }), () => undefined)}>Copiar números</button>
              <button className="button button--ghost button--small" type="button" onClick={() => setCarta(elegidos)}>Carta en PDF</button>
              {enLinea
                ? <button className="button button--primary button--small" type="button" onClick={() => { setAviso(null); setRadicar({ numeros: elegidos.filter(numero => /^[0-9]{20}$/.test(numero)) }); }}>Radicar</button>
                : <button className="button button--primary button--small" type="button" disabled={elegidos.some(registrando.esta)} onClick={() => marcar(elegidos, "solicitado")}>Registrar la solicitud</button>}
            </span>
          </p>
        )}

        {data.filas.length === 0 ? (
          <p className="panel__lead">{q ? "Ningún comparendo coincide con la búsqueda." : "No hay comparendos en esta situación."}</p>
        ) : (
          <ul className="approvals approvals--wide">
            {data.filas.map(item => (
              <li key={item.numero}>
                <div className="approvals__main">
                  <span className="pick">
                    {elegible && puede && <input type="checkbox" checked={elegidos.includes(item.numero)} onChange={event => setElegidos(current => (event.target.checked ? [...current, item.numero].slice(0, 40) : current.filter(numero => numero !== item.numero)))} aria-label={`Elegir el comparendo ${item.numero}`} />}
                    <Link href={`/flota/comparendo/${item.numero}`} className="mono text-link" title="Ver la ficha del comparendo">{item.numero}</Link>
                  </span>
                  <span>{[item.placa ? `Placa ${item.placa}` : "", item.contrato ? `Contrato ${item.contrato}` : "", item.secretaria ?? ""].filter(Boolean).join(" · ")}</span>
                  <small>
                    Infracción {item.codigo ?? ""} del {formatPlainDay(item.fecha)}
                    {item.notificacion ? ` · Notificado el ${formatPlainDay(item.notificacion)}` : elegible ? " · Sin fecha de notificación: el plazo se cuenta desde la infracción" : ""}
                    {item.estado ? ` · ${TRASLADO[item.estado]}${item.actualizado ? ` desde el ${formatDay(item.actualizado)}` : ""}` : ""}
                  </small>
                </div>
                <p className="approvals__figure">
                  <strong>{formatMoney(elegible ? item.conDescuento : item.sancion)}</strong>
                  <span>{!elegible ? "sanción" : item.tramo === "sin_descuento" ? "sin descuento" : item.dias === 0 ? `${item.tramo} %: vence hoy` : `${item.tramo} %: ${plural(item.dias ?? 0, "día hábil", "días hábiles")}`}</span>
                </p>
                <div className="approvals__actions">
                  {item.carta && puede && <a className="button button--ghost button--small" href={cartaGuardada(item.carta)} target="_blank" rel="noopener" title="Abrir la carta guardada de este comparendo">Ver carta</a>}
                  {elegible && puede && <>
                    <button className="button button--ghost button--small" type="button" onClick={() => setCarta([item.numero])}>{item.carta ? "Nueva carta" : "Carta"}</button>
                    {enLinea && /^[0-9]{20}$/.test(item.numero)
                      ? <button className="button button--primary button--small" type="button" onClick={() => { setAviso(null); setRadicar({ numeros: [item.numero] }); }}>Radicar</button>
                      : <button className="button button--primary button--small" type="button" disabled={registrando.esta(item.numero)} onClick={() => marcar([item.numero], "solicitado")}>Registrar solicitud</button>}
                  </>}
                  {ver === "tramite" && puede && <>
                    <Confirmar className="button button--ghost button--small" pregunta="¿La autoridad o el conductor rechazaron el cambio?" si="Sí, rechazado" disabled={registrando.esta(item.numero)} onConfirm={() => marcar([item.numero], "rechazado")}>Rechazado</Confirmar>
                    {item.estado === "solicitado"
                      ? <button className="button button--primary button--small" type="button" disabled={registrando.esta(item.numero)} onClick={() => marcar([item.numero], "aceptado")}>El conductor aceptó</button>
                      : <Confirmar className="button button--primary button--small" pregunta="¿La autoridad ya aprobó el cambio?" si="Sí, aprobó" disabled={registrando.esta(item.numero)} onConfirm={() => marcar([item.numero], "aprobado")}>La autoridad aprobó</Confirmar>}
                  </>}
                  {ver === "trasladados" && item.estado === "aprobado" && puede && <button className="button button--ghost button--small" type="button" disabled={registrando.esta(item.numero)} onClick={() => marcar([item.numero], "aceptado")}>Devolver a en trámite</button>}
                  {(ver === "rechazados" || ver === "tramite") && puede && <Confirmar peligro className="button button--danger button--small" pregunta={ver === "rechazados" ? "¿Volver a intentar? Se borra el registro del trámite y el comparendo vuelve a la lista con descuento." : "¿Quitar el registro del trámite? Úsalo solo si se registró por error."} si={ver === "rechazados" ? "Sí, volver a intentar" : "Sí, quitar"} disabled={registrando.esta(item.numero)} onConfirm={() => marcar([item.numero], "quitar")}>{ver === "rechazados" ? "Volver a intentar" : "Quitar"}</Confirmar>}
                </div>
              </li>
            ))}
          </ul>
        )}
        {pages > 1 && (
          <nav className="pager" aria-label="Páginas de comparendos">
            <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => { const next = new URLSearchParams(search); next.set("pagina", String(pagina - 1)); navigate(`/cambio-de-infractor?${next}`); }}>Anterior</button>
            <span>Página {pagina} de {formatNumber(pages)}</span>
            <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => { const next = new URLSearchParams(search); next.set("pagina", String(pagina + 1)); navigate(`/cambio-de-infractor?${next}`); }}>Siguiente</button>
          </nav>
        )}
      </section>

      {carta && <Carta numeros={carta} enLinea={enLinea} registrando={carta.some(registrando.esta)}
        onRegistrar={() => { marcar(carta, "solicitado"); setCarta(null); }}
        onRadicar={documento => { const numeros = carta.filter(numero => /^[0-9]{20}$/.test(numero)); setCarta(null); setAviso(null); setRadicar({ numeros, documento }); }}
        onClose={() => setCarta(null)} />}
      {radicar && radicar.numeros.length > 0 && <Radicar numeros={radicar.numeros} documentoInicial={radicar.documento} onClose={() => { setRadicar(null); setElegidos([]); }} />}
    </section>
  );
}
