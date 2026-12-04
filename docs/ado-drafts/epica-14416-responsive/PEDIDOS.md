# Pedidos a `packages/*` (épica #14416)

Cambios que la épica necesita en paquetes compartidos. No se hacen desde la rama de la épica: el coordinador de `packages/*` los toma. Donde hay un parche local en la app, se indica.

## 1. Botón redondo del menú tapa contenido (`packages/shell/src/dock/DockMobile.tsx`)

- **Qué pasa:** a 375 px el botón `dock-fab` queda fijo abajo al centro y tapa botones al desplazarse (p. ej. «Limpiar» en Compañías, a 375 px en la vista inicial).
- **Propuesta:** ocultar el botón mientras se desplaza hacia abajo y mostrarlo al detenerse. El `main` de `SuiteShell` ya reserva `pb-28`, así que el espacio al final de la página no basta para el solape en mitad del scroll.
- **Aplicado en la rama (pedido del usuario en la sesión):** `DockMobile.tsx` oculta el botón mientras la página baja y lo muestra al detenerse o al subir. Revisar con el coordinador de `packages/shell`.

## 2. Cabecera de página no contiene su ancho (`packages/ui/src/CabeceraModulo.tsx`)

- **Qué pasa:** como ítem de una fila `flex-wrap`, la cabecera toma el ancho máximo de su contenido y puede superar el viewport (medido: 665 px a 375 px en Organismos de tránsito).
- **Propuesta:** que la raíz lleve `w-full min-w-0`.
- **Parche local:** `frontend/app/admin/transit-offices/page.tsx` envuelve `ModuleTitle` en `<div className="w-full min-w-0">`.

## 3. Tira de pestañas con scroll horizontal (`packages/ui/src/Pestanas.tsx`, `PESTANAS_LISTA_CLS`)

- **Qué pasa:** `overflow-x-auto whitespace-nowrap` oculta pestañas tras scroll en celular y tableta.
- **Propuesta:** en `< 1024 px` envolver en varias líneas (`flex-wrap`, `whitespace-normal`, `overflow-visible`).
- **Parche local:** regla global `[role="tablist"]` bajo 1024 px en `frontend/app/globals.css`.

## 4. Filtro de chips con deslizamiento horizontal (`packages/ui/src/ChipsFiltro.tsx`, `EMBUDO_CLS`)

- **Qué pasa:** `max-sm:flex max-sm:snap-x max-sm:overflow-x-auto` crea un carrusel en celular, en contra del criterio de la épica.
- **Parche local:** la franja de estados de Trámites usa su propia cuadrícula de dos columnas (`frontend/components/operacion/FranjaEstados.tsx`).
- **Propuesta:** envolver en celular como las pestañas.
