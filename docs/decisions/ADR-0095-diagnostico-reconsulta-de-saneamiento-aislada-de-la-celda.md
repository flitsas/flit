# ADR-0095: Reconsulta de saneamiento aislada de la celda

**Fecha**: 2026-12-01
**Status**: Propuesto
**Deciders**: Líder Técnico FLIT (la aceptación es exclusiva de un humano, regla FLIT 15), PO
**Tags**: arquitectura, backend, diagnostico, saneamiento, bus, core-diagnostico
**Relación**: aplica `ADR-0075` (consultas por el bus, core-consultas no se modifica), `ADR-0087` (saneamiento, máquina de estados y S14), `ADR-0072` (aislamiento por empresa) y `ADR-0086` (versión de fila del tablero). No contradice ningún ADR Aceptado.
**Contexto de negocio**: Épica #14776, Feature #14803, HUs #14810 (BE) y #14811 (FE).

## Contexto

Al marcar «Sanear» un vehículo, la compañía quiere saber si las novedades que lo motivaron siguen vigentes. Las decisiones del PO (2026-12-01) fijan:

- El PUT de la compañía (y el masivo) reconsulta **solo las fuentes con novedad** del vehículo. La solicitud se crea igual en SOLICITADO.
- El resultado (Saneado, No saneado o No se pudo confirmar) se guarda **aparte**: no toca la celda, el semáforo, el dictamen ni el estado del lote (S14 de ADR-0087 intacta).
- Sin ningún límite de cantidad (ni por vehículo, ni por masivo, ni diario). Cada llamada al proveedor se registra como **consumo con origen SANEAMIENTO**.
- Persistencia en una columna `jsonb` del saneamiento (no tabla nueva). La pantalla se entera subiendo la versión de la fila.
- Sin purga automática de parciales huérfanos (D3 = c, riesgo Ley 1581 aceptado por el usuario). El parcial se borra al terminar.

Hechos del código: el trabajo del bus lleva `consultaId` = id de la celda y un `trabajoId`; el consumidor descarta con `TRABAJO_NO_VIGENTE` el resultado cuyo `trabajoId` no es el vigente de la celda. La reutilización del mismo día (D-10) solo la aplica `PublicadorCeldas`. core-consultas no cachea.

## Decisión

