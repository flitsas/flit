# Ajustes de impuestos e impuesto en diagnóstico

Rama: `feature/AB-14933-ajustes-flota`.

## Azure DevOps

| Ítem | ID | URL |
|---|---|---|
| Épica | 14932 | https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14932 |
| Feature | 14933 | https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14933 |
| HU backend | 14934 | https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14934 |
| HU frontend | 14935 | https://dev.azure.com/FlitDevOps/FLIT%20-%20EVOLUTION/_workitems/edit/14935 |

El sprint activo es el 19. El Sprint 20 no se pudo crear, así que los ítems quedaron en la iteración del proyecto y no en el sprint activo. Las historias siguen en New. Commits y Evidences no se rellenaron.

Una compañía puede tener solo Impuestos, solo Diagnóstico o los dos. La liquidación de impuesto de una placa no se duplica el mismo día si ya hubo una ejecución exitosa, salvo que el usuario la liquide a mano o la reprocese.

## Decisiones

- Sin límite de placas por lote por defecto. El tope por compañía sigue existiendo y, si se deja vacío, no corta la carga.
- Una carga automática el mismo día (calendario `America/Bogota`) no abre otra ejecución si ya hubo una exitosa. Si la del día falló, la siguiente sí liquida.
- Express y el reproceso son manuales: siempre abren ejecución.
- El contacto de respaldo (dirección, correo, teléfono) solo llena lo que el RUNT no trajo. El departamento sale de la secretaría de tránsito y no se elige en el formulario.
- El ahorro en pesos no se calcula. Se muestra deuda, paz y salvo por cruce de vigencias y el descuento que el portal informó.
- La respuesta completa del RUNT queda cifrada. Quien ya ve al propietario puede abrirla.

## Impuestos

- Placa única por compañía (`impuestos.placas_compania`). Las liquidaciones cuelgan de ella. Estado `OMITIDA` cuando la carga masiva no reliquida.
- Carga asíncrona: `POST /liquidaciones/masiva/trabajos` guarda el archivo y un proceso inserta las placas por trozos. El cupo hacia el scraper no se salta.
- Se quitó el techo de 5.000. El archivo admite hasta 20 MB. El tope contractual nulo significa sin límite.
- Cada ejecución guarda la capa `RUNT` o `IMPUESTO`, el origen del contacto y, cifrado, el JSON completo del RUNT.
- `solver_unavailable` queda como error reintentable, junto a `captcha_blocked`.
- Pantallas: `/liquidaciones/placas` (historial y reproceso), `/alertas`, `/gerencial`, pestaña Contacto en configuración.

## Diagnóstico

- Si la misma placa ya tuvo hoy una celda de impuesto exitosa, la carga automática cierra la celda con motivo `YA_LIQUIDADA_HOY`. Express y el reproceso no usan esa regla.

## Lo que esta entrega no cubre

- El contacto todavía se guarda en la configuración de Impuestos. Diagnóstico no lo lee.
- Diagnóstico no procesa en segundo plano un archivo de decenas de miles de placas. Su tope sigue siendo el de la compañía.
- El módulo gerencial muestra el libro de vigencias. No incluye el simulador de proyección ni la composición por energía.

## Pruebas

El proyecto de pruebas de Impuestos compila, con la regla del mismo día en `ReglaMismoDiaTests`. La corrida contra base no se ejecutó en esta sesión.
