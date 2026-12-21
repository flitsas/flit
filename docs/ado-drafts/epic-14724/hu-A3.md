# HU-A3 — Migrar bandeja/trámites, Quipux, revocatorias y mandatarios al contrato nuevo (borrador local)

| Campo | Valor |
|---|---|
| Título | `[BACKEND] – Administración OT – Recorte por alcance en bandeja, Quipux, revocatorias y mandatarios` |
| Story Points | 5 |
| Depende de | A2. Bloquea A5 (comparten `OtClientProcedureRepository`) |
| Agente | backend-agent |
| Tags | `DOR` · `Custom.Refinement = "True"` |
| Manual | N/A — sin cambio visible (el recorte ya existía para «específicos») |

## Title

```
[BACKEND] – Administración OT – Recorte por alcance en bandeja, Quipux, revocatorias y mandatarios
```

## Description (HTML)

```html
<p><b>Como</b> usuario OT con alcance «Todos excepto reservados» o «Clientes específicos»<br>
<b>quiero</b> que bandeja, contadores, filtro Empresa, placas, Quipux, revocatorias y mandatarios respeten mi alcance<br>
<b>para</b> trabajar solo los trámites de los clientes que me corresponden.</p>
<p><b>Contexto técnico:</b> migración de los consumidores restantes al tipo <code>OtClientRestriction</code> creado en A2 (cada uno aplica el recorte a su universo):</p>
<ul>
<li><code>OtClientProcedureRepository.cs</code>: <code>BuildAccessibleQuery</code> y los sitios de bandeja, contadores, salud, placas y <code>PlateInUseMessage</code> (~401, 2146-2150, 2187, 2227-2230, 2282). Incluye el filtro Empresa: <code>GetBandejaFilterFieldsAsync</code> toma los clientes de <code>BuildAccessibleQuery</code> y por construcción sale acotado.</li>
<li><code>DbQuipuxSubmissionConsoleRepository.cs</code> (~43 y ~231).</li>
<li>Revocatorias: <code>ListOtRevocationRequestsHandler</code>, <code>RevocationRequestListing</code> (agregar <code>ExcludedClientTenantIds</code>) y <code>ProcedureRevocationRequestRepository</code> (~141).</li>
<li>Mandatarios: <code>MandateSignerClientScopeGuard</code> (HashSet a <code>OtClientRestriction</code>), <code>CreateMandateSignerHandler</code>, <code>UpdateMandateSignerHandler</code>, <code>AdminMandateSignersEndpoints</code> (~317), <code>DbMandateSignerReader</code> (~125, ~435) y <code>MandateConfigAdminService</code> (~991).</li>
<li>El Inicio OT (tablero) recibe el mismo recorte que la bandeja; confirmar que sus métricas salen de los repositorios ya migrados.</li>
</ul>
<p>El recorte se aplica sobre el universo propio del repositorio: la bandeja ve trámites recibidos sin cruzar el convenio, de modo que un trámite histórico de un cliente sin convenio y no reservado sigue visible.</p>
<p><b>NFR:</b> sin consultas adicionales por fila (la lista de reservados se resuelve una vez por petición, A2); PR dentro de 800 líneas, si lo supera se divide por repositorio (bandeja / Quipux+revocatorias / mandatarios). <b>Seguridad / Habeas Data:</b> solo reduce visibilidad; el filtro Empresa no debe listar clientes fuera de alcance.</p>
```

## Acceptance Criteria (HTML)

```html
<pre>
AC1 - positivo: bandeja y contadores
Dado U1 en excepto_reservados y C1 reservado por U2
Cuando U1 abre la bandeja y sus contadores
Entonces solo cuentan y listan trámites de clientes no reservados
Y la salud y los resúmenes excluyen C1

AC2 - positivo: filtro Empresa acotado
Dado U1 en excepto_reservados
Cuando U1 pide los campos del filtro de bandeja
Entonces la lista de empresas no contiene clientes reservados por otros

AC3 - positivo: usuario específicos
Dado U2 con modo especificos y C1
Cuando U2 abre la bandeja
Entonces solo ve trámites de C1
Y el comportamiento es idéntico al de antes del cambio

AC4 - positivo: Quipux, revocatorias y mandatarios
Dado U1 en excepto_reservados y C1 reservado por otro
Cuando U1 lista la consola Quipux, las solicitudes de revocatoria y los mandatarios
Entonces ninguno incluye elementos de C1
Y crear o editar un mandatario de C1 es rechazado por el guard de alcance

AC5 - negativo, fail-closed del contrato
Dado cualquier consumidor de esta HU
Cuando recibe una restricción de tipo ExceptReserved
Entonces la trata como lista excluida y nunca como «sin restricción»
Y no queda ningún uso del tipo antiguo de lista permitida (compila solo con OtClientRestriction)

AC6 - borde: histórico fuera de convenio
Dado un trámite entregado de un cliente sin convenio vigente que nadie reservó
Cuando U1 lo busca en la bandeja
Entonces sigue visible

AC7 - borde: todo reservado
Dado que todos los clientes están reservados por otros
Cuando U1 abre bandeja, contadores y filtro Empresa
Entonces ve listas vacías y contadores en cero sin error

AC8 - positivo: Inicio OT
Dado U1 en excepto_reservados
Cuando abre el Inicio OT
Entonces sus tarjetas y cifras reflejan solo su alcance

AC9 - cobertura
Dado la suite de pruebas
Cuando se ejecuta
Entonces hay una prueba por repositorio y endpoint migrado con un cliente reservado, más una prueba de integración que verifica que un cliente reservado no aparece en bandeja, Quipux, revocatorias ni mandatarios
</pre>
```
