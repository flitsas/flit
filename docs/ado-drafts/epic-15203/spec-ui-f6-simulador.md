# Spec UI — F6 · Simulador de cotización (#15311)

**Fecha:** 2026-12-29
**Agente:** ui-agent (modo B) · **Proyecto:** 2.0 · **Sistemas externos:** ninguno; no se publicó en Azure DevOps.
**HU:** #15311 `[FRONTEND]` · Feature #15286 · Épica #15203 · **Depende de:** #15310 y `CotizacionResultado` de F5
**Ruta:** `/admin/plataforma/simulador-cotizacion`

**Fuente de diseño usada:** heredada (`flit-design-guardian`, `@flit/ui`). `docs/suite/design-system.md` no está aprobado.
**Mandan sobre esta spec, en este orden:** `ac-f5-f6-f7.md`, `decisiones.md`, `security-previa-f5-f7.md` y `contrato-f5-f7.md` §3.
**Código de referencia:** `feature/AB-15203-cotizacion-tramite` @ 680286288 y `carril/15203-fe-e`.

---

## 1. Alcance

El Super Admin escribe una placa, elige trámite y gestora, y ve cuánto costaría. No se crea un trámite ni se guarda la cotización.

**Fuera:** VIN, historial de simulaciones, exportar, compartir por enlace, números de comparendo (CG-4) y casilla de autorización (CG-9, sin resolver).

---

## 2. Dónde se inserta

```
Dock · Administradores · Plataforma
└─ Tipos de trámites · Clases de tarifario · Tarifas SOAT · Simulador de cotización (nueva) · Confirmación RUNT …

/admin/plataforma/simulador-cotizacion
├─ ModuleTitle «Simulador de cotización» + «Volver al inicio»
└─ SimuladorCotizacionConsole
   ├─ SimuladorForm
   └─ Resultado (región con título)
```

- Página con el patrón de `clases-tarifario/page.tsx`: `NoAccess`, `ToastProvider`, `ModuleTitle`.
- Subtítulo: `Calcula el costo de un trámite sin crearlo.`
- Entrada `superAdmin("admin-simulador-cotizacion", "Simulador de cotización", …, iconoComo("pesos"))` en `tramitesNav.ts`, detrás de `admin-tarifas-soat`. `clases-tarifario-dock.test.ts` fija que Confirmación RUNT sigue a Tarifas SOAT: hay que ajustarlo. **Partir de `fe-e` integrada.**

## 3. Permisos

Sin ser Super Admin, la página muestra `NoAccess`, no monta la consola y no llama a ninguna API. La entrada del dock no aparece. Un 403 posterior reemplaza la consola por `NoAccess` y lleva el foco a su título. Texto: `No tienes permiso para usar el simulador de cotización.`

---

## 4. Formulario

| Campo | Control | Cuándo | Obligatorio |
|---|---|---|---|
| `Placa` | Texto, `autoCapitalize="characters"` | Siempre | Sí |
| `Tipo de trámite` | `SearchableSelect`; `hint` = familia | Siempre | Sí |
| `Gestora` | `SearchableSelect`; `hint` = NIT | Siempre | Sí |
| `Valor de venta` | `CampoPesos` | Solo Traspaso | No |
| `Vendedor` | `SelectorSegmentado`: `Persona natural`, `Persona jurídica`, `No lo sé` | Solo Traspaso | No; empieza en `No lo sé` |
| `Documento del vendedor` | Tipo y número | Solo Traspaso | No |
| `Documento del comprador` | Tipo y número | Siempre; fuera de Traspaso se llama `Documento del propietario` | No |

**Botones:** `Simular` y `Limpiar`.

**Textos fijos:**

