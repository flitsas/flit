# F1 · [ trámites ] Faltantes documentales por lote

Épica #14676. Tag `DOR`. Sprint: siguiente al activo (ver 00). AssignedTo: Willyn Londoño Calle. 3 HUs · 16 SP.

## OBJETIVO
Saber, para hasta 100 trámites a la vez, qué documentos le faltan a cada uno, de dónde sale cada exigencia y si se puede cargar en lote, con una sola consulta que componga las cuatro fuentes hoy dispersas.

## DESCRIPTION
Hoy no existe consulta única de faltantes: `GET /instances/{id}/checklist` no incluye `prenda_*` ni Cámara de Comercio/escritura. Se crea una consulta de solo lectura que compone: (1) checklist (`ChecklistMatrixCompleteness`), (2) prenda y gravámenes (repositorio + `PrendaDecision.DocTipoFor` + política OT + `PrendaGate`), (3) transformaciones (`field_values cambio_*`), (4) Cámara/escritura (`CamaraComercioRequirementResolver`). Solo lectura sobre esas fuentes; ninguna se modifica. Se expone por un endpoint masivo con contrato en `contracts/openapi/core-api.v1.yaml` y un ADR en estado `Propuesto`.

## CRITERIOS FUNCIONALES
- Dado un conjunto de IDs visibles y editables, la consulta devuelve por trámite `{procedureId, id, placa, items:[{docTipo,label,obligatorio,origen,cargableEnLote,motivoNoCargable?,sugerenciaNombreArchivo}]}`.
- Cubre básicos del checklist, prenda/gravámenes, transformaciones y Cámara/escritura por rol del actor.
- Nunca incluye ni revela trámites fuera del alcance del usuario.
- Un número constante de consultas a BD sin importar cuántos trámites (sin N+1).
- Contrato OpenAPI actualizado y ADR en `Propuesto`.

---

## HU 1.1 · [BACKEND] Consulta de faltantes documentales por lote de trámites
**Capa:** BACKEND (`services/core-api`). **SP:** 8. **Dependencias:** ninguna (ola 0). **Agente:** backend-agent + architecture-agent (ADR).

**Como** Gestor, Super Admin u OT **quiero** que el sistema calcule los documentos que le faltan a cada trámite de un conjunto **para** saber qué cargar sin abrir trámite por trámite.

**AC**
```gherkin
Escenario: Faltantes básicos del checklist
  Dado un trámite en borrador con "Liquidación de impuesto" y "SOAT" sin cargar
  Cuando consulto los faltantes del trámite
  Entonces recibo ambos con origen "checklist", obligatorio y cargableEnLote verdadero
  Y cada uno trae sugerenciaNombreArchivo

Escenario: Prenda con decisión vigente
  Dado un trámite con decisión de prenda "registrar" guardada
  Cuando consulto los faltantes
  Entonces incluye el documento de prenda que dicta PrendaDecision.DocTipoFor con origen "prenda"

Escenario: Prenda sin decisión vigente (Bug #13240)
  Dado un trámite donde el RUNT reporta gravamen pero no hay decisión de prenda
  Cuando consulto los faltantes
  Entonces el documento de prenda aparece con cargableEnLote falso
  Y motivoNoCargable dice que falta la decisión de prenda en el trámite
  Y los demás faltantes siguen siendo cargables

Escenario: Transformaciones
  Dado un trámite con cambio de carrocería en field_values cambio_*
  Cuando consulto los faltantes
  Entonces incluye factura de carrocería y los demás soportes que la transformación exige, con origen "transformacion"

Escenario: Cámara de Comercio y escritura por rol del actor
  Dado un trámite cuyo propietario es persona jurídica sin firma/escritura vigente
  Cuando consulto los faltantes
  Entonces incluye Cámara de Comercio y escritura según CamaraComercioRequirementResolver
  Y la sugerenciaNombreArchivo incluye el rol del actor

Escenario: Documento ya cargado no es faltante
  Dado un trámite que ya tiene "SOAT"
  Cuando consulto los faltantes
  Entonces "SOAT" no aparece en items
  Pero el trámite informa que ya lo tiene (para detectar reemplazos)

Escenario: Soporte opcional en UI
  Dado un soporte de color o combustible que la UI trata como opcional
  Cuando consulto los faltantes
  Entonces aparece con obligatorio falso

Escenario: Tipos sin prompt OCR
  Dado un faltante cuyo tipo no tiene prompt de OCR (por ejemplo prenda_solicitud)
  Cuando consulto los faltantes
  Entonces cargableEnLote es verdadero y el ítem indica que se carga sin validación OCR

Escenario: Trámite en estado no editable
  Dado un trámite Radicado
  Cuando lo incluyo en la consulta
  Entonces no se calcula y se informa como no elegible con motivo "estado no editable"

Escenario: Sin N+1 con 100 trámites
  Dado 100 trámites elegibles
  Cuando consulto los faltantes en una sola llamada
  Entonces el número de consultas a BD no crece con los trámites
  Y la respuesta tarda menos de 2 segundos en el entorno de pruebas
```
**NFR:** rendimiento y sin N+1 (prueba con conteo de consultas); solo lectura (ninguna fuente se modifica; reuso declarado de `ChecklistMatrixCompleteness`, `PrendaDecision`, `PrendaGate`, `CamaraComercioRequirementResolver`); ADR `Propuesto` creado en esta HU (`docs/decisions/`, número siguiente libre).
**Manual:** N/A — sin cambio visible para el usuario (capa de consulta).

