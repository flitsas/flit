import { useState, type CSSProperties, type FormEvent } from "react";
import { Link } from "wouter";
import { Confirmar, Notice } from "../components/ui";
import { conPunto, descarga, formatDate, trpc } from "../lib/trpc";

type Cual = "membrete" | "firma";
const TOPE = 400 * 1024;
const TEXTOS: Record<Cual, { titulo: string; ayuda: string; vacio: string; cargado: string; quitado: string; sin: string }> = {
  membrete: { titulo: "Membrete", ayuda: "Encabeza todas las hojas del documento. Funciona mejor una imagen horizontal, con fondo blanco o transparente.", vacio: "Sin membrete: el documento sale en hoja en blanco.", cargado: "Membrete cargado", quitado: "Membrete quitado.", sin: "Aún no hay membrete" },
  firma: { titulo: "Firma", ayuda: "Va sobre el nombre de quien suscribe. Usa la firma sobre fondo blanco o transparente.", vacio: "Sin firma: el documento deja el espacio para firmar a mano.", cargado: "Firma cargada", quitado: "Firma quitada.", sin: "Aún no hay firma" },
};

function Imagen({ cual, tiene, version, puedeEditar, onChange }: { cual: Cual; tiene: boolean; version: string; puedeEditar: boolean; onChange: (text: string, tone?: "ok" | "error") => void }) {
  const [ocupado, setOcupado] = useState(false);
  const t = TEXTOS[cual];
  const url = descarga(`/api/papeleria/${cual}`);
  const enviar = async (file: File | undefined) => {
    if (!file) return;
    if (!["image/png", "image/jpeg"].includes(file.type)) { onChange("La imagen debe ser PNG o JPG.", "error"); return; }
    if (file.size > TOPE) { onChange("La imagen pesa más de 400 KB. Redúcela y vuelve a cargarla.", "error"); return; }
    setOcupado(true);
    try {
      const response = await fetch(url, { method: "PUT", headers: { "Content-Type": file.type }, body: file, credentials: "same-origin" });
      if (!response.ok) throw new Error(((await response.json().catch(() => null)) as { error?: string } | null)?.error ?? "No fue posible cargar la imagen.");
      onChange(`${t.cargado}: ya sale en los documentos.`);
    } catch (failure) { onChange((failure as Error).message, "error"); } finally { setOcupado(false); }
  };
  const quitar = async () => {
    setOcupado(true);
    try {
      const response = await fetch(url, { method: "DELETE", credentials: "same-origin" });
      if (!response.ok) throw new Error("No fue posible quitar la imagen.");
      onChange(t.quitado);
    } catch (failure) { onChange((failure as Error).message, "error"); } finally { setOcupado(false); }
  };
  return (
    <section className="panel">
      <p className="eyebrow">{t.titulo}</p>
      <h2>{tiene ? t.cargado : t.sin}</h2>
      <p className="panel__lead">{t.ayuda}</p>
      <div className={`sheet sheet--${cual}`}>
        {tiene ? <img src={`${url}${url.includes("?") ? "&" : "?"}v=${encodeURIComponent(version)}`} alt={`${t.titulo} de la empresa`} /> : <p>{t.vacio}</p>}
      </div>
      {puedeEditar && (
        <div className="sheet__actions">
          <label className={`button button--primary button--small${ocupado ? " is-disabled" : ""}`}>
            {ocupado ? "Cargando" : tiene ? "Cambiar la imagen" : "Subir una imagen"}
            <input className="sr-only" type="file" accept="image/png,image/jpeg" disabled={ocupado} onChange={event => { void enviar(event.target.files?.[0]); event.target.value = ""; }} />
          </label>
          {tiene && <Confirmar peligro pregunta="Los documentos por enviar saldrán sin ella." si="Sí, quitar" disabled={ocupado} onConfirm={() => void quitar()}>Quitar</Confirmar>}
          <small>PNG o JPG, hasta 400 KB.</small>
        </div>
      )}
    </section>
  );
}

/** Plantilla de los derechos de petición: membrete, firma y pie de página de la empresa. */
export function Plantilla() {
  const utils = trpc.useUtils();
  const estado = trpc.papeleria.estado.useQuery();
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const [pie, setPie] = useState<string | null>(null);
  const guardar = trpc.papeleria.guardarPie.useMutation({
    onSuccess: async () => { await utils.papeleria.invalidate(); setPie(null); setAviso({ tone: "ok", text: "Pie de página guardado." }); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  if (estado.isLoading) return <p className="panel" role="status">Cargando la plantilla</p>;
  if (estado.isError && !estado.data) return <p className="panel" role="alert">No fue posible cargar la plantilla. {estado.error.message}</p>;
  const data = estado.data!;
  const cambio = (text: string, tone: "ok" | "error" = "ok") => { setAviso({ tone, text }); if (tone === "ok") void utils.papeleria.invalidate(); };
  const texto = pie ?? data.pie;
  const submit = (event: FormEvent) => { event.preventDefault(); setAviso(null); guardar.mutate({ pie: texto }); };

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/plantilla.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Derechos de petición</p>
          <h1>Plantilla de documentos</h1>
        </div>
        <div className="admin__actions">
          {data.puedeEditar && <Link className="button button--ghost" href="/peticiones?datos=1">Datos de quien firma</Link>}
          {data.muestra && <a className="button button--primary" href={descarga(`/api/peticiones/${data.muestra.id}.pdf`)} target="_blank" rel="noopener">Ver un documento</a>}
        </div>
        <p className="admin__count">El membrete, la firma y el pie de página salen en todos los derechos de petición, las insistencias y las cartas de cambio de infractor de la empresa.{data.actualizado ? ` Último cambio: ${conPunto(formatDate(data.actualizado) ?? "")}` : ""}</p>
      </div>

      {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
      {!data.puedeEditar && <Notice tone="ok">Tu cuenta puede ver la plantilla. La cambia quien administra la empresa.</Notice>}

      <Imagen cual="membrete" tiene={data.membrete} version={data.actualizado ?? ""} puedeEditar={data.puedeEditar} onChange={cambio} />
      <Imagen cual="firma" tiene={data.firma} version={data.actualizado ?? ""} puedeEditar={data.puedeEditar} onChange={cambio} />

      <section className="panel">
        <p className="eyebrow">Pie de página</p>
        <h2>Una línea al final de cada hoja</h2>
        <p className="panel__lead">Sirve para la dirección, el teléfono o el sitio web de la empresa.</p>
        <form className="modal__form" onSubmit={submit}>
          <label className="field">
            <span>Texto del pie</span>
            <input type="text" value={texto} onChange={event => setPie(event.target.value)} maxLength={200} disabled={!data.puedeEditar} placeholder="Carrera 48 # 26-85, Medellín · www.empresa.com" autoComplete="off" />
          </label>
          {data.puedeEditar && <div className="modal__actions"><button className="button button--primary" type="submit" disabled={guardar.isPending || texto.trim() === data.pie}>{guardar.isPending ? "Guardando" : "Guardar el pie"}</button></div>}
        </form>
      </section>
    </section>
  );
}