| Dónde | Texto |
|---|---|
| Sobre el formulario | `Simulación. No crea trámite ni guarda la cotización.` |
| Ayuda de Placa | `La simulación requiere placa.` |
| Ayuda de Placa, familia Matrículas | `Solo se puede simular una matrícula si el vehículo ya tiene placa.` |
| Ayuda de Valor de venta | `Se usa para calcular la retención.` |
| Ayuda de Vendedor, en `No lo sé` | `Sin este dato, la retención queda como No disponible.` |
| Sobre los documentos | `Los documentos se usan para consultar comparendos. Escríbelos solo si cuentas con autorización de la persona.` |
| Bajo el documento del propietario | `En algunas gestoras el RUNT pide el documento del propietario. Sin él, no se podrá simular.` |

El último texto va bajo el vendedor en Traspaso y bajo el propietario en las demás familias.

**Reglas:**
1. **Opciones.** Tipos con `isActive`, ordenados por nombre. Gestoras con `estadoActivo` y sin `isTransitOffice`; lo que no aplique lo rechaza el servidor (`compania_no_aplica`).
2. **Placa.** Se conserva lo escrito. Al enviar se quitan espacios y guiones y se pasa a mayúsculas. No se borran otros caracteres: una placa inválida se señala.
3. **Tipo de documento:** CC, CE, NIT, PAS, TI y PPT. La opción vacía se lee `Sin elegir`. Un tipo sin número, o un número sin tipo, es un error. Cambiar el tipo o el número quita los errores de los dos.
   - **NIT:** ayuda `Sin puntos, guion ni dígito de verificación.` Uno de 10 dígitos que empieza por 8 o 9 trae el dígito de verificación y se rechaza, porque se consultaría a otro. Uno de 10 dígitos que empieza por 1 (persona natural) se acepta.
4. **Vendedor y documento coherentes.** Con número escrito, NIT fija `Persona jurídica` y los demás tipos `Persona natural`; el selector queda `bloqueado` con `Se toma del tipo de documento.` Al borrar el número se recupera la elección anterior.
5. **Cambiar de familia:** al entrar a Traspaso o salir de él se borran la venta, los datos del vendedor y el documento del comprador o propietario, que es otra persona. Entre Matrículas y Otros trámites el documento del propietario se conserva. Aviso `role="status"`, solo si había algo escrito: `Quitamos los datos que no corresponden a este trámite. Revisa el formulario antes de simular.` Se quita al enviar.
6. El importe se lee con `interpretarPesos`, completo. Vacío se envía `null`, nunca 0.
7. No existe ningún campo VIN.

**Validación al enviar.** Se marcan todos los campos con error, el foco va al primero y no hay petición.

| Error | Texto |
|---|---|
| Placa vacía | `La simulación requiere placa.` |
| Placa de 17 caracteres | `Eso parece un VIN. La simulación requiere placa.` |
| Placa con otro formato | `La placa no es válida. Usa entre 5 y 7 letras y números.` |
| Sin tipo de trámite | `Elige un tipo de trámite.` |
| Sin gestora | `Elige una gestora.` |
| Documento sin tipo / sin número | `Elige el tipo de documento.` / `Escribe el número de documento.` |
| Número con puntos o guion | NIT: `Escribe el NIT sin puntos, guion ni dígito de verificación.` Otros: `Escribe el número sin puntos ni guiones.` |
| NIT de 10 dígitos que empieza por 8 o 9 | `Escribe el NIT sin puntos, guion ni dígito de verificación.` |
| Número inválido | `El número no es válido. Usa entre 3 y 20 letras y números.` |
| Venta | Los textos de `interpretarPesos`, sin ejemplo numérico |

---

## 5. Datos personales (SG-9)

- Placa y documentos viajan solo en el cuerpo del POST y viven solo en memoria. Nunca en URL, título de la página, consola, analítica, `localStorage` ni `sessionStorage`.
- Todo el formulario con `autoComplete="off"`.
- **Al salir** se borran formulario y resultado: al desmontar, y también en `pagehide`, para que el botón Atrás no restaure la página con datos.
- No hay aviso de «cambios sin guardar»: no hay nada que guardar.
- El resultado y los errores no repiten la placa ni los documentos. El formulario sigue a la vista con lo escrito.