---

## HU 1.2 · [BACKEND] Endpoint masivo de faltantes y contrato OpenAPI
**Capa:** BACKEND. **SP:** 5. **Dependencias:** 1.1, 1.3.

**Como** frontend del listado (o cualquier canal futuro) **quiero** un endpoint que reciba los IDs seleccionados y devuelva sus faltantes **para** pintar la ventana de carga.

**AC**
```gherkin
Escenario: Consulta exitosa
  Dado un usuario autenticado con 12 IDs visibles y editables
  Cuando llama a POST /api/v1/tramites/documentos-lote/faltantes con esos IDs
  Entonces recibe 200 con un elemento por trámite elegible y la lista de no elegibles con su motivo

Escenario: Límite de 100
  Cuando envía 101 IDs
  Entonces recibe 400 con un mensaje claro que indica el máximo de 100 trámites
  Y no se calcula nada

Escenario: Lista vacía o IDs duplicados
  Cuando envía una lista vacía
  Entonces recibe 400 con mensaje claro
  Y con IDs repetidos se procesan una sola vez cada uno

Escenario: ID de otra compañía
  Dado un ID que existe en otra compañía
  Cuando se incluye en la consulta
  Entonces aparece como "no encontrado", idéntico a un ID inexistente
  Y la respuesta no distingue ambos casos

Escenario: Sin autenticación o sin permiso
  Cuando llama sin token o sin permiso de adjuntar documentos
  Entonces recibe 401 o 403 respectivamente

Escenario: Identificación por ID o por placa (servicio agnóstico del canal)
  Cuando la petición trae trámites por ID o por placa en lugar de la selección del listado
  Entonces se resuelven dentro del alcance del solicitante con la misma regla y el mismo resultado
  Y una placa ambigua o fuera de alcance se informa como "no encontrado", sin pistas

Escenario: Sin depender de la UI
  Entonces el endpoint funciona con solo token y cuerpo, sin sesión de pantalla ni estado del cliente

Escenario: Contrato
  Entonces contracts/openapi/core-api.v1.yaml describe petición, respuesta, códigos 400/401/403 y el esquema de ítems
  Y el cliente generado del frontend compila contra él
```
**NFR:** misma regla de rendimiento que 1.1; autorización por la política existente de adjuntos; respuesta 404 uniforme (sin filtrar existencia).
**Manual:** N/A — endpoint interno sin cambio visible.

---

## HU 1.3 · [BACKEND] Resolución de trámites visibles y elegibles (tenant, alcance OT, compañía elegida)
**Capa:** BACKEND. **SP:** 3. **Dependencias:** ninguna (ola 0). Reutilizada por F1, F2 y F3.

**Como** equipo de seguridad **quiero** una única regla que decida qué trámites puede tocar un usuario en el lote **para** que los tres enfoques de rol se comporten igual y sin fugas.

**AC**
```gherkin
Escenario: Gestor
  Dado un Gestor de la compañía A
  Cuando resuelvo visibles de IDs de A y de B
  Entonces solo los de A son visibles

Escenario: Super Admin con compañía elegida
  Dado un Super Admin que eligió la compañía A
  Cuando resuelvo visibles de IDs de A y de B
  Entonces solo los de A son visibles
  Y sin compañía elegida no hay ninguno visible

Escenario: OT con alcance de clientes
  Dado un usuario OT con alcance a los clientes X e Y
  Cuando resuelvo visibles de trámites de X, Y y Z
  Entonces solo los de X e Y son visibles (un alcance restringido nunca amplía)

Escenario: Elegibilidad por estado
  Dado trámites en borrador, subsanación y radicado
  Entonces borrador y subsanación son elegibles (regla PermiteEdicionDatos) y radicado no, con motivo "estado no editable"

Escenario: Gate FLITO
  Dado un trámite bloqueado con BlockedCode por el gate FLITO
  Entonces es no elegible con ese motivo

Escenario: Indistinguible
  Entonces "no visible" y "no existe" devuelven la misma estructura de resultado

Escenario: Identidad y alcance propios de cada canal
  Dado una identidad de canal (listado, y en el futuro integración, formulario aparte o correo)
  Entonces el alcance se calcula siempre con la identidad y el tenant de ese canal, nunca con los de otro
  Y un canal sin alcance resuelve cero trámites visibles
```
**NFR:** una consulta por lote (sin N+1); pruebas con los tres perfiles; reusa `PermiteEdicionDatos` sin modificarla.
**Manual:** N/A — regla de servidor.
