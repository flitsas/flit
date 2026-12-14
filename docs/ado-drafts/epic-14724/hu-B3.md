# HU-B3 — Filtro Empresa acotado y vacío «No hay trámites en tu alcance.» (borrador local)

| Campo | Valor |
|---|---|
| Título | `[FRONTEND] – Administración OT – Filtro Empresa limitado al alcance y estado vacío «No hay trámites en tu alcance.»` |
| Story Points | 2 |
| Depende de | A3 desplegada en DEV. Independiente de B1 y B2 |
| Agente | frontend-agent |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | **Manual: aplica** (flit-manual-updater): nota en el manual de la bandeja |

## Title

```
[FRONTEND] – Administración OT – Filtro Empresa limitado al alcance y estado vacío «No hay trámites en tu alcance.»
```

## Description (HTML)

```html
<p><b>Como</b> usuario OT con alcance de clientes<br>
<b>quiero</b> que el filtro Empresa de la bandeja solo me ofrezca mis clientes y que me avise si un filtro aplicado ya no corresponde a mi alcance<br>
<b>para</b> no filtrar por una empresa que no puedo ver ni quedarme con una bandeja vacía sin entender por qué.</p>
<p><b>Contexto técnico:</b> el backend ya entrega la lista de empresas acotada (A3). En <code>ClientProceduresSection.tsx</code> y la barra estándar <code>TablaFiltrosBar</code>:</p>
<ul>
<li>Al cargar <code>queryFields</code> (<code>fetchOtBandejaFilterFields</code>), si el valor aplicado de Empresa no está en las opciones, se quita de las condiciones aplicadas y del borrador, se recarga y se muestra el aviso (<code>role="status"</code>, cierre a los 6 s o manual): «Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.» Ocurre al abrir la bandeja, no a mitad de sesión.</li>
<li>Estado vacío sin filtros activos: «No hay trámites en tu alcance.»; con filtros activos se mantiene el vacío existente («Sin resultados…» + «Limpiar filtros»), sin mezclarlos. Filtro Empresa sin clientes: «Sin empresas en tu alcance».</li>
<li>Pendiente de confirmar al iniciar: de dónde se rehidrata el valor «guardado» (preferencia por usuario, URL o sesión). Si exige persistencia nueva, la HU pasa de 2 a 3 SP y se avisa antes de empezar.</li>
<li>Test nuevo de la bandeja para la limpieza y el vacío. Sin cambios en el servidor.</li>
</ul>
<p><b>NFR:</b> accesibilidad del aviso (no robar el foco, <code>role="status"</code>); el aviso no menciona el nombre del cliente fuera de alcance (Habeas Data / no revelar existencia).</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: lista acotada
Dado U1 con alcance restringido
Cuando abre el filtro Empresa
Entonces solo ve empresas dentro de su alcance

AC2 - positivo: limpieza con aviso
Dado que llega un valor de Empresa fuera del alcance de U1 (por URL o valor guardado)
Cuando U1 abre la bandeja
Entonces el filtro se quita y la tabla se recarga sin él
Y aparece «Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.»
Y el aviso se cierra solo a los 6 segundos o manualmente

AC3 - borde: valor en alcance
Dado un valor de Empresa que sí está en el alcance de U1
Cuando abre la bandeja
Entonces el filtro se conserva y no aparece aviso

AC4 - positivo: vacío por alcance
Dado U1 sin filtros activos y sin trámites en su alcance
Cuando abre la bandeja
Entonces ve «No hay trámites en tu alcance.»

AC5 - borde: vacío con filtros
Dado U1 con filtros activos y sin resultados
Cuando abre la bandeja
Entonces ve el vacío existente de filtros con «Limpiar filtros»
Y no «No hay trámites en tu alcance.»

AC6 - borde: alcance sin clientes
Dado que todos los clientes están reservados por otros
Cuando U1 abre el filtro Empresa
Entonces ve «Sin empresas en tu alcance» sin bloquear la tabla

AC7 - negativo, fail-closed del contrato
Dado que falla la carga de queryFields
Cuando se abre la bandeja
Entonces no se conserva un filtro de Empresa sin poder validarlo como en alcance, o se ofrece Reintentar
Y la tabla no se bloquea

AC8 - borde: 375 px y manual
Dado un celular de 375 px
Cuando se muestra el aviso o el vacío
Entonces el texto va en una columna sin desbordar
Y el manual de la bandeja queda actualizado o consta «Manual: N/A — motivo»
</pre>
```
