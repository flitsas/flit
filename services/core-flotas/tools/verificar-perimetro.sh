#!/usr/bin/env bash
# Guardia de perímetro de Flotas: ningún cambio de una mejora de Flotas puede tocar otro producto de la suite.
# Uso (desde cualquier carpeta del repo): services/core-flotas/tools/verificar-perimetro.sh [rama-base]   (por defecto origin/develop)
# Sale 0 si todos los archivos cambiados están en la lista blanca; 1 si alguno cae fuera, y lo imprime.
set -euo pipefail
base="${1:-origin/develop}"
raiz="$(git rev-parse --show-toplevel)"
cd "$raiz"

permitidos='^(services/core-flotas/|frontend-flotas/|docs/flotas/|contracts/proto/flit/flotas/|contracts/openapi/flotas|contracts/asyncapi/flotas|docs/suite/handoff-vps-flotas\.md$)'

cambiados="$(git diff --name-only "$base"...HEAD)"
fuera="$(printf '%s\n' "$cambiados" | grep -v '^$' | grep -Ev "$permitidos" || true)"

# pnpm-lock.yaml es la única excepción: solo vale si cada hunk pertenece al importador de frontend-flotas.
if printf '%s\n' "$fuera" | grep -qx 'pnpm-lock.yaml'; then
  if git diff -U0 "$base"...HEAD -- pnpm-lock.yaml | grep -E '^[+-]' | grep -Ev '^(\+\+\+|---)' | grep -qv 'frontend-flotas'; then
    : # hay líneas ajenas: se deja pnpm-lock.yaml en la lista de infractores
  else
    fuera="$(printf '%s\n' "$fuera" | grep -vx 'pnpm-lock.yaml' || true)"
  fi
fi

total="$(printf '%s\n' "$cambiados" | grep -c . || true)"
if [ -n "$fuera" ]; then
  echo "PERÍMETRO VIOLADO: estos archivos están fuera de Flotas:" >&2
  printf '%s\n' "$fuera" | sed 's/^/  - /' >&2
  exit 1
fi
echo "Perímetro OK: $total archivos cambiados, todos dentro de Flotas."
