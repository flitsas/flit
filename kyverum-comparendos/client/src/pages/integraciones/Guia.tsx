const RUTAS: { metodo: "GET" | "POST"; ruta: string; que: string; filtros: string }[] = [
  { metodo: "GET", ruta: "/api/v1/comparendos", que: "Comparendos de la empresa, del más reciente al más antiguo.", filtros: "estado (pendientes, resueltos o todos), placa, desde (AAAA-MM-DD: los que la plataforma detectó desde ese día, hora de Colombia), pagina. Un filtro mal escrito responde 400." },
  { metodo: "GET", ruta: "/api/v1/vehiculos", que: "Vehículos de la flota con sus pendientes y la última verificación.", filtros: "pagina" },
  { metodo: "POST", ruta: "/api/v1/vehiculos", que: "Agrega vehículos a la flota. Exige una clave con permiso de carga.", filtros: "cuerpo: { \"placas\": [\"ABC123\", \"DEF456\"] }, hasta 5.000 por llamada" },
  { metodo: "GET", ruta: "/api/v1/peticiones", que: "Derechos de petición generados y enviados, con su respuesta.", filtros: "pagina" },
];
const EVENTOS: { tipo: string; que: string }[] = [
  { tipo: "comparendo.nuevo", que: "Apareció un comparendo a nombre de la empresa." },
  { tipo: "comparendo.resuelto", que: "Un comparendo dejó de estar pendiente; dice si quedó pagado." },
  { tipo: "peticion.enviada", que: "Se registró el envío de un derecho de petición." },
  { tipo: "peticion.respondida", que: "Se registró la respuesta de la autoridad y su sentido." },
];

/** Cómo conectar el sistema de la empresa: direcciones, clave, límites y forma de comprobar los avisos. */
export function Guia({ sitio }: { sitio: string }) {
  return (
    <section className="panel">
      <p className="eyebrow">Guía</p>
      <h2>Cómo conectar tu sistema</h2>
      <p className="panel__lead panel__lead--wide">Cada llamada lleva la clave en la cabecera <code>Authorization: Bearer</code>. Las respuestas son JSON, de a 100 registros por página, y cada clave admite hasta 120 consultas por minuto.</p>
      <pre className="code" tabIndex={0}><code>{`curl -H "Authorization: Bearer TU_CLAVE" \\\n  "${sitio}/api/v1/comparendos?estado=pendientes&pagina=1"`}</code></pre>{/* gitleaks:allow — ejemplo con marcador, no es una clave */}

      <div className="table-card guide">
        <table className="table table--cards">
          <thead><tr><th>Dirección</th><th>Qué entrega</th><th>Opciones</th></tr></thead>
          <tbody>
            {RUTAS.map(item => (
              <tr key={`${item.metodo} ${item.ruta}`}>
                <td data-label="Dirección" className="table__lead"><span className="mono"><b>{item.metodo}</b> {item.ruta}</span></td>
                <td data-label="Qué entrega">{item.que}</td>
                <td data-label="Opciones">{item.filtros}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h3 className="guide__title">Avisos</h3>
      <p className="panel__lead panel__lead--wide">Cada pocos minutos la plataforma envía a tu dirección, por <code>POST</code>, lo ocurrido desde el último aviso: un JSON con la lista <code>eventos</code>, en orden. Si tu sistema no responde con un código 2xx, se reintenta en la vuelta siguiente; tras 30 fallos seguidos la dirección queda en pausa.</p>
      <ul className="guide__events">
        {EVENTOS.map(item => <li key={item.tipo}><span className="mono">{item.tipo}</span><span>{item.que}</span></li>)}
      </ul>
      <p className="panel__lead panel__lead--wide">Para comprobar que un aviso viene de la plataforma, calcula el HMAC SHA-256 del cuerpo recibido con el secreto de la dirección y compáralo con la cabecera <code>X-Firma</code>, que llega como <code>sha256=</code> seguido del resultado en hexadecimal.</p>
    </section>
  );
}
