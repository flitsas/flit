# ADR-0102: Flotas es un producto propio de la suite y es dueño del dato de vehículo

**Fecha**: 2026-12-16
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana)
**Tags**: arquitectura, suite, flotas, datos
**Plan**: `docs/flotas/plan-implementacion-flotas.md` · **Relacionados**: ADR-0064, ADR-0070, ADR-0072, ADR-0074, ADR-0094

## Contexto
Se migran los módulos «Flota» y «Activos» de la rama `feature/kyverum-comparendos` como un producto nuevo de la suite. En Kyverum todo vivía en una sola base; en FLIT cada servicio es dueño de un esquema y no existe un vehículo compartido.

## Decisión
1. Flotas nace de `core-plantilla` como `core-flotas` (esquema `flotas`) con su `frontend-flotas`.
2. Flotas es dueño de su registro de vehículos (placa por empresa), siniestros, mantenimientos, odómetro, contratos, recobros, conductores y PESV.
3. De Comparendos, Impuestos, Consultas, Diagnóstico y Trámites obtiene señales por gRPC/RabbitMQ; nunca lee sus tablas (ADR-0064).
4. El riesgo del activo se calcula con una función pura que recibe esas señales.
5. Todo lo visible va tras bandera apagada por defecto.

## Alternativas
- Registro de vehículo compartido en la plataforma: más grande, requiere ADR propio y bloquea el producto. Descartada por ahora.

## Tradeoff
Una placa puede existir en varios servicios con datos propios; la coherencia se logra por contrato, no por tabla común.
