import { useState } from "react";
import type React from "react";
import { Link, useLocation, useSearch } from "wouter";
import { ARGUMENTO } from "@shared/argumentos";
import { Notice } from "../components/ui";
import { descarga, formatMoneyShort, formatNumber, trpc } from "../lib/trpc";
import { comparendos } from "./peticiones/comunes";
import { Confirmar, DatosPeticionario } from "./peticiones/Dialogos";
import { Documentos } from "./peticiones/Documentos";
import { PorGenerar } from "./peticiones/PorGenerar";

type Ver = "por_generar" | "generado" | "enviado";
const VISTAS: Ver[] = ["por_generar", "generado", "enviado"];
const percent = (part: number, whole: number) => (whole ? `${((part / whole) * 100).toLocaleString("es-CO", { maximumFractionDigits: 1 })} %` : "0 %");

export function Peticiones() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const ver: Ver = VISTAS.find(item => item === search.get("ver")) ?? "por_generar";
  const q = (search.get("q") ?? "").slice(0, 60);
  const arg = ARGUMENTO[search.get("arg") ?? ""] ? search.get("arg")! : "";
  const plazo = (["vencidas", "en_termino", "por_vencer", "respondidas"] as const).find(item => item === search.get("plazo")) ?? "";
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const utils = trpc.useUtils();
  const resumen = trpc.peticiones.resumen.useQuery(undefined, { refetchInterval: 60_000 });
  // «Datos de quien firma» desde otra pantalla llega con ?datos=1 y abre el diálogo de una vez.
  const [editando, setEditando] = useState(() => search.get("datos") === "1");
  const [generando, setGenerando] = useState<{ secretaria?: string; comparendos: number; documentos: number } | null>(null);
  const [aviso, setAviso] = useState("");
  const [error, setError] = useState("");
  const go = (changes: Record<string, string>) => {
    const next = new URLSearchParams(search);
    next.delete("pagina");
    for (const [key, value] of Object.entries(changes)) { if (value) next.set(key, value); else next.delete(key); }
    navigate(`/peticiones?${next}`, { replace: true });
  };
  const page = (to: number) => { const next = new URLSearchParams(search); next.set("pagina", String(to)); navigate(`/peticiones?${next}`); };
  const generar = trpc.peticiones.generar.useMutation({
    onSuccess: async result => {
      await utils.peticiones.invalidate();
      setGenerando(null);
      setAviso(`Se ${result.documentos === 1 ? "generó 1 derecho de petición" : `generaron ${formatNumber(result.documentos)} derechos de petición`} con ${comparendos(result.comparendos)}. Están listos para descargar y enviar.`);
      // Se muestran justo los documentos recién creados, arriba y a la vista.
      go({ ver: "generado", arg: "", q: generando?.secretaria ?? "", plazo: "" });
      window.setTimeout(() => document.getElementById("resultado-peticiones")?.scrollIntoView({ behavior: "smooth", block: "start" }), 250);
    },
    onError: failure => setError(failure.message),
  });

  if (resumen.isLoading) return <p className="panel" role="status">Cargando los derechos de petición</p>;
  if (resumen.isError && !resumen.data) return <p className="panel" role="alert">No fue posible cargar los derechos de petición. {resumen.error.message}</p>;
  const data = resumen.data!;
  const puede = data.puedeGestionar;
  const totalDocs = data.secretarias.reduce((sum, item) => sum + Math.ceil(item.comparendos / data.maximoPorDocumento), 0);
  const universo = data.porGenerar.comparendos + data.generados.comparendos + data.enviados.comparendos;
  // Las tres etapas: cada una es una pestaña y un tramo de la barra de avance.
  const etapas: { ver: Ver; titulo: string; valor: number; nota: string; tono: string; parte: number }[] = [
    { ver: "por_generar", titulo: "Por generar", valor: data.porGenerar.comparendos, tono: "run", parte: data.porGenerar.comparendos,
      nota: data.porGenerar.comparendos ? `Comparendos de ${formatNumber(data.porGenerar.secretarias)} ${data.porGenerar.secretarias === 1 ? "autoridad" : "autoridades"}, por ${formatMoneyShort(data.porGenerar.valor)}` : "Todos los comparendos pendientes ya tienen documento" },
    { ver: "generado", titulo: "Generados, por enviar", valor: data.generados.documentos, tono: "", parte: data.generados.comparendos,
      nota: data.generados.documentos ? `${comparendos(data.generados.comparendos)}, por ${formatMoneyShort(data.generados.valor)}` : "Ningún documento espera envío" },
    { ver: "enviado", titulo: "Enviados", valor: data.enviados.documentos, tono: "ok", parte: data.enviados.comparendos,
      nota: data.enviados.documentos ? `${comparendos(data.enviados.comparendos)} ya en seguimiento` : data.enviadosAntes ? "Desde este módulo aún no se ha registrado ningún envío" : "Al registrar un envío, sus comparendos entran al seguimiento" },
  ];

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/peticiones.webp)" } as React.CSSProperties}>
        <div>
          <p className="eyebrow">Gestión</p>
          <h1>Derechos de petición</h1>
        </div>
        <div className="admin__actions">
          <a href={descarga("/api/exportar/peticiones.xlsx")} className="button button--ghost">Descargar en Excel</a>
          <Link href="/fundamento" className="button button--ghost">Fundamento legal</Link>
          {puede && <button className="button button--ghost" type="button" onClick={() => setEditando(true)}>Datos de quien firma</button>}
          {puede && data.porGenerar.comparendos > 0 && (
            <button className="button button--primary" type="button" onClick={() => { setError(""); setGenerando({ comparendos: data.porGenerar.comparendos, documentos: totalDocs }); }}>
              Generar todos
            </button>
          )}
        </div>
        <p className="admin__count">
          La plataforma revisa cada comparendo pendiente de {data.empresa.nombre}, determina qué argumentos legales le aplican y arma el derecho de petición para cada autoridad de tránsito.
        </p>
      </div>

      {puede && !data.peticionarioCompleto && (
        <div className="callout">
          <p><strong>Faltan los datos de quien firma.</strong> Sin ellos el documento sale con los espacios en blanco para llenarlos a mano.</p>
          <button className="button button--primary button--small" type="button" onClick={() => setEditando(true)}>Completar datos</button>
        </div>
      )}

      {universo > 0 && (
        <div className="flow" aria-label="Avance de la gestión">
          <p className="flow__text"><strong>{percent(data.generados.comparendos + data.enviados.comparendos, universo)}</strong> de los {formatNumber(universo)} comparendos ya tiene documento; <strong>{percent(data.enviados.comparendos, universo)}</strong> ya se envió desde aquí.</p>
          <div className="flow__bar">
            {[...etapas].reverse().filter(item => item.parte > 0).map(item => (
              <button key={item.ver} type="button" className={`flow__part flow__part--${item.ver}`} style={{ flexGrow: item.parte }} title={`${item.titulo}: ${comparendos(item.parte)}`} aria-label={`${item.titulo}: ${comparendos(item.parte)}. Ver`} onClick={() => go({ ver: item.ver === "por_generar" ? "" : item.ver, q: "", arg: "", plazo: "" })} />
            ))}
          </div>
        </div>
      )}

      {data.enviadosAntes > 0 && (
        <p className="admin__count">
          Además, {comparendos(data.enviadosAntes)} ya {data.enviadosAntes === 1 ? "tenía" : "tenían"} derecho de petición enviado antes de usar este módulo: vienen del registro de envíos de la empresa y se siguen en el <Link href="/">Tablero</Link>, no en estas cifras.
        </p>
      )}

      <div className="kpis kpis--three" role="tablist" aria-label="Qué ver de los derechos de petición">
        {etapas.map(item => (
          <button key={item.ver} type="button" role="tab" aria-selected={ver === item.ver} className={`kpi kpi--tab${item.tono ? ` kpi--${item.tono}` : ""}${ver === item.ver ? " is-on" : ""}`} onClick={() => go({ ver: item.ver === "por_generar" ? "" : item.ver, q: "", arg: "", plazo: "" })}>
            <span className="kpi__label">{item.titulo}</span>
            <strong className="kpi__value">{formatNumber(item.valor)}</strong>
            <span className="kpi__note">{item.nota}</span>
          </button>
        ))}
      </div>

      <div id="resultado-peticiones" className="anchor">
        {aviso && <Notice tone="ok">{aviso}{ver === "generado" && q ? <> Se muestran los de {q.replace(/\.$/, "")}. <button className="link" type="button" onClick={() => go({ q: "" })}>Ver todos los generados</button></> : null}</Notice>}
      </div>
      <div role="tabpanel" className="admin__panel">
        {ver === "por_generar" ? (
          <PorGenerar autoridades={data.secretarias} argumentos={data.argumentos} sinArgumento={data.porGenerar.sinArgumento} maximo={data.maximoPorDocumento} puede={puede} arg={arg} pagina={pagina} go={go} page={page} onGenerar={pedido => { setError(""); setGenerando(pedido); }} />
        ) : (
          <Documentos key={ver} estado={ver} puede={puede} q={q} arg={arg} plazo={plazo} pagina={pagina} go={go} page={page} />
        )}
      </div>

      {editando && puede && <DatosPeticionario inicial={data.peticionario} empresa={data.empresa.nombre} onDone={setAviso} onClose={() => { setEditando(false); if (search.get("datos")) go({ datos: "" }); }} />}
      {generando && (
        <Confirmar
          titulo={generando.secretaria ? `Generar para ${generando.secretaria}` : "Generar todos los derechos de petición"}
          texto={`Se ${generando.documentos === 1 ? "genera 1 documento" : `generan ${formatNumber(generando.documentos)} documentos`} con ${comparendos(generando.comparendos)}${generando.secretaria ? "" : ", uno o más por cada autoridad de tránsito"}. Quedan listos para descargarlos y enviarlos; mientras no se registre el envío se pueden anular.`}
          accion="Generar"
          pendiente={generar.isPending}
          error={error}
          onConfirm={() => generar.mutate({ secretaria: generando.secretaria })}
          onClose={() => setGenerando(null)}
        />
      )}
    </section>
  );
}
