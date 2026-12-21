# ADR-0103: DR. FLIT es la interfaz de la suite; el proveedor es una sesión y las herramientas son capacidades del producto

**Fecha**: 2026-12-21
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (aceptación exclusiva humana)
**Tags**: arquitectura, suite, dr-flit, ia
**Épica**: #14791 (Features A #14919 y C #14918) · **Relacionados**: ADR-0060, ADR-0061, ADR-0062, ADR-0063

## Contexto
DR. FLIT vive solo en Trámites (`frontend/components/dr-flit`), atado a su JWT en localStorage, a su manual, a su cliente HTTP y a la búsqueda de «Gestión». La épica pide llevarlo a toda la suite y que por debajo atiendan agentes externos (Mía y Mateo, hoy en el portal de Johan sobre ElevenLabs; mañana posiblemente la plataforma Exxo, cuyo modelo aún no conocemos). La prueba del 2026-12-18 mostró que esos agentes explican, pero no consultan nada de FLIT.

## Decisión
1. **Paquete `@flit/dr-flit`** (`packages/dr-flit`) con el patrón de `@flit/shell`. Lo monta Trámites y las seis apps de la suite con sesión (Comparendos, Diagnóstico, Flotas, Impuestos, IRUC y el Hub) en el `overlay` de su Shell. Persona Natural queda fuera.
2. **Puertos** (contrato en `packages/dr-flit/src/contracts.ts`): identidad, cliente HTTP, manual (opcional), capacidades y transporte. El paquete no lee tokens ni importa nada de un producto.
3. **El proveedor es una sesión.** `POST /api/v1/dr-flit/session` devuelve el modo de transporte y las capacidades habilitadas. Hoy el único modo es `turnos` (el `POST /dr-flit/chat` actual, que queda como respaldo permanente). Un agente externo será el modo `externo` (Feature D), sin tocar la interfaz.
4. **Las herramientas son capacidades del producto**: consultas de solo lectura que cada app registra y que se ejecutan **en el navegador con la sesión del usuario**. Heredan tenant, familia y organismo de los endpoints existentes; un proveedor externo nunca llama a FLIT con una identidad que él mismo declara.
5. **Backend**: `/api/v1/dr-flit` se acepta con el token de cualquier producto de la suite (el producto sale del `aud`), queda fuera de la exigencia del producto Trámites, y el interruptor se aplica por producto en el servidor (no solo oculta la interfaz).

## Alternativas
- **Uso de herramientas en nuestro propio motor** (el LLM llama a FLIT desde el backend): reescribe el parser y el contrato de intenciones de ADR-0060. Se hará solo si Exxo entrega definiciones de agente exportables.
- **Herramientas de servidor llamadas por el proveedor**: exigen un token de delegación por conversación y un endpoint nuevo expuesto a terceros. Descartado mientras no haga falta.

## Tradeoff
Con el modo `externo`, los turnos no pasan por nuestro backend: el cupo y el consumo se contarán por sesión o por aviso del proveedor, no por mensaje. Los nombres de las capacidades los fijamos nosotros y el proveedor se adapta a ellos.
