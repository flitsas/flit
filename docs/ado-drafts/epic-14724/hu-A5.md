# HU-A5 — 403 OT_PROCEDURE_OUT_OF_SCOPE (borrador local)

| Campo | Valor |
|---|---|
| Título | `[BACKEND] – Administración OT – Responder 403 «sin alcance» en trámites de clientes fuera de la asignación` |
| Story Points | 3 |
| Depende de | A2, A3 (mismo repositorio). Bloquea B2 |
| Agente | backend-agent |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | N/A — el cambio visible se documenta en B2 |

## Title

```
[BACKEND] – Administración OT – Responder 403 «sin alcance» en trámites de clientes fuera de la asignación
```

## Description (HTML)

```html
<p><b>Como</b> usuario OT con alcance<br>
<b>quiero</b> que al abrir o accionar un trámite de un cliente que no está en mi asignación el sistema me lo diga con claridad y sin mostrar datos<br>
<b>para</b> entender por qué no puedo actuar, en vez de creer que el trámite no existe.</p>
<p><b>Contexto técnico (ADR-0099, alternativa Y):</b> hoy fuera de alcance responde 404 «Trámite no encontrado» porque <code>FindAccessibleProcedureAsync</code> devuelve <code>null</code> y ~13 sitios de <code>AdminOtEndpoints.cs</code> lo traducen (1591, 1691, 1775, 1821, 1892, 1947, 2089, 2126, 2164, 2232, 2284, 2369, 2415).</p>
<ul>
<li>Nueva <code>OtProcedureOutOfClientScopeException</code> (Admin.Domain).</li>
<li><code>FindAccessibleProcedureAsync</code>: si la consulta con alcance no encuentra y hay restricción, hace <b>una</b> segunda consulta sin filtro de alcance (mismo organismo, mismos estados recibidos, mismo id); si el trámite existe y <code>!restriction.Allows(tenant)</code>, lanza la excepción. La segunda consulta solo corre en el camino de error.</li>
<li>Nuevo <code>OtProcedureOutOfScopeFilter</code> (Flit.Api/Authorization), patrón de <code>MandateSignerLinkConflictFilter</code>, registrado en el grupo de trámites del OT: responde <code>403 { error: "OT_PROCEDURE_OUT_OF_SCOPE", message: "No tienes alcance sobre este trámite: el cliente no está en tu asignación." }</code> sin datos del trámite.</li>
<li>Cubre detalle, aprobar, rechazar, asignar/revocar placa, revocatorias, adjuntos, consolidado y mandato. Trámite inexistente o de otro organismo sigue siendo 404. Las acciones masivas omiten los fuera de alcance y los reportan con el mismo código. La lista y el buscador de la bandeja no cambian (no revelan existencia).</li>
<li>OpenAPI: respuesta 403 en los endpoints de trámite del OT.</li>
</ul>
<p><b>NFR seguridad:</b> el 403 confirma que un id existe en el organismo; es una decisión aceptada del PO, no devuelve ningún dato y el UUID no es predecible. El mensaje no incluye el nombre del cliente. <b>Rendimiento:</b> cero costo en el camino feliz.</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: 403 en detalle
Dado U1 con alcance que no incluye al cliente del trámite T
Cuando U1 consulta el detalle de T por id
Entonces recibe 403 con error OT_PROCEDURE_OUT_OF_SCOPE
Y el mensaje es «No tienes alcance sobre este trámite: el cliente no está en tu asignación.»
Y el cuerpo no trae placa, cliente, estado ni otro dato del trámite

AC2 - positivo: 403 en acciones
Dado el mismo escenario
Cuando U1 intenta aprobar, rechazar, asignar o revocar placa, gestionar revocatorias, adjuntos, consolidado o mandato de T
Entonces cada acción responde 403 OT_PROCEDURE_OUT_OF_SCOPE y no se ejecuta

AC3 - negativo: no existe
Dado un id que no existe, o que pertenece a otro organismo
Cuando U1 lo consulta
Entonces recibe 404 «Trámite no encontrado»
Y no 403

AC4 - positivo: en alcance
Dado un trámite de un cliente que U1 alcanza
Cuando U1 lo consulta o acciona
Entonces responde como hoy, sin segunda consulta

AC5 - borde: reserva posterior
Dado que U1 abrió T y luego C1 fue reservado por U2
Cuando U1 vuelve a accionar T
Entonces recibe 403 en esa petición

AC6 - borde: lista y buscador
Dado un trámite fuera de alcance
Cuando U1 usa la lista o el buscador de la bandeja
Entonces no aparece ni se confirma su existencia

AC7 - borde: acción masiva
Dado una acción masiva con trámites en y fuera de alcance
Cuando se ejecuta
Entonces procesa los que están en alcance
Y reporta los otros con OT_PROCEDURE_OUT_OF_SCOPE sin abortar el lote

AC8 - negativo, fail-closed del contrato
Dado un usuario con restricción
Cuando la lectura de su alcance falla
Entonces no se concede acceso ni se responde 200 con datos

AC9 - contrato y cobertura
Dado el OpenAPI y la suite
Cuando se validan
Entonces el 403 está documentado en los 13 sitios y cada uno tiene una prueba
</pre>
```