---

## 6. Simular y esperar

| Momento | Qué se ve |
|---|---|
| Al enviar | Botón `Simulando…` con `cargando`; campos en solo lectura, sin perder su contenido. El resultado anterior **se retira** y su lugar muestra el esqueleto y `Consultando RUNT, avalúo y comparendos. Puede tardar hasta un minuto.` |
| A los 25 s | Se agrega `Sigue en proceso. No cierres esta ventana.` |
| Éxito | Resultado; foco en su título y desplazamiento hasta él |
| Error | Aviso bajo los botones; campos editables; sin resultado |

- El anterior se retira porque puede ser de otro vehículo: mezclarlo con datos nuevos confundiría.
- **Doble envío:** referencia síncrona más el botón ocupado. Enter tampoco duplica. **Sin reintento automático.**
- **Al salir** la petición se aborta: no hay nada que recuperar. Una respuesta tardía no se pinta.
- `Limpiar` se bloquea durante la espera. Después vacía todo, sin confirmar, y lleva el foco a Placa.
- **429 con tiempo:** el bloqueo y su aviso siguen tras `Limpiar`, sin anunciarse otra vez. El tiempo del texto se actualiza contra el reloj, también al volver a la pestaña o con Atrás; se anuncia solo la primera vez.
- Si se edita un campo con resultado a la vista: `Cambiaste los datos. Vuelve a simular para actualizar el resultado.` El resultado queda visible.

---

## 7. Estados

| Estado | Qué se ve |
|---|---|
| **Cargando listas** | Selectores deshabilitados con `Cargando…`; Placa ya se puede escribir |
| **Error de listas** | `No pudimos cargar los tipos de trámite.` / `No pudimos cargar las gestoras.` con `Reintentar`, cada una por separado; lo escrito se conserva |
| **Listas vacías** | `No hay tipos de trámite activos.` / `No hay gestoras activas.` `Simular` deshabilitado |
| **Vacío** | `Aún no hay simulación.` y `Completa los datos y pulsa Simular.` |
| **Simulando / Error / Lleno** | §6, §8 y abajo |

**Lleno:** título `Resultado de la simulación`; línea `{tipo} · {gestora} · {fecha y hora}`; nota `Simulación. No crea trámite ni guarda la cotización.`; y `CotizacionResultado` con `contexto="simulacion"` y `nivelTitulo=3`. Muestra comparendos por fuente con cantidad y valor, sin números ni botón para verlos. Fuera de Traspaso, la fuente `buyer` se llama `Propietario`, como en el formulario; el rótulo es el del trámite simulado aunque después se elija otro. No hay línea de conciliación ni `Recotizar`. Si llega `warning`, se lee tal cual.

---

## 8. Literales de errores

