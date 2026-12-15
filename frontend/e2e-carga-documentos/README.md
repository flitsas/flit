# Suite E2E de la carga masiva de documentos entre trámites (Épica #14676, HU #15019)

Playwright contra una pila LOCAL aislada. Nada sale a producción ni a un proveedor de OCR de pago.

## Seguridad de la pila (lo que garantiza `levantar.ps1`)

- Almacenamiento: la API arranca con `FileManager__BaseUrl=http://127.0.0.1:4599/` (stub local `stub-filemanager.mjs`). El
  `global-setup` pide un presign y ABORTA toda la suite si la URL no apunta al stub.
- OCR: `Ocr__Provider=mock` (sin red). Para «OCR falla» se levanta con `-Ocr falla`: el proveedor apunta a `stub-ocr-falla.mjs`
  (siempre 500, con contador de llamadas) y una clave ficticia.
- Base: `flit_v2_local` (local). Los datos sembrados llevan la marca `E2E CARGA` / dominio `@e2e-carga.local`.

## Levantar

```
pwsh -File frontend/e2e-carga-documentos/levantar.ps1                # OCR simulado que acierta (puertos 4503 API, 3510 front, 4599 stub)
pwsh -File frontend/e2e-carga-documentos/levantar.ps1 -Ocr falla     # además el OCR simulado que falla (4598)
pwsh -File frontend/e2e-carga-documentos/apagar.ps1                  # detiene SOLO lo que levantó (pids.json)
```

## Correr

```
cd frontend
pnpm test:e2e:carga-documentos                                          # todo (AC4 se omite si no es la pila `falla`)
E2E_OCR_MODO=falla pnpm test:e2e:carga-documentos ac04 ac05             # con la pila -Ocr falla
pnpm test:e2e:carga-documentos ac01                                     # un criterio
```

Variables: `E2E_BASE_URL` (por defecto http://localhost:3510), `E2E_API`, `E2E_OCR_MODO` (`mock`|`falla`).
Reporte JSON: `test-results/carga-documentos-reporte.json`; capturas: `test-results/carga-documentos-capturas/`.

## Idempotencia y limpieza

Cada corrida crea borradores NUEVOS; las compañías, usuarios y alcances se siembran una sola vez (por nombre/NIT). Limpieza
manual (solo lo de la suite): borrar por tenant los registros de `E2E CARGA Compania A|B` y `E2E CARGA Cliente C`
(trámites, lotes, adjuntos, usuarios `@e2e-carga.local`, políticas operativas) y la carpeta
`%TEMP%\flit-carga-documentos-e2e-filemanager`.
