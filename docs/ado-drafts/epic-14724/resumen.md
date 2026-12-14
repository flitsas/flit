# Resumen — Épica #14724 · El organismo segmenta usuarios OT por cliente

Feature: `[Administración OT] - Segmentar usuarios OT por cliente: modo «Todos excepto reservados»` (ver `feature.md`). 8 HUs, **33 SP** (dentro del límite de 8 HUs). No se ajustó ningún SP: la evidencia del diseño los respalda (A3 se divide por repositorio si el PR supera 800 líneas; B3 puede pasar a 3 SP si el filtro «guardado» exige persistencia nueva).

| HU | Título corto | SP | Depende de | Ola | Manual |
|---|---|---|---|---|---|
| A1 | DDL 216, entidades EF, backfill y alta explícita | 5 | — | 1 | N/A |
| A2 | Contrato `OtClientRestriction` y cálculo de reservados (consultas, métricas, reportes PN, fondo) | 5 | A1 | 2 | N/A |
| A3 | Recorte en bandeja, Quipux, revocatorias y mandatarios | 5 | A2 | 3 | N/A |
| A4 | Asignación: reglas del actor, invitaciones, auditoría, `reservedBy`, OpenAPI | 5 | A1, A2 (habilitar tras A3) | 3 | N/A |
| A5 | 403 `OT_PROCEDURE_OUT_OF_SCOPE` | 3 | A2, A3 | 4 | N/A |
| B1 | UI de asignación: tres modos y «Reservado por …» | 5 | A4 en DEV | 5 | Aplica |
| B2 | Pantalla «Sin alcance» y aviso al accionar | 3 | A5 en DEV | 5 | Aplica |
| B3 | Filtro Empresa acotado y vacío «No hay trámites en tu alcance.» | 2 | A3 en DEV | 5 | Aplica |
| **Total** | | **33** | | | |

## Orden de olas sugerido (una rama y un PR por Feature)

1. **Ola 1:** A1 (esquema; database-agent + backend-agent).
2. **Ola 2:** A2 (contrato; es el cuello de botella: bloquea todo lo demás).
3. **Ola 3:** A3 y A4 en paralelo (archivos distintos; A4 no se habilita en la API hasta que A3 esté en la rama).
4. **Ola 4:** A5 (comparte `OtClientProcedureRepository` con A3; va después).
5. **Ola 5:** B1, B2 y B3 en paralelo, **solo con el backend completo (A1-A5) desplegado en DEV**.

Regla de despliegue y rollback: backend antes que UI; no revertir el backend con filas `excepto_reservados` sin devolver antes a esos usuarios a «Todos» (código previo leería el modo nuevo como «sin restricción»; el contrato nuevo en A2 evita ese fail-open hacia adelante).

## Decisiones abiertas con default aplicado (confirmar con el PO)

1. Suspender por producto (#14587) no libera la reserva.
2. «Buscar por ID» en bandeja: solo detalle/acciones dan 403; la lista no revela existencia.
3. Origen del filtro Empresa «guardado» (lo confirma el front al iniciar B3).
4. «Reservado por» es solo informativo; no bloquea.
5. DDL 216: máximo libre confirmado 211 (209-215 reservados según el encargo); ADR-0099 número a confirmar contra ramas al abrir el PR; el ADR sigue Propuesto hasta que lo apruebe el Líder Técnico humano.

## Nota para Andrés Jiménez Guerra

1. **Reportes:** la épica debe ajustar ese punto. Por decisión cerrada **se conserva el recorte por alcance en reportes** (y en consultas, revocatorias, consolidados —también los procesos de fondo—, Quipux y mandatarios); no se elimina ni se vuelve opcional. El Inicio OT recibe el mismo recorte.
2. **Descripción del «hoy» desactualizada:** desde el 17/11 (PRs #904/#905/#909) ya existen en producción el alcance por usuario OT «todos/específicos», el selector de clientes y el recorte en ~12 consumidores. Esta épica es un **delta** (tercer modo, reservas, 403 en lugar de 404, mensajes y filtro Empresa), no una funcionalidad nueva desde cero. Conviene reescribir la sección «estado actual» de la épica antes de registrar el Feature.

Pasos para la sesión principal al registrar en ADO: crear el Feature con tag `DOR` en el sprint siguiente al activo, crear las 8 HUs hijas con `Custom.Refinement = "True"` (string), AssignedTo humano, y pegar los bloques HTML de cada archivo en Description y Acceptance Criteria.
