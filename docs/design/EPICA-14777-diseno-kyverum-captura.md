# Épica #14777 · Diseño actual de Kyverum (captura de identidad) y brecha con la captura manual de FLIT

Fuente: 7 capturas del flujo real de Kyverum que entregó el usuario el 2026-12-01 (correo + 6 pantallas), más los
tokens leídos de `verify.kyverum.com/capture.css`. Las capturas tienen rostro y documento reales: **no se versionan**.
La página de FLIT a comparar es `frontend/app/verificacion/[token]` (flujo manual de contingencia, Épica #13202).

## 1. Tokens (confirmados por CSS y capturas)

| Token | Valor | Uso visto |
|---|---|---|
| Fondo de página | `#eaf2ff` | Todas las pantallas |
| Tarjeta | `#fff`, radio 24px, sombra `0 10px 30px rgba(22,39,68,.08)`, ancho ≈ 450px | Contenedor único |
| Texto | `#162744` títulos, `#59677d` secundario | |
| Marca | `#4f74c9` (botones, paso activo, enlaces) | |
| Tipografía | Inter (400/500/600/700) | Toda la página y el correo |
| Título de paso | 20–21px, 700, `letter-spacing -.015em` | «Verificación facial», «Documento — frente» |
| Botón principal | Píldora 54px, degradado de marca, sombra azul, ancho completo | «Iniciar verificación», «Capturar rostro» |
| Botón secundario | Píldora, fondo `#eef5ff`, texto de marca | «Borrar» |
| Caja informativa | Fondo `#f4f7fb`/`#eef5ff`, radio 14–16px, sin borde | Datos, «Para que salga bien», texto legal, firma |

## 2. Anatomía por pantalla

**Cabecera (todas):** a la izquierda el logo «Verify» (marca de Kyverum) + nombre del producto «FLIT 2.0» en negrita;
a la derecha el logo de la empresa (flit). Sin texto de bienvenida en la cabecera.

**Barra de pasos (todas):** 5 pasos con **ícono ilustrado** (no números): Datos · Rostro · Frente · Atrás · Firma.
Activo = ícono dentro de un anillo azul claro y etiqueta en negrita de marca. Completado = insignia circular azul con ✓
sobre el ícono. Pendiente = ícono en gris tenue.

1. **Datos** — escudo ilustrado a la izquierda + «Hola {nombre}» (h1) y «{Producto} necesita verificar tu identidad
   para continuar con tu trámite.» Caja gris-azul con dos filas etiqueta/valor (Nombre, Documento), **sin bordes ni
   cabecera**. Dos párrafos («Estos datos ya los tiene…», «Haremos una verificación facial con dos giros de cabeza…»).
   Caja «Para que salga bien» con ícono de bombillo, título en azul y 3 viñetas. Consentimiento con casilla y palabras
   en negrita, enlaces «Aviso de privacidad · Política de datos». Párrafo legal de custodia. Botón «Iniciar
   verificación» deshabilitado hasta marcar la casilla.
2. **Rostro · Verificación facial** — instrucción de una línea, visor vertical radio ≈14px con **óvalo blanco** de
   guía, retroalimentación en negrita bajo el visor («Acércate un poco»), botón «Capturar rostro».
3. **Rostro · Prueba de vida** — mismo visor; «gira la cabeza cuando se te indique», sin botón: captura automática
   en cada giro («Gira la cabeza despacio hacia tu derecha»).
4. **Documento — frente** — visor horizontal con **marco rectangular** y exterior oscurecido; pista en negrita
   («Encuadra el documento completo, sin reflejos ni dedos sobre los datos, y toca Capturar»); «Capturar frente».
5. **Documento — parte de atrás** — igual, «Dale la vuelta al mismo documento…», «Capturar parte de atrás».
6. **Firma · Autorización de trámite digital** — texto legal en caja con scroll propio, instrucción «Firma dentro del
   recuadro con el dedo o el mouse…», lienzo con fondo `#eef5ff`, botones lado a lado «Borrar» (secundario) y
   «Firmar y autorizar» (principal).

**Pie (pasos 2–6):** dentro de la tarjeta, centrado, enlace subrayado de marca «¿Problemas? Escríbele a FLIT 2.0».

**Correo de invitación:** logo de la empresa sobre fondo `#eaf2ff`, sobretítulo «FLIT VERIFY · VERIFICACIÓN DE
IDENTIDAD» (mayúsculas, azul, 11–12px), tarjeta blanca con «Verifica tu identidad», saludo, párrafo con FLIT 2.0 y
Kyverum en negrita, bloque «Solicitado por» con logo y nombre de la empresa, «PASOS DE LA VERIFICACIÓN» con 4 pasos
numerados en círculos azul claro, botón «Verificar mi identidad» (radio ≈10px, no ocupa todo el ancho), enlace de
respaldo, «El enlace es personal y de un solo uso. Ábrelo en tu celular.» y pie legal centrado.

## 3. Brecha con la página manual de FLIT (rama `feature/AB-14777-ajustes-validacion-identidad`)

| Elemento | Kyverum | FLIT hoy | Acción propuesta |
|---|---|---|---|
| Tokens, tipografía, botones | Inter, píldoras, radio 24 | Igual (Épica #14777) | ✅ ya alineado |
| Cabecera | «Verify» + «FLIT 2.0» · logo empresa | Solo logo flit | Producto a la izquierda y logo de empresa a la derecha, **sin** la marca «Verify» |
| Barra de pasos | Íconos ilustrados, anillo activo, insignia ✓ | Círculos con número | Íconos propios de FLIT (`@flit/ui/Icono`) con anillo e insignia ✓ |
| Nombres de pasos | Frente / Atrás | Anverso / Reverso | Usar «Frente / Atrás» (más claros para el cliente) |
| Saludo en Datos | Escudo ilustrado + h1 + subtítulo | h1 + subtítulo | Ícono de escudo propio a la izquierda |
| Caja de datos | Filas sin bordes sobre fondo suave | Tabla con cabecera azul «TUS DATOS» y bordes | Caja suave sin cabecera ni bordes |
| «Para que salga bien» | Bombillo + título azul | Caja sin ícono | Agregar ícono |
| Prueba de vida | Dos giros de cabeza con captura automática | No existe | **Fuera de alcance** (es funcionalidad, no diseño); anotarlo para el PO |
| Visor de documento | Exterior oscurecido y marco | Guía SVG | Revisar en celular; ajustar el oscurecido |
| Ayuda | Enlace dentro de la tarjeta, al pie | Botón píldora fuera de la tarjeta | Llevar «Solicitar ayuda» al pie **dentro** de la tarjeta, como enlace |
| Firma | Caja legal con scroll, lienzo `#eef5ff`, Borrar + Firmar | Igual en estructura | ✅ solo revisar tonos |
| Correo de invitación (flujo manual) | Ver §2 | Plantilla `identidad.captura-manual` replicada en #13202 | Revisar contra §2 en una segunda pasada |

## 4. Decisiones del usuario (2026-12-01)

1. **Igual a Kyverum con marca FLIT:** cabecera, barra de pasos con íconos (propios de FLIT, anillo activo e insignia
   ✓), saludo con escudo, caja de datos sin bordes, bombillo en «Para que salga bien», tonos de la firma. Sin el logo
   «Verify» ni los íconos ilustrados de Kyverum.
2. **Pasos «Frente / Atrás»**; títulos «Documento — frente» y «Documento — parte de atrás».
3. **Prueba de vida dentro de esta épica.** Supuestos que tomé (cambiarlos si el PO dice otra cosa):
   - Va dentro del paso Rostro, después de «Capturar rostro»: dos giros (derecha, luego izquierda) con captura
     automática de una foto por giro, como Kyverum. Sin botón.
   - Corre en el dispositivo con el detector que ya existe (MediaPipe BlazeFace, Feature #14307): el giro se estima
     con la posición de la nariz frente a ojos y orejas. Nada se envía a la red.
   - Las dos fotos se guardan como evidencia con la validación y el Super Admin las ve en la revisión manual.
   - Si el dispositivo no soporta el detector o no se logra el giro tras 3 intentos, el cliente continúa y la captura
     queda marcada «Prueba de vida no verificada» para el Super Admin (mismo criterio que #14307).
   - El texto del paso Datos pasa a decir «una verificación facial con dos giros de cabeza».
4. **Ayuda como enlace al pie dentro de la tarjeta:** «¿Problemas? Solicita ayuda», abre el mismo modal.

## 5. Restricciones

- «Verify» y los íconos ilustrados son marca y arte de Kyverum: se iguala el estilo, no se copian los activos.
- El texto legal de Kyverum menciona a Kyverum y a un proveedor en EE. UU.: no aplica al flujo manual (FLIT conserva
  las imágenes). El texto legal del flujo manual sigue pendiente de Legal (#13202).
- Accesibilidad: piso de 12px, contraste 4.5:1, foco visible y etiquetas de los pasos para lector de pantalla.
