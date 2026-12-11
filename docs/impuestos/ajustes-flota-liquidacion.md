# Ajustes de flota en Impuestos — índice de la rama

Rama de integración: `feature/AB-14933-ajustes-flota` (D16). Este archivo es solo un índice: el diseño, las decisiones y los criterios de aceptación viven en los documentos enlazados. No repite topes ni reglas para no contradecir al código.

## Documentos

| Documento | Qué contiene |
|---|---|
| [plan-correccion-flota-2026-12-10.md](plan-correccion-flota-2026-12-10.md) | Plan de corrección: matriz requisito → HU (§C.1), modelo de ejecuciones (§C.0), migraciones M1–M9 (§F.2), work items (§H.2) y Gherkin (Anexo I) |
| [decisiones-flota.md](decisiones-flota.md) | Decisiones cerradas del usuario (mandan sobre el plan si discrepan) |
| [auditoria-cambios-2026-12-10.md](auditoria-cambios-2026-12-10.md) | Auditoría de `cambios.pdf` frente al código de la rama (archivo:línea) |
| [`contracts/openapi/impuestos.v1.yaml`](../../contracts/openapi/impuestos.v1.yaml) | Contrato REST 1.4.0 con todas las rutas del plan; un test de contrato (`ContratoOpenApiTests`) falla si una ruta mapeada no está en el yaml |

## Azure DevOps

Todo cuelga del Feature #14933 en FLIT - EVOLUTION (D19). La HU de implementación del backend es #14959.

## Topes

Los topes vigentes son los del código y su test, no los de este índice: `AnalizadorCarga` (filas y placas por archivo, ver HU A1 del plan) y el tope de placas por lote de la configuración de cada compañía (vacío = sin límite).
