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
