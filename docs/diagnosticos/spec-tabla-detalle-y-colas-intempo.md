# Especificación: tabla de diagnósticos e Intempo en serie

Especificación de implementación de la tabla del semáforo y del ritmo de las colas hacia Intempo y el portal de impuesto. El trabajo quedó registrado en la HU #14867, hija de la épica #14776.

## Alcance

Dos cambios independientes.

1. Tabla del semáforo del lote en [frontend-diagnostico/components/tablero/CeldaSemaforo.tsx](frontend-diagnostico/components/tablero/CeldaSemaforo.tsx) y [frontend-diagnostico/components/tablero/GrillaSemaforos.tsx](frontend-diagnostico/components/tablero/GrillaSemaforos.tsx). La misma tabla la usan compañía y backoffice.
2. Ritmo de salida hacia Intempo y de las colas de impuesto en `core-consultas`.

Fuera de alcance: la página de detalle de una consulta ([PaginaDetalleConsulta.tsx](frontend-diagnostico/components/tablero/PaginaDetalleConsulta.tsx), [DetalleCelda.tsx](frontend-diagnostico/components/tablero/DetalleCelda.tsx)) sigue con el chip de texto. La lista de intentos de la auditoría del detalle se conserva. `ChipEstadoCelda` sigue existiendo para esas pantallas. No se cambia `ProgramadorReintentos` ni `PoliticaReintentos`. No se serializan las colas mixtas `consultas.diagnostico` y `consultas.diagnostico-express` (siguen en 8/16 y 4/8): ahí viajan también SIMIT y avalúo.

## 1. Tabla

### 1.1 Ocultar el número de intento

Quitar el rótulo visible `Intento {n}/{N}` y el atributo `data-intento` de `CeldaSemaforo`. Quitar también el sufijo del nombre accesible `, en reintento: intento n de N`. Los campos `intento` e `intentos_max` de la grilla se quedan en la API; el frontend deja de pintarlos.

### 1.2 Íconos en círculo, en horizontal

En la grilla, cada consulta deja de ser un badge con texto (`ChipEstadoCelda` con prefijo `RUNT ·` / `SIMIT ·`). Pasa a ser un círculo de 40px (`size-10`), con el ícono de la fuente a 20px en `currentColor`.

En Vehículo, Propietario y Locatario los dos círculos van en fila (`flex-row items-center gap-1.5`). Avalúo e Impuesto siguen siendo una sola celda, con su círculo.

Íconos:

- RUNT del vehículo: glifo `carro` del kit ([packages/ui/src/iconos-kit.ts](packages/ui/src/iconos-kit.ts), clave `carro`).
- RUNT propietario: `IconoDxRuntPersona`. RUNT locatario: `IconoDxLocatario`.
- SIMIT (vehículo, propietario y locatario): `IconoDxSimit` (tiquete de multa).
- Avalúo comercial: `IconoDxAvaluo` (etiqueta de precio).
- Impuesto departamental: `IconoDxImpuesto` (edificio público).

El círculo usa los tokens de [frontend-diagnostico/app/dx/tokens-dx.css](frontend-diagnostico/app/dx/tokens-dx.css): borde de 2px `--dx-estado-<tono>-borde` e ícono `--dx-estado-<tono>`. Fondo transparente. Sin animación.

Texto del estado, en el tooltip y en el nombre accesible:

- `PENDIENTE`: Sin ejecutar (amarillo). Anillo discontinuo.
- `EN_CURSO`: Sin ejecutar (en curso) (azul). Anillo doble, estático.
- `COMPLETADO`: Ejecutado (verde). Anillo continuo.
- `COMPLETADO` de impuesto con `tiene_deuda`: Con deuda (naranja). Anillo continuo.
- `ERROR`: Error (rojo), con el glifo `IconoDxError` a 12px en la esquina. La nota corta sigue en el tooltip.
- `NA`: Novedad (gris), con `IconoDxNovedad` en la esquina y el motivo en el tooltip.
- Fuente no pedida: Sin solicitar, con el glifo «menos» en la esquina.
- Pedida aún sin celda: Sin ejecutar, igual que pendiente (anillo discontinuo).

El color no es el único indicador (WCAG 2.1 AA, 1.4.1): tooltip, texto `sr-only` y el patrón del anillo o el glifo de esquina.

El tooltip se actualiza con la grilla incremental. En columna de sujeto el título es `«RUNT · Sin ejecutar»`. Enlace al detalle, foco visible, `target="_blank"` y aviso de pestaña nueva se mantienen. Por debajo de 1024px la línea secundaria bajo la celda se mantiene.

Reprocesar, marca de backoffice y «Llenar a mano» quedan debajo del círculo.

## 2. Colas: una consulta y luego la siguiente

El RUNT de Intempo comparte un limitador por instancia entre el bus del lote, el Express, el gRPC directo y el reintento ya republicado. El defecto de concurrencia pasa de 4 a 1. La tasa sigue en 4 por segundo, así la siguiente llamada entra al soltar el permiso, sin una espera extra de un segundo.

El impuesto sale por el portal HTTP ([TransporteImpuestoHttp.cs](services/core-consultas/src/Flit.Consultas.Api/Impuesto/TransporteImpuestoHttp.cs)). Sus colas pasan a una a la vez:

- `consultas.diagnostico-impuesto`: concurrencia 1, prefetch 1.
- `consultas.diagnostico-impuesto-express`: concurrencia 1, prefetch 1.

El tope de Intempo sigue siendo por instancia. Con varias réplicas el total es una por réplica. Este cambio no agrega un candado distribuido. Si el ambiente define `INTEMPO_API_MAX_CONCURRENT`, ese valor manda; en el despliegue hay que dejarla en 1 o sin definir.

Los reintentos se dejan en [ProgramadorReintentos.cs](services/core-diagnostico/src/Flit.Diagnostico.Api/Modulos/Consultas/Bus/ProgramadorReintentos.cs): backoff 1, 2 y 4 min, colas `diagnostico.consultas-resultados.espera.n`, y republicación cuando vence `disponible_desde`. Durante la espera el cupo queda libre. `core-consultas` sigue ejecutando cada trabajo una sola vez.

```mermaid
flowchart LR
  lote[ColaLote]
  express[ColaExpress]
  limitador[LimitadorIntempo_unaEnVuelo]
  apiIntempo[ApiIntempo]
  colaImpuesto[ColaImpuesto_unaALaVez]
  portal[PortalImpuesto]
  espera[ColaEsperaReintentos]
  lote --> limitador
  express --> limitador
  limitador --> apiIntempo
  apiIntempo --> espera
  colaImpuesto --> portal
  portal --> espera
```

## Roles

- UX/UI: círculo, íconos, patrón del anillo, tooltip y fila horizontal.
- Dev frontend: `CeldaSemaforo` y `GrillaSemaforos`.
- Dev backend: defecto del limitador Intempo y concurrencia de las dos colas de impuesto.
- Test: unitarios de grilla, semáforo, intento, limitador y consumidores. `dev-tester` y evidencias en ADO quedan pendientes hasta tener HU.
- QA: sin casos certificados ni ejecución E2E oficial. Gap: no hay work item Active, ni QA, ni code review formal.