| HTTP · código | Texto | Dónde |
|---|---|---|
| 401 `actor_requerido` | `No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.` | Aviso |
| 401 otro | `Tu sesión expiró. Vuelve a iniciar sesión.` | Aviso |
| 403 | `NoAccess` | Página |
| `simulacion_requiere_placa` | `La simulación requiere placa.` | Placa |
| `placa_invalida` | `La placa no es válida. Usa entre 5 y 7 letras y números.` | Placa |
| `tipo_no_encontrado` | `Ese tipo de trámite ya no existe. Elige otro.` | Tipo; se recarga la lista |
| `tipo_inactivo` | `Ese tipo de trámite está inactivo. Elige otro.` | Tipo; se recarga la lista |
| `compania_no_encontrada` | `Esa gestora ya no existe. Elige otra.` | Gestora; se recarga la lista |
| `compania_no_aplica` | `Esa empresa no admite cotizaciones de trámites. Elige otra.` | Gestora |
| `documento_invalido` | `Revisa el tipo y el número de los documentos.` | Aviso; foco en el primer documento escrito |
| `vendedor_no_aplica` | `Este trámite no usa datos del vendedor. Quítalos e inténtalo de nuevo.` | Aviso |
| `vendedor_inconsistente` | `El tipo de vendedor no coincide con su documento.` | Vendedor |
| `monto_invalido` | `Revisa el valor de venta. El máximo es 999.999.999.999.` | Venta |
| 409 `cotizacion_en_curso` | `Ya tienes una simulación en curso para esta placa. Espera a que termine.` | Aviso |
| 429 `limite_cotizaciones` con espera | `Llegaste al límite de simulaciones. Inténtalo de nuevo en {n} segundos.` / `en {n} minutos.` | Aviso; botón bloqueado ese tiempo |
| 429 sin espera legible | `Llegaste al límite de simulaciones. Inténtalo más tarde.` | Aviso |
| `documento_propietario_requerido`, Traspaso | `El RUNT pide el documento del vendedor, que es el propietario. Escríbelo e inténtalo de nuevo.` | Documento del vendedor |
| `documento_propietario_requerido`, otras | `El RUNT pide el documento del propietario. Escríbelo e inténtalo de nuevo.` | Documento del propietario |
| `vehiculo_no_encontrado` | `El vehículo no aparece en el RUNT. No se puede simular.` | Aviso |
| `total_fuera_de_rango` | `El total supera el máximo permitido. Revisa el valor de venta.` | Aviso |
| 503 `cotizacion_no_habilitada` | `La cotización aún no está habilitada.` | Aviso informativo, sin `Reintentar` |
| 503 `runt_no_disponible` | `El RUNT no respondió. Intenta de nuevo en unos minutos.` | Aviso |
| Red, 502 o 504 | `No recibimos la respuesta. Inténtalo de nuevo en unos minutos.` | Aviso |
| Otro | `No pudimos simular la cotización. Inténtalo de nuevo.` | Aviso |

- El límite puede ser por minuto o de 30 por hora (CG-3); el texto es el mismo. Singular con 1; desde 60 s, minutos hacia arriba.
- Los motivos de cada rubro son los de `spec-ui-f5-cotizacion.md` §6.1, incluidos los exclusivos de la simulación.
- Todos los errores conservan el formulario.

---

## 9. Responsive y accesibilidad

| Ancho | Comportamiento |
|---|---|
| **375 px** | Una columna; tipo y número de documento uno bajo otro; botones a todo el ancho, `Simular` primero. El segmentado se apila si no cabe |
| **768 px** | Dos columnas; resultado debajo |
| **1440 px** | Formulario en tres columnas a todo el ancho y resultado debajo: la matriz necesita el ancho completo |

- Comprador y vendedor son `fieldset` con `legend`. Obligatorios marcados con texto accesible, no solo con asterisco.
- Errores de campo con `aria-invalid` y `aria-describedby`; el aviso general, un solo `role="alert"`.
- Durante la espera los campos usan `readOnly` o `aria-disabled`, no `disabled`, para no perder el foco. Los selectores se muestran como campos de solo lectura; un tipo de documento vacío se lee `Sin elegir`.
- El error de un campo lo lee el foco al llegar a él. Si el foco no se mueve (ya estaba ahí, o el control está deshabilitado), se anuncia una vez con un `role="alert"` solo para lectores.
- Las listas de Tipo y Gestora no se abren al recibir el foco, para no tapar el error: se abren con clic, flecha abajo o al escribir.
- La espera se anuncia con `role="status"`; el esqueleto lleva `aria-hidden`.
- El foco nunca cae en `body`. Sin desplazamiento horizontal de página.

## 10. Archivos