1. **Bus con `trabajo_id` propio (A1).** `LanzadorReconsulta` arma las solicitudes con el `IConstructorSolicitud` de la fuente sobre una **copia desconectada** de la celda (`Payload` y `RespuestaFuenteCifrada` en null) y encola `consultas.diagnostico[-express].<fuente>` con `consultaId` = la celda y un `trabajoId` nuevo. No inyecta `PublicadorCeldas` ni `ReutilizacionMismoDia`: D-10 queda fuera por construcción. Contrato asyncapi sin cambios.
2. **Desvío en el consumidor.** Antes de `TRABAJO_NO_VIGENTE`, `ConsumidorResultados` busca (EF LINQ, empresa del sobre) los saneamientos del vehículo de la celda y el nodo de la reconsulta cuyo `trabajo_id` coincide. Si lo hay, el resultado va a `ManejadorReconsulta`; si no, se descarta como hoy. La clave del nodo sale del mapa cerrado `Fuente → celda`, nunca del mensaje.
3. **Persistencia en `diagnostico.saneamientos.reconsulta jsonb`**, indexada por celda consultada (SOAT y RTM comparten la RUNT). Forma cerrada por `ck_saneamientos_reconsulta_forma` (migración `S4_ReconsultaSaneamiento`). El estado agregado, `terminada_en` y la conversión a VENCIDA se **derivan al leer** (vence a los 15 min, `Diagnostico:Saneamiento:ReconsultaVigenciaMinutos`).
4. **Escritura serializada por bloqueo, sin SQL crudo.** Cada resultado se procesa en un scope propio (`ProgramadorReintentos.EnScopeDeLaEmpresaAsync`, que fija la empresa): bloquea cabecera → vehículo (orden canónico), **después** lee el saneamiento, aplica el ejecutor sobre la copia (las personas ya respondidas salen de `payload_parcial` vía `ContextoCelda.Previo`, nunca de `celdas.payload`) y reemplaza el jsonb con `ExecuteUpdate` condicionado al valor leído (compare-and-set). 0 filas ⇒ se descarta sin lanzar. Así dos personas de la misma consulta no se pisan y una escritura de la reconsulta nunca cae entre la relectura y el guardado del backoffice ni del DELETE.
5. **Veredicto en memoria.** Las celdas del vehículo con la de la fuente reemplazada por el resultado nuevo (la respuesta cifrada solo en memoria) → `LecturasVehiculo` → `HallazgosSaneamiento`. Fuente que sigue en hallazgos ⇒ NO_SANEADO; ausente y con la lectura disponible ⇒ SANEADO; si no se puede leer ⇒ NO_CONFIRMADO.
6. **Reintentos** con la misma `PoliticaReintentos` (máx. 3, backoff 1/2/4 min): se guarda `intentos_auto` y `disponible_desde`, se lanza `ReintentoProgramadoException` y al volver se republica con `trabajo_id` nuevo. Agotados ⇒ NO_CONFIRMADO/REINTENTOS_AGOTADOS; definitivo ⇒ ERROR_DEFINITIVO; desde caché (defensivo) ⇒ DESDE_CACHE; fuera de plazo ⇒ VENCIDA.
7. **Consumo con origen SANEAMIENTO.** Cada llamada deja un `intentos_consulta` ligado a la celda con `disparador = SANEAMIENTO` (valor nuevo de `DisparadorIntento`, CHECK `ck_intentos_consulta_disparador` ampliado en la misma S4), `usuario_id` null y `desde_cache` false; en las celdas de persona, uno por persona. Se excluye del estimado frente a consumido del lote, de la auditoría y numeración de la celda (#14808 AC3), de las estadísticas por fuente y del reporte `consultas`. El reporte `consumo` del backoffice lo suma en la columna `consultas_saneamiento` («Consultas por saneamiento»): intentos SANEAMIENTO con `inicio` en el rango y `desde_cache=false`, por empresa, sin la cohorte de lotes.
8. **DELETE de la compañía** bloquea cabecera → vehículo antes de leer el saneamiento y pasa las consultas en curso a NO_CONFIRMADO/CANCELADA (sin parcial) en la propiedad seguida. Un resultado tardío se descarta (su llamada sí queda como consumo).
9. **Aviso a la pantalla** por versión de fila (`SubirVersionFilaAsync`) al cerrar o cancelar una consulta. La API expone `reconsulta` con records tipados (`ReconsultaSaneamientoDto`, `ReconsultaFuenteDto`); nunca `payload_parcial`, `trabajo_id` ni `intentos_auto`.

## Alternativas consideradas

- **A2 gRPC síncrono desde el PUT.** Rompe ADR-0075, PUT de 5–60 s y sin reintentos con backoff. Descartada.
- **A3 Reproceso de la celda con bandera «no aplicar».** Pondría la celda PENDIENTE/EN_CURSO, subiría versión y pasaría el lote a EN_PROCESO: viola la decisión 3. Descartada.
- **B2 Tabla `reconsultas_saneamiento`.** Sin efecto sobre el `xmin` del saneamiento, pero con entidad de empresa nueva (FK compuesta, filtro, fuga). Descartada por el PO.
- **`UPDATE … jsonb_set` por clave con SQL crudo** (diseño v2). Escribía solo el nodo, pero añadía SQL crudo fuera de las colas (prueba de arquitectura `TomaEntreEmpresasSoloEnColaTests`) y aun así exigía bloquear y leer después (SP-2). Con el bloqueo, reemplazar el jsonb completo por EF con compare-and-set es equivalente y queda bajo el filtro global de empresa.
- **Índice GIN o tabla de lookup por `trabajo_id`.** Innecesarios: el consumidor ya llega por la celda al vehículo y a sus saneamientos (pocas filas).
- **Límites (2 por vehículo/24 h, 50 por masivo, tope diario).** Retirados por el PO (Seg D1); el consumo queda medido por origen.
- **Purga de parciales en el reconciliador.** Rechazada por el usuario (D3 = c).

## Consecuencias

**Positivas**
- Sin entidad ni tabla nueva; el alta va en el INSERT del saneamiento; core-consultas y asyncapi sin cambios.
- La reconsulta es consumo medible por origen sin contaminar las métricas del lote ni la auditoría de la celda.
- Sin SQL crudo nuevo: todo pasa por EF con el filtro de empresa y `tenant_id` explícito.

**Negativas**
- El `xmin` del saneamiento (la `version` del contrato) cambia con cada escritura de la reconsulta durante unos minutos tras marcar: el backoffice puede recibir 409 `VERSION_DESACTUALIZADA`; el FE reintenta una vez solo si lo único distinto es `version` (Seg D2 = a).
- El bloqueo de cabecera y vehículo en cada resultado de la reconsulta pone en fila esos resultados con los cierres de celdas del mismo lote (contención breve y acotada al lote).
- Si una reconsulta de persona nunca recibe respuesta (mensaje en la DLQ), su `payload_parcial` queda guardado (riesgo Ley 1581 aceptado, D3 = c). El parcial es el payload normalizado (sin nombres ni documentos), la misma clase de dato que `celdas.payload`.
- Si el mensaje falla después de que el scope propio confirmó (p. ej. la bandeja), su reentrega puede duplicar el intento de consumo de una persona parcial; el estado de la reconsulta no se duplica.
- El CHECK jsonb es más débil que columnas tipadas.
- El bloqueo de `EscritorReconsulta.BloquearAsync` es un `UPDATE … SET version_tablero = version_tablero` sobre la cabecera y el vehículo: no cambia valores, pero sí crea versión de fila, así que el `xmin` de la cabecera (su token de concurrencia, `CabeceraDiagnostico.Version`) cambia con cada resultado de la reconsulta durante el plazo (15 min por defecto). Es la misma rotación que ya produce cada cierre de celda (`EscritorCeldas.SubirVersionTableroAsync`). Quien lee la cabecera con seguimiento y la guarda después puede recibir `DbUpdateConcurrencyException` si un resultado se confirma en medio: `CierrePanel` responde 409 `LOTE_MODIFICADO`; `EncoladorConsultas` (vía `ServicioConfirmacionVehiculos`) responde 409 `VEHICULOS_YA_CONFIRMADOS`, aunque en la práctica confirma lotes en `CREADO`, que aún no tienen saneamientos; cualquier otro guardado cae en el manejador global (409 `CONFLICTO_CONCURRENCIA`). **Ninguno reintenta solo**: el cliente vuelve a leer y repite. No se cambia el código (tanda de correcciones de la épica #14776): un bloqueo sin escritura (`SELECT … FOR UPDATE`) exigiría SQL crudo, que esta decisión evita.
- Reconsulta de SIMIT por persona con varias personas: al cerrar, la columna cifrada en memoria solo trae la respuesta cruda de la ÚLTIMA persona, y paz y salvo, acuerdos y multas (que `HallazgosSaneamiento` usa para decir DEUDA) solo salen de esa respuesta (`SimitVisible.Completar`). Para no dar un SANEADO falso, cada persona deja su resultado en `payload_parcial` ya completado con su respuesta (`ManejadorReconsulta.ConDatosDeLaRespuesta`). Esos campos son datos de la deuda sin nombres ni documentos (los mismos del detalle de la celda) y se borran con el parcial al cerrar.
- Si lanzar la reconsulta falla (hallazgos ilegibles, una solicitud que no se arma, configuración), el saneamiento se guarda igual con `reconsulta` null y queda un log sin PII (`origen=SANEAMIENTO`, tipo de excepción); los trabajos se encolan solo al final, así que no quedan huérfanos. Las fallas de la base y la cancelación sí revierten el PUT o el masivo. Con solo hallazgos `OTRO` (sin celda que reconsultar) `reconsulta` también queda null.

## Seguimiento

- Esquema y migración: `S4_ReconsultaSaneamiento` (columna, `ck_saneamientos_reconsulta_forma` y `ck_intentos_consulta_disparador` con SANEAMIENTO; `Down` con guardas).
- Contrato: `contracts/openapi/diagnostico.v1.yaml` 1.8.0.
