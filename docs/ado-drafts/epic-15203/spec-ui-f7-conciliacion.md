# Spec UI — F7 · Conciliación de la factura del organismo (#15313)

**Fecha:** 2026-12-29
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15313 `[FRONTEND]` · Feature #15287 · Épica #15203 · **Depende de:** #15312 y #15308
**Ubicación:** detalle del trámite, sección `Cotización`

**Fuente de diseño usada:** heredada (`flit-design-guardian`, `@flit/ui`) y la skill `flit-detalle-tramite`. `docs/suite/design-system.md` no está aprobado.
**Mandan sobre esta spec, en este orden:** `ac-f5-f6-f7.md`, `decisiones.md`, `security-previa-f5-f7.md` y `contrato-f5-f7.md` §4.
**Código de referencia:** `feature/AB-15203-cotizacion-tramite` @ 680286288.

---

## 1. Alcance

En un trámite aprobado con cotización, el Super Admin registra lo que facturó el organismo y ve la diferencia contra el rubro cotizado y el historial.

**Fuera:** adjuntar la factura, notas, editar o borrar conciliaciones, conciliar otros rubros, cambiar el total o la venta. La función apagada (CG-1) no afecta a la conciliación.

---

## 2. Dónde se inserta

```
Detalle · sección Cotización · contenedor `flex flex-col gap-4`
├─ TarjetaDetalle «Cotización»                          #15308
│  └─ Organismo de tránsito … Factura {valor}. Diferencia {valor}.
└─ TarjetaDetalle «Conciliación con el organismo»       NUEVA
   ├─ Comparación vigente
   ├─ Registro de factura
   └─ Historial
```