**Crear (en `frontend/`):** `app/admin/plataforma/simulador-cotizacion/page.tsx`; `components/admin/plataforma/simulador-cotizacion/{SimuladorCotizacionConsole,SimuladorForm}.tsx` y `simulador-textos.ts`; `lib/api/admin-plataforma-simulador.ts`.
**Modificar:** `components/atom/dock/tramitesNav.ts` y `clases-tarifario-dock.test.ts`.
**Reutilizar:** `CotizacionResultado`, `cotizacion-textos.ts`, `SearchableSelect`, `SelectorSegmentado`, `CampoPesos`, `interpretarPesos`, `InlineAlert`, `Button`, `fetchAllCompanies`, `superadminClient.listProcedureTypes`, `familiaLabel`.
**No usar:** parámetros de URL, `useCotizacionTramite` (es del trámite), `withRetry`.

---

## 11. Criterios verificables

- **A-1.** Sin ser Super Admin: `NoAccess`, sin entrada en el dock y cero llamadas.
- **A-2.** La entrada aparece tras Tarifas SOAT.
- **A-3.** Sin placa no hay petición y se lee `La simulación requiere placa.` y el foco va a Placa.
- **A-4.** En Matrículas se ve su texto propio. No existe campo VIN en ninguna familia, y 17 caracteres no se envían.
- **A-5.** Venta y vendedor solo existen en Traspaso; al entrar o salir de Traspaso se borran, junto con el documento del comprador o propietario, no viajan y se avisa. Entre Matrículas y Otros trámites el propietario se conserva.
- **A-6.** NIT fija jurídica; otro documento, natural; `No lo sé` envía `null`.
- **A-7.** Venta vacía viaja `null`; un importe con centavos se rechaza sin alterarlo.
- **A-8.** Dos clics, o clic y Enter, hacen un POST.
- **A-9.** Durante la espera se ve el texto de §6 y no el resultado anterior.
- **A-10.** Éxito: total, rubros y No disponible con motivo; el foco queda en el título del resultado.
- **A-11.** El resultado no contiene números de comparendo y sí cantidad y valor por fuente.
- **A-12.** Editar tras simular muestra el aviso de datos cambiados.
- **A-13.** Cada código de §8 muestra su texto en su lugar y conserva el formulario.
- **A-14.** 429 con tiempo bloquea el botón ese tiempo; sin tiempo, no inventa uno.
- **A-15.** Tras simular, la placa y los documentos no están en URL, título, consola, `localStorage` ni `sessionStorage`.
- **A-16.** Salir y volver, también con Atrás, muestra el formulario vacío.
- **A-17.** Salir durante la espera aborta la petición y no pinta nada después.
- **A-18.** El fallo de una lista no borra lo escrito ni afecta a la otra.
- **A-19.** Documento requerido por el RUNT: error y foco en el documento del propietario correcto según la familia.
- **A-20.** A 375, 768 y 1440 px no hay desplazamiento horizontal de página.
- **A-21.** El foco no cae en `body` y cada error se anuncia una vez.
- **A-22.** Una simulación con todo No disponible se muestra como resultado, no como error.

**E2E sugeridos:** simular un traspaso sin documentos; matrícula sin placa; acceso de un gestor; volver con Atrás.

| AC | Criterios |
|---|---|
| #15311 AC1 | A-2, A-5 a A-13, A-18, A-22 |
| #15311 AC2 | A-1, A-3, A-4 |
| CG-1, CG-3, CG-4 | A-13, A-14, A-11 |
| SG-9, SG-17 | A-15 a A-17 |

## 12. Enmiendas propuestas al contrato

| # | Propuesta | Mientras tanto |
|---|---|---|
| **EU-1** | `retryAfterSeconds` en el cuerpo del 429 (la misma de F5) | Texto sin tiempo si no se lee |
| **EU-6** | `documento_invalido` indica cuál: `field: "buyerDocument" \| "sellerDocument"`, sin repetir el valor | Texto general y foco en el primero escrito |
| **EU-7** | Con `failed` o `not_requested`, `count` y `amountCop` de la fuente son `null`, no 0 | La UI mira primero `status` y no pinta el 0 |
