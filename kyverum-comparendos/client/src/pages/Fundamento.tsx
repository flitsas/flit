import { useEffect } from "react";
import { Link } from "wouter";
import { CAUSALES } from "@shared/fundamento";

export function Fundamento() {
  // Al llegar desde una causal (…/fundamento#prescripcion) se baja hasta ella cuando la página ya está pintada.
  useEffect(() => {
    const id = window.location.hash.slice(1);
    if (!id) return;
    const timer = window.setTimeout(() => document.getElementById(id)?.scrollIntoView({ block: "center" }), 80);
    return () => window.clearTimeout(timer);
  }, []);
  return (
    <>
      <header className="hero hero--plain hero--art">
        <img className="hero__art" src="/ilustraciones/fundamento.webp" alt="" aria-hidden="true" width={132} height={132} />
        <div className="hero__text">
          <p className="hero__live">Fundamento legal</p>
          <h1>Cómo actúa el derecho de petición sobre un comparendo</h1>
          <p className="hero__lead">
            El derecho de petición obliga a la secretaría de tránsito a revisar el expediente de cada comparendo y a decidir de fondo.
            Cuando esa revisión muestra que la sanción ya no puede cobrarse, la autoridad la retira de su registro, y eso es lo que constata el seguimiento.
          </p>
        </div>
      </header>

      <section className="panel">
        <p className="eyebrow">1. El derecho</p>
        <h2>Qué es y qué obliga a hacer</h2>
        <div className="legal">
          <p>
            Toda persona, natural o jurídica, puede presentar peticiones respetuosas a las autoridades y obtener pronta resolución
            (Constitución, artículo 23; Ley 1755 de 2015, que regula el derecho de petición dentro de la Ley 1437 de 2011).
          </p>
          <p>
            La autoridad debe resolver dentro de los quince días siguientes a la recepción, o de los diez días si se piden documentos o información
            (Ley 1755 de 2015, artículo 14). La respuesta tiene que ser de fondo, clara y congruente con lo pedido.
          </p>
          <p>
            No atender una petición o sus plazos es falta disciplinaria del servidor público, y el titular puede acudir a la acción de tutela
            para que un juez ordene responder (Constitución, artículo 86).
          </p>
        </div>
      </section>

      <section className="panel">
        <p className="eyebrow">2. La petición</p>
        <h2>Qué se le pide a la secretaría de tránsito</h2>
        <ol className="legal legal--steps">
          <li><strong>Que exhiba el expediente.</strong> La prueba de la notificación del comparendo, la identificación de quien conducía, la resolución que impuso la sanción y, si existe, el mandamiento de pago.</li>
          <li><strong>Que revise los plazos.</strong> Si pasó el término para sancionar o para cobrar, la ley le ordena declararlo.</li>
          <li><strong>Que decida de fondo.</strong> Si la actuación no se sostiene, que declare la prescripción, la caducidad o la revocatoria y actualice el registro del comparendo.</li>
        </ol>
      </section>

      <section className="panel">
        <p className="eyebrow">3. Las causales</p>
        <h2>Por qué un comparendo deja de ser exigible</h2>
        <div className="causes">
          {CAUSALES.map(item => (
            <article key={item.id} id={item.id} className="cause">
              <h3>{item.titulo}</h3>
              <p>{item.texto}</p>
              <small>{item.norma}</small>
            </article>
          ))}
        </div>
      </section>

      <section className="panel">
        <p className="eyebrow">4. El seguimiento</p>
        <h2>Por qué el resultado demuestra la efectividad</h2>
        <div className="legal">
          <p>
            Un comparendo deja de figurar a cargo del titular por tres caminos: porque se paga, porque se traslada al conductor que cometió la infracción (cambio de infractor), o porque la autoridad decide que ya no es exigible.
            Cuando hay un derecho de petición enviado, el titular no lo pagó y no lo trasladó, ese resultado corresponde a la decisión de la autoridad sobre esa petición.
            Por eso la plataforma solo lo cuenta como éxito cuando verifica que no registra pago, que no tiene un cambio de infractor registrado y que ya no figura como pendiente en ninguna verificación. Mientras falte alguna de esas comprobaciones queda «por confirmar», con su propia cifra, y no suma al ahorro.
          </p>
          <p>
            La plataforma deja la evidencia completa de cada caso: la fecha de la infracción y de la notificación, el envío del derecho de petición,
            cada envío de seguimiento y la verificación en la que el comparendo dejó de figurar como pendiente. El ahorro es el valor de la sanción que deja de cobrarse.
          </p>
          <p className="legal__note">
            La causal aplicada en cada comparendo consta en la respuesta de la secretaría respectiva. Este resumen es informativo y no reemplaza el concepto de un abogado.
          </p>
        </div>
        <Link href="/comparendos?estado=retirado" className="button button--primary">Ver los comparendos exitosos</Link>
      </section>
    </>
  );
}
