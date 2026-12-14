# HU-B2 — Manejo del 403 «Sin alcance» en la bandeja (borrador local)

| Campo | Valor |
|---|---|
| Título | `[FRONTEND] – Administración OT – Pantalla «Sin alcance» y aviso al accionar trámites fuera de la asignación` |
| Story Points | 3 |
| Depende de | A5 desplegada en DEV. Independiente de B1 y B3 |
| Agente | frontend-agent (+ responsive-web-agent) |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | **Manual: aplica** (flit-manual-updater): sección de alcance de clientes del manual del OT |

## Title

```
[FRONTEND] – Administración OT – Pantalla «Sin alcance» y aviso al accionar trámites fuera de la asignación
```

## Description (HTML)

```html
<p><b>Como</b> usuario OT con alcance de clientes<br>
<b>quiero</b> que, al abrir un trámite fuera de mi asignación o intentar una acción sobre él, el sistema me explique que no tengo alcance<br>
<b>para</b> no confundirlo con un error ni con un trámite inexistente.</p>
<p><b>Contexto técnico:</b> consume el 403 <code>OT_PROCEDURE_OUT_OF_SCOPE</code> de A5. Archivos: <code>frontend/components/admin/transit-offices/ClientProceduresSection.tsx</code> y el modal/ruta de detalle y acciones que disparan esas llamadas.</p>
<ul>
<li><b>Detalle por URL</b> (enlace directo, notificación o correo): pantalla completa dentro del layout, sin datos del trámite (ni placa, cliente, estado ni título de pestaña con datos). Icono <code>ShieldOff</code>, título «Sin alcance», texto «No tienes alcance sobre este trámite: el cliente no está en tu asignación.», enlace <b>Volver a la bandeja</b> (<code>&lt;Link&gt;</code>), <code>role="alert"</code> y foco en el título. Esqueleto existente hasta que el servidor responde.</li>
<li><b>Acciones</b> (fila, detalle, masivas): toast de error con el mismo texto, sin modal ni pérdida de contexto; en masivas, el resumen cuenta los omitidos con el mismo texto.</li>
<li>Un error de red o 5xx NO se interpreta como fuera de alcance: se mantiene el error genérico existente.</li>
<li>Celular 375 px: contenido centrado, botón a ancho completo. Probar a 375/768/1440.</li>
</ul>
<p><b>NFR seguridad / Habeas Data:</b> la pantalla no renderiza ni cachea ningún dato del trámite; el título de la pestaña es genérico. No se revela existencia en la lista ni en el buscador.</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: detalle por URL
Dado U1 con alcance que no incluye al cliente del trámite T
Cuando abre la URL del detalle de T
Entonces ve la pantalla «Sin alcance» con el texto exacto y el enlace «Volver a la bandeja»
Y no se muestra placa, cliente, estado ni datos de T, ni en el título de la pestaña

AC2 - positivo: accesibilidad
Dado la pantalla «Sin alcance»
Cuando se carga
Entonces el foco queda en el título
Y el texto se anuncia como alerta y el enlace es navegable por teclado

AC3 - positivo: acción individual
Dado que U1 intenta una acción sobre un trámite que quedó fuera de su alcance
Cuando el servidor responde 403 OT_PROCEDURE_OUT_OF_SCOPE
Entonces aparece un toast de error con «No tienes alcance sobre este trámite: el cliente no está en tu asignación.»
Y no se abre ningún modal y U1 conserva el contexto

AC4 - borde: acción masiva
Dado una acción masiva con trámites fuera de alcance
Cuando termina
Entonces el resumen cuenta los omitidos con el mismo texto
Y los demás se procesan

AC5 - negativo: no es fuera de alcance
Dado un error de red, 5xx o 404
Cuando se abre el detalle
Entonces se muestra el error genérico existente
Y no la pantalla «Sin alcance»

AC6 - negativo, fail-closed del contrato
Dado un 403 con un código distinto de OT_PROCEDURE_OUT_OF_SCOPE
Cuando la UI lo recibe
Entonces no lo trata como «Sin alcance» y muestra el error de permisos existente

AC7 - borde: 375 px
Dado un celular de 375 px
Cuando se muestra la pantalla
Entonces está centrada, sin desbordamiento y con el botón a ancho completo

AC8 - manual
Dado el cambio visible
Cuando se cierra la HU
Entonces el manual describe «Sin alcance», o consta «Manual: N/A — motivo»
</pre>
```
