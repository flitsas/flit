# Monitores de Flotas — operación (fases 1 a 4)

Todo vive en `core-flotas` y `frontend-flotas`; ningún otro producto cambió. `services/core-flotas/tools/verificar-perimetro.sh` lo comprueba contra `origin/develop`.

## Interruptores (todos apagados salvo lo que ya existía)

| Variable | Qué hace | Por defecto |
|---|---|---|
| `Flotas__Pilares__Habilitado` | Muestra comparendos e impuesto por placa en `/flota`, en los monitores, en el Excel/PDF y en los avisos. Solo **lee** lo que Comparendos e Impuestos ya informan a Flotas por gRPC. | `false` |
| `Flotas__Pilares__PlazoSegundos` | Plazo por llamada en la tabla | `3` |
| `Flotas__Pilares__PlazoExposicionSegundos` | Plazo en exposición, monitores, exportes y avisos | `20` |
| `Flotas__Pilares__CacheSegundos` | Caché por empresa y placa | `60` |
| `Flotas__Pilares__TopeExposicion` | Máximo de placas evaluadas por solicitud | `5000` |

Un producto que la compañía no tiene activo **no se consulta**: la pantalla dice «Producto no activo», no «0». Tres fallos seguidos de una fuente la dejan en pausa 30 s (cortacircuitos) y solo ese pilar queda «No disponible».

## Qué hay

- **Fase 1** — columnas Comparendos e Impuesto en `/flota`, tarjetas de exposición (`GET /flota/exposicion`).
- **Fase 2** — `GET /flota/exportar` (.xlsx con los filtros de la vista, hasta 20.000 vehículos), `GET /flota/constancia` y `GET /flota/vehiculos/{placa}/constancia` (PDF), `POST /archivos/xlsx-a-csv` (las cargas aceptan .xlsx; hasta 5 MB y 20.000 filas). Las celdas de texto que empiezan por `= + - @` se escapan.
- **Fase 3** — `/monitores`: Resumen, SOAT, Revisión, Comparendos e Impuesto (`GET /flota/monitores`). Sin «Top por secretaría/departamento»: Comparendos e Impuestos no se lo informan a Flotas.
- **Fase 4** — frentes por empresa en `/alertas` (SOAT, revisión, comparendos, impuesto; por defecto SOAT y revisión), bandeja de avisos (`GET /avisos`, `POST /avisos/leer`) y el resumen por correo de siempre por el outbox. Un aviso no se repite mientras no cambie su estado. Migración `F6_Avisos_Frentes` (solo esquema `flotas`).

## Reversa

Apagar `Flotas__Pilares__Habilitado` devuelve la API y la pantalla al comportamiento anterior. La migración solo agrega una tabla y una columna con valor por defecto.

## Fases 5 y 6 (apagadas por defecto)

| Variable | Qué hace | Por defecto |
|---|---|---|
| `Flotas__SoloFlotas__Habilitado` | Permite que una empresa **sin** el producto Comparendos consulte los comparendos de sus placas por `core-consultas` (`ConsultarMultas`, por placa, sin forzar actualización: aprovecha su caché). Además cada empresa lo activa en `/integraciones`. Requiere `Flotas__Pilares__Habilitado` y `Flotas__Consultas__Address`. | `false` |
| `Flotas__SoloFlotas__TopeDiario` | Consultas externas por empresa y día (Bogotá) | `1000` |
| `Flotas__SoloFlotas__VigenciaHoras` | Cuánto se reutiliza un resultado | `6` |
| `Flotas__SoloFlotas__Concurrencia` | Consultas a la vez | `2` |
| `Flotas__Webhooks__Habilitado` | Entrega firmada de los avisos nuevos a la URL https de la empresa | `false` |

- **Solo Flotas — comparendos** por `ConsultarMultas` (placa).
- **Solo Flotas — impuesto** (`POST /flota/consultar-impuesto-externo`, hasta 20 placas por solicitud): lee el RUNT (`RuntIntempoService`) para obtener propietario, organismo, modelo y servicio; deriva el departamento del `organismo_transito` con el catálogo `flotas.organismos_transito` (304 filas copiadas del de Diagnóstico el 2026-12-18; un nombre ambiguo no deriva) y filtra con `ListarDepartamentosImpuesto`; luego `ConsultarImpuestoVehicular`. **El documento y el nombre del propietario solo viven en memoria durante la consulta; se guarda únicamente la situación y el total.** Servicio público = «No aplica»; departamento sin fuente = «Sin cobertura». Cada placa usa 2 consultas del tope diario (RUNT + impuesto). Un fallo no se guarda como «al día». El listado y los monitores solo **leen** lo ya consultado; gastar cupo exige la acción explícita «Consultar comparendos ahora» (`POST /flota/consultar-externas`, hasta 50 placas por solicitud, permiso de gestión). Las consultas con error no se guardan como «cero».
- **Webhooks**: `X-Flotas-Signature: sha256=HMAC(secreto, "{X-Flotas-Timestamp}.{cuerpo}")`, evento `aviso.creado`. Solo https y destinos públicos (se rechazan IP privadas, `localhost`, nombres internos y redirecciones; el nombre se vuelve a resolver en cada envío). Reintentos a 1 min, 5 min, 30 min, 2 h y 12 h; luego queda «fallido». El secreto se muestra una sola vez.
- Migración `F7_SoloFlotas_Webhooks` (solo esquema `flotas`). No se usa Brain: `core-consultas` sigue siendo la única salida externa.