- Son dos tarjetas hermanas, fuera de Datos comerciales.
- **Quién la ve:** solo con `esSuperAdmin` y sin `consultaMode`. Si no, no se monta, no deja hueco y **no llama a la API** (SG-16).
- **Conciliación vigente junto al rubro (#15308):** la ve cualquiera que vea el trámite, porque llega en `reconciliation` del GET de cotización, sin autor. Sus textos están en `spec-ui-f5-cotizacion.md` §3.3.

## 3. Qué se ve en cada caso

| Situación | Muestra |
|---|---|
| `aprobado`, `canReconcile`, sin `readOnly` | Campo, comparación e historial |
| `aprobado`, `canReconcile`, con `readOnly` | Comparación e historial, sin campo |
| `blockedReason: organismo_no_disponible` | `No se puede conciliar: la cotización no tiene el valor del organismo.` Sin campo |
| `blockedReason: cotizacion_ausente` | `Este trámite no tiene cotización. No hay con qué comparar.` Sin campo |
| Otro estado con historial | Solo comparación e historial, con `Solo se puede registrar la factura de un trámite aprobado.` |
| Otro estado sin historial | La tarjeta no aparece |
| `blockedReason` desconocido | `No se puede registrar la factura en este momento.` Sin campo |

- En un estado distinto de aprobado se hace el GET y la tarjeta aparece solo si hay `items`. Mientras carga **no** se muestra esqueleto, para no enseñar una tarjeta que luego desaparece. Si el GET falla, sí aparece con su error.
- Si el usuario pulsó `Reintentar` y no hay historial, la tarjeta permanece con `Solo se puede registrar la factura de un trámite aprobado.` hasta salir de la sección.
- El campo depende de `canReconcile`, que decide el servidor, no solo del estado en pantalla.

---

## 4. Comparación vigente

| Situación | Muestra |
|---|---|
| Sin conciliaciones | `Aún no se ha registrado la factura del organismo.` y `Valor cotizado del organismo: {COP}` |
| Vigente y comparable | Tres datos: `Factura del organismo`, `Valor cotizado del organismo`, `Diferencia` |
| Vigente y no comparable | `Factura del organismo` y `La última conciliación corresponde a una cotización anterior.` Sin diferencia frente a la cotización actual |

**Diferencia**, siempre con cifra y frase:

| Valor | Frase |
|---|---|
| Positivo | `+{COP}` · `La factura cobró más que lo cotizado.` |
| Negativo | `−{COP}` · `La factura cobró menos que lo cotizado.` |
| Cero | `$ 0` · `La factura coincide con lo cotizado.` |

- Se muestra `differenceCop` tal como llega; el cliente no la calcula, ni como vista previa.
- No usa rojo ni verde: cobrar más o menos no es un error. Tono neutro con icono.
- Al pie: `La conciliación cubre lo que cobra el organismo, no el total.`

---

## 5. Registrar la factura

| Elemento | Texto |
|---|---|
| Etiqueta | `Valor de la factura del organismo` |
| Ayuda | `Pesos enteros, sin centavos.` |
| Botón | `Registrar factura`; ocupado, `Registrando…` |

**Errores del campo**, al enviar:

| Caso | Texto |
|---|---|
| Vacío | `Escribe el valor de la factura.` |
| Cero | `El valor debe ser mayor que cero.` |
| Formato, centavos o máximo | Los textos de `interpretarPesos`, sin ejemplo numérico |

Cada envío con error lo anuncia de nuevo, aunque el texto no cambie.

El importe se interpreta completo con `interpretarPesos`; nunca se filtran caracteres. El valor escrito no se precarga con el cotizado.

**Si ya hay una conciliación vigente**, `Registrar factura` abre una confirmación **dentro de la tarjeta**:
- Texto: `¿Registrar {valor} como la nueva factura? La conciliación anterior quedará en el historial.`
- Botones: `Registrar y reemplazar` y `Cancelar`.
- El foco va al texto de la confirmación; `Cancelar` lo devuelve al botón. El campo queda en solo lectura mientras tanto.
- No es un segundo diálogo: `DetalleTramiteShell` escucha Escape y cerraría todo el detalle. En la confirmación, Escape equivale a `Cancelar` y no se propaga.

**Al guardar:**
1. Una referencia síncrona impide el doble envío. El POST no se reintenta solo.
2. El 201 trae el historial completo: se pinta sin otra lectura, el campo se vacía y se lee `Factura registrada.` en `role="status"`.
3. Se vuelve a leer la tarjeta de cotización, sin desmontarla. Si falla, conserva lo que mostraba con `No pudimos actualizar la cotización.` y `Reintentar`; la conciliación guardada no se marca como fallida.
4. El foco va al título de la comparación.

**Respuesta perdida** (red, 502 o 504): se hace GET antes de liberar el botón. Si la vigente cambió y su factura es la enviada, se trata como éxito. Si no cambió: `No recibimos la respuesta. La factura no se registró.` Si cambió con otro valor, se trata como `conflicto_concurrencia`. Si el GET falla: `No pudimos comprobar si la factura se registró.` con `Comprobar de nuevo`, y el registro sigue bloqueado.

---

## 6. Historial

Título `Historial de conciliaciones ({n})`, el más reciente primero. Con más de 5, se ven 5 y un botón `Ver todas ({n})` / `Ver menos`. Con 100: `Se muestran las 100 más recientes.`

| Columna | Valor |
|---|---|
| `Fecha` | `formatFechaHora(reconciledAt)` |
| `Factura` | COP |
| `Cotizado` | `quotedOrganismAmountCop` de esa conciliación |
| `Diferencia` | Con signo |
| `Registrada por` | `reconciledByName`; null: `Sin dato` |
| `Estado` | `Vigente` (`isCurrent`) o `Anterior`; además `De otra cotización` si `isComparable` es falso |

- La diferencia del historial compara cada factura con **su** cotización, por eso se muestra aunque no sea comparable con la actual.
- Desde 1024 px, `DataTable`; por debajo, sus tarjetas, con `Estado` y `Factura` primero. En tarjetas, el orden cambia solo a la vista; el DOM conserva el de la tabla.
- El estado de cada fila no es una región viva.
- Sin conciliaciones no hay sección de historial.

---

## 7. Estados y errores

| Estado | Qué se ve |
|---|---|
| **Cargando** | En aprobado, `SeccionCargando` con `Cargando la conciliación` |
| **Vacío** | §4, sin conciliaciones, con el campo si se puede registrar |
| **Error de lectura** | `No pudimos cargar la conciliación.` y `Reintentar`. Sin campo |
| **Lleno** | §4, §5 y §6 |

| HTTP · código | Texto | Después |
|---|---|---|
| 400 | `No pudimos identificar la empresa del trámite. Cierra y vuelve a abrirlo.` | — |
| 401 `actor_requerido` | `No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.` | — |
| 401 otro | `Tu sesión expiró. Vuelve a iniciar sesión.` | — |
| 403 | `No tienes permiso para conciliar.` | Se retiran campo e historial; el foco pasa al aviso |
| 404 `tramite_no_encontrado` | `No encontramos este trámite.` | Se retira el campo |
| 409 `conciliacion_solo_aprobado` | `El trámite ya no está aprobado. No se puede registrar la factura.` | GET; se retira el campo |
| 409 `conflicto_concurrencia` | `La cotización o la conciliación cambió mientras tanto. Revisa los datos y vuelve a registrar.` | GET de ambas tarjetas; **lo escrito se conserva**; no se reenvía solo |
| 422 `monto_invalido` | `Revisa el valor. Debe estar entre 1 y 999.999.999.999 pesos.` | Error del campo |
| 422 `cotizacion_ausente` | `Este trámite no tiene cotización. No hay con qué comparar.` | GET; se retira el campo |
| 422 `organismo_no_disponible` | `No se puede conciliar: la cotización no tiene el valor del organismo.` | GET; se retira el campo |
| Otro | `No pudimos registrar la factura. Inténtalo de nuevo.` | Lo escrito se conserva |

- El aviso va junto al botón y se desplaza a la vista. Un solo anuncio: `role="alert"`, o el foco en el aviso sin ese rol.
- Una respuesta de otro trámite o de otra empresa se descarta.
- No hay espera larga: no consulta a terceros. Si pasa de 10 s se agrega `Sigue en proceso.`

---

## 8. Responsive y accesibilidad

| Ancho | Comportamiento |
|---|---|
| **375 px** | Una columna; tres datos apilados; botones a todo el ancho; historial en tarjetas |
| **768 px** | Tres datos en una fila; campo de hasta 320 px con el botón al lado; historial en tarjetas |
| **1440 px** | Igual, con historial en tabla |

- Tarjeta con `h4`; `h5` para `Comparación vigente`, `Registro de factura` e `Historial de conciliaciones ({n})`.
- El foco se ve también en la confirmación y en el aviso.
- La diferencia se entiende sin color: signo y frase. `Vigente` lleva texto.
- El foco nunca cae en `body`. Si el campo desaparece, pasa al aviso o al título de la tarjeta.
- Sin desplazamiento horizontal del modal.

## 9. Archivos

**Crear (en `frontend/`):** `components/operacion/detalle/TramiteDetalleConciliacion.tsx`, `conciliacion-textos.ts` en la misma carpeta y `lib/api/tramites-conciliacion.ts`.
**Modificar:** `components/operacion/TramiteDetalleModal.tsx` (montaje y señal de recarga) y `detalle/TramiteDetalleCotizacion.tsx` (acepta esa señal).
**Reutilizar:** `TarjetaDetalle`, `ListaDefinicion`, `SeccionCargando`, `SeccionError`, `CampoPesos`, `interpretarPesos`, `InlineAlert`, `Button`, `DataTable`, `etiquetaKit`.
**No usar:** `Modal` para confirmar, `withRetry` en el POST, `note`.

---

## 10. Criterios verificables

- **A-1.** Sin ser Super Admin, o en `consultaMode`: no hay tarjeta y hay cero llamadas a `/reconciliations`.
- **A-2.** Aprobado con cotización: campo, valor cotizado e historial.
- **A-3.** Cada caso de §3 muestra su texto y, donde se indica, ningún campo.
- **A-4.** Otro estado sin historial: no hay tarjeta ni parpadeo.
- **A-5.** Con `readOnly` no hay campo, aunque sea Super Admin.
- **A-6.** Vacío, cero, centavos y máximo + 1 no se envían; lo escrito no se altera.
- **A-7.** Sin vigente se registra directo; con vigente se pide confirmación, y `Cancelar` no envía nada.
- **A-8.** Escape en la confirmación no cierra el detalle.
- **A-9.** El POST lleva `quoteId`, `currentReconciliationId` y el monto; nada más.
- **A-10.** Dos clics hacen un POST.
- **A-11.** Tras el 201 se actualizan comparación, historial y rubro organismo; el total y la venta no cambian.
- **A-12.** Si falla la relectura de la cotización, la conciliación sigue como registrada.
- **A-13.** Diferencia positiva, negativa y cero, con signo y frase.
- **A-14.** No comparable: no hay diferencia frente a la cotización actual; el historial conserva la suya.
- **A-15.** Una sola fila `Vigente`; `reconciledByName` null se lee `Sin dato`.
- **A-16.** Cada código de §7 muestra su texto y su efecto.
- **A-17.** 409 `conflicto_concurrencia` conserva lo escrito, relee y no reenvía.
- **A-18.** Un 504 hace GET antes de liberar el botón y no repite el POST.
- **A-19.** Una respuesta tardía de otro trámite no se pinta.
- **A-20.** Quien solo consulta ve `Factura {valor}. Diferencia {valor}.` junto al rubro, sin autor ni historial.
- **A-21.** A 375, 768 y 1440 px no hay desplazamiento horizontal del modal, y las dos tarjetas no se estiran.
- **A-22.** El foco no cae en `body` y cada error se anuncia una vez.

**E2E sugeridos:** registrar y reemplazar una factura; ver el detalle como usuario de consulta; dos pestañas con conflicto.

| AC | Criterios |
|---|---|
| #15313 AC1 | A-2, A-3, A-6 a A-18 |
| #15313 AC2 | A-1, A-3 a A-5 |
| #15308 AC1, conciliación vigente | A-11, A-14, A-20 |
| SG-10, SG-16, SG-17 | A-1, A-19 |

## 11. Enmiendas propuestas al contrato

| # | Propuesta | Mientras tanto |
|---|---|---|
| **EU-8** | `ReconciliationHistoryDto` indica `hasMore` o el total, para saber si hay más de 100 | Con 100 filas se muestra `Se muestran las 100 más recientes.` |
